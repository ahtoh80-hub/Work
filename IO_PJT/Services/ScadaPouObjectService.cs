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
        /// контроллеру (поле «КОНТРОЛЛЕР») и шаблону библиотеки.
        /// F165: если для классификатора строки включено правило объединения, строки РАЗНЫХ
        /// шаблонов с одинаковым значением общего признака (по умолчанию «Описание») собираются
        /// в одну merged-группу и далее режутся на POU по ключу, а не по «марок на POU».</summary>
        public static ScadaPouGenResult BuildPlan(ScadaLibraryCatalog? catalog,
            IEnumerable<ScadaTechObjectRow>? rows, ScadaPouGenSettings? settings = null,
            IReadOnlyDictionary<string, ScadaPouTemplateSettings>? templateSettings = null)
        {
            var result = new ScadaPouGenResult();
            var global = settings ?? new ScadaPouGenSettings();
            result.InstancesPerPou = Math.Max(1, global.InstancesPerPou);
            // F165: правила объединения — «Классификатор|1|Раскладка|Признак|Порядок|Объектов»
            result.MergeRules.AddRange(ScadaPouMergeRule.ParseList(global.MergeRules, result.Warnings));
            var groups = new Dictionary<string, ScadaPouFileGroup>(StringComparer.OrdinalIgnoreCase);
            var ruleHits = new Dictionary<ScadaPouMergeRule, int>();
            int rowIndex = 0;
            foreach (var row in rows ?? Array.Empty<ScadaTechObjectRow>())
            {
                result.RowCount++;
                rowIndex++;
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
                // F165: объединение — первое включённое правило, подходящее классификатору строки
                var mergeRule = ScadaPouMergeRule.Find(result.MergeRules, row.UserGroup);
                string mergeKey = mergeRule != null ? mergeRule.KeyOf(row) : "";
                if (mergeRule != null && mergeKey.Length == 0)
                {
                    result.Warnings.Add($"{marka}: пустой признак объединения «{mergeRule.KeyFieldTitle}» — " +
                                        "строка собрана обычным POU (пустые значения не объединяются)");
                    mergeRule = null;
                }
                if (mergeRule != null)
                {
                    string classifier = ScadaPouMergeRule.ClassifierOf(row.UserGroup);
                    string mergeGroupKey = controller.ToUpperInvariant() + "||merge||" +
                                           mergeRule.KeyField.ToUpperInvariant() + "||" +
                                           classifier.ToUpperInvariant();
                    if (!groups.TryGetValue(mergeGroupKey, out var merged))
                    {
                        merged = new ScadaPouFileGroup
                        {
                            Controller = controller,
                            TemplateName = "Объединённые объекты",
                            TemplateKey = ScadaPouFileGroup.MergeTemplateKey(classifier),
                            IsMerged = true,
                            MergeRule = mergeRule,
                            Classifier = classifier,
                            // F157: переопределения «по шаблону» к объединению не применяются —
                            // действуют общие «Pou.*» плюс настройки правила
                            Settings = EffectiveSettings(global, null)
                        };
                        merged.Settings!.InstanceLayout = mergeRule.EffectiveLayout;
                        groups[mergeGroupKey] = merged;
                        result.Groups.Add(merged);
                    }
                    merged.Entries.Add(new ScadaPouEntry
                    {
                        Marka = marka,
                        Controller = controller,
                        Template = tpl,
                        Row = row,
                        MergeKey = mergeKey,
                        Classifier = classifier,
                        RowIndex = rowIndex,
                        OrderIndex = mergeRule.OrderIndexOf(row)
                    });
                    ruleHits[mergeRule] = ruleHits.TryGetValue(mergeRule, out int hits) ? hits + 1 : 1;
                    result.RowsMerged++;
                    continue;
                }
                string templateKey = ScadaPouObjectRules.TemplateKey(tpl.OwnerTypeName, tpl.Id);
                string groupKey = controller.ToUpperInvariant() + "||" + templateKey;
                if (!groups.TryGetValue(groupKey, out var group))
                {
                    // F157: у группы свои эффективные настройки — общие «Pou.*» с наложенным
                    // переопределением шаблона (марки в POU, имя, раскладка, страница, ID)
                    group = new ScadaPouFileGroup
                    {
                        Controller = controller,
                        OwnerTypeName = tpl.OwnerTypeName,
                        TemplateKey = templateKey,
                        TemplateName = tpl.Name,
                        TemplateId = tpl.Id,
                        Settings = EffectiveSettings(global, TemplateSettingsOf(templateSettings, templateKey))
                    };
                    groups[groupKey] = group;
                    result.Groups.Add(group);
                }
                group.Entries.Add(new ScadaPouEntry
                {
                    Marka = marka,
                    Controller = controller,
                    Template = tpl,
                    Row = row,
                    Classifier = ScadaPouMergeRule.ClassifierOf(row.UserGroup),
                    RowIndex = rowIndex
                });
            }
            // F165: строки merged-групп — по ключу объединения, затем по «Порядок» правила,
            // затем по номеру строки перечня (устойчиво: одинаковые ключи сохраняют порядок таблицы)
            foreach (var merged in result.Groups.Where(g => g.IsMerged))
            {
                merged.Entries.Sort((a, b) =>
                {
                    int c = string.Compare(a.MergeKey, b.MergeKey, StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                    c = a.OrderIndex.CompareTo(b.OrderIndex);
                    return c != 0 ? c : a.RowIndex.CompareTo(b.RowIndex);
                });
                string names = merged.TemplateNames;
                if (names.Length > 0) merged.TemplateName = "Объединённые: " + ShortTemplates(names);
                int singles = merged.Entries
                    .GroupBy(e => e.MergeKey ?? "", StringComparer.OrdinalIgnoreCase)
                    .Count(g => g.Count() == 1);
                if (singles > 0)
                    result.Warnings.Add($"{merged.Classifier}: ключей из одной строки — {singles} " +
                                        "(объединять нечего, POU получает одну строку)");
            }

            result.Groups.Sort((a, b) =>
            {
                int c = string.Compare(a.Controller, b.Controller, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                // объединённые группы — после обычных групп того же контроллера
                c = a.IsMerged.CompareTo(b.IsMerged);
                if (c != 0) return c;
                c = string.Compare(a.OwnerTypeName, b.OwnerTypeName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.TemplateName, b.TemplateName, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : a.TemplateId.CompareTo(b.TemplateId);
            });
            // F165: включённые правила, под которые не подошла ни одна строка (видно опечатку
            // в классификаторе — молчаливое «не объединилось» ищут долго)
            foreach (var rule in result.MergeRules.Where(r => r.IsActive))
                if (!ruleHits.ContainsKey(rule))
                    result.Warnings.Add($"F165: правило объединения «{rule.Classifier}» — подходящих " +
                                        "строк в перечне нет (проверьте классификатор)");
            // F155: POU считается по N марок в одном POU (при 1 — как раньше: строка = POU);
            // F157: N берётся из эффективных настроек группы (переопределение шаблона);
            // F165: merged-группа режется по ключу объединения, а не по N
            result.PouCount = result.Groups.Sum(g => g.PouCountOfGroup());
            result.MergedPouCount = result.Groups.Where(g => g.IsMerged).Sum(g => g.PouCountOfGroup());
            result.InstancesSummary = InstancesSummaryOf(
                result.Groups.Where(g => !g.IsMerged).ToList(), result.InstancesPerPou);
            result.MergeSummary = result.MergeRules.Count == 0
                ? ""
                : result.RowsMerged == 0
                    ? $"объединение: правил {result.MergeRules.Count}, строк не найдено"
                    : $"объединение: строк {result.RowsMerged} → POU {result.MergedPouCount} " +
                      $"(групп {result.Groups.Count(g => g.IsMerged)})";
            return result;
        }

        /// <summary>F165: имена шаблонов merged-группы для названия группы (не больше трёх,
        /// дальше «…» — иначе имя группы в сводке становится нечитаемым).</summary>
        private static string ShortTemplates(string names)
        {
            var parts = (names ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 3) return string.Join("+", parts);
            return string.Join("+", parts.Take(3)) + "…";
        }


        /// <summary>F157: параметры шаблона по ключу «Тип|ID» (null — переопределений нет).</summary>
        public static ScadaPouTemplateSettings? TemplateSettingsOf(
            IReadOnlyDictionary<string, ScadaPouTemplateSettings>? map, string? templateKey)
        {
            string key = (templateKey ?? "").Trim();
            if (map == null || key.Length == 0) return null;
            return map.TryGetValue(key, out var over) ? over : null;
        }

        /// <summary>F157: как в плане записаны «марки в POU» — одно число, если у всех групп
        /// одинаково, иначе диапазон «по шаблонам (1…4)».</summary>
        private static string InstancesSummaryOf(IReadOnlyList<ScadaPouFileGroup> groups, int global)
        {
            var values = groups.Select(g => Math.Max(1, g.InstancesPerPou))
                .Distinct().OrderBy(v => v).ToList();
            if (values.Count == 0)
                return global > 1 ? $"по {global} марок" : "";
            if (values.Count == 1)
                return values[0] > 1 ? $"по {values[0]} марок" : "";
            return $"марки в POU — по шаблонам ({values[0]}…{values[values.Count - 1]})";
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

        // ================== F154: настройки полного POU (SCADA_TEHOBJ_SETTINGS, префикс «Pou.») ==================

        /// <summary>F154: префикс ключей настроек POU в SCADA_TEHOBJ_SETTINGS. Профиль не
        /// используется: настройки принадлежат базе (шапка Common, базы ID, оформление).</summary>
        public const string GenSettingPrefix = "Pou.";

        /// <summary>F154: ключи настроек POU (имена свойств <see cref="ScadaPouGenSettings"/>).</summary>
        public static readonly string[] GenSettingKeys =
        {
            "FileVersion", "Project", "ControllerTypeName", "ControllerId", "ResourceId",
            "BasePouId", "BasePouNum", "BaseT11Id", "BaseCardId", "IdStride",
            "PouWidth", "PouHeight", "PouDisc", "DropUserGroupRoot", "IncludeLabels", "PouPerFile",
            "InstancesPerPou", "PouNameTemplate", "InstanceLayout", "InstanceColumns",
            "InstanceGapX", "InstanceGapY", "AutoGrowPage",
            "LinkNegative", "LinkUserEdit", "BuiltinNames", "ColorStyles", "CoveredLabelsInBlock",
            // F161: правило текста перекрытых подписей (блок с карточкой / не выводить)
            "CoveredLabelsInCardBlocks", "DropCoveredLabels",
            // F165: правила объединения разных шаблонов одного классификатора на одном POU
            "MergeRules"
        };


        /// <summary>F154: прочитать настройки генерации POU из базы (нет строк — значения по умолчанию).</summary>
        public ScadaPouGenSettings LoadGenSettings()
        {
            var settings = new ScadaPouGenSettings();
            foreach (var kv in LoadGenValues()) ApplyGenSetting(settings, kv.Key, kv.Value);
            return settings;
        }

        /// <summary>F154: сохранить настройки генерации POU (полная замена строк с префиксом «Pou.»).</summary>
        public void SaveGenSettings(ScadaPouGenSettings settings)
        {
            if (!Enabled) throw new InvalidOperationException("База данных не задана");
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
                            $@"DELETE FROM [{Schema.ScadaSettingsTable}]
                               WHERE [Name] LIKE ? AND ([Profile] IS NULL OR [Profile] = '')", cn, tr))
                        {
                            del.CommandTimeout = DbProbe.TimeoutSeconds;
                            OleDbArgs.Add(del, GenSettingPrefix + "%");
                            del.ExecuteNonQuery();
                        }
                        using (var ins = new OleDbCommand(
                            $@"INSERT INTO [{Schema.ScadaSettingsTable}] ([Profile], [Name], [Value])
                               VALUES (?, ?, ?)", cn, tr))
                        {
                            ins.CommandTimeout = DbProbe.TimeoutSeconds;
                            foreach (string key in GenSettingKeys)
                            {
                                ins.Parameters.Clear();
                                OleDbArgs.Add(ins, null);
                                OleDbArgs.Add(ins, GenSettingPrefix + key);
                                OleDbArgs.Add(ins, ReadGenSetting(settings, key));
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
                    return;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F154: строки настроек POU из SCADA_TEHOBJ_SETTINGS (ключ без префикса).</summary>
        private Dictionary<string, string> LoadGenValues()
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Enabled) return values;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT [Name], [Value] FROM [{Schema.ScadaSettingsTable}]
                           WHERE [Name] LIKE ? AND ([Profile] IS NULL OR [Profile] = '')", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, GenSettingPrefix + "%");
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                    {
                        if (rd.IsDBNull(0)) continue;
                        string name = rd.GetString(0);
                        if (!name.StartsWith(GenSettingPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                        values[name.Substring(GenSettingPrefix.Length)] = rd.IsDBNull(1) ? "" : rd.GetString(1);
                    }
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return values;
        }

        private static void ApplyGenSetting(ScadaPouGenSettings s, string key, string value)
        {
            switch (key)
            {
                case "FileVersion": s.FileVersion = value; break;
                case "Project": s.Project = value; break;
                case "ControllerTypeName": s.ControllerTypeName = value; break;
                case "ControllerId": s.ControllerId = value; break;
                case "ResourceId": s.ResourceId = value; break;
                case "BasePouId": s.BasePouId = ParseLongSetting(value, s.BasePouId); break;
                case "BasePouNum": s.BasePouNum = (int)ParseLongSetting(value, s.BasePouNum); break;
                case "BaseT11Id": s.BaseT11Id = ParseLongSetting(value, s.BaseT11Id); break;
                case "BaseCardId": s.BaseCardId = ParseLongSetting(value, s.BaseCardId); break;
                case "IdStride": s.IdStride = ParseLongSetting(value, s.IdStride); break;
                case "PouWidth": s.PouWidth = (int)ParseLongSetting(value, s.PouWidth); break;
                case "PouHeight": s.PouHeight = (int)ParseLongSetting(value, s.PouHeight); break;
                case "PouDisc": s.PouDisc = value; break;
                case "DropUserGroupRoot": s.DropUserGroupRoot = ParseBoolSetting(value, s.DropUserGroupRoot); break;
                case "IncludeLabels": s.IncludeLabels = ParseBoolSetting(value, s.IncludeLabels); break;
                case "PouPerFile": s.PouPerFile = (int)ParseLongSetting(value, s.PouPerFile); break;
                case "InstancesPerPou": s.InstancesPerPou = (int)ParseLongSetting(value, s.InstancesPerPou); break;
                case "PouNameTemplate": s.PouNameTemplate = value; break;
                case "InstanceLayout": s.InstanceLayout = value; break;
                case "InstanceColumns": s.InstanceColumns = (int)ParseLongSetting(value, s.InstanceColumns); break;
                case "InstanceGapX": s.InstanceGapX = (int)ParseLongSetting(value, s.InstanceGapX); break;
                case "InstanceGapY": s.InstanceGapY = (int)ParseLongSetting(value, s.InstanceGapY); break;
                case "AutoGrowPage": s.AutoGrowPage = ParseBoolSetting(value, s.AutoGrowPage); break;
                case "LinkNegative": s.LinkNegative = ParseBoolSetting(value, s.LinkNegative); break;
                case "LinkUserEdit": s.LinkUserEdit = ParseBoolSetting(value, s.LinkUserEdit); break;
                case "BuiltinNames": s.BuiltinNames = value; break;
                case "ColorStyles": s.ColorStyles = value; break;
                case "CoveredLabelsInBlock":
                    s.CoveredLabelsInBlock = ParseBoolSetting(value, s.CoveredLabelsInBlock);
                    break;
                case "CoveredLabelsInCardBlocks":
                    s.CoveredLabelsInCardBlocks = ParseBoolSetting(value, s.CoveredLabelsInCardBlocks);
                    break;
                case "DropCoveredLabels":
                    s.DropCoveredLabels = ParseBoolSetting(value, s.DropCoveredLabels);
                    break;
                case "MergeRules":
                    s.MergeRules = value ?? "";
                    break;
            }
        }


        private static string ReadGenSetting(ScadaPouGenSettings s, string key) => key switch
        {
            "FileVersion" => s.FileVersion ?? "",
            "Project" => s.Project ?? "",
            "ControllerTypeName" => s.ControllerTypeName ?? "",
            "ControllerId" => s.ControllerId ?? "",
            "ResourceId" => s.ResourceId ?? "",
            "BasePouId" => s.BasePouId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "BasePouNum" => s.BasePouNum.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "BaseT11Id" => s.BaseT11Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "BaseCardId" => s.BaseCardId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "IdStride" => s.IdStride.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "PouWidth" => s.PouWidth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "PouHeight" => s.PouHeight.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "PouDisc" => s.PouDisc ?? "",
            "DropUserGroupRoot" => s.DropUserGroupRoot ? "1" : "0",
            "IncludeLabels" => s.IncludeLabels ? "1" : "0",
            "PouPerFile" => s.PouPerFile.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "InstancesPerPou" => s.InstancesPerPou.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "PouNameTemplate" => s.PouNameTemplate ?? "",
            "InstanceLayout" => ScadaInstanceLayout.Normalize(s.InstanceLayout),
            "InstanceColumns" => s.InstanceColumns.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "InstanceGapX" => s.InstanceGapX.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "InstanceGapY" => s.InstanceGapY.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "AutoGrowPage" => s.AutoGrowPage ? "1" : "0",
            "LinkNegative" => s.LinkNegative ? "1" : "0",
            "LinkUserEdit" => s.LinkUserEdit ? "1" : "0",
            "BuiltinNames" => s.BuiltinNames ?? "",
            "ColorStyles" => s.ColorStyles ?? "",
            "CoveredLabelsInBlock" => s.CoveredLabelsInBlock ? "1" : "0",
            "CoveredLabelsInCardBlocks" => s.CoveredLabelsInCardBlocks ? "1" : "0",
            "DropCoveredLabels" => s.DropCoveredLabels ? "1" : "0",
            "MergeRules" => s.MergeRules ?? "",
            _ => ""
        };

        private static long ParseLongSetting(string? value, long fallback) =>
            long.TryParse((value ?? "").Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long parsed) ? parsed : fallback;

        private static bool ParseBoolSetting(string? value, bool fallback)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0) return fallback;
            return text == "1" || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(text, "да", StringComparison.OrdinalIgnoreCase);
        }

        // ================== F157: параметры POU по шаблонам (SCADA_POU_TEMPLATE_SETTINGS) ==================

        /// <summary>F157: переопределяемые «по шаблону» ключи — подмножество <see cref="GenSettingKeys"/>
        /// (шапка Common, палитра стилей, флаги связей остаются свойствами проекта). Имена
        /// совпадают с колонками SCADA_POU_TEMPLATE_SETTINGS.</summary>
        public static readonly string[] TemplateSettingKeys =
        {
            "InstancesPerPou", "PouNameTemplate", "InstanceLayout", "InstanceColumns",
            "InstanceGapX", "InstanceGapY", "AutoGrowPage", "PouWidth", "PouHeight", "PouPerFile",
            "IncludeLabels", "CoveredLabelsInBlock", "CoveredLabelsInCardBlocks", "DropCoveredLabels",
            "BasePouId", "BasePouNum", "BaseT11Id", "BaseCardId", "IdStride"
        };

        /// <summary>F157: SQL чтения таблицы шаблонов (порядок колонок = порядок в
        /// <see cref="ReadTemplateSettings"/>).</summary>
        private static string SelectTemplateSettingsSql => $@"
SELECT [TemplateKey], [TemplateName], [OwnerTypeName], [TemplateId],
       [InstancesPerPou], [PouNameTemplate], [InstanceLayout], [InstanceColumns],
       [InstanceGapX], [InstanceGapY], [AutoGrowPage], [PouWidth], [PouHeight], [PouPerFile],
       [IncludeLabels], [CoveredLabelsInBlock], [CoveredLabelsInCardBlocks], [DropCoveredLabels],
       [BasePouId], [BasePouNum], [BaseT11Id], [BaseCardId], [IdStride]
FROM [{Schema.ScadaPouTemplateSettingsTable}]";

        /// <summary>F157: все строки параметров по шаблонам (пусто — таблица не создана/нет базы).</summary>
        public List<ScadaPouTemplateSettings> LoadTemplateSettings()
        {
            var list = new List<ScadaPouTemplateSettings>();
            if (!Enabled) return list;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(SelectTemplateSettingsSql + " ORDER BY [TemplateKey]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read()) list.Add(ReadTemplateSettings(rd));
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F157: параметры одного шаблона (null — строки нет, всё наследуется).</summary>
        public ScadaPouTemplateSettings? LoadTemplateSettings(string? templateKey)
        {
            string key = (templateKey ?? "").Trim();
            if (!Enabled || key.Length == 0) return null;
            return LoadTemplateSettings().FirstOrDefault(r =>
                string.Equals(r.TemplateKey, key, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>F157: строка таблицы → модель (пустые значения остаются «наследовать»).</summary>
        private static ScadaPouTemplateSettings ReadTemplateSettings(OleDbDataReader rd)
        {
            string Text(int i) => rd.IsDBNull(i) ? "" : rd.GetString(i);
            return new ScadaPouTemplateSettings
            {
                TemplateKey = Text(0),
                TemplateName = Text(1),
                OwnerTypeName = Text(2),
                TemplateIdText = Text(3),
                InstancesPerPouText = Text(4),
                PouNameTemplateText = Text(5),
                InstanceLayoutText = Text(6),
                InstanceColumnsText = Text(7),
                InstanceGapXText = Text(8),
                InstanceGapYText = Text(9),
                AutoGrowPageText = Text(10),
                PouWidthText = Text(11),
                PouHeightText = Text(12),
                PouPerFileText = Text(13),
                IncludeLabelsText = Text(14),
                CoveredLabelsInBlockText = Text(15),
                CoveredLabelsInCardBlocksText = Text(16),
                DropCoveredLabelsText = Text(17),
                BasePouIdText = Text(18),
                BasePouNumText = Text(19),
                BaseT11IdText = Text(20),
                BaseCardIdText = Text(21),
                IdStrideText = Text(22)
            };
        }

        /// <summary>F157: сохранить параметры по шаблонам (полная замена таблицы). Строки без
        /// ключа и строки без единого переопределения не пишутся — «наследовать всё» хранится
        /// как отсутствие строки.</summary>
        public int SaveTemplateSettings(IEnumerable<ScadaPouTemplateSettings>? rows)
        {
            if (!Enabled) throw new InvalidOperationException("База данных не задана");
            var list = (rows ?? Array.Empty<ScadaPouTemplateSettings>())
                .Where(r => !string.IsNullOrWhiteSpace(r.TemplateKey) && r.IsOverridden)
                .GroupBy(r => r.TemplateKey.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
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
                            $"DELETE FROM [{Schema.ScadaPouTemplateSettingsTable}]", cn, tr))
                        {
                            del.CommandTimeout = DbProbe.TimeoutSeconds;
                            del.ExecuteNonQuery();
                        }
                        using (var ins = new OleDbCommand($@"
INSERT INTO [{Schema.ScadaPouTemplateSettingsTable}]
  ([TemplateKey], [TemplateName], [OwnerTypeName], [TemplateId],
   [InstancesPerPou], [PouNameTemplate], [InstanceLayout], [InstanceColumns],
   [InstanceGapX], [InstanceGapY], [AutoGrowPage], [PouWidth], [PouHeight], [PouPerFile],
   [IncludeLabels], [CoveredLabelsInBlock], [CoveredLabelsInCardBlocks], [DropCoveredLabels],
   [BasePouId], [BasePouNum], [BaseT11Id], [BaseCardId], [IdStride])
VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)", cn, tr))
                        {
                            ins.CommandTimeout = DbProbe.TimeoutSeconds;
                            foreach (var r in list)
                            {
                                ins.Parameters.Clear();
                                OleDbArgs.Add(ins, r.TemplateKey.Trim());
                                OleDbArgs.Add(ins, r.TemplateName ?? "");
                                OleDbArgs.Add(ins, r.OwnerTypeName ?? "");
                                OleDbArgs.Add(ins, r.TemplateIdText);
                                OleDbArgs.Add(ins, r.InstancesPerPouText);
                                OleDbArgs.Add(ins, r.PouNameTemplateText);
                                OleDbArgs.Add(ins, r.InstanceLayoutText);
                                OleDbArgs.Add(ins, r.InstanceColumnsText);
                                OleDbArgs.Add(ins, r.InstanceGapXText);
                                OleDbArgs.Add(ins, r.InstanceGapYText);
                                OleDbArgs.Add(ins, r.AutoGrowPageText);
                                OleDbArgs.Add(ins, r.PouWidthText);
                                OleDbArgs.Add(ins, r.PouHeightText);
                                OleDbArgs.Add(ins, r.PouPerFileText);
                                OleDbArgs.Add(ins, r.IncludeLabelsText);
                                OleDbArgs.Add(ins, r.CoveredLabelsInBlockText);
                                OleDbArgs.Add(ins, r.CoveredLabelsInCardBlocksText);
                                OleDbArgs.Add(ins, r.DropCoveredLabelsText);
                                OleDbArgs.Add(ins, r.BasePouIdText);
                                OleDbArgs.Add(ins, r.BasePouNumText);
                                OleDbArgs.Add(ins, r.BaseT11IdText);
                                OleDbArgs.Add(ins, r.BaseCardIdText);
                                OleDbArgs.Add(ins, r.IdStrideText);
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

        /// <summary>F157: удалить параметры шаблонов («сбросить к общим»); возвращает число
        /// удалённых строк.</summary>
        public int DeleteTemplateSettings(IEnumerable<string>? templateKeys)
        {
            if (!Enabled) throw new InvalidOperationException("База данных не задана");
            var keys = (templateKeys ?? Array.Empty<string>())
                .Select(k => (k ?? "").Trim())
                .Where(k => k.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (keys.Count == 0) return 0;
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    int removed = 0;
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        foreach (string key in keys)
                        {
                            using var del = new OleDbCommand(
                                $"DELETE FROM [{Schema.ScadaPouTemplateSettingsTable}] WHERE [TemplateKey] = ?",
                                cn, tr);
                            del.CommandTimeout = DbProbe.TimeoutSeconds;
                            OleDbArgs.Add(del, key);
                            removed += del.ExecuteNonQuery();
                        }
                        tr.Commit();
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                        throw;
                    }
                    return removed;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F157: наложить переопределения шаблона на настройки генерации (только
        /// непустые значения; вне допустимых границ — приводятся к допустимым).</summary>
        public static void ApplyTemplateSettings(ScadaPouGenSettings target, ScadaPouTemplateSettings? template)
        {
            if (target == null || template == null) return;
            if (template.InstancesPerPouText.Length > 0)
                target.InstancesPerPou = (int)Math.Max(1, Math.Min(64,
                    ParseLongSetting(template.InstancesPerPouText, target.InstancesPerPou)));
            if (template.PouNameTemplateText.Length > 0)
                target.PouNameTemplate = template.PouNameTemplateText;
            if (template.InstanceLayoutText.Length > 0)
                target.InstanceLayout = ScadaInstanceLayout.Normalize(template.InstanceLayoutText);
            if (template.InstanceColumnsText.Length > 0)
                target.InstanceColumns = (int)Math.Max(1,
                    ParseLongSetting(template.InstanceColumnsText, target.InstanceColumns));
            if (template.InstanceGapXText.Length > 0)
                target.InstanceGapX = (int)Math.Max(0,
                    ParseLongSetting(template.InstanceGapXText, target.InstanceGapX));
            if (template.InstanceGapYText.Length > 0)
                target.InstanceGapY = (int)Math.Max(0,
                    ParseLongSetting(template.InstanceGapYText, target.InstanceGapY));
            if (template.AutoGrowPageText.Length > 0)
                target.AutoGrowPage = ParseBoolSetting(template.AutoGrowPageText, target.AutoGrowPage);
            if (template.PouWidthText.Length > 0)
                target.PouWidth = (int)Math.Max(0, ParseLongSetting(template.PouWidthText, target.PouWidth));
            if (template.PouHeightText.Length > 0)
                target.PouHeight = (int)Math.Max(0, ParseLongSetting(template.PouHeightText, target.PouHeight));
            if (template.PouPerFileText.Length > 0)
                target.PouPerFile = (int)Math.Max(0, ParseLongSetting(template.PouPerFileText, target.PouPerFile));
            if (template.IncludeLabelsText.Length > 0)
                target.IncludeLabels = ParseBoolSetting(template.IncludeLabelsText, target.IncludeLabels);
            if (template.CoveredLabelsInBlockText.Length > 0)
                target.CoveredLabelsInBlock = ParseBoolSetting(template.CoveredLabelsInBlockText,
                    target.CoveredLabelsInBlock);
            if (template.CoveredLabelsInCardBlocksText.Length > 0)
                target.CoveredLabelsInCardBlocks = ParseBoolSetting(template.CoveredLabelsInCardBlocksText,
                    target.CoveredLabelsInCardBlocks);
            if (template.DropCoveredLabelsText.Length > 0)
                target.DropCoveredLabels = ParseBoolSetting(template.DropCoveredLabelsText,
                    target.DropCoveredLabels);
            if (template.BasePouIdText.Length > 0)
                target.BasePouId = ParseLongSetting(template.BasePouIdText, target.BasePouId);
            if (template.BasePouNumText.Length > 0)
                target.BasePouNum = (int)ParseLongSetting(template.BasePouNumText, target.BasePouNum);
            if (template.BaseT11IdText.Length > 0)
                target.BaseT11Id = ParseLongSetting(template.BaseT11IdText, target.BaseT11Id);
            if (template.BaseCardIdText.Length > 0)
                target.BaseCardId = ParseLongSetting(template.BaseCardIdText, target.BaseCardId);
            if (template.IdStrideText.Length > 0)
                target.IdStride = Math.Max(1, ParseLongSetting(template.IdStrideText, target.IdStride));
        }

        /// <summary>F157: эффективные настройки генерации — копия общих с наложенными
        /// переопределениями шаблона (общие настройки окна не меняются).</summary>
        public static ScadaPouGenSettings EffectiveSettings(ScadaPouGenSettings? global,
            ScadaPouTemplateSettings? template)
        {
            var settings = (global ?? new ScadaPouGenSettings()).Clone();
            ApplyTemplateSettings(settings, template);
            return settings;
        }

        /// <summary>F157: параметры шаблонов, разложенные по ключу «Тип|ID» (для генерации).</summary>
        public static Dictionary<string, ScadaPouTemplateSettings> ByTemplateKey(
            IEnumerable<ScadaPouTemplateSettings>? rows)
        {
            var map = new Dictionary<string, ScadaPouTemplateSettings>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows ?? Array.Empty<ScadaPouTemplateSettings>())
            {
                string key = (row.TemplateKey ?? "").Trim();
                if (key.Length > 0) map[key] = row;
            }
            return map;
        }

    }

    /// <summary>F144: настройки генерации POU по библиотечным шаблонам.
    /// F154: добавлены параметры полного POU SCADA — шапка файла (<c>Common</c>), базы ID,
    /// размеры страницы POU, классификатор карточек, имена встроенных блоков и цветовые стили.</summary>
    public sealed class ScadaPouGenSettings
    {
        /// <summary>Каналы без токена <c>{var}</c> получают марку префиксом
        /// (<c>.IN0</c> → <c>МАРКА.IN0</c>).</summary>
        public bool AutoPrefixChannels { get; set; } = true;

        /// <summary>Включать подписи схемы (GROBJTYPE 1) в генерируемый POU.</summary>
        public bool IncludeLabels { get; set; } = true;

        /// <summary>POU в одном файле; 0 — без ограничения (все POU пары «контроллер × шаблон»).</summary>
        public int PouPerFile { get; set; }

        // ================== F155: несколько марок в одном POU ==================

        /// <summary>Сколько РАЗНЫХ марок (строк перечня одной пары «контроллер × шаблон»)
        /// объединять в один POU; 1 — прежнее поведение (строка = POU).</summary>
        public int InstancesPerPou { get; set; } = 1;

        /// <summary>Шаблон имени POU (токены <see cref="ScadaPouNameRules"/>); пусто — как в F154:
        /// марка, а при нескольких марках — марки через «+».</summary>
        public string PouNameTemplate { get; set; } = "";

        /// <summary>Раскладка экземпляров внутри POU: «Вертикально» / «Горизонтально» / «Сетка».</summary>
        public string InstanceLayout { get; set; } = ScadaInstanceLayout.Vertical;

        /// <summary>Столбцов в раскладке «Сетка».</summary>
        public int InstanceColumns { get; set; } = 2;

        /// <summary>Зазор между экземплярами по X (раскладки «Горизонтально» и «Сетка»).</summary>
        public int InstanceGapX { get; set; } = 100;

        /// <summary>Зазор между экземплярами по Y (раскладки «Вертикально» и «Сетка»).</summary>
        public int InstanceGapY { get; set; } = 100;

        /// <summary>Считать страницу POU (<c>PARAMS/@WIDTH,@HEIGHT</c>) под раскладку нескольких
        /// марок; выключено — размеры из настроек, экземпляры могут выйти за страницу (предупреждение).</summary>
        public bool AutoGrowPage { get; set; } = true;

        // ================== F154: шапка файла (Common) ==================

        /// <summary>Версия формата проекта SCADA (<c>Common/@VER</c>).</summary>
        public string FileVersion { get; set; } = "29";

        /// <summary>Путь проекта SCADA (<c>Common/@Project</c>).</summary>
        public string Project { get; set; } = @"C:\_ScadaV\DB\Sinopec\SCADABD.GDB";

        /// <summary>Тип контроллера (<c>Common/@ControllerTypeName</c>).</summary>
        public string ControllerTypeName { get; set; } = "TENIX-CPU850";

        /// <summary>ID контроллера (<c>Common/@ControllerID</c>).</summary>
        public string ControllerId { get; set; } = "227897";

        /// <summary>ID ресурса (<c>Common/@ResuorceID</c> — орфография SCADA сохранена).</summary>
        public string ResourceId { get; set; } = "657";

        // ================== F154: ID (условные, уникальные в пределах файла) ==================

        /// <summary>Первый ID POU (<c>OnePOU/@ID</c>).</summary>
        public long BasePouId { get; set; } = 20000;

        /// <summary>Первый номер POU (<c>OnePOU/@POUNum</c>).</summary>
        public int BasePouNum { get; set; } = 1;

        /// <summary>Первый ID элементов схемы (блоки/связи/подписи — <c>T11ID</c>).</summary>
        public long BaseT11Id { get; set; } = 20000000;

        /// <summary>Первый ID карточек (<c>ISACARDSINFO/@ID</c>, он же <c>cardId</c> блоков).</summary>
        public long BaseCardId { get; set; } = 900000;

        /// <summary>Шаг ID между POU файла (на один POU уходит до 40 ID элементов и до 100 карточек).</summary>
        public long IdStride { get; set; } = 1000;

        // ================== F154: страница POU и оформление ==================

        /// <summary>Ширина страницы POU (<c>PARAMS/@WIDTH</c>); 0 — из шаблона.</summary>
        public int PouWidth { get; set; } = 2000;

        /// <summary>Высота страницы POU (<c>PARAMS/@HEIGHT</c>); 0 — из шаблона.</summary>
        public int PouHeight { get; set; } = 2000;

        /// <summary>Окончание <c>OnePOU/@Disc</c> (в выгрузке SCADA пусто).</summary>
        public string PouDisc { get; set; } = "";

        /// <summary>Отбрасывать первый сегмент классификатора, если это «[ВСЕ]»:
        /// «[ВСЕ]\РСУ\EBSM\DVG0033-01» → «РСУ␈EBSM␈DVG0033-01».</summary>
        public bool DropUserGroupRoot { get; set; } = true;

        /// <summary>Имена встроенных (служебных) блоков по <c>IsaObjId</c> — «-33=OR;-12=AND;…»
        /// (в библиотеке их имён нет: у примитивов GROBJTYPE 35 пустой TYPENAME).</summary>
        public string BuiltinNames { get; set; } = ScadaPouFileBuilder.DefaultBuiltinNames;

        /// <summary>F156: записи палитры цветовых стилей проекта (<c>&lt;rec ID Name Color/&gt;</c>).
        /// Пусто — берётся палитра из открытой библиотеки (там <c>COLORSTYLES</c> есть: в
        /// «Библиотека.xml» 31 запись); заполненное поле имеет приоритет и дополняет палитру
        /// библиотеки. Без палитры ссылки <c>0x20000000|(ID−1)</c> не разрешаются — SCADA
        /// красит подписи красным.</summary>
        public string ColorStyles { get; set; } = "";

        /// <summary>F156.2: текст подписи, лежащей внутри блока, дополнительно писать в сам блок
        /// (<c>Params/@T11Text</c>). В POU блоки (FBD) рисуются поверх графики <c>GrObj</c>,
        /// поэтому такая подпись не читается; координаты при этом не меняются.
        /// F161: у блока с карточкой так писать нельзя — см. <see cref="CoveredLabelsInCardBlocks"/>.</summary>
        public bool CoveredLabelsInBlock { get; set; }

        /// <summary>F161: разрешить перенос текста перекрытой подписи в блок, у которого ЕСТЬ
        /// карточка. По умолчанию запрещено: в SCADA тег карточки = UPPER(card.Info) + T11Text
        /// (F109), поэтому легенда в <c>T11Text</c> блока FCOM16 меняет имя тега и может испортить
        /// импорт. Включать только после проверки импорта пробного файла.</summary>
        public bool CoveredLabelsInCardBlocks { get; set; }

        /// <summary>F161: не выводить в POU подписи, целиком перекрытые блоком, — они всё равно
        /// не видны (слой FBD выше графики), поэтому файл можно не загромождать. Текст в блок при
        /// этом не переносится: подпись просто отсутствует.</summary>
        public bool DropCoveredLabels { get; set; }

        /// <summary>Значение <c>Link/@Negative</c> для новых связей (в выгрузке SCADA — false).</summary>
        public bool LinkNegative { get; set; }

        /// <summary>Значение <c>Link/@UserEdit</c> для новых связей (в выгрузке SCADA — false).</summary>
        public bool LinkUserEdit { get; set; }

        // ================== F165: объединение разных шаблонов одного классификатора ==================

        /// <summary>Правила объединения строк одного классификатора на одном POU (даже если строки
        /// ссылаются на разные шаблоны), по строке на правило:
        /// <c>Классификатор|1|Горизонтально|DISC|main;reserve|0</c> — «включено», раскладка,
        /// признак объединения, порядок (подстроки марок), объектов в POU. Хранится в
        /// SCADA_TEHOBJ_SETTINGS (ключ <c>Pou.MergeRules</c>, MEMO). Разбор и проверка —
        /// <see cref="ScadaPouMergeRule.ParseList"/>.</summary>
        public string MergeRules { get; set; } = "";


        /// <summary>F157: копия настроек — переопределения шаблона накладываются на копию,
        /// общие настройки окна не меняются.</summary>
        public ScadaPouGenSettings Clone() => (ScadaPouGenSettings)MemberwiseClone();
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

        /// <summary>F165: значение общего признака (ключ объединения) — строки с одинаковым
        /// ключом одного классификатора собираются в один POU. Пусто — обычная строка.</summary>
        public string MergeKey { get; set; } = "";

        /// <summary>F165: классификатор строки (последний сегмент USERGROUP).</summary>
        public string Classifier { get; set; } = "";

        /// <summary>F165: номер строки в перечне (1…N) — порядок по умолчанию.</summary>
        public int RowIndex { get; set; }

        /// <summary>F165: позиция по настройке «Порядок» правила (None — после настроенных,
        /// в порядке перечня).</summary>
        public int OrderIndex { get; set; } = ScadaPouMergeRule.NoOrder;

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

        // ================== F165: объединение разных шаблонов одного классификатора ==================

        /// <summary>Группа собрана по правилу объединения (строки РАЗНЫХ шаблонов одного
        /// классификатора): один POU на значение общего признака.</summary>
        public bool IsMerged { get; set; }

        /// <summary>Правило, по которому собрана merged-группа (null — обычная группа).</summary>
        public ScadaPouMergeRule? MergeRule { get; set; }

        /// <summary>Классификатор merged-группы (последний сегмент USERGROUP).</summary>
        public string Classifier { get; set; } = "";

        /// <summary>Ключ шаблона merged-группы в плане: «merge:Классификатор» — в таблице
        /// параметров по шаблонам (F157) такой ключ отсутствует, поэтому действуют общие
        /// настройки «Pou.*» и настройки правила.</summary>
        public const string MergeTemplateKeyPrefix = "merge:";

        /// <summary>Ключ шаблона merged-группы по классификатору.</summary>
        public static string MergeTemplateKey(string? classifier) =>
            MergeTemplateKeyPrefix + (classifier ?? "").Trim();

        /// <summary>Сколько разных шаблонов объединено в группе (в POU попадут блоки всех).</summary>
        public int TemplateCount => Entries
            .Select(e => e.Template == null
                ? ""
                : ScadaPouObjectRules.TemplateKey(e.Template.OwnerTypeName, e.Template.Id))
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        /// <summary>Имена шаблонов группы через «+» (для сводки и предупреждений).</summary>
        public string TemplateNames => string.Join("+", Entries
            .Select(e => (e.Template?.Name ?? "").Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));


        /// <summary>F157: эффективные настройки POU группы (общие «Pou.*» + переопределение
        /// шаблона; сборка использует их, а не настройки окна). Заполняет BuildPlan; у групп,
        /// созданных вручную (предпросмотр), null — берутся общие + параметры шаблона.</summary>
        public ScadaPouGenSettings? Settings { get; set; }

        /// <summary>F157: сколько марок этого шаблона в одном POU (эффективное значение).</summary>
        public int InstancesPerPou => Math.Max(1, Settings?.InstancesPerPou ?? 1);

        public List<ScadaPouEntry> Entries { get; } = new();

        /// <summary>F155: нарезка строк группы на POU по N марок (последний POU может быть
        /// неполным — добора из другого шаблона нет: POU собирается только из одного шаблона).
        /// F165: в merged-группе нарезка идёт по ключу объединения (значению общего признака),
        /// а N общего «марок на POU» не применяется — иначе один объект классификатора
        /// (например <c>1120-PZIA-22104 main+reserve</c>) разъехался бы по разным POU.</summary>
        public IEnumerable<List<ScadaPouEntry>> PouChunks(int instancesPerPou) =>
            IsMerged ? MergeChunks() : InstanceChunks(instancesPerPou);

        /// <summary>F155: нарезка по N марок (обычные группы «контроллер × шаблон»).</summary>
        private IEnumerable<List<ScadaPouEntry>> InstanceChunks(int instancesPerPou)
        {
            int per = Math.Max(1, instancesPerPou);
            for (int start = 0; start < Entries.Count; start += per)
                yield return Entries.GetRange(start, Math.Min(per, Entries.Count - start));
        }

        /// <summary>F165: нарезка merged-группы — все соседние строки с одинаковым ключом
        /// объединения в один POU (строки группы уже отсортированы по ключу и порядку правила);
        /// «Объектов в POU» правила > 0 режет длинный ключ на части.</summary>
        public IEnumerable<List<ScadaPouEntry>> MergeChunks()
        {
            int cap = MergeRule?.CapPerPou ?? 0;
            int index = 0;
            while (index < Entries.Count)
            {
                string key = Entries[index].MergeKey ?? "";
                var chunk = new List<ScadaPouEntry>();
                while (index < Entries.Count &&
                       string.Equals(Entries[index].MergeKey ?? "", key, StringComparison.OrdinalIgnoreCase))
                {
                    chunk.Add(Entries[index]);
                    index++;
                    if (cap > 0 && chunk.Count >= cap) break;
                }
                yield return chunk;
            }
        }

        /// <summary>F165: число POU группы с учётом объединения (merged — по ключам).</summary>
        public int PouCountOfGroup() =>
            IsMerged ? MergeChunks().Count() : PouCountOf(Entries.Count, InstancesPerPou);


        /// <summary>F155: число POU группы при N марок в одном POU (0 строк — 0 POU).</summary>
        public static int PouCountOf(int entryCount, int instancesPerPou)
        {
            int per = Math.Max(1, instancesPerPou);
            return entryCount <= 0 ? 0 : (entryCount + per - 1) / per;
        }

        /// <summary>Имя файла без номера: «Контроллер_Тип_Шаблон_N.xml»; F165: у merged-группы —
        /// «Контроллер_Объединенные_Классификатор_N.xml» (видно, что файл собран по правилу
        /// объединения, а не по одному шаблону).</summary>
        public string BaseFileName => IsMerged
            ? ScadaPouObjectService.SafeFilePart(Controller, "БезКонтроллера") + "_Объединенные_" +
              ScadaPouObjectService.SafeFilePart(Classifier, "классификатор")
            : ScadaPouObjectService.SafeFilePart(Controller, "БезКонтроллера") + "_" +
              ScadaPouObjectService.SafeFilePart(OwnerTypeName, "Тип") + "_" +
              ScadaPouObjectService.SafeFilePart(TemplateName, "tpl" + TemplateId);

        public override string ToString() =>
            $"{(Controller.Length > 0 ? Controller : "БезКонтроллера")} / " +
            (IsMerged ? $"объединение {Classifier} ({Entries.Count})"
                      : $"{OwnerTypeName} / {TemplateName} ({Entries.Count})");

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

        /// <summary>F155: сколько марок объединено в один POU (1 — строка = POU).</summary>
        public int InstancesPerPou { get; set; } = 1;

        /// <summary>F157: как записаны «марки в POU» в сводке (при настройке по шаблонам —
        /// диапазон «марки в POU — по шаблонам (1…4)»; пусто — как в F155).</summary>
        public string InstancesSummary { get; set; } = "";

        // ================== F165: объединение разных шаблонов одного классификатора ==================

        /// <summary>Разобранные правила объединения (Pou.MergeRules).</summary>
        public List<ScadaPouMergeRule> MergeRules { get; } = new();

        /// <summary>Сколько строк перечня ушло в объединённые POU.</summary>
        public int RowsMerged { get; set; }

        /// <summary>Сколько POU собрано по правилам объединения.</summary>
        public int MergedPouCount { get; set; }

        /// <summary>Строка сводки по объединению (пусто — правил нет/не сработали).</summary>
        public string MergeSummary { get; set; } = "";

        public string Summary => $"строк: {RowCount}; POU: {PouCount}" +
                                 (InstancesSummary.Length > 0 ? $" ({InstancesSummary})" : "") +
                                 $"; пар контроллер×шаблон: {Groups.Count}; пропущено: {SkippedCount}; " +
                                 $"предупреждений: {Warnings.Count}" +
                                 (MergeSummary.Length > 0 ? $"; {MergeSummary}" : "");


        /// <summary>Файлы для записи: имя + XML (<c>BufScadaPOUS</c>). Пагинация —
        /// <see cref="ScadaPouGenSettings.PouPerFile"/> (0 — все POU группы в одном файле).</summary>
        public List<(string FileName, string Xml)> BuildFiles(ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            var files = new List<(string, string)>();
            foreach (var group in Groups)
            {
                if (group.Entries.Count == 0) continue;
                // F165: объединённый POU (разные шаблоны на одной странице) собирает только
                // полная сборка ScadaPouFileBuilder.Build — здесь шаблон один на строку
                if (group.IsMerged)
                {
                    Warnings.Add($"F165: объединённая группа «{group.Classifier}» пропущена — " +
                                 "используйте ScadaPouFileBuilder.Build (полная сборка POU)");
                    continue;
                }
                // F157: настройки группы (общие + переопределение шаблона); явно переданные
                // настройки приоритетнее (легаси-путь F144: BuildFiles(settings))
                var gs = settings ?? group.Settings ?? s;
                int per = gs.PouPerFile > 0 ? gs.PouPerFile : group.Entries.Count;
                int seq = 0;
                for (int start = 0; start < group.Entries.Count; start += per)
                {
                    seq++;
                    var pous = group.Entries.Skip(start).Take(per)
                        .Select(e => ScadaLibraryService.BuildOnePouElement(e.Template, e.Marka,
                            e.Template?.OwnerTypeName,
                            p => ScadaPouObjectService.NameOf(p, e.Marka, gs.AutoPrefixChannels),
                            p => ScadaPouObjectRules.RenderValue(p.Iv, e.Marka),
                            gs.IncludeLabels, e.Marka))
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




