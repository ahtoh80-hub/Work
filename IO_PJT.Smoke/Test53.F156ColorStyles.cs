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
        // ===== 53. F156: палитра цветовых стилей (COLORSTYLES) =====

        /// <summary>F156: сгенерированный POU не содержал раздела <c>COLORSTYLES</c>, поэтому SCADA
        /// не могла разрешить заливку подписи — в журнале «Ошибка определения BrushColor … не найден
        /// раздел: "COLORSTYLES"», подпись красная. Причина: цвет подписи в шаблонах — не цвет, а
        /// ССЫЛКА <c>0x20000000 | (ID стиля − 1)</c>, а палитра (ID/Name/Color) в шаблоне не хранится;
        /// она есть в самой библиотеке («Библиотека.xml» — 31 запись). Проверяется: разбор ссылки,
        /// чтение палитры библиотеки, объединение с настройкой, недостающий стиль ID 160 (белый,
        /// F158 — с полным проектным именем «№_TenixClosedWindow», а не выдуманным «я_Белый»),
        /// предупреждение о неразрешённой ссылке и наличие раздела в файле.</summary>
        private static void Test53_F156ColorStyles()
        {
            Log("=== Тест 53: F156 — палитра цветовых стилей (COLORSTYLES) в POU ===");
            ReferenceDecodeChecks53();
            PaletteChecks53();
            GeneratedPouChecks53();
            MissingStyleChecks53();
            RealLibraryChecks53();
            RealPouColorStylesChecks53();
            RealExportChecks53();
            DocsAndUiChecks53();
        }

        /// <summary>Кодировка ссылки на стиль: значение PENCOLOR/BRUSHCOLOR ≥ 0x20000000 — это ID стиля
        /// минус один; 536870911 («цвета нет») и обычные цвета ссылками не являются.</summary>
        private static void ReferenceDecodeChecks53()
        {
            Check(ScadaPouFileBuilder.ColorStyleIdOf(536871071) == 160 &&
                  ScadaPouFileBuilder.ColorStyleIdOf(536870939) == 28 &&
                  ScadaPouFileBuilder.ColorStyleIdOf(536871086) == 175,
                "F156: ссылка 0x20000000|(ID−1) разбирается: 536871071 → 160, 536870939 → 28, 536871086 → 175");
            Check(ScadaPouFileBuilder.ColorStyleIdOf(536870912) == 1 &&
                  ScadaPouFileBuilder.ColorStyleIdOf(536870911) == null,
                "F156: база ссылки — стиль ID 1, «цвета нет» (536870911) — не ссылка");
            Check(new[] { 0, 255, 15461355, 16777215 }.All(v => ScadaPouFileBuilder.ColorStyleIdOf(v) == null),
                "F156: обычные цвета (0, 255, 15461355, 16777215) ссылками на стиль не считаются");
            Check(ScadaPouFileBuilder.ColorStyleRefBase == 0x20000000 &&
                  ScadaPouFileBuilder.NoColorValue == 536870911,
                "F156: константы формата — база 0x20000000 и «цвета нет» 0x1FFFFFFF");
        }

        /// <summary>Разбор, объединение и форматирование записей палитры.</summary>
        private static void PaletteChecks53()
        {
            var recs = ScadaPouFileBuilder.ParseColorStyles(
                "<rec ID=\"160\" Name=\"№_TenixClosedWindow\" Color=\"16777215\"/>");
            Check(recs.Count == 1 && recs[0].Id == 160 &&
                  recs[0].Name == "№_TenixClosedWindow" && recs[0].Color == 16777215,
                "F156: запись палитры разбирается (ID/Name/Color)");
            var wrapped = ScadaPouFileBuilder.ParseColorStyles(
                "<COLORSTYLES><rec ID=\"5\" Name=\"O,M,I,A,D-буквы\" Color=\"16760576\"/></COLORSTYLES>");
            Check(wrapped.Count == 1 && wrapped[0].Id == 5,
                "F156: палитра разбирается и в обёртке <COLORSTYLES>");
            Check(ScadaPouFileBuilder.ParseColorStyles("").Count == 0 &&
                  ScadaPouFileBuilder.ParseColorStyles("мусор").Count == 0 &&
                  ScadaPouFileBuilder.ParseColorStyles("<rec ID=\"\" Color=\"1\"/>").Count == 0,
                "F156: пустой/неразборчивый текст и запись без ID дают пустую палитру (исключений нет)");

            var merged = ScadaPouFileBuilder.MergeColorStyles(
                "<rec ID=\"160\" Name=\"своё\" Color=\"1\"/>",
                "<rec ID=\"160\" Name=\"библиотека\" Color=\"2\"/>" +
                "<rec ID=\"35\" Name=\"я_TenixClosedWindow\" Color=\"15790320\"/>");
            Check(merged.Count == 2 && merged[0].Id == 35 && merged[1].Id == 160 &&
                  merged[1].Name == "своё",
                "F156: источники объединяются по ID — поле настроек приоритетнее библиотеки, порядок по ID");
            Check(ScadaPouFileBuilder.FormatColorStyles(merged) ==
                  "<rec ID=\"35\" Name=\"я_TenixClosedWindow\" Color=\"15790320\" />\r\n" +
                  "<rec ID=\"160\" Name=\"своё\" Color=\"1\" />",
                "F156: палитра форматируется по записи на строку (обратный разбор совпадает)");
        }

        /// <summary>Собранный POU: палитра библиотеки + стиль, на который ссылается подпись; сами
        /// ссылки в подписях не переписываются (SCADA разрешит их по палитре файла).</summary>
        private static void GeneratedPouChecks53()
        {
            var catalog = Catalog51();
            catalog.ColorStylesText = "<rec ID=\"35\" Name=\"я_TenixClosedWindow\" Color=\"15790320\"/>" +
                                      "\r\n<rec ID=\"21\" Name=\"Цвет текста\" Color=\"4079166\"/>";
            catalog.ColorStyles.Add(new ScadaLibraryColorStyle
            {
                Id = 35, Name = "я_TenixClosedWindow", Color = 15790320
            });
            catalog.ColorStyles.Add(new ScadaLibraryColorStyle { Id = 21, Name = "Цвет текста", Color = 4079166 });

            var settings = Settings51();
            settings.ColorStyles = "";   // палитра целиком из библиотеки (F156)
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 1, $"F156: POU с палитрой библиотеки собран ({output.Summary})");
            if (output.Files.Count == 0) return;

            var root = Parse51(output.Files[0].Xml).Root!;
            var ids = new List<string>();
            foreach (var rec in root.Element("COLORSTYLES")?.Elements("rec") ?? Enumerable.Empty<XElement>())
            {
                string id = (string?)rec.Attribute("ID") ?? "";
                if (id.Length > 0) ids.Add(id);
            }
            Check(string.Join(",", ids) == "21,35,160",
                $"F156: в файле есть COLORSTYLES — палитра библиотеки + стиль по ссылке ({string.Join(",", ids)})");
            var added = root.Element("COLORSTYLES")?.Elements("rec")
                .FirstOrDefault(r => (string?)r.Attribute("ID") == "160");
            Check(added != null && (string?)added.Attribute("Name") == ScadaPouFileBuilder.DefaultColorStyleName &&
                  (string?)added.Attribute("Color") == "16777215",
                $"F158: дописанный стиль ID 160 — полное проектное имя «{ScadaPouFileBuilder.DefaultColorStyleName}» " +
                $"(а не «я_Белый»), цвет белый ({(string?)added?.Attribute("Name")}, {(string?)added?.Attribute("Color")})");
            Check(!(root.Element("COLORSTYLES")?.Elements("rec")
                      .Any(r => (string?)r.Attribute("Name") == "я_Белый") ?? false),
                "F158: выдуманного стиля «я_Белый» в палитре нет (SCADA не создаёт новый стиль)");
            var order = root.Elements().Select(e => e.Name.LocalName).ToList();
            Check(order.IndexOf("COLORSTYLES") == order.IndexOf("POUS") + 1,
                "F156: раздел COLORSTYLES стоит сразу после POUS (как в выгрузке SCADA)");
            Check(output.Warnings.Count == 0,
                $"F156: при полной палитре предупреждений нет ({string.Join("; ", output.Warnings)})");

            var label = root.Descendants("OnePrim")
                .FirstOrDefault(p => (string?)p.Attribute("BrushColor") == "536871071");
            Check(label != null,
                "F156: ссылка подписи на стиль (536871071 → ID 160) сохраняется как есть");

            string status = ScadaPouFileBuilder.ColorStylesStatus("", catalog, catalog.Templates);
            Check(status.Contains("в библиотеке: 2") && status.Contains("ID 160") &&
                  status.Contains(ScadaPouFileBuilder.DefaultColorStyleName) &&
                  !status.Contains("не хватает"),
                $"F156: строка состояния палитры показывает источники и дополнение («{status}»)");
        }

        /// <summary>Ссылка на стиль, которого нет ни в настройке, ни в библиотеке: предупреждение с ID
        /// и подписью (иначе SCADA молча красит красным); раздел при этом всё равно пишется.</summary>
        private static void MissingStyleChecks53()
        {
            var catalog = Catalog51();
            var template = catalog.Templates[0];
            var label = template.Primitives.First(p => p.GroBjType == "1");
            label.BrushColor = ScadaPouFileBuilder.ColorStyleRefBase + 199;   // ссылка на стиль ID 200
            var settings = Settings51();
            settings.ColorStyles = "<rec ID=\"35\" Name=\"я_TenixClosedWindow\" Color=\"15790320\"/>";

            var output = ScadaPouFileBuilder.BuildPou(catalog, template,
                Row51("_2622_PM_7001A", "Насос 2622-P-7001A"), settings);
            string? warn = output.Warnings.FirstOrDefault(w => w.Contains("ID 200"));
            Check(warn != null && warn.Contains("красный") && warn.Contains("подпись"),
                $"F156: неразрешённая ссылка на стиль — предупреждение с ID и подписью («{warn}»)");
            Check(output.Files.Count == 1 && output.Files[0].Xml.Contains("<COLORSTYLES>"),
                "F156: раздел COLORSTYLES пишется и при неполной палитре (без него SCADA не разрешит ничего)");
        }

        /// <summary>Реальная библиотека заказчика: палитра из 31 записи, стиль «я_TenixClosedWindow»
        /// (ID 35) и единственная неразрешённая ссылка — ID 160 (её закрывает дополнение по умолчанию).</summary>
        private static void RealLibraryChecks53()
        {
            string file = Path.Combine("Work", "_Генерация POU по таблице техн.объектов", "Библиотека.xml");
            if (!File.Exists(file)) file = Path.Combine("..", file);
            if (!File.Exists(file))
            {
                Log("F156: Библиотека.xml не найдена — проверки палитры реального экспорта пропущены");
                return;
            }

            var lib = new ScadaLibraryService().Load(file, computeHash: false);
            Check(lib.ColorStyleCount == 31,
                $"F156: палитра библиотеки прочитана — {lib.ColorStyleCount} записей");
            var closed = lib.FindColorStyle(35);
            Check(closed != null && closed.Name == "я_TenixClosedWindow" && closed.Color == 15790320,
                $"F156: стиль ID 35 — «{closed?.Name}» (цвет {closed?.Color})");
            Check(lib.ColorStylesText.Contains("<rec ID=\"35\"") && lib.FindColorStyle(162)?.Color == 255,
                "F156: текст палитры сохранён для поля настроек («я_Красный» = 255)");

            var refs = ScadaPouFileBuilder.ColorStyleRefs(lib.Templates);
            var present = lib.ColorStyles.Select(c => c.Id).ToHashSet();
            var missing = refs.Keys.Where(id => !present.Contains(id)).ToList();
            Check(missing.Count == 1 && missing[0] == 160,
                $"F156: в палитре библиотеки нет ровно одного стиля — ID 160 " +
                $"({refs[160].Uses} ссылок: {refs[160].Sample})");
            var all = ScadaPouFileBuilder.MergeColorStyles("", lib.ColorStylesText,
                ScadaPouFileBuilder.DefaultColorStyles);
            Check(refs.Keys.All(id => all.Any(c => c.Id == id)),
                $"F156: с дополнением по умолчанию все {refs.Count} ссылок шаблонов разрешены " +
                $"({all.Count} записей палитры)");
            var fallback = all.FirstOrDefault(c => c.Id == 160);
            Check(fallback != null && fallback.Name == "№_TenixClosedWindow" && fallback.Color == 16777215 &&
                  all.All(c => c.Name != "я_Белый"),
                $"F158: стиль ID 160 дописан с полным проектным именем «{fallback?.Name}» (цвет {fallback?.Color}), " +
                "выдуманного «я_Белый» нет");

            string status = ScadaPouFileBuilder.ColorStylesStatus("", lib, lib.Templates);
            Check(status.Contains("в библиотеке: 31") && !status.Contains("не хватает"),
                $"F156: состояние палитры реальной библиотеки — без «не хватает» («{status}»)");
        }

        /// <summary>Сквозная проверка на файлах заказчика («Библиотека.xml» + тип DVG_v2/шаблон
        /// DVG0033): собранный POU содержит COLORSTYLES с палитрой библиотеки и стилем ID 160,
        /// а все ссылки подписей (в т.ч. 536871071 → 160) разрешаются этой палитрой.</summary>
        private static void RealPouColorStylesChecks53()
        {
            string libFile = Path.Combine("Work", "_Генерация POU по таблице техн.объектов", "Библиотека.xml");
            if (!File.Exists(libFile)) libFile = Path.Combine("..", libFile);
            if (!File.Exists(libFile)) return;
            var lib = new ScadaLibraryService().Load(libFile, computeHash: false);
            var template = lib.FindTypeByName("DVG_v2")?.Templates.FirstOrDefault(t => t.Name == "DVG0033");
            if (template == null)
            {
                Log("F156: шаблон DVG0033 в библиотеке не найден — сквозная проверка палитры пропущена");
                return;
            }

            var settings = Settings51();
            settings.ColorStyles = "";        // палитра берётся из библиотеки
            settings.InstancesPerPou = 4;
            var plan = ScadaPouObjectService.BuildPlan(lib,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(lib, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, "F156: POU реального шаблона DVG0033 не собран");
                return;
            }

            var root = Parse51(output.Files[0].Xml).Root!;
            var recs = root.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(recs.Count == lib.ColorStyleCount + 1 &&
                  recs.Any(r => (string?)r.Attribute("ID") == "160" &&
                                (string?)r.Attribute("Name") == "№_TenixClosedWindow" &&
                                (string?)r.Attribute("Color") == "16777215"),
                $"F156/F158: POU реального DVG0033 — палитра библиотеки ({lib.ColorStyleCount}) + стиль ID 160 " +
                $"«№_TenixClosedWindow» белый (записей {recs.Count}, имя " +
                $"{recs.FirstOrDefault(r => (string?)r.Attribute("ID") == "160")?.Attribute("Name")?.Value}, " +
                $"цвет {recs.FirstOrDefault(r => (string?)r.Attribute("ID") == "160")?.Attribute("Color")?.Value})");
            var ids = recs.Select(r => (string?)r.Attribute("ID") ?? "").ToHashSet();
            var labelRefs = root.Descendants("OnePrim")
                .SelectMany(p => new[] { (string?)p.Attribute("BrushColor"), (string?)p.Attribute("PenColor") })
                .Select(v => int.TryParse(v, out int n) ? ScadaPouFileBuilder.ColorStyleIdOf(n) : null)
                .Where(id => id != null)
                .Select(id => id!.Value.ToString())
                .Distinct()
                .ToList();
            Check(labelRefs.Count > 0 && labelRefs.All(ids.Contains),
                $"F156: все ссылки подписей реального POU разрешены палитрой файла " +
                $"({string.Join(",", labelRefs)} при {ids.Count} записях)");
            Check(!output.Warnings.Any(w => w.Contains("цветовой стиль")),
                "F156: предупреждений о неразрешённых цветовых стилях нет");

            // F156.1: подпись-легенда входов FCOM16 (16 строк «Защита отключить» … «Управл. МЩУ»)
            // переносится в POU как есть — с координатами и размером шаблона (680,65 110×315)
            var legend = root.Descendants("OnePrim").FirstOrDefault(p =>
                (p.Element("PARAMS")?.Value ?? "").Contains("Управл. МЩУ", StringComparison.Ordinal));
            Check(legend != null &&
                  (string?)legend.Attribute("X") == "680" && (string?)legend.Attribute("Y") == "65" &&
                  (string?)legend.Attribute("WIDTH") == "110" && (string?)legend.Attribute("HEIGHT") == "315",
                "F156.1: подпись-легенда FCOM16 перенесена с координатами шаблона " +
                $"({(string?)legend?.Attribute("X")},{(string?)legend?.Attribute("Y")} " +
                $"{(string?)legend?.Attribute("WIDTH")}×{(string?)legend?.Attribute("HEIGHT")})");
            string legendParams = legend?.Element("PARAMS")?.Value ?? "";
            string legendText = LegendText53(legendParams);
            int legendParts = legendText.Split(';').Count(part => part.Trim().Length > 0);
            Check(legendParts >= 16,
                $"F156.1: в подписи-легенде все 16 расшифровок входов ({legendParts})");

            // F156.1: видимость — подпись целиком внутри блока FCOM16; слой FBD в SCADA рисуется
            // поверх GrObj, поэтому генератор обязан предупредить (иначе текст «пропадает» молча)
            var covered = ScadaPouFileBuilder.CoveredLabels(template);
            Check(covered.Count > 0 && covered.Any(c => c.Text.Contains("Управл. МЩУ", StringComparison.Ordinal)),
                $"F156.1: перекрытые блоками подписи шаблона найдены ({covered.Count}: " +
                string.Join(", ", covered.Take(3).Select(c => $"«{c.Text}» ≈ {c.BlockText}")) + ")");
            Check(output.Warnings.Any(w => w.Contains("перекрыта")),
                "F156.1: генерация предупреждает о подписи, перекрытой блоком");

            // F156.2: «на первый план» — порядок в GrObj; перекрытая подпись выводится ПОСЛЕДНЕЙ
            var grPrims = root.Descendants("OnePOU").FirstOrDefault()?.Element("GrObj")
                              ?.Elements("OnePrim").ToList() ?? new List<XElement>();
            Check(grPrims.Count >= 2 && ReferenceEquals(grPrims[grPrims.Count - 1], legend),
                $"F156.2: подпись из-под блока идёт последней в GrObj «на первый план» " +
                $"({grPrims.Count} подписей)");

            // F156.2/F161: опция «текст подписей из-под блоков — в блок» (Params/@T11Text блока)
            XElement? Fcom() => root.Descendants("Block").FirstOrDefault(b =>
                (string?)b.Element("Graphics")?.Attribute("X") == "650" &&
                (string?)b.Element("Graphics")?.Attribute("Y") == "50");
            Check((string?)Fcom()?.Element("Params")?.Attribute("T11Text") == "",
                "F156.2: по умолчанию Params/@T11Text блока FCOM16 пуст (как в шаблоне)");
            ScadaPouGenSettings WithBlock(bool cardBlocks)
            {
                var s2 = new ScadaPouGenSettings
                {
                    BasePouId = settings.BasePouId,
                    BasePouNum = settings.BasePouNum,
                    BaseT11Id = settings.BaseT11Id,
                    BaseCardId = settings.BaseCardId,
                    IdStride = settings.IdStride,
                    PouWidth = settings.PouWidth,
                    PouHeight = settings.PouHeight,
                    ColorStyles = "",
                    CoveredLabelsInBlock = true,
                    CoveredLabelsInCardBlocks = cardBlocks
                };
                return s2;
            }
            string FcomText(ScadaPouGenSettings gen, out ScadaPouBuildOutput built)
            {
                var p2 = ScadaPouObjectService.BuildPlan(lib,
                    new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, gen);
                built = ScadaPouFileBuilder.Build(lib, p2, gen);
                var r2 = built.Files.Count > 0 ? Parse51(built.Files[0].Xml).Root : null;
                return (string?)r2?.Descendants("Block").FirstOrDefault(b =>
                    (string?)b.Element("Graphics")?.Attribute("X") == "650" &&
                    (string?)b.Element("Graphics")?.Attribute("Y") == "50")?.Element("Params")?.Attribute("T11Text") ?? "";
            }
            // F161: у FCOM16 есть карточка, а её тег = UPPER(Info)+T11Text (F109) — по умолчанию
            // текст в такой блок НЕ пишется, и предупреждение объясняет причину
            string guardedText = FcomText(WithBlock(false), out var outputGuarded);
            Check(guardedText.Length == 0 &&
                  outputGuarded.Warnings.Any(w => w.Contains("карточка", StringComparison.Ordinal) &&
                                                  w.Contains("T11Text", StringComparison.Ordinal)),
                "F161: «в блок» без «…и в блоки с карточкой» — T11Text блока с карточкой не меняется, " +
                "причина в предупреждении");
            string fcomText = FcomText(WithBlock(true), out var output2);
            Check(fcomText.Contains("Управл. МЩУ", StringComparison.Ordinal),
                $"F161: с разрешённым переносом в блоки с карточкой текст легенды попадает в FCOM16 " +
                $"(T11Text: «{Shorten53(fcomText)}»)");
            Check(output2.CoveredTextCount > 0 && output2.CoveredLabelCount == covered.Count,
                $"F161: счётчики сборки — перекрытых подписей {output2.CoveredLabelCount}, " +
                $"текстов в блок {output2.CoveredTextCount}");
            var root2 = output2.Files.Count > 0 ? Parse51(output2.Files[0].Xml).Root : null;
            Check((string?)root2?.Descendants("OnePrim").FirstOrDefault(p =>
                      (p.Element("PARAMS")?.Value ?? "").Contains("Управл. МЩУ", StringComparison.Ordinal))
                      ?.Attribute("X") == "680",
                "F156.2: подпись при этом остаётся на своих координатах (680)");
        }

        /// <summary>Короткая строка для сообщения теста.</summary>
        private static string Shorten53(string text) =>
            text.Length > 60 ? text.Substring(0, 60) + "…" : text;

        /// <summary>Выгрузка живого POU (<c>Work\_Шаблоны\242134234234.xml</c>): в ней есть COLORSTYLES
        /// ровно из тех стилей, на которые ссылаются её примитивы — подтверждение правила
        /// «ID = индекс + 1» и места раздела.</summary>
        private static void RealExportChecks53()
        {
            string file = Path.Combine("Work", "_Шаблоны", "242134234234.xml");
            if (!File.Exists(file)) file = Path.Combine("..", file);
            if (!File.Exists(file))
            {
                Log("F156: выгрузка POU с COLORSTYLES (242134234234.xml) не найдена — сверка пропущена");
                return;
            }

            // выгрузки заказчика бывают с битой кодировкой (в ISAOBJSINFO невалидные байты) — поэтому
            // разбор текстовый: XML-парсер на таком файле падает ещё до COLORSTYLES
            string text = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file));
            int open = text.IndexOf("<COLORSTYLES>", StringComparison.Ordinal);
            int close = text.IndexOf("</COLORSTYLES>", StringComparison.Ordinal);
            var recs = new Dictionary<string, string>();
            if (open >= 0 && close > open)
                foreach (Match m in Regex.Matches(text.Substring(open, close - open),
                             "ID=\"(?<id>\\d+)\"\\s+Name=\"(?<name>[^\"]*)\""))
                    recs[m.Groups["id"].Value] = m.Groups["name"].Value;
            var refIds = Regex.Matches(text, "(?:BrushColor|PenColor)=\"(?<v>\\d+)\"")
                .Select(m => int.TryParse(m.Groups["v"].Value, out int n) ? ScadaPouFileBuilder.ColorStyleIdOf(n) : null)
                .Where(id => id != null)
                .Select(id => id!.Value.ToString())
                .Distinct()
                .ToList();
            Check(recs.Count == 3 && refIds.Count == 3 && refIds.All(recs.ContainsKey),
                "F156: в выгрузке POU ссылки разрешаются палитрой того же файла " +
                $"({string.Join(",", refIds)} → {string.Join(",", recs.Keys)})");
            Check(recs.TryGetValue("156", out string? n156) && n156 == "Фон мнемосхемы 2" &&
                  recs.TryGetValue("28", out string? n28) && n28 == "я_TeconLogo",
                "F156: правило «ID = индекс + 1» подтверждено выгрузкой SCADA (155→156, 27→28, 174→175)");
            int pousEnd = text.IndexOf("</POUS>", StringComparison.Ordinal);
            Check(pousEnd > 0 && open == pousEnd + "</POUS>".Length,
                "F156: в выгрузке SCADA COLORSTYLES стоит сразу после POUS");
        }

        /// <summary>Значение <c>[TEXT]</c> из PARAMS подписи (первая строка с ключом).</summary>
        private static string LegendText53(string raw)
        {
            foreach (string line in raw.Replace("\r", "").Split('\n'))
                if (line.StartsWith("[TEXT]=", StringComparison.Ordinal)) return line.Substring("[TEXT]=".Length);
            return "";
        }

        /// <summary>Версия, разметка окна и документация F156.</summary>
        private static void DocsAndUiChecks53()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("ColorStyleIdOf") && builder.Contains("DefaultColorStyles") &&
                  builder.Contains("BuildColorStyles") && builder.Contains("ColorStyleRefs"),
                "F156: сборщик разбирает ссылки на стили и собирает палитру COLORSTYLES");
            string lib = ReadRepoFile(@"IO_PJT\Services\ScadaLibraryService.cs");
            Check(lib.Contains("ReadColorStyles") && lib.Contains("ColorStyles"),
                "F156: палитра читается из экспорта библиотеки (раздел COLORSTYLES)");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("TakeColorStylesCommand") && vm.Contains("ColorStylesStatus"),
                "F156: окно передаёт палитру и считает состояние ссылок");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Взять стили из библиотеки") && win.Contains("{Binding PouColorStylesStatus}"),
                "F156: на вкладке «Параметры POU» есть кнопка палитры и строка состояния");
            Check(AppInfo.Version == "1.76", $"F158: версия программы 1.76 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F156"), "F156: ТЗ дополнено пунктом F156");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F156"), "F156: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F156"), "F156: AI_SPEC описывает палитру стилей");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("COLORSTYLES"),
                "F156: руководство пользователя описывает палитру COLORSTYLES");

            // F158: полное проектное имя дописываемого стиля — в коде, документации и руководстве
            Check(builder.Contains("DefaultColorStyleName") &&
                  builder.Contains("\"№_TenixClosedWindow\"") && !builder.Contains("я_Белый"),
                "F158: имя доп-стиля ID 160 берётся из DefaultColorStyleName, «я_Белый» из сборщика убран");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F158"), "F158: ТЗ дополнено пунктом F158");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F158"), "F158: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F158"), "F158: AI_SPEC описывает полное имя стиля");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("№_TenixClosedWindow"),
                "F158: руководство пользователя называет имя дописываемого стиля");
        }
    }
}
