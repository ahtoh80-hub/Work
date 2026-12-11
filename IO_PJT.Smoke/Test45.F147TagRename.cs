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
        // ===== 45. F147: переименование тегов (сопоставление удалённых и добавленных) =====

        /// <summary>F147: при замене документов удалённые сигналы (IO_LIST_DEL) сопоставляются с
        /// добавленными этим импортом по связанным полям: процент совпадения, порог из настроек
        /// (задан — применять автоматически, пусто — окно анализа). Применение — склейка: старая
        /// строка возвращается с новым тегом и полями новой, ID сохраняется, поля вне файла
        /// (M_*, CBL_*, EQP_*, ручные) остаются у старой; в историю пишутся TagRenamed (+ процент),
        /// Update по отличиям, Restore и Delete поглощённой строки. Проверяется: формула/нормализация,
        /// исключённые поля, блокировка и однозначное назначение, спорные пары (margin), бедный файл
        /// (minfields), разные системы, настройки в APP_SETTINGS, склейка в БД с аудитом,
        /// идемпотентность, отчёт импорта и UI/документация.</summary>
        private static void Test45_F147TagRename()
        {
            Log("=== Тест 45: F147 — переименование тегов при импорте ===");
            MatcherChecks();
            SettingsChecks();
            MatchingChecks();
            RenameMergeChecks();
            AutoImportChecks();
            BelowThresholdChecks();
            ReportChecks();
            AnalysisWindowChecks();
            WiringChecks();
        }

        /// <summary>F147: нормализация значений, похожесть тегов и набор сравниваемых колонок.</summary>
        private static void MatcherChecks()
        {
            Check(TagRenameMatcher.Normalize("  Давление\u00A0 на   выходе ") == "ДАВЛЕНИЕ НА ВЫХОДЕ",
                "F147: нормализация — пробелы (включая NBSP) сжимаются, регистр не важен");
            Check(TagRenameMatcher.Normalize("   ") == null && TagRenameMatcher.Normalize(null) == null,
                "F147: пустое значение не участвует в сравнении");

            int similar = TagRenameMatcher.Similarity("2202-EZY-10002", "2202-EZY-10003");
            Check(similar >= 90 && similar < 100,
                $"F147: похожесть тегов рядом (1 символ) — {similar} %");
            Check(TagRenameMatcher.Similarity("2202-EZY-10002", "2202-EZY-10002") == 100,
                "F147: одинаковые теги — 100 % похожести");
            Check(TagRenameMatcher.Similarity("AAA", "BBB") < 40,
                "F147: разные теги — низкая похожесть");

            var columns = TagRenameMatcher.ComparableColumns(new[]
            {
                "Tag", "Code", "Title", "Service", "PTag_TagArea", "PTag_FullTag",
                "REV_FileName", "REV_RowNumber", "M_Address", "Eng_Unit", "Title", "НетТакойКолонки"
            });
            Check(columns.Contains("Title") && columns.Count(c => c == "Title") == 1,
                "F147: сравниваемые колонки без дублей");
            Check(!columns.Contains("Tag") && !columns.Contains("Code"),
                "F147: Tag и Code в сравнении не участвуют");
            Check(!columns.Contains("PTag_TagArea") && !columns.Contains("REV_FileName") &&
                  !columns.Contains("REV_RowNumber"),
                "F147: производные PTag_* и служебные REV_* исключены");
            Check(columns.Contains("M_Address") && columns.Contains("Eng_Unit"),
                "F147: поля данных (включая M_*) сравниваются, если замапплены");
            Check(!columns.Contains("НетТакойКолонки"),
                "F147: несуществующие колонки отбрасываются");
        }

        /// <summary>F147: настройки переименования — порог, запас, минимум полей, сериализация в APP_SETTINGS.</summary>
        private static void SettingsChecks()
        {
            var defaults = new TagRenameSettings();
            Check(defaults.Enabled && !defaults.AutoApply && defaults.Percent == null,
                "F147: по умолчанию сопоставление включено, порога нет (окно анализа)");
            Check(defaults.Margin == 10 && defaults.MinFields == 3,
                $"F147: защита от «50/50» — запас {defaults.Margin} п.п., полей ≥ {defaults.MinFields}");

            var auto = new TagRenameSettings { Percent = 90 };
            Check(auto.AutoApply, "F147: заданный порог включает автоприменение");
            string raw = auto.Serialize();
            var back = TagRenameSettings.Parse(raw);
            Check(back.Percent == 90 && back.Enabled && back.Margin == 10 && back.MinFields == 3,
                $"F147: сериализация настроек в APP_SETTINGS и обратно ({raw})");
            Check(TagRenameSettings.Parse(null).Percent == null &&
                  TagRenameSettings.Parse("мусор").Percent == null,
                "F147: нет настройки/чужой формат — поведение по умолчанию");
            Check(TagRenameSettings.Parse("v1:enabled=0;percent=95;margin=5;minfields=4").Enabled == false,
                "F147: выключенное сопоставление читается из настройки");

            Check(TagRenameSettings.ParsePercent("90") == 90 && TagRenameSettings.ParsePercent(" 90 % ") == 90,
                "F147: порог из текста окна импорта");
            Check(TagRenameSettings.ParsePercent("") == null && TagRenameSettings.ParsePercent("0") == null &&
                  TagRenameSettings.ParsePercent("abc") == null,
                "F147: пусто/0/не число — порог не задан (окно анализа)");
            Check(TagRenameSettings.ParsePercent("150") == 100 && TagRenameSettings.ParsePercent("-5") == null,
                "F147: порог ограничивается 100 %, отрицательный — не задан");
            Check(TagRenameSettings.Key("IO_LIST") == "TagRename:IO_LIST",
                $"F147: ключ настройки профиля ({TagRenameSettings.Key("IO_LIST")})");
        }


        /// <summary>F147: сопоставление пар — формула, блокировка по «сильным» полям, однозначное
        /// назначение, спорные пары, бедный файл и разные системы.</summary>
        private static void MatchingChecks()
        {
            var columns = new List<string> { "Title", "Service", "Range_MIN", "Range_MAX", "Eng_Unit", "EQP_Channel" };
            var settings = new TagRenameSettings();

            var oldPoint = RenamePoint("2202-EZY-10002", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            var newPoint = RenamePoint("2202-EZY-10003", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            var same = TagRenameMatcher.Compare(oldPoint, newPoint, columns, settings.MinFields);
            Check(same != null && same.Percent == 100 && same.ComparedFields == 6 && same.MatchedFields == 6,
                $"F147: идентичные по связанным полям строки — 100 % ({same})");
            Check(same != null && same.Diffs.Count == 6 && same.Diffs.All(d => d.Matched),
                "F147: отличия по полям формируются (все совпали)");

            FieldRegistry.SetValue(newPoint, "EQP_Channel", 6);
            var partial = TagRenameMatcher.Compare(oldPoint, newPoint, columns, settings.MinFields);
            Check(partial != null && partial.Percent == 83 && partial.MatchedFields == 5 &&
                  partial.ComparedFields == 6,
                $"F147: одно отличие из шести — 83 % ({partial})");
            Check(partial != null && partial.Diffs.Any(d => d.Column == "EQP_Channel" && !d.Matched && d.Mark == "≠"),
                "F147: отличающееся поле помечено в списке отличий");

            var lowFields = TagRenameMatcher.Compare(RenamePoint("A-1", "T", "S"), RenamePoint("A-2", "T", "S"),
                columns, settings.MinFields);
            Check(lowFields == null, "F147: два заполненных поля из шести — данных недостаточно (minfields)");

            var otherSystem = RenamePoint("2202-EZY-10009", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            otherSystem.Identification.System = "SIS";
            var builtOther = TagRenameMatcher.Build(new List<IoPoint> { oldPoint },
                new List<IoPoint> { otherSystem }, columns, settings);
            Check(builtOther.Count == 0, "F147: разные системы (System) не сопоставляются");

            var built = TagRenameMatcher.Build(new List<IoPoint> { oldPoint }, new List<IoPoint> { newPoint },
                columns, settings);
            Check(built.Count == 1 && built[0].OldTag == "2202-EZY-10002" &&
                  built[0].NewTag == "2202-EZY-10003",
                "F147: пара строится по связанным полям");

            // два «близнеца» старого сигнала на один новый — спорная пара не применяется автоматически
            var twin1 = RenamePoint("2202-EZY-10002", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            var twin2 = RenamePoint("2202-EZY-10004", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            var only = RenamePoint("2202-EZY-10003", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
            var ambiguous = TagRenameMatcher.Build(new List<IoPoint> { twin1, twin2 },
                new List<IoPoint> { only }, columns, settings);
            Check(ambiguous.Count == 1 && ambiguous[0].IsAmbiguous,
                $"F147: два равных претендента — пара помечена спорной ({ambiguous.FirstOrDefault()})");
            Check(ambiguous.Count == 1 && !ambiguous[0].IsAutoApplicable(90, settings.Margin),
                "F147: спорная пара не применяется автоматически");
            var noMargin = TagRenameMatcher.Build(new List<IoPoint> { twin1, twin2 },
                new List<IoPoint> { only }, columns, new TagRenameSettings { Margin = 0 });
            Check(noMargin.Count == 1 && !noMargin[0].IsAmbiguous && noMargin[0].IsAutoApplicable(90, 0),
                "F147: с нулевым запасом (margin=0) пара считается однозначной");

            // один старый — один новый: строка не используется дважды
            var twoNew = TagRenameMatcher.Build(new List<IoPoint> { twin1 },
                new List<IoPoint>
                {
                    only,
                    RenamePoint("2202-EZY-10005", "Давление на выходе", "Давление", "0", "10", "МПа", "5")
                },
                columns, settings);
            Check(twoNew.Count == 1, $"F147: назначение один-к-одному (пар {twoNew.Count})");
            Check(twoNew.Count == 1 && twoNew[0].IsAmbiguous,
                "F147: при двух равных новых сигналах пара спорная (оба варианта 100 %)");
        }

        /// <summary>F147: вспомогательная строка для сопоставления (поля, участвующие в сравнении).</summary>
        private static IoPoint RenamePoint(string tag, string title, string service,
            string? min = null, string? max = null, string? unit = null, string? channel = null)
        {
            var p = MakePoint(tag, "AI-COM", service);
            FieldRegistry.SetValue(p, "Title", title);
            if (min != null) FieldRegistry.SetValue(p, "Range_MIN", min);
            if (max != null) FieldRegistry.SetValue(p, "Range_MAX", max);
            if (unit != null) FieldRegistry.SetValue(p, "Eng_Unit", unit);
            if (channel != null) FieldRegistry.SetValue(p, "EQP_Channel", channel);
            TagParser.Fill(p);
            return p;
        }


        /// <summary>F147: склейка пары в БД — старая строка возвращается с новым тегом и полями новой
        /// (ID сохранён), поля вне файла остаются, аудит TagRenamed/Update/Restore/Delete.</summary>
        private static void RenameMergeChecks()
        {
            string db = NewDbPath();
            try
            {
                var creator = CreateDb(db);
                Check(creator.GetColumns("IO_LIST_Audit")
                        .Contains("MatchPercent", StringComparer.OrdinalIgnoreCase),
                    "F147: IO_LIST_Audit получил колонку MatchPercent (миграция/DDL)");

                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);

                var oldPoint = RenamePoint("2202-EZY-10002", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
                oldPoint.Revision!.FileName = "old.xlsx";
                oldPoint.Revision.Sheet = "SIS-EN";
                FieldRegistry.SetValue(oldPoint, "CBL_Description", "CBL-1");
                FieldRegistry.SetValue(oldPoint, "CBL_Type", "K1");
                FieldRegistry.SetValue(oldPoint, "M_Address", 321);
                FieldRegistry.SetValue(oldPoint, "EQP_Mcc", "MCC-1");
                long oldId = app.Repo.Insert(oldPoint);

                // Подготовка: прогон строки в архив и обратно — ID записи архива перестаёт
                // совпадать с исходным ID строки (склейка обязана адресовать запись архива).
                app.Repo.MoveIdsToDeleted(new[] { oldId });
                var prepArchive = app.Repo.GetDeleted().First(r => r.Tag == "2202-EZY-10002").Id;
                app.Repo.RestoreIdsFromDeleted(new[] { prepArchive });
                Check(app.Repo.GetByTag("2202-EZY-10002") != null,
                    "F147: подготовка — строка вернулась из архива в таблицу");

                // замена документа: старый сигнал отсутствует в новой версии файла — в архив
                var replaced = app.Repo.MarkMissingTagsForDeletion(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "2202-EZY-10003" },
                    new List<(string FileName, string? Sheet)> { ("old.xlsx", "SIS-EN") },
                    "new.xlsx", "SIS-EN");
                Check(replaced.Tags.Contains("2202-EZY-10002"),
                    "F147: старый сигнал перенесён в IO_LIST_DEL (замена документа)");

                var newPoint = RenamePoint("2202-EZY-10003", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
                newPoint.Revision!.FileName = "new.xlsx";
                newPoint.Revision.Sheet = "SIS-EN";
                FieldRegistry.SetValue(newPoint, "CBL_Description", "CBL-2");
                long newId = app.Repo.Insert(newPoint);

                var deleted = app.Repo.GetDeletedPointsForTags(new[] { "2202-EZY-10002" });
                Check(deleted.Count == 1 && deleted[0].Id != oldId && deleted[0].Tag == "2202-EZY-10002",
                    $"F147: склейка адресует запись архива, а не исходный ID (архив {deleted.FirstOrDefault()?.Id} / строка {oldId})");
                Check(deleted.Count == 1 &&
                      FieldRegistry.GetValue(deleted[0], "M_Address")?.ToString() == "321",
                    "F147: архивная строка содержит полную копию полей (M_Address)");

                var columns = TagRenameMatcher.ComparableColumns(new[]
                {
                    "Title", "Service", "Range_MIN", "Range_MAX", "Eng_Unit", "EQP_Channel", "CBL_Description", "Code"
                });
                var candidates = TagRenameMatcher.Build(deleted, new List<IoPoint> { newPoint }, columns,
                    new TagRenameSettings());
                Check(candidates.Count == 1, $"F147: пара найдена (кандидатов {candidates.Count})");
                var candidate = candidates[0];
                Check(candidate.Percent == 86 && candidate.MatchedFields == 6 && candidate.ComparedFields == 7,
                    $"F147: процент по 7 полям, отличие в CBL_Description — {candidate.Percent} %");
                Check(candidate.NewId == newId && candidate.DeletedRowId == deleted[0].Id,
                    "F147: кандидат связан с ID новой строки и записью архива");

                var mapped = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
                var applied = app.Repo.MergeRenamedTags(new List<TagRenamePair> { candidate.ToPair() }, mapped);
                Check(applied.Applied == 1 && applied.Failed == 0,
                    $"F147: склейка применена ({applied.Summary})");

                var merged = app.Repo.GetByTag("2202-EZY-10003");
                Check(merged != null, "F147: в таблице осталась строка с новым тегом");
                Check(merged != null && merged.Id == oldId,
                    $"F147: ID старой строки сохранён ({merged?.Id} / {oldId})");
                Check(app.Repo.GetByTag("2202-EZY-10002") == null, "F147: старого тега в таблице нет");
                Check(merged != null && FieldRegistry.GetValue(merged, "CBL_Description")?.ToString() == "CBL-2",
                    "F147: поле из файла обновлено значением новой строки");
                Check(merged != null && FieldRegistry.GetValue(merged, "M_Address")?.ToString() == "321" &&
                      FieldRegistry.GetValue(merged, "CBL_Type")?.ToString() == "K1" &&
                      FieldRegistry.GetValue(merged, "EQP_Mcc")?.ToString() == "MCC-1",
                    "F147: поля вне файла (M_*, CBL_*, EQP_*) сохранены у старой строки");
                Check(merged != null && FieldRegistry.GetValue(merged, "REV_FileName")?.ToString() == "new.xlsx",
                    "F147: документ строки — из новой версии файла");
                Check(merged != null && FieldRegistry.GetValue(merged, "PTag_FullTag")?.ToString() == "2202-EZY-10003",
                    "F147: PTag_* пересчитаны из нового тега");
                Check(app.Repo.CountDeleted() == 0, "F147: архивная копия восстановленной строки удалена");
                Check(app.Repo.Count() == 1, $"F147: в таблице ровно одна строка (факт {app.Repo.Count()})");

                var history = app.Audit.GetHistory(tag: "2202-EZY-1000");
                var renamed = history.FirstOrDefault(h => h.Action == AuditAction.TagRenamed);
                Check(renamed != null && renamed.OldValue == "2202-EZY-10002" &&
                      renamed.NewValue == "2202-EZY-10003",
                    "F147: аудит TagRenamed (старый → новый тег)");
                Check(renamed != null && renamed.MatchPercent == candidate.Percent,
                    $"F147: процент совпадения записан в историю ({renamed?.MatchPercent} %)");
                Check(renamed != null && renamed.ChangeDescription.Contains("переименование"),
                    $"F147: описание записи истории ({renamed?.ChangeDescription})");
                Check(history.Any(h => h.Action == AuditAction.Update && h.FieldName == "CBL_Description" &&
                                       h.OldValue == "CBL-1" && h.NewValue == "CBL-2"),
                    "F147: аудит Update по отличающемуся полю (было → стало)");
                Check(history.Any(h => h.Action == AuditAction.Restore),
                    "F147: аудит Restore — строка вернулась из IO_LIST_DEL");
                Check(history.Any(h => h.Action == AuditAction.Delete &&
                                       h.FieldName == "(объединение переименования)"),
                    "F147: аудит Delete — новая строка поглощена переименованием");
                Check(!history.Any(h => (h.Action == AuditAction.Insert || h.Action == AuditAction.Update ||
                                         h.Action == AuditAction.Delete) &&
                                        Schema.AutoColumns.Contains(h.FieldName,
                                            StringComparer.OrdinalIgnoreCase)),
                    "F147.1: аудит склейки не содержит производных PTag_*/REV_*");

                // идемпотентность: архивной строки уже нет — повторная пара пропускается
                var again = app.Repo.MergeRenamedTags(new List<TagRenamePair> { candidate.ToPair() }, mapped);
                Check(again.Applied == 0 && again.Skipped == 1,
                    $"F147: повторное применение пары не проходит ({again.Summary})");
                Check(app.Repo.Count() == 1 && app.Repo.CountDeleted() == 0,
                    "F147: повторное применение не изменило данные");

            }
            finally
            {
                DeleteDb(db);
            }
        }


        /// <summary>F147: отчёт импорта и настройки в APP_SETTINGS.</summary>
        private static void ReportChecks()
        {
            var report = new ImportReport { TagRenamed = 2, TagRenameChecked = true };
            report.TagRenameCandidates.Add(new TagRenameCandidate
            {
                OldTag = "OLD-1", NewTag = "NEW-1", Percent = 95, MatchedFields = 19, ComparedFields = 20
            });
            report.TagRenameAmbiguous = 1;
            Check(report.TagRenameChecked && report.TagRenamed == 2,
                "F147: отчёт импорта хранит результат переименований");
            Check(report.Summary.Contains("переименовано тегов: 2") &&
                  report.Summary.Contains("кандидатов на переименование: 1") &&
                  report.Summary.Contains("спорных пар: 1"),
                $"F147: сводка импорта сообщает о переименованиях ({report.Summary})");

            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var settings = new AppSettingsService(db);
                var saved = new TagRenameSettings { Percent = 85, Margin = 5, MinFields = 4 };
                settings.Set(TagRenameSettings.Key("IO_LIST"), saved.Serialize());
                var loaded = TagRenameSettings.Parse(settings.Get(TagRenameSettings.Key("IO_LIST")));
                Check(loaded.Percent == 85 && loaded.Margin == 5 && loaded.MinFields == 4,
                    "F147: порог переименования сохраняется в APP_SETTINGS и читается обратно");
                settings.Remove(TagRenameSettings.Key("IO_LIST"));
                Check(TagRenameSettings.Parse(settings.Get(TagRenameSettings.Key("IO_LIST"))).Percent == null,
                    "F147: удалённая настройка — порог не задан");
            }
            finally
            {
                DeleteDb(db);
            }
        }


        /// <summary>F147: окно анализа — сортировка, отметки, фильтр, отличия выбранной пары.</summary>
        private static void AnalysisWindowChecks()
        {
            string db = NewDbPath();
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                var low = new TagRenameCandidate
                {
                    OldTag = "Z-1", NewTag = "Z-2", Percent = 60, MatchedFields = 3, ComparedFields = 5,
                    TagSimilarity = 80,
                    Diffs = new List<TagRenameFieldDiff>
                    {
                        new() { Column = "Title", OldValue = "A", NewValue = "B", Matched = false }
                    }
                };
                var high = new TagRenameCandidate
                {
                    OldTag = "Z-3", NewTag = "Z-4", Percent = 95, MatchedFields = 19, ComparedFields = 20,
                    TagSimilarity = 95
                };
                var vm = new IO_PJT.ViewModels.TagRenameViewModel(app,
                    new List<TagRenameCandidate> { low, high },
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Title" });
                Check(vm.Pairs.Count == 2 && vm.Pairs[0].Percent == 95 && vm.Pairs[1].Percent == 60,
                    "F147: окно анализа сортирует пары по убыванию процента");
                Check(vm.Pairs.All(p => p.IsSelected),
                    "F147: пригодные пары отмечены по умолчанию");
                vm.SelectAllAbove(90);
                Check(vm.Pairs.Count(p => p.IsSelected) == 1 && !vm.Pairs[1].IsSelected,
                    "F147: «отметить всё ≥ порога» снимает галочки с пар ниже порога");
                vm.SelectNone();
                Check(vm.Pairs.All(p => !p.IsSelected), "F147: «снять все» работает");
                vm.MinimumPercentText = "90";
                Check(vm.StatusText.Contains("показано: 1"),
                    $"F147: фильтр «минимум %» сужает список ({vm.StatusText})");
                vm.SelectedItem = vm.Pairs[0];
                Check(vm.Diffs.Count == 0, "F147: у выбранной пары без отличий список пуст");
                vm.SelectedItem = vm.Pairs[1];
                Check(vm.Diffs.Count == 1 && vm.Diffs[0].Column == "Title" &&
                      vm.DiffHeaderText.Contains("Z-1"),
                    "F147: у выбранной пары показываются отличия по полям");
                var none = vm.ApplySelected();
                Check(none == null && vm.AppliedCount == 0,
                    "F147: без отмеченных пар применение не выполняется");

                // пара с конфликтом не применяется сервисом (защита перед склейкой)
                var conflict = new TagRenameCandidate
                {
                    OldTag = "C-1", NewTag = "C-2", Percent = 90, Conflict = "тег уже существует"
                };
                var svc = app.TagRename.Apply(new List<TagRenameCandidate> { conflict }, null);
                Check(svc.Applied == 0 && svc.Skipped == 1,
                    $"F147: сервис пропускает пару с конфликтом ({svc.Summary})");
                Check(app.TagRename.Apply(new List<TagRenameCandidate>(), null).Applied == 0,
                    "F147: пустой список пар — без действий");
            }
            finally
            {
                DeleteDb(db);
            }
        }


        /// <summary>F147: связка слоёв (окно импорта → импорт → репозиторий), окно истории,
        /// выгрузки и версия/документация.</summary>
        private static void WiringChecks()
        {
            string window = ReadRepoFile(@"IO_PJT\Views\TagRenameWindow.xaml");
            Check(window.Contains("Применить выбранные") && window.Contains("PairsView") &&
                  window.Contains("Diffs"),
                "F147: окно анализа — пары, отличия, применение выбранных");
            string importXaml = ReadRepoFile(@"IO_PJT\Views\ImportWindow.xaml");
            Check(importXaml.Contains("Сопоставлять переименования Tag") &&
                  importXaml.Contains("TagRenamePercentText"),
                "F147: в окне импорта — галочка и порог переименования");
            string importVm = ReadRepoFile(@"IO_PJT\ViewModels\ImportViewModel.cs");
            Check(importVm.Contains("ShowTagRenameAnalysis") && importVm.Contains("EffectiveTagRename") &&
                  importVm.Contains("ReloadTagRename"),
                "F147: окно импорта передаёт настройки и открывает анализ пар");
            string importSvc = ReadRepoFile(@"IO_PJT\Services\ImportService.cs");
            Check(importSvc.Contains("ApplyTagRename") && importSvc.Contains("TagRenameMatcher.Build"),
                "F147: импорт вызывает сопоставление переименований");
            string repo = ReadRepoFile(@"IO_PJT\Services\IOListRepository.cs");
            Check(repo.Contains("MergeRenamedTags") && repo.Contains("AuditAction.TagRenamed") &&
                  repo.Contains("GetDeletedPointsForTags"),
                "F147: репозиторий склеивает пары и пишет аудит TagRenamed");
            string history = ReadRepoFile(@"IO_PJT\Views\HistoryWindow.xaml");
            Check(history.Contains("Совпадение, %") && history.Contains("TagRenamed"),
                "F147: окно истории показывает процент и подсвечивает переименование");
            string export = ReadRepoFile(@"IO_PJT\Services\ExcelExportService.cs");
            Check(export.Contains("Совпадение, %") && export.Contains("TagRenamed"),
                "F147: выгрузки Excel содержат процент совпадения и действие TagRenamed");
            string audit = ReadRepoFile(@"IO_PJT\Services\AuditService.cs");
            Check(audit.Contains("IsGeneratedColumn") && audit.Contains("Schema.AutoColumns"),
                "F147.1: аудит отбрасывает производные поля (PTag_*/генерируемые REV_*)");
            Check(AppInfo.Version == "1.57", $"F147: версия программы 1.57 (факт {AppInfo.Version})");
            Check(ReadRepoFile(@"Work\ТЗ.md").Contains("F147:"), "F147: запись в перечне изменений ТЗ");
            Check(ReadRepoFile(@"Work\IOclass.md").Contains("F147"), "F147: раздел журнала в IOclass.md");
            Check(ReadRepoFile(@"IO_PJT\AI_SPEC.md").Contains("F147"), "F147: веха в AI_SPEC.md");
        }

        /// <summary>F147: сквозной импорт — «порог задан → автоприменение» и «пара ниже порога →
        /// остаётся как удаление + вставка». Проверяется реальный ImportService с файлом Excel.</summary>
        private static void AutoImportChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f147_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);

                var oldPoint = RenamePoint("2202-EZY-10002", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
                oldPoint.Revision!.FileName = "old.xlsx";
                oldPoint.Revision.Sheet = "ALL";
                FieldRegistry.SetValue(oldPoint, "M_Address", 777);
                long oldId = app.Repo.Insert(oldPoint);

                using (var wb = new ClosedXML.Excel.XLWorkbook())
                {
                    var ws = wb.Worksheets.Add("ALL");
                    string[] headers = { "Tag", "Title", "Service", "Range_MIN", "Range_MAX", "Eng_Unit", "EQP_Channel" };
                    for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
                    ws.Cell(2, 1).Value = "2202-EZY-10003";
                    ws.Cell(2, 2).Value = "Давление на выходе";
                    ws.Cell(2, 3).Value = "Давление";
                    ws.Cell(2, 4).Value = "0";
                    ws.Cell(2, 5).Value = "10";
                    ws.Cell(2, 6).Value = "МПа";
                    ws.Cell(2, 7).Value = "6"; // отличие от старой строки (канал 5 → 6)
                    wb.SaveAs(xlsx);
                }

                var report = app.Import.Import(new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = true,
                    ReplacedDocuments = new List<(string FileName, string? Sheet)> { ("old.xlsx", "ALL") },
                    TagRename = new TagRenameSettings { Percent = 80 }
                }, RenameMaps());

                Check(report.Inserted == 1, $"F147: новый сигнал импортирован (добавлено {report.Inserted})");
                Check(report.TagRenamed == 1,
                    $"F147: автоприменение при пороге 80 % — переименовано ({report.Summary})");
                Check(report.MovedToDeleted == 0,
                    $"F147: строка не осталась в архиве (перенесено {report.MovedToDeleted})");
                Check(report.TagRenameCandidates.Count == 0,
                    "F147: при заданном пороге окно анализа не требуется");

                var renamed = app.Repo.GetByTag("2202-EZY-10003");
                Check(renamed != null && renamed.Id == oldId,
                    $"F147: авторежим сохранил ID старой строки ({renamed?.Id} / {oldId})");
                Check(renamed != null && FieldRegistry.GetValue(renamed, "M_Address")?.ToString() == "777",
                    "F147: авторежим сохранил поля вне файла (M_Address)");
                Check(app.Repo.Count() == 1, $"F147: в таблице одна строка (факт {app.Repo.Count()})");
                app.UseTable(Schema.DeletedTable);
                Check(app.Repo.Count() == 0, "F147: архив пуст после автоматической склейки");
                app.UseTable(Schema.DefaultTable);
                var hist = app.Audit.GetHistory(tag: "2202-EZY-10003");
                var renameAudit = hist.FirstOrDefault(h => h.Action == AuditAction.TagRenamed);
                Check(renameAudit != null && renameAudit.MatchPercent == 83,
                    $"F147: история автоприменения содержит TagRenamed с процентом " +
                    $"({renameAudit?.MatchPercent} %; 5 из 6 полей, канал 5 → 6)");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят Excel */ }
            }
        }

        /// <summary>F147: порог выше процента совпадения — пара автоматически не применяется:
        /// старая строка остаётся в архиве, новый тег — в таблице (обычное удаление + вставка).</summary>
        private static void BelowThresholdChecks()
        {
            string db = NewDbPath();
            string xlsx = Path.Combine(Path.GetTempPath(), $"iosmoke_f147b_{Guid.NewGuid():N}.xlsx");
            try
            {
                CreateDb(db);
                var app = new AppServices(db);
                app.UseTable(Schema.DefaultTable);
                var oldPoint = RenamePoint("2202-EZY-10002", "Давление на выходе", "Давление", "0", "10", "МПа", "5");
                oldPoint.Revision!.FileName = "old2.xlsx";
                oldPoint.Revision.Sheet = "ALL";
                app.Repo.Insert(oldPoint);

                using (var wb = new ClosedXML.Excel.XLWorkbook())
                {
                    var ws = wb.Worksheets.Add("ALL");
                    string[] headers = { "Tag", "Title", "Service", "Range_MIN", "Range_MAX", "Eng_Unit", "EQP_Channel" };
                    for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
                    ws.Cell(2, 1).Value = "2202-EZY-10003";
                    ws.Cell(2, 2).Value = "Давление на выходе";
                    ws.Cell(2, 3).Value = "Давление";
                    ws.Cell(2, 4).Value = "0";
                    ws.Cell(2, 5).Value = "10";
                    ws.Cell(2, 6).Value = "МПа";
                    ws.Cell(2, 7).Value = "6";
                    wb.SaveAs(xlsx);
                }

                var report = app.Import.Import(new ImportOptions
                {
                    ExcelPath = xlsx,
                    SheetName = "ALL",
                    HeaderRow = 1,
                    TableName = Schema.DefaultTable,
                    Mode = ImportMode.Upsert,
                    WithAudit = true,
                    ReplacedDocuments = new List<(string FileName, string? Sheet)> { ("old2.xlsx", "ALL") },
                    TagRename = new TagRenameSettings { Percent = 95 } // 83 % < 95 % — не применять
                }, RenameMaps());

                Check(report.TagRenamed == 0 && report.TagRenameChecked,
                    $"F147: пара ниже порога не применена автоматически ({report.Summary})");
                Check(report.TagRenameBelowThreshold == 1,
                    $"F147: счётчик пар ниже порога — {report.TagRenameBelowThreshold}");
                Check(app.Repo.GetByTag("2202-EZY-10002") == null &&
                      app.Repo.GetByTag("2202-EZY-10003") != null,
                    "F147: без применения — обычный результат: старая ушла в архив, новый тег в таблице");
                app.UseTable(Schema.DeletedTable);
                var archive = app.Repo.GetDeleted();
                Check(archive.Count == 1 && archive[0].Tag == "2202-EZY-10002",
                    "F147: старая строка осталась в IO_LIST_DEL");
                app.UseTable(Schema.DefaultTable);
                var hist = app.Audit.GetHistory(tag: "2202-EZY-1000");
                Check(!hist.Any(h => h.Action == AuditAction.TagRenamed),
                    "F147: аудит TagRenamed не пишется для неприменённой пары");
                Check(hist.Any(h => h.Action == AuditAction.MarkedDelete),
                    "F147: остаётся обычная запись MarkedDelete (перенос в архив)");
            }
            finally
            {
                DeleteDb(db);
                try { File.Delete(xlsx); } catch { /* файл мог остаться занят Excel */ }
            }
        }

        /// <summary>F147: маппинг Tag + связанные поля для сквозной проверки импорта.</summary>
        private static List<ColumnMap> RenameMaps() => new()
        {
            new ColumnMap { ExcelColumn = "Tag", AccessColumn = "Tag" },
            new ColumnMap { ExcelColumn = "Title", AccessColumn = "Title" },
            new ColumnMap { ExcelColumn = "Service", AccessColumn = "Service" },
            new ColumnMap { ExcelColumn = "Range_MIN", AccessColumn = "Range_MIN" },
            new ColumnMap { ExcelColumn = "Range_MAX", AccessColumn = "Range_MAX" },
            new ColumnMap { ExcelColumn = "Eng_Unit", AccessColumn = "Eng_Unit" },
            new ColumnMap { ExcelColumn = "EQP_Channel", AccessColumn = "EQP_Channel" }
        };

    }
}
