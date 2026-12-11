using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F154: карточка POU — запись <c>ISACARDSINFO/rec</c>. В SCADA это переменная
    /// (тег), которую создаёт импорт POU: <c>Info</c> = «Марка + PREFIX объекта состава»,
    /// <c>Name</c> = «NAME строки перечня + DISC», <c>KLPath</c> = классификатор строки
    /// (сегменты через 0x08), <c>ID</c> = условный ID (<c>cardId</c> блока).</summary>
    public sealed class ScadaPouCard
    {
        public long Id { get; set; }
        public string Info { get; set; } = "";
        public string Name { get; set; } = "";
        public string SSize { get; set; } = "0";
        public int IsRetain { get; set; } = -1;

        /// <summary>Классификатор с РЕАЛЬНЫМИ разделителями 0x08 (в XML пишется через
        /// <see cref="ScadaPouFileBuilder.PathSeparatorPlaceholder"/>).</summary>
        public string KLPath { get; set; } = "";

        public override string ToString() => Id + " " + Info;
    }

    /// <summary>F154: результат сборки POU по перечню тех.объектов — файлы, предупреждения и
    /// счётчики (POU, блоки, связи, подписи, карточки).</summary>
    public sealed class ScadaPouBuildOutput
    {
        public List<(string FileName, string Xml)> Files { get; } = new();
        public List<string> Warnings { get; } = new();
        public int PouCount { get; set; }
        public int BlockCount { get; set; }
        public int LinkCount { get; set; }
        public int PrimCount { get; set; }
        public int CardCount { get; set; }

        public string Summary =>
            $"F154: файлов {Files.Count}, POU {PouCount} (блоков {BlockCount}, связей {LinkCount}, " +
            $"подписей {PrimCount}), карточек {CardCount}, предупреждений {Warnings.Count}";
    }

    /// <summary>F154: сборка ПОЛНОГО POU SCADA (формат выгрузки экземпляра, <c>BufScadaPOUS</c>)
    /// по строке перечня тех.объектов и шаблону библиотеки. В отличие от F144 (каркас схемы)
    /// формируется всё, что нужно импорту: шапка <c>Common</c>, <c>OnePOU</c> с ID/POUNum/PARAMS,
    /// блоки с <c>Info</c> = имя карточки, <c>IsaObjId</c> и <c>IV</c> (INITIALVALUE состава),
    /// <c>Gotos</c>, связи с атрибутами, подписи с полным набором атрибутов, <c>ISAOBJSINFO</c>,
    /// <c>ISACARDSINFO</c> и <c>COLORSTYLES</c>.
    /// Чего в библиотеке нет (и чем генерация отличается от выгрузки живого экземпляра):
    /// <c>Link/@Negative</c> и <c>UserEdit</c> (правки экземпляра — берутся из настроек),
    /// координаты после ручных перемещений, изменённые вручную тексты подписей.</summary>
    public static class ScadaPouFileBuilder
    {
        /// <summary>Разделитель сегментов классификатора в выгрузке SCADA — символ 0x08.
        /// В XML его записать напрямую нельзя (недопустимый символ), поэтому при сериализации
        /// он заменяется плейсхолдером, а после — обратно.</summary>
        public const char GroupSeparator = '\u0008';

        /// <summary>Плейсхолдер разделителя в XML (символ области частного использования BMP:
        /// допустим в XML и не встречается в данных).</summary>
        public const string PathSeparatorPlaceholder = "\uE000";

        /// <summary>Имена встроенных блоков (GROBJTYPE 35, у них пустой TYPENAME) по IsaObjId.
        /// Значения сняты с выгрузок SCADA заказчика (Work\_Шаблоны, Work\OUT): -1 «*»,
        /// -9 «=», -12 «AND», -32 «NOT», -33 «OR».</summary>
        public const string DefaultBuiltinNames = "-1=*;-9==;-12=AND;-32=NOT;-33=OR";

        // ================== публичный вход ==================

        /// <summary>Собрать файлы POU по плану генерации (группы «контроллер × шаблон»,
        /// пагинация <see cref="ScadaPouGenSettings.PouPerFile"/>).</summary>
        public static ScadaPouBuildOutput Build(ScadaLibraryCatalog? catalog, ScadaPouGenResult? plan,
            ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            var output = new ScadaPouBuildOutput();
            if (catalog == null)
            {
                output.Warnings.Add("библиотека типов SCADA не открыта — POU не собраны");
                return output;
            }
            if (plan == null) return output;

            var allCards = new HashSet<long>();
            foreach (var group in plan.Groups)
            {
                if (group.Entries.Count == 0) continue;
                int per = s.PouPerFile > 0 ? s.PouPerFile : group.Entries.Count;
                int seq = 0;
                for (int start = 0; start < group.Entries.Count; start += per)
                {
                    seq++;
                    var cards = new List<ScadaPouCard>();
                    var isaInfos = new SortedDictionary<long, (string Info, string LibName)>();
                    var pous = new List<XElement>();
                    int end = Math.Min(start + per, group.Entries.Count);
                    for (int i = start; i < end; i++)
                    {
                        var pou = BuildOnePou(catalog, group.Entries[i], s, i, cards, isaInfos, output);
                        if (pou != null) pous.Add(pou);
                    }
                    if (pous.Count == 0) continue;
                    string xml = BuildDocument(pous, cards, isaInfos, s, output);
                    output.Files.Add((group.BaseFileName + "_" + seq + ".xml", xml));
                    output.PouCount += pous.Count;
                    foreach (var card in cards) allCards.Add(card.Id);
                }
            }
            output.CardCount = allCards.Count;
            return output;
        }

        /// <summary>Собрать один POU (предпросмотр / проверка строки перечня). Результат —
        /// документ из одного POU с той же шапкой и карточками, что и при генерации.</summary>
        public static ScadaPouBuildOutput BuildPou(ScadaLibraryCatalog? catalog, ScadaLibraryTemplate? template,
            ScadaTechObjectRow? row, ScadaPouGenSettings? settings = null)
        {
            var output = new ScadaPouBuildOutput();
            if (catalog == null)
            {
                output.Warnings.Add("библиотека типов SCADA не открыта — POU не собран");
                return output;
            }
            if (template == null)
            {
                output.Warnings.Add("шаблон библиотеки не определён — POU не собран");
                return output;
            }
            string marka = (row?.Marka ?? "").Trim();
            var plan = new ScadaPouGenResult();
            var group = new ScadaPouFileGroup
            {
                Controller = (row?.PlcName ?? "").Trim(),
                OwnerTypeName = template.OwnerTypeName,
                TemplateKey = ScadaPouObjectRules.TemplateKey(template.OwnerTypeName, template.Id),
                TemplateName = template.Name,
                TemplateId = template.Id
            };
            group.Entries.Add(new ScadaPouEntry
            {
                Marka = marka.Length > 0 ? marka : template.Name,
                Controller = (row?.PlcName ?? "").Trim(),
                Template = template,
                Row = row
            });
            plan.Groups.Add(group);
            plan.RowCount = 1;
            plan.PouCount = 1;
            return Build(catalog, plan, settings);
        }

        // ================== один POU ==================

        private static XElement? BuildOnePou(ScadaLibraryCatalog catalog, ScadaPouEntry entry,
            ScadaPouGenSettings s, int index, List<ScadaPouCard> cards,
            SortedDictionary<long, (string Info, string LibName)> isaInfos, ScadaPouBuildOutput output)
        {
            var template = entry.Template;
            if (template == null)
            {
                output.Warnings.Add($"{entry.Marka}: шаблон не разрешён — POU пропущен");
                return null;
            }
            var type = catalog.FindType(template.OwnerTypeId) ?? catalog.FindTypeByName(template.OwnerTypeName);
            if (type == null)
                output.Warnings.Add($"{entry.Marka}: тип «{template.OwnerTypeName}» не найден в библиотеке — " +
                                    "карточки будут без PREFIX/DISC/INITIALVALUE");
            var isaById = new Dictionary<long, ScadaLibraryIsa>();
            if (type != null)
                foreach (var isa in type.IsaObjects) isaById[isa.Id] = isa;

            string marka = (entry.Marka ?? "").Trim();
            string rowName = (entry.Row?.Name ?? "").Trim();
            if (rowName.Length == 0)
            {
                rowName = marka;
                if (marka.Length > 0)
                    output.Warnings.Add($"{marka}: пустое Наименование строки — имя карточек взято из Марки");
            }

            // 1) карточки: используются только объекты состава, на которые ссылается шаблон;
            //    порядок — как в выгрузке SCADA (по Info, ordinal), ID — по порядку
            var cardIds = BuildCards(template, isaById, marka, rowName, entry.Row, s, index, cards, output);
            var cardInfoById = new Dictionary<long, string>();
            foreach (var card in cards) cardInfoById[card.Id] = card.Info;

            // 2) блоки: сначала все непустые примитивы (по убыванию GROBJTYPE, как в выгрузке),
            //    затем резерв ID под связи (в XML они ID не содержат), затем подписи
            var blockPrims = template.Primitives
                .Where(p => !p.IsConnection && !IsLabel(p))
                .OrderByDescending(GroBjTypeNumber)
                .ToList();
            var labelPrims = template.Primitives.Where(IsLabel).ToList();
            var linkPrims = template.Primitives.Where(p => p.IsConnection).ToList();

            long nextId = s.BaseT11Id + (long)index * s.IdStride;
            var blockIds = new Dictionary<long, long>();
            foreach (var p in blockPrims) blockIds[p.Id] = nextId++;
            nextId += linkPrims.Count;
            var labelIds = new Dictionary<long, long>();
            foreach (var p in labelPrims) labelIds[p.Id] = nextId++;

            var blocks = new XElement("Blocks");
            foreach (var p in blockPrims)
            {
                long cardId = p.CardId > 0 && cardIds.TryGetValue(p.CardId, out long mapped) ? mapped : 0;
                string info = InfoOf(p, cardId > 0 && cardInfoById.TryGetValue(cardId, out string? ci) ? ci : null,
                    s, marka, output);
                string iv = p.CardId > 0 && isaById.TryGetValue(p.CardId, out var isa)
                    ? ScadaPouObjectRules.RenderValue(isa.InitialValue, marka)
                    : "";
                blocks.Add(BuildBlock(p, blockIds[p.Id], info, cardId, iv));
                output.BlockCount++;

                if (p.ObjMsId > 0 && p.TypeName.Length > 0 && !isaInfos.ContainsKey(p.ObjMsId))
                    isaInfos[p.ObjMsId] = (p.TypeName, p.LibName);
            }

            var links = new XElement("Links");
            foreach (var p in linkPrims)
            {
                links.Add(BuildLink(p, blockIds, s, marka, output));
                output.LinkCount++;
            }

            var prims = new XElement("GrObj");
            if (s.IncludeLabels)
            {
                foreach (var p in labelPrims)
                {
                    prims.Add(BuildLabel(p, labelIds[p.Id], marka));
                    output.PrimCount++;
                }
            }

            long pouId = s.BasePouId + (long)index;
            int pouNum = s.BasePouNum + index;
            string pouName = marka.Length > 0 ? marka : (template.Name.Length > 0 ? template.Name : "tpl_" + template.Id);
            int width = s.PouWidth > 0 ? s.PouWidth : template.Width;
            int height = s.PouHeight > 0 ? s.PouHeight : template.Height;
            return new XElement("OnePOU",
                new XAttribute("ID", pouId),
                new XAttribute("NAME", pouName),
                new XAttribute("isFBD", "1"),
                new XAttribute("GroupID", "0"),
                new XAttribute("Enabled", "1"),
                new XAttribute("POUNum", pouNum),
                new XAttribute("Disc", s.PouDisc ?? ""),
                new XElement("PARAMS",
                    new XAttribute("DPARAMS", "3"),
                    new XAttribute("HEIGHT", height),
                    new XAttribute("WIDTH", width),
                    new XAttribute("SHABLONPAGEID", "0"),
                    new XAttribute("FONCOLOR", "16777215"),
                    new XAttribute("PRINTWIDTH", "0"),
                    new XAttribute("PRINTHEIGHT", "0"),
                    new XAttribute("PRINTPAGEA4", "8")),
                new XElement("ISAGraf", blocks, new XElement("Gotos"), links),
                prims);
        }

        /// <summary>Карточки POU: по используемым <c>CARDID</c> шаблона, в порядке Info (ordinal),
        /// ID = BaseCardId + номер POU × шаг + порядковый номер.</summary>
        private static Dictionary<long, long> BuildCards(ScadaLibraryTemplate template,
            Dictionary<long, ScadaLibraryIsa> isaById, string marka, string rowName,
            ScadaTechObjectRow? row, ScadaPouGenSettings s, int index, List<ScadaPouCard> cards,
            ScadaPouBuildOutput output)
        {
            var map = new Dictionary<long, long>();
            var used = template.Primitives.Where(p => p.CardId > 0)
                .Select(p => p.CardId).Distinct().ToList();
            if (used.Count == 0) return map;

            string klPath = ClassifierPath(row?.UserGroup, s);
            if (klPath.Length == 0 && marka.Length > 0)
                output.Warnings.Add($"{marka}: пустой Классификатор (USERGROUP) — KLPath карточек будет пустым");

            var planned = used.Select(id =>
                {
                    isaById.TryGetValue(id, out var isa);
                    string prefix = (isa?.Prefix ?? "").Trim();
                    string disc = (isa?.Disc ?? "").Trim();
                    return (CardId: id, Isa: isa, Info: marka + prefix,
                            Name: disc.Length > 0 ? (rowName + " " + disc).Trim() : rowName);
                })
                .OrderBy(c => c.Info, StringComparer.Ordinal)
                .ThenBy(c => c.CardId)
                .ToList();

            long baseCard = s.BaseCardId + (long)index * s.IdStride;
            for (int n = 0; n < planned.Count; n++)
            {
                var item = planned[n];
                if (item.Isa == null)
                    output.Warnings.Add($"{marka}: объект состава {item.CardId} отсутствует в типе " +
                                        $"«{template.OwnerTypeName}» — карточка без PREFIX/DISC");
                long id = baseCard + n;
                map[item.CardId] = id;
                cards.Add(new ScadaPouCard
                {
                    Id = id,
                    Info = item.Info,
                    Name = item.Name,
                    SSize = item.Isa != null && item.Isa.SSize.Length > 0 ? item.Isa.SSize : "0",
                    IsRetain = -1,
                    KLPath = klPath
                });
            }
            return map;
        }

        private static XElement BuildBlock(ScadaSchemePrimitive p, long t11Id, string info, long cardId, string iv)
        {
            var par = new XElement("Params",
                new XAttribute("T11Text", p.Text ?? ""),
                new XAttribute("CI", p.Ci),
                new XAttribute("CO", p.Co),
                new XAttribute("VMODE", p.VMode),
                new XAttribute("Commented", p.IsComment ? "true" : "false"),
                new XAttribute("IsaObjId", p.ObjMsId),
                new XAttribute("cardId", cardId));
            if (cardId > 0)
                par.Add(iv.Length > 0 ? new XElement("IV", iv) : new XElement("IV"));
            return new XElement("Block",
                new XAttribute("GROBJTYPE", p.GroBjType ?? ""),
                new XAttribute("Info", info),
                new XAttribute("T11ID", t11Id),
                new XElement("Graphics",
                    new XAttribute("X", p.X), new XAttribute("Y", p.Y),
                    new XAttribute("WIDTH", p.W), new XAttribute("HEIGHT", p.H)),
                par);
        }

        private static XElement BuildLink(ScadaSchemePrimitive p, Dictionary<long, long> blockIds,
            ScadaPouGenSettings s, string marka, ScadaPouBuildOutput output)
        {
            string fp = RemapEnd(p.Values.Get("FP"), blockIds, marka, output);
            string lp = RemapEnd(p.Values.Get("LP"), blockIds, marka, output);
            string bn = p.Values.Get("BN").Trim();
            if (bn.Length == 0) bn = "-1";
            string ct = p.Values.Get("CT").Trim();
            if (ct.Length == 0) ct = "0";
            return new XElement("Link",
                new XAttribute("Negative", s.LinkNegative ? "true" : "false"),
                new XAttribute("asPointer", "false"),
                new XAttribute("UserEdit", s.LinkUserEdit ? "true" : "false"),
                new XAttribute("Color", "0"),
                new XAttribute("GetBitNum", bn),
                new XAttribute("ConvertTo", ct),
                new XElement("PointList", new XAttribute("PL", p.Values.Get("PL").Trim())),
                new XElement("FirstPoint", new XAttribute("FP", fp)),
                new XElement("LastPoint", new XAttribute("LP", lp)));
        }

        private static XElement BuildLabel(ScadaSchemePrimitive p, long t11Id, string marka) =>
            new("OnePrim",
                new XAttribute("SourceT11ID", t11Id),
                new XAttribute("X", p.X),
                new XAttribute("Y", p.Y),
                new XAttribute("WIDTH", p.W),
                new XAttribute("HEIGHT", p.H),
                new XAttribute("OBJTYPE", "1"),
                new XAttribute("GRNUM", p.GrNum),
                new XAttribute("DRAWTYPE", p.DrawType),
                new XAttribute("PenParams", p.PenParams),
                new XAttribute("PenColor", p.PenColor),
                new XAttribute("BrushColor", p.BrushColor),
                new XAttribute("GradColor", p.GradColor),
                new XAttribute("ScriptName", ""),
                new XElement("PARAMS", ScadaPouObjectRules.RenderValue(p.Params, marka)));

        /// <summary>Конец связи «ID|флаг|порт|a,b,c,d»: ID переводится на ID сгенерированного блока,
        /// флаг нормализуется как в выгрузке SCADA (True/False).</summary>
        private static string RemapEnd(string raw, Dictionary<long, long> blockIds, string marka,
            ScadaPouBuildOutput output)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0) return "";
            var parts = text.Split('|');
            long id = ParseLong(parts.Length > 0 ? parts[0] : "");
            string flag = parts.Length > 1 && IsTrue(parts[1]) ? "True" : "False";
            string port = parts.Length > 2 ? parts[2].Trim() : "";
            string quad = parts.Length > 3 ? parts[3].Trim() : "";
            long mapped = id;
            if (id == 0)
                output.Warnings.Add($"{marka}: связь с несвязанным концом (0) — перенесена как есть");
            else if (blockIds.TryGetValue(id, out long found)) mapped = found;
            else
                output.Warnings.Add($"{marka}: конец связи {id} не найден среди блоков шаблона");
            string result = mapped.ToString(CultureInfo.InvariantCulture) + "|" + flag +
                            (port.Length > 0 ? "|" + port : "");
            if (quad.Length > 0) result += "|" + quad;
            return result;
        }

        /// <summary>Info блока: имя карточки (cardId &gt; 0), иначе TYPENAME, иначе текст константы,
        /// иначе имя встроенного блока по IsaObjId (в библиотеке его нет).</summary>
        private static string InfoOf(ScadaSchemePrimitive p, string? cardInfo, ScadaPouGenSettings s,
            string marka, ScadaPouBuildOutput output)
        {
            if (!string.IsNullOrEmpty(cardInfo)) return cardInfo!;
            if (p.TypeName.Length > 0) return p.TypeName;
            string text = (p.Text ?? "").Trim();
            if (p.GroBjType == "34") return text.Length > 0 ? text : "0";
            if (p.GroBjType == "35")
            {
                var names = ParseBuiltinNames(s.BuiltinNames);
                if (names.TryGetValue(p.ObjMsId, out string? name) && name.Length > 0) return name;
                output.Warnings.Add($"{marka}: имя встроенного блока IsaObjId={p.ObjMsId} не задано " +
                                    "(настройка «Имена встроенных блоков») — подставлено OP" + Math.Abs(p.ObjMsId));
                return "OP" + Math.Abs(p.ObjMsId).ToString(CultureInfo.InvariantCulture);
            }
            return text;
        }

        /// <summary>Разобрать настройку имён встроенных блоков: «-33=OR;-12=AND» →
        /// словарь IsaObjId → имя (пустые пары игнорируются).</summary>
        public static Dictionary<long, string> ParseBuiltinNames(string? text)
        {
            var map = new Dictionary<long, string>();
            string src = text ?? "";
            foreach (string part in src.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq).Trim();
                if (!long.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id == 0)
                    continue;
                string name = part.Substring(eq + 1).Trim();
                if (name.Length > 0) map[id] = name;
            }
            return map;
        }

        /// <summary>Классификатор строки: «[ВСЕ]\РСУ\EBSM\DVG0033-01» →
        /// «РСУ + 0x08 + EBSM + 0x08 + DVG0033-01» (первый сегмент-корень отбрасывается,
        /// если это «[ВСЕ]»/«[Все]»). Возвращает путь с РЕАЛЬНЫМ 0x08.</summary>
        public static string ClassifierPath(string? userGroup, ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            var parts = (userGroup ?? "")
                .Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();
            if (s.DropUserGroupRoot && parts.Count > 1 && IsAllRoot(parts[0])) parts.RemoveAt(0);
            return string.Join(GroupSeparator.ToString(), parts);
        }

        private static bool IsAllRoot(string segment)
        {
            string t = segment.Trim().Trim('[', ']').Trim();
            return string.Equals(t, "ВСЕ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, "Все технологические", StringComparison.OrdinalIgnoreCase);
        }

        // ================== документ ==================

        private static string BuildDocument(IEnumerable<XElement> pous, List<ScadaPouCard> cards,
            SortedDictionary<long, (string Info, string LibName)> isaInfos, ScadaPouGenSettings s,
            ScadaPouBuildOutput output)
        {
            var root = new XElement("BufScadaPOUS",
                new XElement("Common",
                    new XAttribute("VER", s.FileVersion ?? ""),
                    new XAttribute("Project", s.Project ?? ""),
                    new XAttribute("isCut", "false"),
                    new XAttribute("isFFB", "false"),
                    new XAttribute("ControllerTypeName", s.ControllerTypeName ?? ""),
                    new XAttribute("ControllerID", s.ControllerId ?? ""),
                    new XAttribute("ResuorceID", s.ResourceId ?? "")),
                new XElement("POUS", pous));

            var colorStyles = BuildColorStyles(s, output);
            if (colorStyles != null) root.Add(colorStyles);

            if (isaInfos.Count > 0)
                root.Add(new XElement("ISAOBJSINFO", isaInfos.Select(kv =>
                    new XElement("rec",
                        new XAttribute("ID", kv.Key),
                        new XAttribute("Info", kv.Value.Info),
                        new XAttribute("LibName", kv.Value.LibName)))));

            var uniqueCards = cards
                .GroupBy(c => c.Id)
                .Select(g => g.First())
                .OrderBy(c => c.Info, StringComparer.Ordinal)
                .ThenBy(c => c.Id)
                .ToList();
            if (uniqueCards.Count > 0)
                root.Add(new XElement("ISACARDSINFO", uniqueCards.Select(c =>
                    new XElement("rec",
                        new XAttribute("ID", c.Id),
                        new XAttribute("Info", c.Info),
                        new XAttribute("IsRetain", c.IsRetain),
                        new XAttribute("Name", c.Name),
                        new XAttribute("SSize", c.SSize),
                        new XAttribute("KLPath", ToPlaceholder(c.KLPath))))));

            string body = root.ToString(SaveOptions.DisableFormatting)
                .Replace(PathSeparatorPlaceholder, GroupSeparator.ToString())
                .Replace(" />", "/>");
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" + body;
        }

        private static XElement? BuildColorStyles(ScadaPouGenSettings s, ScadaPouBuildOutput output)
        {
            string text = (s.ColorStyles ?? "").Trim();
            if (text.Length == 0) return null;
            try
            {
                return XElement.Parse("<COLORSTYLES>" + text + "</COLORSTYLES>", LoadOptions.None);
            }
            catch (Exception ex)
            {
                output.Warnings.Add("цветовые стили не разобраны (ожидаются записи <rec ID=… />): " + ex.Message);
                return null;
            }
        }

        private static string ToPlaceholder(string path) =>
            string.IsNullOrEmpty(path) ? "" : path.Replace(GroupSeparator.ToString(), PathSeparatorPlaceholder);

        // ================== помощники ==================

        private static bool IsLabel(ScadaSchemePrimitive p) => (p.GroBjType ?? "").Trim() == "1";

        private static int GroBjTypeNumber(ScadaSchemePrimitive p) =>
            int.TryParse((p.GroBjType ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                ? n : 0;

        private static bool IsTrue(string? value)
        {
            string t = (value ?? "").Trim();
            return t == "1" || string.Equals(t, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static long ParseLong(string? raw) =>
            long.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
    }
}
