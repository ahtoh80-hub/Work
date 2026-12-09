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
                                 "Вкладка (REV_Sheet)", "Система", "Автор", "Изменение" };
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
                ws.Cell(r, 11).Value = a.ChangedBy;
                ws.Cell(r, 12).Value = a.ChangeDescription;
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
                                 "ModbusWarning", "ModbusError", "Restore", "Всего" };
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
                ws.Cell(r, 13).Value = row.Total;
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
