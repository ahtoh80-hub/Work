using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ===== 36. F138: перенос удаляемых сигналов в IO_LIST_DEL =====

        /// <summary>F138: при импорте строки удаляемых сигналов не теряются — переносятся в
        /// IO_LIST_DEL (полная копия структуры IO_LIST: все колонки + ID). Источники: (1) теги,
        /// помеченные к удалению при замене документов (F2.11), (2) все строки режима «Заменить».
        /// Проверяется: DDL/миграция, копия всех полей и ID, идемпотентность, отчёт и UI.</summary>
        private static void Test36_F138DeletedArchive()
        {
            Log("=== Тест 36: F138 — перенос удаляемых сигналов в IO_LIST_DEL ===");
            SchemaChecks();
            MoveAllChecks();
            MarkMissingChecks();
            ImportReplaceChecks();
            ImportReplaceDocsChecks();
            UiChecks138();
        }

        /// <summary>F138: таблица-архив создаётся с полной структурой IO_LIST (без индекса Tag).</summary>
        private static void SchemaChecks()
        {
            Check(Schema.DeletedTable == "IO_LIST_DEL",
                $"F138: имя таблицы-архива — {Schema.DeletedTable}");
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db); // CreateDb → EnsureServiceTables (таблица-архив создаётся сразу)
                var tables = creator.GetTableNames();
                Check(tables.Contains(Schema.DeletedTable, StringComparer.OrdinalIgnoreCase),
                    $"F138: IO_LIST_DEL создаётся вместе со служебными таблицами ({tables.Count} таблиц)");
                creator.EnsureDeletedTable(); // идемпотентно
                var io = creator.GetColumns(Schema.DefaultTable);
                var del = creator.GetColumns(Schema.DeletedTable);
                // F140: архив = все колонки IO_LIST (в том же порядке) + служебные SRC_ID и SRC_Table
                Check(del.Count == io.Count + 2 && del.Take(io.Count).SequenceEqual(io),
                    $"F138/F140: структура IO_LIST_DEL = колонки IO_LIST + SRC_ID + SRC_Table (колонок {del.Count}/{io.Count + 2})");
                Check(del.Contains(Schema.DeletedSourceColumn, StringComparer.OrdinalIgnoreCase) &&
                      del.Contains(Schema.DeletedSourceIdColumn, StringComparer.OrdinalIgnoreCase),
                    $"F140: в архиве есть служебные колонки {Schema.DeletedSourceColumn}/{Schema.DeletedSourceIdColumn}");
                Check(Schema.DataColumns.All(c => del.Contains(c, StringComparer.OrdinalIgnoreCase)),
                    "F138: в архиве есть все колонки данных (133)");
                // нет уникального индекса Tag — повторный перенос того же тега допустим
                using (var cn = new System.Data.OleDb.OleDbConnection(DbProbe.ConnStrWithTimeout(db)))
                {
                    cn.Open();
                    var p = new IoPoint();
                    p.Identification.Tag = "DUP-DEL";
                    new IOListRepository(db, Schema.DeletedTable, new AuditService(db, new EventLogger()), new EventLogger())
                        .Insert(p);
                    new IOListRepository(db, Schema.DeletedTable, new AuditService(db, new EventLogger()), new EventLogger())
                        .Insert(p);
                    using var cmd = new System.Data.OleDb.OleDbCommand(
                        $"SELECT COUNT(*) FROM [{Schema.DeletedTable}] WHERE [Tag] = 'DUP-DEL'", cn);
                    int n = Convert.ToInt32(cmd.ExecuteScalar());
                    Check(n == 2, $"F138: уникального индекса Tag нет — две копии одного тега ({n})");
                }
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F138: значение поля записи по имени колонки (через FieldRegistry).</summary>
        private static string? Fld(IoPoint p, string column) =>
            FieldRegistry.GetValue(p, column)?.ToString();

        /// <summary>F138: режим «Заменить» — все строки переносятся в IO_LIST_DEL (полная копия).</summary>
        private static void MoveAllChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);

                var p1 = MakePoint("T-ONE", "AI-COM", "S1");
                FieldRegistry.SetValue(p1, "M_BusBlock", "MB_TCP_1");
                FieldRegistry.SetValue(p1, "M_BusDataOut", "MB_TCP_1.DataOut[3]");
                FieldRegistry.SetValue(p1, "M_Address", 579);
                var p2 = MakePoint("T-TWO", "DI", "S2");
                var p3 = MakePoint("T-THREE", "DO", "S3");

                long id1 = app.Repo.Insert(p1);
                long id2 = app.Repo.Insert(p2);
                app.Repo.Insert(p3);
                Check(app.Repo.Count() == 3, "F138: до переноса в IO_LIST 3 строки");

                int moved = app.Repo.MoveAllToDeleted();
                Check(moved == 3, $"F138: режим «Заменить» переносит все строки (факт {moved})");
                Check(app.Repo.Count() == 0, "F138: IO_LIST после переноса пуста");

                app.UseTable(Schema.DeletedTable);
                var archived = app.Repo.GetAll();
                Check(archived.Count == 3, $"F138: в IO_LIST_DEL 3 строки (факт {archived.Count})");
                var a1 = archived.FirstOrDefault(x => x.Tag == "T-ONE");
                Check(a1 != null, "F138: строка T-ONE скопирована в архив");
                long? src1 = ArchSrcId(db, "T-ONE");
                Check(src1 == id1,
                    $"F138/F140: исходный ID сохранён в SRC_ID (было {id1}, стало {src1})");
                Check(a1 != null && Fld(a1, "M_BusBlock") == "MB_TCP_1" &&
                      Fld(a1, "M_BusDataOut") == "MB_TCP_1.DataOut[3]" &&
                      Fld(a1, "M_Address") == "579",
                    "F138: скопированы значения колонок (M_BusBlock/M_BusDataOut/M_Address)");
                Check(a1 != null && Fld(a1, "IoType") == "AI-COM",
                    "F138: тип сигнала скопирован");
                Check(ArchSrcId(db, "T-TWO") == id2,
                    "F138/F140: вторая строка перенесена с тем же исходным ID (SRC_ID)");
                var hist = app.Audit.GetHistory();
                Check(hist.Any(r => r.Action == AuditAction.Delete && r.NewValue == Schema.DeletedTable),
                    "F138: в истории — запись о массовом переносе (куда: IO_LIST_DEL)");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F138: замена документов — отсутствующие теги переносятся в архив с причиной.</summary>
        private static void MarkMissingChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);

                IoPoint Doc(IoPoint p)
                {
                    p.Revision ??= new Revision();
                    p.Revision.FileName = "old.xlsx";
                    p.Revision.Sheet = "ALL";
                    return p;
                }
                var keep = Doc(MakePoint("KEEP-1", "AI-COM", "S1"));
                var gone1 = Doc(MakePoint("GONE-1", "AI-COM", "S1"));
                FieldRegistry.SetValue(gone1, "M_BusBlock", "MB_OLD");
                var gone2 = Doc(MakePoint("GONE-2", "DI", "S2"));
                app.Repo.Insert(keep);
                long idGone1 = app.Repo.Insert(gone1);
                app.Repo.Insert(gone2);

                var tagsInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KEEP-1" };
                var docs = new List<(string FileName, string? Sheet)> { ("old.xlsx", "ALL") };
                var replaced = app.Repo.MarkMissingTagsForDeletion(tagsInFile, docs, "new.xlsx", "ALL");
                var moved = replaced.Tags; // F139: результат + счётчики сверено/перелиновано
                Check(moved.Count == 2 && moved.Contains("GONE-1") && moved.Contains("GONE-2"),
                    $"F138: отсутствующие в новой версии теги перенесены ({string.Join(", ", moved)})");
                Check(replaced.Scanned == 3,
                    $"F139: сверено строк документов-заменителей (факт {replaced.Scanned}, ожидалось 3)");
                Check(replaced.Relined == 1,
                    $"F139: перелиновано выживших строк (факт {replaced.Relined}, ожидалось 1)");
                Check(app.Repo.Count() == 1 && app.Repo.GetByTag("KEEP-1") != null,
                    "F138: выживший тег остался в IO_LIST");
                Check(app.Repo.GetByTag("GONE-1") == null,
                    "F138: помеченный тег удалён из IO_LIST (перенесён, а не оставлен)");
                Check(app.Repo.GetByTag("KEEP-1")!.Revision!.FileName == "new.xlsx",
                    "F138: выживший тег перенесён на новый документ (F2.16)");

                app.UseTable(Schema.DeletedTable);
                var arch = app.Repo.GetAll();
                Check(arch.Count == 2, $"F138: в архиве 2 строки (факт {arch.Count})");
                var g1 = arch.FirstOrDefault(x => x.Tag == "GONE-1");
                Check(g1 != null && ArchSrcId(db, "GONE-1") == idGone1,
                    "F138/F140: исходный ID перенесённой строки сохранён (SRC_ID)");
                Check(g1 != null && Fld(g1, "M_BusBlock") == "MB_OLD",
                    "F138: данные строки сохранены полностью");
                Check(g1?.Revision?.Description?.StartsWith("Удаляются, отсутствуют в последней версии файла") == true,
                    $"F138: причина переноса записана в REV_Description («{g1?.Revision?.Description}»)");
                Check(g1?.Revision?.FileName == "old.xlsx" && g1?.Revision?.Sheet == "ALL",
                    "F138: прежний документ записи сохранён в архиве");

                app.UseTable(Schema.DefaultTable);
                var again = app.Repo.MarkMissingTagsForDeletion(tagsInFile, docs, "new.xlsx", "ALL");
                Check(again.Moved == 0, "F138: повторная замена ничего не переносит (идемпотентно)");
                Check(again.Scanned == 0, // выживший тег уже на новом документе — заменяемых строк нет
                    $"F139: повторная замена не находит строк прежнего документа (сверено {again.Scanned})");
                Check(again.Relined == 0, "F139: повторная замена ничего не перелиновывает");
                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.Count() == 2, "F138: дублей в архиве не появилось");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F138: минимальный лист IO_LIST для импорта (Tag + System).</summary>
        private static void WriteIoListFile(string path, params string[] tags)
        {
            using var wb = new ClosedXML.Excel.XLWorkbook();
            var ws = wb.Worksheets.Add("ALL");
            ws.Cell(1, 1).Value = "Tag";
            ws.Cell(1, 2).Value = "System";
            for (int i = 0; i < tags.Length; i++)
            {
                ws.Cell(i + 2, 1).Value = tags[i];
                ws.Cell(i + 2, 2).Value = "РСУ";
            }
            wb.SaveAs(path);
        }

        /// <summary>F138: маппинг Tag + System для импорта IO_LIST.</summary>
        private static List<ColumnMap> IoListMaps() => new()
        {
            new ColumnMap { ExcelColumn = "Tag", AccessColumn = "Tag" },
            new ColumnMap { ExcelColumn = "System", AccessColumn = "System" }
        };

        /// <summary>F140: исходный ID строки архива (SRC_ID) по тегу — проверка «копия строки»
        /// без чтения служебных колонок через модель.</summary>
        private static long? ArchSrcId(string db, string tag)
        {
            using var cn = new System.Data.OleDb.OleDbConnection(DbProbe.ConnStrWithTimeout(db));
            cn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(
                $"SELECT [{Schema.DeletedSourceIdColumn}] FROM [{Schema.DeletedTable}] WHERE [Tag] = ?", cn);
            cmd.Parameters.AddWithValue("?", tag);
            var v = cmd.ExecuteScalar();
            return v == null || v == DBNull.Value ? null : Convert.ToInt64(v);
        }

        /// <summary>F138: полный импорт в режиме «Заменить» — старые строки уходят в IO_LIST_DEL.</summary>
        private static void ImportReplaceChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_del_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                app.Repo.Insert(MakePoint("OLD-1", "AI-COM", "S1"));
                app.Repo.Insert(MakePoint("OLD-2", "DI", "S2"));
                WriteIoListFile(xlsx, "NEW-1", "NEW-2", "NEW-3");

                var report = app.Import.Import(new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Replace,
                    WithAudit = false
                }, IoListMaps());

                Check(report.Inserted == 3 && app.Repo.Count() == 3,
                    $"F138: «Заменить» импортировал файл (вставлено {report.Inserted}, в таблице {app.Repo.Count()})");
                Check(report.MovedToDeleted == 2,
                    $"F138: отчёт — перенесено в IO_LIST_DEL: {report.MovedToDeleted} (ожидалось 2)");
                app.UseTable(Schema.DeletedTable);
                var arch = app.Repo.GetAll();
                Check(arch.Count == 2 && arch.Any(x => x.Tag == "OLD-1") && arch.Any(x => x.Tag == "OLD-2"),
                    "F138: старые строки сохранены в IO_LIST_DEL (а не потеряны)");
                Check(report.Summary.Contains(Schema.DeletedTable),
                    $"F138: итоговый отчёт сообщает о переносе ({report.Summary})");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F138: импорт «Добавить» с заменой документа — отсутствующие теги в архив.</summary>
        private static void ImportReplaceDocsChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_del2_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                IoPoint Doc(IoPoint p)
                {
                    p.Revision ??= new Revision();
                    p.Revision.FileName = "old.xlsx";
                    p.Revision.Sheet = "ALL";
                    return p;
                }
                app.Repo.Insert(Doc(MakePoint("KEEP-1", "AI-COM", "S1")));
                app.Repo.Insert(Doc(MakePoint("GONE-1", "DI", "S2")));
                WriteIoListFile(xlsx, "KEEP-1", "NEW-1");

                var options = new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = false
                };
                options.ReplacedDocuments = new List<(string FileName, string? Sheet)> { ("old.xlsx", "ALL") };
                var report = app.Import.Import(options, IoListMaps());

                Check(report.MovedToDeleted == 1 && report.MarkedForDeletion == 1,
                    $"F138: импорт с заменой документа — перенесено {report.MovedToDeleted}, помечено {report.MarkedForDeletion}");
                Check(app.Repo.GetByTag("GONE-1") == null && app.Repo.GetByTag("KEEP-1") != null,
                    "F138: отсутствующий тег ушёл из IO_LIST, выживший остался");
                app.UseTable(Schema.DeletedTable);
                var arch = app.Repo.GetAll();
                Check(arch.Count == 1 && arch[0].Tag == "GONE-1" &&
                      arch[0].Revision?.Description?.Contains("отсутствуют в последней версии файла") == true,
                    "F138: в архиве строка с причиной переноса (REV_Description)");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F138: интерфейс — режим импорта, гарантия таблицы, тексты, отчёт.</summary>
        private static void UiChecks138()
        {
            var summary = new ImportReport { RowsRead = 1, MovedToDeleted = 5 }.Summary;
            Check(summary.Contains(Schema.DeletedTable) && summary.Contains("5"),
                $"F138: итог импорта сообщает о переносе ({summary})");

            string targets = ReadRepoFile(@"IO_PJT\Services\ImportTargets.cs");
            Check(targets.Contains("Заменить (старое → IO_LIST_DEL)"),
                "F138: режим импорта назван «Заменить (старое → IO_LIST_DEL)»");

            string vm = ReadRepoFile(@"IO_PJT\ViewModels\ImportViewModel.cs");
            Check(vm.Contains("EnsureDeletedTable") && vm.Contains("ПЕРЕНЕСЕНЫ в"),
                "F138: окно импорта гарантирует таблицу и предупреждает о переносе");
            Check(vm.Contains("Schema.DeletedTable"),
                "F138: подтверждения режима «Заменить»/замены документов ссылаются на IO_LIST_DEL");

            string svc = ReadRepoFile(@"IO_PJT\Services\ImportService.cs");
            Check(svc.Contains("MoveAllToDeleted") && svc.Contains("перенесён в"),
                "F138: импорт переносит строки (замена документов и режим «Заменить»)");

            string repo = ReadRepoFile(@"IO_PJT\Services\IOListRepository.cs");
            Check(repo.Contains("INSERT INTO [{Schema.DeletedTable}] ({DataColList}, [{Schema.DeletedSourceIdColumn}], ") &&
                  repo.Contains("DELETE FROM [{TableName}] WHERE [ID] = ?"),
                "F138: перенос = копия всех колонок + DELETE в одной транзакции (F140: + SRC_ID/SRC_Table)");

            string iface = ReadRepoFile(@"IO_PJT\Services\Interfaces.cs");
            Check(iface.Contains("int MoveAllToDeleted();") &&
                  iface.Contains("List<string> MoveIdsToDeleted("),
                "F138: методы переноса объявлены в IIOListRepository");
        }
    }
}
