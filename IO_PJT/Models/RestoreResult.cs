using System.Collections.Generic;
using System.Linq;

namespace IO_PJT.Models
{
    /// <summary>
    /// F140: результат восстановления строк из архива IO_LIST_DEL. Восстановление — обратный
    /// перенос: INSERT в целевую таблицу + DELETE из архива (в одной транзакции). Строка не
    /// восстанавливается, если её тег уже есть в таблице (уникальный индекс UX_..._Tag) или
    /// строка перенесена из другой таблицы (SRC_Table) — такие остаются в архиве с причиной.
    /// </summary>
    public sealed class RestoreResult
    {
        /// <summary>Восстановлено строк.</summary>
        public int Restored { get; set; }

        /// <summary>Пропущено: тег уже существует в таблице.</summary>
        public int SkippedExistingTag { get; set; }

        /// <summary>Пропущено: строка принадлежит другой таблице (SRC_Table).</summary>
        public int SkippedForeignTable { get; set; }

        /// <summary>Пропущено: строки уже нет в архиве (удалена/восстановлена ранее).</summary>
        public int SkippedMissing { get; set; }

        /// <summary>Восстановлено с новым ID (исходный ID занят другой записью).</summary>
        public int IdRegenerated { get; set; }

        /// <summary>Всего пропущено.</summary>
        public int Skipped => SkippedExistingTag + SkippedForeignTable + SkippedMissing;

        /// <summary>Причины пропуска по строкам (тег + текст) — для отчёта в окне архива.</summary>
        public List<(string Tag, string Reason)> Details { get; } = new();

        /// <summary>Краткий текст результата для строки статуса.</summary>
        public string Summary
        {
            get
            {
                string s = $"восстановлено: {Restored}";
                if (IdRegenerated > 0) s += $" (с новым ID: {IdRegenerated})";
                s += $"; пропущено: {Skipped}";
                if (SkippedExistingTag > 0) s += $", тег уже в таблице: {SkippedExistingTag}";
                if (SkippedForeignTable > 0) s += $", другая таблица: {SkippedForeignTable}";
                if (SkippedMissing > 0) s += $", нет в архиве: {SkippedMissing}";
                return s;
            }
        }

        /// <summary>Многострочный отчёт о пропущенных строках (для окна/журнала).</summary>
        public string DetailsText(int max = 20) =>
            string.Join("\n", Details.Take(max).Select(d => $"• {d.Tag}: {d.Reason}")) +
            (Details.Count > max ? $"\n… и ещё {Details.Count - max}" : "");
    }
}
