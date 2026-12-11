using System;
using System.Collections.Generic;

namespace IO_PJT.Models
{
    /// <summary>Система кодов ошибок валидации (Задание п.3).</summary>
    public enum ErrCode
    {
        /// <summary>Нет привязки обязательного поля Tag.</summary>
        E001_MissingTagMapping = 1,
        /// <summary>Пустое значение Tag в строке.</summary>
        E002_EmptyTag = 2,
        /// <summary>Нарушение иерархии уставок LL2≤LL≤L≤H≤HH≤HH2 — НЕ блокирует импорт: строка записывается, ошибка попадает в отчёт.</summary>
        E003_AlarmHierarchy = 3,
        /// <summary>Нарушение диапазона Range_MIN &lt; Range_MAX.</summary>
        E004_RangeOrder = 4,
        /// <summary>Значение шкалы/уставки не конвертируется в число (предупреждение).</summary>
        W001_NotNumeric = 101,
        /// <summary>Неизвестная колонка Excel / отсутствует в таблице (предупреждение).</summary>
        W002_UnmappedColumn = 102,
        /// <summary>Повтор тега внутри одного Excel-файла.</summary>
        E005_DuplicateTagInFile = 5,
        /// <summary>Ошибка чтения файла Excel.</summary>
        E006_ExcelReadError = 6,
        /// <summary>Ошибка доступа к базе Access.</summary>
        E007_AccessError = 7,
        /// <summary>Колонка таблицы привязана к двум колонкам Excel (нарушение 1:1).</summary>
        E008_DuplicateBinding = 8,
        /// <summary>Конфликт идентичности: Tag существует с другими System/Plant — строка игнорируется.</summary>
        E009_TagConflict = 9,
        /// <summary>System/Plant не задан в данных — проверка идентичности пропущена (предупреждение).</summary>
        W003_IdentityNotChecked = 103,
        /// <summary>F2.11/F138: тег заменяемого документа отсутствует в новой версии файла — перенесён
        /// в IO_LIST_DEL (причина записана в REV_Description; полная копия строки сохранена, предупреждение).</summary>
        W004_MarkedForDeletion = 104,
        /// <summary>F2.12: строка зачёркнута в Excel — пропущена при импорте
        /// (ячейка Tag зачёркнута → вся строка не импортируется; предупреждение).</summary>
        W005_StruckThroughRow = 105,
        /// <summary>F2.15: из Tag удалены пробельные символы (включая NBSP) — значение нормализовано
        /// перед записью; в аудит пишется действие TagCleaned (предупреждение).</summary>
        W006_TagCleaned = 106,
        /// <summary>F2.17: повтор тега внутри файла — строка записана (upsert), все копии тега
        /// продублированы в IO_LIST_DublicateTag; E005 больше не блокирует строку (предупреждение).
        /// Массовый повтор (≥10 раз — служебный маркер) по-прежнему блокируется кодом E005.</summary>
        W007_DuplicateTagRecorded = 107,
        /// <summary>F9.1: задвоение тега между документами — тег уже существует в БД из другого
        /// документа (файл + вкладка); в аудит записана равноправная запись Duplicate (жёлтым).</summary>
        W008_DuplicateTagOtherDoc = 108,
        /// <summary>F139: выбраны заменяемые документы, но в таблице не нашлось ни одной строки этих
        /// документов — замена ничего не пометила и не перенесла (обычно несовпадение имени файла/
        /// вкладки). Диагностическое предупреждение вместо «тихого нуля»: новые строки импортированы,
        /// старые остались в IO_LIST как есть.</summary>
        W009_ReplaceDocumentNotFound = 109
    }

    /// <summary>Одна ошибка/предупреждение валидации с указанием Tag и поля.</summary>
    public class ValidationError
    {
        /// <summary>Код ошибки.</summary>
        public ErrCode Code { get; set; }

        /// <summary>Тип: ошибка или предупреждение.</summary>
        public bool IsWarning => (int)Code >= 100;

        /// <summary>Тег записи (если известен).</summary>
        public string? Tag { get; set; }

        /// <summary>Имя поля/колонки.</summary>
        public string? Field { get; set; }

        /// <summary>Номер строки Excel (если известен).</summary>
        public int? RowNumber { get; set; }

        /// <summary>Сообщение для пользователя.</summary>
        public string Message { get; set; } = string.Empty;

        public override string ToString() =>
            $"{Code}: {Message}" + (Tag != null ? $" [Tag={Tag}]" : "") +
            (RowNumber != null ? $" (строка {RowNumber})" : "");
    }

    /// <summary>Результат валидации — список ошибок и предупреждений (F5).</summary>
    public class ValidationReport
    {
        public List<ValidationError> Items { get; } = new();

        /// <summary>Ошибки (без предупреждений).</summary>
        public IEnumerable<ValidationError> Errors
        {
            get { foreach (var i in Items) if (!i.IsWarning) yield return i; }
        }

        /// <summary>Предупреждения.</summary>
        public IEnumerable<ValidationError> Warnings
        {
            get { foreach (var i in Items) if (i.IsWarning) yield return i; }
        }

        public bool HasErrors => Items.Exists(i => !i.IsWarning);

        public void Add(ErrCode code, string message, string? tag = null, string? field = null, int? row = null) =>
            Items.Add(new ValidationError { Code = code, Message = message, Tag = tag, Field = field, RowNumber = row });
    }

    /// <summary>Отчёт по импорту (ТЗ F2.6).</summary>
    public class ImportReport
    {
        /// <summary>Считано строк данных (без разделителей и заголовка).</summary>
        public int RowsRead { get; set; }

        /// <summary>Вставлено новых записей.</summary>
        public int Inserted { get; set; }

        /// <summary>Обновлено существующих записей (upsert).</summary>
        public int Updated { get; set; }

        /// <summary>Пропущено строк-разделителей (полностью из «-»).</summary>
        public int SeparatorsSkipped { get; set; }

        /// <summary>Строк с ошибками (не импортированы).</summary>
        public int Errors { get; set; }

        /// <summary>Результаты валидации.</summary>
        public ValidationReport Validation { get; } = new();

        /// <summary>Строк без изменений (не было ни UPDATE, ни записи в аудит — F2.8).</summary>
        public int Unchanged { get; set; }

        /// <summary>Конфликтов идентичности System/Plant — строки проигнорированы (E009).</summary>
        public int Conflicts { get; set; }

        /// <summary>F2.11/F138: помечено к удалению тегов заменяемого документа (отсутствуют в новой
        /// версии файла) — все они перенесены в IO_LIST_DEL (полная копия строки), в IO_LIST их нет.</summary>
        public int MarkedForDeletion { get; set; }

        /// <summary>F138: строк перенесено в IO_LIST_DEL (полная копия структуры IO_LIST): помеченные
        /// при замене документов + все строки режима «Заменить». Старые данные остаются в архиве.</summary>
        public int MovedToDeleted { get; set; }

        /// <summary>F139: строк документов-заменителей сверено с новой версией файла (кандидаты на
        /// перенос/перелиновку). 0 при выбранных документах — замена не нашла записи (W009).</summary>
        public int ReplaceScanned { get; set; }

        /// <summary>F139: строк перелиновано на новый документ (выжившие теги, F2.16).</summary>
        public int Relined { get; set; }

        /// <summary>F2.17: записано копий повторяющихся тегов в IO_LIST_DublicateTag
        /// (все строки с повторяющимся тегом, включая первую).</summary>
        public int DuplicateCopies { get; set; }

        /// <summary>F2.17: пропущено строк с массовым маркером-тегом (повтор ≥10 раз в файле).</summary>
        public int MassMarkersSkipped { get; set; }

        /// <summary>F2.12: пропущено строк с зачёркнутой ячейкой Tag (вся строка не импортируется).</summary>
        public int StruckThroughSkipped { get; set; }

        /// <summary>F9.1: задвоений тега между документами (тег уже существовал в БД из другого документа) —
        /// каждое зафиксировано равноправной записью аудита Duplicate (жёлтым).</summary>
        public int DuplicatesOtherDoc { get; set; }

        /// <summary>F147: колонки, замаппленные из Excel этим импортом — набор сравнения для
        /// сопоставления переименованных тегов (немаппленные поля новой строки пусты).</summary>
        public List<string> MappedColumns { get; } = new();

        /// <summary>F147: сопоставление переименований выполнялось (были и удалённые, и добавленные).</summary>
        public bool TagRenameChecked { get; set; }

        /// <summary>F147: переименовано тегов (пары применены: старая строка возвращена с новым
        /// тегом и полями новой, ID сохранён).</summary>
        public int TagRenamed { get; set; }

        /// <summary>F147: пар, ожидающих решения пользователя (порог не задан — окно анализа).</summary>
        public List<TagRenameCandidate> TagRenameCandidates { get; } = new();

        /// <summary>F147: спорных пар (отрыв от альтернативы меньше Margin) — авторежим их не применяет.</summary>
        public int TagRenameAmbiguous { get; set; }

        /// <summary>F147: пар ниже порога совпадения (в авторежиме оставлены как удаление+вставка).</summary>
        public int TagRenameBelowThreshold { get; set; }

        /// <summary>Итоговый текст отчёта.</summary>
        public string Summary =>
            $"Считано: {RowsRead}; добавлено: {Inserted}; обновлено: {Updated}; " +
            $"без изменений: {Unchanged}; конфликтов: {Conflicts}; " +
            (MovedToDeleted > 0 ? $"перенесено в {Data.Schema.DeletedTable}: {MovedToDeleted}; " : "") +
            (ReplaceScanned > 0 || Relined > 0
                ? $"сверено с документами: {ReplaceScanned}; перелиновано: {Relined}; " : "") +
            (TagRenamed > 0 ? $"переименовано тегов: {TagRenamed}; " : "") +
            (TagRenameCandidates.Count > 0
                ? $"кандидатов на переименование: {TagRenameCandidates.Count} (окно анализа); " : "") +
            (TagRenameAmbiguous > 0 ? $"спорных пар: {TagRenameAmbiguous}; " : "") +
            (DuplicateCopies > 0 ? $"копий в {Data.Schema.DuplicateTable}: {DuplicateCopies}; " : "") +
            (DuplicatesOtherDoc > 0 ? $"задвоений между документами: {DuplicatesOtherDoc}; " : "") +
            (MassMarkersSkipped > 0 ? $"массовых маркеров пропущено: {MassMarkersSkipped}; " : "") +
            (StruckThroughSkipped > 0 ? $"зачёркнутых пропущено: {StruckThroughSkipped}; " : "") +
            $"разделителей пропущено: {SeparatorsSkipped}; ошибок: {Errors}";
    }
}
