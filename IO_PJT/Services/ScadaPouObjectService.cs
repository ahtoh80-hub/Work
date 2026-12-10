using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F144: модуль «Генерация технологических объектов на POU» — библиотечные шаблоны:
    /// именованные объекты (<c>[TEXT]</c> каналов, константы, вызовы ФБ, подписи), кодификация
    /// <c>{var}</c> (марка тех.объекта), привязки объектов (scope <c>pouobj</c> таблицы
    /// SCADA_TEMPLATE_VARS), привязка TYPNO → шаблон библиотеки и генерация POU с раскладкой
    /// файлов по контроллерам и шаблонам.
    /// Генерация — только по библиотечным шаблонам: в режиме «Технологические объекты» шаблон
    /// строки берётся из поля «Шаблон», <c>{var}</c> заменяется Маркой; режим IO_LIST (генерация
    /// логики по данным IO_LIST) в этом шаге подготовлен привязками, XML — следующий шаг.</summary>
    public sealed class ScadaPouObjectService
    {
        private readonly string _dbPath;
        private bool _ensured;

        public ScadaPouObjectService(string? dbPath) => _dbPath = (dbPath ?? "").Trim();

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>База доступна (привязки можно читать/писать).</summary>
        public bool Enabled => _dbPath.Length > 0 && File.Exists(_dbPath);

        /// <summary>Гарантия служебных таблиц (SCADA_TEMPLATE_VARS.[Source] и SCADA_POU_TYPNO_MAP).</summary>
        public void EnsureTables()
        {
            if (!Enabled || _ensured) return;
            new TableCreator(_dbPath).EnsureServiceTables();
            _ensured = true;
        }

        // ================== именованные объекты шаблона ==================

        /// <summary>Текст объекта шаблона: <c>[TEXT]</c> канала/подписи, тип константы, тип
        /// вызываемого блока. Именно это значение может содержать токен <c>{var}</c>.</summary>
        public static string ObjectText(ScadaSchemePrimitive? primitive)
        {
            if (primitive == null) return "";
            string text = primitive.Text.Trim();
            if (text.Length > 0) return text;
            if (primitive.IsFunctional || primitive.GroBjType == "34")
                return primitive.TypeName.Trim();
            return "";
        }

        /// <summary>Что вызывает объект: «TACSfbl.AD_v2» (LIBNAME.TYPENAME) или текстовый литерал.</summary>
        public static string CallTypeOf(ScadaSchemePrimitive? primitive)
        {
            if (primitive == null) return "";
            if (primitive.TypeName.Length > 0)
                return primitive.LibName.Length > 0 ? primitive.LibName + "." + primitive.TypeName : primitive.TypeName;
            return primitive.Text;
        }

        /// <summary>Именованные объекты шаблона: каналы (31), константы (34), вызовы ФБ/функции/
        /// операции (37/36/35) и — по флагу — подписи (1). Одинаковые объекты (вид + имя)
        /// агрегируются счётчиком <see cref="ScadaPouObject.Occurrences"/>; порядок — страница,
        /// Y, X (как в схеме).</summary>
        public static List<ScadaPouObject> Collect(ScadaLibraryTemplate? template, bool includeLabels = true)
        {
            var list = new List<ScadaPouObject>();
            if (template == null) return list;
            string key = ScadaPouObjectRules.TemplateKey(template.OwnerTypeName, template.Id);
            var index = new Dictionary<string, ScadaPouObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in template.Primitives)
            {
                string gt = (p.GroBjType ?? "").Trim();
                if (p.IsConnection) continue;
                bool known = gt == "1" || gt == "31" || gt == "34" || gt == "35" || gt == "36" || gt == "37";
                if (!known) continue;
                if (gt == "1" && !includeLabels) continue;

                string text = ObjectText(p);
                string groupKey = gt + "|" + text;
                if (index.TryGetValue(groupKey, out var seen))
                {
                    seen.Occurrences++;
                    continue;
                }
                var obj = new ScadaPouObject
                {
                    TemplateKey = key,
                    TemplateName = template.Name,
                    OwnerTypeName = template.OwnerTypeName,
                    Var = text,
                    GroBjType = gt,
                    CallType = CallTypeOf(p),
                    CardId = p.CardId,
                    PageId = p.PageId,
                    X = p.X,
                    Y = p.Y,
                    Occurrences = 1,
                    Source = ScadaPouObjectSource.Var
                };
                index[groupKey] = obj;
                list.Add(obj);
            }
            return list
                .OrderBy(o => o.PageId)
                .ThenBy(o => o.Y)
                .ThenBy(o => o.X)
                .ToList();
        }

        /// <summary>Именованные объекты ВСЕЙ библиотеки (все шаблоны; шаблон-владелец — в строке).</summary>
        public static List<ScadaPouObject> CollectAll(ScadaLibraryCatalog? catalog, bool includeLabels = false)
        {
            var list = new List<ScadaPouObject>();
            if (catalog == null) return list;
            foreach (var template in catalog.Templates)
                list.AddRange(Collect(template, includeLabels));
            return list;
        }

        /// <summary>Сводка по перечню объектов: всего / с токеном <c>{var}</c> / каналов / привязок.</summary>
        public static string SummaryOf(IEnumerable<ScadaPouObject>? objects)
        {
            var list = objects?.ToList() ?? new List<ScadaPouObject>();
            int vars = list.Count(o => o.HasVarToken);
            int channels = list.Count(o => o.IsChannel);
            int bound = list.Count(o => o.Source != ScadaPouObjectSource.Var);
            return $"объектов: {list.Count} (с {{var}}: {vars}, каналов: {channels}, привязок: {bound})";
        }

        /// <summary>Имя объекта шаблона после подстановки марки (правила F144).</summary>
        public static string NameOf(ScadaSchemePrimitive? primitive, string? marka, bool autoPrefixChannels,
            IReadOnlyDictionary<string, ScadaPouObject>? bindings = null)
        {
            if (primitive == null) return "";
            string text = ObjectText(primitive);
            ScadaPouObject? rule = null;
            if (bindings != null && text.Length > 0) bindings.TryGetValue(text, out rule);
            return ScadaPouObjectRules.RenderName(text, primitive.GroBjType, marka, autoPrefixChannels,
                rule?.NameSuffix);
        }

        // ================== шаблон библиотеки по полю «Шаблон» ==================

        /// <summary>F144: результат поиска библиотечного шаблона по значению поля «Шаблон»
        /// строки тех.объектов (правила: «Тип|Шаблон» → точное имя шаблона → шаблон по
        /// умолчанию при неоднозначности → имя типа).</summary>
        public sealed class ScadaPouTemplateLookup
        {
            public ScadaLibraryTemplate? Template { get; set; }

            /// <summary>Пояснение (неоднозначность, поиск по типу) — попадает в предупреждения.</summary>
            public string Note { get; set; } = "";

            /// <summary>Причина, по которой шаблон не найден.</summary>
            public string Error { get; set; } = "";

            public bool Ok => Template != null;

            public string Display => Template == null
                ? (Error.Length > 0 ? Error : "шаблон не найден")
                : $"«{(Template.Name.Length > 0 ? Template.Name : "без имени")}» (тип {Template.OwnerTypeName}, ID {Template.Id})";
        }

        /// <summary>Разрешить шаблон библиотеки по значению поля «Шаблон»: 1) «Тип|Шаблон»
        /// (точный выбор при неоднозначных именах), 2) уникальное имя шаблона, 3) при нескольких
        /// одноимённых — шаблон по умолчанию (DEFPOUID), иначе первый, 4) имя типа/ID шаблона,
        /// 5) не найдено — <see cref="ScadaPouTemplateLookup.Error"/>.</summary>
        public static ScadaPouTemplateLookup ResolveTemplate(ScadaLibraryCatalog? catalog,
            string? templateField, string? objType = null)
        {
            var result = new ScadaPouTemplateLookup();
            if (catalog == null || catalog.Templates.Count == 0)
            {
                result.Error = "библиотека типов SCADA не открыта";
                return result;
            }
            string raw = (templateField ?? "").Trim();

            // 1) «Тип|Шаблон» — точный выбор
            int bar = raw.IndexOf('|');
            if (bar > 0)
            {
                string typeName = raw.Substring(0, bar).Trim();
                string tplName = raw.Substring(bar + 1).Trim();
                var type = catalog.FindTypeByName(typeName);
                if (type == null)
                {
                    result.Error = $"тип «{typeName}» не найден в библиотеке";
                    return result;
                }
                if (tplName.Length == 0)
                {
                    result.Template = type.DefaultTemplate;
                    if (result.Template == null) result.Error = $"у типа «{type.Name}» нет шаблонов схемы";
                    return result;
                }
                if (long.TryParse(tplName, out long tplId))
                    result.Template = type.Templates.FirstOrDefault(t => t.Id == tplId);
                result.Template ??= type.Templates.FirstOrDefault(t =>
                    string.Equals(t.Name, tplName, StringComparison.OrdinalIgnoreCase));
                if (result.Template == null)
                    result.Error = $"у типа «{type.Name}» нет шаблона «{tplName}»";
                return result;
            }

            // 5) пустое поле — тип из «Тип объекта» (совместимость с F142)
            if (raw.Length == 0)
            {
                var byObjType = catalog.FindTypeByName(objType);
                result.Template = byObjType?.DefaultTemplate;
                if (result.Template != null)
                    result.Note = $"поле «Шаблон» пустое — взят шаблон типа «{byObjType!.Name}» по умолчанию";
                else
                    result.Error = "поле «Шаблон» пустое, тип объекта в библиотеке не найден";
                return result;
            }

            // 2) уникальное имя шаблона
            var sameName = catalog.Templates
                .Where(t => string.Equals(t.Name, raw, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (sameName.Count == 1)
            {
                result.Template = sameName[0];
                return result;
            }
            // 3) неоднозначное имя — шаблон по умолчанию, иначе первый, с пояснением
            if (sameName.Count > 1)
            {
                result.Template = sameName.FirstOrDefault(t => t.IsDefault) ?? sameName[0];
                var types = sameName.Select(t => t.OwnerTypeName + "|" + t.Name);
                result.Note = $"имя шаблона «{raw}» неоднозначно ({sameName.Count} шт.: " +
                              string.Join(", ", types) + $") — выбран {result.Template!.OwnerTypeName}; " +
                              "уточните поле «Шаблон» как «Тип|Шаблон»";
                return result;
            }
            // 4) имя типа или ID шаблона
            var typeByName = catalog.FindTypeByName(raw);
            if (typeByName?.DefaultTemplate != null)
            {
                result.Template = typeByName.DefaultTemplate;
                result.Note = $"«{raw}» — имя типа: взят шаблон по умолчанию " +
                              $"«{result.Template.Name}» (ID {result.Template.Id})";
                return result;
            }
            if (long.TryParse(raw, out long id))
            {
                result.Template = catalog.FindTemplate(id);
                if (result.Template != null) return result;
            }
            result.Error = $"шаблон «{raw}» не найден: нет шаблона с таким именем и типа библиотеки";
            return result;
        }

        // ================== генерация POU по перечню тех.объектов ==================

        /// <summary>F144: план генерации по перечню тех.объектов: для каждой строки шаблон
        /// берётся из поля «Шаблон», <c>{var}</c> заменяется Маркой; POU группируются по
        /// контроллеру (поле «КОНТРОЛЛЕР») и шаблону библиотеки.</summary>
        public static ScadaPouGenResult BuildPlan(ScadaLibraryCatalog? catalog,
            IEnumerable<ScadaTechObjectRow>? rows, ScadaPouGenSettings? settings = null)
        {
            var result = new ScadaPouGenResult();
            var groups = new Dictionary<string, ScadaPouFileGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows ?? Array.Empty<ScadaTechObjectRow>())
            {
                result.RowCount++;
                string marka = (row.Marka ?? "").Trim();
                if (marka.Length == 0)
                {
                    result.SkippedCount++;
                    result.Warnings.Add($"строка «{(row.Kks ?? "").Trim()}»: пустая Марка — пропущена");
                    continue;
                }
                var lookup = ResolveTemplate(catalog, row.Template, row.ObjType);
                if (lookup.Template == null)
                {
                    result.SkippedCount++;
                    result.Warnings.Add($"{marka}: {lookup.Error}");
                    continue;
                }
                if (lookup.Note.Length > 0) result.Warnings.Add($"{marka}: {lookup.Note}");

                var tpl = lookup.Template;
                string controller = (row.PlcName ?? "").Trim();
                string templateKey = ScadaPouObjectRules.TemplateKey(tpl.OwnerTypeName, tpl.Id);
                string groupKey = controller.ToUpperInvariant() + "||" + templateKey;
                if (!groups.TryGetValue(groupKey, out var group))
                {
                    group = new ScadaPouFileGroup
                    {
                        Controller = controller,
                        OwnerTypeName = tpl.OwnerTypeName,
                        TemplateKey = templateKey,
                        TemplateName = tpl.Name,
                        TemplateId = tpl.Id
                    };
                    groups[groupKey] = group;
                    result.Groups.Add(group);
                }
                group.Entries.Add(new ScadaPouEntry
                {
                    Marka = marka,
                    Controller = controller,
                    Template = tpl,
                    Row = row
                });
                result.PouCount++;
            }
            result.Groups.Sort((a, b) =>
            {
                int c = string.Compare(a.Controller, b.Controller, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.OwnerTypeName, b.OwnerTypeName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.TemplateName, b.TemplateName, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : a.TemplateId.CompareTo(b.TemplateId);
            });
            return result;
        }

        /// <summary>F144: один POU по шаблону библиотеки с подстановкой марки — тот же XML,
        /// который генерация кладёт в файл (для предпросмотра в окне F128/F136).</summary>
        public static string BuildPouXml(ScadaLibraryTemplate? template, string? marka,
            ScadaPouGenSettings? settings = null)
        {
            if (template == null) return "";
            var s = settings ?? new ScadaPouGenSettings();
            string name = (marka ?? "").Trim();
            return ScadaLibraryService.BuildPouXml(template, name.Length > 0 ? name : null,
                template.OwnerTypeName,
                p => NameOf(p, name, s.AutoPrefixChannels),
                p => ScadaPouObjectRules.RenderValue(p.Iv, name),
                s.IncludeLabels, name.Length > 0 ? name : null);
        }

        /// <summary>F37-правило имени файла: недопустимые символы → «_», пробелы → «_»,
        /// пустое значение → fallback.</summary>
        public static string SafeFilePart(string? value, string fallback)
        {
            string v = (value ?? "").Trim();
            if (v.Length == 0) return fallback;
            foreach (char c in Path.GetInvalidFileNameChars())
                v = v.Replace(c, '_');
            v = v.Replace(' ', '_');
            return v.Length > 0 ? v : fallback;
        }

        // ================== привязки объектов шаблона (scope «pouobj») ==================

        /// <summary>F144: scope маппинга объектов библиотечных шаблонов в SCADA_TEMPLATE_VARS.</summary>
        public const string ScopePou = "pouobj";

        /// <summary>Привязки объектов шаблона из SCADA_TEMPLATE_VARS (Scope = pouobj,
        /// TemplateName = ключ «Тип|ID»).</summary>
        public List<ScadaPouObject> LoadBindings(string? templateKey)
        {
            string key = (templateKey ?? "").Trim();
            if (!Enabled || key.Length == 0) return new List<ScadaPouObject>();
            var list = new List<ScadaPouObject>();
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT [Var], [IoColumn], [Literal], [NameSuffix], [Source]
                           FROM [{Schema.ScadaTemplateVarsTable}]
                           WHERE [Scope] = ? AND [TemplateName] = ?
                           ORDER BY [Var]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, ScopePou);
                    OleDbArgs.Add(cmd, key);
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new ScadaPouObject
                        {
                            TemplateKey = key,
                            Var = rd.IsDBNull(0) ? "" : rd.GetString(0),
                            IoColumn = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Literal = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            NameSuffix = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            Source = rd.IsDBNull(4) ? ScadaPouObjectSource.Var : rd.GetString(4)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>Все привязки объектов библиотечных шаблонов, сгруппированные по ключу шаблона.</summary>
        public Dictionary<string, List<ScadaPouObject>> LoadAllBindings()
        {
            var byKey = new Dictionary<string, List<ScadaPouObject>>(StringComparer.OrdinalIgnoreCase);
            if (!Enabled) return byKey;
            var all = new List<ScadaPouObject>();
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT [TemplateName], [Var], [IoColumn], [Literal], [NameSuffix], [Source]
                           FROM [{Schema.ScadaTemplateVarsTable}]
                           WHERE [Scope] = ?
                           ORDER BY [TemplateName], [Var]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, ScopePou);
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        all.Add(new ScadaPouObject
                        {
                            TemplateKey = rd.IsDBNull(0) ? "" : rd.GetString(0),
                            Var = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            IoColumn = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            Literal = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            NameSuffix = rd.IsDBNull(4) ? "" : rd.GetString(4),
                            Source = rd.IsDBNull(5) ? ScadaPouObjectSource.Var : rd.GetString(5)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            foreach (var v in all)
            {
                string key = (v.TemplateKey ?? "").Trim();
                if (key.Length == 0) continue;
                if (!byKey.TryGetValue(key, out var list)) byKey[key] = list = new List<ScadaPouObject>();
                list.Add(v);
            }
            return byKey;
        }

        /// <summary>Сохранить привязки объектов шаблона (полная замена строк Scope = pouobj
        /// и ключа «Тип|ID»); строки без имени объекта отбрасываются.</summary>
        public int SaveBindings(string? templateKey, IEnumerable<ScadaPouObject>? objects)
        {
            string key = (templateKey ?? "").Trim();
            if (!Enabled) throw new InvalidOperationException("База данных не задана");
            if (key.Length == 0) return 0;
            var list = (objects ?? Array.Empty<ScadaPouObject>())
                .Where(o => !string.IsNullOrWhiteSpace(o.Var))
                .Select(o => new ScadaPouObject
                {
                    TemplateKey = key,
                    Var = o.Var.Trim(),
                    IoColumn = (o.IoColumn ?? "").Trim(),
                    Literal = o.Literal ?? "",
                    NameSuffix = (o.NameSuffix ?? "").Trim(),
                    Source = ScadaPouObjectSource.Normalize(o.Source)
                })
                .ToList();
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        using (var del = new OleDbCommand(
                            $@"DELETE FROM [{Schema.ScadaTemplateVarsTable}]
                               WHERE [Scope] = ? AND [TemplateName] = ?", cn, tr))
                        {
                            del.CommandTimeout = DbProbe.TimeoutSeconds;
                            OleDbArgs.Add(del, ScopePou);
                            OleDbArgs.Add(del, key);
                            del.ExecuteNonQuery();
                        }
                        using (var ins = new OleDbCommand(
                            $@"INSERT INTO [{Schema.ScadaTemplateVarsTable}]
                               ([Scope], [TemplateName], [Var], [IoColumn], [Literal], [NameSuffix], [Source])
                               VALUES (?, ?, ?, ?, ?, ?, ?)", cn, tr))
                        {
                            ins.CommandTimeout = DbProbe.TimeoutSeconds;
                            foreach (var o in list)
                            {
                                ins.Parameters.Clear();
                                OleDbArgs.Add(ins, ScopePou);
                                OleDbArgs.Add(ins, o.TemplateKey);
                                OleDbArgs.Add(ins, o.Var);
                                OleDbArgs.Add(ins, o.IoColumn);
                                OleDbArgs.Add(ins, o.Literal);
                                OleDbArgs.Add(ins, o.NameSuffix);
                                OleDbArgs.Add(ins, o.Source);
                                ins.ExecuteNonQuery();
                            }
                        }
                        tr.Commit();
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                        throw;
                    }
                    return list.Count;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>Перенести сохранённые привязки в перечень объектов шаблона (по имени объекта,
        /// без учёта регистра).</summary>
        public static void ApplyBindings(IReadOnlyList<ScadaPouObject>? objects,
            IEnumerable<ScadaPouObject>? saved)
        {
            if (objects == null || objects.Count == 0 || saved == null) return;
            var map = new Dictionary<string, ScadaPouObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in saved)
                if (!string.IsNullOrWhiteSpace(s.Var)) map[s.Var.Trim()] = s;
            foreach (var o in objects)
            {
                if (!map.TryGetValue(o.Var, out var s)) continue;
                o.Source = s.Source;
                o.IoColumn = s.IoColumn;
                o.Literal = s.Literal;
                o.NameSuffix = s.NameSuffix;
            }
        }

        // ================== TYPNO → шаблон библиотеки (SCADA_POU_TYPNO_MAP) ==================

        /// <summary>Привязки TYPNO к шаблонам библиотеки (режим IO_LIST), по Typno.</summary>
        public List<ScadaPouTypnoBinding> LoadTypnoMap()
        {
            var list = new List<ScadaPouTypnoBinding>();
            if (!Enabled) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT [Typno], [Template], [Note]
                           FROM [{Schema.ScadaPouTypnoMapTable}]
                           ORDER BY [Typno]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new ScadaPouTypnoBinding
                        {
                            Typno = rd.IsDBNull(0) ? "" : rd.GetString(0),
                            Template = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Note = rd.IsDBNull(2) ? "" : rd.GetString(2)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>Сохранить привязки TYPNO → шаблон библиотеки (полная замена таблицы;
        /// строки без Typno и без шаблона отбрасываются).</summary>
        public int SaveTypnoMap(IEnumerable<ScadaPouTypnoBinding>? rows)
        {
            if (!Enabled) throw new InvalidOperationException("База данных не задана");
            var list = (rows ?? Array.Empty<ScadaPouTypnoBinding>())
                .Where(r => !string.IsNullOrWhiteSpace(r.Typno) && !string.IsNullOrWhiteSpace(r.Template))
                .Select(r => new ScadaPouTypnoBinding
                {
                    Typno = r.Typno.Trim(),
                    Template = r.Template.Trim(),
                    Note = (r.Note ?? "").Trim()
                })
                .ToList();
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        using (var del = new OleDbCommand(
                            $"DELETE FROM [{Schema.ScadaPouTypnoMapTable}]", cn, tr))
                        {
                            del.CommandTimeout = DbProbe.TimeoutSeconds;
                            del.ExecuteNonQuery();
                        }
                        using (var ins = new OleDbCommand(
                            $@"INSERT INTO [{Schema.ScadaPouTypnoMapTable}] ([Typno], [Template], [Note])
                               VALUES (?, ?, ?)", cn, tr))
                        {
                            ins.CommandTimeout = DbProbe.TimeoutSeconds;
                            foreach (var r in list)
                            {
                                ins.Parameters.Clear();
                                OleDbArgs.Add(ins, r.Typno);
                                OleDbArgs.Add(ins, r.Template);
                                OleDbArgs.Add(ins, r.Note);
                                ins.ExecuteNonQuery();
                            }
                        }
                        tr.Commit();
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                        throw;
                    }
                    return list.Count;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>Проверка привязок TYPNO → шаблон: «TYPNO без шаблона» и «шаблон не найден
        /// в библиотеке» (для статуса режима IO_LIST).</summary>
        public static List<string> ValidateTypnoMap(ScadaLibraryCatalog? catalog,
            IEnumerable<ScadaPouTypnoBinding>? rows)
        {
            var problems = new List<string>();
            foreach (var r in rows ?? Array.Empty<ScadaPouTypnoBinding>())
            {
                string typno = (r.Typno ?? "").Trim();
                if (typno.Length == 0) continue;
                string tpl = (r.Template ?? "").Trim();
                if (tpl.Length == 0)
                {
                    problems.Add($"{typno}: не указан шаблон библиотеки");
                    continue;
                }
                if (catalog == null) continue;
                var lookup = ResolveTemplate(catalog, tpl);
                if (!lookup.Ok) problems.Add($"{typno}: {lookup.Error}");
            }
            return problems;
        }
    }

    /// <summary>F144: настройки генерации POU по библиотечным шаблонам.</summary>
    public sealed class ScadaPouGenSettings
    {
        /// <summary>Каналы без токена <c>{var}</c> получают марку префиксом
        /// (<c>.IN0</c> → <c>МАРКА.IN0</c>).</summary>
        public bool AutoPrefixChannels { get; set; } = true;

        /// <summary>Включать подписи схемы (GROBJTYPE 1) в генерируемый POU.</summary>
        public bool IncludeLabels { get; set; }

        /// <summary>POU в одном файле; 0 — без ограничения (все POU пары «контроллер × шаблон»).</summary>
        public int PouPerFile { get; set; }
    }

    /// <summary>F144: один экземпляр POU — строка перечня тех.объектов с разрешённым шаблоном.</summary>
    public sealed class ScadaPouEntry
    {
        /// <summary>Марка тех.объекта (имя POU; значение <c>{var}</c>).</summary>
        public string Marka { get; set; } = "";

        /// <summary>Контроллер строки (поле «КОНТРОЛЛЕР»); пусто — «БезКонтроллера».</summary>
        public string Controller { get; set; } = "";

        /// <summary>Библиотечный шаблон, по которому строится POU.</summary>
        public ScadaLibraryTemplate? Template { get; set; }

        /// <summary>Строка перечня тех.объектов (исходные данные).</summary>
        public ScadaTechObjectRow? Row { get; set; }

        public override string ToString() => Marka;
    }

    /// <summary>F144: группа POU одного файла — контроллер + шаблон библиотеки
    /// (раскладка «по контроллерам и по типам шаблонов»).</summary>
    public sealed class ScadaPouFileGroup
    {
        public string Controller { get; set; } = "";
        public string OwnerTypeName { get; set; } = "";
        public string TemplateKey { get; set; } = "";
        public string TemplateName { get; set; } = "";
        public long TemplateId { get; set; }

        public List<ScadaPouEntry> Entries { get; } = new();

        /// <summary>Имя файла без номера: «Контроллер_Тип_Шаблон_N.xml».</summary>
        public string BaseFileName =>
            ScadaPouObjectService.SafeFilePart(Controller, "БезКонтроллера") + "_" +
            ScadaPouObjectService.SafeFilePart(OwnerTypeName, "Тип") + "_" +
            ScadaPouObjectService.SafeFilePart(TemplateName, "tpl" + TemplateId);

        public override string ToString() =>
            $"{(Controller.Length > 0 ? Controller : "БезКонтроллера")} / " +
            $"{OwnerTypeName} / {TemplateName} ({Entries.Count})";
    }

    /// <summary>F144: план генерации POU по перечню тех.объектов — группы файлов,
    /// предупреждения (пропуски, неоднозначные шаблоны) и сборка XML.</summary>
    public sealed class ScadaPouGenResult
    {
        public List<ScadaPouFileGroup> Groups { get; } = new();
        public List<string> Warnings { get; } = new();
        public int RowCount { get; set; }
        public int PouCount { get; set; }
        public int SkippedCount { get; set; }

        public string Summary => $"строк: {RowCount}; POU: {PouCount}; " +
                                 $"пар контроллер×шаблон: {Groups.Count}; пропущено: {SkippedCount}; " +
                                 $"предупреждений: {Warnings.Count}";

        /// <summary>Файлы для записи: имя + XML (<c>BufScadaPOUS</c>). Пагинация —
        /// <see cref="ScadaPouGenSettings.PouPerFile"/> (0 — все POU группы в одном файле).</summary>
        public List<(string FileName, string Xml)> BuildFiles(ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            var files = new List<(string, string)>();
            foreach (var group in Groups)
            {
                if (group.Entries.Count == 0) continue;
                int per = s.PouPerFile > 0 ? s.PouPerFile : group.Entries.Count;
                int seq = 0;
                for (int start = 0; start < group.Entries.Count; start += per)
                {
                    seq++;
                    var pous = group.Entries.Skip(start).Take(per)
                        .Select(e => ScadaLibraryService.BuildOnePouElement(e.Template, e.Marka,
                            e.Template?.OwnerTypeName,
                            p => ScadaPouObjectService.NameOf(p, e.Marka, s.AutoPrefixChannels),
                            p => ScadaPouObjectRules.RenderValue(p.Iv, e.Marka),
                            s.IncludeLabels, e.Marka))
                        .OfType<XElement>()
                        .ToList();
                    string xml = ScadaLibraryService.BuildPousDocument(pous);
                    if (xml.Length == 0) continue;
                    files.Add((group.BaseFileName + "_" + seq + ".xml", xml));
                }
            }
            return files;
        }
    }
}




