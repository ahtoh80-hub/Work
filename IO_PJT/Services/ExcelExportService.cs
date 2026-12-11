using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClosedXML.Excel;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>Выгрузка данных и истории изменений в Excel (.xlsx) — ТЗ F7.3.</summary>
    public sealed class ExcelExportService : IExcelExportService
    {
        /// <summary>Экспорт истории «что на что менялось» с фильтрами (F7.3).</summary>
        public void ExportAudit(IEnumerable<AuditRecord> rows, string filePath)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("История");

            string[] headers = { "Дата/время", "Таблица", "Tag", "Действие", "Поле",
                                 "Старое значение", "Новое значение", "Файл (REV_FileName)",
                                 "Вкладка (REV_Sheet)", "Система", "Совпадение, %", "Автор", "Изменение" };
            for (int i = 0; i < headers.Length; i++)
                ws.Cell(1, i + 1).Value = headers[i];
            ws.Row(1).Style.Font.Bold = true;

            int r = 2;
            foreach (var a in rows)
            {
                ws.Cell(r, 1).Value = a.ChangedAt.ToString("yyyy-MM-dd HH:mm:ss");
                ws.Cell(r, 2).Value = a.TableName;
                ws.Cell(r, 3).Value = a.Tag ?? "";
                ws.Cell(r, 4).Value = a.Action.ToString();
                ws.Cell(r, 5).Value = a.FieldName;
                ws.Cell(r, 6).Value = a.OldValue ?? "";
                ws.Cell(r, 7).Value = a.NewValue ?? "";
                ws.Cell(r, 8).Value = a.FileName ?? ""; // F7.6: документ-источник
                ws.Cell(r, 9).Value = a.Sheet ?? "";     // F7.7: вкладка-источник (F2.16)
                ws.Cell(r, 10).Value = a.System ?? "";   // F7.6: система
                if (a.MatchPercent.HasValue) ws.Cell(r, 11).Value = a.MatchPercent.Value; // F147: совпадение, %
                else ws.Cell(r, 11).Value = "";
                ws.Cell(r, 12).Value = a.ChangedBy;
                ws.Cell(r, 13).Value = a.ChangeDescription;
                // F2.11/F2.15: пометка на удаление и очистка Tag — красным шрифтом;
                // F9.8: ошибки связывания Modbus — также красным
                if (a.Action == AuditAction.MarkedDelete || a.Action == AuditAction.TagCleaned ||
                    a.Action == AuditAction.ModbusError)
                    ws.Row(r).Style.Font.FontColor = XLColor.FromHtml("#C42B1C");
                // F9.1: задвоение тега между документами — жёлтым (предупреждение);
                // F9.8: предупреждения связывания Modbus — также жёлтым
                else if (a.Action == AuditAction.Duplicate || a.Action == AuditAction.ModbusWarning)
                    ws.Row(r).Style.Font.FontColor = XLColor.FromHtml("#9C6500");
                // F140: восстановление из архива — синим (обратная операция к MarkedDelete)
                else if (a.Action == AuditAction.Restore)
                    ws.Row(r).Style.Font.FontColor = XLColor.FromHtml("#0F548C");
                // F147: переименование тега (склейка удалённого и добавленного) — зелёным
                else if (a.Action == AuditAction.TagRenamed)
                    ws.Row(r).Style.Font.FontColor = XLColor.FromHtml("#107C10");
                r++;
            }
            ws.Columns().AdjustToContents();
            wb.SaveAs(filePath);
        }

        /// <summary>F7.8: экспорт отчёта «Формирование отчёта» (сводка: документ → ячейка → количество по типам
        /// + итоги документа и общий итог) в .xlsx.</summary>
        public void ExportAuditReport(IEnumerable<AuditReportRow> rows, string filterText, string filePath)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Отчёт");

            ws.Cell(1, 1).Value = "Отчёт по истории изменений IO_LIST_Audit";
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(2, 1).Value = filterText;

            string[] headers = { "Документ (файл :: вкладка)", "Ячейка (поле)", "Insert", "Update", "Delete",
                                 "CriticalError", "MarkedDelete", "TagCleaned", "Duplicate",
                                 "ModbusWarning", "ModbusError", "Restore", "TagRenamed", "Всего" };
            for (int i = 0; i < headers.Length; i++)
                ws.Cell(4, i + 1).Value = headers[i];
            ws.Row(4).Style.Font.Bold = true;

            int r = 5;
            foreach (var row in rows)
            {
                ws.Cell(r, 1).Value = row.Document;
                ws.Cell(r, 2).Value = row.Field;
                ws.Cell(r, 3).Value = row.InsertCount;
                ws.Cell(r, 4).Value = row.UpdateCount;
                ws.Cell(r, 5).Value = row.DeleteCount;
                ws.Cell(r, 6).Value = row.CriticalErrorCount;
                ws.Cell(r, 7).Value = row.MarkedDeleteCount;
                ws.Cell(r, 8).Value = row.TagCleanedCount;
                ws.Cell(r, 9).Value = row.DuplicateCount;
                ws.Cell(r, 10).Value = row.ModbusWarningCount; // F9.8
                ws.Cell(r, 11).Value = row.ModbusErrorCount;   // F9.8
                ws.Cell(r, 12).Value = row.RestoreCount;       // F140
                ws.Cell(r, 13).Value = row.TagRenamedCount;    // F147
                ws.Cell(r, 14).Value = row.Total;
                if (row.IsSubtotal || row.IsTotal)
                {
                    // Итоги — полужирным с заливкой (как в окне отчёта)
                    ws.Row(r).Style.Font.Bold = true;
                    ws.Row(r).Style.Fill.BackgroundColor =
                        XLColor.FromHtml(row.IsTotal ? "#DDE6F0" : "#EFF3F8");
                }
                r++;
            }
            ws.Columns().AdjustToContents();
            wb.SaveAs(filePath);
        }

        /// <summary>F146/F146.1: выгрузка аудита «по полям» — первый лист «Сводка» с таблицей
        /// «файл | поле — количество изменений» (каждая строка поля — кликабельная ссылка на
        /// вкладку поля, т.к. Excel допускает одну гиперссылку на ячейку), итогами по действиям
        /// и ссылками, далее по листу на каждое изменённое поле («Файл | Tag | Поле | Было |
        /// Стало | Действие | Дата | Вкладка | Система | Автор»).
        /// F146.2: первая колонка сводки и вкладок полей — имя файла полученных данных.</summary>
        public AuditFieldExportResult ExportAuditByFields(IEnumerable<AuditRecord> rows,
                                                          string sourceName, string filterText, string filePath)
        {
            var groups = AuditFieldExport.Build(rows);
            using var wb = new XLWorkbook();
            var summary = wb.Worksheets.Add(AuditFieldExport.SummarySheetName); // первый лист книги
            var fieldSheets = new List<(AuditFieldGroup Group, IXLWorksheet Sheet)>();
            foreach (var g in groups) fieldSheets.Add((g, wb.Worksheets.Add(g.SheetName)));

            int total = groups.Sum(g => g.Total);
            summary.Cell(1, 1).Value = $"Аудит изменений — {sourceName}";
            summary.Cell(1, 1).Style.Font.Bold = true;
            summary.Cell(1, 1).Style.Font.FontSize = 14;
            summary.Cell(2, 1).Value = filterText;
            summary.Cell(3, 1).Value =
                $"Записей: {total} · полей: {groups.Count} · выгружено: {DateTime.Now:yyyy-MM-dd HH:mm}";
            summary.Cell(5, 1).Value = AuditFieldExport.SummaryHeaderText(groups.Count);
            summary.Cell(5, 1).Style.Font.Bold = true;

            FillAuditSummaryTable(summary, fieldSheets, AuditFieldExport.SummaryHeaderRow);
            foreach (var (group, sheet) in fieldSheets)
                FillAuditFieldSheet(sheet, group, sourceName, filterText, summary);

            wb.SaveAs(filePath);
            return new AuditFieldExportResult
            {
                FieldCount = groups.Count,
                RecordCount = total,
                SheetNames = fieldSheets.Select(x => x.Sheet.Name).ToList()
            };
        }

        /// <summary>F146/F146.1: таблица сводки — по строке на поле: имя файла данных, «поле — N»
        /// (гиперссылка на вкладку поля), счётчики действий, имя вкладки (тоже ссылка) и строка итогов.
        /// F146.2: файл данных — первая колонка, «поле — N» — вторая, счётчики — с третьей.</summary>
        private static void FillAuditSummaryTable(IXLWorksheet summary,
            List<(AuditFieldGroup Group, IXLWorksheet Sheet)> fieldSheets, int headerRow)
        {
            string[] headers = AuditFieldExport.SummaryHeaders;
            for (int i = 0; i < headers.Length; i++)
                summary.Cell(headerRow, i + 1).Value = headers[i];
            summary.Row(headerRow).Style.Font.Bold = true;
            summary.Row(headerRow).Style.Fill.BackgroundColor = XLColor.FromHtml("#DDE6F0");

            int r = headerRow + 1;
            foreach (var (g, sheet) in fieldSheets)
            {
                // F146.2: имя файла полученных данных — первая колонка (несколько — перечисление)
                summary.Cell(r, AuditFieldExport.SummaryFileColumn).Value = AuditFieldExport.FileLabel(g);
                // F146.1: строка сводки «поле — количество изменений» — кликабельна целиком
                summary.Cell(r, AuditFieldExport.SummaryLabelColumn).Value = g.SummaryLine;
                summary.Cell(r, AuditFieldExport.SummaryLabelColumn).Style.Font.Bold = true;
                for (int i = 0; i < AuditFieldExport.SummaryActions.Length; i++)
                    summary.Cell(r, AuditFieldExport.SummaryActionsColumn + i).Value =
                        g.CountOf(AuditFieldExport.SummaryActions[i]);
                summary.Cell(r, headers.Length).Value = g.SheetName;

                var target = sheet.Cell(1, 1);
                LinkCell(summary.Cell(r, AuditFieldExport.SummaryLabelColumn),
                    new XLHyperlink(target) { Tooltip = $"Изменения поля {g.Field}" });
                LinkCell(summary.Cell(r, headers.Length), new XLHyperlink(target) { Tooltip = "Перейти на вкладку поля" });
                r++;
            }

            if (fieldSheets.Count == 0)
            {
                summary.Cell(r, AuditFieldExport.SummaryLabelColumn).Value = "Изменений нет";
            }
            else
            {
                // F146.2: общие цифры изменений — как есть (строка «Итого — N» и те же суммы)
                summary.Cell(r, AuditFieldExport.SummaryLabelColumn).Value =
                    AuditFieldExport.TotalLine(fieldSheets.Select(x => x.Group));
                summary.Cell(r, AuditFieldExport.SummaryLabelColumn).Style.Font.Bold = true;
                for (int i = 0; i < AuditFieldExport.SummaryActions.Length; i++)
                    summary.Cell(r, AuditFieldExport.SummaryActionsColumn + i).Value = AuditFieldExport.TotalOf(
                        fieldSheets.Select(x => x.Group), AuditFieldExport.SummaryActions[i]);
                summary.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F2F2");
                summary.Range(r, 1, r, headers.Length).Style.Font.Bold = true;
            }

            if (fieldSheets.Count > 0) summary.Range(headerRow, 1, r - 1, headers.Length).SetAutoFilter();
            summary.SheetView.FreezeRows(headerRow);
            summary.Column(AuditFieldExport.SummaryFileColumn).Width = 34;
            summary.Column(AuditFieldExport.SummaryLabelColumn).Width = 34;
            for (int c = AuditFieldExport.SummaryActionsColumn; c <= headers.Length - 1; c++)
                summary.Column(c).Width = 13;
            summary.Column(headers.Length).Width = 22;
        }

        /// <summary>F146/F146.2: вкладка поля — «Файл | Tag | Поле | Было | Стало | Действие | Дата |
        /// Вкладка | Система | Автор» (имя файла данных — первая колонка), цветовая разметка
        /// действий как в общей истории (F2.11/F9.1/F9.8/F140).</summary>
        private static void FillAuditFieldSheet(IXLWorksheet sheet, AuditFieldGroup group,
            string sourceName, string filterText, IXLWorksheet summary)
        {
            sheet.Cell(1, 1).Value = $"Поле: {group.Field} · изменений: {group.Total}";
            sheet.Cell(1, 1).Style.Font.Bold = true;
            sheet.Cell(1, 1).Style.Font.FontSize = 13;
            sheet.Cell(2, 1).Value = filterText;
            sheet.Cell(3, 1).Value = $"Источник: {sourceName}";
            LinkCell(sheet.Cell(3, 3), new XLHyperlink(summary.Cell(1, 1)) { Tooltip = "Вернуться к сводке" });
            sheet.Cell(3, 3).Value = "← в сводку";

            string[] headers = AuditFieldExport.FieldHeaders;
            const int headerRow = 5;
            for (int i = 0; i < headers.Length; i++)
                sheet.Cell(headerRow, i + 1).Value = headers[i];
            sheet.Row(headerRow).Style.Font.Bold = true;
            sheet.Row(headerRow).Style.Fill.BackgroundColor = XLColor.FromHtml("#DDE6F0");

            int r = headerRow + 1;
            foreach (var a in group.Rows)
            {
                sheet.Cell(r, 1).Value = AuditFieldExport.FileLabel(a); // F146.2: файл данных — первый
                sheet.Cell(r, 2).Value = a.Tag ?? "";
                sheet.Cell(r, 3).Value = a.FieldName;
                sheet.Cell(r, 4).Value = a.OldValue ?? "";
                sheet.Cell(r, 5).Value = a.NewValue ?? "";
                sheet.Cell(r, 6).Value = a.Action.ToString();
                sheet.Cell(r, 7).Value = a.ChangedAt.ToString("yyyy-MM-dd HH:mm:ss");
                sheet.Cell(r, 8).Value = a.Sheet ?? "";
                sheet.Cell(r, 9).Value = a.System ?? "";
                sheet.Cell(r, 10).Value = a.ChangedBy;
                ApplyAuditActionColor(sheet.Row(r), a.Action);
                r++;
            }
            if (group.Rows.Count > 0) sheet.Range(headerRow, 1, r - 1, headers.Length).SetAutoFilter();
            sheet.SheetView.FreezeRows(headerRow);

            int[] widths = { 34, 24, 18, 45, 45, 14, 20, 14, 12, 24 };
            for (int i = 0; i < widths.Length && i < headers.Length; i++) sheet.Column(i + 1).Width = widths[i];
        }

        /// <summary>F146: оформление ячейки-перехода (синий подчёркнутый текст со ссылкой).</summary>
        private static void LinkCell(IXLCell cell, XLHyperlink link)
        {
            cell.SetHyperlink(link);
            cell.Style.Font.FontColor = XLColor.FromHtml("#0F548C");
            cell.Style.Font.Underline = XLFontUnderlineValues.Single;
        }

        /// <summary>F2.11/F2.15/F9.1/F9.8/F140: цвет строки по действию аудита.</summary>
        private static void ApplyAuditActionColor(IXLRow row, AuditAction action)
        {
            if (action == AuditAction.MarkedDelete || action == AuditAction.TagCleaned ||
                action == AuditAction.ModbusError)
                row.Style.Font.FontColor = XLColor.FromHtml("#C42B1C");
            else if (action == AuditAction.Duplicate || action == AuditAction.ModbusWarning)
                row.Style.Font.FontColor = XLColor.FromHtml("#9C6500");
            else if (action == AuditAction.Restore)
                row.Style.Font.FontColor = XLColor.FromHtml("#0F548C");
            else if (action == AuditAction.TagRenamed) // F147
                row.Style.Font.FontColor = XLColor.FromHtml("#107C10");
        }

        /// <summary>F140: экспорт архива IO_LIST_DEL (строки, показанные в окне) в .xlsx —
        /// поля отображения архива + причина переноса и таблица-источник.</summary>
        public void ExportDeleted(IEnumerable<DeletedPointRow> rows, string tableName, string filePath)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("IO_LIST_DEL");
            ws.Cell(1, 1).Value = $"Архив удалённых сигналов (IO_LIST_DEL) → восстановление в [{tableName}]";
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(2, 1).Value = $"Выгружено: {DateTime.Now:yyyy-MM-dd HH:mm}";

            string[] headers = { "ID в архиве", "Tag", "Title", "System", "Тип сигнала (IoType)",
                                 "Файл (REV_FileName)", "Вкладка (REV_Sheet)", "Причина (REV_Description)",
                                 "Дата изменения", "Таблица-источник (SRC_Table)", "Таблица восстановления" };
            for (int i = 0; i < headers.Length; i++)
                ws.Cell(4, i + 1).Value = headers[i];
            ws.Row(4).Style.Font.Bold = true;

            int r = 5;
            foreach (var row in rows)
            {
                ws.Cell(r, 1).Value = row.Id;
                ws.Cell(r, 2).Value = row.Tag;
                ws.Cell(r, 3).Value = row.Title ?? "";
                ws.Cell(r, 4).Value = row.System ?? "";
                ws.Cell(r, 5).Value = row.IoType ?? "";
                ws.Cell(r, 6).Value = row.FileName ?? "";
                ws.Cell(r, 7).Value = row.Sheet ?? "";
                ws.Cell(r, 8).Value = row.Description ?? "";
                if (row.DateModified.HasValue)
                    ws.Cell(r, 9).Value = row.DateModified.Value.ToString("yyyy-MM-dd HH:mm");
                ws.Cell(r, 10).Value = row.SourceTable ?? "";
                ws.Cell(r, 11).Value = tableName;
                r++;
            }
            ws.Columns().AdjustToContents();
            wb.SaveAs(filePath);
        }

        /// <summary>Экспорт списка точек (все колонки дерева IOclass) в .xlsx.</summary>
        public void ExportPoints(IEnumerable<IoPoint> points, string filePath)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("IO_LIST");

            var columns = FieldRegistry.Columns;
            for (int i = 0; i < columns.Length; i++)
            {
                ws.Cell(1, i + 1).Value = columns[i];
            }
            ws.Row(1).Style.Font.Bold = true;

            int r = 2;
            foreach (var p in points)
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    var v = FieldRegistry.GetValue(p, columns[i]);
                    string text = v switch
                    {
                        null => "",
                        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm"),
                        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                        _ => v.ToString() ?? ""
                    };
                    ws.Cell(r, i + 1).Value = text;
                }
                r++;
            }
            ws.Columns().AdjustToContents();
            wb.SaveAs(filePath);
        }
    }

    /// <summary>Резервное копирование таблицы: копия с датой/временем в имени (Задание п.5).</summary>
    public sealed class BackupService : IBackupService
    {
        private readonly string _dbPath;

        public BackupService(string dbPath) => _dbPath = dbPath;

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>SELECT * INTO [имя_копии] FROM [таблица]. Возвращает имя таблицы-копии.</summary>
        public string BackupTable(string tableName)
        {
            string copyName = $"{tableName}_BAK_{DateTime.Now:yyyyMMdd_HHmmss}";
            string sql = $"SELECT * INTO [{copyName}] FROM [{tableName}]";
            using (var cn = new System.Data.OleDb.OleDbConnection(ConnStr))
            {
                cn.Open();
                using var cmd = new System.Data.OleDb.OleDbCommand(sql, cn);
                cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                cmd.ExecuteNonQuery();
            }
            SchemaDescriptions.Invalidate(_dbPath); // F117: новая таблица-копия
            SchemaDescriptions.Ensure(_dbPath); // F117: описания таблицы-копии
            return copyName;
        }
    }
}
