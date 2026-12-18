using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F142: разбор экспорта библиотеки типов SCADA (например «Библиотека.xml»,
    /// SCADATA_VER 29) — <c>/root/SECTION/OTHER/OBJTYPE/CHILD/OBJTYPE</c> = библиотечные типы;
    /// у типа читаются ISAOBJLIST, OBJTYPEPARAMS, TEMPLATES (шаблоны схем: CONTENTS/grprim),
    /// OBJMS (HMI). Разбор потоковый: дерево типа грузится по одному элементу, поэтому файл
    /// в 44 МБ не держится в памяти целиком.</summary>
    public sealed class ScadaLibraryService
    {
        /// <summary>Точки ломаной <c>[PL]</c>: «(x,y)»; маркер «*» перед точкой сохраняется отдельно.</summary>
        private static readonly Regex PointRe = new(
            @"(?<star>\*)?\((?<x>-?\d+)\s*,\s*(?<y>-?\d+)\)", RegexOptions.Compiled);

        /// <summary>Прочитать библиотеку целиком. <paramref name="computeHash"/> — считать SHA-256
        /// (отпечаток редакции; можно отключить для больших файлов в тестах).</summary>
        public ScadaLibraryCatalog Load(string path, bool computeHash = true)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("не указан файл библиотеки", nameof(path));
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("файл библиотеки не найден: " + path, path);

            var catalog = new ScadaLibraryCatalog
            {
                FilePath = info.FullName,
                FileBytes = info.Length
            };

            var settings = new XmlReaderSettings
            {
                IgnoreWhitespace = true,
                IgnoreComments = true,
                DtdProcessing = DtdProcessing.Prohibit,
                CloseInput = true
            };

            int otherDepth = -1;
            ScadaLibraryGroup? currentGroup = null;
            using (var reader = XmlReader.Create(info.FullName, settings))
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    switch (reader.Name)
                    {
                        case "SCADATA_VER":
                            catalog.FormatVersion = Attr(reader, "VER") ?? "";
                            continue;
                        case "SECTION":
                            if (catalog.SectionText.Length == 0) catalog.SectionText = Attr(reader, "Text") ?? "";
                            continue;
                        case "OTHER":
                            otherDepth = reader.Depth;
                            continue;
                        case "COLORSTYLES":
                            // F156: палитра цветовых стилей проекта — по ней SCADA разрешает
                            // ссылки PENCOLOR/BRUSHCOLOR вида 0x20000000|(ID − 1)
                            ReadColorStyles(LoadSubtree(reader), catalog);
                            continue;
                        case "OBJTYPE" when otherDepth >= 0 && reader.Depth == otherDepth + 1:
                            var element = LoadSubtree(reader);
                            currentGroup = ReadTypeOrGroup(element, currentGroup, catalog);
                            continue;
                    }
                }
            }

            FinishCatalog(catalog, computeHash);
            return catalog;
        }

        /// <summary>Контейнер <c>OTHER/OBJTYPE</c>: группа, если внутри есть <c>CHILD/OBJTYPE</c>,
        /// иначе — обычный (плоский) библиотечный тип.</summary>
        /// <summary>F156: палитра цветовых стилей проекта — <c>COLORSTYLES/rec</c> (ID/Name/Color).
        /// Экспорт библиотеки содержит почти всю палитру заказчика (31 запись в «Библиотека.xml»),
        /// экспорт POU — только ИСПОЛЬЗУЕМЫЕ им стили. Текст записей сохраняется для поля настроек.</summary>
        private static void ReadColorStyles(XElement element, ScadaLibraryCatalog catalog)
        {
            foreach (var rec in Children(element, "rec"))
            {
                long id = LongAttr(rec, "ID");
                if (id <= 0 || catalog.ColorStyles.Any(c => c.Id == id)) continue;
                catalog.ColorStyles.Add(new ScadaLibraryColorStyle
                {
                    Id = id,
                    Name = (Attr(rec, "Name") ?? "").Trim(),
                    Color = (int)LongAttr(rec, "Color")
                });
            }
            if (catalog.ColorStylesText.Length == 0 && element.Elements().Any())
                catalog.ColorStylesText = string.Join("\r\n",
                    element.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
        }

        /// <summary>F142: группа библиотечных типов</summary>
        private static ScadaLibraryGroup? ReadTypeOrGroup(XElement element, ScadaLibraryGroup? current,
            ScadaLibraryCatalog catalog)
        {
            var childTypes = Children(Find(element, "CHILD"), "OBJTYPE");
            if (childTypes.Count > 0)
            {
                var group = new ScadaLibraryGroup
                {
                    Id = LongAttr(element, "ID"),
                    Name = (Attr(element, "Name") ?? "").Trim(),
                    Disc = Val(element, "DISC")
                };
                foreach (var t in childTypes) AddType(t, group, catalog);
                catalog.Groups.Add(group);
                return group;
            }
            AddType(element, current, catalog);
            return current;
        }

        /// <summary>Добавить тип в каталог: группа берётся текущая, иначе — по GROUPID (или создаётся
        /// служебная группа «без группы»).</summary>
        private static void AddType(XElement element, ScadaLibraryGroup? current, ScadaLibraryCatalog catalog)
        {
            var type = ParseType(element);
            var group = current ?? GroupOf(catalog, type.GroupId);
            group.Types.Add(type);
            catalog.Types.Add(type);
            foreach (var template in type.Templates)
            {
                catalog.Templates.Add(template);
                foreach (var prim in template.Primitives)
                    catalog.PrimitiveTypeCounts[prim.GroBjType] =
                        (catalog.PrimitiveTypeCounts.TryGetValue(prim.GroBjType, out int seen) ? seen : 0) + 1;
            }
        }

        private static ScadaLibraryGroup GroupOf(ScadaLibraryCatalog catalog, long groupId)
        {
            var byId = catalog.Groups.FirstOrDefault(g => g.Id == groupId);
            if (byId != null) return byId;
            var created = new ScadaLibraryGroup
            {
                Id = groupId,
                Name = "(без группы)" + (groupId != 0 ? " " + groupId : ""),
                Disc = "плоские типы экспорта"
            };
            catalog.Groups.Add(created);
            return created;
        }
        /// <summary>Тип библиотеки: свойства, ISAOBJLIST, OBJTYPEPARAMS, TEMPLATES, счётчики HMI.</summary>
        private static ScadaLibraryType ParseType(XElement element)
        {
            var type = new ScadaLibraryType
            {
                Id = LongAttr(element, "ID"),
                Name = (Attr(element, "Name") ?? "").Trim(),
                Disc = Val(element, "DISC"),
                GroupId = LongVal(element, "GROUPID"),
                IsGroup = Val(element, "ISGROUP") == "1",
                DefPouId = LongVal(element, "DEFPOUID")
            };
            if (type.Name.Length == 0) type.Name = "тип " + type.Id;

            foreach (var isa in Children(Find(element, "ISAOBJLIST"), "ISAOBJ"))
            {
                type.IsaObjects.Add(new ScadaLibraryIsa
                {
                    Id = LongAttr(isa, "ID"),
                    IsaTName = Val(isa, "ISATNAME"),
                    LibName = Val(isa, "LIBNAME"),
                    KindObj = Val(isa, "KINDOBJ"),
                    Prefix = FirstNonEmpty(Val(isa, "PREFIX"), Attr(isa, "Prefix")),
                    Local = Val(isa, "LOCAL"),
                    InitialValue = Val(isa, "INITIALVALUE"),
                    SSize = Val(isa, "SSIZE"),
                    Disc = Val(isa, "DISC")
                });
            }

            foreach (var par in Children(Find(element, "OBJTYPEPARAMS"), "PARAM"))
            {
                type.Channels.Add(new ScadaLibraryChannel
                {
                    Id = LongAttr(par, "ID"),
                    Name = (Attr(par, "Name") ?? "").Trim(),
                    ValType = Val(par, "VALTYPE"),
                    PlcVarName = Val(par, "PLC_VARNAME"),
                    Disc = Val(par, "DISC"),
                    PGroupId = LongVal(par, "PGROUPID"),
                    IsLocal = Val(par, "ISLOCAL"),
                    SendGroup = Val(par, "SENDGROUP"),
                    IsManual = Val(par, "ISMANUAL"),
                    IsEv = Val(par, "ISEV")
                });
            }

            foreach (var tpl in Children(Find(element, "TEMPLATES"), "TEMPLATE"))
                type.Templates.Add(ParseTemplate(tpl, type));

            var hmi = Find(element, "OBJMS");
            if (hmi != null)
            {
                foreach (var one in hmi.Descendants()
                             .Where(e => string.Equals(e.Name.LocalName, "MSONE", StringComparison.OrdinalIgnoreCase)))
                {
                    int isMs = (int)LongOf(FirstNonEmpty(Attr(one, "isMS"), Val(one, "isMS")));
                    if (isMs == 3) type.HmiMnemoCount++;
                    else if (isMs == 4) type.HmiWindowCount++;
                    else type.HmiOtherCount++;
                }
            }
            return type;
        }
        /// <summary>Шаблон схемы: примитивы CONTENTS/grprim и связи (GROBJTYPE 20/21) с концами.</summary>
        private static ScadaLibraryTemplate ParseTemplate(XElement element, ScadaLibraryType owner)
        {
            long id = LongAttr(element, "ID");
            var template = new ScadaLibraryTemplate
            {
                Id = id,
                Name = (Attr(element, "Name") ?? "").Trim(),
                OwnerTypeId = owner.Id,
                OwnerTypeName = owner.Name,
                IsDefault = id != 0 && id == owner.DefPouId,
                Width = (int)LongVal(element, "WIDTH"),
                Height = (int)LongVal(element, "HEIGHT"),
                Disc = Val(element, "DISC")
            };

            var contents = Find(element, "CONTENTS");
            foreach (var gr in Children(contents, "grprim"))
                template.Primitives.Add(ParsePrimitive(gr));

            AttachEdges(template);
            return template;
        }

        /// <summary>Собрать связи шаблона из примитивов GROBJTYPE 20/21 и разрешить концы
        /// по множеству ID примитивов этого шаблона (спецификация v29: статусы
        /// resolved / empty / zero / missing).</summary>
        public static void AttachEdges(ScadaLibraryTemplate template)
        {
            template.Edges.Clear();
            var ids = new HashSet<long>(template.Primitives.Select(p => p.Id));
            foreach (var prim in template.Primitives.Where(p => p.IsConnection))
                template.Edges.Add(ParseEdge(prim, ids));
        }

        /// <summary>Схемный примитив: все известные поля grprim + разобранные PARAMS.</summary>
        private static ScadaSchemePrimitive ParsePrimitive(XElement element)
        {
            string rawParams = ValRaw(element, "PARAMS");
            return new ScadaSchemePrimitive
            {
                Id = LongVal(element, "ID"),
                GroBjType = Val(element, "GROBJTYPE"),
                PageId = LongVal(element, "PAGEID"),
                X = (int)LongVal(element, "X"),
                Y = (int)LongVal(element, "Y"),
                W = (int)LongVal(element, "WIDTH"),
                H = (int)LongVal(element, "HEIGHT"),
                Msort = (int)LongVal(element, "MSORT"),
                Params = rawParams,
                Values = ScadaSchemeParams.Parse(rawParams),
                DrawType = (int)LongVal(element, "DRAWTYPE"),
                PenColor = (int)LongVal(element, "PENCOLOR"),
                BrushColor = (int)LongVal(element, "BRUSHCOLOR"),
                PenParams = (int)LongVal(element, "PENPARAMS"),
                CardId = LongVal(element, "CARDID"),
                ObjMsId = LongVal(element, "OBJMSID"),
                GrNum = (int)LongVal(element, "GRNUM"),
                GradColor = (int)LongVal(element, "GRADCOLOR"),
                Name = Val(element, "NAME"),
                GroupId = LongVal(element, "GROUPID"),
                FieldSId = LongVal(element, "FIELDSID"),
                LayerNum = (int)LongVal(element, "LAYERNUM"),
                TemplateGrObjId = LongVal(element, "TEMPLATEGROBJID"),
                ExpParams = ValRaw(element, "EXPARAMS"),
                TypeName = Val(element, "TYPENAME"),
                LibName = Val(element, "LIBNAME"),
                Iv = ValRaw(element, "IV")
            };
        }
        /// <summary>Соединение: концы из <c>[FP]</c>/<c>[LP]</c> (статус по наличию примитива в шаблоне)
        /// и ломаная <c>[PL]</c>.</summary>
        private static ScadaSchemeEdge ParseEdge(ScadaSchemePrimitive prim, HashSet<long> ids)
        {
            var edge = new ScadaSchemeEdge
            {
                PrimitiveId = prim.Id,
                PageId = prim.PageId,
                From = ParseEnd(prim.Values.Get("FP"), ids),
                To = ParseEnd(prim.Values.Get("LP"), ids),
                RawPl = prim.Values.Get("PL")
            };
            foreach (Match m in PointRe.Matches(edge.RawPl))
            {
                if (m.Groups["star"].Success) edge.StarPoints++;
                edge.Points.Add((
                    int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture)));
            }
            return edge;
        }

        /// <summary>Конец соединения «ID|флаг|порт|a,b,c,d» → модель + статус
        /// (пусто / 0 / есть в шаблоне / отсутствует).</summary>
        private static ScadaSchemeEnd ParseEnd(string raw, HashSet<long> ids)
        {
            var end = new ScadaSchemeEnd { Raw = (raw ?? "").Trim() };
            if (end.Raw.Length == 0)
            {
                end.Status = ScadaEdgeStatus.Empty;
                return end;
            }
            var parts = end.Raw.Split('|');
            end.Id = LongOf(parts.Length > 0 ? parts[0] : "");
            end.Flag = parts.Length > 1 && parts[1].Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
            end.Port = parts.Length > 2 ? parts[2].Trim() : "";
            end.Quad = parts.Length > 3 ? parts[3].Trim() : "";
            if (end.Id == 0) end.Status = ScadaEdgeStatus.Zero;
            else end.Status = ids.Contains(end.Id) ? ScadaEdgeStatus.Resolved : ScadaEdgeStatus.Missing;
            return end;
        }

        // ================== помощники разбора ==================

        private static XElement LoadSubtree(XmlReader reader)
        {
            using var sub = reader.ReadSubtree();
            sub.Read();
            return XElement.Load(sub, LoadOptions.None);
        }

        private static string? Attr(XmlReader reader, string name) => reader.GetAttribute(name);

        private static string? Attr(XElement? element, string name) =>
            element?.Attributes().FirstOrDefault(a =>
                string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;

        private static long LongAttr(XElement element, string name) => LongOf(Attr(element, name));

        /// <summary>Дочерний элемент по имени (регистр не важен; в источнике встречается «Groupid»).</summary>
        private static XElement? Find(XElement? parent, string name) =>
            parent?.Elements().FirstOrDefault(e =>
                string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Дочерние элементы контейнера с заданным именем (регистр не важен).</summary>
        private static List<XElement> Children(XElement? parent, string name) =>
            parent == null
                ? new List<XElement>()
                : parent.Elements().Where(e =>
                    string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>Значение скалярного дочернего элемента (Trim; нет элемента — пусто).</summary>
        private static string Val(XElement element, string name) => (Find(element, name)?.Value ?? "").Trim();

        /// <summary>Значение без Trim (PARAMS/IV/EXPARAMS — переводы строк значимы).</summary>
        private static string ValRaw(XElement element, string name) => Find(element, name)?.Value ?? "";

        private static long LongVal(XElement element, string name) => LongOf(Val(element, name));

        private static long LongOf(string? raw) =>
            long.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;

        private static string FirstNonEmpty(string? first, string? second) =>
            !string.IsNullOrWhiteSpace(first) ? first!.Trim() : (second ?? "").Trim();
        // ================== итог: отпечаток и предупреждения ==================

        /// <summary>Отпечаток файла, сводные предупреждения разбора (пустые шаблоны, DEFPOUID без
        /// шаблона, неразрешённые концы, внешние библиотеки).</summary>
        private static void FinishCatalog(ScadaLibraryCatalog catalog, bool computeHash)
        {
            if (computeHash) catalog.Sha256 = HashOf(catalog.FilePath);
            if (catalog.FormatVersion.Length == 0)
                catalog.Warnings.Add("в файле нет SCADATA_VER — версия формата неизвестна");

            // F156: без палитры ссылки на цветовые стили (0x20000000|…) не разрешаются
            if (catalog.ColorStyleCount == 0)
                catalog.Warnings.Add("в файле нет раздела COLORSTYLES — цвета подписей по ссылкам " +
                                     "не разрешатся (SCADA подставит красный)");

            if (catalog.EmptyTemplateCount > 0)
                catalog.Warnings.Add($"пустых шаблонов: {catalog.EmptyTemplateCount} — схему по ним построить нельзя");

            var noDefault = catalog.Types.Where(t => !t.HasDefaultTemplate).ToList();
            if (noDefault.Count > 0)
                catalog.Warnings.Add($"типов без шаблона по DEFPOUID: {noDefault.Count} (" +
                    string.Join(", ", noDefault.Select(t => t.Name + "=" + t.DefPouId)) + ")");

            if (catalog.UnresolvedEdgeCount > 0)
            {
                int templates = catalog.Templates.Count(t => t.UnresolvedEdgeCount > 0);
                catalog.Warnings.Add($"соединений с отсутствующим концом: {catalog.UnresolvedEdgeCount} " +
                    $"в {templates} шаблонах");
            }

            var libs = catalog.Types.SelectMany(t => t.IsaObjects.Select(i => i.LibName))
                .Concat(catalog.Templates.SelectMany(t => t.Primitives.Where(p => p.LibName.Length > 0).Select(p => p.LibName)))
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (libs.Count > 0)
                catalog.Warnings.Add("библиотеки-источники блоков: " + string.Join(", ", libs) +
                                     " (их тела в экспорт не входят)");
        }

        /// <summary>SHA-256 файла в hex (пусто при ошибке чтения).</summary>
        public static string HashOf(string path)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sha = SHA256.Create();
                return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
            }
            catch
            {
                return "";
            }
        }

        // ================== показ схемы ==================

        /// <summary>Собрать <c>BufScadaPOUS</c> из шаблона библиотеки — тот же формат, что читает
        /// окно предпросмотра POU (F128/F136): блоки, связи (<c>FP</c>/<c>LP</c>/<c>PL</c>),
        /// подписи <c>[TEXT]</c>. Связи получают ID концов как в источнике, поэтому имена пинов
        /// берутся из тех же записей.</summary>
        public static string BuildPouXml(ScadaLibraryTemplate? template)
        {
            var pou = BuildOnePouElement(template);
            return pou == null ? "" : new XElement("BufScadaPOUS", new XElement("POUS", pou)).ToString();
        }

        /// <summary>F144: собрать POU шаблона с подстановкой имён объектов (генерация по
        /// тех.объектам: <c>{var}</c> → Марка, авто-префикс каналов). <paramref name="nameOf"/>
        /// возвращает имя объекта для блока (иначе — <c>[TEXT]</c> шаблона),
        /// <paramref name="valueOf"/> — значение <c>IV</c>. <paramref name="includeLabels"/>
        /// = false убирает подписи (GROBJTYPE 1).</summary>
        public static string BuildPouXml(ScadaLibraryTemplate? template, string? pouName, string? disc,
            Func<ScadaSchemePrimitive, string>? nameOf, Func<ScadaSchemePrimitive, string>? valueOf,
            bool includeLabels = true, string? marka = null)
        {
            var pou = BuildOnePouElement(template, pouName, disc, nameOf, valueOf, includeLabels, marka);
            return pou == null ? "" : new XElement("BufScadaPOUS", new XElement("POUS", pou)).ToString();
        }

        /// <summary>F144: документ <c>BufScadaPOUS</c> из нескольких POU — раскладка файлов
        /// по контроллерам и шаблонам библиотеки.</summary>
        public static string BuildPousDocument(IEnumerable<XElement>? pous)
        {
            var list = pous?.Where(p => p != null).ToList() ?? new List<XElement>();
            if (list.Count == 0) return "";
            return new XElement("BufScadaPOUS", new XElement("POUS", list)).ToString();
        }

        /// <summary>F142/F144: элемент <c>OnePOU</c> шаблона — тот же формат, что читает окно
        /// предпросмотра POU (F128/F136): блоки, связи (<c>FP</c>/<c>LP</c>/<c>PL</c>), подписи
        /// <c>[TEXT]</c>. Связи получают ID концов как в источнике, поэтому имена пинов берутся
        /// из тех же записей. <paramref name="pouName"/> — имя POU (по умолчанию имя шаблона),
        /// <paramref name="disc"/> — <c>Disc</c> (по умолчанию имя библиотечного типа).</summary>
        public static XElement? BuildOnePouElement(ScadaLibraryTemplate? template, string? pouName = null,
            string? disc = null, Func<ScadaSchemePrimitive, string>? nameOf = null,
            Func<ScadaSchemePrimitive, string>? valueOf = null, bool includeLabels = true,
            string? marka = null)
        {
            if (template == null) return null;
            var blocks = new XElement("Blocks");
            var links = new XElement("Links");
            var prims = new XElement("GrObj");

            foreach (var p in template.Primitives)
            {
                if (p.IsConnection)
                {
                    links.Add(new XElement("Link",
                        new XElement("FirstPoint", new XAttribute("FP", p.Values.Get("FP"))),
                        new XElement("LastPoint", new XAttribute("LP", p.Values.Get("LP"))),
                        new XElement("PointList", new XAttribute("PL", p.Values.Get("PL")))));
                    continue;
                }
                if (p.IsFunctional || p.GroBjType == "31" || p.GroBjType == "34")
                {
                    string text = nameOf?.Invoke(p) ?? p.Text;
                    string iv = valueOf?.Invoke(p) ?? p.Iv;
                    string info = p.TypeName.Length > 0
                        ? (p.LibName.Length > 0 ? p.LibName + "." + p.TypeName : p.TypeName)
                        : text;
                    var par = new XElement("Params",
                        new XAttribute("T11Text", text),
                        new XAttribute("cardId", p.CardId),
                        new XAttribute("CI", p.Ci),
                        new XAttribute("CO", p.Co));
                    if (iv.Length > 0) par.Add(new XElement("IV", iv));
                    blocks.Add(new XElement("Block",
                        new XAttribute("T11ID", p.Id),
                        new XAttribute("Info", info),
                        new XAttribute("GROBJTYPE", p.GroBjType),
                        new XElement("Graphics",
                            new XAttribute("X", p.X), new XAttribute("Y", p.Y),
                            new XAttribute("WIDTH", p.W), new XAttribute("HEIGHT", p.H)),
                        par));
                    continue;
                }
                if (!includeLabels && p.GroBjType == "1") continue;
                string rawParams = marka != null && marka.Length > 0
                    ? ScadaPouObjectRules.Substitute(p.Params, marka)
                    : p.Params;
                prims.Add(new XElement("OnePrim",
                    new XAttribute("X", p.X), new XAttribute("Y", p.Y),
                    new XAttribute("WIDTH", p.W), new XAttribute("HEIGHT", p.H),
                    new XElement("PARAMS", rawParams)));
            }

            string name = !string.IsNullOrWhiteSpace(pouName)
                ? pouName!.Trim()
                : template.Name.Length > 0 ? template.Name : "tpl_" + template.Id;
            string d = !string.IsNullOrWhiteSpace(disc)
                ? disc!.Trim()
                : template.OwnerTypeName.Length > 0 ? template.OwnerTypeName : name;
            return new XElement("OnePOU",
                new XAttribute("NAME", name),
                new XAttribute("Disc", d),
                new XAttribute("isFBD", "1"),
                new XElement("ISAGraf", blocks, links),
                prims);
        }
    }
}



