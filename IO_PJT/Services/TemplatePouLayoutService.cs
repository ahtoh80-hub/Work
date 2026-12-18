using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IO_PJT.Services
{
    /// <summary>F128: блок POU для окна предпросмотра шаблона.</summary>
    public sealed class PouPreviewBlock
    {
        public string T11Id { get; set; } = "";
        public string Info { get; set; } = "";
        public string T11Text { get; set; } = "";
        public string GroBjType { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public string CardId { get; set; } = "";
        public string Iv { get; set; } = "";
        public bool IsMaster => GroBjType == "37";
        public bool IsSource => Info.IndexOf(".DataOut[", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 Info.IndexOf(".DataIn[", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>F136: число входов/выходов из <c>Params CI/CO</c> (пины без имён).</summary>
        public int Ci { get; set; }
        public int Co { get; set; }

        /// <summary>F136: функциональный блок FBD (оператор/функция/мастер) — 35/36/37.</summary>
        public bool IsFunctional => GroBjType == "35" || GroBjType == "36" || GroBjType == "37";

        /// <summary>F136: именованные ВХОДЫ блока (имя пина из <c>LastPoint LP</c>, координаты — конец связи).</summary>
        public List<PouPreviewPort> Inputs { get; } = new();

        /// <summary>F136: именованные ВЫХОДЫ блока (имя пина из <c>FirstPoint FP</c>, координаты — начало связи).</summary>
        public List<PouPreviewPort> Outputs { get; } = new();
    }

    /// <summary>F136: именованный вход/выход блока — подпись у пина, координаты берутся из якоря
    /// связи (<c>PointList/PL</c>), т.е. подпись ставится точно на пин, без угадывания геометрии.</summary>
    public sealed class PouPreviewPort
    {
        public string Name { get; set; } = "";

        /// <summary>Координата пина по X (абсолютная, до смещения области).</summary>
        public int X { get; set; }

        /// <summary>Координата пина по Y (абсолютная, до смещения области).</summary>
        public int Y { get; set; }

        /// <summary>Имя пина — числовой индекс ISaGRAF («0», «1»…), такие подписи скрываются.</summary>
        public bool IsNumeric { get; set; }
    }

    /// <summary>F128: связь POU (точки ломаной + T11ID концов).</summary>
    public sealed class PouPreviewLink
    {
        public List<(int X, int Y)> Points { get; } = new();
        public string FromId { get; set; } = "";
        public string ToId { get; set; } = "";

        /// <summary>F136: имя ВЫХОДА блока-источника (3-е поле <c>FirstPoint FP</c>).</summary>
        public string FromPort { get; set; } = "";

        /// <summary>F136: имя ВХОДА блока-приёмника (3-е поле <c>LastPoint LP</c>).</summary>
        public string ToPort { get; set; } = "";
    }

    /// <summary>F128/F136: текстовая подпись [TEXT] POU вместе с настройками текста из PARAMS.
    /// F159: сюда же попадают рамки (2) и линии (7) — элементы графики <c>GrObj</c>
    /// (отличаются по <see cref="ObjType"/> и рисуются контуром, а не текстом).</summary>
    public sealed class PouPreviewPrim
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }

        /// <summary>F159: код объекта <c>OBJTYPE</c>: 1 подпись, 2 рамка, 7 линия и др.</summary>
        public string ObjType { get; set; } = "1";

        /// <summary>F159: ломаная <c>[PL]</c> линии (абсолютные координаты POU).</summary>
        public List<(int X, int Y)> Points { get; } = new();

        /// <summary>F159: элемент графики (не текст) — рамка, линия и т.п.</summary>
        public bool IsShape => ObjType.Length > 0 && ObjType != "1";

        /// <summary>Только значение <c>[TEXT]</c> (без <c>[FONTID]/[USERFONT]/…</c>).</summary>
        public string Text { get; set; } = "";

        /// <summary>F136: <c>[HINT]</c> — подсказка ISaGRAF.</summary>
        public string Hint { get; set; } = "";

        /// <summary>F136: гарнитура из <c>[USERFONT]</c>.</summary>
        public string FontFamily { get; set; } = PouTextStyle.DefaultFontFamily;

        /// <summary>F136: размер шрифта в пунктах (как в шаблоне).</summary>
        public double FontSizePt { get; set; } = PouTextStyle.DefaultSizePt;

        /// <summary>F136: размер шрифта в пикселях WPF (пункты × 96 / 72).</summary>
        public double FontSize { get; set; } = PouTextStyle.PtToPx(PouTextStyle.DefaultSizePt);

        /// <summary>F136: жирный (флаг 1 в <c>[USERFONT]</c>).</summary>
        public bool Bold { get; set; }

        /// <summary>F136: курсив (флаг 2 в <c>[USERFONT]</c>).</summary>
        public bool Italic { get; set; }

        /// <summary>F136: цвет текста <c>#AARRGGBB</c> (COLORREF шаблона).</summary>
        public string ColorHex { get; set; } = "#FF000000";

        /// <summary>F136: <c>[LINEHEIGHT]</c> — высота строки в пикселях, 0 = авто.</summary>
        public double LineHeight { get; set; }

        /// <summary>F136: <c>[DELTAST]</c> — межсимвольный интервал ISaGRAF.</summary>
        public int CharSpacing { get; set; }

        /// <summary>F136: исходные PARAMS примитива (для подсказки в окне).</summary>
        public string RawParams { get; set; } = "";
    }

    /// <summary>F128: страница предпросмотра — один OnePOU (эталон/страница).</summary>
    public sealed class PouPreviewPage
    {
        public string Name { get; set; } = "";
        public string TypeKey { get; set; } = "";
        public List<PouPreviewBlock> Blocks { get; } = new();
        public List<PouPreviewLink> Links { get; } = new();
        public List<PouPreviewPrim> Prims { get; } = new();
        public int MinX { get; set; }
        public int MinY { get; set; }
        public int MaxX { get; set; }
        public int MaxY { get; set; }
        public int Width => Math.Max(1, MaxX - MinX);
        public int Height => Math.Max(1, MaxY - MinY);

        /// <summary>F136: показанные (именованные) входы/выходы страницы.</summary>
        public int PortCount => Blocks.Sum(b => b.Inputs.Count + b.Outputs.Count);

        /// <summary>F136: скрытые числовые пины («0», «1»…) — не рисуются, чтобы не шуметь.</summary>
        public int NumericPortCount { get; set; }
    }

    /// <summary>F128: документ предпросмотра (страницы + ошибка разбора).</summary>
    public sealed class PouPreviewDocument
    {
        public List<PouPreviewPage> Pages { get; } = new();
        public string Error { get; set; } = "";

        /// <summary>F129: предупреждения разбора (недопустимые символы заменены, кодировка).</summary>
        public string Warning { get; set; } = "";

        public int BlockCount => Pages.Sum(p => p.Blocks.Count);
        public int LinkCount => Pages.Sum(p => p.Links.Count);

        /// <summary>F136: всего показанных портов (именованных) по всем страницам.</summary>
        public int PortCount => Pages.Sum(p => p.PortCount);

        /// <summary>F136: всего скрытых числовых пинов по всем страницам.</summary>
        public int NumericPortCount => Pages.Sum(p => p.NumericPortCount);
    }

    /// <summary>F128: разбор XML-шаблона (data/мастер/логика) в страницы POU для окна превью:
    /// блоки с координатами и именами, связи по PL, подписи [TEXT]. Без WPF — покрывается смоуком.</summary>
    public static class TemplatePouLayout
    {
        private static readonly Regex PointRe = new(@"\((-?\d+)\s*,\s*(-?\d+)\)", RegexOptions.Compiled);

        public static PouPreviewDocument BuildPages(string? xml)
        {
            var doc = new PouPreviewDocument();
            if (string.IsNullOrWhiteSpace(xml)) { doc.Error = "шаблон пуст"; return doc; }
            // F129: разбор терпимый к недопустимым символам (0x08 и др.) — они заменяются
            // текстовыми escape, предупреждение показывается в окне; структура не теряется
            bool parsed = XmlTextGuard.TryParse(xml, out var xd, out var report);
            var notes = new List<string>(report.Notes);
            if (report.HasIssues && notes.Count == 0) notes.Add(report.IssueSummary);
            doc.Warning = string.Join("; ", notes);
            if (!parsed || xd == null)
            {
                doc.Error = "XML не разбирается: " + report.Error;
                return doc;
            }
            if (xd.Root == null || xd.Root.Name != "BufScadaPOUS")
            { doc.Error = "корень — не BufScadaPOUS"; return doc; }
            var pous = xd.Root.Element("POUS")?.Elements("OnePOU").ToList() ?? new List<XElement>();
            if (pous.Count == 0) { doc.Error = "в шаблоне нет POUS/OnePOU"; return doc; }
            foreach (var pou in pous)
            {
                var page = new PouPreviewPage
                {
                    Name = ((string?)pou.Attribute("NAME") ?? "").Trim(),
                    TypeKey = ((string?)pou.Attribute("Disc") ?? "").Trim()
                };
                if (page.TypeKey.Length == 0) page.TypeKey = page.Name;
                ReadBlocks(pou, page);
                ReadLinks(pou, page);
                ReadPrims(pou, page);
                BuildPorts(page);
                ComputeBounds(page);
                doc.Pages.Add(page);
            }
            return doc;
        }

        private static void ReadBlocks(XElement pou, PouPreviewPage page)
        {
            foreach (var b in pou.Element("ISAGraf")?.Element("Blocks")?.Elements("Block") ?? Enumerable.Empty<XElement>())
            {
                var g = b.Element("Graphics");
                var prm = b.Element("Params");
                page.Blocks.Add(new PouPreviewBlock
                {
                    T11Id = (string?)b.Attribute("T11ID") ?? "",
                    Info = ((string?)b.Attribute("Info") ?? "").Trim(),
                    T11Text = ((string?)prm?.Attribute("T11Text") ?? "").Trim(),
                    GroBjType = ((string?)b.Attribute("GROBJTYPE") ?? "").Trim(),
                    X = IntOf(g, "X"), Y = IntOf(g, "Y"),
                    W = IntOf(g, "WIDTH"), H = IntOf(g, "HEIGHT"),
                    CardId = ((string?)prm?.Attribute("cardId") ?? "").Trim(),
                    Iv = ((string?)prm?.Element("IV") ?? "").Trim(),
                    Ci = IntOf(prm, "CI"),
                    Co = IntOf(prm, "CO")
                });
            }
        }

        private static void ReadLinks(XElement pou, PouPreviewPage page)
        {
            foreach (var l in pou.Element("ISAGraf")?.Element("Links")?.Elements("Link") ?? Enumerable.Empty<XElement>())
            {
                var link = new PouPreviewLink
                {
                    FromId = FirstId((string?)l.Element("FirstPoint")?.Attribute("FP")),
                    ToId = FirstId((string?)l.Element("LastPoint")?.Attribute("LP")),
                    FromPort = PinName((string?)l.Element("FirstPoint")?.Attribute("FP")),
                    ToPort = PinName((string?)l.Element("LastPoint")?.Attribute("LP"))
                };
                string pl = (string?)l.Element("PointList")?.Attribute("PL") ?? "";
                foreach (Match m in PointRe.Matches(pl))
                    link.Points.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                                     int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
                page.Links.Add(link);
            }
        }

        private static void ReadPrims(XElement pou, PouPreviewPage page)
        {
            foreach (var p in pou.Element("GrObj")?.Elements("OnePrim") ?? Enumerable.Empty<XElement>())
            {
                // F136: из PARAMS берётся только [TEXT], остальные ключи — настройки текста
                // ([FONTID], [USERFONT], [HINT], [DELTAST], [LINEHEIGHT]), они больше не «липнут»
                // к подписи, а применяются к её отрисовке в окне предпросмотра
                string raw = (string?)p.Element("PARAMS") ?? "";
                var style = PouPreviewTextStyle.Parse(raw);
                string objType = ((string?)p.Attribute("OBJTYPE") ?? "").Trim();
                if (objType.Length == 0) objType = "1";
                var prim = new PouPreviewPrim
                {
                    X = IntOf(p, "X"), Y = IntOf(p, "Y"), W = IntOf(p, "WIDTH"), H = IntOf(p, "HEIGHT"),
                    ObjType = objType,
                    Text = style.Text,
                    Hint = style.Hint,
                    FontFamily = style.FontFamily,
                    FontSizePt = style.FontSizePt,
                    FontSize = style.FontSize,
                    Bold = style.Bold,
                    Italic = style.Italic,
                    ColorHex = style.ColorHex,
                    LineHeight = style.LineHeight,
                    CharSpacing = style.CharSpacing,
                    RawParams = raw
                };
                // F159: рамка/линия — графика схемы: цвет контура из PENCOLOR, ломаная из [PL]
                if (prim.IsShape)
                {
                    prim.ColorHex = PouPreviewTextStyle.ColorRefToHex(IntOf(p, "PenColor"));
                    foreach (Match m in PointRe.Matches(raw))
                        prim.Points.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                                         int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
                }
                page.Prims.Add(prim);
            }
        }

        /// <summary>F136: собрать именованные входы/выходы блоков из связей. Имя выхода — 3-е поле
        /// <c>FirstPoint FP</c> (якорь — первая точка <c>PL</c>, правый край источника), имя входа —
        /// 3-е поле <c>LastPoint LP</c> (якорь — последняя точка <c>PL</c>, левый край приёмника).
        /// Числовые имена («0», «1» — безымянные пины ISaGRAF) пропускаются.</summary>
        private static void BuildPorts(PouPreviewPage page)
        {
            if (page.Links.Count == 0 || page.Blocks.Count == 0) return;
            var byId = new Dictionary<string, PouPreviewBlock>(StringComparer.Ordinal);
            foreach (var b in page.Blocks)
                if (b.T11Id.Length > 0 && !byId.ContainsKey(b.T11Id)) byId[b.T11Id] = b;
            var numeric = new HashSet<string>(StringComparer.Ordinal);

            foreach (var link in page.Links)
            {
                if (byId.TryGetValue(link.FromId, out var src))
                {
                    var at = link.Points.Count > 0 ? link.Points[0] : OutAnchor(src);
                    AddPort(src.Outputs, link.FromPort, at, src.T11Id, numeric);
                }
                if (byId.TryGetValue(link.ToId, out var dst))
                {
                    var at = link.Points.Count > 0 ? link.Points[link.Points.Count - 1] : InAnchor(dst);
                    AddPort(dst.Inputs, link.ToPort, at, dst.T11Id, numeric);
                }
            }
            foreach (var b in page.Blocks)
            {
                b.Outputs.Sort((x, y) => x.Y != y.Y ? x.Y.CompareTo(y.Y) : string.CompareOrdinal(x.Name, y.Name));
                b.Inputs.Sort((x, y) => x.Y != y.Y ? x.Y.CompareTo(y.Y) : string.CompareOrdinal(x.Name, y.Name));
            }
            page.NumericPortCount = numeric.Count;
        }

        private static void AddPort(List<PouPreviewPort> ports, string name, (int X, int Y) at,
            string blockId, HashSet<string> numeric)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return; // пин без имени — подписывать нечем
            bool isNumeric = name.All(char.IsDigit);
            if (isNumeric)
            {
                numeric.Add(blockId + "|" + name); // «0», «1»… — скрыты, но посчитаны для статуса
                return;
            }
            foreach (var p in ports)
                if (string.Equals(p.Name, name, StringComparison.Ordinal)) return; // один пин — одна подпись
            ports.Add(new PouPreviewPort { Name = name, X = at.X, Y = at.Y, IsNumeric = false });
        }

        /// <summary>Якорь выхода, если у связи нет точек: середина правого ребра блока.</summary>
        private static (int X, int Y) OutAnchor(PouPreviewBlock b) => (b.X + Math.Max(1, b.W), b.Y + Math.Max(1, b.H) / 2);

        /// <summary>Якорь входа, если у связи нет точек: середина левого ребра блока.</summary>
        private static (int X, int Y) InAnchor(PouPreviewBlock b) => (b.X, b.Y + Math.Max(1, b.H) / 2);

        private static void ComputeBounds(PouPreviewPage page)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0;
            void Add(int x, int y, int w, int h)
            {
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x + Math.Max(1, w) > maxX) maxX = x + Math.Max(1, w);
                if (y + Math.Max(1, h) > maxY) maxY = y + Math.Max(1, h);
            }
            foreach (var b in page.Blocks) Add(b.X, b.Y, b.W, b.H);
            foreach (var p in page.Prims)
            {
                // F159: линия/ломаная графики выходит за объявленные WIDTH/HEIGHT — берём её точки
                if (p.IsShape && p.Points.Count > 0)
                {
                    foreach (var pt in p.Points) Add(pt.X, pt.Y, 0, 0);
                    continue;
                }
                // F136: подпись может быть шире/выше объявленного WIDTH/HEIGHT (шрифт из [USERFONT])
                int w = Math.Max(p.W, (int)PouPreviewTextStyle.EstimateWidth(p.Text, p.FontSize));
                int h = Math.Max(p.H, (int)Math.Ceiling(p.LineHeight > 0 ? p.LineHeight : p.FontSize * 1.35));
                Add(p.X, p.Y, w, h);
            }
            foreach (var l in page.Links) foreach (var pt in l.Points) Add(pt.X, pt.Y, 0, 0);
            // F136: подписи пинов выходят за габариты блока (выходы — вправо, входы — влево)
            // и стоят НАД линией связи, чтобы линия не перечёркивала имя пина
            foreach (var b in page.Blocks)
            {
                foreach (var port in b.Outputs)
                {
                    int w = PortLabelWidth(port.Name);
                    Add(port.X, port.Y - PortLabelHeight - PortLabelLineGap, w + PortLabelGap,
                        PortLabelHeight + PortLabelLineGap);
                }
                foreach (var port in b.Inputs)
                {
                    int w = PortLabelWidth(port.Name);
                    Add(port.X - w - PortLabelGap, port.Y - PortLabelHeight - PortLabelLineGap,
                        w + PortLabelGap, PortLabelHeight + PortLabelLineGap);
                }
            }
            if (minX == int.MaxValue) { minX = minY = 0; maxX = maxY = 1; }
            page.MinX = minX; page.MinY = minY; page.MaxX = maxX; page.MaxY = maxY;
        }

        /// <summary>F136: размер шрифта подписей пинов в окне предпросмотра (px).</summary>
        public const double PortLabelFontSize = 8;

        /// <summary>F136: отступ подписи пина от ребра блока (px).</summary>
        public const int PortLabelGap = 3;

        /// <summary>F136: высота строки подписи пина (px).</summary>
        public const int PortLabelHeight = 12;

        /// <summary>F136: зазор между подписью пина и линией связи — подпись стоит НАД линией,
        /// иначе линия проходит через середину имени входа/выхода.</summary>
        public const int PortLabelLineGap = 2;

        /// <summary>F136: оценка ширины подписи пина (px).</summary>
        public static int PortLabelWidth(string? name) =>
            (int)PouPreviewTextStyle.EstimateWidth(name, PortLabelFontSize);

        private static int IntOf(XElement? el, string attr) =>
            int.TryParse((string?)el?.Attribute(attr), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

        private static string FirstId(string? point) =>
            string.IsNullOrWhiteSpace(point) ? "" : point!.Split(new[] { (char)124 })[0].Trim();

        /// <summary>F136: имя пина — 3-е поле <c>FP/LP</c> (формат «T11ID|IsInput|Пин|0,0,W,H»).</summary>
        private static string PinName(string? point)
        {
            if (string.IsNullOrWhiteSpace(point)) return "";
            string[] parts = point!.Split(new[] { (char)124 });
            return parts.Length > 2 ? parts[2].Trim() : "";
        }
    }
}
