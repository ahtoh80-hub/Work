using System;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 56. F160: имя дописываемого стиля — «№», а не «N?» =====

        /// <summary>F160: в F158 имя дописываемого стиля ID 160 было взято из испорченной кодировки —
        /// «N?_TenixClosedWindow» вместо «№_TenixClosedWindow» (та же порча «№», из-за которой F155.1
        /// терял COLORSTYLES). По имени SCADA сопоставляет запись с палитрой проекта, поэтому
        /// «N?» — снова чужое имя и новый стиль при импорте. Проверяется: константа содержит «№»
        /// (U+2116) и не содержит «N?», запись палитры, строка состояния, сгенерированный POU
        /// (имя и UTF-8 байты «№» = E2 84 96), обратный разбор, отсутствие «N?» в сборщике/модели,
        /// документация и версия.</summary>
        private static void Test56_F160StyleName()
        {
            Log("=== Тест 56: F160 — имя доп-стиля ID 160 «№_TenixClosedWindow» (символ №, не «N?») ===");
            ConstantChecks56();
            GeneratedPouChecks56();
            DocsAndVersionChecks56();
        }

        /// <summary>Константа, запись палитры и строка состояния: «№» (U+2116), «N?» нет.</summary>
        private static void ConstantChecks56()
        {
            string name = ScadaPouFileBuilder.DefaultColorStyleName;
            Check(name == "№_TenixClosedWindow" && name.IndexOf('\u2116') == 0,
                $"F160: имя доп-стиля начинается с «№» (U+2116) — «{name}»");
            Check(!name.Contains("N?", StringComparison.Ordinal) && name.Length == 19,
                "F160: пары «N?» в имени нет (это порча кодировки «№»)");
            Check(ScadaPouFileBuilder.DefaultColorStyles.Contains("Name=\"№_TenixClosedWindow\"", StringComparison.Ordinal),
                "F160: запись палитры по умолчанию — <rec ID=\"160\" Name=\"№_TenixClosedWindow\" …>");

            var style = new ScadaLibraryColorStyle { Id = 160, Name = name, Color = 16777215 };
            Check(style.Display.Contains("№_TenixClosedWindow", StringComparison.Ordinal),
                $"F160: подпись стиля для окна — «{style.Display}»");

            var catalog = Catalog51();
            catalog.ColorStylesText = "";
            string status = ScadaPouFileBuilder.ColorStylesStatus("", catalog, catalog.Templates);
            Check(status.Contains("№_TenixClosedWindow", StringComparison.Ordinal) &&
                  !status.Contains("N?", StringComparison.Ordinal),
                $"F160: строка состояния палитры показывает «№» («{Shorten56(status, 120)}»)");

            var parsed = ScadaPouFileBuilder.ParseColorStyles(
                "<rec ID=\"160\" Name=\"№_TenixClosedWindow\" Color=\"16777215\"/>");
            Check(parsed.Count == 1 && parsed[0].Name == "№_TenixClosedWindow",
                "F160: запись палитры с «№» разбирается без потерь");
        }

        /// <summary>Сгенерированный POU: имя с «№» в UTF-8, «N?» нет ни в файле, ни в сборщике.</summary>
        private static void GeneratedPouChecks56()
        {
            var catalog = Catalog51();
            var settings = Settings51();
            settings.ColorStyles = "";                     // палитра — из библиотеки + доп-стиль
            var plan = ScadaPouObjectService.BuildPlan(catalog,
                new[] { Row51("_2622_PM_7001A", "Насос 2622-P-7001A") }, settings);
            var output = ScadaPouFileBuilder.Build(catalog, plan, settings);
            if (output.Files.Count == 0)
            {
                Check(false, "F160: POU для проверки имени стиля не собран");
                return;
            }
            string xml = output.Files[0].Xml;
            var root = Parse51(xml).Root!;
            var rec = root.Element("COLORSTYLES")?.Elements("rec")
                .FirstOrDefault(r => (string?)r.Attribute("ID") == "160");
            Check(rec != null && (string?)rec.Attribute("Name") == "№_TenixClosedWindow" &&
                  (string?)rec.Attribute("Color") == "16777215",
                $"F160: в POU стиль ID 160 — «{(string?)rec?.Attribute("Name")}» " +
                $"(цвет {(string?)rec?.Attribute("Color")})");
            Check(!xml.Contains("N?", StringComparison.Ordinal),
                "F160: в сгенерированном файле нет «N?» (ни в имени стиля, ни в других атрибутах)");

            byte[] bytes = Encoding.UTF8.GetBytes(xml);
            Check(Encoding.UTF8.GetString(new byte[] { 0xE2, 0x84, 0x96 }) == "№" &&
                  IndexOfBytes56(bytes, new byte[] { 0xE2, 0x84, 0x96 }) > 0,
                "F160: «№» записан в файл как UTF-8 E2 84 96 (не «N?», не «?»)");
            Check(xml.Contains("№_TenixClosedWindow", StringComparison.Ordinal),
                "F160: имя стиля в файле — цельное «№_TenixClosedWindow»");
        }

        /// <summary>Код (сборщик/модель), документация и версия F160.</summary>
        private static void DocsAndVersionChecks56()
        {
            string builder = ReadRepoFile(@"IO_PJT\Services\ScadaPouFileBuilder.cs");
            string model = ReadRepoFile(@"IO_PJT\Models\ScadaLibrary.cs");
            Check(builder.Contains("\"№_TenixClosedWindow\"") && !builder.Contains("N?_TenixClosedWindow"),
                "F160: в сборщике имя «№_TenixClosedWindow», испорченного «N?» нет");
            Check(!model.Contains("N?_TenixClosedWindow"),
                "F160: в модели библиотеки испорченного имени нет");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F160"), "F160: ТЗ дополнено пунктом F160");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F160"), "F160: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F160"), "F160: AI_SPEC описывает имя с «№»");
            Check(ReadRepoFile(@"IO_PJT\Help\manual.html").Contains("№_TenixClosedWindow"),
                "F160: руководство пользователя называет стиль «№_TenixClosedWindow»");
            Check(AppInfo.Version == "1.76", $"F160: версия программы 1.76 — {AppInfo.Version}");
        }

        /// <summary>Позиция последовательности байт в массиве (-1 — не найдено).</summary>
        private static int IndexOfBytes56(byte[] data, byte[] pattern)
        {
            for (int i = 0; i <= data.Length - pattern.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                    if (data[i + j] != pattern[j]) { match = false; break; }
                if (match) return i;
            }
            return -1;
        }

        private static string Shorten56(string text, int max) =>
            text.Length > max ? text.Substring(0, max) + "…" : text;
    }
}
