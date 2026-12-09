using System;

namespace IO_PJT.Models
{
    /// <summary>
    /// F140: фильтр окна «Архив удалённых сигналов (IO_LIST_DEL)». Подстроки ищутся без учёта
    /// регистра (LIKE), период — по дате изменения строки (REV_DateModified).
    /// </summary>
    public sealed class DeletedFilter
    {
        /// <summary>Подстрока тега (Tag).</summary>
        public string? Tag { get; set; }

        /// <summary>Подстрока имени файла-источника (REV_FileName).</summary>
        public string? FileName { get; set; }

        /// <summary>Подстрока вкладки-источника (REV_Sheet).</summary>
        public string? Sheet { get; set; }

        /// <summary>Подстрока системы (System).</summary>
        public string? System { get; set; }

        /// <summary>Начало периода по дате изменения строки.</summary>
        public DateTime? From { get; set; }

        /// <summary>Конец периода по дате изменения строки (включительно — до конца дня).</summary>
        public DateTime? To { get; set; }

        /// <summary>Максимум строк для отображения (0 — без ограничения).</summary>
        public int Limit { get; set; } = 500;

        /// <summary>Есть ли хотя бы один фильтр (для текста статуса).</summary>
        public bool HasAny =>
            !string.IsNullOrWhiteSpace(Tag) || !string.IsNullOrWhiteSpace(FileName) ||
            !string.IsNullOrWhiteSpace(Sheet) || !string.IsNullOrWhiteSpace(System) ||
            From.HasValue || To.HasValue;
    }

    /// <summary>
    /// F140: строка окна архива IO_LIST_DEL — только поля, нужные для поиска и восстановления
    /// (полная копия строки остаётся в таблице и возвращается в IO_LIST при восстановлении).
    /// </summary>
    public sealed class DeletedPointRow
    {
        public long Id { get; set; }
        public string Tag { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string? System { get; set; }
        public string? IoType { get; set; }
        public string? FileName { get; set; }
        public string? Sheet { get; set; }
        public string? Description { get; set; }
        public DateTime? DateModified { get; set; }

        /// <summary>F140: имя таблицы, из которой строка была перенесена (SRC_Table).</summary>
        public string? SourceTable { get; set; }

        /// <summary>F140: исходный ID строки в таблице-источнике (SRC_ID); ID строки архива — Id.
        /// При восстановлении исходный ID возвращается, если он свободен в целевой таблице.</summary>
        public long? SourceId { get; set; }

        /// <summary>Документ-источник строки для отображения: «файл» (вкладка «лист»).</summary>
        public string Document =>
            string.IsNullOrWhiteSpace(FileName) ? "" :
            string.IsNullOrWhiteSpace(Sheet) ? $"«{FileName}»" : $"«{FileName}» :: «{Sheet}»";

        /// <summary>Причина переноса — короткая строка для таблицы (полный текст в тултипе).</summary>
        public string Reason => Description ?? string.Empty;
    }
}
