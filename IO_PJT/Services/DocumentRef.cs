using System;

namespace IO_PJT.Services
{
    /// <summary>
    /// F139: идентичность документа IO_LIST — пара «файл + вкладка» (F2.16).
    /// Проблема (найдена на реальной БД): Excel отдаёт имя вкладки с ведущим/хвостовым пробелом
    /// (« SIS-EN»), а поиск документов в БД шёл по точному равенству — SQL `[REV_Sheet] = 'SIS-EN'`
    /// давал 0 строк, и замена документа молча ничего не делала (теги не помечались и не
    /// переносились в IO_LIST_DEL). Единая точка нормализации: сравнение документа выполняется
    /// по ключу файл + вкладка без пробельных символов по краям и без учёта регистра.
    /// Внутренние пробелы НЕ схлопываются: «IO LIST.xlsx» и «IOLIST.xlsx» — разные файлы.
    /// </summary>
    public static class DocumentRef
    {
        /// <summary>Имя файла для сравнения: пробелы/табуляции/NBSP по краям сняты (null → "").</summary>
        public static string File(string? fileName) => (fileName ?? string.Empty).Trim();

        /// <summary>Имя вкладки для сравнения: пустое значение (null, "", пробелы) → null —
        /// «документ без вкладки» (старые записи БД, F2.16).</summary>
        public static string? Sheet(string? sheet) =>
            string.IsNullOrWhiteSpace(sheet) ? null : sheet.Trim();

        /// <summary>Ключ документа для словарей/наборов: регистронезависимый, без пробелов по краям.
        /// Разделитель \u0001 не встречается в именах файлов и вкладок Excel.</summary>
        public static string Key(string? fileName, string? sheet) =>
            File(fileName).ToLowerInvariant() + "\u0001" + (Sheet(sheet) ?? string.Empty).ToLowerInvariant();

        /// <summary>Один и тот же документ (файл + вкладка): пробелы по краям и регистр не важны.</summary>
        public static bool Same(string? file1, string? sheet1, string? file2, string? sheet2) =>
            string.Equals(Key(file1, sheet1), Key(file2, sheet2), StringComparison.Ordinal);

        /// <summary>Текст документа для журнала/аудита: «файл» (вкладка «лист») либо «файл» (без вкладки).</summary>
        public static string Describe(string? fileName, string? sheet)
        {
            string file = File(fileName);
            var s = Sheet(sheet);
            return s == null ? $"«{file}» (без вкладки)" : $"«{file}» (вкладка «{s}»)";
        }
    }
}
