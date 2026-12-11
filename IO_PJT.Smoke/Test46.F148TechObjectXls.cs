using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using IO_PJT.Models;
using IO_PJT.Services;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 46. F148: перечень тех.объектов в .xls (Excel 97-2003) =====

        /// <summary>F148: перечень технологических объектов приходит от заказчика как .xls
        /// (Excel 97-2003), а читатель знал только .xlsx (ClosedXML) и требовал лист «TEHOBJ».
        /// Проверяется: чтение BIFF8 через NPOI по сигнатуре файла, выбор листа по распознанной
        /// шапке F12 (в образцах заказчика лист называется «Sheet1», а TEHOBJ — лишь значение
        /// колонки «Раздел»), алиасы имён листа, типы ячеек, понятные ошибки (нет шапки, файл не
        /// Excel), регресс .xlsx и реальный образец из Work.</summary>
        private static void Test46_F148TechObjectXls()
        {
            Log("=== Тест 46: F148 — импорт перечня тех.объектов из .xls (97-2003) ===");
            XlsTehobjSheetChecks46();
            XlsSheetByHeaderChecks46();
            XlsAliasAndXlsxFallbackChecks46();
            XlsCellTypesChecks46();
            MissingHeaderAndBrokenFileChecks46();
            RealSampleChecks46();
            UiAndDocChecks46();
        }

        /// <summary>.xls с листом TEHOBJ и настоящей шапкой F12 (4 строки) — читается как раньше.</summary>
        private static void XlsTehobjSheetChecks46()
        {
            string xls = TempPath46(".xls");
            try
            {
                WriteXls46(xls, "TEHOBJ", true, (wb, ws, start) =>
                {
                    WriteTechObjectRow46(ws, start, "_2622_PM_7001A", "BOOL", "Насос", "2622-PM-7001A");
                    WriteTechObjectRow46(ws, start + 1, "_2622_PM_7002A", "REAL", "Датчик", "2622-PM-7002A");
                });
                Check(SheetGridFactory.IsOle2(xls),
                    "F148: созданный тестом .xls — настоящий BIFF8/OLE2 (D0 CF 11 E0)");
                Check(File.Exists(xls) && new FileInfo(xls).Length > 512,
                    "F148: файл .xls записан на диск (проверка идёт по реальному файлу)");

                var file = new ScadaTechObjectReader().Read(xls);
                Check(file.Error.Length == 0 && file.SheetName == "TEHOBJ",
                    $"F148: .xls с листом TEHOBJ прочитан (ошибка: «{file.Error}»), лист «{file.SheetName}»");
                Check(file.Format == "xls 97-2003", $"F148: формат файла распознан — «{file.Format}»");
                Check(file.Count == 2 && file.WithMarka == 2,
                    $"F148: строки .xls прочитаны — {file.Count} (с Маркой: {file.WithMarka})");
                Check(file.HeaderRow == 4, $"F148: шапка F12 найдена в строке 4 — {file.HeaderRow}");
                Check(!file.SheetPickedByHeader && file.Warnings.Count == 0,
                    $"F148: лист TEHOBJ выбран по имени, предупреждений нет ({string.Join("; ", file.Warnings)})");
                var first = file.Rows.FirstOrDefault();
                Check(first != null && first.Marka == "_2622_PM_7001A" && first.ObjType == "BOOL" &&
                      first.Name == "Насос" && first.Kks == "2622-PM-7001A",
                    "F148: колонки .xls сопоставлены по шапке (Марка/Тип/Наименование/KKS)");
                Check(first != null && first.Mode == "TEHOBJ",
                    $"F148: колонка «Раздел» (Mode) прочитана — «{first?.Mode}»");
            }
            finally { TryDelete46(xls); }
        }

        /// <summary>Главный случай заказчика: .xls с листами «Sheet1» + пустой «Page1», TEHOBJ только
        /// значением в колонке «Раздел». Лист должен выбираться по шапке F12, с предупреждением.</summary>
        private static void XlsSheetByHeaderChecks46()
        {
            string xls = TempPath46(".xls");
            try
            {
                WriteXls46(xls, "Sheet1", true, (wb, ws, start) =>
                {
                    WriteTechObjectRow46(ws, start, "_2622_PM_7001A", "BOOL", "Насос", "2622-PM-7001A");
                    WriteTechObjectRow46(ws, start + 1, "_2622_PM_7002A", "REAL", "Датчик", "2622-PM-7002A");
                    WriteTechObjectRow46(ws, start + 2, "_2622_PM_7003A", "WORD", "Клапан", "2622-PM-7003A");
                }, "Page1");

                var file = new ScadaTechObjectReader().Read(xls);
                Check(file.Error.Length == 0 && file.Count == 3,
                    $"F148: .xls без листа TEHOBJ (Sheet1 + Page1) прочитан — строк {file.Count} " +
                    $"(ошибка: «{file.Error}»)");
                Check(file.SheetName == "Sheet1" && file.SheetPickedByHeader,
                    $"F148: лист выбран по шапке F12 — «{file.SheetName}», предупреждение: " +
                    $"«{string.Join("; ", file.Warnings)}»");
                Check(file.Warnings.Any(w => w.Contains("Sheet1") && w.Contains("TEHOBJ")),
                    "F148: пользователь видит, что листа TEHOBJ нет и какой лист прочитан вместо него");
                Check(file.HeaderRow == 4 && file.WithMarka == 3,
                    $"F148: шапка распознана в строке {file.HeaderRow}, строк с Маркой {file.WithMarka}");
                Check(file.Rows.First().Mode == "TEHOBJ",
                    "F148: «TEHOBJ» в колонке «Раздел» не путается с именем листа");
                Check(file.Summary.Contains("Sheet1") && file.Summary.Contains("xls 97-2003"),
                    $"F148: сводка называет лист и формат — «{file.Summary}»");
            }
            finally { TryDelete46(xls); }
        }

        /// <summary>Алиас листа «Техн.объекты» в .xls и регресс .xlsx: тот же перечень в формате
        /// OOXML с листом «Sheet1» читается по шапке, а не по имени.</summary>
        private static void XlsAliasAndXlsxFallbackChecks46()
        {
            string xls = TempPath46(".xls");
            string xlsx = TempPath46(".xlsx");
            try
            {
                WriteXls46(xls, "Техн.объекты", true,
                    (wb, ws, start) => WriteTechObjectRow46(ws, start, "_1_ALIAS_1", "BOOL", "Алиас", "1-ALIAS-1"));
                var alias = new ScadaTechObjectReader().Read(xls);
                Check(alias.Error.Length == 0 && alias.SheetName == "Техн.объекты" && !alias.SheetPickedByHeader,
                    $"F148: русское имя листа «Техн.объекты» в .xls принято по алиасу — «{alias.SheetName}»");
                Check(alias.Warnings.Count == 0,
                    $"F148: при чтении по имени листа предупреждений нет ({string.Join("; ", alias.Warnings)})");

                using (var wb = new XLWorkbook())
                {
                    var ws = wb.Worksheets.Add("Sheet1");
                    wb.Worksheets.Add("Page1");
                    WriteF12Header46Xlsx(ws);
                    ws.Cell(5, 4).Value = "_2622_PM_7001A";
                    ws.Cell(5, 5).Value = "BOOL";
                    ws.Cell(5, 6).Value = "Насос";
                    ws.Cell(5, 12).Value = "2622-PM-7001A";
                    wb.SaveAs(xlsx);
                }
                var xlsxFile = new ScadaTechObjectReader().Read(xlsx);
                Check(xlsxFile.Error.Length == 0 && xlsxFile.Count == 1 && xlsxFile.SheetName == "Sheet1",
                    $"F148: .xlsx с листом Sheet1 прочитан по шапке — строк {xlsxFile.Count} " +
                    $"(ошибка: «{xlsxFile.Error}»)");
                Check(xlsxFile.Format == "xlsx" && xlsxFile.SheetPickedByHeader,
                    $"F148: формат .xlsx распознан — «{xlsxFile.Format}»");
            }
            finally { TryDelete46(xls); TryDelete46(xlsx); }
        }

        /// <summary>Типы ячеек .xls: число (адрес), дата (период архива) — в тот же текст, что
        /// показывает Excel; строка без текста не превращается в «0».</summary>
        private static void XlsCellTypesChecks46()
        {
            string xls = TempPath46(".xls");
            try
            {
                WriteXls46(xls, "TEHOBJ", true, (wb, ws, start) =>
                {
                    var row = ws.CreateRow(start);
                    row.CreateCell(3).SetCellValue("_1_TYPES_1");
                    row.CreateCell(4).SetCellValue("BOOL");
                    row.CreateCell(11).SetCellValue("1-TYPES-1");
                    var address = row.CreateCell(17);
                    address.SetCellValue(123);
                    var period = row.CreateCell(10);
                    period.SetCellValue(new DateTime(2026, 3, 5));
                    var style = wb.CreateCellStyle();
                    style.DataFormat = wb.CreateDataFormat().GetFormat("yyyy-mm-dd");
                    period.CellStyle = style;
                });

                var file = new ScadaTechObjectReader().Read(xls);
                var row46 = file.Rows.FirstOrDefault();
                Check(row46 != null && row46.PlcAdress == "123",
                    $"F148: число в .xls прочитано без хвостовых нулей — «{row46?.PlcAdress}»");
                Check(row46 != null && row46.ArhPer == "2026-03-05",
                    $"F148: дата в .xls прочитана как «гггг-ММ-дд» — «{row46?.ArhPer}»");
                Check(row46 != null && row46.PlcGr.Length == 0,
                    "F148: пустая ячейка .xls не превращается в «0»");
            }
            finally { TryDelete46(xls); }
        }

        /// <summary>Понятные ошибки: ни TEHOBJ, ни шапки F12; «.xls», который на самом деле HTML.</summary>
        private static void MissingHeaderAndBrokenFileChecks46()
        {
            string noHeader = TempPath46(".xls");
            string fake = TempPath46(".xls");
            try
            {
                WriteXls46(noHeader, "Лист1", false, (wb, ws, start) =>
                {
                    var row = ws.CreateRow(0);
                    row.CreateCell(0).SetCellValue("произвольный текст");
                    row.CreateCell(1).SetCellValue(42);
                });
                var file = new ScadaTechObjectReader().Read(noHeader);
                Check(file.Error.Contains("нет листа TEHOBJ") && file.Error.Contains("Лист1"),
                    $"F148: .xls без TEHOBJ и без шапки — ошибка со списком листов: «{file.Error}»");
                Check(file.Error.Contains("формата F12") && file.Error.Contains("5-й строки"),
                    "F148: ошибка объясняет ожидаемый формат (4 строки шапки, данные с 5-й)");

                File.WriteAllText(fake,
                    "<html><body><table><tr><td>TEHOBJ</td></tr></table></body></html>");
                var broken = new ScadaTechObjectReader().Read(fake);
                Check(broken.Error.Contains("не является книгой Excel 97-2003"),
                    $"F148: HTML под видом .xls — понятная ошибка: «{broken.Error}»");
                Check(broken.Error.Contains("пересохраните") || broken.Error.Contains("сохраните"),
                    "F148: ошибка подсказывает пересохранить файл как .xls 97-2003 или .xlsx");
            }
            finally { TryDelete46(noHeader); TryDelete46(fake); }
        }

        /// <summary>Реальный образец заказчика из Work (если файл есть в рабочей копии): 8 строк,
        /// лист «Sheet1», TEHOBJ только в колонке «Раздел».</summary>
        private static void RealSampleChecks46()
        {
            string sample = Path.Combine("Work", "_Генерация POU по таблице техн.объектов", "ТехОбъекты_DVG.xls");
            if (!File.Exists(sample)) sample = Path.Combine("..", sample);
            if (!File.Exists(sample))
            {
                Log("F148: образец Work\\_Генерация POU по таблице техн.объектов\\ТехОбъекты_DVG.xls " +
                    "не найден — проверка реального файла пропущена");
                return;
            }

            var file = new ScadaTechObjectReader().Read(sample);
            Log($"F148: реальный образец — {file.Summary}; первые строки: " +
                string.Join(" | ", file.Rows.Take(2).Select(r => $"{r.Marka}/{r.ObjType}/{r.Kks}")));
            Check(file.Error.Length == 0 && file.Format == "xls 97-2003",
                $"F148: реальный .xls заказчика прочитан (ошибка: «{file.Error}», формат «{file.Format}»)");
            Check(file.SheetPickedByHeader && file.SheetName.Equals("Sheet1", StringComparison.OrdinalIgnoreCase),
                $"F148: в реальном файле лист выбран по шапке — «{file.SheetName}»");
            Check(file.Count == 8 && file.WithMarka == 8,
                $"F148: в реальном перечне 8 строк с Маркой — {file.Count} / {file.WithMarka}");
            Check(file.Rows.Any(r => r.Marka.Contains("_2622_PM_7001A")),
                "F148: реальные марки прочитаны (_2622_PM_7001A)");
        }

        /// <summary>Интерфейс, зависимости и документация F148.</summary>
        private static void UiAndDocChecks46()
        {
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ScadaPouGenerationViewModel.cs");
            Check(vm.Contains("*.xls;*.xlsx;*.xlsm") && vm.Contains("Книга Excel 97-2003 (*.xls)"),
                "F148: диалог перечня принимает .xls (97-2003) и .xlsx/.xlsm");
            Check(vm.Contains("SheetPickedByHeader") && vm.Contains("выбран по шапке F12"),
                "F148: окно сообщает, что лист выбран по шапке вместо TEHOBJ");

            string win = ReadRepoFile(@"IO_PJT\Views\ScadaPouGenerationWindow.xaml");
            Check(win.Contains("Открыть перечень тех.объектов (.xls, .xlsx)") && win.Contains("шапкой F12"),
                "F148: кнопка окна и подсказка называют .xls и выбор листа по шапке");
            string mainXaml = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
            Check(mainXaml.Contains(".xls 97-2003/.xlsx"),
                "F148: подсказка главного окна упоминает формат .xls 97-2003");

            string grid = ReadRepoFile(@"IO_PJT\Services\SheetGrid.cs");
            Check(grid.Contains("WorkbookFactory") && grid.Contains("Ole2Signature") && grid.Contains("NpoiGridBook"),
                "F148: чтение .xls — NPOI по сигнатуре OLE2 (без установленного Excel)");
            string reader = ReadRepoFile(@"IO_PJT\Services\ScadaTechObjectReader.cs");
            Check(reader.Contains("PickSheet") && reader.Contains("HeaderScore") && reader.Contains("DescribeSheets"),
                "F148: лист выбирается по имени → по шапке F12, ошибка перечисляет листы");
            string csproj = ReadRepoFile(@"IO_PJT\IO_PJT.csproj");
            Check(csproj.Contains("NPOI") && csproj.Contains("AcceptNPOIOSMFLicense"),
                "F148: пакет NPOI подключён, лицензия принята в проекте");

            Check(AppInfo.Version == "1.63", $"F148: версия программы 1.63 — {AppInfo.Version}");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F148"), "F148: ТЗ дополнено пунктом F148");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F148"), "F148: журнал IOclass.md дополнен");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("SheetGridFactory"),
                "F148: AI_SPEC описывает фабрику чтения книг");
        }

        // ===== помощники F148 =====

        private static string TempPath46(string extension) =>
            Path.Combine(Path.GetTempPath(), $"iosmoke_f148_{Guid.NewGuid():N}{extension}");

        private static void TryDelete46(string path)
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            try { if (File.Exists(path)) File.Delete(path); } catch { /* файл мог остаться открытым */ }
        }

        /// <summary>Книга .xls (BIFF8/HSSF) с листом и (необязательно) шапкой F12 в строках 1–4;
        /// данные пишет fill(wb, ws, firstRowIndex) — 0-based индекс первой строки данных.</summary>
        private static void WriteXls46(string path, string sheetName, bool withHeader,
            Action<IWorkbook, ISheet, int>? fill, params string[] extraSheetNames)
        {
            IWorkbook wb = new HSSFWorkbook();
            var ws = wb.CreateSheet(sheetName);
            if (withHeader) WriteF12Header46Xls(ws);
            fill?.Invoke(wb, ws, withHeader ? 4 : 0);
            foreach (string name in extraSheetNames) wb.CreateSheet(name);
            using (var fs = File.Create(path)) wb.Write(fs, true);
            wb.Close();
        }

        /// <summary>Шапка F12 для .xls: строка 1 — группы, 2 — группы по колонкам, 3 — русские
        /// заголовки, 4 — имена колонок (как сохраняет F12).</summary>
        private static void WriteF12Header46Xls(ISheet ws)
        {
            var groups1 = ws.CreateRow(0);
            groups1.CreateCell(0).SetCellValue("Cлужебные");
            groups1.CreateCell(2).SetCellValue("ОБЩЕЕ СВ-ВО");
            var groups2 = ws.CreateRow(1);
            var headers = ws.CreateRow(2);
            var fields = ws.CreateRow(3);
            for (int c = 0; c < ScadaTechObjectService.FieldNames.Length; c++)
            {
                groups2.CreateCell(c).SetCellValue(c < 2 ? "Cлужебные" : "ОБЩЕЕ СВ-ВО");
                headers.CreateCell(c).SetCellValue(ScadaTechObjectService.RussianHeaders[c]);
                fields.CreateCell(c).SetCellValue(ScadaTechObjectService.FieldNames[c]);
            }
        }

        /// <summary>Шапка F12 для .xlsx (ClosedXML) — та же раскладка 1–4.</summary>
        private static void WriteF12Header46Xlsx(IXLWorksheet ws)
        {
            ws.Cell(1, 1).Value = "Cлужебные";
            ws.Cell(1, 3).Value = "ОБЩЕЕ СВ-ВО";
            for (int c = 0; c < ScadaTechObjectService.FieldNames.Length; c++)
            {
                ws.Cell(2, c + 1).Value = c < 2 ? "Cлужебные" : "ОБЩЕЕ СВ-ВО";
                ws.Cell(3, c + 1).Value = ScadaTechObjectService.RussianHeaders[c];
                ws.Cell(4, c + 1).Value = ScadaTechObjectService.FieldNames[c];
            }
        }

        /// <summary>Строка перечня в .xls: Раздел/Marka/Тип/Наименование/KKS, остальные пусты.</summary>
        private static void WriteTechObjectRow46(ISheet ws, int index, string marka, string objType,
            string name, string kks)
        {
            var row = ws.CreateRow(index);
            row.CreateCell(2).SetCellValue("TEHOBJ");
            row.CreateCell(3).SetCellValue(marka);
            row.CreateCell(4).SetCellValue(objType);
            row.CreateCell(5).SetCellValue(name);
            row.CreateCell(11).SetCellValue(kks);
        }
    }
}
