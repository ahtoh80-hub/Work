using System;
using System.Collections.Generic;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>Уровень события журнала (Задание п.8: белый — норма, жёлтый — предупреждение, красный — ошибка).</summary>
    public enum LogLevel
    {
        Info,
        Warning,
        Error
    }

    /// <summary>Запись журнала событий.</summary>
    public class LogEntry
    {
        public DateTime Time { get; init; } = DateTime.Now;
        public LogLevel Level { get; init; }
        public string Message { get; init; } = string.Empty;

        public override string ToString() => $"[{Time:HH:mm:ss}] {Message}";
    }

    /// <summary>Журнал событий приложения.</summary>
    public interface IEventLogger
    {
        /// <summary>Все записи журнала.</summary>
        IReadOnlyList<LogEntry> Entries { get; }

        /// <summary>Событие добавления записи (для подписки UI).</summary>
        event Action<LogEntry>? EntryAdded;

        void Info(string message);
        void Warn(string message);
        void Error(string message);
        void Clear();
    }

    /// <summary>Чтение Excel (ClosedXML): листы, строки, заголовки.</summary>
    public interface IExcelReader : IDisposable
    {
        /// <summary>Список вкладок (листов) файла.</summary>
        IReadOnlyList<string> GetSheetNames();

        /// <summary>Заголовки выбранного листа (строка HeaderRow, первая строка — названия колонок).</summary>
        IReadOnlyList<string> GetHeaders(string sheetName, int headerRow);

        /// <summary>Строки данных листа начиная со следующей после заголовка (F2.12: со значениями + признаками зачёркивания).</summary>
        IReadOnlyList<ExcelRowData> ReadRows(string sheetName, int headerRow);

        /// <summary>Реальный номер строки Excel для индекса строки данных (0-based) с учётом HeaderRow.</summary>
        int GetExcelRowNumber(string sheetName, int headerRow, int dataIndex);
    }

    /// <summary>Создание/инспекция таблиц Access (ТЗ F1).</summary>
    public interface ITableCreator
    {
        bool DatabaseExists();
        void CreateDatabase();
        IReadOnlyList<string> GetTableNames();
        bool TableExists(string tableName);
        void CreateDataTable(string tableName);
        IReadOnlyList<string> GetColumns(string tableName);
    }

    /// <summary>Репозиторий таблицы IO_LIST (OleDb/ACE): CRUD и поиск (ТЗ F3/F4).</summary>
    public interface IIOListRepository
    {
        string TableName { get; set; }

        /// <summary>Прочитать все записи.</summary>
        List<IoPoint> GetAll();

        /// <summary>Точная выборка по тегу.</summary>
        IoPoint? GetByTag(string tag);

        /// <summary>Подстрочный поиск (F3.3).</summary>
        List<IoPoint> Search(string term);

        /// <summary>Фильтр по системе (F3.4; значение System произвольное — DCS, РСУ, ПСБ и т.п.; точное совпадение без учёта регистра).</summary>
        List<IoPoint> GetBySystem(string system);

        /// <summary>Уникальные непустые значения System в таблице — для списка фильтра главного окна (F3.4).</summary>
        List<string> GetSystems();

        /// <summary>Количество записей.</summary>
        int Count();

        /// <summary>Вставка новой записи (возвращает ID). Аудит: INSERT.</summary>
        long Insert(IoPoint p);

        /// <summary>Обновление по ID. Аудит: UPDATE «старое → новое». Возвращает число изменённых полей
        /// (0 — без изменений; вызывающий может игнорировать).</summary>
        int Update(IoPoint p);

        /// <summary>Удаление по ID. Аудит: DELETE.</summary>
        void Delete(long id);

        /// <summary>Upsert по Tag (F2.7/F2.8): вставка / частичное обновление / без изменений / конфликт System+Plant.
        /// mappedColumns — колонки, замаппленные из Excel (F2.10): сравнение идёт только по ним,
        /// чтобы немаппленные колонки (null) не затирали поля БД. null — сравнивать все (ручные операции).</summary>
        UpsertResult Upsert(IoPoint p, IReadOnlySet<string>? mappedColumns = null);

        /// <summary>Писать ли изменения в аудит (галочка «Импорт с аудитом» F2.7; ручные операции — всегда true).</summary>
        bool WriteAudit { get; set; }

        /// <summary>F141: набор полей, участвующих в аудите («Поля аудита…»). null — не настроено:
        /// в историю пишутся все поля (прежнее поведение). Данные пишутся полностью всегда —
        /// фильтр влияет только на записи IO_LIST_Audit.</summary>
        AuditFieldSet? AuditFields { get; set; }

        /// <summary>Очистка таблицы (режим «Заменить»; ручная операция «Очистить таблицу»).
        /// Импорт режима «Заменить» использует MoveAllToDeleted (F138) — данные сохраняются.</summary>
        void Clear();

        /// <summary>F138: перенос ВСЕХ строк таблицы в IO_LIST_DEL (режим «Заменить»): полная копия
        /// строки (все колонки + ID) в таблицу-архив, затем DELETE из целевой таблицы — в одной
        /// транзакции (внутри сессии импорта — в её транзакции). Возвращает число перенесённых строк.
        /// Данные не теряются: старые значения остаются в IO_LIST_DEL (полная копия структуры IO_LIST).</summary>
        int MoveAllToDeleted();

        /// <summary>F138: перенос строк с указанными ID в IO_LIST_DEL (полная копия + DELETE из
        /// целевой таблицы). Возвращает теги перенесённых строк; ID, которых уже нет, пропускаются.</summary>
        List<string> MoveIdsToDeleted(IReadOnlyCollection<long> ids);

        /// <summary>F140: строки архива IO_LIST_DEL по фильтру (новые первыми) — для окна «Архив
        /// удалённых сигналов». Возвращаются поля отображения; полная копия строки остаётся в архиве.</summary>
        List<DeletedPointRow> GetDeleted(DeletedFilter? filter = null);

        /// <summary>F140: количество строк архива IO_LIST_DEL по фильтру (для статуса окна).</summary>
        int CountDeleted(DeletedFilter? filter = null);

        /// <summary>F140: восстановление строк архива обратно в таблицу — обратный перенос F138:
        /// INSERT в целевую таблицу + DELETE из IO_LIST_DEL в одной транзакции. Строка другой таблицы
        /// (SRC_Table) не восстанавливается; существующий тег не дублируется (уникальный индекс Tag);
        /// исходный ID сохраняется, если свободен. Аудит: действие Restore.</summary>
        RestoreResult RestoreIdsFromDeleted(IReadOnlyCollection<long> ids);

        /// <summary>F147: полные строки архива IO_LIST_DEL для указанных тегов — только строки этой
        /// таблицы (SRC_Table), по каждому тегу последняя запись (максимальный ID). ID строки — ID
        /// записи архива (по нему выполняется склейка), исходный ID удалённой строки хранится в
        /// SRC_ID и восстанавливается применяющей парой. Нужны для сопоставления переименованных
        /// сигналов: сравнение идёт по связанным полям строк.</summary>
        List<IoPoint> GetDeletedPointsForTags(IReadOnlyCollection<string> tags);

        /// <summary>F147: склейка пар «переименованный тег» (решение B — сохранение ID): новая
        /// вставленная строка удаляется, старая возвращается (из архива IO_LIST_DEL либо обновляется
        /// на месте) с новым тегом и полями новой строки по mappedColumns; ID старой строки
        /// сохраняется, поля вне файла (M_*, CBL_*, EQP_*, ручные) остаются у старой строки.
        /// Аудит: TagRenamed (OldValue → NewValue + MatchPercent), Update по отличающимся полям,
        /// Restore (строка вернулась из архива) и Delete поглощённой новой строки.
        /// mappedColumns = null — переносятся все колонки данных (кроме Tag и авто-полей).
        /// Работает в сессии импорта (F2.9) и вне неё (одна транзакция).</summary>
        TagRenameApplyResult MergeRenamedTags(IReadOnlyList<TagRenamePair> pairs,
            IReadOnlySet<string>? mappedColumns);

        /// <summary>F2.11/F2.16: список документов таблицы — пары (файл, вкладка), DISTINCT непустых
        /// REV_FileName (+ REV_Sheet) — для диалога «взамен какого». Документ = файл + вкладка.</summary>
        List<(string FileName, string? Sheet)> GetDocuments();

        /// <summary>F2.11/F2.16/F2.17 + F138/F139: замена документов (мультивыбор — ревизии/вкладки). Теги
        /// каждого документа replacedDocs (пары файл + вкладка), отсутствующие в tagsInFile (новая
        /// вкладка файла), получают причину в REV_Description («Удаляются, отсутствуют в последней
        /// версии файла …») + аудит MarkedDelete и ПЕРЕНОСЯТСЯ в IO_LIST_DEL (полная копия строки:
        /// все колонки + ID, затем DELETE из целевой таблицы) — безвозвратного удаления нет, старые
        /// данные остаются в архиве. Выжившие теги (есть в новом файле) переносятся на новый документ
        /// (REV_FileName = newFileName, REV_Sheet = newSheet) + аудит Update с реальным прежним
        /// документом записи в OldValue. Записи, уже принадлежащие новому документу, не переносятся
        /// (идемпотентность повторного импорта). Sheet: null — документ без вкладки.
        /// F139: документ сравнивается через DocumentRef — пробелы по краям и регистр не важны
        /// (вкладка « SIS-EN» в БД соответствует «SIS-EN» из файла), отбор строк идёт в памяти.
        /// Возвращает ReplaceDocumentResult: перенесённые теги + счётчики сверено/перелиновано
        /// (Scanned = 0 при выбранных документах — диагностическое предупреждение W009 у импорта).
        /// Работает внутри сессии импорта (F2.9).</summary>
        ReplaceDocumentResult MarkMissingTagsForDeletion(IReadOnlySet<string> tagsInFile,
            IReadOnlyList<(string FileName, string? Sheet)> replacedDocs, string newFileName, string? newSheet);

        /// <summary>F2.17: копия строки в IO_LIST_DublicateTag (структура = IO_LIST, без уникального индекса
        /// Tag — таблица хранит все копии повторяющихся тегов). Аудит не пишется (архив копий).
        /// Работает внутри сессии импорта (F2.9).</summary>
        void InsertDuplicate(IoPoint p);

        /// <summary>F2.15: запись аудита TagCleaned (из значения Tag удалены пробельные символы) —
        /// действие отображается красным в окне истории. Контекст: документ (файл + вкладка) и система.</summary>
        void RecordTagCleanedAudit(string? oldTag, string? newTag, string? fileName, string? sheet, string? system);

        /// <summary>F9.1: запись аудита Duplicate — задвоение тега между документами (тег уже в БД из другого
        /// документа). Равноправная запись истории (как Insert/Update), отображается жёлтым.
        /// oldFileName/oldSheet — прежний документ записи, newFileName/newSheet — инициирующий документ.</summary>
        void RecordDuplicateTagAudit(string? tag, string? oldFileName, string? oldSheet,
            string? newFileName, string? newSheet, string? system);

        /// <summary>Начать сессию массовой записи: одно соединение + одна транзакция + батч аудита (F2.9). Для импорта.</summary>
        void BeginSession();

        /// <summary>Завершить сессию: COMMIT данных и запись батча аудита. Идемпотентно.</summary>
        void EndSession();

        /// <summary>Отменить сессию: ROLLBACK данных и отброс батча аудита. Идемпотентно.</summary>
        void AbortSession();
    }

    /// <summary>История изменений (ТЗ F7).</summary>
    public interface IAuditService
    {
        /// <summary>F9.9: глобальный переключатель аудита. При выключении записи в IO_LIST_Audit
        /// не выполняются — изменения фиксируются в журнале событий минимально (только имена
        /// затронутых Tag). По умолчанию включён.</summary>
        bool Enabled { get; set; }

        /// <summary>F141: набор полей, участвующих в аудите импорта. null — не настроено (все поля).
        /// Служебные события аудита фильтром не отключаются.</summary>
        AuditFieldSet? Fields { get; set; }

        /// <summary>Записать одно изменение. fileName/sheet (REV_FileName/REV_Sheet) и system (System) —
        /// F7.6/F7.7: контекст изменения (из какого документа — файл+вкладка, по какой системе);
        /// null — контекст неизвестен. matchPercent — F147: процент совпадения пары
        /// «переименование тега» (пишется в колонку MatchPercent, NULL у прочих записей).</summary>
        void Record(string tableName, string? tag, AuditAction action, string field, string? oldValue, string? newValue,
                    string? fileName = null, string? system = null, string? sheet = null, int? matchPercent = null);

        /// <summary>Выборка истории с фильтрами: Tag (подстрока), поле, документ (REV_FileName, подстрока),
        /// система (System, подстрока), период (F7.6); sheet — фильтр по вкладке-источнику (REV_Sheet, F7.7).</summary>
        List<AuditRecord> GetHistory(string? tag = null, string? field = null,
                                     string? fileName = null, string? system = null,
                                     DateTime? from = null, DateTime? to = null,
                                     string? sheet = null);

        /// <summary>Агрегат истории для отчёта «Формирование отчёта» (F7.8): количество изменений по комбинации
        /// «документ (REV_FileName + REV_Sheet) → поле (FieldName) → действие (ChangeAction)» — SQL GROUP BY
        /// на стороне Access, без ограничения на количество записей. Фильтры — те же, что у GetHistory.</summary>
        List<AuditSummary> GetSummary(string? tag = null, string? field = null,
                                      string? fileName = null, string? system = null,
                                      DateTime? from = null, DateTime? to = null,
                                      string? sheet = null);

        /// <summary>Начать пакет: Record() буферизуется в памяти без обращений к БД (F2.9).</summary>
        void BeginBatch();

        /// <summary>Записать буфер одним соединением и одной транзакцией. Идемпотентно.</summary>
        void EndBatch();

        /// <summary>Отменить пакет: очистить буфер (данные ещё не писались).</summary>
        void DiscardBatch();
    }

    /// <summary>Валидация данных импорта (ТЗ F5).</summary>
    public interface IValidator
    {
        ValidationReport Validate(IoPoint p, int? rowNumber = null);
        ValidationReport ValidateBatch(IEnumerable<IoPoint> items);
    }

    /// <summary>Выгрузка данных/истории в Excel (ТЗ F7.3).</summary>
    public interface IExcelExportService
    {
        void ExportAudit(IEnumerable<AuditRecord> rows, string filePath);

        /// <summary>F7.8: экспорт отчёта «Формирование отчёта» (сводка по документам и ячейкам) с условием отбора.</summary>
        void ExportAuditReport(IEnumerable<AuditReportRow> rows, string filterText, string filePath);
        /// <summary>F146: выгрузка аудита по полям — лист «Сводка» («поле — количество изменений»
        /// одной многострочной ячейкой + таблица со ссылками) и по вкладке на каждое поле.
        /// Имя файла по умолчанию — «источник_Audit.xlsx» (см. AuditFieldExport.BuildFileName).</summary>
        AuditFieldExportResult ExportAuditByFields(IEnumerable<AuditRecord> rows,
                                                   string sourceName, string filterText, string filePath);



        void ExportPoints(IEnumerable<IoPoint> rows, string filePath);
    }

    /// <summary>Резервное копирование таблицы с датой в имени (Задание п.5).</summary>
    public interface IBackupService
    {
        /// <summary>Копирует данные таблицы в новую таблицу с суффиксом даты. Возвращает имя таблицы-копии.</summary>
        string BackupTable(string tableName);
    }
}
