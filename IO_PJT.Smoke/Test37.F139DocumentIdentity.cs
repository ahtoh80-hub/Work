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
        // ===== 37. F139: идентичность документа «файл + вкладка» (пробелы/регистр не важны) =====

        /// <summary>F139: на реальной БД имя вкладки хранилось как « SIS-EN» (ведущий пробел), а замена
        /// документа искала по точному равенству — SQL давал 0 строк, теги не помечались и не уходили
        /// в IO_LIST_DEL («тихий ноль»). Проверяется: DocumentRef (нормализация/сравнение), GetDocuments
        /// (дедупликация), MarkMissingTagsForDeletion (матчинг в памяти, счётчики), импорт с заменой
        /// документа (перенос + перелиновка), W009 при нулевом совпадении, идемпотентность.</summary>
        private static void Test37_F139DocumentIdentity()
        {
            Log("=== Тест 37: F139 — идентичность документа «файл + вкладка» ===");
            DocumentRefChecks();
            GetDocumentsChecks();
            MarkMissingWhitespaceChecks();
            ImportWhitespaceChecks();
            W009Checks();
            UiChecks139();
        }

        /// <summary>F139: нормализация и сравнение документа (без БД).</summary>
        private static void DocumentRefChecks()
        {
            Check(DocumentRef.Same("old.xlsx", " SIS-EN", "old.xlsx", "SIS-EN"),
                "F139: вкладка с ведущим пробелом = вкладка без пробела");
            Check(DocumentRef.Same(" old.xlsx ", "SIS-EN", "OLD.XLSX", " sis-en"),
                "F139: пробелы по краям файла и регистр не важны");
            Check(DocumentRef.Same("old.xlsx", null, "old.xlsx", "   "),
                "F139: пустая/пробельная вкладка = «без вкладки»");
            Check(!DocumentRef.Same("old.xlsx", "SIS-EN", "old.xlsx", "SIS-RU"),
                "F139: разные вкладки — разные документы");
            Check(!DocumentRef.Same("IO LIST.xlsx", "S", "IOLIST.xlsx", "S"),
                "F139: внутренние пробелы значимы (это разные файлы)");
            Check(DocumentRef.File(null) == "" && DocumentRef.Sheet(null) == null &&
                  DocumentRef.Sheet("\u00A0 ") == null,
                "F139: null и NBSP-вкладка нормализуются в «без вкладки»");
            Check(DocumentRef.Key(" A.xlsx ", " s ") == DocumentRef.Key("a.xlsx", "S"),
                "F139: ключ документа одинаков для нормализованных значений");
            Check(DocumentRef.Describe("a.xlsx", null).Contains("без вкладки") &&
                  DocumentRef.Describe("a.xlsx", " S ").Contains("«S»"),
                $"F139: текст документа для журнала ({DocumentRef.Describe("a.xlsx", " S ")})");
        }

        /// <summary>F139: GetDocuments нормализует и дедуплицирует пары «файл + вкладка».</summary>
        private static void GetDocumentsChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                IoPoint Doc(string tag, string file, string? sheet)
                {
                    var p = MakePoint(tag, "AI-COM", "S1");
                    p.Revision!.FileName = file;
                    p.Revision.Sheet = sheet;
                    return p;
                }
                app.Repo.Insert(Doc("T-1", "old.xlsx", " SIS-EN"));
                app.Repo.Insert(Doc("T-2", "old.xlsx", "SIS-EN"));
                app.Repo.Insert(Doc("T-3", "old.xlsx", "SIS-EN "));
                app.Repo.Insert(Doc("T-4", "other.xlsx", null));

                var docs = app.Repo.GetDocuments();
                Check(docs.Count == 2,
                    $"F139: « SIS-EN» и «SIS-EN» — один документ в списке (пар: {docs.Count})");
                Check(docs.Count(d => DocumentRef.Same(d.FileName, d.Sheet, "old.xlsx", "SIS-EN")) == 1,
                    "F139: документ old.xlsx :: SIS-EN присутствует один раз");
                Check(docs.Any(d => d.FileName == "other.xlsx" && d.Sheet == null),
                    "F139: документ без вкладки остался отдельной записью");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F139: замена документа находит строки БД с «грязной» вкладкой (реальный баг) и
        /// корректно перелиновывает выжившие; счётчики Scanned/Relined заполняются.</summary>
        private static void MarkMissingWhitespaceChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                IoPoint Doc(string tag, string? sheet)
                {
                    var p = MakePoint(tag, "AI-COM", "S1");
                    p.Revision!.FileName = "old.xlsx";
                    p.Revision.Sheet = sheet;
                    return p;
                }
                app.Repo.Insert(Doc("GONE-1", " SIS-EN"));   // в БД — с ведущим пробелом (реальная БД)
                app.Repo.Insert(Doc("KEEP-1", " SIS-EN"));
                app.Repo.Insert(Doc("ELSE-1", "SIS-RU"));    // другой документ — не трогается

                var tagsInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KEEP-1" };
                var docs = new List<(string FileName, string? Sheet)> { ("old.xlsx", "SIS-EN") }; // как из файла
                var res = app.Repo.MarkMissingTagsForDeletion(tagsInFile, docs, "new.xlsx", "SIS-EN");

                Check(res.Scanned == 2,
                    $"F139: строки документа найдены несмотря на пробел в вкладке БД (сверено {res.Scanned})");
                Check(res.Moved == 1 && res.Tags.Contains("GONE-1"),
                    $"F139: отсутствующий тег перенесён в IO_LIST_DEL ({string.Join(", ", res.Tags)})");
                Check(res.Relined == 1, $"F139: выживший тег перелинован (перелиновано {res.Relined})");
                Check(app.Repo.GetByTag("GONE-1") == null && app.Repo.GetByTag("KEEP-1") != null,
                    "F139: перенесённый тег ушёл из IO_LIST, выживший остался");
                Check(app.Repo.GetByTag("ELSE-1")!.Revision!.Sheet == "SIS-RU",
                    "F139: строки другого документа не затронуты");
                var keep = app.Repo.GetByTag("KEEP-1")!;
                Check(keep.Revision!.FileName == "new.xlsx" && keep.Revision.Sheet == "SIS-EN",
                    $"F139: перелиновка на новый документ без пробела ({keep.Revision.FileName} :: {keep.Revision.Sheet})");

                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.GetAll().Any(x => x.Tag == "GONE-1"),
                    "F139: копия строки сохранена в IO_LIST_DEL");
                app.UseTable(Schema.DefaultTable);

                // документы в списке заменяемых заданы с пробелами — результат тот же
                var res2 = app.Repo.MarkMissingTagsForDeletion(tagsInFile,
                    new List<(string FileName, string? Sheet)> { (" old.xlsx ", "  SIS-EN  ") },
                    "new.xlsx", " SIS-EN ");
                Check(res2.Scanned == 0,
                    $"F139: после замены документ записи уже новый — заменяемых строк нет (сверено {res2.Scanned})");
                Check(res2.Moved == 0 && res2.Relined == 0,
                    "F139: повторная замена ничего не переносит и не перелиновывает (идемпотентно)");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F139: импорт файла «Добавить» с заменой документа, вкладка в БД с пробелом.</summary>
        private static void ImportWhitespaceChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f139_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                IoPoint Doc(string tag)
                {
                    var p = MakePoint(tag, "AI-COM", "S1");
                    p.Revision!.FileName = "old.xlsx";
                    p.Revision.Sheet = " SIS-EN"; // F139: как в реальной БД (ведущий пробел)
                    return p;
                }
                app.Repo.Insert(Doc("KEEP-1"));
                app.Repo.Insert(Doc("GONE-1"));
                app.Repo.Insert(Doc("GONE-2"));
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
                options.ReplacedDocuments = new List<(string FileName, string? Sheet)>
                    { ("old.xlsx", " SIS-EN") }; // как вернул диалог/файл — с пробелом
                var report = app.Import.Import(options, IoListMaps());

                // KEEP-1 к моменту замены уже перелинован upsert'ом на новый файл — сверяются
                // только отсутствующие теги прежнего документа (2 строки GONE-1/GONE-2)
                Check(report.ReplaceScanned == 2,
                    $"F139: отчёт — сверено с документом строк: {report.ReplaceScanned}");
                Check(report.Relined == 0,
                    $"F139: перелиновывать нечего — выживший тег уже на новом документе ({report.Relined})");
                Check(report.MarkedForDeletion == 2 && report.MovedToDeleted == 2,
                    $"F139: импорт перенёс 2 отсутствующих тега (помечено {report.MarkedForDeletion}, перенесено {report.MovedToDeleted})");
                Check(!report.Validation.Items.Any(v => v.Code == ErrCode.W009_ReplaceDocumentNotFound),
                    "F139: W009 не выдаётся, когда документ найден");
                Check(app.Repo.GetByTag("GONE-1") == null && app.Repo.GetByTag("GONE-2") == null,
                    "F139: отсутствующие теги ушли из IO_LIST");
                var keep = app.Repo.GetByTag("KEEP-1")!;
                Check(keep.Revision!.FileName == Path.GetFileName(xlsx),
                    $"F139: выживший тег перелинован на новый файл ({keep.Revision.FileName})");
                Check(report.Summary.Contains("сверено с документами"),
                    $"F139: итог импорта содержит счётчик сверки ({report.Summary})");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F139: W009 — документы выбраны, а в таблице не нашлось ни одной строки.</summary>
        private static void W009Checks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f139w_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                app.Repo.Insert(MakePoint("OLD-1", "AI-COM", "S1")); // документ smoke.xlsx :: ALL
                WriteIoListFile(xlsx, "NEW-1", "NEW-2");

                var options = new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = false
                };
                // документ, которого в таблице нет (опечатка в имени файла)
                options.ReplacedDocuments = new List<(string FileName, string? Sheet)> { ("nope.xlsx", "ALL") };
                var report = app.Import.Import(options, IoListMaps());

                Check(report.ReplaceScanned == 0,
                    $"F139: сверено 0 строк при несуществующем документе ({report.ReplaceScanned})");
                var w009 = report.Validation.Items.FirstOrDefault(v => v.Code == ErrCode.W009_ReplaceDocumentNotFound);
                Check(w009 != null && w009.IsWarning,
                    "F139: выдано предупреждение W009 (замена не нашла документ)");
                Check(w009?.Message.Contains("не нашла ни одной строки") == true,
                    $"F139: текст W009 понятен пользователю («{w009?.Message}»)");
                Check(report.Inserted == 2 && app.Repo.Count() == 3,
                    $"F139: импорт при W009 не блокируется (вставлено {report.Inserted}, в таблице {app.Repo.Count()})");
                Check(report.MovedToDeleted == 0 && app.Repo.GetByTag("OLD-1") != null,
                    "F139: при W009 ничего не переносится (данные не теряются)");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F139: код, отчёт и журнал содержат диагностику замены документов.</summary>
        private static void UiChecks139()
        {
            Check((int)ErrCode.W009_ReplaceDocumentNotFound == 109,
                "F139: код W009_ReplaceDocumentNotFound = 109");
            Check(new ImportReport { RowsRead = 1, ReplaceScanned = 7, Relined = 3 }.Summary
                    .Contains("сверено с документами: 7; перелиновано: 3"),
                "F139: итог импорта печатает сверено/перелиновано");

            string repo = ReadRepoFile(@"IO_PJT\Services\IOListRepository.cs");
            Check(repo.Contains("DocumentRef.Key(ownFile, ownSheet)") && !repo.Contains("WHERE {where}"),
                "F139: замена документов отбирает строки в памяти через DocumentRef");
            Check(repo.Contains("result.Scanned++") && repo.Contains("result.Relined++"),
                "F139: репозиторий считает сверенные и перелинованные строки");

            string svc = ReadRepoFile(@"IO_PJT\Services\ImportService.cs");
            Check(svc.Contains("W009_ReplaceDocumentNotFound") && svc.Contains("replaced.Summary"),
                "F139: импорт пишет W009 и сводку замены в журнал");
            Check(svc.Contains("DocumentRef.Same"), "F139: импорт сравнивает документы через DocumentRef");

            string doc = ReadRepoFile(@"IO_PJT\Services\DocumentRef.cs");
            Check(doc.Contains("public static bool Same") && doc.Contains("Trim()"),
                "F139: DocumentRef — единая точка нормализации документа");
        }
    }
}
