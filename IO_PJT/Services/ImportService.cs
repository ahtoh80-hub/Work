using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// Оркестрация импорта Excel → таблица Access (ТЗ F2):
    /// вкладка/строка, привязка «Excel ↔ колонки таблицы», правила очистки,
    /// автозаполнение, валидация, upsert по Tag, отчёт и журнал.
    /// </summary>
    public sealed class ImportService
    {
        private readonly IIOListRepository _repo;
        private readonly IValidator _validator;
        private readonly IEventLogger _log;

        public ImportService(IIOListRepository repo, IValidator validator, IEventLogger log)
        {
            _repo = repo;
            _validator = validator;
            _log = log;
        }

        /// <summary>Выполнить импорт по параметрам и маппингу. Возвращает отчёт (F2.6).
        /// progress — прогресс записи (строки + аудит) для ProgressBar.</summary>
        public ImportReport Import(ImportOptions options, IReadOnlyList<ColumnMap> mappings,
            IProgress<ImportProgress>? progress = null)
        {
            var report = new ImportReport();

            // F2.2 — обязательное минимальное поле Tag: без привязки импорт блокируется
            bool hasTag = mappings.Any(m =>
                string.Equals(m.AccessColumn, "Tag", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(m.ExcelColumn));
            if (!hasTag)
            {
                report.Validation.Add(ErrCode.E001_MissingTagMapping,
                    "Не задана привязка обязательного поля Tag — импорт невозможен");
                _log.Error("Импорт заблокирован: нет привязки поля Tag (F2.2)");
                return report;
            }

            // Галочка «Импорт с аудитом» (F2.7): задаётся на время импорта
            bool previousAudit = _repo.WriteAudit;
            _repo.WriteAudit = options.WithAudit;

            // F141: поля, участвующие в аудите («Поля аудита…»); null — все поля.
            // Данные пишутся полностью в любом случае — фильтр ограничивает только историю.
            AuditFieldSet? previousFields = _repo.AuditFields;
            _repo.AuditFields = options.AuditFields;
            if (options.WithAudit && options.AuditFields is AuditFieldSet auditFields)
            {
                _log.Info($"F141: аудит импорта — {auditFields.Summary}" +
                          (auditFields.ExcludedCount > 0
                              ? $"; исключены: {auditFields.ExcludedList()}"
                              : "") +
                          " (данные записываются полностью)");
            }

            try
            {
                // F2.9: одна сессия на весь импорт — одно соединение + одна транзакция + батч аудита
                _repo.BeginSession();
                progress?.Report(new ImportProgress { Phase = "Чтение Excel" });
                using var reader = new ExcelReader(options.ExcelPath);

                // Заголовки строки HeaderRow (первая строка данных — названия колонок)
                var headers = reader.GetHeaders(options.SheetName, options.HeaderRow);
                var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < headers.Count; i++)
                    if (!string.IsNullOrWhiteSpace(headers[i]) && !headerIndex.ContainsKey(headers[i]))
                        headerIndex[headers[i]] = i;

                // Активные привязки: колонка резолвится по позиции ExcelColumnIndex (F2.14 — дубликаты
                // заголовков), иначе по имени; автозаполняемые поля исключаются
                var active = new List<(string Column, int Index)>();
                foreach (var m in mappings)
                {
                    if (string.IsNullOrWhiteSpace(m.AccessColumn) ||
                        string.IsNullOrWhiteSpace(m.ExcelColumn) ||
                        Schema.AutoColumns.Contains(m.AccessColumn))
                        continue;
                    int? idx = ExcelColumns.Resolve(m, headers, headerIndex);
                    if (idx.HasValue) active.Add((m.AccessColumn, idx.Value));
                }

                // Режим «Заменить» (F2.7) + F138: строки не теряются — переносятся в IO_LIST_DEL
                // (полная копия строк IO_LIST: старое значение каждого поля остаётся в архиве)
                if (options.Mode == ImportMode.Replace)
                {
                    progress?.Report(new ImportProgress { Phase = $"Перенос строк в {Schema.DeletedTable}" });
                    report.MovedToDeleted = _repo.MoveAllToDeleted();
                    _log.Warn($"F138: режим «Заменить» — строк перенесено в {Schema.DeletedTable}: {report.MovedToDeleted}");
                }

                var rows = reader.ReadRows(options.SheetName, options.HeaderRow);
                report.RowsRead = rows.Count;
                progress?.Report(new ImportProgress
                {
                    Phase = options.WithAudit ? "Запись (данные + аудит)" : "Запись (данные)",
                    Processed = 0, Total = rows.Count
                });
                var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var insertedPoints = new List<IoPoint>(); // F147: добавленные строки — кандидаты на переименование
                var result = ProcessRows(options, mappings, active, rows, report, seenTags, insertedPoints, progress);

                // ===== F147: теги, перенесённые в архив (кандидаты на переименование) =====
                var missingTags = new List<string>();

                // ===== F2.11/F2.17: замена документов (мультивыбор — ревизии/вкладки) =====
                if (options.Mode == ImportMode.Upsert && options.ReplacedDocuments.Count > 0)
                {
                    progress?.Report(new ImportProgress
                    {
                        Phase = "Замена документов: пометка отсутствующих тегов",
                        Processed = rows.Count, Total = rows.Count
                    });
                    string newFile = Path.GetFileName(options.ExcelPath);
                    var replaced = _repo.MarkMissingTagsForDeletion(seenTags,
                        options.ReplacedDocuments, newFile, options.SheetName); // F139: + счётчики
                    var marked = replaced.Tags;
                    missingTags.AddRange(marked); // F147: полный список тегов, ушедших в архив
                    report.MarkedForDeletion = marked.Count;
                    report.MovedToDeleted += marked.Count; // F138: помеченные = перенесённые в IO_LIST_DEL
                    report.ReplaceScanned = replaced.Scanned; // F139: диагностика замены документов
                    report.Relined = replaced.Relined;
                    string docsOld = string.Join(", ", options.ReplacedDocuments.Select(d =>
                        d.Sheet == null ? $"«{d.FileName}» (без вкладки)" : $"«{d.FileName}» (вкладка «{d.Sheet}»)"));
                    // F139: документы выбраны, а сверено 0 строк — замена не нашла записи (несовпадение
                    // имени файла/вкладки). Раньше это был «тихий ноль»: ни предупреждения, ни переноса.
                    if (replaced.Scanned == 0)
                    {
                        string msg = $"Замена документов не нашла ни одной строки: документы [{docsOld}] " +
                                     "отсутствуют в таблице (проверьте имя файла и вкладки — пробелы и регистр " +
                                     "не важны, но имена должны совпадать)";
                        _log.Warn("F139: " + msg + $" — новые строки импортированы: {report.Inserted + report.Updated}");
                        report.Validation.Add(ErrCode.W009_ReplaceDocumentNotFound, msg, null, "REV_FileName");
                    }
                    foreach (var tag in marked)
                    {
                        _log.Warn($"Tag {tag}: отсутствует в новой версии файла {newFile} — перенесён в " +
                                  $"{Schema.DeletedTable} (данные сохранены, F138)");
                        report.Validation.Add(ErrCode.W004_MarkedForDeletion,
                            $"Тег документов [{docsOld}] отсутствует в новой версии файла {newFile} — " +
                            $"перенесён в {Schema.DeletedTable} (полная копия строки сохранена)",
                            tag, "REV_Description");
                    }
                    // F139: сводка замены — сверено/перенесено/перелиновано (видно в журнале и отчёте)
                    _log.Info($"F139: замена документов — {replaced.Summary}");
                }

                // ===== F147: переименование тегов — «удалённый ↔ добавленный» по связанным полям =====
                // Порог задан в настройках — пары применяются автоматически (склейка с сохранением ID);
                // порога нет — кандидаты возвращаются в отчёте, окно анализа открывает ImportViewModel.
                var renameSettings = options.TagRename;
                if (renameSettings != null && renameSettings.Enabled &&
                    insertedPoints.Count > 0 && missingTags.Count > 0)
                {
                    progress?.Report(new ImportProgress
                    {
                        Phase = "Переименование: сопоставление тегов",
                        Processed = rows.Count, Total = rows.Count
                    });
                    ApplyTagRename(insertedPoints, missingTags, report, renameSettings);
                }

                progress?.Report(new ImportProgress
                {
                    Phase = options.WithAudit ? "Фиксация (данные + аудит)" : "Фиксация (данные)",
                    Processed = rows.Count,
                    Total = rows.Count
                });
                _repo.EndSession(); // COMMIT данных + запись батча аудита
                progress?.Report(new ImportProgress
                {
                    Phase = "Готово",
                    Processed = rows.Count,
                    Total = rows.Count,
                    Inserted = report.Inserted,
                    Updated = report.Updated
                });
                _log.Info("Импорт завершён. " + report.Summary);
                return result;
            }
            catch (Exception ex)
            {
                report.Errors++;
                report.Validation.Add(ErrCode.E006_ExcelReadError, ex.Message);
                _log.Error($"Ошибка импорта: {ex.Message}");
                return report;
            }
            finally
            {
                _repo.AbortSession(); // после успешного EndSession — бездействует (ROLLBACK при ошибке)
                _repo.WriteAudit = previousAudit; // восстановление режима аудита
                _repo.AuditFields = previousFields; // F141: восстановление набора полей аудита
            }
        }

        /// <summary>F147: сопоставление удалённых и добавленных сигналов по связанным полям.
        /// Порог задан (настройки) — пары ≥ порога и однозначные склеиваются автоматически (старая
        /// строка получает новый тег и поля новой, ID сохраняется); порога нет — кандидаты попадают
        /// в отчёт, окно анализа открывает ImportViewModel. Сравниваются только замаппленные поля.</summary>
        private void ApplyTagRename(List<IoPoint> inserted, List<string> deletedTags,
            ImportReport report, TagRenameSettings settings)
        {
            var deleted = _repo.GetDeletedPointsForTags(deletedTags);
            var columns = TagRenameMatcher.ComparableColumns(report.MappedColumns);
            if (columns.Count == 0)
            {
                _log.Warn("F147: сопоставление переименований пропущено — нет замаппленных полей для сравнения");
                return;
            }
            report.TagRenameChecked = true;
            var candidates = TagRenameMatcher.Build(deleted, inserted, columns, settings);
            _log.Info($"F147: сопоставление переименований — удалённых строк: {deleted.Count}, " +
                      $"добавленных: {inserted.Count}, полей сравнения: {columns.Count}, " +
                      $"кандидатов: {candidates.Count} ({settings.Summary})");
            if (candidates.Count == 0) return;

            report.TagRenameAmbiguous = candidates.FindAll(c => c.IsAmbiguous).Count;

            // Порог не задан — решение принимает человек в окне анализа (пары уже отсортированы)
            if (!settings.AutoApply)
            {
                report.TagRenameCandidates.AddRange(candidates);
                string examples = string.Join(", ", candidates.Take(5).Select(c => c.ToString()));
                _log.Warn($"F147: порог не задан — кандидаты на переименование ожидают выбора: " +
                          $"{candidates.Count}" + (examples.Length > 0 ? $" ({examples})" : ""));
                return;
            }

            int threshold = settings.Percent!.Value;
            var accepted = candidates.FindAll(c => c.IsAutoApplicable(threshold, settings.Margin));
            report.TagRenameBelowThreshold = candidates.FindAll(c => c.CanApply && c.Percent < threshold).Count;
            if (accepted.Count == 0)
            {
                _log.Info($"F147: пар не применено — ни одна не достигла порога {threshold} % " +
                          $"(спорных: {report.TagRenameAmbiguous}, ниже порога: {report.TagRenameBelowThreshold})");
                return;
            }

            var mapped = new HashSet<string>(report.MappedColumns, StringComparer.OrdinalIgnoreCase);
            var applied = _repo.MergeRenamedTags(accepted.ConvertAll(c => c.ToPair()), mapped);
            report.TagRenamed = applied.Applied;
            // Строки вернулись из архива — перенос в IO_LIST_DEL по ним отменён
            report.MovedToDeleted = Math.Max(0, report.MovedToDeleted - applied.Applied);
            _log.Warn($"F147: автоматическое переименование (порог {threshold} %): {applied.Summary}" +
                      (report.TagRenameAmbiguous > 0 ? $"; спорных не применено: {report.TagRenameAmbiguous}" : ""));
        }


        /// <summary>Построчная обработка данных: очистка, автозаполнение, валидация, upsert + прогресс.
        /// seenTags — все уникальные теги файла (нужен замене документа F2.11);
        /// inserted — F147: добавленные строки (полные точки) для сопоставления переименований.</summary>
        private ImportReport ProcessRows(ImportOptions options, IReadOnlyList<ColumnMap> mappings,
            List<(string Column, int Index)> active,
            IReadOnlyList<ExcelRowData> rows, ImportReport report,
            HashSet<string> seenTags,
            List<IoPoint> inserted,
            IProgress<ImportProgress>? progress = null)
        {
            string phase = options.WithAudit ? "Запись (данные + аудит)" : "Запись (данные)";

            // F2.12: индекс ячейки Tag в строке — зачёркнутая ячейка Tag исключает всю строку
            int tagIndex = -1;
            foreach (var a in active)
                if (string.Equals(a.Column, "Tag", StringComparison.OrdinalIgnoreCase))
                { tagIndex = a.Index; break; }

            // Троттлинг: UI получает ≤10 обновлений/с (прогресс-бар + текущий тег), последняя строка — всегда.
            // Построчные отчёты дёргали UI-поток на каждой строке импорта.
            long lastReportMs = Environment.TickCount64;
            void ReportProgress(int processed, string? tag)
            {
                long now = Environment.TickCount64;
                if (processed < rows.Count && now - lastReportMs < 100) return;
                lastReportMs = now;
                progress?.Report(new ImportProgress
                {
                    Phase = phase,
                    Processed = processed,
                    Total = rows.Count,
                    Inserted = report.Inserted,
                    Updated = report.Updated,
                    CurrentTag = tag
                });
            }

            // F2.10: множество замаппленных колонок — upsert сравнивает только их,
            // чтобы немаппленные колонки Excel (null) не затирали поля БД.
            // Code заполняется программой (RowNumber-1) — сравниваем всегда.
            var mappedCols = new HashSet<string>(
                active.Select(a => a.Column), StringComparer.OrdinalIgnoreCase)
            {
                "Code"
            };
            report.MappedColumns.AddRange(mappedCols); // F147: набор сравнения переименований

            // F2.12: итоговый перечень зачёркнутых тегов — в журнал по завершении
            var struckTags = new List<string>();

            // ===== F2.17: первый проход — частота тегов в файле =====
            // Массовый маркер (повтор ≥ MassMarkerThreshold раз) — служебная заглушка: строка не пишется
            // ни в IO_LIST, ни в IO_LIST_DublicateTag. Обычный повтор — строка пишется (upsert, не
            // пропускается), а все копии тега (включая первую) копируются в IO_LIST_DublicateTag.
            const int MassMarkerThreshold = 10;
            var tagFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (tagIndex >= 0)
            {
                foreach (var row in rows)
                {
                    if (IsSeparatorRow(row.Cells)) continue;
                    if (row.IsStruck(tagIndex)) continue; // зачёркнутая строка в импорт не идёт (F2.12)
                    string? key = TagParser.CleanWhitespace(row.Cell(tagIndex)); // нормализация как в цикле (F2.15)
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    tagFreq[key] = tagFreq.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }
            var dupReported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // F9.1: теги, для которых в этой сессии импорта уже записано задвоение между документами
            // (один тег — одна запись Duplicate, даже если встречается несколько раз)
            var dupOtherDocReported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int d = 0; d < rows.Count; d++)
            {
                var row = rows[d];
                int excelRow = options.HeaderRow + 1 + d;

                // F2.3 — строки-разделители (все ячейки «-») не импортируются
                if (IsSeparatorRow(row.Cells)) { report.SeparatorsSkipped++; ReportProgress(d + 1, null); continue; }

                // ===== F2.12: ячейка Tag зачёркнута → строка исключена из проекта =====
                // Не в БД и НЕ в seenTags — при замене документа (F2.11) пометится как отсутствующий.
                if (tagIndex >= 0 && row.IsStruck(tagIndex))
                {
                    report.StruckThroughSkipped++;
                    string struckTag = row.Cell(tagIndex)?.Trim() ?? "";
                    report.Validation.Add(ErrCode.W005_StruckThroughRow,
                        $"Строка зачёркнута в Excel — не импортирована" +
                        (struckTag.Length > 0 ? $" (Tag={struckTag})" : ""),
                        struckTag.Length > 0 ? struckTag : null, "Tag", excelRow);
                    _log.Warn($"Строка {excelRow}: зачёркнута ячейка Tag" +
                              (struckTag.Length > 0 ? $" ({struckTag})" : "") +
                              " — строка исключена из импорта (F2.12)");
                    if (struckTag.Length > 0) struckTags.Add(struckTag);
                    ReportProgress(d + 1, struckTag.Length > 0 ? struckTag : null);
                    continue;
                }

                var point = new IoPoint();
                foreach (var (column, index) in active)
                    if (index < row.Cells.Count)
                    {
                        // F2.12: зачёркнутая ячейка = значение отменено автором → пусто (NULL)
                        object? val = row.IsStruck(index) ? null : row.Cells[index];
                        // F2.3: «-» в ячейке означает отсутствие значения → NULL
                        if (val is string s && s.Trim() == "-") val = null;
                        FieldRegistry.SetValue(point, column, val);
                    }

                // ===== F2.15: очистка Tag от пробельных символов (в т.ч. NBSP \u00A0) =====
                // до TagParser.Fill (PTag_* считаются из чистого Tag), валидации и upsert
                string? rawTag = point.Identification.Tag;
                string? cleanTag = TagParser.CleanWhitespace(rawTag);
                if (!string.Equals(rawTag, cleanTag, StringComparison.Ordinal))
                {
                    point.Identification.Tag = cleanTag;
                    report.Validation.Add(ErrCode.W006_TagCleaned,
                        $"Из Tag удалены пробельные символы: «{rawTag}» → «{cleanTag ?? ""}»",
                        cleanTag, "Tag", excelRow);
                    _log.Warn($"Строка {excelRow}: Tag очищен от пробелов: «{rawTag}» → «{cleanTag ?? ""}» (F2.15)");
                    if (options.WithAudit)
                        _repo.RecordTagCleanedAudit(rawTag, cleanTag,
                            Path.GetFileName(options.ExcelPath), options.SheetName,
                            point.Identification.System); // красный аудит TagCleaned (F2.15)
                }

                // ===== Автозаполнение (Б8 п.9, ТЗ F2.5) =====
                TagParser.Fill(point);                       // PTag_* — из Tag
                point.Revision ??= new Revision();
                point.Revision.FileName = Path.GetFileName(options.ExcelPath);
                point.Revision.Sheet = options.SheetName;         // F2.16: документ = файл + вкладка
                point.Revision.RowNumber = excelRow;         // № строки Excel, где Tag
                point.Revision.Author = AuditService.CurrentUser;
                if (!active.Any(a => string.Equals(a.Column, "Code", StringComparison.OrdinalIgnoreCase)))
                    point.Identification.Code = excelRow - 1; // Code = RowNumber - 1

                // Пустой Tag (F5.1)
                if (string.IsNullOrWhiteSpace(point.Tag))
                {
                    report.Errors++;
                    report.Validation.Add(ErrCode.E002_EmptyTag,
                        "Пустое значение обязательного поля Tag", null, "Tag", excelRow);
                    _log.Error($"Строка {excelRow}: пустой Tag — строка пропущена");
                    ReportProgress(d + 1, null);
                    continue;
                }

                // ===== F2.17: повторы тегов внутри файла (E005 больше не блокирует строку) =====
                string tagKey = point.Tag!.Trim();
                tagFreq.TryGetValue(tagKey, out int freq);
                if (freq >= MassMarkerThreshold)
                {
                    // Массовый маркер/заглушка — не записывается вовсе (ни в IO_LIST, ни в копии)
                    report.Errors++;
                    report.MassMarkersSkipped++;
                    report.Validation.Add(ErrCode.E005_DuplicateTagInFile,
                        $"Массовый маркер: тег повторяется в файле {freq} раз (≥{MassMarkerThreshold}) — служебная заглушка, строка не записана",
                        point.Tag, "Tag", excelRow);
                    _log.Error($"Строка {excelRow}: тег {point.Tag} встречается в файле {freq} раз — массовый маркер, строка пропущена");
                    ReportProgress(d + 1, point.Tag);
                    continue;
                }

                // Все уникальные теги файла — для замены документов (F2.11); повтор НЕ пропускает строку
                seenTags.Add(point.Tag!);
                bool duplicateInFile = freq >= 2;
                if (duplicateInFile && dupReported.Add(point.Tag!))
                {
                    // F2.17: строка с повтором пишется (upsert), все копии тега → IO_LIST_DublicateTag
                    report.Validation.Add(ErrCode.W007_DuplicateTagRecorded,
                        $"Повтор тега в файле ({freq} раз): строка записана, все копии продублированы в {Schema.DuplicateTable}",
                        point.Tag, "Tag", excelRow);
                    _log.Warn($"Строка {excelRow}: повтор тега {point.Tag} ({freq} раз) — строка записана, копии → {Schema.DuplicateTable} (F2.17)");
                }

                // Валидация F5: предупреждения и E003 (иерархия уставок) НЕ блокируют — строка пишется;
                // прочие ошибки (E002/E004/E005...) — строка не записывается.
                var validation = _validator.Validate(point, excelRow);
                report.Validation.Items.AddRange(validation.Items);
                // Гарантия журнала (Задание п.8): каждая критическая ошибка валидации — в журнал
                // немедленно и всегда, даже при выключенной галочке «Импорт с аудитом» (журнал от WriteAudit не зависит)
                foreach (var err in validation.Errors)
                    _log.Error($"Строка {excelRow} (Tag={point.Tag}): {err.Code}: {err.Message}");
                bool blocking = validation.Errors.Any(e => e.Code != ErrCode.E003_AlarmHierarchy);
                if (blocking)
                {
                    report.Errors++;
                    _log.Error($"Строка {excelRow} (Tag={point.Tag}): ошибки валидации — не записана");
                    ReportProgress(d + 1, point.Tag);
                    continue;
                }

                // Upsert по Tag (F2.7/F2.8): вставка / частичное обновление / без изменений / конфликт
                var result = _repo.Upsert(point, mappedCols);

                // ===== F9.1: задвоение тега между документами =====
                // Тег уже существует в БД из другого документа (файл + вкладка), а импортируется
                // из текущего — равноправная запись аудита Duplicate (жёлтым) + W008 + журнал.
                // Замена документов (F2.11/F2.16) — штатное перенесение, не задвоение.
                if ((result.Outcome is UpsertOutcome.Updated or UpsertOutcome.Unchanged) &&
                    !string.IsNullOrWhiteSpace(result.ExistingFileName) &&
                    !IsSameDocument(result.ExistingFileName, result.ExistingSheet,
                        point.Revision?.FileName, point.Revision?.Sheet) &&
                    !IsReplacedDocument(options, result.ExistingFileName, result.ExistingSheet) &&
                    dupOtherDocReported.Add(point.Tag!))
                {
                    report.DuplicatesOtherDoc++;
                    _repo.RecordDuplicateTagAudit(point.Tag,
                        result.ExistingFileName, result.ExistingSheet,
                        point.Revision?.FileName, point.Revision?.Sheet,
                        point.Identification.System);
                    report.Validation.Add(ErrCode.W008_DuplicateTagOtherDoc,
                        $"Тег уже существует в БД из другого документа «{result.ExistingFileName}»" +
                        (string.IsNullOrWhiteSpace(result.ExistingSheet) ? "" : $" :: «{result.ExistingSheet}»") +
                        " — задвоение записано в историю (Duplicate)",
                        point.Tag, "Tag", excelRow);
                    _log.Warn($"Строка {excelRow}: Tag {point.Tag} — задвоение между документами " +
                              $"(БД: «{result.ExistingFileName}»; импорт: «{point.Revision?.FileName}») — аудит Duplicate (F9.1)");
                }

                switch (result.Outcome)
                {
                    case UpsertOutcome.Inserted:
                        report.Inserted++;
                        inserted.Add(point); // F147: добавленная строка — кандидат на переименование
                        break;
                    case UpsertOutcome.Updated:
                        report.Updated++;
                        break;
                    case UpsertOutcome.Unchanged:
                        report.Unchanged++;
                        break;
                    case UpsertOutcome.Conflict:
                        report.Conflicts++;
                        report.Errors++;
                        report.Validation.Add(ErrCode.E009_TagConflict,
                            $"Конфликт System/Plant — строка игнорирована (БД: {result.OldIdentity}; Excel: {result.NewIdentity})",
                            point.Tag, "System/Plant", excelRow);
                        // Гарантия журнала: критическая ошибка — в журнал всегда, с кодом E009
                        _log.Error($"Строка {excelRow} (Tag={point.Tag}): E009: конфликт System/Plant — строка игнорирована (БД: {result.OldIdentity}; Excel: {result.NewIdentity})");
                        break;
                }
                if (result.IdentityNotChecked)
                    report.Validation.Add(ErrCode.W003_IdentityNotChecked,
                        "System/Plant не задан в импортируемых данных — проверка идентичности пропущена",
                        point.Tag, "System/Plant", excelRow);

                // F2.17: каждая строка с повторяющимся тегом (включая первую) копируется в
                // IO_LIST_DublicateTag — кроме конфликтов E009 (строка не записана в IO_LIST)
                if (duplicateInFile && result.Outcome != UpsertOutcome.Conflict)
                {
                    _repo.InsertDuplicate(point);
                    report.DuplicateCopies++;
                }
                ReportProgress(d + 1, point.Tag);
            }

            // F2.12: итоговый перечень зачёркнутых тегов — журнал (жёлтым, как предупреждение)
            if (struckTags.Count > 0)
                _log.Warn($"Зачёркнуты в Excel и пропущены (F2.12): {struckTags.Count} — {string.Join(", ", struckTags)}");

            return report;
        }

        /// <summary>Строка-разделитель: все непустые ячейки равны «-».</summary>
        private static bool IsSeparatorRow(IReadOnlyList<string?> cells) =>
            cells.All(c => string.IsNullOrWhiteSpace(c) || c.Trim() == "-") &&
            cells.Any(c => !string.IsNullOrWhiteSpace(c));

        /// <summary>F9.1/F139: один и тот же документ (файл + вкладка) — сравнение через DocumentRef:
        /// пробелы по краям (в т.ч. NBSP) и регистр не важны.</summary>
        private static bool IsSameDocument(string? file1, string? sheet1, string? file2, string? sheet2) =>
            DocumentRef.Same(file1, sheet1, file2, sheet2);

        /// <summary>F9.1/F139: документ записи входит в список заменяемых (F2.11) — при замене документов
        /// перенос записей штатный, задвоением не считается. Документ сравнивается через DocumentRef
        /// (« SIS-EN» в БД = «SIS-EN» из файла).</summary>
        private static bool IsReplacedDocument(ImportOptions options, string? fileName, string? sheet) =>
            options.ReplacedDocuments.Any(d => DocumentRef.Same(d.FileName, d.Sheet, fileName, sheet));
    }
}
