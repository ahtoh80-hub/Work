using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F142: результат чтения файла технологических объектов (лист <c>TEHOBJ</c> формата F12:
    /// 4 строки шапки, данные с 5-й строки, 20 колонок A..T).</summary>
    public sealed class ScadaTechObjectFile
    {
        public string FilePath { get; set; } = "";
        public string SheetName { get; set; } = "";

        /// <summary>F148: формат файла («xls 97-2003» / «xlsx» / «xlsm») — для сводки и диагностики.</summary>
        public string Format { get; set; } = "";

        /// <summary>F148: лист выбран НЕ по имени TEHOBJ, а по распознанной шапке F12
        /// (в файлах заказчика лист часто называется «Sheet1»).</summary>
        public bool SheetPickedByHeader { get; set; }

        /// <summary>Ошибка чтения (пусто — файл прочитан).</summary>
        public string Error { get; set; } = "";

        /// <summary>Строки технологических объектов.</summary>
        public List<ScadaTechObjectRow> Rows { get; } = new();

        /// <summary>Номер строки шапки в файле (1-based; 0 — шапка не найдена, взяты колонки по порядку).</summary>
        public int HeaderRow { get; set; }

        /// <summary>Предупреждения (лист TEHOBJ не найден — выбран по шапке; шапка не распознана;
        /// пустые марки).</summary>
        public List<string> Warnings { get; } = new();

        public int Count => Rows.Count;

        /// <summary>Строки с заполненной Маркой (остальные в перечень не годятся).</summary>
        public int WithMarka => Rows.Count(r => r.Marka.Trim().Length > 0);

        public string Summary => Error.Length > 0
            ? Error
            : $"строк: {Count} (с Маркой: {WithMarka}), лист «{SheetName}», шапка в строке {HeaderRow}" +
              (Format.Length > 0 ? $", формат {Format}" : "");
    }

    /// <summary>F142/F148: чтение перечня технологических объектов — того же формата,
    /// который сохраняет «Генерация перечня Modbus (Тех.объекты)» (F12): шапка 1–4 строки
    /// (русские заголовки + имена колонок), данные с 5-й строки. F148: книга читается и как
    /// <c>.xls</c> (Excel 97-2003, NPOI), и как <c>.xlsx</c> (ClosedXML) — формат определяется
    /// по сигнатуре файла (<see cref="SheetGridFactory"/>); лист ищется по имени <c>TEHOBJ</c>
    /// (или русскому алиасу), а если такого нет — по распознанной шапке F12 на любом листе.
    /// Колонки находятся по шапке, поэтому файл, сдвинутый по строкам, тоже читается;
    /// если шапка не распознана — берётся порядок колонок F12.</summary>
    public sealed class ScadaTechObjectReader
    {
        /// <summary>Имя листа перечня.</summary>
        public const string DefaultSheet = "TEHOBJ";

        /// <summary>F144: допустимые имена листа перечня (в файлах пользователя встречается
        /// русское имя листа «Техн.объекты»).</summary>
        private static readonly string[] SheetAliases = { "TEHOBJ", "Техн.объекты", "Техн объекты", "Технологические объекты" };

        /// <summary>Колонки F12 в порядке A..T (совпадают с <see cref="ScadaTechObjectService.FieldNames"/>).</summary>
        private static readonly string[] Fields = ScadaTechObjectService.FieldNames;

        /// <summary>Русские заголовки F12 (та же нумерация, что и у имён колонок).</summary>
        private static readonly string[] Headers = ScadaTechObjectService.RussianHeaders;

        public ScadaTechObjectFile Read(string path)
        {
            var file = new ScadaTechObjectFile { FilePath = path ?? "" };
            if (string.IsNullOrWhiteSpace(path))
            {
                file.Error = "не указан файл технологических объектов";
                return file;
            }
            if (!File.Exists(path))
            {
                file.Error = "файл не найден: " + path;
                return file;
            }

            try
            {
                using var book = SheetGridFactory.Open(path);
                file.Format = book.Format;
                if (book.SheetNames.Count == 0)
                {
                    file.Error = "в книге нет листов: " + Path.GetFileName(path);
                    return file;
                }

                var ws = PickSheet(book, file);
                if (ws == null)
                {
                    file.Error = "в файле нет листа " + DefaultSheet + " и нет листа с шапкой перечня " +
                                 "(искались заголовки «" + Headers[3] + "»/«" + Headers[4] + "» и имена колонок " +
                                 Fields[3] + "/" + Fields[4] + "). Листы: " + DescribeSheets(book) +
                                 ". Нужен перечень формата F12: 4 строки шапки, данные с 5-й строки";
                    return file;
                }
                file.SheetName = ws.Name;

                int lastRow = ws.LastRow;
                int lastCol = ws.LastCol;
                if (lastCol > 40) lastCol = 40;

                int headerRow = FindHeaderRow(ws, lastRow, lastCol);
                var map = BuildColumnMap(ws, headerRow, lastCol);
                file.HeaderRow = headerRow;

                int firstData = headerRow > 0 ? headerRow + 1 : 1;
                if (headerRow == 0)
                {
                    map = Enumerable.Range(0, Fields.Length)
                        .ToDictionary(i => i + 1, i => Fields[i]);
                    file.Warnings.Add("шапка не распознана — колонки прочитаны в порядке F12 (A..T)");
                    firstData = 5;
                }

                for (int r = firstData; r <= lastRow; r++)
                {
                    var row = ReadRow(ws, r, map);
                    if (row == null) continue;
                    file.Rows.Add(row);
                }
                if (file.Rows.Count == 0) file.Warnings.Add("в файле нет строк с данными");
                int noMarka = file.Rows.Count(x => x.Marka.Trim().Length == 0);
                if (noMarka > 0) file.Warnings.Add($"строк без Марки: {noMarka}");
                return file;
            }
            catch (Exception ex)
            {
                file.Error = "файл не читается: " + ex.Message;
                return file;
            }
        }

        /// <summary>F148: выбор листа перечня. Сначала имя (TEHOBJ или русские синонимы), затем —
        /// лист, на котором распознаётся шапка F12 (в файлах заказчика лист называется «Sheet1»,
        /// а слово TEHOBJ стоит лишь значением в колонке «Раздел»). Лист, выбранный по шапке,
        /// отмечается предупреждением. null — ни один лист не подошёл.</summary>
        private static ISheetGrid? PickSheet(ISheetGridBook book, ScadaTechObjectFile file)
        {
            string? byName = book.SheetNames.FirstOrDefault(n =>
                                 SheetAliases.Any(a => string.Equals(n.Trim(), a, StringComparison.OrdinalIgnoreCase)))
                             ?? book.SheetNames.FirstOrDefault(n =>
                                 SheetAliases.Any(a => n.Contains(a, StringComparison.OrdinalIgnoreCase)));
            if (byName != null)
            {
                var byAlias = book.Find(byName);
                if (byAlias != null) return byAlias;
            }

            ISheetGrid? best = null;
            int bestScore = 0, bestRow = 0;
            foreach (string name in book.SheetNames)
            {
                var grid = book.Find(name);
                if (grid == null || grid.LastRow == 0) continue;
                int lastCol = Math.Min(grid.LastCol, 40);
                int row = FindHeaderRow(grid, grid.LastRow, lastCol);
                int score = row > 0 ? HeaderScore(grid, row, lastCol) : 0;
                if (score > bestScore) { bestScore = score; best = grid; bestRow = row; }
            }
            if (best == null || bestScore < 3) return null;

            file.SheetPickedByHeader = true;
            file.Warnings.Add($"лист {DefaultSheet} не найден — прочитан лист «{best.Name}»" +
                              $" (шапка F12 в строке {bestRow})");
            return best;
        }

        /// <summary>Сколько известных заголовков распознано в строке (для выбора листа по шапке).</summary>
        private static int HeaderScore(ISheetGrid grid, int row, int lastCol)
        {
            int score = 0;
            for (int c = 1; c <= lastCol; c++)
                if (FieldOf(grid.Text(row, c)) != null) score++;
            return score;
        }

        /// <summary>Листы для текста ошибки: имя и число строк с данными (просмотр до 5000 строк).</summary>
        private static string DescribeSheets(ISheetGridBook book)
        {
            var parts = new List<string>();
            foreach (string name in book.SheetNames)
            {
                var grid = book.Find(name);
                if (grid == null) { parts.Add(name); continue; }
                int rows = DataRowCount(grid);
                parts.Add(rows == 0 ? $"{name} (пусто)" : $"{name} (строк с данными: {rows})");
            }
            return parts.Count == 0 ? "нет" : string.Join(", ", parts);
        }

        private static int DataRowCount(ISheetGrid grid)
        {
            int lastRow = Math.Min(grid.LastRow, 5000), lastCol = Math.Min(grid.LastCol, 40), count = 0;
            for (int r = 1; r <= lastRow; r++)
                for (int c = 1; c <= lastCol; c++)
                    if (grid.Text(r, c) != null) { count++; break; }
            return count;
        }
        /// <summary>Строка шапки: та, где распознано не меньше трёх известных заголовков
        /// (русский заголовок или имя колонки). В формате F12 таких строк две — русские заголовки
        /// (строка 3) и имена колонок (строка 4): берётся нижняя, иначе строка с именами колонок
        /// попала бы в данные. 0 — шапка не найдена.</summary>
        private static int FindHeaderRow(ISheetGrid ws, int lastRow, int lastCol)
        {
            int bestRow = 0, bestScore = 0;
            for (int r = 1; r <= Math.Min(15, lastRow); r++)
            {
                int score = 0;
                for (int c = 1; c <= lastCol; c++)
                    if (FieldOf(ws.Text(r, c)) != null) score++;
                if (score >= bestScore && score >= 3) { bestScore = score; bestRow = r; }
            }
            return bestRow;
        }

        /// <summary>Колонка → имя поля F12 по шапке (MARKA, OBJTYPE, NAME, …). Если шапки нет —
        /// пустое соответствие (вызывающий берёт порядок F12).</summary>
        private static Dictionary<int, string> BuildColumnMap(ISheetGrid ws, int headerRow, int lastCol)
        {
            var map = new Dictionary<int, string>();
            if (headerRow <= 0) return map;
            for (int c = 1; c <= lastCol; c++)
            {
                string? field = FieldOf(ws.Text(headerRow, c));
                if (field == null || map.ContainsValue(field)) continue;
                map[c] = field;
            }
            return map;
        }

        /// <summary>Имя поля F12 по тексту заголовка: русский заголовок («Марка») или имя колонки
        /// («MARKA»). Сравнение без учёта регистра и лишних пробелов. Колонки «-» (№/Статус,
        /// в шаблоне не заполняются) получают служебные имена No/Status.</summary>
        private static string? FieldOf(string? header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            string key = Normalize(header!);
            for (int i = 0; i < Headers.Length; i++)
                if (Normalize(Headers[i]) == key) return Canonical(i);
            for (int i = 0; i < Fields.Length; i++)
                if (Normalize(Fields[i]) == key) return Canonical(i);
            return null;
        }

        /// <summary>Каноническое имя поля колонки i: «-» → No (№) / Status (Статус).</summary>
        private static string Canonical(int index) =>
            Fields[index] != "-" ? Fields[index] : index == 0 ? "No" : "Status";

        private static string Normalize(string value) =>
            new string(value.Where(ch => !char.IsWhiteSpace(ch)).ToArray()).ToUpperInvariant();

        /// <summary>Строка перечня; пустая строка (нет ни Марки, ни KKS, ни типа) — пропускается.</summary>
        private static ScadaTechObjectRow? ReadRow(ISheetGrid ws, int rowIndex, Dictionary<int, string> map)
        {
            var row = new ScadaTechObjectRow();
            bool any = false;
            foreach (var kv in map)
            {
                string text = ws.Text(rowIndex, kv.Key) ?? "";
                if (text.Length > 0) any = true;
                switch (kv.Value)
                {
                    case "MARKA": row.Marka = text; break;
                    case "OBJTYPE": row.ObjType = text; break;
                    case "NAME": row.Name = text; break;
                    case "DISC": row.Disc = text; break;
                    case "OBJSIGN": row.ObjSign = text; break;
                    case "OBJNUMBER": row.ObjNumber = text; break;
                    case "PLC_VARNAME": row.PlcVarName = text; break;
                    case "ARH_PER": row.ArhPer = text; break;
                    case "KKS": row.Kks = text; break;
                    case "OBJDPARAM": row.ObjDParam = text; break;
                    case "SREZCONTROL": row.SrezControl = text; break;
                    case "USERGROUP": row.UserGroup = text; break;
                    case "EVGROUP": row.EvGroup = text; break;
                    case "PLCNAME": row.PlcName = text; break;
                    case "PLC_ADRESS": row.PlcAdress = text; break;
                    case "PLC_GR": row.PlcGr = text; break;
                    case "TEMPLATE": row.Template = text; break;
                    case "Mode": row.Mode = text.Length > 0 ? text : row.Mode; break;
                    case "No": row.No = text; break;
                    case "Status": row.Status = text; break;
                }
            }
            if (!any) return null;
            if (row.Marka.Length == 0 && row.Kks.Length == 0 && row.ObjType.Length == 0) return null;
            return row;
        }
    }
}
