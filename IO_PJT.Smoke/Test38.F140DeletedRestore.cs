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
        // ===== 38. F140: архив IO_LIST_DEL — просмотр и восстановление строк =====

        /// <summary>F140: строки, перенесённые в IO_LIST_DEL (F138), можно вернуть в таблицу:
        /// архив получил служебную колонку SRC_Table (защита от восстановления «не в ту» таблицу),
        /// окно «Архив удалённых сигналов» ищет строки по фильтрам и переносит их обратно
        /// (INSERT + DELETE в одной транзакции, аудит Restore). Проверяется: миграция колонки,
        /// заполнение SRC_Table всеми путями переноса, фильтры/лимит, восстановление (ID, поля,
        /// аудит), конфликт тега, дубль тега в архиве, чужая таблица, занятый ID, экспорт и UI.</summary>
        private static void Test38_F140DeletedRestore()
        {
            Log("=== Тест 38: F140 — архив IO_LIST_DEL: просмотр и восстановление ===");
            SourceColumnChecks();
            RestoreBasicChecks();
            RestoreConflictChecks();
            RestoreIdChecks();
            ExportAndUiChecks();
        }

        /// <summary>F140: SRC_Table создаётся миграцией и заполняется всеми путями переноса.</summary>
        private static void SourceColumnChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                // архив «как в F138» — без служебной колонки: миграция должна её добавить
                var creator = new TableCreator(db);
                creator.ExecuteSql($"DROP TABLE [{Schema.DeletedTable}]");
                creator.ExecuteSql(Schema.CreateTable(Schema.DeletedTable));
                Check(!creator.GetColumns(Schema.DeletedTable)
                        .Contains(Schema.DeletedSourceColumn, StringComparer.OrdinalIgnoreCase),
                    "F140: старый архив F138 создан без SRC_Table");
                creator.EnsureDeletedTable();
                var migrated = creator.GetColumns(Schema.DeletedTable);
                Check(migrated.Contains(Schema.DeletedSourceColumn, StringComparer.OrdinalIgnoreCase) &&
                      migrated.Contains(Schema.DeletedSourceIdColumn, StringComparer.OrdinalIgnoreCase),
                    "F140: EnsureDeletedTable добавляет SRC_Table и SRC_ID (миграция архива F138)");

                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                app.Repo.Insert(MakePoint("SRC-1", "AI-COM", "S1"));
                app.Repo.Insert(MakePoint("SRC-2", "DI", "S2"));
                app.Repo.MoveIdsToDeleted(new[] { app.Repo.GetByTag("SRC-1")!.Id });
                app.Repo.MoveAllToDeleted(); // SRC-2 — режим «Заменить»

                app.UseTable(Schema.DeletedTable);
                var arch = app.Repo.GetDeleted();
                Check(arch.Count == 2, $"F140: в архиве 2 строки (факт {arch.Count})");
                Check(arch.All(x => x.SourceTable == Schema.DefaultTable),
                    $"F140: SRC_Table заполнен обоими путями переноса ({string.Join(", ", arch.Select(x => x.SourceTable))})");

                // третий путь — замена документа (F2.11)
                app.UseTable(Schema.DefaultTable);
                var doc = MakePoint("SRC-3", "DO", "S3");
                doc.Revision!.FileName = "old.xlsx";
                doc.Revision.Sheet = "SIS-EN";
                app.Repo.Insert(doc);
                app.Repo.MarkMissingTagsForDeletion(new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    new List<(string FileName, string? Sheet)> { ("old.xlsx", "SIS-EN") }, "new.xlsx", "SIS-EN");
                app.UseTable(Schema.DeletedTable);
                var row3 = app.Repo.GetDeleted().FirstOrDefault(x => x.Tag == "SRC-3");
                Check(row3 != null && row3.SourceTable == Schema.DefaultTable,
                    "F140: перенос при замене документа тоже пишет SRC_Table");
            }
            finally
            {
                DeleteDb(db);
            }
        }
        /// <summary>F140: фильтры архива, восстановление строки с сохранением ID/полей + аудит.</summary>
        private static void RestoreBasicChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                var p1 = MakePoint("REST-1", "AI-COM", "S1");
                p1.Revision!.FileName = "old.xlsx";
                p1.Revision.Sheet = " SIS-EN";
                FieldRegistry.SetValue(p1, "M_Address", 321);
                FieldRegistry.SetValue(p1, "M_BusBlock", "MB_OLD");
                var p2 = MakePoint("REST-2", "DI", "S2");
                p2.Revision!.FileName = "other.xlsx";
                p2.Revision.Sheet = "SIS-RU";
                long id1 = app.Repo.Insert(p1);
                app.Repo.Insert(p2);
                app.Repo.Insert(MakePoint("REST-3", "DO", "S3"));
                app.Repo.MoveAllToDeleted();

                app.UseTable(Schema.DeletedTable);
                var all = app.Repo.GetDeleted();
                Check(all.Count == 3 && app.Repo.CountDeleted() == 3,
                    $"F140: архив читается окном — строк {all.Count}/{app.Repo.CountDeleted()}");
                Check(all[0].Id > all[^1].Id, "F140: строки архива — новые первыми");
                var r1 = all.First(r => r.Tag == "REST-1");
                Check(r1.Document.Contains("old.xlsx") && r1.Document.Contains("SIS-EN"),
                    $"F140: документ строки архива ({r1.Document})");
                Check(r1.SourceTable == Schema.DefaultTable, $"F140: SRC_Table = {r1.SourceTable}");

                Check(app.Repo.GetDeleted(new DeletedFilter { Tag = "rest-1" }).Count == 1,
                    "F140: фильтр по Tag — без учёта регистра");
                Check(app.Repo.GetDeleted(new DeletedFilter { FileName = "OTHER" }).Count == 1,
                    "F140: фильтр по файлу-источнику");
                Check(app.Repo.GetDeleted(new DeletedFilter { Sheet = "SIS-RU" }).Count == 1,
                    "F140: фильтр по вкладке-источнику");
                Check(app.Repo.GetDeleted(new DeletedFilter { System = "РСУ" }).Count == 3,
                    "F140: фильтр по системе");
                Check(app.Repo.GetDeleted(new DeletedFilter
                        { From = DateTime.Today, To = DateTime.Today }).Count == 3,
                    "F140: период «сегодня» включает перенесённые строки");
                Check(app.Repo.GetDeleted(new DeletedFilter { From = DateTime.Today.AddDays(1) }).Count == 0,
                    "F140: период «с завтра» — пусто");
                Check(app.Repo.GetDeleted(new DeletedFilter { Limit = 2 }).Count == 2 &&
                      app.Repo.CountDeleted() == 3,
                    "F140: лимит показа (TOP 2) не влияет на общий счётчик");

                app.UseTable(Schema.DefaultTable);
                var res = app.Repo.RestoreIdsFromDeleted(new[] { r1.Id });
                Check(res.Restored == 1 && res.Skipped == 0, $"F140: восстановление — {res.Summary}");
                Check(res.Summary.Contains("восстановлено: 1") && res.Summary.Contains("пропущено: 0"),
                    $"F140: текст результата понятен ({res.Summary})");
                var back = app.Repo.GetByTag("REST-1");
                Check(back != null && back.Id == id1,
                    $"F140: исходный ID сохранён (было {id1}, стало {back?.Id})");
                Check(back != null && Fld(back, "M_Address") == "321" && Fld(back, "M_BusBlock") == "MB_OLD",
                    "F140: все поля строки восстановлены из архива");
                Check(back?.Revision?.FileName == "old.xlsx" && back?.Revision?.Sheet == " SIS-EN",
                    "F140: документ строки восстановлен как был (включая пробел вкладки)");
                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.CountDeleted() == 2, "F140: восстановленная строка ушла из архива");
                var hist = app.Audit.GetHistory("REST-1");
                Check(hist.Any(x => x.Action == AuditAction.Restore && x.FieldName == Schema.DeletedTable &&
                                    x.NewValue == Schema.DefaultTable),
                    "F140: аудит — Restore (IO_LIST_DEL → таблица)");
                Check(hist.Any(x => x.Action == AuditAction.Restore &&
                                    x.ChangeDescription.Contains("восстановлен из IO_LIST_DEL")),
                    "F140: текст аудита описывает восстановление");
            }
            finally
            {
                DeleteDb(db);
            }
        }
        /// <summary>F140: прямой SQL в тестовую БД (подготовка «грязных» состояний архива).</summary>
        private static void ExecSql(string db, string sql, params object[] args)
        {
            using var cn = new System.Data.OleDb.OleDbConnection(DbProbe.ConnStrWithTimeout(db));
            cn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(sql, cn);
            foreach (var a in args) cmd.Parameters.AddWithValue("?", a);
            cmd.ExecuteNonQuery();
        }

        /// <summary>F140: правила восстановления — существующий тег, дубль тега в архиве,
        /// строка другой таблицы, отсутствующая строка.</summary>
        private static void RestoreConflictChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                app.Repo.Insert(MakePoint("CONF-1", "AI-COM", "S1"));
                app.Repo.Insert(MakePoint("CONF-2", "DI", "S2"));
                app.Repo.MoveAllToDeleted();

                app.UseTable(Schema.DeletedTable);
                long id1 = app.Repo.GetAll().First(x => x.Tag == "CONF-1").Id;

                // (1) тег уже снова в таблице — строка остаётся в архиве (уникальный индекс Tag)
                app.UseTable(Schema.DefaultTable);
                app.Repo.Insert(MakePoint("CONF-1", "AI-COM", "S1"));
                var res1 = app.Repo.RestoreIdsFromDeleted(new[] { id1 });
                Check(res1.Restored == 0 && res1.SkippedExistingTag == 1,
                    $"F140: тег уже в таблице — пропуск ({res1.Summary})");
                Check(res1.Details.Any(d => d.Tag == "CONF-1" && d.Reason.Contains("уже есть")),
                    "F140: причина пропуска указана (тег уже есть)");
                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.CountDeleted() == 2, "F140: конфликтная строка осталась в архиве");

                // (2) дубль тега в архиве (F138 не запрещает): восстанавливается только первая
                ExecSql(db, $"INSERT INTO [{Schema.DeletedTable}] ([Tag],[System],[{Schema.DeletedSourceColumn}]) " +
                            $"SELECT [Tag],[System],[{Schema.DeletedSourceColumn}] FROM [{Schema.DeletedTable}] " +
                            "WHERE [Tag] = ?", "CONF-2");
                Check(app.Repo.CountDeleted(new DeletedFilter { Tag = "CONF-2" }) == 2,
                    "F140: в архиве две строки с одним тегом (повторный перенос)");
                var dupIds = app.Repo.GetDeleted(new DeletedFilter { Tag = "CONF-2", Limit = 0 })
                    .Select(r => r.Id).ToList();
                app.UseTable(Schema.DefaultTable);
                var res2 = app.Repo.RestoreIdsFromDeleted(dupIds);
                Check(res2.Restored == 1 && res2.SkippedExistingTag == 1,
                    $"F140: дубль тега в архиве — восстановлена одна строка ({res2.Summary})");
                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.CountDeleted(new DeletedFilter { Tag = "CONF-2" }) == 1,
                    "F140: вторая копия тега осталась в архиве");

                // (3) строка другой таблицы — не восстанавливается в текущую
                new TableCreator(db).CreateDataTable("IO_LIST_B");
                app.UseTable("IO_LIST_B");
                app.Repo.Insert(MakePoint("FOREIGN-1", "AI-COM", "S1"));
                app.Repo.MoveAllToDeleted(); // SRC_Table = IO_LIST_B
                app.UseTable(Schema.DeletedTable);
                long idF = app.Repo.GetAll().First(x => x.Tag == "FOREIGN-1").Id;
                app.UseTable(Schema.DefaultTable);
                var res3 = app.Repo.RestoreIdsFromDeleted(new[] { idF });
                Check(res3.Restored == 0 && res3.SkippedForeignTable == 1,
                    $"F140: строка другой таблицы пропущена ({res3.Summary})");
                Check(res3.Details.Any(d => d.Reason.Contains("IO_LIST_B")),
                    "F140: причина — имя таблицы-источника");
                Check(app.Repo.GetByTag("FOREIGN-1") == null,
                    "F140: строка чужой таблицы не попала в IO_LIST");

                // (4) строки уже нет в архиве
                var res4 = app.Repo.RestoreIdsFromDeleted(new[] { 424242L });
                Check(res4.Restored == 0 && res4.SkippedMissing == 1,
                    $"F140: отсутствующая строка архива — пропуск ({res4.Summary})");
            }
            finally
            {
                DeleteDb(db);
            }
        }
        /// <summary>F140: занятый ID — строка восстанавливается с новым ID (данные не теряются).</summary>
        private static void RestoreIdChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                long busyId = app.Repo.Insert(MakePoint("BUSY-BASE", "AI-COM", "S1"));

                // вторая таблица: её строка получает тот же ID (обе созданы с нуля) и уезжает в архив
                new TableCreator(db).CreateDataTable("IO_LIST_C");
                app.UseTable("IO_LIST_C");
                long cId = app.Repo.Insert(MakePoint("ID-BUSY", "AI-COM", "S9"));
                Check(cId == busyId, $"F140: предпосылка теста — одинаковый ID в двух таблицах ({cId}/{busyId})");
                app.Repo.MoveIdsToDeleted(new[] { cId });
                // старая запись F138 (без SRC_Table) — считается строкой текущей таблицы
                ExecSql(db, $"UPDATE [{Schema.DeletedTable}] SET [{Schema.DeletedSourceColumn}] = NULL " +
                            "WHERE [Tag] = ?", "ID-BUSY");

                app.UseTable(Schema.DefaultTable);
                Check(app.Repo.CountDeleted() == 1, "F140: в архиве строка с занятым исходным ID");
                long archId = app.Repo.GetDeleted(new DeletedFilter { Tag = "ID-BUSY", Limit = 0 })
                    .First().Id; // ID строки архива (собственный счётчик), а не исходный
                var res = app.Repo.RestoreIdsFromDeleted(new[] { archId });
                Check(res.Restored == 1 && res.IdRegenerated == 1,
                    $"F140: занятый ID — строка восстановлена с новым ID ({res.Summary})");
                var busy = app.Repo.GetByTag("ID-BUSY");
                Check(busy != null && busy.Id != cId,
                    $"F140: новый ID выдан ({cId} → {busy?.Id})");
                Check(app.Repo.GetByTag("BUSY-BASE")?.Id == busyId,
                    "F140: существующая строка с этим ID не перезаписана");
                Check(app.Repo.CountDeleted() == 0, "F140: архив пуст после восстановления");
            }
            finally
            {
                DeleteDb(db);
            }
        }
        /// <summary>F140: выгрузка архива в Excel и наличие элементов интерфейса/документации.</summary>
        private static void ExportAndUiChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"io_del_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                var p = MakePoint("EXP-1", "AI-COM", "S1");
                p.Revision!.FileName = "old.xlsx";
                p.Revision.Sheet = "SIS-EN";
                p.Revision.Description = "Удаляются, отсутствуют в последней версии файла new.xlsx";
                FieldRegistry.SetValue(p, "M_Address", 777);
                app.Repo.Insert(p);
                app.Repo.MoveAllToDeleted();

                var rows = app.Repo.GetDeleted(new DeletedFilter { Limit = 0 });
                Check(rows.Count == 1, $"F140: строка архива для выгрузки (факт {rows.Count})");
                app.Exporter.ExportDeleted(rows, Schema.DefaultTable, xlsx);
                Check(File.Exists(xlsx), "F140: выгрузка архива создаёт .xlsx");
                using (var wb = new ClosedXML.Excel.XLWorkbook(xlsx))
                {
                    var ws = wb.Worksheet("IO_LIST_DEL");
                    Check(ws.Cell(4, 1).GetString() == "ID в архиве" && ws.Cell(4, 2).GetString() == "Tag",
                        "F140: в выгрузке — заголовки архива");
                    Check(ws.Cell(5, 2).GetString() == "EXP-1", "F140: в выгрузке есть строка архива (Tag)");
                    Check(ws.Cell(5, 8).GetString().Contains("отсутствуют в последней версии"),
                        "F140: в выгрузке указана причина переноса");
                    Check(ws.Cell(5, 10).GetString() == Schema.DefaultTable &&
                          ws.Cell(5, 11).GetString() == Schema.DefaultTable,
                        "F140: в выгрузке — таблица-источник и таблица восстановления");
                }

                // ——— интерфейс и связка слоёв ———
                string main = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml");
                Check(main.Contains("Архив удалённых сигналов (IO_LIST_DEL)") &&
                      main.Contains("DeletedArchiveCommand") && main.Contains("🗄 Архив IO_LIST_DEL"),
                    "F140: пункт меню и кнопка «Архив IO_LIST_DEL» в главном окне");
                string mainCs = ReadRepoFile(@"IO_PJT\Views\MainWindow.xaml.cs");
                Check(mainCs.Contains("ShowDeletedArchive") && mainCs.Contains("vm.Restored"),
                    "F140: главное окно открывает архив и обновляется после восстановления");
                string win = ReadRepoFile(@"IO_PJT\Views\DeletedArchiveWindow.xaml");
                Check(win.Contains("Восстановить выбранные") && win.Contains("Восстановить все по фильтру") &&
                      win.Contains("Выгрузить в Excel"),
                    "F140: в окне архива — команды восстановления и выгрузки");
                string vm = ReadRepoFile(@"IO_PJT\ViewModels\DeletedArchiveViewModel.cs");
                Check(vm.Contains("RestoreIdsFromDeleted") && vm.Contains("SetSelectedRows") &&
                      vm.Contains("DetailsText"),
                    "F140: VM архива восстанавливает строки и показывает пропуски");
                string repo = ReadRepoFile(@"IO_PJT\Services\IOListRepository.cs");
                Check(repo.Contains("RestoreIdsFromDeleted") && repo.Contains("DeletedSourceColumn") &&
                      repo.Contains("GetDeleted"),
                    "F140: репозиторий — просмотр и восстановление архива");
                string schema = ReadRepoFile(@"IO_PJT\Data\Schema.cs");
                Check(schema.Contains("DeletedSourceColumn") && schema.Contains("SRC_Table"),
                    "F140: в схеме — колонка SRC_Table (таблица-источник)");
                string audit = ReadRepoFile(@"IO_PJT\Models\AuditRecord.cs");
                Check(audit.Contains("Restore") && audit.Contains("RestoreCount"),
                    "F140: в аудите — действие Restore и счётчик отчёта");
                Check(ReadRepoFile(@"IO_PJT\Views\ReportWindow.xaml").Contains("RestoreCount"),
                    "F140: в отчёте истории — колонка Restore");
                Check(ReadRepoFile(@"IO_PJT\Services\ExcelExportService.cs").Contains("ExportDeleted"),
                    "F140: выгрузка архива в Excel реализована");
                string mainVm = ReadRepoFile(@"IO_PJT\ViewModels\MainViewModel.cs");
                Check(mainVm.Contains("DeletedArchiveCommand") && mainVm.Contains("OpenDeletedArchiveWindow"),
                    "F140: главная VM открывает окно архива");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }
    }
}
