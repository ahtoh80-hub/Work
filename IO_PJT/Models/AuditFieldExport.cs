using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IO_PJT.Models
{
    /// <summary>F146: группа выгрузки аудита — одно изменённое поле (FieldName) и его вкладка в книге Excel.
    /// Строки внутри группы упорядочены по Tag, затем по времени изменения.</summary>
    public sealed class AuditFieldGroup
    {
        private readonly int[] _byAction = new int[Enum.GetValues(typeof(AuditAction)).Length];

        /// <summary>Имя поля аудита (FieldName); пустое имя заменено на «(без поля)».</summary>
        public string Field { get; init; } = string.Empty;

        /// <summary>Имя листа Excel: ≤31 символ, без запрещённых символов, уникальное в книге.</summary>
        public string SheetName { get; init; } = string.Empty;

        /// <summary>Строки изменений этого поля (отсортированы по Tag, затем по времени).</summary>
        public List<AuditRecord> Rows { get; } = new();

        /// <summary>Всего изменений поля (количество строк вкладки).</summary>
        public int Total => Rows.Count;

        public int InsertCount => CountOf(AuditAction.Insert);
        public int UpdateCount => CountOf(AuditAction.Update);
        public int DeleteCount => CountOf(AuditAction.Delete);
        public int CriticalErrorCount => CountOf(AuditAction.CriticalError);
        public int MarkedDeleteCount => CountOf(AuditAction.MarkedDelete);
        public int TagCleanedCount => CountOf(AuditAction.TagCleaned);
        public int DuplicateCount => CountOf(AuditAction.Duplicate);
        public int ModbusWarningCount => CountOf(AuditAction.ModbusWarning);
        public int ModbusErrorCount => CountOf(AuditAction.ModbusError);
        public int RestoreCount => CountOf(AuditAction.Restore);
        /// <summary>F147: переименования тегов (TagRenamed).</summary>
        public int TagRenamedCount => CountOf(AuditAction.TagRenamed);

        /// <summary>Количество строк группы с указанным действием.</summary>
        public int CountOf(AuditAction action)
        {
            int index = (int)action;
            return index >= 0 && index < _byAction.Length ? _byAction[index] : 0;
        }

        /// <summary>Строка сводки для одной ячейки Excel: «Поле — N».</summary>
        public string SummaryLine => $"{Field} — {Total}";

        internal void Add(AuditRecord record)
        {
            if (record == null) return;
            Rows.Add(record);
            int index = (int)record.Action;
            if (index >= 0 && index < _byAction.Length) _byAction[index]++;
        }
    }

    /// <summary>F146: результат выгрузки аудита по полям (для статуса окна и журнала).</summary>
    public sealed class AuditFieldExportResult
    {
        /// <summary>Количество вкладок полей (без листа «Сводка»).</summary>
        public int FieldCount { get; init; }

        /// <summary>Количество выгруженных записей аудита.</summary>
        public int RecordCount { get; init; }

        /// <summary>Имена созданных вкладок полей (в порядке листов книги).</summary>
        public IReadOnlyList<string> SheetNames { get; init; } = Array.Empty<string>();
    }

    /// <summary>F146: раскладка аудита по полям для выгрузки в Excel — группировка записей,
    /// безопасные имена вкладок (Excel: не более 31 символа, без <c>[]:*?/\</c>), имя файла
    /// «источник_Audit.xlsx» и общий текст сводки. Логика вынесена из сервиса экспорта,
    /// чтобы проверяться смоук-тестом без файловой системы.</summary>
    public static class AuditFieldExport
    {
        /// <summary>Имя первого листа книги (сводка «поле — количество изменений»).</summary>
        public const string SummarySheetName = "Сводка";

        /// <summary>Подпись поля с пустым именем (служебные записи без FieldName).</summary>
        public const string NoFieldName = "(без поля)";

        /// <summary>Суффикс имени файла выгрузки.</summary>
        public const string AuditSuffix = "_Audit";

        /// <summary>Ограничение Excel на длину имени листа.</summary>
        public const int MaxSheetNameLength = 31;

        /// <summary>Ограничение длины основы имени файла (удобство и длина пути Windows).</summary>
        private const int MaxFileStemLength = 100;

        /// <summary>F146.1: строка шапки таблицы сводки на первом листе (данные — со следующей).</summary>
        public const int SummaryHeaderRow = 6;

        /// <summary>F146.1: первая строка данных сводки — по строке на поле.</summary>
        public const int SummaryFirstRow = SummaryHeaderRow + 1;

        /// <summary>F146.2: колонка имени файла данных — первая на сводке и на вкладках полей.</summary>
        public const int SummaryFileColumn = 1;

        /// <summary>F146.2: колонка «Поле — изменений» (кликабельная строка поля) — вторая.</summary>
        public const int SummaryLabelColumn = 2;

        /// <summary>F146.2: первая колонка счётчиков действий (Insert) — третья.</summary>
        public const int SummaryActionsColumn = 3;

        /// <summary>F146.2: ограничение длины подписи файла в ячейке (несколько файлов — перечисление).</summary>
        public const int MaxFileLabelLength = 80;

        /// <summary>F146.2: шапка колонки имени файла данных.</summary>
        public const string FileHeader = "Файл";

        /// <summary>F146.1: подпись строки итогов внизу сводки.</summary>
        public const string TotalPrefix = "Итого";

        /// <summary>F146.2: шапка таблицы сводки — первой идёт колонка **файла данных** (требование
        /// заказчика: «первым столбцом — имя файла полученных данных»), затем кликабельная строка
        /// «поле — N», счётчики действий и имя вкладки поля.</summary>
        public static readonly string[] SummaryHeaders =
        {
            FileHeader,
            "Поле — изменений", "Insert", "Update", "Delete", "CriticalError", "MarkedDelete",
            "TagCleaned", "Duplicate", "ModbusWarning", "ModbusError", "Restore", "TagRenamed", "Вкладка"
        };

        /// <summary>F146.2: шапка вкладки поля — первой идёт колонка **файла данных**
        /// («Файл | Tag | Поле | Было | Стало | Действие | Дата и время | Вкладка | Система | Автор»).</summary>
        public static readonly string[] FieldHeaders =
        {
            FileHeader, "Tag", "Поле", "Было", "Стало", "Действие", "Дата и время",
            "Вкладка", "Система", "Автор"
        };

        /// <summary>F146.2: имя файла полученных данных для строки сводки (группы поля): единственный
        /// файл — как есть, несколько — перечисление через «; » в алфавитном порядке (с обрезкой),
        /// пусто — ячейка пустая.</summary>
        public static string FileLabel(AuditFieldGroup? group)
        {
            var names = (group?.Rows ?? new List<AuditRecord>())
                .Select(r => (r.FileName ?? "").Trim())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (names.Count == 0) return "";
            string text = string.Join("; ", names);
            if (text.Length > MaxFileLabelLength)
                text = text.Substring(0, MaxFileLabelLength - 1).TrimEnd(' ', ';') + "…";
            return text;
        }

        /// <summary>F146.2: подпись файла для строки вкладки поля (пустое имя — пустая ячейка).</summary>
        public static string FileLabel(AuditRecord? record) => (record?.FileName ?? "").Trim();

        /// <summary>F146.1: порядок счётчиков действий в колонках 2…12 сводки — тот же, что в шапке.</summary>
        public static readonly AuditAction[] SummaryActions =
        {
            AuditAction.Insert, AuditAction.Update, AuditAction.Delete, AuditAction.CriticalError,
            AuditAction.MarkedDelete, AuditAction.TagCleaned, AuditAction.Duplicate,
            AuditAction.ModbusWarning, AuditAction.ModbusError, AuditAction.Restore,
            AuditAction.TagRenamed // F147
        };

        private static readonly string[] KnownExtensions = { ".xlsx", ".xlsm", ".xlsb", ".xls", ".accdb", ".mdb" };

        /// <summary>F146: сгруппировать записи аудита по полю. Порядок групп — по убыванию количества
        /// изменений (сверху самое «горячее» поле), затем по имени; имена вкладок уникальны
        /// (лист «Сводка» занят первым).</summary>
        public static List<AuditFieldGroup> Build(IEnumerable<AuditRecord>? rows)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SummarySheetName };
            var groups = new List<AuditFieldGroup>();
            var ordered = (rows ?? Enumerable.Empty<AuditRecord>())
                .Where(r => r != null)
                .GroupBy(r => (r.FieldName ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase);
            foreach (var byField in ordered)
            {
                string field = string.IsNullOrWhiteSpace(byField.Key) ? NoFieldName : byField.Key;
                var group = new AuditFieldGroup
                {
                    Field = field,
                    SheetName = UniqueSheetName(SanitizeSheetName(field), used)
                };
                foreach (var record in byField) group.Add(record);
                group.Rows.Sort(CompareRows);
                groups.Add(group);
            }
            return groups;
        }

        /// <summary>F146: многострочный текст сводки для одной ячейки Excel (по строке на поле).</summary>
        public static string SummaryText(IEnumerable<AuditFieldGroup>? groups) =>
            string.Join(Environment.NewLine,
                (groups ?? Enumerable.Empty<AuditFieldGroup>()).Select(g => g.SummaryLine));

        /// <summary>F146.1: подпись над таблицей сводки. Excel допускает ОДНУ гиперссылку на ячейку
        /// (внутри части текста ссылку задать нельзя), поэтому «поле — N» выводится отдельной
        /// кликабельной строкой на каждое поле, а не одной многострочной ячейкой.</summary>
        public static string SummaryHeaderText(int fieldCount) =>
            "Изменения по полям — клик по строке «поле — N» открывает вкладку этого поля" +
            (fieldCount > 0 ? $" (полей: {fieldCount})" : "");

        /// <summary>F146.1: подпись строки итогов сводки — «Итого — N».</summary>
        public static string TotalLine(IEnumerable<AuditFieldGroup>? groups) =>
            $"{TotalPrefix} — {(groups ?? Enumerable.Empty<AuditFieldGroup>()).Sum(g => g.Total)}";

        /// <summary>F146.1: сумма строк группы с указанным действием по всем полям (итоговая строка).</summary>
        public static int TotalOf(IEnumerable<AuditFieldGroup>? groups, AuditAction action) =>
            (groups ?? Enumerable.Empty<AuditFieldGroup>()).Sum(g => g.CountOf(action));

        /// <summary>F146: имя листа поля — запрещённые Excel символы заменяются на «_», имя
        /// обрезается до 31 символа, пустое имя становится «(без поля)».</summary>
        public static string SanitizeSheetName(string? field)
        {
            string text = (field ?? string.Empty).Trim();
            if (text.Length == 0) text = NoFieldName;
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
                sb.Append(ch < ' ' || ch == ':' || ch == '\\' || ch == '/' || ch == '?' || ch == '*' ||
                          ch == '[' || ch == ']' ? '_' : ch);
            string name = sb.ToString().Trim(' ', '\'', '.');
            if (name.Length == 0) name = NoFieldName;
            if (name.Length > MaxSheetNameLength)
                name = name.Substring(0, MaxSheetNameLength).TrimEnd(' ', '\'', '.');
            return name.Length == 0 ? NoFieldName : name;
        }

        /// <summary>F146: имя файла выгрузки — «источник_Audit.xlsx», где источник — имя Excel-файла
        /// из фильтра «Файл» (REV_FileName), а при пустом фильтре — имя открытой базы. Расширение
        /// источника (.xlsx/.xls/.accdb/…) отбрасывается, недопустимые для Windows символы заменяются.</summary>
        public static string BuildFileName(string? filterFileName, string? dbPath)
        {
            string raw = string.IsNullOrWhiteSpace(filterFileName) ? dbPath ?? string.Empty : filterFileName!.Trim();
            string stem = SanitizeFileStem(StripExtension(raw));
            if (stem.Length == 0) stem = "Audit";
            return stem + AuditSuffix + ".xlsx";
        }

        /// <summary>F146: источник для шапки выгрузки — фильтр «Файл» либо имя открытой базы
        /// (в отличие от имени файла сохраняется полное имя с расширением).</summary>
        public static string SourceTitle(string? filterFileName, string? dbPath)
        {
            if (!string.IsNullOrWhiteSpace(filterFileName)) return filterFileName!.Trim();
            string db = dbPath ?? string.Empty;
            int slash = db.LastIndexOfAny(new[] { '\\', '/' });
            return slash >= 0 && slash < db.Length - 1 ? db.Substring(slash + 1) : db;
        }

        /// <summary>F146: имя файла без пути и известного расширения — подстрока фильтра может
        /// содержать путь и «.xlsx» (Path.GetFileNameWithoutExtension на недопустимых символах бросает).</summary>
        public static string StripExtension(string? value)
        {
            string name = (value ?? string.Empty).Trim();
            int slash = name.LastIndexOfAny(new[] { '\\', '/' });
            if (slash >= 0 && slash < name.Length - 1) name = name.Substring(slash + 1);
            foreach (var ext in KnownExtensions)
                if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    return name.Substring(0, name.Length - ext.Length);
            return name;
        }

        /// <summary>F146: основа имени файла без недопустимых символов Windows.</summary>
        public static string SanitizeFileStem(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char ch in name.Trim())
                sb.Append(Array.IndexOf(invalid, ch) >= 0 || ch < ' ' ? '_' : ch);
            string stem = sb.ToString();
            while (stem.Contains("__")) stem = stem.Replace("__", "_");
            stem = stem.Trim(' ', '.', '_');
            if (stem.Length > MaxFileStemLength) stem = stem.Substring(0, MaxFileStemLength).Trim(' ', '.', '_');
            return stem;
        }

        /// <summary>F146: уникальное имя листа (Excel не различает регистр): при совпадении
        /// добавляется суффикс « ~2», « ~3» с сохранением лимита 31 символ.</summary>
        private static string UniqueSheetName(string baseName, HashSet<string> used)
        {
            string name = baseName;
            int n = 2;
            while (!used.Add(name))
            {
                string suffix = " ~" + n;
                int keep = Math.Max(1, MaxSheetNameLength - suffix.Length);
                name = (baseName.Length > keep ? baseName.Substring(0, keep) : baseName).TrimEnd() + suffix;
                n++;
            }
            return name;
        }

        private static int CompareRows(AuditRecord a, AuditRecord b)
        {
            int byTag = string.Compare(a.Tag ?? string.Empty, b.Tag ?? string.Empty,
                StringComparison.CurrentCultureIgnoreCase);
            return byTag != 0 ? byTag : a.ChangedAt.CompareTo(b.ChangedAt);
        }
    }
}
