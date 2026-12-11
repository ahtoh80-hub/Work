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
        // ===== 39. F141: поля, участвующие в аудите импорта («Поля аудита…») =====

        /// <summary>F141: «Импорт с аудитом» получил выбор полей (окно «Поля аудита…»). Данные в
        /// таблицу пишутся полностью всегда — набор ограничивает только записи истории
        /// IO_LIST_Audit; служебные события (критичные ошибки, MarkedDelete, Restore, задвоение,
        /// «(все записи)») фильтром не отключаются. Выбор хранится в базе (APP_SETTINGS) и
        /// перечитывается при открытии окна импорта/смене профиля (IO_LIST ↔ MODBUS_MAP).
        /// Проверяется: модель набора (разбор/сериализация), таблица настроек и миграция,
        /// фильтр репозитория, полный импорт IO_LIST (данные ≠ история), импорт карты MODBUS_MAP,
        /// восстановление фильтра и элементы интерфейса/документации.</summary>
        private static void Test39_F141AuditFields()
        {
            Log("=== Тест 39: F141 — поля, участвующие в аудите импорта ===");
            FieldSetChecks();
            SettingsStorageChecks();
            RepositoryFilterChecks();
            ImportFilterChecks();
            GeneratedFieldsChecks();
            ModbusFilterChecks();
            UiAndDocChecks39();
        }

        /// <summary>F141: модель набора полей — умолчания, разбор/сериализация, служебные поля.</summary>
        private static void FieldSetChecks()
        {
            var known = new[] { "Tag", "Title", "Eng_Unit", "SignalType" };

            var all = AuditFieldSet.All(known);
            Check(all.IsAllSelected && all.SelectedCount == 4 && all.ExcludedCount == 0,
                $"F141: по умолчанию в аудите все поля профиля ({all.Summary})");
            Check(all.IsAudited("Title") && all.IsAudited("SignalType") && all.IsAudited("CriticalError"),
                "F141: при полном наборе аудируются и поля данных, и служебные записи");

            var onlyTitle = new AuditFieldSet(known, new[] { "Title" });
            Check(onlyTitle.IsAudited("Title") && onlyTitle.IsAudited("title"),
                "F141: отмеченное поле аудируется (регистр не важен)");
            Check(!onlyTitle.IsAudited("Eng_Unit") && !onlyTitle.IsAudited("SignalType"),
                "F141: неотмеченные поля не аудируются");
            Check(onlyTitle.IsAudited("REV_Description") && onlyTitle.IsAudited("(все записи)"),
                "F141: поля вне профиля (служебные события) аудируются всегда");
            Check(onlyTitle.ExcludedCount == 3 && onlyTitle.Summary.Contains("1 из 4"),
                $"F141: подпись набора понятна ({onlyTitle.Summary})");
            Check(onlyTitle.ExcludedList().Contains("Eng_Unit"),
                $"F141: перечень исключённых полей для журнала ({onlyTitle.ExcludedList()})");

            string raw = onlyTitle.Serialize();
            Check(raw == AuditFieldSet.SerializationPrefix + "Title",
                $"F141: сериализация набора в настройку ({raw})");
            var back = AuditFieldSet.Parse(raw, known);
            Check(back != null && back.SelectedCount == 1 && back.IsAudited("Title") &&
                  !back.IsAudited("Eng_Unit"),
                "F141: разбор сохранённого набора восстанавливает выбор");

            Check(AuditFieldSet.Parse(null, known) == null && AuditFieldSet.Parse("", known) == null,
                "F141: нет настройки → null (аудит по всем полям)");
            var none = AuditFieldSet.Parse(AuditFieldSet.SerializationPrefix, known);
            Check(none != null && none.IsNoneSelected && none.SelectedCount == 0,
                "F141: сняты все галочки — пустой набор отличается от отсутствия настройки");
            Check(none != null && none.IsAudited("MarkedDelete"),
                "F141: при пустом наборе служебные события аудируются");

            var migrated = AuditFieldSet.Parse(
                AuditFieldSet.SerializationPrefix + "Tag;RemovedColumn", known);
            Check(migrated != null && migrated.SelectedCount == 1 && migrated.IsAudited("Tag") &&
                  !migrated.Selected.Any(c => c.Equals("RemovedColumn", StringComparison.OrdinalIgnoreCase)),
                "F141: колонки, исчезнувшие из профиля, отбрасываются при разборе");

            Check(AuditFieldSet.Parse("мусор", known) == null,
                "F141: неизвестный формат настройки игнорируется (аудит по всем полям)");
        }

        /// <summary>F141: таблица настроек APP_SETTINGS — создание, миграция старой базы, CRUD.</summary>
        private static void SettingsStorageChecks()
        {
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                Check(creator.TableExists(Schema.AppSettingsTable),
                    "F141: APP_SETTINGS создаётся вместе со служебными таблицами");

                var settings = new AppSettingsService(db);
                Check(settings.Get("НетНастройки") == null,
                    "F141: отсутствующая настройка читается как null");
                settings.Set("Test", "значение");
                Check(settings.Get("Test") == "значение", "F141: настройка записана и прочитана");
                settings.Set("Test", "новое");
                Check(settings.Get("Test") == "новое", "F141: повторная запись — upsert по имени");
                settings.Set("Test", null);
                Check(settings.Get("Test") == null,
                    "F141: пустое значение сохраняется (отличается от отсутствия строки)");
                settings.Remove("Test");
                Check(settings.Get("Test") == null, "F141: настройка удаляется");

                Check(AppSettingsService.AuditFieldsKey("IO_LIST") == "AuditFields:IO_LIST" &&
                      AppSettingsService.AuditFieldsKey("MODBUS_MAP") == "AuditFields:MODBUS_MAP",
                    "F141: ключи настройки полей — по профилю импорта");

                // миграция: база, созданная до F141, таблицы настроек не имеет
                creator.ExecuteSql($"DROP TABLE [{Schema.AppSettingsTable}]");
                Check(!creator.TableExists(Schema.AppSettingsTable),
                    "F141: предпосылка — старая база без APP_SETTINGS");
                new TableCreator(db).EnsureServiceTables();
                Check(new TableCreator(db).TableExists(Schema.AppSettingsTable),
                    "F141: EnsureServiceTables создаёт APP_SETTINGS в старой базе (миграция)");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F141: фильтр истории в репозитории — данные пишутся, история ограничена;
        /// служебные записи («(все записи)») остаются.</summary>
        private static void RepositoryFilterChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                var p = MakePoint("F141-REPO", "AI-COM", "S1");
                FieldRegistry.SetValue(p, "Title", "Старое имя");
                FieldRegistry.SetValue(p, "Eng_Unit", "кг");
                app.Repo.Insert(p);

                var known = new[] { "Title", "Eng_Unit", "SignalType" };
                app.Repo.AuditFields = new AuditFieldSet(known, new[] { "Title" });

                var row = app.Repo.GetByTag("F141-REPO")!;
                FieldRegistry.SetValue(row, "Title", "Новое имя");
                FieldRegistry.SetValue(row, "Eng_Unit", "т");
                int changed = app.Repo.Update(row);
                Check(changed == 2, $"F141: изменены два поля (факт {changed})");

                var hist = app.Audit.GetHistory("F141-REPO");
                Check(hist.Any(h => h.Action == AuditAction.Update && h.FieldName == "Title"),
                    "F141: отмеченное поле записано в историю");
                Check(!hist.Any(h => h.Action == AuditAction.Update && h.FieldName == "Eng_Unit"),
                    "F141: неотмеченное поле в историю не попало");
                Check(Fld(app.Repo.GetByTag("F141-REPO")!, "Eng_Unit") == "т",
                    "F141: неотмеченное поле всё равно записано в таблицу");

                // пустой набор: данные пишутся, история по полям — нет; служебная запись остаётся
                app.Repo.AuditFields = AuditFieldSet.None(known);
                var row2 = app.Repo.GetByTag("F141-REPO")!;
                FieldRegistry.SetValue(row2, "Title", "Третье имя");
                app.Repo.Update(row2);
                Check(!app.Audit.GetHistory("F141-REPO").Any(h =>
                        h.Action == AuditAction.Update && h.FieldName == "Title" &&
                        h.NewValue == "Третье имя"),
                    "F141: при пустом наборе история по полям не пишется");
                Check(Fld(app.Repo.GetByTag("F141-REPO")!, "Title") == "Третье имя",
                    "F141: при пустом наборе данные обновляются");

                int before = app.Audit.GetHistory().Count(h => h.FieldName == "(все записи)");
                app.Repo.MoveAllToDeleted();
                int after = app.Audit.GetHistory().Count(h => h.FieldName == "(все записи)");
                Check(after > before,
                    $"F141: служебная запись «(все записи)» пишется при пустом наборе ({before} → {after})");

                app.Repo.AuditFields = null;
                Check(app.Repo.AuditFields == null && app.Audit.Fields == null,
                    "F141: фильтр снимается (null — все поля)");
            }
            finally
            {
                DeleteDb(db);
            }
        }

        /// <summary>F141: минимальный лист IO_LIST для проверки фильтра (Tag + System + Title + Eng_Unit).</summary>
        private static void WriteAuditListFile(string path, string tag, string title, string unit)
        {
            using var wb = new ClosedXML.Excel.XLWorkbook();
            var ws = wb.Worksheets.Add("ALL");
            ws.Cell(1, 1).Value = "Tag";
            ws.Cell(1, 2).Value = "System";
            ws.Cell(1, 3).Value = "Title";
            ws.Cell(1, 4).Value = "Eng_Unit";
            ws.Cell(2, 1).Value = tag;
            ws.Cell(2, 2).Value = "РСУ";
            ws.Cell(2, 3).Value = title;
            ws.Cell(2, 4).Value = unit;
            wb.SaveAs(path);
        }

        /// <summary>F141: маппинг Tag + System + Title + Eng_Unit.</summary>
        private static List<ColumnMap> AuditListMaps() => new()
        {
            new ColumnMap { ExcelColumn = "Tag", AccessColumn = "Tag" },
            new ColumnMap { ExcelColumn = "System", AccessColumn = "System" },
            new ColumnMap { ExcelColumn = "Title", AccessColumn = "Title" },
            new ColumnMap { ExcelColumn = "Eng_Unit", AccessColumn = "Eng_Unit" }
        };

        /// <summary>F141: полный импорт IO_LIST с фильтром аудита: значения обновляются полностью,
        /// история — только по отмеченным полям; служебные записи (MarkedDelete, перенос документа)
        /// пишутся при любом наборе; фильтр восстанавливается после импорта; выбор хранится в базе.</summary>
        private static void ImportFilterChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f141_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);

                var p = MakePoint("F141-IMP", "AI-COM", "S1");
                FieldRegistry.SetValue(p, "Title", "Старое имя");
                FieldRegistry.SetValue(p, "Eng_Unit", "кг");
                app.Repo.Insert(p);
                var gone = MakePoint("F141-GONE", "DI", "S2");
                FieldRegistry.SetValue(gone, "Title", "Удаляемый");
                app.Repo.Insert(gone);

                WriteAuditListFile(xlsx, "F141-IMP", "Новое имя", "т");
                var known = new[] { "Tag", "System", "Title", "Eng_Unit", "Code", "REV_FileName", "REV_Sheet" };
                var onlyTitle = new AuditFieldSet(known, new[] { "Title" });

                var options = new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = true,
                    AuditFields = onlyTitle
                };
                var report = app.Import.Import(options, AuditListMaps());
                var after = app.Repo.GetByTag("F141-IMP");
                Check(report.Updated == 1 && after != null,
                    $"F141: импорт обновил строку (обновлено {report.Updated})");
                Check(after != null && Fld(after, "Title") == "Новое имя" && Fld(after, "Eng_Unit") == "т",
                    "F141: импорт записал ВСЕ значения, включая неотмеченное поле");

                var hist = app.Audit.GetHistory("F141-IMP");
                Check(hist.Any(h => h.Action == AuditAction.Update && h.FieldName == "Title" &&
                                    h.NewValue == "Новое имя"),
                    "F141: история содержит отмеченное поле Title");
                Check(!hist.Any(h => h.Action == AuditAction.Update && h.FieldName == "Eng_Unit"),
                    "F141: история не содержит неотмеченное поле Eng_Unit (UPDATE)");
                Check(!hist.Any(h => h.Action == AuditAction.Update && h.FieldName == "Code"),
                    "F141: история не содержит неотмеченное поле Code (UPDATE)");
                Check(app.Repo.AuditFields == null && app.Audit.Fields == null,
                    "F141: фильтр восстановлен после импорта (следующие операции — по всем полям)");

                // пустой набор: история только по служебным событиям (замена документа → MarkedDelete)
                var none = AuditFieldSet.None(known);
                WriteAuditListFile(xlsx, "F141-IMP", "Третье имя", "кг");
                var options2 = new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = true,
                    AuditFields = none
                };
                options2.ReplacedDocuments = new List<(string FileName, string? Sheet)>
                    { ("smoke.xlsx", "ALL") };
                var report2 = app.Import.Import(options2, AuditListMaps());
                Check(report2.MarkedForDeletion == 1 && app.Repo.GetByTag("F141-GONE") == null,
                    $"F141: отсутствующий тег перенесён в архив (помечено {report2.MarkedForDeletion})");
                Check(!app.Audit.GetHistory("F141-IMP").Any(h =>
                        h.Action == AuditAction.Update && h.FieldName == "Title" &&
                        h.NewValue == "Третье имя"),
                    "F141: при пустом наборе изменение Title в историю не попало");
                Check(Fld(app.Repo.GetByTag("F141-IMP")!, "Title") == "Третье имя",
                    "F141: при пустом наборе значения всё равно записаны");
                Check(app.Audit.GetHistory("F141-GONE").Any(h => h.Action == AuditAction.MarkedDelete),
                    "F141: служебная запись MarkedDelete пишется при пустом наборе");

                // выбор хранится в базе (APP_SETTINGS) и перечитывается для профиля IO_LIST
                string key = AppSettingsService.AuditFieldsKey(ImportTargets.IoList.DisplayName);
                app.AppSettings.Set(key, onlyTitle.Serialize());
                var loaded = AuditFieldSet.Parse(app.AppSettings.Get(key), ImportTargets.IoList.Columns);
                Check(loaded != null && loaded.IsAudited("Title") && !loaded.IsAudited("Eng_Unit"),
                    "F141: набор полей сохранён в базе и прочитан для профиля IO_LIST");
                Check(loaded != null && loaded.KnownCount == ImportTargets.IoList.Columns.Count,
                    $"F141: набор строится по колонкам профиля ({loaded?.KnownCount} полей)");
                app.AppSettings.Remove(key);
                Check(AuditFieldSet.Parse(app.AppSettings.Get(key), ImportTargets.IoList.Columns) == null,
                    "F141: удаление настройки возвращает аудит по всем полям");

                // аудит выключен галочкой — фильтр ни на что не влияет
                int beforeOff = app.Audit.GetHistory().Count;
                WriteAuditListFile(xlsx, "F141-IMP", "Без аудита", "кг");
                var options3 = new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = false,
                    AuditFields = onlyTitle
                };
                app.Import.Import(options3, AuditListMaps());
                Check(app.Audit.GetHistory().Count == beforeOff,
                    "F141: при выключенной галочке аудита история не растёт (фильтр не влияет)");
                Check(Fld(app.Repo.GetByTag("F141-IMP")!, "Title") == "Без аудита",
                    "F141: при выключенном аудите данные записаны");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F141: импорт карты MODBUS_MAP — фильтр применяется к истории карты, данные
        /// записываются полностью, фильтр восстанавливается.</summary>
        private static void ModbusFilterChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f141map_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var log = new EventLogger();
                var audit = new AuditService(db, log);
                var mapping = new MappingService(db);
                var svc = new ModbusImportService(db, mapping, audit, log);
                var maps = new ModbusMapService(db);

                WriteMapFile(xlsx, new[]
                {
                    ("F141-MAP-1", "desc one", "02", "100"),
                    ("F141-MAP-2", "desc two", "03", "200")
                });
                var cols = DetectMapColumns(xlsx, mapping);

                // Known — полный набор колонок профиля карты: всё, что вне него, считается служебным
                var onlyDescription = new AuditFieldSet(ImportTargets.ModbusMap.Columns, new[] { "Description" });
                var imp = svc.Import(xlsx, cols, 2, "Register Table", true, null, false, true,
                    null, onlyDescription);

                Check(imp.Inserted == 2 && maps.LoadFromDb().Count == 2,
                    $"F141: карта записана полностью (вставлено {imp.Inserted}, строк {maps.LoadFromDb().Count})");
                var hist = audit.GetHistory();
                Check(hist.Any(h => h.FieldName == "Description" && h.Action == AuditAction.Insert),
                    "F141: MODBUS — отмеченное поле Description в истории");
                Check(!hist.Any(h => h.FieldName == "PlcTag" || h.FieldName == "Units" ||
                                     h.FieldName == "SlaveStation"),
                    "F141: MODBUS — неотмеченные поля (PlcTag, Units, SlaveStation) в историю не попали");
                // ObjectTag — вычисляемое поле вне профиля: считается служебным и пишется всегда
                int insertedAudit = hist.Count(h => h.Action == AuditAction.Insert);
                Check(imp.AuditRows == insertedAudit && imp.AuditRows > 0,
                    $"F141: счётчик отчёта = фактически записанным строкам истории ({imp.AuditRows} = {insertedAudit})");
                Check(audit.Fields == null,
                    "F141: фильтр восстановлен после импорта карты");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят */ }
            }
        }

        /// <summary>F141: элементы интерфейса, связка слоёв и документация.</summary>
        /// <summary>F147.1: генерируемые поля (PTag_* из Tag, REV_FileName/Sheet/RowNumber/Author/
        /// DateEntered/DateModified из документа) в аудит не пишутся: достаточно Tag и полей данных;
        /// в списке «Поля аудита» их нет; служебные события (MarkedDelete с REV_Description) остаются.</summary>
        private static void GeneratedFieldsChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                var generated = new HashSet<string>(Schema.AutoColumns, StringComparer.OrdinalIgnoreCase);

                Check(generated.Contains("PTag_TagArea") && generated.Contains("REV_FileName") &&
                      generated.Contains("REV_Author"),
                    "F147.1: AutoColumns — PTag_* и генерируемые REV_* (файл, вкладка, строка, автор, даты)");
                Check(!ImportTargets.IoList.Columns.Any(c => generated.Contains(c)),
                    "F147.1: в списке «Поля аудита» нет PTag_*/генерируемых REV_*");

                // Insert: Tag и поля данных — в историю, производные — нет
                var p = MakePoint("F1471-INS", "AI-COM", "S1");
                FieldRegistry.SetValue(p, "Title", "Заголовок");
                FieldRegistry.SetValue(p, "M_Address", 123);
                long id = app.Repo.Insert(p);
                var hist = app.Audit.GetHistory(tag: "F1471-INS");
                Check(hist.Any(h => h.Action == AuditAction.Insert && h.FieldName == "Tag"),
                    "F147.1: Insert пишет Tag в историю");
                Check(hist.Any(h => h.FieldName == "Title") && hist.Any(h => h.FieldName == "M_Address"),
                    "F147.1: поля данных в историю попадают");
                Check(!hist.Any(h => generated.Contains(h.FieldName)),
                    $"F147.1: Insert не пишет PTag_*/REV_* (записей {hist.Count})");

                // Delete: тоже без производных
                app.Repo.Delete(id);
                hist = app.Audit.GetHistory(tag: "F1471-INS");
                Check(hist.Any(h => h.Action == AuditAction.Delete && h.FieldName == "Tag"),
                    "F147.1: Delete пишет Tag (строка удалена)");
                Check(!hist.Any(h => h.Action == AuditAction.Delete && generated.Contains(h.FieldName)),
                    "F147.1: Delete не пишет PTag_*/REV_*");

                // служебное событие с FieldName = REV_Description сохраняется
                var gone = MakePoint("F1471-GONE", "DI", "S2");
                gone.Revision!.FileName = "old.xlsx";
                gone.Revision.Sheet = "ALL";
                app.Repo.Insert(gone);
                app.Repo.MarkMissingTagsForDeletion(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "F1471-KEEP" },
                    new List<(string FileName, string? Sheet)> { ("old.xlsx", "ALL") }, "new.xlsx", "ALL");
                var goneHist = app.Audit.GetHistory(tag: "F1471-GONE");
                Check(goneHist.Any(h => h.Action == AuditAction.MarkedDelete && h.FieldName == "REV_Description"),
                    "F147.1: служебная запись MarkedDelete (REV_Description) сохраняется");

                // перелиновка выжившего тега: документ меняется, но Update REV_FileName не пишется
                var keep = MakePoint("F1471-KEEP", "DI", "S3");
                keep.Revision!.FileName = "old2.xlsx";
                keep.Revision.Sheet = "ALL";
                app.Repo.Insert(keep);
                app.Repo.MarkMissingTagsForDeletion(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "F1471-KEEP" },
                    new List<(string FileName, string? Sheet)> { ("old2.xlsx", "ALL") }, "new.xlsx", "ALL");
                var keepHist = app.Audit.GetHistory(tag: "F1471-KEEP");
                Check(!keepHist.Any(h => h.Action == AuditAction.Update && h.FieldName == "REV_FileName"),
                    "F147.1: перелиновка документа не пишется как Update REV_FileName");
                Check(Fld(app.Repo.GetByTag("F1471-KEEP")!, "REV_FileName") == "new.xlsx",
                    "F147.1: документ выжившей строки при этом перелинован");
            }
            finally
            {
                DeleteDb(db);
            }
        }


        private static void UiAndDocChecks39()
        {
            string importXaml = ReadRepoFile(@"IO_PJT\Views\ImportWindow.xaml");
            Check(importXaml.Contains("Поля аудита…") && importXaml.Contains("EditAuditFieldsCommand") &&
                  importXaml.Contains("AuditFieldsSummary"),
                "F141: в окне импорта — кнопка «Поля аудита…» и подпись набора");

            string win = ReadRepoFile(@"IO_PJT\Views\AuditFieldsWindow.xaml");
            Check(win.Contains("В аудите") && win.Contains("Назначение поля") &&
                  win.Contains("Только привязанные") && win.Contains("Снять все"),
                "F141: окно выбора полей — галочки, назначение поля, массовые кнопки");
            string winCs = ReadRepoFile(@"IO_PJT\Views\AuditFieldsWindow.xaml.cs");
            Check(winCs.Contains("SelectedSet") && winCs.Contains("AuditFieldSet"),
                "F141: окно возвращает выбранный набор полей");
            string vmFields = ReadRepoFile(@"IO_PJT\ViewModels\AuditFieldsViewModel.cs");
            Check(vmFields.Contains("SelectBoundOnly") && vmFields.Contains("CountText") &&
                  vmFields.Contains("ToFieldSet"),
                "F141: модель окна — поиск/счётчик/привязанные/итоговый набор");

            string importVm = ReadRepoFile(@"IO_PJT\ViewModels\ImportViewModel.cs");
            Check(importVm.Contains("EditAuditFieldsCommand") && importVm.Contains("EffectiveAuditFields") &&
                  importVm.Contains("SaveAuditFields") && importVm.Contains("ReloadAuditFields"),
                "F141: окно импорта грузит/сохраняет набор и передаёт его импорту");
            Check(importVm.Contains("AuditFields = EffectiveAuditFields"),
                "F141: набор передаётся в ImportOptions");

            string auditSvc = ReadRepoFile(@"IO_PJT\Services\AuditService.cs");
            Check(auditSvc.Contains("AuditFieldSet") && auditSvc.Contains("IsFieldAudited"),
                "F141: фильтр применяется в единой точке записи истории");
            string importSvc = ReadRepoFile(@"IO_PJT\Services\ImportService.cs");
            Check(importSvc.Contains("options.AuditFields") && importSvc.Contains("previousFields"),
                "F141: импорт устанавливает и восстанавливает набор полей");
            string modbusSvc = ReadRepoFile(@"IO_PJT\Services\ModbusImportService.cs");
            Check(modbusSvc.Contains("auditFields") && modbusSvc.Contains("_audit.Fields"),
                "F141: импорт карты MODBUS_MAP применяет набор полей");
            string schema = ReadRepoFile(@"IO_PJT\Data\Schema.cs");
            Check(schema.Contains("APP_SETTINGS") && schema.Contains("AuditFieldsSettingPrefix"),
                "F141: в схеме — таблица настроек APP_SETTINGS");
            Check(ReadRepoFile(@"IO_PJT\Services\AppSettingsService.cs").Contains("AuditFieldsKey"),
                "F141: сервис настроек — ключи полей аудита");
            Check(ReadRepoFile(@"IO_PJT\AppInfo.cs").Contains("1.48"),
                "F141: версия программы обновлена (1.48)");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F141"),
                "F141: изменение внесено в ТЗ.md");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F141"),
                "F141: изменение внесено в IOclass.md");
        }
    }
}
