using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 42. F144: объекты шаблонов библиотеки, {var}-кодификация, генерация POU ============

        /// <summary>F144: именованные объекты библиотечных шаблонов (<c>[TEXT]</c> каналов,
        /// константы, вызовы ФБ, подписи), правило <c>{var}</c> → Марка, авто-префикс каналов,
        /// разрешение шаблона по полю «Шаблон», привязки объектов (scope pouobj), TYPNO → шаблон
        /// и раскладка файлов по контроллерам и шаблонам.</summary>
        private static void Test42_F144PouObjects()
        {
            Log("=== Тест 42: F144 — объекты шаблонов библиотеки и генерация POU ===");
            Test42Rules();
            Test42Collect();
            Test42Resolve();
            Test42Generation();
            Test42Storage();
            Test42UiAndDocs();
        }

        // ---------- правила {var} ----------

        private static void Test42Rules()
        {
            Check(ScadaPouObjectRules.HasVarToken("{var}_FCOM"), "F144: токен {var} распознан");
            Check(ScadaPouObjectRules.HasVarToken("{Var}"), "F144: регистр токена не важен ({Var})");
            Check(!ScadaPouObjectRules.HasVarToken(".IN0"), "F144: имя канала без токена");
            Check(!ScadaPouObjectRules.HasVarToken(""), "F144: пустое имя — токена нет");

            Check(ScadaPouObjectRules.Substitute("{var}_FCOM", "_МАРКА") == "_МАРКА_FCOM",
                "F144: {var}_FCOM → МАРКА_FCOM");
            Check(ScadaPouObjectRules.Substitute("{VAR}.Busy", "_M1") == "_M1.Busy",
                "F144: подстановка в имени с точкой (регистр токена)");
            Check(ScadaPouObjectRules.Substitute("{var}_FCOM", "") == "{var}_FCOM",
                "F144: без марки токен сохраняется");

            Check(ScadaPouObjectRules.RenderName("{var}_FCOM", "31", "_M1", true) == "_M1_FCOM",
                "F144: имя объекта с токеном — только подстановка");
            Check(ScadaPouObjectRules.RenderName(".IN0", "31", "_M1", true) == "_M1.IN0",
                "F144: канал без токена — марка префиксом (авто-префикс вкл.)");
            Check(ScadaPouObjectRules.RenderName(".IN0", "31", "_M1", false) == ".IN0",
                "F144: авто-префикс выключен — имя канала как в шаблоне");
            Check(ScadaPouObjectRules.RenderName("T#200ms", "34", "_M1", true) == "T#200ms",
                "F144: константа не переименовывается");
            Check(ScadaPouObjectRules.RenderName("FCOM8", "37", "_M1", true) == "FCOM8",
                "F144: вызов ФБ не переименовывается");
            Check(ScadaPouObjectRules.RenderName(".IN0", "31", "_M1", false, "_X") == ".IN0_X",
                "F144: окончание имени из маппинга");
            Check(ScadaPouObjectRules.RenderName("", "31", "_M1", true) == "",
                "F144: безымянный канал не получает марку вместо имени");

            Check(ScadaPouObjectRules.IsChannel("31") && !ScadaPouObjectRules.IsChannel("34"),
                "F144: канал определяется по GROBJTYPE 31");
            Check(ScadaPouObjectRules.IsValueKind("31") && ScadaPouObjectRules.IsValueKind("34") &&
                  ScadaPouObjectRules.IsValueKind("1") && !ScadaPouObjectRules.IsValueKind("37"),
                "F144: значение задаётся каналам, константам и подписям");
            Check(ScadaPouObjectRules.KindOf("37") == "вызов ФБ" &&
                  ScadaPouObjectRules.KindOf("34") == "константа",
                "F144: виды объектов названы по-русски");
            Check(ScadaPouObjectRules.TemplateKey("AVR_D", 1316) == "AVR_D|1316",
                "F144: ключ шаблона «Тип|ID»");
            Check(ScadaPouObjectSource.Normalize("io_list") == ScadaPouObjectSource.IoList &&
                  ScadaPouObjectSource.Normalize("") == ScadaPouObjectSource.Var,
                "F144: источник привязки нормализуется");

            var obj = new ScadaPouObject { Var = ".IN0", GroBjType = "31", Marka = "_M1" };
            Check(obj.NamePreview == "_M1.IN0", "F144: предпросмотр имени канала с маркой");
            obj.Source = ScadaPouObjectSource.IoList;
            obj.IoColumn = "M_DcsTag";
            Check(obj.ValuePreview == "⟵ M_DcsTag" && obj.BindingText == "IO_LIST: M_DcsTag",
                "F144: предпросмотр значения из колонки IO_LIST");
            obj.Literal = "{var}_IV";
            Check(obj.ValuePreview == "_M1_IV", "F144: значение-шаблон с подстановкой марки");
        }

        // ---------- извлечение объектов шаблона ----------

        /// <summary>F144: примитив схемы с <c>[TEXT]</c> (канал/константа/подпись/вызов).</summary>
        private static ScadaSchemePrimitive Prim42(long id, string groBjType, string text, int y = 0,
            long cardId = 0)
        {
            var p = new ScadaSchemePrimitive
            {
                Id = id,
                GroBjType = groBjType,
                PageId = 1,
                X = 0,
                Y = y,
                CardId = cardId,
                Params = "[TEXT]=" + text,
                Values = ScadaSchemeParams.Parse("[TEXT]=" + text)
            };
            if (groBjType == "37")
            {
                p.TypeName = text;
                p.LibName = "TACSfbl";
            }
            return p;
        }

        /// <summary>F144: шаблон библиотеки с набором объектов (канал, {var}-канал, константа,
        /// вызов ФБ, подпись и соединение).</summary>
        private static ScadaLibraryTemplate Template42(long id, string name, string typeName,
            long ownerTypeId = 1)
        {
            var t = new ScadaLibraryTemplate
            {
                Id = id, Name = name, OwnerTypeId = ownerTypeId, OwnerTypeName = typeName,
                IsDefault = true
            };
            t.Primitives.Add(Prim42(100, "31", ".IN0", y: 10, cardId: 100));
            t.Primitives.Add(Prim42(101, "31", ".IN0", y: 12, cardId: 101)); // повтор того же имени
            t.Primitives.Add(Prim42(102, "31", "{var}_FCOM", y: 5, cardId: 102));
            t.Primitives.Add(Prim42(103, "34", "T#200ms", y: 20));
            t.Primitives.Add(Prim42(104, "37", "FCOM8", y: 30));
            t.Primitives.Add(Prim42(105, "1", "Подпись {var}", y: 40));
            t.Primitives.Add(new ScadaSchemePrimitive
            {
                Id = 106, GroBjType = "20", PageId = 1,
                Params = "[FP]=102|False|Stat\r\n[LP]=100|False|IN",
                Values = ScadaSchemeParams.Parse("[FP]=102|False|Stat\r\n[LP]=100|False|IN")
            });
            return t;
        }

        private static void Test42Collect()
        {
            var template = Template42(11, "AVR", "AVR_D");
            var objects = ScadaPouObjectService.Collect(template);
            var names = objects.Select(o => o.Var).ToList();
            foreach (var n in names) Log("F144 объект: " + n);
            Check(objects.Count == 5,
                $"F144: объекты шаблона — каналы/константа/вызов/подпись без соединения ({objects.Count})");
            Check(objects.Count > 0 && objects[0].Var == "{var}_FCOM",
                "F144: порядок объектов — страница, Y, X (канал с {var} первым)");
            var in0 = objects.FirstOrDefault(o => o.Var == ".IN0");
            Check(in0 != null && in0.Occurrences == 2,
                "F144: повторяющиеся имена агрегируются счётчиком");
            var varObj = objects.FirstOrDefault(o => o.Var == "{var}_FCOM");
            Check(varObj != null && varObj.HasVarToken && varObj.TemplateKey == "AVR_D|11",
                "F144: объект с токеном и ключом шаблона «Тип|ID»");
            Check(objects.Any(o => o.Kind == "константа" && !o.HasVarToken) &&
                  objects.Any(o => o.Kind == "вызов ФБ" && !o.IsChannel),
                "F144: константа и вызов ФБ распознаны по виду");
            Check(ScadaPouObjectService.Collect(template, includeLabels: false).Count == 4,
                "F144: подписи можно исключить из перечня");
            Check(objects.All(o => o.Source == ScadaPouObjectSource.Var),
                "F144: по умолчанию источник объектов — «{var}»");

            Check(ScadaPouObjectService.ObjectText(Prim42(1, "31", "")) == "",
                "F144: безымянный канал не получает имя из CardId");
            Check(ScadaPouObjectService.CallTypeOf(Prim42(2, "37", "FCOM8")) == "TACSfbl.FCOM8",
                "F144: что вызывает объект — LIBNAME.TYPENAME");
            var summary = ScadaPouObjectService.SummaryOf(objects);
            Check(summary.Contains("объектов: 5") && summary.Contains("с {var}: 2"),
                "F144: сводка по перечню объектов");
        }

        // ---------- шаблон по полю «Шаблон» ----------

        /// <summary>F144: каталог-минимум: AVR_D (шаблоны «AVR» ID 11 и «Простой» ID 12)
        /// и DDIF («Простой» ID 21) — имя «Простой» неоднозначно, как в реальной библиотеке.</summary>
        private static ScadaLibraryCatalog Catalog42()
        {
            var cat = new ScadaLibraryCatalog();
            var group = new ScadaLibraryGroup { Id = 1, Name = "Тех.объекты" };
            cat.Groups.Add(group);

            var avrTpl11 = Template42(11, "AVR", "AVR_D", ownerTypeId: 1);
            var avrTpl12 = Template42(12, "Простой", "AVR_D", ownerTypeId: 1);
            avrTpl12.IsDefault = false;
            var ddifTpl21 = Template42(21, "Простой", "DDIF", ownerTypeId: 2);

            var avr = new ScadaLibraryType { Id = 1, Name = "AVR_D", DefPouId = 11 };
            avr.Templates.Add(avrTpl11);
            avr.Templates.Add(avrTpl12);
            var ddif = new ScadaLibraryType { Id = 2, Name = "DDIF", DefPouId = 21 };
            ddif.Templates.Add(ddifTpl21);

            group.Types.Add(avr);
            group.Types.Add(ddif);
            cat.Types.Add(avr);
            cat.Types.Add(ddif);
            cat.Templates.Add(avrTpl11);
            cat.Templates.Add(avrTpl12);
            cat.Templates.Add(ddifTpl21);
            return cat;
        }

        private static void Test42Resolve()
        {
            var cat = Catalog42();

            var exact = ScadaPouObjectService.ResolveTemplate(cat, "AVR_D|Простой");
            Check(exact.Template?.Id == 12, "F144: «Тип|Шаблон» выбирает шаблон точно");

            var byId = ScadaPouObjectService.ResolveTemplate(cat, "AVR_D|11");
            Check(byId.Template?.Id == 11, "F144: «Тип|ID» выбирает шаблон по ID");

            var unique = ScadaPouObjectService.ResolveTemplate(cat, "AVR");
            Check(unique.Template?.Id == 11 && unique.Note.Length == 0,
                "F144: уникальное имя шаблона разрешается без предупреждений");

            var ambiguous = ScadaPouObjectService.ResolveTemplate(cat, "Простой");
            Check(ambiguous.Template?.Id == 21 && ambiguous.Note.Contains("неоднозначно"),
                "F144: неоднозначное имя шаблона → шаблон по умолчанию + предупреждение");

            var byType = ScadaPouObjectService.ResolveTemplate(cat, "DDIF");
            Check(byType.Template?.Id == 21 && byType.Note.Contains("имя типа"),
                "F144: имя типа библиотеки → шаблон по умолчанию");

            var byNumeric = ScadaPouObjectService.ResolveTemplate(cat, "12");
            Check(byNumeric.Template?.Id == 12, "F144: числовое поле «Шаблон» — ID шаблона");

            var emptyWithType = ScadaPouObjectService.ResolveTemplate(cat, "", "AVR_D");
            Check(emptyWithType.Template?.Id == 11 && emptyWithType.Note.Length > 0,
                "F144: пустое «Шаблон» — шаблон типа из «Тип объекта»");

            var emptyNoType = ScadaPouObjectService.ResolveTemplate(cat, "", "нет-такого");
            Check(!emptyNoType.Ok && emptyNoType.Error.Length > 0,
                "F144: пустое «Шаблон» без известного типа — ошибка");

            var missing = ScadaPouObjectService.ResolveTemplate(cat, "нет-такого-шаблона");
            Check(!missing.Ok && missing.Error.Contains("не найден"),
                "F144: неизвестный шаблон — ошибка с объяснением");

            var noCatalog = ScadaPouObjectService.ResolveTemplate(null, "AVR");
            Check(!noCatalog.Ok, "F144: без библиотеки шаблон не разрешается");
        }

        private static ScadaTechObjectRow Row42(string marka, string plc, string template,
            string objType = "") => new()
        {
            Marka = marka,
            PlcName = plc,
            Template = template,
            ObjType = objType,
            Kks = "KKS" + marka
        };

        // ---------- генерация и раскладка файлов ----------

        private static void Test42Generation()
        {
            var cat = Catalog42();
            var settings = new ScadaPouGenSettings();
            var rows = new[]
            {
                Row42("_AVR_1", "PLC1", "AVR_D|11"),
                Row42("_AVR_2", "PLC1", "AVR_D|11"),
                Row42("_AVR_3", "PLC2", "AVR_D|11"),
                Row42("", "PLC1", "AVR_D|11"),       // пустая Марка — пропуск
                Row42("_X_1", "PLC1", "нет-такого"), // шаблон не найден — пропуск
                Row42("_D_1", "PLC1", "DDIF"),       // шаблон по имени типа
                Row42("_S_1", "PLC 1", "AVR_D|11")   // имя контроллера с пробелом
            };
            var plan = ScadaPouObjectService.BuildPlan(cat, rows, settings);
            foreach (var w in plan.Warnings) Log("F144 предупреждение: " + w);
            Check(plan.RowCount == 7 && plan.PouCount == 5 && plan.SkippedCount == 2,
                $"F144: план генерации — строки/POU/пропуски ({plan.RowCount}/{plan.PouCount}/{plan.SkippedCount})");
            Check(plan.Groups.Count == 4,
                $"F144: POU сгруппированы по контроллеру и шаблону ({plan.Groups.Count})");
            Check(plan.Warnings.Any(w => w.Contains("пустая Марка")) &&
                  plan.Warnings.Any(w => w.Contains("не найден")),
                "F144: пропуски объяснены предупреждениями");

            var files = plan.BuildFiles(settings);
            foreach (var f in files) Log("F144 файл: " + f.FileName);
            Check(files.Count == 4, $"F144: файлы — по одному на пару контроллер×шаблон ({files.Count})");
            Check(files.Any(f => f.FileName == "PLC1_AVR_D_AVR_1.xml") &&
                  files.Any(f => f.FileName == "PLC2_AVR_D_AVR_1.xml") &&
                  files.Any(f => f.FileName == "PLC1_DDIF_Простой_1.xml") &&
                  files.Any(f => f.FileName == "PLC_1_AVR_D_AVR_1.xml"),
                "F144: имена файлов «Контроллер_Тип_Шаблон_N.xml» (пробелы → «_»)");

            var plc1 = files.First(f => f.FileName == "PLC1_AVR_D_AVR_1.xml").Xml;
            var doc = XDocument.Parse(plc1);
            Check(doc.Root?.Name.LocalName == "BufScadaPOUS", "F144: файл — BufScadaPOUS");
            var pous = doc.Descendants("OnePOU").ToList();
            Check(pous.Count == 2 &&
                  pous.Select(p => (string?)p.Attribute("NAME")).SequenceEqual(new[] { "_AVR_1", "_AVR_2" }),
                "F144: в файле все POU группы, NAME = Марка");
            Check((string?)pous[0].Attribute("Disc") == "AVR_D",
                "F144: Disc POU — имя библиотечного типа");

            var texts = pous[0].Descendants("Block")
                .Select(b => (string?)b.Element("Params")?.Attribute("T11Text"))
                .Where(t => t != null).ToList();
            Check(texts.Contains("_AVR_1_FCOM"), "F144: имя объекта {var}_FCOM → МАРКА_FCOM");
            Check(texts.Contains("_AVR_1.IN0"), "F144: канал .IN0 → МАРКА.IN0 (авто-префикс)");
            Check(texts.Contains("T#200ms"), "F144: константа остаётся как в шаблоне");

            var noPrefix = plan.BuildFiles(new ScadaPouGenSettings { AutoPrefixChannels = false })
                .First(f => f.FileName == "PLC1_AVR_D_AVR_1.xml").Xml;
            var noPrefixTexts = XDocument.Parse(noPrefix).Descendants("Block")
                .Select(b => (string?)b.Element("Params")?.Attribute("T11Text")).ToList();
            Check(noPrefixTexts.Contains(".IN0") && !noPrefixTexts.Contains("_AVR_1.IN0"),
                "F144: авто-префикс выключен — имена каналов как в шаблоне");

            var withLabels = plan.BuildFiles(new ScadaPouGenSettings { IncludeLabels = true })
                .First(f => f.FileName == "PLC1_AVR_D_AVR_1.xml").Xml;
            var labelParams = XDocument.Parse(withLabels).Descendants("OnePrim")
                .Select(p => (string?)p.Element("PARAMS")).ToList();
            Check(labelParams.Any(t => t != null && t.Contains("Подпись _AVR_1")),
                "F144: подпись схемы с {var} получает марку в PARAMS");

            var paged = plan.BuildFiles(new ScadaPouGenSettings { PouPerFile = 1 });
            Check(paged.Count == 5 && paged.Any(f => f.FileName == "PLC1_AVR_D_AVR_2.xml"),
                $"F144: пагинация «POU в файле» ({paged.Count} файлов)");
            Check(paged.All(f => XDocument.Parse(f.Xml).Descendants("OnePOU").Count() == 1),
                "F144: при «POU в файле» = 1 каждый файл содержит один POU");

            var single = ScadaPouObjectService.BuildPouXml(cat.Templates[0], "_TEST_1", settings);
            var singlePou = XDocument.Parse(single).Descendants("OnePOU").First();
            Check((string?)singlePou.Attribute("NAME") == "_TEST_1",
                "F144: предпросмотр POU — NAME = Марка");
        }

        // ---------- хранение привязок и TYPNO ----------

        private static void Test42Storage()
        {
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                var svc = new ScadaPouObjectService(db);
                svc.EnsureTables();
                var cols = new List<string>(creator.GetColumns(Schema.ScadaTemplateVarsTable));
                Check(cols.Any(c => string.Equals(c, "Source", StringComparison.OrdinalIgnoreCase)),
                    "F144: SCADA_TEMPLATE_VARS получила колонку [Source]");
                Check(creator.TableExists(Schema.ScadaPouTypnoMapTable),
                    "F144: таблица SCADA_POU_TYPNO_MAP создана");

                var first = new List<ScadaPouObject>
                {
                    new() { Var = ".IN0", Source = ScadaPouObjectSource.IoList, IoColumn = "M_DcsTag" },
                    new()
                    {
                        Var = "{var}_FCOM", Source = ScadaPouObjectSource.Literal,
                        Literal = "{var}_IV", NameSuffix = "_X"
                    }
                };
                Check(svc.SaveBindings("AVR_D|11", first) == 2,
                    "F144: привязки объектов сохранены (scope pouobj)");
                var loaded = svc.LoadBindings("AVR_D|11");
                Check(loaded.Count == 2 &&
                      loaded.Any(o => o.Var == ".IN0" && o.Source == ScadaPouObjectSource.IoList &&
                                      o.IoColumn == "M_DcsTag"),
                    "F144: привязки прочитаны с источником и колонкой IO_LIST");
                Check(loaded.Any(o => o.Var == "{var}_FCOM" && o.Literal == "{var}_IV" &&
                                      o.NameSuffix == "_X"),
                    "F144: литерал и окончание имени прочитаны");

                svc.SaveBindings("DDIF|21", new[] { new ScadaPouObject { Var = ".Out", IoColumn = "Tag" } });
                svc.SaveBindings("AVR_D|11", new[]
                {
                    new ScadaPouObject { Var = ".IN0", Source = ScadaPouObjectSource.IoList, IoColumn = "Tag" }
                });
                Check(svc.LoadBindings("AVR_D|11").Count == 1 && svc.LoadBindings("DDIF|21").Count == 1,
                    "F144: сохранение заменяет строки только своего шаблона");
                Check(svc.LoadAllBindings().Count == 2,
                    "F144: все привязки группируются по ключу шаблона");

                var planner = new ModbusBlockPlannerService(db);
                planner.SaveTemplateVars("masterobj", "master",
                    new[] { new MbTemplateVar { Var = "SlaveId", Literal = "1" } });
                Check(planner.LoadTemplateVars("masterobj").Count >= 1 && svc.LoadAllBindings().Count == 2,
                    "F144: scope pouobj не смешивается с masterobj");
                Check(planner.LoadTemplateVars(ScadaPouObjectService.ScopePou).Count == 2,
                    "F144: строки pouobj читаются общим сервисом SCADA_TEMPLATE_VARS");

                var objects = ScadaPouObjectService.Collect(Template42(11, "AVR", "AVR_D"));
                ScadaPouObjectService.ApplyBindings(objects, svc.LoadBindings("AVR_D|11"));
                var channel = objects.FirstOrDefault(o => o.Var == ".IN0");
                Check(channel != null && channel.Source == ScadaPouObjectSource.IoList &&
                      channel.IoColumn == "Tag",
                    "F144: сохранённая привязка применена к объектам шаблона");

                int savedTypno = svc.SaveTypnoMap(new[]
                {
                    new ScadaPouTypnoBinding { Typno = "PID1200-01R", Template = "AVR_D|11" },
                    new ScadaPouTypnoBinding { Typno = "T2", Template = "нет-такого" }
                });
                var typno = svc.LoadTypnoMap();
                Check(savedTypno == 2 && typno.Count == 2 &&
                      typno.Any(t => t.Typno == "PID1200-01R" && t.Template == "AVR_D|11"),
                    "F144: привязки TYPNO → шаблон сохранены и прочитаны");
                var problems = ScadaPouObjectService.ValidateTypnoMap(Catalog42(), typno);
                Check(problems.Count == 1 && problems[0].Contains("T2"),
                    "F144: проверка TYPNO находит несуществующий шаблон");
                Check(svc.SaveTypnoMap(Array.Empty<ScadaPouTypnoBinding>()) == 0 &&
                      svc.LoadTypnoMap().Count == 0,
                    "F144: очистка таблицы TYPNO");
            }
            finally { DeleteDb(db); }

            // миграция старой базы: таблица без [Source]/[NameSuffix] и без SCADA_POU_TYPNO_MAP
            string oldDb = NewDbPath();
            try
            {
                var oldCreator = new TableCreator(oldDb);
                oldCreator.CreateDatabase();
                oldCreator.ExecuteSql(@"CREATE TABLE [SCADA_TEMPLATE_VARS] (
                    ID COUNTER PRIMARY KEY, [Scope] TEXT(10), [TemplateName] TEXT(255),
                    [Var] TEXT(255), [IoColumn] TEXT(255), [Literal] TEXT(255))");
                oldCreator.EnsureServiceTables();
                var migrated = new List<string>(oldCreator.GetColumns(Schema.ScadaTemplateVarsTable));
                Check(migrated.Any(c => string.Equals(c, "Source", StringComparison.OrdinalIgnoreCase)) &&
                      migrated.Any(c => string.Equals(c, "NameSuffix", StringComparison.OrdinalIgnoreCase)),
                    "F144: миграция старой SCADA_TEMPLATE_VARS добавляет [Source] и [NameSuffix]");
                Check(oldCreator.TableExists(Schema.ScadaPouTypnoMapTable),
                    "F144: миграция создаёт SCADA_POU_TYPNO_MAP");
            }
            finally { DeleteDb(oldDb); }
        }

        // ---------- окно, документация, реальная библиотека ----------

        private static void Test42UiAndDocs()
        {
            string viewsDir = @"IO_PJT\Views";
            if (!Directory.Exists(viewsDir)) viewsDir = @"..\IO_PJT\Views";
            string xamlPath = Path.Combine(viewsDir, "ScadaPouGenerationWindow.xaml");
            string xaml = File.Exists(xamlPath) ? File.ReadAllText(xamlPath) : "";
            bool valid = false;
            try { valid = xaml.Length > 0 && XDocument.Parse(xaml).Root != null; }
            catch (System.Xml.XmlException ex) { Log("F144 XAML: " + ex.Message); }
            Check(valid, "F144: разметка окна модуля — корректный XML");
            Check(xaml.Contains("ItemsSource=\"{Binding Modes}\"") &&
                  xaml.Contains("SelectedItem=\"{Binding Mode}\""),
                "F144: в окне есть переключатель режима (Техн.объекты / IO_LIST)");
            Check(xaml.Contains("Объекты шаблона (F144)") && xaml.Contains("TYPNO → шаблон (F144)"),
                "F144: вкладки «Объекты шаблона» и «TYPNO → шаблон» на месте");
            Check(xaml.Contains("GenerateXmlCommand") && xaml.Contains("ShowPouPreviewCommand") &&
                  xaml.Contains("SaveObjectsCommand") && xaml.Contains("SaveTypnoCommand"),
                "F144: кнопки предпросмотра, генерации и сохранения привязок есть в разметке");

            var badXaml = new List<string>();
            foreach (var xamlFile in Directory.Exists(viewsDir)
                         ? Directory.GetFiles(viewsDir, "*.xaml")
                         : Array.Empty<string>())
            {
                try { XDocument.Parse(File.ReadAllText(xamlFile)); }
                catch (System.Xml.XmlException ex) { badXaml.Add(Path.GetFileName(xamlFile) + ": " + ex.Message); }
            }
            foreach (var b in badXaml) Log("F144 XAML: " + b);
            Check(badXaml.Count == 0, "F144: все .xaml проекта — корректный XML (регресс F143.1)");

            string tz = ReadRepoFile(@"Work\ТЗ.md");
            Check(tz.Contains("F144"), "F144: ТЗ дополнено разделом про объекты шаблонов и генерацию POU");
            string io = ReadRepoFile(@"Work\IOclass.md");
            Check(io.Contains("F144"), "F144: журнал фич IOclass.md дополнен");
            string spec = ReadRepoFile(@"IO_PJT\AI_SPEC.md");
            Check(spec.Contains("ScadaPouObjectService"), "F144: AI_SPEC описывает сервис объектов шаблонов");
            string appInfo = ReadRepoFile(@"IO_PJT\AppInfo.cs");
            Check(appInfo.Contains("1.52"), "F144: версия программы 1.52");

            // реальная библиотека (44 МБ) — если есть в рабочей папке
            string dir = Path.Combine("Work", "_Генерация POU по таблице техн.объектов");
            if (!Directory.Exists(dir)) dir = Path.Combine("..", dir);
            string file = Path.Combine(dir, "Библиотека.xml");
            if (!File.Exists(file))
            {
                Log("F144: Библиотека.xml не найдена — проверки реального экспорта пропущены");
                return;
            }
            var catalog = new ScadaLibraryService().Load(file, computeHash: false);
            var lookup = ScadaPouObjectService.ResolveTemplate(catalog, "AVR_D");
            Check(lookup.Ok, "F144: в реальной библиотеке шаблон типа AVR_D найден");
            var plain = ScadaPouObjectService.ResolveTemplate(catalog, "Простой");
            Check(plain.Ok, "F144: «простой» в реальной библиотеке разрешается (шаблон по умолчанию)");
            if (lookup.Template == null) return;
            var objects = ScadaPouObjectService.Collect(lookup.Template);
            Check(objects.Count > 0, $"F144: у шаблона AVR_D есть именованные объекты ({objects.Count})");
            Log("F144 объекты AVR_D: " + string.Join(", ", objects.Take(12).Select(o => o.Var)));
            var all = ScadaPouObjectService.CollectAll(catalog);
            Check(all.Count > objects.Count && all.All(o => o.TemplateKey.Length > 0),
                $"F144: именованные объекты всей библиотеки ({all.Count})");
            var sample = objects.FirstOrDefault(o => o.IsChannel && o.Var.StartsWith(".", StringComparison.Ordinal));
            if (sample != null)
                Check(ScadaPouObjectRules.RenderName(sample.Var, "31", "_M1", true) == "_M1" + sample.Var,
                    "F144: канал реального шаблона получает марку префиксом");
        }
    }
}
