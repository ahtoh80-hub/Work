using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 51. F154: полный POU SCADA по таблице тех.объектов =====

        /// <summary>F154: «Генерация POU по таблице тех.объектов» выдавала каркас схемы (блоки,
        /// связи, подписи) без шапки <c>Common</c>, карточек (<c>ISACARDSINFO</c>), <c>IsaObjId</c>,
        /// <c>IV</c> и <c>ISAOBJSINFO</c> — импорт в SCADA не создавал ни переменных, ни привязки к
        /// контроллеру. Проверяется полный формат выгрузки экземпляра: шапка, OnePOU (ID/POUNum/
        /// PARAMS), блоки с именем карточки и INITIALVALUE состава, Gotos, связи с атрибутами,
        /// подписи, ISAOBJSINFO/ISACARDSINFO/COLORSTYLES, классификатор с 0x08, уникальность ID,
        /// аудит карточек, замена марки во втором POU и сверка с реальным эталоном
        /// <c>_2622_PM_7001A.xml</c> (если файлы заказчика есть в рабочей копии).</summary>
        private static void Test51_F154FullPou()
        {
            Log("=== Тест 51: F154 — полный POU SCADA по перечню тех.объектов ===");
            ClassifierChecks51();
            SyntheticPouChecks51();
            SecondPouChecks51();
            PreviewChecks51();
            FileWriteChecks51();
            RealGoldenChecks51();
            DocsAndUiChecks51();
            BindingChecks51();
        }

        /// <summary>F154.1: чекбокс-колонки таблиц не пишут в ВЫЧИСЛЯЕМЫЕ свойства моделей.
        /// DataGridCheckBoxColumn по умолчанию создаёт двусторонний биндинг, а предикаты
        /// (<c>ScadaSchemeEdge.IsResolved</c> и т.п.) только для чтения — WPF падал с
        /// «A TwoWay or OneWayToSource binding cannot work on the read-only property»
        /// при переходе на вкладки «Структура схемы» и «Связи (FP/LP/PL)».</summary>
        private static void BindingChecks51()
        {
            string[] computed =
            {
                "IsResolved", "HasMissingEnd", "IsConnection", "IsFunctional", "IsBindable",
                "IsChannel", "IsIoListSource", "IsLiteralSource", "HasVarToken"
            };
            string views = Path.Combine("IO_PJT", "Views");
            if (!Directory.Exists(views)) views = Path.Combine("..", views);
            string[] files = Directory.Exists(views) ? Directory.GetFiles(views, "*.xaml") : Array.Empty<string>();
            Check(files.Length > 5, $"F154.1: разметка окон найдена ({files.Length} файлов .xaml)");

            int checkedColumns = 0;
            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(text, "<DataGridCheckBoxColumn[^>]*>", RegexOptions.Singleline))
                {
                    string element = m.Value;
                    string? prop = computed.FirstOrDefault(p =>
                        element.Contains("Binding=\"{Binding " + p, StringComparison.Ordinal));
                    if (prop == null) continue;
                    checkedColumns++;
                    Check(element.Contains("Mode=OneWay"),
                        $"F154.1: {Path.GetFileName(file)} — чекбокс «{prop}» привязан односторонне (Mode=OneWay)");
                }
            }
            Check(checkedColumns >= 1, $"F154.1: проверено вычисляемых чекбокс-свойств — {checkedColumns}");
        }

        /// <summary>Классификатор строки перечня → KLPath карточки: сегменты через 0x08,
        /// корень «[ВСЕ]» отбрасывается (в эталоне «РСУ␈EBSM␈DVG0033-01»).</summary>
        private static void ClassifierChecks51()
        {
            var s = new ScadaPouGenSettings();
            string path = ScadaPouFileBuilder.ClassifierPath(@"[ВСЕ]\РСУ\EBSM\DVG0033-01", s);
            Check(path == "РСУ\u0008EBSM\u0008DVG0033-01",
                $"F154: KLPath — сегменты через 0x08 без корня «[ВСЕ]» — «{path.Replace("\b", "␈")}»");
            Check(ScadaPouFileBuilder.ClassifierPath(@"[Все]\РСУ", s) == "РСУ",
                "F154: корень «[Все]» в любом регистре отбрасывается");
            Check(ScadaPouFileBuilder.ClassifierPath("РСУ", s) == "РСУ",
                "F154: единственный сегмент не отбрасывается (это не корень)");
            Check(ScadaPouFileBuilder.ClassifierPath(@"[ВСЕ]\РСУ\EBSM\DVG0033-01",
                    new ScadaPouGenSettings { DropUserGroupRoot = false }) == "[ВСЕ]\u0008РСУ\u0008EBSM\u0008DVG0033-01",
                "F154: выключенный флаг оставляет корень в KLPath");
            Check(ScadaPouFileBuilder.ClassifierPath("", s).Length == 0,
                "F154: пустой классификатор — пустой KLPath");

            var names = ScadaPouFileBuilder.ParseBuiltinNames(ScadaPouFileBuilder.DefaultBuiltinNames);
            Check(names.TryGetValue(-33, out string? or) && or == "OR" &&
                  names.TryGetValue(-12, out string? and) && and == "AND" &&
                  names.TryGetValue(-32, out string? not) && not == "NOT" &&
                  names.TryGetValue(-9, out string? eq) && eq == "=",
                "F154: имена встроенных блоков по IsaObjId (OR/AND/NOT/=) — как в выгрузках заказчика");
            Check(ScadaPouFileBuilder.ParseBuiltinNames("-33=OR; мусор; =X; -12=").Count == 1,
                "F154: мусорные пары в настройке имён встроенных блоков игнорируются");
        }

        /// <summary>Синтетическая библиотека, повторяющая структуру типа DVG_v2/шаблона DVG0033
        /// (состав ISA с PREFIX/DISC/INITIALVALUE, блоки 37/36/35/34/31, связи, подписи).</summary>
        private static ScadaLibraryCatalog Catalog51()
        {
            var type = new ScadaLibraryType { Id = 2274, Name = "DVG_v2", Disc = "Управление арматурой DVG" };
            AddIsa51(type, 533186, "DVG_v2", "TACSfbl", "", "Управление механизмом",
                "FALSE,0,2(FALSE),2(TRUE),FALSE");
            AddIsa51(type, 533187, "SSV", "TACSfbl", "_SSV", "Подсчет наработки", "3(FALSE),0,T#1h,3(0),2(0.0)");
            AddIsa51(type, 533198, "FCOM16", "TACSfbl", "_FCOM", "Формирование команд", "");
            AddIsa51(type, 533197, "DWORD", "Системная", "_YP01", "Расшифровка воздействий", "");
            AddIsa51(type, 758881, "BOOL", "Системная", "MHS_A", "Стоп", "FALSE");
            AddIsa51(type, 758877, "BOOL", "Системная", "MHS_B", "Пуск", "FALSE");
            AddIsa51(type, 759187, "REAL", "Системная", "MII", "Сигнал тока", "0.0");

            var template = new ScadaLibraryTemplate
            {
                Id = 20503, Name = "DVG0033", OwnerTypeId = type.Id, OwnerTypeName = type.Name,
                Width = 2030, Height = 2113, Disc = "3MDO/3MD (пуск,стоп,разрешение)/(авария, работа, готов)"
            };
            AddPrim51(template, 2226057, "37", "[TEXT]=\n[CI]=7\n[CO]=2", 17493, 533186, "DVG_v2", "TACSfbl");
            AddPrim51(template, 2226070, "37", "[TEXT]=\n[CI]=5\n[CO]=5", 1410, 533187, "SSV", "TACSfbl", x: 1050, y: 540);
            AddPrim51(template, 2226083, "37", "[TEXT]=\n[CI]=17\n[CO]=1", 813, 533198, "FCOM16", "TACSfbl", x: 650, y: 50);
            AddPrim51(template, 2226064, "36", "[TEXT]=\n[CI]=32\n[CO]=1", 796, 0, "PACK32", "TACSfbl", x: 890, y: 620);
            AddPrim51(template, 2226075, "35", "[TEXT]=\n[CI]=2\n[CO]=1", -33, 0, "", "", x: 510, y: 80);
            AddPrim51(template, 2226074, "35", "[TEXT]=\n[CI]=2\n[CO]=1", -12, 0, "", "", x: 510, y: 510);
            AddPrim51(template, 2226085, "34", "[TEXT]=9000000065438712\n[CI]=0\n[CO]=1", -100, 0, "", "", x: 470, y: 380);
            AddPrim51(template, 2226058, "31", "[TEXT]=\n[CI]=1\n[CO]=1", -9, 758881, "", "", x: 1160, y: 480);
            AddPrim51(template, 2226059, "31", "[TEXT]=\n[CI]=1\n[CO]=1", -9, 758877, "", "", x: 1160, y: 440);
            AddPrim51(template, 2226062, "31", "[TEXT]=\n[CI]=1\n[CO]=1", -3, 533197, "", "", x: 1270, y: 940);
            AddPrim51(template, 2226101, "31", "[TEXT]=\n[CI]=1\n[CO]=1", -7, 759187, "", "", x: 270, y: 590);
            AddPrim51(template, 2226084, "20",
                "[PL]=(830,230);(860,230);(860,440);(890,440);\n[FP]=2226083|False|Stat|0,0,100,20\n" +
                "[LP]=2226057|True|Ccom|0,0,100,20\n[BN]=-1", 0);
            AddPrim51(template, 2226067, "21",
                "[PL]=(470,460);(680,460);(680,480);(890,480);\n[FP]=2226059|False|0|0,0,100,20\n" +
                "[LP]=2226057|True|Coff|0,0,100,20\n[BN]=3", 0);
            AddPrim51(template, 2226071, "20",
                "[PL]=(990,450);*(1020,450);(1020,560);(1050,560);\n[FP]=2226057|False|Stat|0,0,100,20\n" +
                "[LP]=2226070|True|Cb|0,0,100,20\n[BN]=9", 0);
            AddPrim51(template, 2226065, "20",
                "[PL]=(990,950);(1270,950);\n[FP]=2226064|False|Result|0,0,100,20\n" +
                "[LP]=2226062|True|0|0,0,100,20\n[BN]=-1", 0);
            AddPrim51(template, 2226082, "1",
                "[TEXT]=DVG_v2.Стат. бит 9 - Включен;#DVG_v2.Стат. бит 3 - Пуск;\n[FONTID]=0\n" +
                "[USERFONT]=8;Arial;0;0;\n[HINT]=\n[DELTAST]=2\n[LINEHEIGHT]=14", 0,
                drawType: 66, penParams: 81, brushColor: 536871071, x: 1170, y: 380, w: 180, h: 50);
            AddPrim51(template, 2226098, "1",
                "[TEXT]=FCOM.Стат. бит 9 - действует команда запрет на включение\n[FONTID]=0\n" +
                "[USERFONT]=8;Arial;0;0;\n[HINT]=\n[DELTAST]=2\n[LINEHEIGHT]=14", 0,
                drawType: 66, penParams: 81, brushColor: 15461355, x: 870, y: 210, w: 320, h: 13);

            ScadaLibraryService.AttachEdges(template);
            type.Templates.Add(template);

            var catalog = new ScadaLibraryCatalog { FormatVersion = "29", SectionText = "ТЕХ.ОБЪЕКТЫ" };
            var group = new ScadaLibraryGroup { Id = 2038, Name = "Управление арматурой" };
            group.Types.Add(type);
            catalog.Groups.Add(group);
            catalog.Types.Add(type);
            catalog.Templates.Add(template);
            return catalog;
        }

        /// <summary>Объект состава типа (ISAOBJ): карточка с PREFIX/DISC/INITIALVALUE.</summary>
        private static void AddIsa51(ScadaLibraryType type, long id, string isaTName, string lib, string prefix,
            string disc, string initialValue)
        {
            type.IsaObjects.Add(new ScadaLibraryIsa
            {
                Id = id,
                IsaTName = isaTName,
                LibName = lib,
                KindObj = isaTName == "BOOL" || isaTName == "REAL" || isaTName == "DWORD" ? "1" : "4",
                Prefix = prefix,
                Disc = disc,
                SSize = "0",
                InitialValue = initialValue
            });
        }

        /// <summary>Примитив синтетического шаблона (PARAMS разбирается как в разборщике библиотеки).</summary>
        private static void AddPrim51(ScadaLibraryTemplate template, long id, string groBjType, string parameters,
            long objMsId, long card = 0, string typeName = "", string lib = "",
            int x = 10, int y = 10, int w = 40, int h = 20,
            int drawType = 0, int penParams = 1, int penColor = 0, int brushColor = 16777215)
        {
            template.Primitives.Add(new ScadaSchemePrimitive
            {
                Id = id,
                GroBjType = groBjType,
                PageId = template.Id,
                X = x, Y = y, W = w, H = h,
                Params = parameters,
                Values = ScadaSchemeParams.Parse(parameters),
                ObjMsId = objMsId,
                CardId = card,
                TypeName = typeName,
                LibName = lib,
                DrawType = drawType,
                PenParams = penParams,
                PenColor = penColor,
                BrushColor = brushColor,
                GradColor = 536870911
            });
        }

        /// <summary>Строка перечня тех.объектов для генерации (Марка/Наименование/Классификатор/Контроллер).</summary>
        private static ScadaTechObjectRow Row51(string marka, string name) => new()
        {
            Mode = "TEHOBJ",
            Marka = marka,
            ObjType = "DVG_v2",
            Name = name,
            Kks = name,
            UserGroup = @"[ВСЕ]\РСУ\EBSM\DVG0033-01",
            PlcName = "1000_D_SC_B03_2",
            Template = "DVG0033"
        };

        /// <summary>Настройки F154, повторяющие эталонную выгрузку (ID и размеры страницы).
        /// F156: в поле — реальная запись палитры заказчика («я_TenixClosedWindow», ID 35);
        /// недостающий стиль ID 160 (на него ссылается подпись шаблона) дополняется сборщиком.</summary>
        private static ScadaPouGenSettings Settings51() => new()
        {
            BasePouId = 20984,
            BasePouNum = 31,
            BaseT11Id = 2644233,
            BaseCardId = 809925,
            IdStride = 1000,
            PouWidth = 2000,
            PouHeight = 2000,
            ColorStyles = "<rec ID=\"35\" Name=\"я_TenixClosedWindow\" Color=\"15790320\"/>"
        };

        /// <summary>Разбор сгенерированного POU: разделитель 0x08 в KLPath — недопустимый символ XML
        /// (как в выгрузке SCADA), поэтому при разборе он заменяется видимым «␈».</summary>
        private static XDocument Parse51(string xml) => XDocument.Parse(xml.Replace("\b", "␈"));

        /// <summary>Главные проверки F154: полный формат POU по одной строке перечня — шапка, карточки,
        /// IsaObjId/IV, Gotos, связи с атрибутами, подписи, ISAOBJSINFO, COLORSTYLES, уникальность ID.</summary>
        private static void SyntheticPouChecks51()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var rows = new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") };

            var plan = ScadaPouObjectService.BuildPlan(catalog, rows, settings);
            Check(plan.PouCount == 1 && plan.Groups.Count == 1 && plan.Groups[0].Entries.Count == 1,
                $"F154: план генерации — 1 POU в 1 группе ({plan.Summary})");

            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1 && output.PouCount == 1,
                $"F154: собран 1 файл с 1 POU ({output.Summary})");
            Check(output.Files.Count == 1 &&
                  output.Files[0].FileName == "1000_D_SC_B03_2_DVG_v2_DVG0033_1.xml",
                $"F154: имя файла — «{(output.Files.Count > 0 ? output.Files[0].FileName : "")}»");
            Check(output.Warnings.Count == 0,
                $"F154: предупреждений нет ({string.Join("; ", output.Warnings)})");

            string xml = output.Files.Count > 0 ? output.Files[0].Xml : "";
            Check(xml.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<BufScadaPOUS>"),
                "F154: файл начинается с декларации UTF-8 и корня BufScadaPOUS");
            Check(xml.Contains("\bEBSM\b"), "F154: в KLPath записан РЕАЛЬНЫЙ разделитель 0x08 (как в выгрузке SCADA)");
            Check(xml.Contains("<Gotos/>") && xml.Contains("<IV/>"),
                "F154: пустые элементы пишутся как в SCADA — <Gotos/> и <IV/>");

            var root = Parse51(xml).Root!;
            var common = root.Element("Common");
            Check(common != null &&
                  (string?)common.Attribute("VER") == "29" &&
                  (string?)common.Attribute("ControllerTypeName") == "TENIX-CPU850" &&
                  (string?)common.Attribute("ControllerID") == "227897" &&
                  (string?)common.Attribute("ResuorceID") == "657" &&
                  (string?)common.Attribute("isCut") == "false" && (string?)common.Attribute("isFFB") == "false" &&
                  ((string?)common.Attribute("Project") ?? "").EndsWith("SCADABD.GDB"),
                "F154: шапка Common — версия, проект, контроллер и ресурс");
            Check(string.Join(",", root.Elements().Select(e => e.Name.LocalName)) ==
                  "Common,POUS,COLORSTYLES,ISAOBJSINFO,ISACARDSINFO",
                "F154: порядок разделов корня как в выгрузке SCADA");

            var pou = root.Descendants("OnePOU").FirstOrDefault();
            Check(pou != null &&
                  (string?)pou.Attribute("ID") == "20984" && (string?)pou.Attribute("NAME") == "_2622_PM_7001A" &&
                  (string?)pou.Attribute("POUNum") == "31" && (string?)pou.Attribute("isFBD") == "1" &&
                  (string?)pou.Attribute("Enabled") == "1" && (string?)pou.Attribute("Disc") == "",
                "F154: OnePOU — ID/NAME/isFBD/POUNum/Enabled/Disc");
            var pouParams = pou?.Element("PARAMS");
            Check(pouParams != null &&
                  (string?)pouParams.Attribute("DPARAMS") == "3" &&
                  (string?)pouParams.Attribute("HEIGHT") == "2000" &&
                  (string?)pouParams.Attribute("WIDTH") == "2000" &&
                  (string?)pouParams.Attribute("FONCOLOR") == "16777215" &&
                  (string?)pouParams.Attribute("PRINTPAGEA4") == "8",
                "F154: PARAMS страницы POU — DPARAMS/размеры/цвет/печать");

            var blocks = pou?.Descendants("Block").ToList() ?? new List<XElement>();
            Check(blocks.Count == 11, $"F154: блоков 11 — {blocks.Count}");
            Check(string.Join(",", blocks.Select(b => (string?)b.Attribute("GROBJTYPE"))) ==
                  "37,37,37,36,35,35,34,31,31,31,31",
                "F154: блоки идут по убыванию GROBJTYPE (как в выгрузке SCADA)");
            Check(pou?.Element("ISAGraf")?.Element("Gotos") != null,
                "F154: элемент Gotos присутствует");

            var dvg = Block51(blocks, "_2622_PM_7001A");
            var dvgParams = dvg?.Element("Params");
            Check(dvg != null && (string?)dvg.Attribute("GROBJTYPE") == "37" &&
                  (string?)dvgParams?.Attribute("IsaObjId") == "17493" &&
                  (string?)dvgParams?.Attribute("CI") == "7" && (string?)dvgParams?.Attribute("CO") == "2" &&
                  (string?)dvgParams?.Attribute("VMODE") == "0" &&
                  (string?)dvgParams?.Attribute("Commented") == "false" &&
                  (string?)dvgParams?.Attribute("T11Text") == "" &&
                  (string?)dvgParams?.Attribute("cardId") == "809925",
                "F154: блок DVG_v2 — Info карточки, IsaObjId, CI/CO, VMODE/Commented, cardId");
            Check(dvgParams?.Element("IV")?.Value == "FALSE,0,2(FALSE),2(TRUE),FALSE",
                "F154: IV блока — INITIALVALUE объекта состава");
            var fcom = Block51(blocks, "_2622_PM_7001A_FCOM");
            Check(fcom?.Element("Params")?.Element("IV") != null &&
                  fcom.Element("Params")!.Element("IV")!.Value.Length == 0,
                "F154: пустой INITIALVALUE — пустой <IV/> (как в эталоне)");
            Check(string.Join(",", blocks.Where(b => (string?)b.Element("Params")?.Attribute("cardId") == "0")
                    .Select(b => (string?)b.Attribute("Info"))) == "PACK32,OR,AND,9000000065438712",
                "F154: имена некарточных блоков — TYPENAME, имя встроенной операции и текст константы");
            Check(Block51(blocks, "_2622_PM_7001AMII")?.Element("Params")?.Element("IV")?.Value == "0.0",
                "F154: IV канала — INITIALVALUE канала состава");

            CardAndLinkChecks51(root, xml);
        }

        /// <summary>Карточки, ISAOBJSINFO, COLORSTYLES, связи, подписи, уникальность ID и аудит.</summary>
        private static void CardAndLinkChecks51(XElement root, string xml)
        {
            var pou = root.Descendants("OnePOU").FirstOrDefault();
            var blocks = pou?.Descendants("Block").ToList() ?? new List<XElement>();

            var cards = root.Element("ISACARDSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(cards.Count == 7, $"F154: карточек 7 — {cards.Count}");
            Check(string.Join(",", cards.Select(c => (string?)c.Attribute("Info"))) ==
                  "_2622_PM_7001A,_2622_PM_7001AMHS_A,_2622_PM_7001AMHS_B,_2622_PM_7001AMII," +
                  "_2622_PM_7001A_FCOM,_2622_PM_7001A_SSV,_2622_PM_7001A_YP01",
                "F154: карточки — Марка + PREFIX, порядок как в выгрузке SCADA");
            var stop = cards.FirstOrDefault(c => (string?)c.Attribute("Info") == "_2622_PM_7001AMHS_A");
            Check(stop != null && (string?)stop.Attribute("Name") == "Насос 2622-P-7001A Стоп",
                $"F154: имя карточки — NAME строки + DISC («{(string?)stop?.Attribute("Name")}»)");
            Check(cards.All(c => ((string?)c.Attribute("KLPath") ?? "").Replace("\u0008", "␈") ==
                                 "РСУ␈EBSM␈DVG0033-01"),
                "F154: KLPath всех карточек — «РСУ␈EBSM␈DVG0033-01» (без корня «[ВСЕ]»)");
            Check(cards.All(c => (string?)c.Attribute("IsRetain") == "-1" && (string?)c.Attribute("SSize") == "0"),
                "F154: IsRetain = -1 и SSize из состава");

            var isaRecs = root.Element("ISAOBJSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(string.Join(",", isaRecs.Select(r => (string?)r.Attribute("ID"))) == "796,813,1410,17493",
                "F154: ISAOBJSINFO — используемые объекты библиотеки по возрастанию ID");
            Check(isaRecs.All(r => (string?)r.Attribute("LibName") == "TACSfbl") &&
                  isaRecs.Any(r => (string?)r.Attribute("Info") == "PACK32"),
                "F154: ISAOBJSINFO — TYPENAME и LIBNAME");

            var colorStyles = root.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(string.Join(",", colorStyles.Select(c => (string?)c.Attribute("ID"))) == "35,160",
                "F154: COLORSTYLES — записи настройки + дополнение по ссылкам " +
                $"({string.Join(",", colorStyles.Select(c => (string?)c.Attribute("ID")))})");
            Check(colorStyles.Any(c => (string?)c.Attribute("Name") == "я_TenixClosedWindow") &&
                  colorStyles.Any(c => (string?)c.Attribute("ID") == "160" &&
                                       (string?)c.Attribute("Name") == ScadaPouFileBuilder.DefaultColorStyleName &&
                                       (string?)c.Attribute("Color") == "16777215"),
                "F156: в палитре есть стиль «я_TenixClosedWindow» и дописанный стиль ID 160 " +
                $"«{ScadaPouFileBuilder.DefaultColorStyleName}» (F158: полное проектное имя, ссылка подписи)");

            var links = pou?.Descendants("Link").ToList() ?? new List<XElement>();
            Check(links.Count == 4, $"F154: связей 4 — {links.Count}");
            Check(links.All(l => l.Attribute("Negative") != null && l.Attribute("asPointer") != null &&
                                 l.Attribute("UserEdit") != null && l.Attribute("Color") != null &&
                                 l.Attribute("GetBitNum") != null && l.Attribute("ConvertTo") != null),
                "F154: у связей полный набор атрибутов (Negative/asPointer/UserEdit/Color/GetBitNum/ConvertTo)");
            Check(string.Join(",", links.Select(l => (string?)l.Attribute("GetBitNum")).OrderBy(v => v)) ==
                  "-1,-1,3,9",
                "F154: GetBitNum связи берётся из [BN] шаблона");
            var ids = new HashSet<string>(blocks.Select(b => (string?)b.Attribute("T11ID") ?? ""));
            var prims = pou?.Element("GrObj")?.Elements("OnePrim").ToList() ?? new List<XElement>();
            Check(prims.Count == 2, $"F154: подписей 2 — {prims.Count}");
            Check(prims.All(p => p.Attribute("SourceT11ID") != null && (string?)p.Attribute("OBJTYPE") == "1" &&
                                 p.Attribute("DRAWTYPE") != null && p.Attribute("PenParams") != null &&
                                 p.Attribute("PenColor") != null && p.Attribute("BrushColor") != null &&
                                 p.Attribute("GradColor") != null && p.Attribute("ScriptName") != null),
                "F154: у подписей полный набор атрибутов OnePrim");
            Check(links.All(l =>
                {
                    string fp = (string?)l.Element("FirstPoint")?.Attribute("FP") ?? "";
                    string lp = (string?)l.Element("LastPoint")?.Attribute("LP") ?? "";
                    return ids.Contains(fp.Split('|')[0]) && ids.Contains(lp.Split('|')[0]);
                }),
                "F154: концы связей ссылаются на ID сгенерированных блоков");
            var allIds = ids.Concat(prims.Select(p => (string?)p.Attribute("SourceT11ID") ?? "")).ToList();
            Check(allIds.Distinct().Count() == allIds.Count && ids.Count == 11,
                "F154: ID блоков и подписей уникальны");
            Check(ids.All(id => !id.StartsWith("2226", StringComparison.Ordinal)),
                "F154: ID шаблона (2226xxx) не переносятся в сгенерированный POU");

            var audit = ScadaCardAuditService.Audit(("F154", xml.Replace("\b", "")));
            Check(audit.Ok && audit.Cards == 7 && audit.Blocks == 7,
                $"F154: аудит карточек — без ошибок ({audit.Summary}; " +
                $"{string.Join("; ", audit.Errors.Take(3))})");
        }

        /// <summary>Блок сгенерированного POU по Info (первый с таким именем).</summary>
        private static XElement? Block51(List<XElement> blocks, string info) =>
            blocks.FirstOrDefault(b => (string?)b.Attribute("Info") == info);

        /// <summary>Вторая строка перечня в том же файле: марка заменена, ID не пересекаются,
        /// карточки переименованы (пагинация «POU в файле» = все POU группы).</summary>
        private static void SecondPouChecks51()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var rows = new[]
            {
                Row51("_2622_PM_7001A", "Насос 2622-P-7001A"),
                Row51("_2622_PM_7001B", "Насос 2622-P-7001B")
            };
            var plan = ScadaPouObjectService.BuildPlan(catalog, rows, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1 && output.PouCount == 2,
                $"F154: две строки — один файл, 2 POU ({output.Summary})");
            if (output.Files.Count == 0) return;

            var root = Parse51(output.Files[0].Xml).Root!;
            var pous = root.Descendants("OnePOU").ToList();
            Check(pous.Count == 2 && (string?)pous[1].Attribute("NAME") == "_2622_PM_7001B" &&
                  (string?)pous[1].Attribute("POUNum") == "32",
                "F154: второй POU — своё имя и номер");

            var ids0 = pous[0].Descendants("Block").Select(b => (string?)b.Attribute("T11ID") ?? "").ToList();
            var ids1 = pous[1].Descendants("Block").Select(b => (string?)b.Attribute("T11ID") ?? "").ToList();
            Check(ids0.Count == 11 && ids1.Count == 11 && !ids0.Intersect(ids1).Any(),
                "F154: ID блоков второго POU не пересекаются с первым (шаг ID)");
            Check(pous[1].Descendants("Block")
                    .All(b => !((string?)b.Attribute("Info") ?? "").Contains("7001A", StringComparison.Ordinal)),
                "F154: во втором POU нет имени первого объекта");
            Check(pous[1].Descendants("Block")
                    .Any(b => (string?)b.Attribute("Info") == "_2622_PM_7001BMHS_A"),
                "F154: карточка второго POU — Марка + PREFIX");

            var cards = root.Element("ISACARDSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(cards.Count == 14 && cards.Select(c => (string?)c.Attribute("ID")).Distinct().Count() == 14,
                $"F154: карточки двух POU в файле — 14 уникальных ({cards.Count})");
            Check(cards.Any(c => (string?)c.Attribute("Info") == "_2622_PM_7001B" &&
                                 (string?)c.Attribute("Name") == "Насос 2622-P-7001B Управление механизмом"),
                "F154: имя карточки второго POU — своё Наименование + DISC");

            var audit = ScadaCardAuditService.Audit(("F154 x2", output.Files[0].Xml.Replace("\b", "")));
            Check(audit.Ok && audit.Cards == 14,
                $"F154: аудит двух POU — без ошибок ({audit.Summary})");
        }

        /// <summary>Предпросмотр строки перечня тем же сборщиком (окно F128/F136 показывает то же,
        /// что попадёт в файл), и понятные причины, когда собрать нечего.</summary>
        private static void PreviewChecks51()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            var row = Row51("_2622_PM_7001A", "Насос 2622-P-7001A");

            var preview = ScadaPouFileBuilder.BuildPou(catalog, template, row, Settings51());
            var root = preview.Files.Count > 0 ? Parse51(preview.Files[0].Xml).Root : null;
            Check(root != null && root.Descendants("OnePOU").Count() == 1 &&
                  (string?)root.Descendants("OnePOU").First().Attribute("NAME") == "_2622_PM_7001A" &&
                  root.Element("ISACARDSINFO")?.Elements("rec").Count() == 7,
                "F154: предпросмотр по строке — один POU с карточками (как в файле)");

            var noLibrary = ScadaPouFileBuilder.BuildPou(null, template, row, Settings51());
            Check(noLibrary.Files.Count == 0 && noLibrary.Warnings.Count > 0 &&
                  noLibrary.Warnings[0].Contains("библиотека"),
                $"F154: без библиотеки причина названа — «{(noLibrary.Warnings.Count > 0 ? noLibrary.Warnings[0] : "")}»");
            var noTemplate = ScadaPouFileBuilder.BuildPou(catalog, null, row, Settings51());
            Check(noTemplate.Files.Count == 0 && noTemplate.Warnings.Count > 0,
                "F154: без шаблона причина названа");
        }

        /// <summary>Мультимножество значений атрибута (для сравнения с эталоном без учёта порядка).</summary>
        private static string Values51(IEnumerable<XElement> elements, string attribute) =>
            string.Join(",", elements.Select(e => (string?)e.Attribute(attribute) ?? "")
                .OrderBy(v => v, StringComparer.Ordinal));

        private static string Ports51(IEnumerable<XElement> links) =>
            string.Join(",", links.SelectMany(l => new[]
                {
                    ((string?)l.Element("FirstPoint")?.Attribute("FP") ?? "").Split('|').ElementAtOrDefault(2) ?? "",
                    ((string?)l.Element("LastPoint")?.Attribute("LP") ?? "").Split('|').ElementAtOrDefault(2) ?? ""
                }).OrderBy(v => v, StringComparer.Ordinal));

        /// <summary>Сверка с реальным эталоном заказчика: библиотека «Управление арматурой» (тип DVG_v2,
        /// шаблон DVG0033) + выгрузка экземпляра <c>_2622_PM_7001A.xml</c>. Файлы в репозиторий не
        /// входят — если их нет в рабочей копии, проверка пропускается с сообщением.</summary>
        private static void RealGoldenChecks51()
        {
            string dir = Path.Combine("Work", "_Генерация POU по таблице техн.объектов");
            if (!Directory.Exists(dir)) dir = Path.Combine("..", dir);
            string library = Path.Combine(dir, "Управление арматурой.xml");
            string golden = Path.Combine(dir, "_2622_PM_7001A.xml");
            if (!File.Exists(library) || !File.Exists(golden))
            {
                Log("F154: файлы заказчика (Управление арматурой.xml / _2622_PM_7001A.xml) не найдены — " +
                    "сверка с эталоном пропущена (синтетические проверки выполнены выше)");
                return;
            }

            var catalog = new ScadaLibraryService().Load(library, computeHash: false);
            var type = catalog.FindTypeByName("DVG_v2");
            var template = type?.Templates.FirstOrDefault(t => t.Name == "DVG0033");
            Check(type != null && template != null,
                $"F154: в реальной библиотеке найден тип DVG_v2 и шаблон DVG0033 " +
                $"({template?.Primitives.Count} примитивов)");
            if (template == null) return;
            Check(type!.IsaObjects.Any(i => i.Disc.Length > 0),
                "F154: ISAOBJ/DISC читается из реальной библиотеки (имя карточки — NAME + DISC)");

            var gRoot = Parse51(File.ReadAllText(golden)).Root!;
            var gPou = gRoot.Descendants("OnePOU").First();
            var gBlocks = gPou.Descendants("Block").ToList();
            var gLinks = gPou.Descendants("Link").ToList();
            var gPrims = gPou.Element("GrObj")!.Elements("OnePrim").ToList();
            var gCards = gRoot.Element("ISACARDSINFO")!.Elements("rec").ToList();

            var settings = Settings51();
            var row = Row51("_2622_PM_7001A", "Насос 2622-P-7001A");
            row.Template = "DVG_v2|DVG0033";
            var plan = ScadaPouObjectService.BuildPlan(catalog, new[] { row }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, $"F154: реальный POU не собран — {string.Join("; ", output.Warnings.Take(3))}");
                return;
            }
            Log($"F154: реальный POU — {output.Summary}; предупреждения: " +
                (output.Warnings.Count == 0 ? "нет" : string.Join("; ", output.Warnings.Take(3))));

            var mRoot = Parse51(output.Files[0].Xml).Root!;
            var mPou = mRoot.Descendants("OnePOU").First();
            var mBlocks = mPou.Descendants("Block").ToList();
            var mLinks = mPou.Descendants("Link").ToList();
            var mPrims = mPou.Element("GrObj")!.Elements("OnePrim").ToList();
            var mCards = mRoot.Element("ISACARDSINFO")!.Elements("rec").ToList();

            Check(mBlocks.Count == gBlocks.Count && mBlocks.Count == 17,
                $"F154: блоков как в эталоне — {mBlocks.Count}/{gBlocks.Count}");
            Check(Values51(mBlocks, "GROBJTYPE") == Values51(gBlocks, "GROBJTYPE"),
                "F154: набор GROBJTYPE совпал с эталоном");
            Check(Params51(mBlocks, "IsaObjId") == Params51(gBlocks, "IsaObjId"),
                "F154: IsaObjId блоков совпали с эталоном");
            Check(Values51(mBlocks, "Info") == Values51(gBlocks, "Info"),
                "F154: имена блоков (карточки) совпали с эталоном");
            Check(Params51(mBlocks, "CI") == Params51(gBlocks, "CI") &&
                  Params51(mBlocks, "CO") == Params51(gBlocks, "CO"),
                "F154: CI/CO блоков совпали с эталоном");
            Check(Values51(mBlocks.SelectMany(b => b.Element("Params")!.Elements("IV")), "Value") ==
                  Values51(gBlocks.SelectMany(b => b.Element("Params")!.Elements("IV")), "Value"),
                "F154: IV блоков (INITIALVALUE состава) совпали с эталоном");
            GoldenSceneChecks51(gLinks, mLinks, gPrims, mPrims);
            GoldenCardChecks51(gCards, mCards, gRoot, mRoot);

            var audit = ScadaCardAuditService.Audit(("F154 real", output.Files[0].Xml.Replace("\b", "")));
            Check(audit.Ok, $"F154: аудит карточек реального POU — без ошибок ({audit.Summary})");
            int unknownBuiltins = output.Warnings.Count(w => w.Contains("встроенного блока"));
            Check(unknownBuiltins == 0,
                $"F154: имена всех встроенных блоков шаблона известны (не задано: {unknownBuiltins})");
        }

        /// <summary>Значения атрибутов Params блоков (мультимножество).</summary>
        private static string Params51(IEnumerable<XElement> blocks, string attribute) =>
            Values51(blocks.Select(b => b.Element("Params")).Where(p => p != null).Select(p => p!), attribute);

        /// <summary>Ключи карточек «Info=Name» (мультимножество) для сверки с эталоном.</summary>
        private static string CardKeys51(IEnumerable<XElement> cards) =>
            string.Join("|", cards.Select(c => (string?)c.Attribute("Info") + "=" + (string?)c.Attribute("Name"))
                .OrderBy(v => v, StringComparer.Ordinal));

        /// <summary>Запись файла на диск как в генерации: UTF-8 с BOM, реальный байт 0x08 в KLPath,
        /// декларация и все разделы формата.</summary>
        private static void FileWriteChecks51()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, "F154: файл для проверки записи не собран");
                return;
            }
            string path = Path.Combine(Path.GetTempPath(), $"iosmoke_f154_{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(path, output.Files[0].Xml, new System.Text.UTF8Encoding(true));
                byte[] bytes = File.ReadAllBytes(path);
                Check(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                    "F154: файл записан в UTF-8 с BOM (как выгрузка SCADA)");
                Check(Array.IndexOf(bytes, (byte)0x08) > 0,
                    "F154: в файле есть байт 0x08 (разделитель сегментов KLPath)");
                string text = File.ReadAllText(path);
                Check(text.Contains("<BufScadaPOUS>") && text.Contains("<ISACARDSINFO>") &&
                      text.Contains("<IV>FALSE"),
                    "F154: записанный файл содержит шапку, карточки и IV блоков");
                Check(new FileInfo(path).Length > 3000,
                    $"F154: размер файла — {new FileInfo(path).Length} байт");
            }
            finally
            {
                try { File.Delete(path); } catch { /* файл мог остаться открытым */ }
            }
        }

        /// <summary>Интерфейс, зависимости и документация F154.</summary>
        private static void DocsAndUiChecks51()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("BufScadaPOUS") && builder.Contains("ISACARDSINFO") &&
                  builder.Contains("ISAOBJSINFO") && builder.Contains("COLORSTYLES"),
                "F154: сборщик POU пишет все разделы формата BufScadaPOUS");
            Check(builder.Contains("GroupSeparator") && builder.Contains("PathSeparatorPlaceholder"),
                "F154: разделитель 0x08 пишется через плейсхолдер (символ недопустим в XML)");
            Check(builder.Contains("INITIALVALUE") || builder.Contains("InitialValue"),
                "F154: IV блоков берётся из INITIALVALUE объекта состава");

            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("ScadaPouFileBuilder.Build(") && vm.Contains("ScadaPouFileBuilder.BuildPou("),
                "F154: генерация и предпросмотр окна используют сборщик полного POU");
            Check(vm.Contains("LoadGenSettings") && vm.Contains("SaveGenSettings"),
                "F154: параметры POU читаются и сохраняются в базе");

            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Параметры POU (F154)") && win.Contains("{Binding PouBaseT11Id}") &&
                  win.Contains("{Binding PouColorStyles}") && win.Contains("Сохранить параметры POU"),
                "F154: вкладка «Параметры POU (F154)» с полями и кнопкой сохранения");
            Check(win.Contains("Взять стили из библиотеки") && win.Contains("{Binding PouColorStylesStatus}"),
                "F156: на вкладке есть кнопка «Взять стили из библиотеки» и строка состояния палитры");

            string svc = ReadRepoFile(@"IO_PJT\Services\ScadaPouObjectService.cs");
            Check(svc.Contains("GenSettingPrefix") && svc.Contains("\"Pou.\""),
                "F154: ключи настроек POU хранятся с префиксом «Pou.» в SCADA_TEHOBJ_SETTINGS");
            string lib = ReadRepoFile(@"IO_PJT\Services\ScadaLibraryService.cs");
            Check(lib.Contains("DISC"),
                "F154: DISC объекта состава читается из библиотеки (имя карточки)");

            Check(AppInfo.Version == "1.76", $"F154: версия программы 1.76 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F154"), "F154: ТЗ дополнено пунктом F154");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F154"), "F154: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("ScadaPouFileBuilder"),
                "F154: AI_SPEC описывает сборщик полного POU");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("F154"),
                "F154: руководство пользователя описывает генерацию POU по тех.объектам");
        }

        private static void GoldenSceneChecks51(List<XElement> gLinks, List<XElement> mLinks,
            List<XElement> gPrims, List<XElement> mPrims)
        {
            Check(mLinks.Count == gLinks.Count && mLinks.Count == 16,
                $"F154: связей как в эталоне — {mLinks.Count}/{gLinks.Count}");
            Check(Values51(mLinks, "GetBitNum") == Values51(gLinks, "GetBitNum"),
                "F154: GetBitNum связей совпали с эталоном");
            Check(Ports51(mLinks) == Ports51(gLinks),
                "F154: порты связей (Stat/Cb/Coff/…) совпали с эталоном");
            Check(mLinks.All(l => l.Attribute("Negative") != null && l.Attribute("UserEdit") != null &&
                                  l.Attribute("asPointer") != null && l.Attribute("ConvertTo") != null),
                "F154: у связей реального POU полный набор атрибутов");
            Check(mPrims.Count == gPrims.Count && mPrims.Count == 3,
                $"F154: подписей как в эталоне — {mPrims.Count}/{gPrims.Count}");
            Check(Values51(mPrims, "BrushColor") == Values51(gPrims, "BrushColor") &&
                  Values51(mPrims, "DRAWTYPE") == Values51(gPrims, "DRAWTYPE"),
                "F154: оформление подписей (цвет/тип) совпало с эталоном");
        }

        /// <summary>Карточки, шапка и разделы реального POU против эталона.</summary>
        private static void GoldenCardChecks51(List<XElement> gCards, List<XElement> mCards,
            XElement gRoot, XElement mRoot)
        {
            Check(mCards.Count == gCards.Count && mCards.Count == 11,
                $"F154: карточек как в эталоне — {mCards.Count}/{gCards.Count}");
            Check(CardKeys51(mCards) == CardKeys51(gCards),
                "F154: Info и Name карточек совпали с эталоном");
            Check(mCards.Select(c => ((string?)c.Attribute("KLPath") ?? "").Replace("\u0008", "␈")).Distinct()
                    .SequenceEqual(new[] { "РСУ␈EBSM␈DVG0033-01" }),
                "F154: KLPath карточек как в эталоне — «РСУ␈EBSM␈DVG0033-01»");

            var gCommon = gRoot.Element("Common")!;
            var mCommon = mRoot.Element("Common")!;
            Check((string?)gCommon.Attribute("ControllerTypeName") == (string?)mCommon.Attribute("ControllerTypeName") &&
                  (string?)gCommon.Attribute("ResuorceID") == (string?)mCommon.Attribute("ResuorceID"),
                "F154: шапка Common совпала с эталоном (контроллер и ресурс)");
            Check(Values51(mRoot.Element("ISAOBJSINFO")!.Elements("rec"), "ID") ==
                  Values51(gRoot.Element("ISAOBJSINFO")!.Elements("rec"), "ID"),
                "F154: ISAOBJSINFO (используемые объекты библиотеки) как в эталоне");
            // F156: палитра теперь берётся из библиотеки (а не только из настроек), поэтому сверяется
            // не состав палитры, а то, что КАЖДАЯ ссылка шаблона (0x20000000|ID−1) разрешается
            var styleIds = new HashSet<string>();
            foreach (var rec in mRoot.Element("COLORSTYLES")?.Elements("rec") ?? Enumerable.Empty<XElement>())
            {
                string id = (string?)rec.Attribute("ID") ?? "";
                if (id.Length > 0) styleIds.Add(id);
            }
            var refIds = mRoot.Descendants("OnePrim")
                .SelectMany(p => new[] { (string?)p.Attribute("BrushColor"), (string?)p.Attribute("PenColor") })
                .Select(v => int.TryParse(v, out int n) ? ScadaPouFileBuilder.ColorStyleIdOf(n) : null)
                .Where(id => id != null)
                .Select(id => id!.Value.ToString())
                .Distinct()
                .ToList();
            Check(styleIds.Count > 0 && refIds.All(styleIds.Contains),
                "F156: все ссылки шаблона на цветовые стили разрешены палитрой " +
                $"(записей {styleIds.Count}, ссылок {refIds.Count}: {string.Join(",", refIds)})");
            if (gRoot.Element("COLORSTYLES") != null)
                Log("F156: в эталоне есть COLORSTYLES — состав палитры сверяется по ссылкам шаблона");
        }
    }
}
