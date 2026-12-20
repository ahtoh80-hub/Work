using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 58. F163: код для вставки в POU (формат копирования SCADA) =====

        /// <summary>F163: импорт POU-файла не передаёт порядок слоёв (F161.1), поэтому нужен второй
        /// вид выдачи — текст «как из буфера обмена SCADA» (<c>AGRAPH&gt;&gt;</c> +
        /// <c>&lt;BufScada PageMode="4"&gt;</c>), который вставляют в открытый POU и уже там двигают
        /// подписи над блоками. Проверяется: формат кадра (образец заказчика
        /// <c>…DVG0033_1.txt</c>: 136 блоков, 128 связей, 24 элемента графики, отступы 2/4/6/8/10),
        /// совпадение блоков/связей/графики с нашим .xml, «только используемые» разделы
        /// (карточки/объекты состава), F163.1 — цвета литералами вместо ссылок на стили,
        /// пагинация по POU, запись .txt без BOM и версия/доки.</summary>
        private static void Test58_F163ClipboardPou()
        {
            Log("=== Тест 58: F163 — код для вставки в POU (AGRAPH>> + BufScada) ===");
            BuildChecks58();
            TextChecks58();
            EncodingChecks58();
            UsedSectionsChecks58();
            MultiPouChecks58();
            FileWriteChecks58();
            SampleChecks58();
            RealSampleChecks58();
            DocsAndUiChecks58();
        }

        /// <summary>Запись кода вставки: имя файла, счётчики, константы формата.</summary>
        private static void BuildChecks58()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);

            Check(output.ClipboardPous.Count == output.PouCount && output.PouCount == 1,
                $"F163: код вставки собирается для каждого POU ({output.ClipboardPous.Count} из {output.PouCount})");
            var cp = output.ClipboardPous[0];
            Check(cp.PouName == "_2622_PM_7001A" && cp.PageId == 20984 &&
                  cp.FileSeq == 1 && cp.PouIndex == 1,
                $"F163: имя POU и PageID берутся из OnePOU ({cp.PouName}, PageID {cp.PageId})");
            Check(cp.FileName == "1000_D_SC_B03_2_DVG_v2_DVG0033_1_01__2622_PM_7001A.txt",
                $"F163: имя .txt — база группы + номер файла + номер POU + имя POU («{cp.FileName}»)");
            Check(cp.BlockCount == 11 && cp.LinkCount == 4 && cp.PrimCount == 2 && cp.CardCount == 7,
                $"F163: счётчики кода вставки — блоков {cp.BlockCount}, связей {cp.LinkCount}, " +
                $"подписей {cp.PrimCount}, карточек {cp.CardCount}");

            Check(ScadaPouFileBuilder.ClipboardPrefix == "AGRAPH>>" &&
                  ScadaPouFileBuilder.ClipboardPageMode == 4 &&
                  ScadaPouFileBuilder.ClipboardExtension == ".txt" &&
                  ScadaPouFileBuilder.ClipboardIndexFileName == "_index.txt",
                "F163: константы формата — AGRAPH>>, PageMode 4, .txt, _index.txt");
            Check(ScadaPouFileBuilder.ClipboardFileName("a b", 0, 0, "POU 1/x") == "a_b_1_01_POU_1_x.txt",
                "F163: имя файла чистится правилом F37 и зажимает номера (0 → 1)");
            Check(ScadaPouFileBuilder.ClipboardFileName(null, 2, 3, null) == "POU_2_03_POU.txt",
                "F163: пустые база/имя POU заменяются на «POU»");
        }

        /// <summary>Текст кадра: префикс, декларация, отступы, CRLF, реальный 0x08, отсутствие
        /// POUS/OnePOU, атрибуты Common, перенос блоков/связей/графики из .xml.</summary>
        private static void TextChecks58()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            string text = output.ClipboardPous[0].Text;
            string xml = output.Files[0].Xml;

            Check(text.StartsWith("AGRAPH>><?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<BufScada>",
                    StringComparison.Ordinal),
                "F163: текст начинается с «AGRAPH>>» + декларации + <BufScada> (как копия SCADA)");
            Check(text[0] == 'A' && !text.Contains('\uFEFF') &&
                  !text.Contains(ScadaPouFileBuilder.PathSeparatorPlaceholder),
                "F163: нет BOM и нет плейсхолдера разделителя (текст готов к вставке)");
            string onlyCrLf = text.Replace("\r\n", "");
            Check(!onlyCrLf.Contains('\n') && !onlyCrLf.Contains('\r') &&
                  text.EndsWith("</BufScada>\r\n", StringComparison.Ordinal),
                "F163: переводы строк — только CRLF, файл кончается CRLF");
            Check(text.Contains("\bEBSM\b"),
                "F163: в KLPath записан РЕАЛЬНЫЙ разделитель 0x08");
            Check(text.Contains("\r\n  <Common") && text.Contains("\r\n  <ISAGraf>") &&
                  text.Contains("\r\n    <Blocks>") && text.Contains("\r\n    <Gotos/>") &&
                  text.Contains("\r\n    <Links>") && text.Contains("\r\n      <Block ") &&
                  text.Contains("\r\n        <Graphics") && text.Contains("\r\n        <Params") &&
                  text.Contains("\r\n          <IV>") && text.Contains("\r\n  <GrObj>") &&
                  text.Contains("\r\n    <OnePrim") && text.Contains("\r\n      <PARAMS>") &&
                  text.Contains("\r\n</BufScada>"),
                "F163: отступы разделов 2/4/6/8/10 пробелов — как в образце заказчика");

            // F163.2: кириллица в .txt записана ANSI-совместимо, поэтому сверяем с .xml
            // восстановленный текст (то, что увидит SCADA после перевода буфера в ANSI)
            var root = ParseClipboard58(ScadaPouFileBuilder.FromClipboardAnsi(text));
            Check(root.Name.LocalName == "BufScada" &&
                  !root.Descendants("POUS").Any() && !root.Descendants("OnePOU").Any(),
                "F163: корень BufScada без обёртки POUS/OnePOU (вставляем в уже открытый POU)");
            Check(string.Join(",", root.Elements().Select(e => e.Name.LocalName)) ==
                  "Common,ISAGraf,GrObj,COLORSTYLES,ISAOBJSINFO,ISACARDSINFO",
                $"F163: порядок разделов — {string.Join(",", root.Elements().Select(e => e.Name.LocalName))}");

            var common = root.Element("Common");
            Check((string?)common?.Attribute("PageMode") == "4" &&
                  (string?)common?.Attribute("PageID") == "20984",
                "F163: Common/PageMode=4 и PageID = ID страницы POU");
            var xmlCommon = Parse51(xml).Root!.Element("Common");
            Check(xmlCommon != null && common != null && xmlCommon.Attributes().All(a =>
                      (string?)common.Attribute(a.Name.LocalName) == a.Value),
                "F163: остальные атрибуты Common взяты из .xml (проект, контроллер, ресурс)");

            var xmlPou = Parse51(xml).Root!.Descendants("OnePOU").First();
            var xmlBlocks = Parts58(xmlPou.Element("ISAGraf")?.Element("Blocks"), "Block");
            var clipBlocks = Parts58(root.Element("ISAGraf")?.Element("Blocks"), "Block");
            Check(xmlBlocks.Count == 11 && xmlBlocks.SequenceEqual(clipBlocks, StringComparer.Ordinal),
                $"F163: блоки перенесены без изменений ({clipBlocks.Count} шт.)");
            var xmlLinks = Parts58(xmlPou.Element("ISAGraf")?.Element("Links"), "Link");
            var clipLinks = Parts58(root.Element("ISAGraf")?.Element("Links"), "Link");
            Check(xmlLinks.Count == 4 && xmlLinks.SequenceEqual(clipLinks, StringComparer.Ordinal),
                $"F163: связи перенесены без изменений ({clipLinks.Count} шт.)");
            var xmlPrims = Parts58(xmlPou.Element("GrObj"), "OnePrim");
            var clipPrims = Parts58(root.Element("GrObj"), "OnePrim");
            Check(xmlPrims.Count == 2 && xmlPrims.Count == clipPrims.Count &&
                  xmlPrims.Select(NormalizeColors58).SequenceEqual(clipPrims.Select(NormalizeColors58),
                      StringComparer.Ordinal),
                $"F163: графика и подписи перенесены без изменений, кроме цветов ({clipPrims.Count} шт.)");

            // F163.1: цвета в коде вставки — литералами из палитры, а не ссылками на стили. В .xml
            // ссылки остаются: импорт сопоставляет стиль по ИМЕНИ, а вставка из буфера ищет его по
            // ID в палитре ПРОЕКТА, где этот стиль нумеруется иначе (библиотека 160, проект 180)
            int xmlRefs = ColorStyleRefCount58(xmlPou.Element("GrObj"));
            int clipRefs = ColorStyleRefCount58(root.Element("GrObj"));
            Check(xmlRefs > 0 && clipRefs == 0,
                $"F163.1: ссылок на стили в .xml {xmlRefs}, в коде вставки {clipRefs} (литералы)");
            var style = Parse51(xml).Root!.Element("COLORSTYLES")?.Elements("rec")
                .FirstOrDefault(r => (string?)r.Attribute("ID") == "160");
            string styleColor = (string?)style?.Attribute("Color") ?? "";
            Check(styleColor == "16777215" &&
                  ColorValues58(root.Element("GrObj")).Count(v => v.ToString() == styleColor) == xmlRefs,
                $"F163.1: цвет стиля 160 ({styleColor}) записан литералом вместо ссылки 536871071");
        }

        /// <summary>F163.2: кириллица в <c>.txt</c> пишется в ANSI-совместимом виде. SCADA при вставке
        /// переводит буфер обмена в ANSI (CP1251) и разбирает байты как UTF-8, поэтому правильная
        /// строка превращается в «?» (наблюдение заказчика: «DVG_v2.????. ??? 9 - ???????;» при
        /// целых рамках). Образец заказчика записан «двойным» видом («Стат» → «РЎС‚Р°С‚») — так же
        /// пишем и мы; проверяется, что обратное преобразование (что увидит SCADA) даёт исходный текст.</summary>
        private static void EncodingChecks58()
        {
            Check(ScadaPouFileBuilder.ClipboardAnsiCodePage == 1251,
                "F163.2: кодовая страница буфера обмена SCADA — 1251");
            Check(ScadaPouFileBuilder.ToClipboardAnsi("Стат") == "РЎС‚Р°С‚" &&
                  ScadaPouFileBuilder.FromClipboardAnsi("РЎС‚Р°С‚") == "Стат",
                $"F163.2: «Стат» → «{ScadaPouFileBuilder.ToClipboardAnsi("Стат")}» (как в образце) и обратно");
            string probe = "«Защита отключить»;\bПетля\b№3 — тест DVG_v2";
            Check(ScadaPouFileBuilder.FromClipboardAnsi(ScadaPouFileBuilder.ToClipboardAnsi(probe)) == probe,
                "F163.2: кириллица, «», №, тире, латиница и 0x08 переживают ANSI-шаг без потерь");
            Check(ScadaPouFileBuilder.ToClipboardAnsi(null) == "" &&
                  ScadaPouFileBuilder.ToClipboardAnsi("") == "" &&
                  ScadaPouFileBuilder.FromClipboardAnsi(null) == "",
                "F163.2: null и пустая строка перекодируются в пустую строку");

            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            string text = output.ClipboardPous[0].Text;
            string restored = ScadaPouFileBuilder.FromClipboardAnsi(text);
            Check(restored.Contains("Управление механизмом") && !text.Contains("Управление механизмом"),
                "F163.2: в .txt текст «двойной» (кириллица искажена), после ANSI-шага — читаемый");
            Check(restored.StartsWith("AGRAPH>><?xml", StringComparison.Ordinal) &&
                  ParseClipboard58(restored).Name.LocalName == "BufScada",
                "F163.2: после ANSI-шага кадр остаётся валидным XML (BufScada)");
            var xmlIsa = Parse51(output.Files[0].Xml).Root!.Element("ISAOBJSINFO")?.Elements("rec")
                .Select(r => (string?)r.Attribute("Info") ?? "").ToList() ?? new List<string>();
            var clipIsa = ParseClipboard58(restored).Element("ISAOBJSINFO")?.Elements("rec")
                .Select(r => (string?)r.Attribute("Info") ?? "").ToList() ?? new List<string>();
            Check(xmlIsa.Count > 0 && xmlIsa.SequenceEqual(clipIsa, StringComparer.Ordinal),
                $"F163.2: подписи объектов состава после ANSI-шага совпали с .xml ({clipIsa.Count})");
        }

        /// <summary>Элементы раздела как текст — порядок и атрибуты сравниваются побайтово.</summary>
        private static List<string> Parts58(XElement? parent, string name) =>
            parent == null
                ? new List<string>()
                : parent.Elements(name).Select(e => e.ToString(SaveOptions.DisableFormatting)).ToList();

        /// <summary>F163.1: XML примитива без цветовых атрибутов — для сравнения графики .xml и .txt
        /// (в .xml цвета — ссылки на стили, в коде вставки — литералы).</summary>
        private static string NormalizeColors58(string primXml)
        {
            var element = XElement.Parse(primXml);
            var colors = element.DescendantsAndSelf().Attributes().Where(a => IsColorAttr58(a.Name.LocalName))
                .ToList();
            foreach (var a in colors) a.Remove();
            return element.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>F163.1: цветовые атрибуты графики (<c>PenColor/BrushColor/GradColor</c>).</summary>
        private static bool IsColorAttr58(string name) =>
            name.Equals("PenColor", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("BrushColor", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("GradColor", StringComparison.OrdinalIgnoreCase);

        /// <summary>F163.1: значения цветовых атрибутов графики.</summary>
        private static List<int> ColorValues58(XElement? grObj) =>
            grObj == null
                ? new List<int>()
                : grObj.DescendantsAndSelf().Attributes()
                    .Where(a => IsColorAttr58(a.Name.LocalName))
                    .Select(a => int.TryParse(a.Value, out int v) ? v : 0)
                    .ToList();

        /// <summary>F163.1: сколько цветовых атрибутов ссылаются на стили (<c>0x20000000|…</c>).</summary>
        private static int ColorStyleRefCount58(XElement? grObj) =>
            ColorValues58(grObj).Count(v => ScadaPouFileBuilder.ColorStyleIdOf(v) != null);

        /// <summary>Разбор текста кода вставки: префикс AGRAPH&gt;&gt; отбрасывается, реальный 0x08
        /// заменяется видимым символом (как в разборе .xml — <see cref="Parse51"/>).</summary>
        private static XElement ParseClipboard58(string text)
        {
            string body = text.StartsWith(ScadaPouFileBuilder.ClipboardPrefix, StringComparison.Ordinal)
                ? text.Substring(ScadaPouFileBuilder.ClipboardPrefix.Length)
                : text;
            return Parse51(body).Root!;
        }

        /// <summary>«Только используемое»: карточки и объекты состава — по ссылкам POU; F163.1:
        /// ссылок на стили в коде вставки нет (цвета литералами), раздел COLORSTYLES пуст, а
        /// в .xml палитра на месте (импорт сопоставляет стиль по имени).</summary>
        private static void UsedSectionsChecks58()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            var root = ParseClipboard58(output.ClipboardPous[0].Text);
            var xmlRoot = Parse51(output.Files[0].Xml).Root!;

            var clipCards = root.Element("ISACARDSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            var xmlCards = xmlRoot.Element("ISACARDSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(clipCards.Count == 7 &&
                  string.Join("|", clipCards.Select(c => (string?)c.Attribute("ID") + "=" + (string?)c.Attribute("Info"))) ==
                  string.Join("|", xmlCards.Select(c => (string?)c.Attribute("ID") + "=" + (string?)c.Attribute("Info"))),
                $"F163: карточки кода вставки = карточки .xml ({clipCards.Count})");
            Check(clipCards.All(c => ((string?)c.Attribute("KLPath") ?? "").Contains("␈")),
                "F163: KLPath карточек содержит разделитель сегментов (0x08 → «␈» при разборе)");

            var clipIsa = root.Element("ISAOBJSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            var xmlIsa = xmlRoot.Element("ISAOBJSINFO")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(clipIsa.Count > 0 && clipIsa.Count == xmlIsa.Count &&
                  string.Join(",", clipIsa.Select(r => (string?)r.Attribute("ID"))) ==
                  string.Join(",", xmlIsa.Select(r => (string?)r.Attribute("ID"))),
                $"F163: объекты состава — только используемые ({clipIsa.Count})");

            var clipStyles = root.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            var xmlStyles = xmlRoot.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(root.Element("COLORSTYLES") != null && clipStyles.Count == 0 && xmlStyles.Count > 0,
                $"F163.1: раздел COLORSTYLES в коде вставки пуст ({clipStyles.Count} записей), " +
                $"в .xml палитра на месте ({xmlStyles.Count})");
            var xmlPou = xmlRoot.Descendants("OnePOU").First();
            Check(ColorStyleRefCount58(root.Element("GrObj")) == 0 &&
                  ColorStyleRefCount58(xmlPou.Element("GrObj")) > 0,
                "F163.1: в коде вставки ссылок на стили нет, в .xml они остались (импорт — по имени)");
            Check(ColorValues58(root.Element("GrObj")).Any(v => v == 16777215),
                "F163.1: цвет стиля «№_TenixClosedWindow» записан литералом 16777215");
        }

        /// <summary>Пагинация: код вставки — всегда на ОДИН POU, независимо от «POU в файле».</summary>
        private static void MultiPouChecks58()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            settings.PouPerFile = 1;
            var plan = ScadaPouObjectService.BuildPlan(catalog, new[]
            {
                Row51("_2622_PM_7001A", "Насос 2622-P-7001A"),
                Row51("_2622_PM_7001B", "Насос 2622-P-7001B")
            }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.Files.Count == 2 && output.ClipboardPous.Count == 2,
                $"F163: 2 файла .xml → 2 кода вставки ({output.ClipboardPous.Count})");
            var a = output.ClipboardPous[0];
            var b = output.ClipboardPous[1];
            Check(a.PageId != b.PageId && a.FileName != b.FileName && a.FileSeq == 1 && b.FileSeq == 2 &&
                  a.PouIndex == 1 && b.PouIndex == 1,
                "F163: у каждого POU свой PageID и файл; номер POU в файле начинается с 1");
            Check(a.FileName.EndsWith("_1_01__2622_PM_7001A.txt", StringComparison.Ordinal) &&
                  b.FileName.EndsWith("_2_01__2622_PM_7001B.txt", StringComparison.Ordinal),
                "F163: имя .txt содержит номер .xml-файла и имя POU");
            var cardsA = ParseClipboard58(a.Text).Element("ISACARDSINFO")?.Elements("rec")
                .Select(c => (string?)c.Attribute("Info") ?? "").ToList() ?? new List<string>();
            var cardsB = ParseClipboard58(b.Text).Element("ISACARDSINFO")?.Elements("rec")
                .Select(c => (string?)c.Attribute("Info") ?? "").ToList() ?? new List<string>();
            Check(cardsA.Count == 7 && cardsB.Count == 7 &&
                  cardsA.All(i => i.StartsWith("_2622_PM_7001A", StringComparison.Ordinal)) &&
                  cardsB.All(i => i.StartsWith("_2622_PM_7001B", StringComparison.Ordinal)),
                "F163: в каждый код вставки попадают ТОЛЬКО карточки своего POU");
        }

        /// <summary>Запись на диск: по .txt на POU + оглавление, UTF-8 без BOM, реальный 0x08,
        /// повторная запись перезаписывает файлы.</summary>
        private static void FileWriteChecks58()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            string dir = Path.Combine(Path.GetTempPath(), $"iosmoke_f163_{Guid.NewGuid():N}");
            try
            {
                int written = ScadaPouFileBuilder.WriteClipboardFiles(dir, output.ClipboardPous);
                var names = Directory.GetFiles(dir).Select(Path.GetFileName)
                    .OrderBy(n => n, StringComparer.Ordinal).ToList();
                Check(written == 1 && names.Count == 2 &&
                      names.Contains(output.ClipboardPous[0].FileName) && names.Contains("_index.txt"),
                    $"F163: в папке .txt на каждый POU + оглавление ({string.Join(", ", names)})");
                string path = Path.Combine(dir, output.ClipboardPous[0].FileName);
                byte[] bytes = File.ReadAllBytes(path);
                Check(bytes.Length > 2000 && bytes[0] == (byte)'A' && bytes[1] == (byte)'G',
                    $"F163: .txt записан UTF-8 без BOM и начинается с AGRAPH>> ({bytes.Length} байт)");
                Check(Array.IndexOf(bytes, (byte)0x08) > 0,
                    "F163: в .txt реальный байт 0x08 (разделитель сегментов KLPath)");
                string index = File.ReadAllText(Path.Combine(dir, "_index.txt"));
                Check(index.Contains("F163") && index.Contains(output.ClipboardPous[0].FileName) &&
                      index.Contains("PageID") && index.Contains("_2622_PM_7001A"),
                    "F163: оглавление перечисляет POU, файл и PageID");
                Check(index.Contains("ANSI") && index.Contains("искажённой"),
                    "F163.2: оглавление предупреждает, что кириллица в .txt в ANSI-совместимом виде");
                Check(File.ReadAllText(path) == output.ClipboardPous[0].Text,
                    "F163: содержимое .txt совпадает с готовым текстом (кодировка не портит данные)");
                int again = ScadaPouFileBuilder.WriteClipboardFiles(dir, output.ClipboardPous);
                Check(again == written && Directory.GetFiles(dir).Length == 2,
                    "F163: повторная запись перезаписывает файлы (дублей нет)");
                Check(ScadaPouFileBuilder.WriteClipboardFiles(null, output.ClipboardPous) == 0 &&
                      ScadaPouFileBuilder.WriteClipboardFiles("", null) == 0,
                    "F163: без папки и без POU ничего не пишется (0)");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* папка могла остаться занятой */ }
            }
        }

        /// <summary>Сверка формата с выгрузкой заказчика (файл лежит в рабочей копии и в git не
        /// входит, поэтому проверка условная).</summary>
        private static void SampleChecks58()
        {
            string sample = ReadRepoFile(
                @"Work\_Генерация POU по таблице техн.объектов\1000_D_SC_B03_2_DVG_v2_DVG0033_1.txt");
            if (sample.Length == 0)
            {
                Log("F163: образец выгрузки SCADA не найден — сравнение с ним пропущено");
                return;
            }
            Check(sample.StartsWith("AGRAPH>><?xml", StringComparison.Ordinal) && sample.Contains("<BufScada>") &&
                  sample.Contains("PageMode=\"4\"") && !sample.Contains("<POUS>"),
                "F163: образец — AGRAPH>> + BufScada с PageMode=4 и без POUS (наш формат совпадает)");
            int isaGraf = sample.IndexOf("<ISAGraf>", StringComparison.Ordinal);
            int grObj = sample.IndexOf("<GrObj>", StringComparison.Ordinal);
            int styles = sample.IndexOf("<COLORSTYLES>", StringComparison.Ordinal);
            int stylesEnd = sample.IndexOf("</COLORSTYLES>", StringComparison.Ordinal);
            int isaObj = sample.IndexOf("<ISAOBJSINFO>", StringComparison.Ordinal);
            int cards = sample.IndexOf("<ISACARDSINFO>", StringComparison.Ordinal);
            Check(isaGraf > 0 && isaGraf < grObj && grObj < styles && styles < isaObj && isaObj < cards,
                "F163: порядок разделов образца — ISAGraf, GrObj, COLORSTYLES, ISAOBJSINFO, ISACARDSINFO");
            Check(CountOf58(sample, "<Block ") == 136 && CountOf58(sample, "<Link ") == 128 &&
                  CountOf58(sample, "<OnePrim ") == 24,
                $"F163: счётчики образца — блоков {CountOf58(sample, "<Block ")}, связей " +
                $"{CountOf58(sample, "<Link ")}, графики {CountOf58(sample, "<OnePrim ")}");
            Check(sample.Contains("\r\n  <Common") && sample.Contains("\r\n    <Gotos/>") &&
                  sample.Contains("\r\n      <Block ") && sample.Contains("\r\n        <Graphics") &&
                  sample.Contains("\r\n      <PARAMS>") && sample.Contains("\r\n</BufScada>"),
                "F163: отступы образца совпадают с нашими (2/4/6/8/10)");
            int styleRecs = stylesEnd > styles
                ? CountOf58(sample.Substring(styles, stylesEnd - styles), "<rec ")
                : -1;
            Check(styleRecs == 1,
                $"F163: в образце одна запись стиля ({styleRecs}) — SCADA ссылается на уже существующие стили " +
                "проекта; мы пишем палитру целиком, т.к. вставка новых стилей не создаёт");
        }

        /// <summary>Сколько раз подстрока встречается в тексте (без regex — образец большой).</summary>
        private static int CountOf58(string text, string value)
        {
            int count = 0, pos = 0;
            while (pos < text.Length)
            {
                int i = text.IndexOf(value, pos, StringComparison.Ordinal);
                if (i < 0) break;
                count++;
                pos = i + value.Length;
            }
            return count;
        }

        /// <summary>Сверка с РЕАЛЬНОЙ библиотекой и образцом: 8 марок шаблона `DVG0033` в одном POU
        /// должны дать ровно те же счётчики, что в выгрузке заказчика (136 блоков, 128 связей,
        /// 24 элемента графики, 1 стиль) — т.е. код вставки повторяет состав её `.xml`.</summary>
        private static void RealSampleChecks58()
        {
            string dir = Path.Combine("Work", "_Генерация POU по таблице техн.объектов");
            if (!Directory.Exists(dir)) dir = Path.Combine("..", dir);
            string library = Path.Combine(dir, "Управление арматурой.xml");
            string sample = Path.Combine(dir, "1000_D_SC_B03_2_DVG_v2_DVG0033_1.txt");
            if (!File.Exists(library) || !File.Exists(sample))
            {
                Log("F163: реальная библиотека/образец не найдены — сверка состава пропущена");
                return;
            }

            var catalog = new ScadaLibraryService().Load(library, computeHash: false);
            var settings = Settings51();
            settings.InstancesPerPou = 8;
            var rows = Enumerable.Range(1, 8).Select(i =>
            {
                var row = Row51("_2622_PM_700" + i, "Насос 2622-P-700" + i);
                row.Template = "DVG_v2|DVG0033";
                return row;
            }).ToList();
            var plan = ScadaPouObjectService.BuildPlan(catalog, rows, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            Check(output.ClipboardPous.Count == 1,
                $"F163: 8 марок DVG0033 в одном POU → один код вставки ({output.ClipboardPous.Count})");
            if (output.ClipboardPous.Count == 0) return;
            var cp = output.ClipboardPous[0];
            string sampleText = File.ReadAllText(sample);
            Check(cp.BlockCount == CountOf58(sampleText, "<Block ") &&
                  cp.LinkCount == CountOf58(sampleText, "<Link ") &&
                  cp.PrimCount == CountOf58(sampleText, "<OnePrim "),
                $"F163: состав совпал с образцом — блоков {cp.BlockCount}/" +
                $"{CountOf58(sampleText, "<Block ")}, связей {cp.LinkCount}/" +
                $"{CountOf58(sampleText, "<Link ")}, графики {cp.PrimCount}/" +
                $"{CountOf58(sampleText, "<OnePrim ")}");
            Check(cp.BlockCount == 136 && cp.LinkCount == 128 && cp.PrimCount == 24,
                $"F163: счётчики реального POU — {cp.BlockCount}/{cp.LinkCount}/{cp.PrimCount}");

            string Types58(string text) => string.Join(",", System.Text.RegularExpressions.Regex
                .Matches(text, "GROBJTYPE=\"(\\d+)\"").Select(m => m.Groups[1].Value)
                .OrderBy(v => v, StringComparer.Ordinal));
            Check(Types58(ParseClipboard58(cp.Text).ToString()) == Types58(sampleText),
                "F163: набор GROBJTYPE блоков совпал с образцом");

            var root = ParseClipboard58(cp.Text);
            var styles = root.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            var xmlRoot = Parse51(output.Files[0].Xml).Root!;
            var xmlStyles = xmlRoot.Element("COLORSTYLES")?.Elements("rec").ToList() ?? new List<XElement>();
            Check(styles.Count == 0 && xmlStyles.Count > 1 &&
                  xmlStyles.Any(r => (string?)r.Attribute("ID") == "160"),
                $"F163.1: палитра реального кода вставки пуста, в .xml — {xmlStyles.Count} записей (стиль 160)");
            int xmlRefs = ColorStyleRefCount58(xmlRoot.Descendants("OnePOU").First().Element("GrObj"));
            Check(xmlRefs > 0 && ColorStyleRefCount58(root.Element("GrObj")) == 0,
                $"F163.1: в реальном коде вставки ссылок на стили нет (в .xml их {xmlRefs}, цвета литералами)");
            Check(root.Element("ISACARDSINFO")?.Elements("rec").Count() == cp.CardCount,
                $"F163: карточек в разделе столько же, сколько в счётчике ({cp.CardCount})");

            // F163.2: вставка читает буфер как ANSI и разбирает байты как UTF-8 — поэтому в .txt
            // кириллица «двойная» (как в образце заказчика), а после ANSI-шага текст читается
            string restored = ScadaPouFileBuilder.FromClipboardAnsi(cp.Text);
            Check(restored.Contains("[TEXT]=«Защита отключить»") && restored.Contains("Стат. бит 9") &&
                  !cp.Text.Contains("Защита отключить"),
                "F163.2: подписи реального POU после ANSI-шага читаются (легенда FCOM16, «Стат. бит 9»)");
            Check(cp.Text.Contains("Р—Р°С‰РёС‚Р°") && cp.Text.Contains("РЎС‚Р°С‚"),
                "F163.2: в .txt кириллица записана как в образце («Стат» → «РЎС‚Р°С‚»)");
            Check(ParseClipboard58(restored).Element("ISACARDSINFO")?.Elements("rec").Count() == cp.CardCount &&
                  ParseClipboard58(cp.Text).Element("ISACARDSINFO")?.Elements("rec").Count() == cp.CardCount,
                "F163.2: кадр разбирается и в «двойном», и в восстановленном виде (карточки на месте)");
        }

        /// <summary>Связки F163: кнопка окна, команда модели, сборщик, документация и версия.</summary>
        private static void DocsAndUiChecks58()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            Check(builder.Contains("AGRAPH>>") && builder.Contains("ClipboardPageMode") &&
                  builder.Contains("\"BufScada\""),
                "F163: сборщик собирает кадр копирования (AGRAPH>>, PageMode, BufScada)");
            Check(builder.Contains("WriteClipboardFiles") && builder.Contains("ClipboardIndexFileName") &&
                  builder.Contains("new UTF8Encoding(false)"),
                "F163: код вставки пишется в .txt в UTF-8 без BOM + оглавление");
            Check(builder.Contains("ClipboardFileName") && builder.Contains("ScadaPouObjectService.SafeFilePart"),
                "F163: имя .txt чистится правилом F37");
            Check(builder.Contains("ResolveColorStyleRefs") && builder.Contains("F163.1"),
                "F163.1: ссылки на стили в коде вставки заменяются литеральными цветами из палитры");
            Check(builder.Contains("F163.2") && builder.Contains("ToClipboardAnsi") &&
                  builder.Contains("FromClipboardAnsi") && builder.Contains("ClipboardAnsiCodePage"),
                "F163.2: сборщик пишет кириллицу в ANSI-совместимом виде и умеет её проверять");

            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("GenerateClipboardCommand") && vm.Contains("GenerateClipboardFiles") &&
                  vm.Contains("ScadaPouFileBuilder.WriteClipboardFiles"),
                "F163: в модели окна есть команда сборки кодов вставки");
            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("GenerateClipboardCommand") && win.Contains("Код для вставки в POU"),
                "F163: в окне генерации есть кнопка «Код для вставки в POU (.txt)…»");

            Check(AppInfo.Version == "1.75", $"F163: версия программы 1.75 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F163"), "F163: ТЗ дополнено пунктом F163");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F163"), "F163: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F163"), "F163: AI_SPEC описывает код вставки");
            string manual = ReadRepoFile(@"IO_PJT\Help\manual.html");
            Check(manual.Contains("12.10") && manual.Contains("F163"),
                "F163: руководство пользователя описывает вставку кода в POU");
            Check(builder.Contains("ToClipboardAnsi") &&
                  ReadRepoFile(@"Work\ТЗ.md").Contains("F163.2") &&
                  ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F163.2") && manual.Contains("F163.2"),
                "F163.2: ТЗ, AI_SPEC и руководство описывают ANSI-совместимый .txt");
        }
    }
}
