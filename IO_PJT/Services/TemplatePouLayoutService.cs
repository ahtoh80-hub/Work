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
    }

    /// <summary>F128: связь POU (точки ломаной + T11ID концов).</summary>
    public sealed class PouPreviewLink
    {
        public List<(int X, int Y)> Points { get; } = new();
        public string FromId { get; set; } = "";
        public string ToId { get; set; } = "";
    }

    /// <summary>F128: текстовая подпись [TEXT] POU.</summary>
    public sealed class PouPreviewPrim
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public string Text { get; set; } = "";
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
                    Iv = ((string?)prm?.Element("IV") ?? "").Trim()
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
                    ToId = FirstId((string?)l.Element("LastPoint")?.Attribute("LP"))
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
                string txt = (string?)p.Element("PARAMS") ?? "";
                txt = txt.Replace("[TEXT]=", "").Replace("\r", " ").Replace("\n", " ").Trim();
                page.Prims.Add(new PouPreviewPrim
                {
                    X = IntOf(p, "X"), Y = IntOf(p, "Y"), W = IntOf(p, "WIDTH"), H = IntOf(p, "HEIGHT"),
                    Text = txt.Length > 200 ? txt.Substring(0, 200) : txt
                });
            }
        }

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
            foreach (var p in page.Prims) Add(p.X, p.Y, p.W, p.H);
            foreach (var l in page.Links) foreach (var pt in l.Points) Add(pt.X, pt.Y, 0, 0);
            if (minX == int.MaxValue) { minX = minY = 0; maxX = maxY = 1; }
            page.MinX = minX; page.MinY = minY; page.MaxX = maxX; page.MaxY = maxY;
        }

        private static int IntOf(XElement? el, string attr) =>
            int.TryParse((string?)el?.Attribute(attr), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

        private static string FirstId(string? point) =>
            string.IsNullOrWhiteSpace(point) ? "" : point!.Split(new[] { (char)124 })[0].Trim();
    }
}
