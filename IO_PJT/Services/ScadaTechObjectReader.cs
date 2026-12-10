using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F142: результат чтения файла технологических объектов (лист <c>TEHOBJ</c> формата F12:
    /// 4 строки шапки, данные с 5-й строки, 20 колонок A..T).</summary>
    public sealed class ScadaTechObjectFile
    {
        public string FilePath { get; set; } = "";
        public string SheetName { get; set; } = "";

        /// <summary>Ошибка чтения (пусто — файл прочитан).</summary>
        public string Error { get; set; } = "";

        /// <summary>Строки технологических объектов.</summary>
        public List<ScadaTechObjectRow> Rows { get; } = new();

        /// <summary>Номер строки шапки в файле (1-based; 0 — шапка не найдена, взяты колонки по порядку).</summary>
        public int HeaderRow { get; set; }

        /// <summary>Предупреждения (нет листа TEHOBJ, шапка не распознана, пустые марки).</summary>
        public List<string> Warnings { get; } = new();

        public int Count => Rows.Count;

        /// <summary>Строки с заполненной Маркой (остальные в перечень не годятся).</summary>
        public int WithMarka => Rows.Count(r => r.Marka.Trim().Length > 0);

        public string Summary => Error.Length > 0
            ? Error
            : $"строк: {Count} (с Маркой: {WithMarka}), лист «{SheetName}», шапка в строке {HeaderRow}";
    }

    /// <summary>F142: чтение перечня технологических объектов (лист <c>TEHOBJ</c>) — того же формата,
    /// который сохраняет «Генерация перечня Modbus (Тех.объекты)» (F12): шапка 1–4 строки
    /// (русские заголовки + имена колонок), данные с 5-й строки. Колонки находятся по шапке,
    /// поэтому файл, сдвинутый по строкам, тоже читается; если шапка не распознана — берётся
    /// порядок колонок F12.</summary>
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
                using var wb = new XLWorkbook(path);
                var ws = wb.Worksheets.FirstOrDefault(w =>
                             SheetAliases.Any(a => string.Equals(w.Name, a, StringComparison.OrdinalIgnoreCase)))
                         ?? wb.Worksheets.FirstOrDefault(w =>
                             SheetAliases.Any(a => w.Name.Contains(a, StringComparison.OrdinalIgnoreCase)));
                if (ws == null)
                {
                    file.Error = "в файле нет листа " + DefaultSheet + " (листы: " +
                                 string.Join(", ", wb.Worksheets.Select(w => w.Name)) + ")";
                    return file;
                }
                file.SheetName = ws.Name;

                int lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
                int lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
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
        /// <summary>Строка шапки: та, где распознано не меньше трёх известных заголовков
        /// (русский заголовок или имя колонки). В формате F12 таких строк две — русские заголовки
        /// (строка 3) и имена колонок (строка 4): берётся нижняя, иначе строка с именами колонок
        /// попала бы в данные. 0 — шапка не найдена.</summary>
        private static int FindHeaderRow(IXLWorksheet ws, int lastRow, int lastCol)
        {
            int bestRow = 0, bestScore = 0;
            for (int r = 1; r <= Math.Min(15, lastRow); r++)
            {
                int score = 0;
                for (int c = 1; c <= lastCol; c++)
                    if (FieldOf(CellText(ws.Cell(r, c))) != null) score++;
                if (score >= bestScore && score >= 3) { bestScore = score; bestRow = r; }
            }
            return bestRow;
        }

        /// <summary>Колонка → имя поля F12 по шапке (MARKA, OBJTYPE, NAME, …). Если шапки нет —
        /// пустое соответствие (вызывающий берёт порядок F12).</summary>
        private static Dictionary<int, string> BuildColumnMap(IXLWorksheet ws, int headerRow, int lastCol)
        {
            var map = new Dictionary<int, string>();
            if (headerRow <= 0) return map;
            for (int c = 1; c <= lastCol; c++)
            {
                string? field = FieldOf(CellText(ws.Cell(headerRow, c)));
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
        private static ScadaTechObjectRow? ReadRow(IXLWorksheet ws, int rowIndex, Dictionary<int, string> map)
        {
            var row = new ScadaTechObjectRow();
            bool any = false;
            foreach (var kv in map)
            {
                string text = CellText(ws.Cell(rowIndex, kv.Key)) ?? "";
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

        /// <summary>Текст ячейки (Trim; пусто → null) — как в остальных читателях Excel (F9).</summary>
        private static string? CellText(IXLCell cell)
        {
            string? text;
            try { text = cell.GetString(); }
            catch { return null; }
            text = text?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }
}
