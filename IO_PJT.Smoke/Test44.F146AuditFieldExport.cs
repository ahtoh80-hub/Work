using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 44. F146: выгрузка аудита в Excel по полям =====

        /// <summary>F146/F146.1: кнопка «📊 По полям (аудит)...» окна истории (и пункт меню/кнопка
        /// «Аудит по полям» главного окна) создаёт книгу «источник_Audit.xlsx»: первый лист
        /// «Сводка» — по строке «поле — N» на каждое изменённое поле (каждая строка — гиперссылка
        /// на вкладку поля) плюс итоги по действиям, далее вкладка на каждое изменённое поле
        /// («Tag | Поле | Было | Стало | Действие | Дата | Файл | Вкладка»). Источник имени файла —
        /// фильтр «Файл» (REV_FileName), при пустом фильтре — имя базы. Проверяются: имя файла,
        /// группировка и санитизация имён вкладок, сама книга (листы, строки-ссылки сводки, шапка,
        /// итоги, значения, гиперссылки), пустой набор, связка слоёв и версия/документация.</summary>
        private static void Test44_F146AuditFieldExport()
        {
            Log("=== Тест 44: F146 — выгрузка аудита в Excel по полям ===");
            FileNameChecks();
            GroupingChecks();
            ExportChecks();
            EmptyExportChecks();
            UiAndDocChecks44();
        }

        /// <summary>F146: имя файла — «источник_Audit.xlsx» (фильтр «Файл» важнее имени базы).</summary>
        private static void FileNameChecks()
        {
            string db = @"C:\db\BD Modbus 2622-PK-102.accdb";
            Check(AuditFieldExport.BuildFileName("IOLIST_2026_12_09.xlsx", db) == "IOLIST_2026_12_09_Audit.xlsx",
                "F146: имя файла — из фильтра «Файл», расширение отброшено");
            Check(AuditFieldExport.BuildFileName("", db) == "BD Modbus 2622-PK-102_Audit.xlsx",
                "F146: пустой фильтр — имя открытой базы");
            Check(AuditFieldExport.BuildFileName("   ", null) == "Audit_Audit.xlsx",
                "F146: без источника вообще — безопасное имя Audit");
            Check(AuditFieldExport.BuildFileName(@"C:\In\IOLIST.xlsx", null) == "IOLIST_Audit.xlsx",
                "F146: путь в фильтре не попадает в имя файла");
            Check(AuditFieldExport.BuildFileName("a:b*c?.xlsx", null) == "a_b_c_Audit.xlsx",
                "F146: недопустимые для Windows символы заменяются");

            Check(AuditFieldExport.SourceTitle("IOLIST.xlsx", db) == "IOLIST.xlsx",
                "F146: в шапке выгрузки — имя файла-источника как есть");
            Check(AuditFieldExport.SourceTitle("", db) == "BD Modbus 2622-PK-102.accdb",
                "F146: без фильтра в шапке — имя базы с расширением");
        }

        /// <summary>F146: группировка по полю — порядок по количеству, строки по Tag/времени,
        /// имена вкладок безопасны и уникальны.</summary>
        private static void GroupingChecks()
        {
            var rows = new List<AuditRecord>
            {
                AuditRec("Title", "T-2", AuditAction.Update, "C", "D", 2),
                AuditRec("Title", "T-1", AuditAction.Update, "A", "B", 3),
                AuditRec("Title", "T-1", AuditAction.Insert, null, "New", 1),
                AuditRec("Service", "T-1", AuditAction.Update, "S1", "S2", 1),
                AuditRec("", "T-9", AuditAction.MarkedDelete, "x", "y", 1)
            };
            var groups = AuditFieldExport.Build(rows);
            Check(groups.Count == 3, $"F146: группировка по полю ({groups.Count} вкладки)");
            Check(groups[0].Field == "Title" && groups[0].Total == 3 &&
                  groups[0].UpdateCount == 2 && groups[0].InsertCount == 1,
                "F146: самое частое поле — первым, счётчики по действиям");
            Check(groups[0].Rows[0].Tag == "T-1" && groups[0].Rows[0].NewValue == "New" &&
                  groups[0].Rows[1].OldValue == "A",
                "F146: строки вкладки упорядочены по Tag, затем по времени");
            Check(groups.Any(g => g.Field == AuditFieldExport.NoFieldName &&
                  g.SheetName == AuditFieldExport.NoFieldName),
                "F146: пустое имя поля получает подпись «(без поля)»");

            string summary = AuditFieldExport.SummaryText(groups);
            Check(summary.StartsWith("Title — 3") && summary.Contains(Environment.NewLine) &&
                  summary.Contains("(без поля) — 1"),
                "F146: сводный текст — по строке на поле");
            Check(groups.Sum(g => g.Total) == rows.Count, "F146: сводка охватывает все записи");

            string longA = new string('A', 30) + "-1";
            string longB = new string('A', 30) + "-2";
            var longGroups = AuditFieldExport.Build(new List<AuditRecord>
            {
                AuditRec(longA, "T-1", AuditAction.Update, "a", "b", 1),
                AuditRec(longB, "T-2", AuditAction.Update, "c", "d", 1),
                AuditRec(AuditFieldExport.SummarySheetName, "T-3", AuditAction.Update, "e", "f", 1)
            });
            Check(longGroups.All(g => g.SheetName.Length <= AuditFieldExport.MaxSheetNameLength),
                "F146: имя вкладки не длиннее 31 символа");
            Check(longGroups.Select(g => g.SheetName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == longGroups.Count,
                "F146: имена вкладок уникальны даже после обрезки");
            Check(longGroups.Any(g => g.SheetName == AuditFieldExport.SummarySheetName + " ~2"),
                "F146: поле с именем «Сводка» не затирает первый лист");
            Check(longGroups.All(g => g.SheetName.IndexOfAny(new[] { '[', ']', ':', '*', '?', '/', '\\' }) < 0),
                "F146: в именах вкладок нет запрещённых Excel символов");
        }

        /// <summary>F146.1: сама книга — первый лист «Сводка», по строке «поле — N» на каждое поле
        /// (каждая строка — гиперссылка на вкладку поля), итоги по действиям, вкладки полей
        /// с «Было/Стало».</summary>
        private static void ExportChecks()
        {
            string xlsx = Path.Combine(Path.GetTempPath(), $"io_audit_{Guid.NewGuid():N}.xlsx");
            try
            {
                var rows = new List<AuditRecord>
                {
                    AuditRec("Title", "T-1", AuditAction.Update, "A", "B", 1),
                    AuditRec("Title", "T-2", AuditAction.Update, "C", "D", 2),
                    AuditRec("Service", "T-1", AuditAction.Update, "S1", "S2", 1)
                };
                var exporter = new ExcelExportService();
                var result = exporter.ExportAuditByFields(rows, "IOLIST_2026_12_09.xlsx",
                    "Фильтр: файл ~ «IOLIST»", xlsx);
                Check(File.Exists(xlsx), "F146: выгрузка по полям создаёт .xlsx");
                Check(result.FieldCount == 2 && result.RecordCount == 3,
                    $"F146: результат выгрузки — вкладок {result.FieldCount}, записей {result.RecordCount}");

                using var wb = new XLWorkbook(xlsx);
                Check(wb.Worksheets.First().Name == AuditFieldExport.SummarySheetName,
                    "F146: первый лист книги — «Сводка»");
                var ws = wb.Worksheet(AuditFieldExport.SummarySheetName);
                int headerRow = AuditFieldExport.SummaryHeaderRow;
                int firstRow = AuditFieldExport.SummaryFirstRow;
                Check(ws.Cell(5, 1).GetString() == AuditFieldExport.SummaryHeaderText(2) &&
                      ws.Cell(5, 1).GetString().Contains("клик"),
                    "F146.1: над таблицей — подпись «клик по строке открывает вкладку поля»");
                Check(ws.Cell(headerRow, 1).GetString() == "Поле — изменений" &&
                      ws.Cell(headerRow, AuditFieldExport.SummaryHeaders.Length).GetString() == "Вкладка",
                    "F146.1: шапка сводки — «Поле — изменений» … «Вкладка»");
                Check(ws.Cell(headerRow, 2).GetString() == "Insert",
                    "F146.1: количество изменений вынесено в первую колонку, счётчики — со второй");

                // F146.1: каждая строка сводки — отдельная кликабельная ячейка «поле — N»
                Check(ws.Cell(firstRow, 1).GetString() == "Title — 2" &&
                      ws.Cell(firstRow + 1, 1).GetString() == "Service — 1",
                    "F146.1: сводка — по строке «поле — N» на каждое поле");
                Check(!ws.Cell(firstRow, 1).GetString().Contains("\n") &&
                      !ws.Cell(firstRow, 1).Style.Alignment.WrapText,
                    "F146.1: строка поля — обычная ячейка (без многострочного текста)");
                Check(ws.Cell(firstRow, 1).HasHyperlink && ws.Cell(firstRow + 1, 1).HasHyperlink,
                    "F146.1: каждая строка сводки — гиперссылка");
                Check(ws.Cell(firstRow, 1).GetHyperlink().InternalAddress.Contains("Title"),
                    $"F146.1: клик по строке ведёт на вкладку поля ({ws.Cell(firstRow, 1).GetHyperlink().InternalAddress})");
                Check(ws.Cell(firstRow + 1, 1).GetHyperlink().InternalAddress.Contains("Service"),
                    "F146.1: у каждой строки — своя вкладка (Service)");
                Check(ws.Cell(firstRow, 3).GetValue<int>() == 2 && ws.Cell(firstRow, 2).GetValue<int>() == 0,
                    "F146.1: в строке поля — разбивка по действиям (Update=2, Insert=0)");
                Check(ws.Cell(firstRow + 2, 1).GetString() == "Итого — 3" &&
                      ws.Cell(firstRow + 2, 3).GetValue<int>() == 3,
                    "F146.1: под списком — строка итогов «Итого — 3» с суммой по действиям");
                Check(!ws.Cell(firstRow + 2, 1).HasHyperlink,
                    "F146.1: строка итогов не является ссылкой");

                var fieldSheet = wb.Worksheet("Title");
                Check(fieldSheet != null && fieldSheet.Cell(1, 1).GetString().Contains("Поле: Title"),
                    "F146: вкладка поля подписана его именем");
                Check(fieldSheet!.Cell(5, 1).GetString() == "Tag" &&
                      fieldSheet.Cell(5, 3).GetString() == "Было" &&
                      fieldSheet.Cell(5, 4).GetString() == "Стало",
                    "F146: на вкладке поля — колонки Tag/Было/Стало");
                Check(fieldSheet.Cell(6, 1).GetString() == "T-1" &&
                      fieldSheet.Cell(6, 3).GetString() == "A" &&
                      fieldSheet.Cell(6, 4).GetString() == "B" &&
                      fieldSheet.Cell(6, 5).GetString() == "Update",
                    "F146: на вкладке поля — строка изменения (было → стало)");
                Check(fieldSheet.LastRowUsed()!.RowNumber() == 7,
                    "F146: на вкладке поля ровно две строки изменений");
                Check(wb.Worksheet("Service")!.Cell(6, 3).GetString() == "S1",
                    "F146: у каждого поля — своя вкладка");
            }
            finally
            {
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят Excel */ }
            }
        }

        /// <summary>F146.1: пустой набор записей не роняет выгрузку — книга со сводкой без вкладок.</summary>
        private static void EmptyExportChecks()
        {
            string xlsx = Path.Combine(Path.GetTempPath(), $"io_audit_empty_{Guid.NewGuid():N}.xlsx");
            try
            {
                var empty = new ExcelExportService().ExportAuditByFields(
                    new List<AuditRecord>(), "db.accdb", "Фильтр: не задан", xlsx);
                using var wb = new XLWorkbook(xlsx);
                var ws = wb.Worksheet(AuditFieldExport.SummarySheetName);
                Check(empty.FieldCount == 0 && wb.Worksheets.Count == 1 &&
                      ws.Cell(AuditFieldExport.SummaryFirstRow, 1).GetString() == "Изменений нет",
                    "F146: пустой набор — книга со сводкой без вкладок полей");
                Check(ws.Cell(AuditFieldExport.SummaryHeaderRow, 1).GetString() == "Поле — изменений",
                    "F146.1: шапка сводки есть и при пустом наборе");
            }
            finally
            {
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят Excel */ }
            }
        }

        /// <summary>F146/F146.1: связка слоёв (кнопка → команда → сервис), точка входа из главного
        /// окна и версия/документация.</summary>
        private static void UiAndDocChecks44()
        {
            string xaml = ReadRepoFile(@"IO_PJT\Views\HistoryWindow.xaml");
            Check(xaml.Contains("ExportByFieldsCommand") && xaml.Contains("По полям"),
                "F146: в окне истории — кнопка выгрузки по полям");
            string main = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
            Check(main.Contains("AuditExportCommand") && main.Contains("Аудит по полям"),
                "F146.1: в главном окне — меню и кнопка тулбара «Аудит по полям»");
            string mainVm = ReadRepoFile(@"IO_PJT\ViewModels\MainViewModel.cs");
            Check(mainVm.Contains("AuditExportCommand") && mainVm.Contains("OpenAuditExportWindow"),
                "F146.1: команда главного окна открывает окно истории с выгрузкой");
            string mainCs = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml.cs");
            Check(mainCs.Contains("OpenAuditExportWindow") && mainCs.Contains("ShowHistory(true)"),
                "F146.1: code-behind сразу запускает ExportByFieldsCommand в окне истории");
            string fields = ReadRepoFile(@"IO_PJT\Models\AuditFieldExport.cs");
            Check(fields.Contains("SummaryHeaderText") && fields.Contains("TotalLine") &&
                  fields.Contains("SummaryHeaders"),
                "F146.1: раскладка сводки (шапка, подпись, итоги) — в AuditFieldExport");
            string vm = ReadRepoFile(@"IO_PJT\ViewModels\HistoryViewModel.cs");
            Check(vm.Contains("ExportAuditByFields") && vm.Contains("AuditFieldExport.BuildFileName") &&
                  vm.Contains("AuditFieldExport.SourceTitle"),
                "F146: команда окна берёт имя файла из фильтра/базы и вызывает экспорт");
            string svc = ReadRepoFile(@"IO_PJT\Services\ExcelExportService.cs");
            Check(svc.Contains("ExportAuditByFields") && svc.Contains("XLHyperlink") &&
                  svc.Contains("FillAuditFieldSheet") && svc.Contains("g.SummaryLine"),
                "F146.1: сервис экспорта строит сводку строками, вкладки и гиперссылки");
            string iface = ReadRepoFile(@"IO_PJT\Services\Interfaces.cs");
            Check(iface.Contains("AuditFieldExportResult ExportAuditByFields"),
                "F146: метод выгрузки объявлен в IExcelExportService");
            Check(AppInfo.Version == "1.58", $"F146: версия программы 1.58 (факт {AppInfo.Version})");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F146:"), "F146: запись в перечне изменений ТЗ");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F146"), "F146: раздел журнала в IOclass.md");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F146"), "F146: веха в AI_SPEC.md");
        }

        private static AuditRecord AuditRec(string field, string tag, AuditAction action,
            string? oldValue, string? newValue, int minutes) => new()
        {
            TableName = "IO_LIST",
            FieldName = field,
            Tag = tag,
            Action = action,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedAt = new DateTime(2026, 12, 10, 10, 0, 0).AddMinutes(minutes),
            ChangedBy = "smoke",
            FileName = "IOLIST_2026_12_09.xlsx",
            Sheet = "ALL",
            System = "DCS"
        };
    }
}
