using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace IO_PJT.Services
{
    /// <summary>F164: объект TEHOBJ из XML тех. объектов SCADA (марка, шаблон, каналы, ISA-карты).</summary>
    public sealed class ScadaTechObjectXmlObject
    {
        public int Index { get; set; }
        public string Marka { get; set; } = "";
        public string Template { get; set; } = "";
        public string ObjType { get; set; } = "";
        public string Kks { get; set; } = "";
        public List<XElement> IsaCards { get; } = new();
        public Dictionary<string, XElement> Params { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>ISA-карта по имени типа (TYPENAME): первая подходящая.</summary>
        public XElement? Card(string typeName) =>
            IsaCards.FirstOrDefault(c => string.Equals(
                (string?)c.Attribute("TYPENAME") ?? "", typeName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>F164: разобранный файл тех. объектов (XDocument с сохранением пробелов +
    /// индекс объектов/шаблонов/типов для сводки окна).</summary>
    public sealed class ScadaTechObjectXmlSnapshot
    {
        public string Path { get; set; } = "";
        public XDocument? Document { get; set; }
        public List<ScadaTechObjectXmlObject> Objects { get; } = new();
        public Dictionary<string, int> Templates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> Types { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int ParamCount { get; set; }
        public int CardsWithValue { get; set; }

        /// <summary>Прочитать XML (PreserveWhitespace — запись меняет только значения атрибутов).</summary>
        public static ScadaTechObjectXmlSnapshot Load(string path)
        {
            var snap = new ScadaTechObjectXmlSnapshot { Path = path };
            var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            snap.Document = doc;
            int index = 0;
            foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "TEHOBJ"))
            {
                var obj = new ScadaTechObjectXmlObject
                {
                    Index = index++,
                    Marka = (string?)el.Attribute("MARKA") ?? "",
                    Template = (string?)el.Attribute("TEMPLATENAME") ?? "",
                    ObjType = (string?)el.Attribute("OBJTYPENAME") ?? "",
                    Kks = (string?)el.Attribute("KKS") ?? ""
                };
                foreach (var p in el.Descendants().Where(e => e.Name.LocalName == "PARAM"))
                {
                    string name = (string?)p.Attribute("PARAMNAME") ?? "";
                    if (name.Length > 0) obj.Params[name] = p;
                    snap.ParamCount++;
                }
                foreach (var c in el.Descendants().Where(e => e.Name.LocalName == "IsaCard"))
                {
                    obj.IsaCards.Add(c);
                    string type = (string?)c.Attribute("TYPENAME") ?? "";
                    if (type.Length > 0)
                        snap.Types[type] = snap.Types.TryGetValue(type, out int n) ? n + 1 : 1;
                    if (!string.IsNullOrEmpty((string?)c.Attribute("INITIALVALUE")))
                        snap.CardsWithValue++;
                }
                if (obj.Template.Length > 0)
                    snap.Templates[obj.Template] = snap.Templates.TryGetValue(obj.Template, out int t) ? t + 1 : 1;
                snap.Objects.Add(obj);
            }
            return snap;
        }
    }
}
