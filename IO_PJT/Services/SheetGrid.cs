using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace IO_PJT.Services
{
    /// <summary>F148: лист книги Excel в виде простой сетки текстовых значений. Позволяет читать
    /// перечень одним и тем же разбором и из <c>.xlsx</c> (ClosedXML), и из <c>.xls</c>
    /// (Excel 97-2003, NPOI/HSSF). Номера строк и колонок — 1-based, как в ClosedXML.</summary>
    public interface ISheetGrid
    {
        /// <summary>Имя листа (как в книге).</summary>
        string Name { get; }

        /// <summary>Последняя использованная строка (0 — лист пуст).</summary>
        int LastRow { get; }

        /// <summary>Последняя использованная колонка (0 — лист пуст).</summary>
        int LastCol { get; }

        /// <summary>Текст ячейки (Trim; пусто → null). Числа — без хвостовых нулей,
        /// даты — «гггг-ММ-дд[ чч:мм:сс]», логические — TRUE/FALSE, формулы — значение.</summary>
        string? Text(int row, int col);
    }

    /// <summary>F148: открытая книга Excel — список листов и доступ к листу по имени/индексу.</summary>
    public interface ISheetGridBook : IDisposable
    {
        /// <summary>Формат файла для сводки/диагностики: «xls 97-2003», «xlsx», «xlsm».</summary>
        string Format { get; }

        /// <summary>Имена листов в порядке книги.</summary>
        IReadOnlyList<string> SheetNames { get; }

        /// <summary>Лист по имени (сравнение без учёта регистра и крайних пробелов); null — нет такого.</summary>
        ISheetGrid? Find(string name);

        /// <summary>Лист по индексу (0-based); null — нет такого.</summary>
        ISheetGrid? At(int index);
    }

    /// <summary>F148: открытие книги Excel без зависимости от установленного Excel/Office:
    /// <c>.xls</c> (BIFF8, OLE2-контейнер) читается NPOI, остальные книги — ClosedXML.
    /// Формат определяется по СИГНАТУРЕ файла, а не по расширению (файл .xls, переименованный
    /// из .xlsx, и наоборот, открывается правильно).</summary>
    public static class SheetGridFactory
    {
        private static readonly byte[] Ole2Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
        private static readonly byte[] ZipSignature = { 0x50, 0x4B, 0x03, 0x04 };

        /// <summary>Открыть книгу. Исключение — файл не является книгой Excel (текст ошибки
        /// пригоден для показа пользователю).</summary>
        public static ISheetGridBook Open(string path)
        {
            byte[] head = ReadHead(path);
            if (StartsWith(head, Ole2Signature)) return new NpoiGridBook(path);
            if (StartsWith(head, ZipSignature)) return new ClosedXmlGridBook(path);

            // не OLE2 и не ZIP: чаще всего это HTML/CSV, сохранённый с расширением .xls
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (ext == ".xls")
                throw new InvalidDataException(
                    "файл с расширением .xls не является книгой Excel 97-2003 (нет OLE2-заголовка BIFF) — " +
                    "вероятно, это HTML/CSV/текст, сохранённый как .xls. Откройте файл в Excel и сохраните " +
                    "как «Книга Excel 97-2003 (*.xls)» или «Книга Excel (*.xlsx)»");
            throw new InvalidDataException(
                "файл не является книгой Excel (ожидался .xls 97-2003 или .xlsx): " + Path.GetFileName(path));
        }

        /// <summary>Файл — OLE2-контейнер (в частности .xls 97-2003).</summary>
        public static bool IsOle2(string path) => StartsWith(ReadHead(path), Ole2Signature);

        private static byte[] ReadHead(string path)
        {
            using var fs = File.OpenRead(path);
            var head = new byte[8];
            int read = fs.Read(head, 0, head.Length);
            return read == head.Length ? head : head.Take(read).ToArray();
        }

        private static bool StartsWith(byte[] data, byte[] signature) =>
            data.Length >= signature.Length && signature.Select((b, i) => data[i] == b).All(ok => ok);
    }

    /// <summary>F148: книга через ClosedXML (.xlsx/.xlsm) — прежний путь чтения перечня.</summary>
    internal sealed class ClosedXmlGridBook : ISheetGridBook
    {
        private readonly XLWorkbook _workbook;

        public ClosedXmlGridBook(string path)
        {
            _workbook = new XLWorkbook(path);
            SheetNames = _workbook.Worksheets.Select(w => w.Name).ToList();
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            Format = ext == ".xlsm" ? "xlsm" : "xlsx";
        }

        public string Format { get; }
        public IReadOnlyList<string> SheetNames { get; }

        public ISheetGrid? Find(string name)
        {
            var ws = _workbook.Worksheets.FirstOrDefault(w =>
                string.Equals(w.Name.Trim(), (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            return ws == null ? null : new ClosedXmlGrid(ws);
        }

        public ISheetGrid? At(int index) =>
            index >= 0 && index < _workbook.Worksheets.Count
                ? new ClosedXmlGrid(_workbook.Worksheet(index + 1))
                : null;

        public void Dispose() => _workbook.Dispose();
    }

    /// <summary>F148: лист ClosedXML. Текст ячейки — как в прежнем читателе (GetString + Trim).</summary>
    internal sealed class ClosedXmlGrid : ISheetGrid
    {
        private readonly IXLWorksheet _worksheet;
        private readonly Lazy<int> _lastRow;
        private readonly Lazy<int> _lastCol;

        public ClosedXmlGrid(IXLWorksheet worksheet)
        {
            _worksheet = worksheet;
            _lastRow = new Lazy<int>(() => _worksheet.LastRowUsed()?.RowNumber() ?? 0);
            _lastCol = new Lazy<int>(() => _worksheet.LastColumnUsed()?.ColumnNumber() ?? 0);
        }

        public string Name => _worksheet.Name;
        public int LastRow => _lastRow.Value;
        public int LastCol => _lastCol.Value;

        public string? Text(int row, int col)
        {
            try
            {
                string? text = _worksheet.Cell(row, col).GetString()?.Trim();
                return string.IsNullOrEmpty(text) ? null : text;
            }
            catch { return null; }
        }
    }

    /// <summary>F148: книга Excel 97-2003 (.xls, BIFF8/OLE2) через NPOI (HSSF). Читаются
    /// текстовые, числовые ячейки, даты, логические значения и формулы (кэшированный результат).
    /// Внешний Excel/Office не требуется.</summary>
    internal sealed class NpoiGridBook : ISheetGridBook
    {
        private readonly IWorkbook _workbook;

        public NpoiGridBook(string path)
        {
            using var fs = File.OpenRead(path);
            _workbook = WorkbookFactory.Create(fs);
            var names = new List<string>();
            for (int i = 0; i < _workbook.NumberOfSheets; i++) names.Add(_workbook.GetSheetName(i));
            SheetNames = names;
            Format = _workbook is NPOI.HSSF.UserModel.HSSFWorkbook ? "xls 97-2003" : "xls (BIFF)";
        }

        public string Format { get; }
        public IReadOnlyList<string> SheetNames { get; }

        public ISheetGrid? Find(string name)
        {
            for (int i = 0; i < SheetNames.Count; i++)
                if (string.Equals(SheetNames[i].Trim(), (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    var sheet = _workbook.GetSheetAt(i);
                    return sheet == null ? null : new NpoiGrid(sheet);
                }
            return null;
        }

        public ISheetGrid? At(int index)
        {
            if (index < 0 || index >= _workbook.NumberOfSheets) return null;
            var sheet = _workbook.GetSheetAt(index);
            return sheet == null ? null : new NpoiGrid(sheet);
        }

        public void Dispose()
        {
            try { _workbook.Close(); } catch { /* HSSFWorkbook.Close освобождает поток */ }
            if (_workbook is IDisposable disposable) disposable.Dispose();
        }
    }

    /// <summary>F148: лист NPOI — значения приводятся к тексту так же, как их показывает Excel.</summary>
    internal sealed class NpoiGrid : ISheetGrid
    {
        private readonly ISheet _sheet;
        private readonly Lazy<int> _lastRow;
        private readonly Lazy<int> _lastCol;

        public NpoiGrid(ISheet sheet)
        {
            _sheet = sheet;
            _lastRow = new Lazy<int>(() => Math.Max(0, _sheet.LastRowNum + 1));
            _lastCol = new Lazy<int>(() =>
            {
                int lastCol = 0;
                for (int r = 0; r <= _sheet.LastRowNum; r++)
                {
                    var row = _sheet.GetRow(r);
                    if (row != null && row.LastCellNum > lastCol) lastCol = row.LastCellNum;
                }
                return Math.Max(0, lastCol);
            });
        }

        public string Name => _sheet.SheetName;
        public int LastRow => _lastRow.Value;
        public int LastCol => _lastCol.Value;

        public string? Text(int row, int col)
        {
            try
            {
                var r = _sheet.GetRow(row - 1);
                var cell = r?.GetCell(col - 1);
                if (cell == null) return null;
                string? text = TextOf(cell)?.Trim();
                return string.IsNullOrEmpty(text) ? null : text;
            }
            catch { return null; }
        }

        private static string? TextOf(ICell cell)
        {
            CellType type = cell.CellType;
            if (type == CellType.Formula) type = cell.CachedFormulaResultType;
            switch (type)
            {
                case CellType.String: return cell.StringCellValue;
                case CellType.Boolean: return cell.BooleanCellValue ? "TRUE" : "FALSE";
                case CellType.Numeric: return NumberText(cell);
                case CellType.Error: return "#ОШИБКА";
                default: return null;
            }
        }

        /// <summary>Число без хвостовых нулей (инвариантная запись: 123, 1.5); ячейка с форматом
        /// даты — «гггг-ММ-дд» (полночь) или «гггг-ММ-дд чч:мм:сс».</summary>
        private static string NumberText(ICell cell)
        {
            if (IsDate(cell))
            {
                DateTime? value = null;
                try { value = cell.DateCellValue; } catch { value = null; }
                if (value.HasValue)
                    return value.Value.TimeOfDay == TimeSpan.Zero
                        ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : value.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            return cell.NumericCellValue.ToString("0.########", CultureInfo.InvariantCulture);
        }

        private static bool IsDate(ICell cell)
        {
            try { return DateUtil.IsCellDateFormatted(cell); }
            catch { return false; }
        }
    }
}
