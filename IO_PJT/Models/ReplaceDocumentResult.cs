using System.Collections.Generic;

namespace IO_PJT.Models
{
    /// <summary>
    /// F139: результат замены документов при импорте (F2.11/F2.17 + F138) — сколько строк
    /// сверено с документами-заменителями, какие теги перенесены в IO_LIST_DEL, сколько
    /// выживших перелиновано на новый документ. Нужен для диагностики «тихого нуля»:
    /// если документы выбраны, а Scanned = 0 — замена не нашла ни одной строки
    /// (несовпадение имени файла/вкладки), импорт пишет предупреждение W009.
    /// </summary>
    public sealed class ReplaceDocumentResult
    {
        /// <summary>Теги, отсутствующие в новой версии файла и перенесённые в IO_LIST_DEL.</summary>
        public List<string> Tags { get; } = new();

        /// <summary>Сколько тегов перенесено в IO_LIST_DEL (Tags.Count).</summary>
        public int Moved => Tags.Count;

        /// <summary>Строк документов-заменителей сверено с новой версией файла (кандидаты на
        /// перенос или перелиновку). 0 при выбранных документах — признак несовпадения документа.</summary>
        public int Scanned { get; set; }

        /// <summary>Строк перелиновано на новый документ (выжившие теги, F2.16).</summary>
        public int Relined { get; set; }

        /// <summary>Нормализованные документы, по которым шёл поиск (F139: без пробелов по краям).</summary>
        public List<(string FileName, string? Sheet)> Documents { get; } = new();

        /// <summary>Текст для журнала: сверено/перенесено/перелиновано.</summary>
        public string Summary =>
            $"сверено строк: {Scanned}; перенесено в IO_LIST_DEL: {Moved}; перелиновано: {Relined}";
    }
}
