using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// F13: генератор XML блоков Modbus из внешнего шаблона (замена ScadaPouXmlWriter).
    /// Шаблон (BufScadaPOUS с POU и блоком мастера MB_TCP_MASTER) задаёт
    /// структуру и логику одного запроса целиком; F15: блок мастера опознаётся по имени
    /// объекта (MB_TCP_MASTER/MB_RTU_MASTER в ISAOBJSINFO или Info блока), а не по
    /// значению IsaObjId — ID rec при импорте в SCADA переподставляется.
    /// Генератор размножает юнит мастера по числу
    /// пакетов (MbPacketPlan): имена (MB_TCP_MASTER_4_1 → _4_2…), T11ID/cardId клонов +
    /// ISACARDSINFO, подстановки значений входов по связям и IP/порт в IV мастера, смещение
    /// координат. Дополнительно строится файл привязок (корень &lt;BufScada&gt;): блок 31
    /// «{Master}.DataOut[{i}]» на каждую уникальную пару (блок, индекс) — cardId/IV берутся
    /// от блока мастера пакета.
    /// </summary>
    public sealed class ScadaTemplateXmlService
    {
        /// <summary>Имя файла шаблона по умолчанию (поиск: каталог exe → вверх в Work\).</summary>
        public const string DefaultTemplateName = "MB_TCP_MASTER_пример_new.xml";

        /// <summary>F15: исторический IsaObjId мастера эталонного шаблона (ISAOBJSINFO:
        /// LibName TenixRtLib). Критерием «блок мастера» НЕ является: мастер опознаётся
        /// по имени объекта (MB_TCP_MASTER/MB_RTU_MASTER), а ID rec SCADA переподставляет
        /// при импорте в свою базу. Используется только как fallback для вырожденных
        /// шаблонов (нет Params.IsaObjId у мастера / нет ISAOBJSINFO).</summary>
        public const int IsaMaster = 15003;

        /// <summary>F13: результат разбора шаблона (валидность + сводка для статуса окна).</summary>
        public sealed class TemplateInfo
        {
            /// <summary>true — шаблон пригоден для генерации.</summary>
            public bool Valid;

            /// <summary>Текст ошибки валидации (пуст, если Valid).</summary>
            public string Error = "";

            /// <summary>Имя блока мастера шаблона (MB_TCP_MASTER_4_1) — база имен пакетов.</summary>
            public string MasterNameBase = "";

            /// <summary>F70: имя второго мастера шаблона (NAME_PACK_TCP_RESERVE) — резервный
            /// токен подмены для data-генерации; пусто — второго мастера в шаблоне нет.</summary>
            public string ReserveTokenBase = "";

            /// <summary>Число блоков мастера в шаблоне.</summary>
            public int MasterCount;

            /// <summary>F15: IsaObjId блока мастера из шаблона (0 — у мастера нет
            /// Params.IsaObjId). Значение произвольно (15003, 17573, …) и переподставляется
            /// SCADA при импорте; используется только как связка «блок ↔ rec ISAOBJSINFO».</summary>
            public int MasterIsaId;

            /// <summary>Число блоков в шаблоне.</summary>
            public int BlockCount;

            /// <summary>Число связей в шаблоне.</summary>
            public int LinkCount;

            /// <summary>F132: число юнитов мастера в шаблоне — компонент связности с 1–2
            /// мастерами; каждый юнит размножается по пакетам Modbus.</summary>
            public int UnitCount;

            /// <summary>F132: true — main и RESERVE-мастер связаны общей логикой (одна
            /// компонента) и размножаются как ОДИН юнит пакета: резервированное соединение
            /// к тем же данным (блок RESERVE клонируется в тот же пакет, входы — от
            /// резервного подключения станции).</summary>
            public bool ReserveInUnit;

            /// <summary>F132: true — шаблон пригоден для размножения (есть юнит мастера).</summary>
            public bool Splittable => UnitCount > 0;

            /// <summary>F150: примечание разбора — мастер опознан по нестандартному имени
            /// объекта библиотеки (расширенный признак «MASTER»); добавляется к Summary.</summary>
            public string Note = "";

            /// <summary>Итоговый текст для статуса окна.</summary>
            public string Summary =>
                Valid
                    ? $"мастер {MasterNameBase}" +
                      (ReserveInUnit ? $" + резерв {ReserveTokenBase} (один юнит пакета)" : "") +
                      (UnitCount > 1 ? $"; юнитов мастера: {UnitCount}" : "") +
                      $"; блоков: {BlockCount}; связей: {LinkCount}" +
                      (Note.Length > 0 ? $"; {Note}" : "")
                    : Error;
        }

        /// <summary>F13: результат генерации — основной BufScadaPOUS + файл привязок.</summary>
        public sealed class GeneratedXml
        {
            public string PousXml = "";

            /// <summary>F73: число созданных кластеров (пакетов с клоном шаблона) —
            /// продолжение позиций между группами WriteProtocolSplit без дыр.</summary>
            public int ClusterCount;
            public string BindingsXml = "";

            /// <summary>F19: предупреждения генерации (исключённые юниты-мастера шаблона,
            /// скрытые карточки) — выводятся в журнал/статус при экспорте.</summary>
            public List<string> Warnings { get; } = new();

            /// <summary>F13.1: метаданные блоков-мастеров пакетов (имя → cardId, IV мастера) —
            /// используются генератором привязок Data_Out (блоки-источники и их карточки).</summary>
            public Dictionary<string, (int CardId, string Iv)> MasterMeta { get; } =
                new(StringComparer.OrdinalIgnoreCase);
        }

        // ================== Разбор/валидация шаблона ==================

        /// <summary>F13/F15: разобрать и провалидировать шаблон: корень BufScadaPOUS, есть POU
        /// с блоками, есть блок мастера (F15: по имени объекта MB_TCP_MASTER/MB_RTU_MASTER,
        /// не по значению IsaObjId) с непустым Info.</summary>
        public TemplateInfo Parse(string? templateXml)
        {
            var r = new TemplateInfo();
            if (string.IsNullOrWhiteSpace(templateXml)) { r.Error = "шаблон пуст"; return r; }
            XDocument doc;
            try { doc = XDocument.Parse(templateXml!); }
            catch (Exception ex) { r.Error = $"XML не разбирается: {ex.Message}"; return r; }
            if (doc.Root == null || doc.Root.Name != "BufScadaPOUS")
            { r.Error = "корень документа должен быть <BufScadaPOUS>"; return r; }

            var graf = doc.Root.Element("POUS")?.Element("OnePOU")?.Element("ISAGraf");
            var blocksEl = graf?.Element("Blocks");
            if (blocksEl == null) { r.Error = "в шаблоне нет POUS/OnePOU/ISAGraf/Blocks"; return r; }

            var blocks = blocksEl.Elements("Block").ToList();
            if (blocks.Count == 0) { r.Error = "в шаблоне нет блоков"; return r; }
            r.BlockCount = blocks.Count;
            r.LinkCount = graf?.Element("Links")?.Elements("Link").Count() ?? 0;

            var masters = FindMasterElements(blocks,
                doc.Root.Element("ISAOBJSINFO")?.Elements("rec") ?? Enumerable.Empty<XElement>(),
                out string masterNote);
            if (masters.Count == 0)
            { r.Error = "в шаблоне нет блока мастера (rec ISAOBJSINFO «MB_TCP_MASTER»/«MB_RTU_MASTER» " +
                        "или блок GROBJTYPE=37 с именем MB_TCP_MASTER*)"; return r; }
            // F150: мастер опознан по нестандартному имени объекта библиотеки — примечание в сводке
            if (masterNote.Length > 0) r.Note = masterNote;
            r.MasterCount = masters.Count;
            r.MasterIsaId = int.TryParse((string?)masters[0].Element("Params")?.Attribute("IsaObjId"), out int mio)
                ? mio : 0;
            r.MasterNameBase = ((string?)masters[0].Attribute("Info") ?? "").Trim();
            if (r.MasterNameBase.Length == 0) { r.Error = "у блока мастера пустой Info"; return r; }
            // F70: имя второго мастера — резервный токен подмены в data-генерации
            if (masters.Count > 1)
                r.ReserveTokenBase = ((string?)masters[1].Attribute("Info") ?? "").Trim();

            // F132: юниты мастера — компоненты связности блоков с 1–2 мастерами
            // (main + RESERVE одной компонентой = один юнит пакета Modbus)
            var units = AnalyzeUnits(graf!, doc.Root);
            r.UnitCount = units.Units.Count;
            r.ReserveInUnit = units.Units.Any(u => u.IsPair);
            if (r.UnitCount == 0)
            {
                string amb = string.Join("; ", units.AmbiguousGroups.Select(g => string.Join(" + ", g)));
                r.Error = "в шаблоне нет юнита мастера: все мастеры связаны общей логикой" +
                          (amb.Length > 0 ? $" ({amb})" : "") +
                          " — размножать нечего (разделите мастеров в SCADA или выберите другой мастер-шаблон)";
                return r;
            }

            r.Valid = true;
            return r;
        }

        /// <summary>F132: юнит мастера шаблона — компонента связности блоков с одним мастером
        /// (обычный пакет) либо с двумя (main + RESERVE одного пакета Modbus: резервированное
        /// соединение к тем же данным — размножается как один юнит, RESERVE получает входы
        /// резервного подключения станции).</summary>
        public sealed class TemplateUnit
        {
            /// <summary>T11ID мастеров компоненты в порядке следования в документе.</summary>
            public List<int> MasterT11 { get; } = new();

            /// <summary>Info мастеров компоненты (порядок документа).</summary>
            public List<string> MasterInfo { get; } = new();

            /// <summary>T11ID всех блоков компоненты (мастер(ы) + обвязка юнита).</summary>
            public List<int> BlockT11 { get; } = new();

            /// <summary>true — main+RESERVE в одном юните (одна обвязка на пакет).</summary>
            public bool IsPair => MasterT11.Count == 2;
        }

        /// <summary>F132: результат анализа юнитов мастера в шаблоне.</summary>
        public sealed class TemplateUnits
        {
            /// <summary>Юниты мастера в порядке появления мастеров в документе.</summary>
            public List<TemplateUnit> Units { get; } = new();

            /// <summary>F132: компоненты с 3+ мастерами (неоднозначные — не размножаются);
            /// Info мастеров каждой группы — для предупреждения.</summary>
            public List<List<string>> AmbiguousGroups { get; } = new();

            /// <summary>F132: все компоненты связности (T11ID блоков) в порядке документа —
            /// для выделения «сиротской» логики с токенами и общих блоков шаблона.</summary>
            public List<List<int>> Components { get; } = new();
        }

        /// <summary>F132: разбить блоки шаблона на компоненты связности (union-find по
        /// &lt;Link&gt; FirstPoint.LastPoint) и выделить юниты мастера: компонента без мастеров —
        /// общая логика, с 1–2 мастерами — юнит, с 3+ — неоднозначная. Общий анализ для
        /// Parse и Write (единая истина «что такое мастер-блок пакета»).</summary>
        public static TemplateUnits AnalyzeUnits(XElement grafTpl, XElement root)
        {
            var res = new TemplateUnits();
            var list = grafTpl.Element("Blocks")?.Elements("Block").ToList();
            if (list == null || list.Count == 0) return res;
            var objRecs = root.Element("ISAOBJSINFO")?.Elements("rec") ?? Enumerable.Empty<XElement>();
            var masterSet = new HashSet<XElement>(FindMasterElements(list, objRecs));

            var t11 = new int[list.Count];
            var info = new string[list.Count];
            var isMaster = new bool[list.Count];
            var idxOfT11 = new Dictionary<int, int>();   // T11ID → первый индекс (связи — по T11)
            for (int i = 0; i < list.Count; i++)
            {
                t11[i] = int.TryParse((string?)list[i].Attribute("T11ID"), out int t) ? t : 0;
                info[i] = ((string?)list[i].Attribute("Info") ?? "").Trim();
                isMaster[i] = masterSet.Contains(list[i]);
                if (!idxOfT11.ContainsKey(t11[i])) idxOfT11[t11[i]] = i;
            }
            var parent = new int[list.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b)
            {
                a = Find(a); b = Find(b);
                if (a != b) parent[a] = b;
            }
            foreach (var l in grafTpl.Element("Links")?.Elements("Link") ?? Enumerable.Empty<XElement>())
            {
                var fp = ((string?)l.Element("FirstPoint")?.Attribute("FP") ?? "").Split('|');
                var lp = ((string?)l.Element("LastPoint")?.Attribute("LP") ?? "").Split('|');
                if (fp.Length == 0 || lp.Length == 0) continue;
                if (!int.TryParse(fp[0], out int f) || !int.TryParse(lp[0], out int to)) continue;
                if (idxOfT11.TryGetValue(f, out int ia) && idxOfT11.TryGetValue(to, out int ib)) Union(ia, ib);
            }
            // корни в порядке появления блоков в документе — порядок юнитов = порядок мастеров
            var roots = new List<int>();
            for (int i = 0; i < list.Count; i++)
            {
                int r = Find(i);
                if (!roots.Contains(r)) roots.Add(r);
            }
            foreach (int r in roots)
            {
                var members = new List<int>();
                for (int i = 0; i < list.Count; i++) if (Find(i) == r) members.Add(i);
                res.Components.Add(members.Select(i => t11[i]).ToList());
                var mi = members.Where(i => isMaster[i]).ToList();
                if (mi.Count == 0) continue;                        // общая логика шаблона
                if (mi.Count > 2)                                   // неоднозначная компонента
                {
                    res.AmbiguousGroups.Add(mi.Select(i => info[i]).ToList());
                    continue;
                }
                var u = new TemplateUnit();
                foreach (int i in mi) { u.MasterT11.Add(t11[i]); u.MasterInfo.Add(info[i]); }
                foreach (int i in members) u.BlockT11.Add(t11[i]);
                res.Units.Add(u);
            }
            return res;
        }

        /// <summary>true — имя объекта/блока мастера: MB_TCP_MASTER / MB_RTU_MASTER
        /// (IgnoreCase, по началу имени — покрывает «MB_TCP_MASTER_4_1» и rec Info
        /// объекта библиотеки «MB_TCP_MASTER»).</summary>
        public static bool IsMasterObjectName(string? name) =>
            !string.IsNullOrWhiteSpace(name) &&
            (name!.StartsWith("MB_TCP_MASTER", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("MB_RTU_MASTER", StringComparison.OrdinalIgnoreCase));

        /// <summary>F150: расширенный признак объекта библиотеки-мастера — в имени есть
        /// «MASTER» (напр. «MB_MODBUS_MASTER», «MB_TCP_MASTER_V2»). Применяется только как
        /// fallback, когда строгий признак (IsMasterObjectName) не дал ни одного блока.</summary>
        public static bool LooksLikeMasterObjectName(string? name) =>
            !string.IsNullOrWhiteSpace(name) &&
            name!.IndexOf("MASTER", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>F15: найти блоки мастера в шаблоне. Критерий — имя, а не значение
        /// IsaObjId (ID rec SCADA переподставляет при импорте в свою базу):
        /// ① блок, чей Params.IsaObjId равен ID rec «MB_TCP_MASTER»/«MB_RTU_MASTER»
        ///    в ISAOBJSINFO — связка «блок ↔ объект библиотеки» внутри одного шаблона
        ///    (само значение ID произвольно: 15003, 17573, …);
        /// ② fallback (нет/битый ISAOBJSINFO): блок GROBJTYPE=37 с именем MB_TCP_MASTER*.</summary>
        public static List<XElement> FindMasterElements(XDocument doc)
        {
            var root = doc.Root;
            var blocks = root?.Element("POUS")?.Element("OnePOU")?.Element("ISAGraf")
                             ?.Element("Blocks")?.Elements("Block") ?? Enumerable.Empty<XElement>();
            var recs = root?.Element("ISAOBJSINFO")?.Elements("rec") ?? Enumerable.Empty<XElement>();
            return FindMasterElements(blocks, recs);
        }

        /// <summary>F15: то же для готовых списков блоков и rec ISAOBJSINFO (см. FindMasterElements).</summary>
        public static List<XElement> FindMasterElements(IEnumerable<XElement> blocks, IEnumerable<XElement> objRecs) =>
            FindMasterElements(blocks, objRecs, out _);

        /// <summary>F150: то же + примечание о том, каким правилом опознан мастер (пусто —
        /// строгий признак MB_TCP_MASTER/MB_RTU_MASTER или имя блока). Примечание заполняется,
        /// когда мастер найден только расширенным признаком (объект библиотеки с «MASTER»):
        /// имя блока-мастера в шаблоне при этом может быть любым (подмена идёт по имени блока).</summary>
        public static List<XElement> FindMasterElements(IEnumerable<XElement> blocks,
            IEnumerable<XElement> objRecs, out string masterNote)
        {
            masterNote = "";
            var masterObjIds = new HashSet<int>();
            var looseObjIds = new HashSet<int>();
            var looseNames = new List<string>();
            foreach (var rec in objRecs)
            {
                if (!int.TryParse((string?)rec.Attribute("ID"), out int id)) continue;
                string recInfo = ((string?)rec.Attribute("Info") ?? "").Trim();
                if (IsMasterObjectName(recInfo)) masterObjIds.Add(id);
                else if (LooksLikeMasterObjectName(recInfo))
                {
                    looseObjIds.Add(id);
                    if (recInfo.Length > 0) looseNames.Add(recInfo);
                }
            }
            var list = blocks.ToList();
            List<XElement> ByRecIds(HashSet<int> ids) => list.Where(b =>
                b.Attribute("GROBJTYPE")?.Value == "37" &&
                int.TryParse((string?)b.Element("Params")?.Attribute("IsaObjId"), out int io) &&
                ids.Contains(io)).ToList();
            // ① связка «блок ↔ rec ISAOBJSINFO» (внутри одного шаблона);
            // F70: только GROBJTYPE=37 — тег-ссылки вида «X.Busy» наследуют IsaObjId
            // мастера (17573), но являются блоками gt31 и НЕ являются блоками мастера
            if (masterObjIds.Count > 0)
            {
                var byRec = ByRecIds(masterObjIds);
                if (byRec.Count > 0) return byRec;
            }
            // ② F150: объект библиотеки назван нестандартно, но содержит «MASTER»
            // («MB_MODBUS_MASTER», «MB_TCP_MASTER_V2») — связка та же, по IsaObjId
            if (looseObjIds.Count > 0)
            {
                var byLoose = ByRecIds(looseObjIds);
                if (byLoose.Count > 0)
                {
                    string names = string.Join(", ", looseNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
                    masterNote = "F150: мастер опознан по объекту библиотеки" +
                        (names.Length > 0 ? $" «{names}»" : "") +
                        " (имя не MB_TCP_MASTER/MB_RTU_MASTER) — проверьте, что это мастер Modbus";
                    return byLoose;
                }
            }
            // ③ имя блока (GROBJTYPE=37)
            return list.Where(b =>
                b.Attribute("GROBJTYPE")?.Value == "37" &&
                IsMasterObjectName((string?)b.Attribute("Info"))).ToList();
        }

        /// <summary>F13: имя блока мастера для пакета No: ведущие цифры имени шаблона заменяются
        /// номером пакета (MB_TCP_MASTER_4_1 + 2 → MB_TCP_MASTER_4_2; нет цифр → «_No»).</summary>
        public static string MasterNameFor(string? masterNameBase, int packetNo)
        {
            string name = (masterNameBase ?? "").Trim();
            if (name.Length == 0) name = "MB_TCP_MASTER";
            var m = Regex.Match(name, @"^(.*?)(\d+)$");
            return m.Success ? m.Groups[1].Value + packetNo : name + "_" + packetNo;
        }

        /// <summary>F14: формат входа Address блока — «регистр + адрес». Префикс — по коду
        /// функции (FC1 → 0, FC2 → 1, FC3 → 4, FC4 → 3), адрес дополняется ведущими нулями
        /// минимум до 3 цифр (итог ≥ 4 знака: FC3, 1 → 4001; 602 → 4602); адрес ≥ 10000
        /// (уже 5-значный, напр. 40506) — как есть. on=false — сырой адрес.</summary>
        public static string FormatBlockAddress(int rawAddr, int funcCode, bool on)
        {
            if (!on || rawAddr >= 10000) return rawAddr.ToString();
            string prefix = funcCode switch
            {
                1 => "0",
                2 => "1",
                4 => "3",
                _ => "4"
            };
            return prefix + rawAddr.ToString().PadLeft(3, '0');
        }

        /// <summary>F14: выбор паттерна имени блока по протоколу шаблона: мастер с «RTU» в имени
        /// (IgnoreCase) → BlockNamePatternRtu (пусто → BlockNamePattern); иначе BlockNamePattern.</summary>
        public static string SelectBlockNamePattern(ScadaMbGenSettings s, string? masterNameBase)
        {
            bool rtu = (masterNameBase ?? "").IndexOf("RTU", StringComparison.OrdinalIgnoreCase) >= 0;
            if (rtu && !string.IsNullOrWhiteSpace(s.BlockNamePatternRtu))
                return s.BlockNamePatternRtu;
            return s.BlockNamePattern;
        }

        /// <summary>F13.1: имя блока мастера по настраиваемому правилу. Пустой паттерн —
        /// историческое MasterNameFor(masterNameBase, No). Иначе — маска с токенами:
        /// {Seq} — номер пакета, {Slave} — SlaveId, {Station} — станция («_» вместо пробелов),
        /// {Ip} — IP через «_», {Func} — код функции, {Port} — порт; F24: {ИмяКолонки} —
        /// значение колонки IO_LIST первой точки пакета; прочие символы — литерал.
        /// F69: итог санитизируется по полному правилу (все спецсимволы → «_», «__» → «_»);
        /// при факте замены в warnings пишется сообщение «ИМЯ:» (для красного вывода).</summary>
        public static string ApplyBlockNamePattern(string? pattern, MbPacketPlan packet,
            string? masterNameBase, List<string>? warnings = null, string ctx = "имя блока")
        {
            string pat = (pattern ?? "").Trim();
            if (pat.Length == 0)
            {
                // F69: историческое имя из имени мастера шаблона тоже валидируется
                string hist = MasterNameFor(masterNameBase, packet.No);
                string fixedHist = SanitizeNameFull(hist, out bool renH);
                if (renH && warnings != null)
                    warnings.Add($"ИМЯ: {ctx} «{hist}» → «{fixedHist}» " +
                        "(спецсимволы заменены на «_»)");
                return fixedHist.Length > 0 ? fixedHist : hist;
            }
            string name = Regex.Replace(pat, @"\{([^{}]+)\}", m =>
            {
                string key = m.Groups[1].Value.Trim();
                switch (key) // служебные токены F13.1/F21
                {
                    case "Seq": return packet.No.ToString();
                    case "Slave": return packet.SlaveId.ToString();
                    case "Station": return SanitizeNamePart(packet.Station);
                    case "Controller": return SanitizeNamePart(packet.Controller); // F37
                    case "Ip": return $"{packet.Ip1}_{packet.Ip2}_{packet.Ip3}_{packet.Ip4}";
                    case "Func": return packet.FuncCode.ToString();
                    case "Port": return packet.Port.ToString();
                }
                // F24: {ИмяКолонки} — значение колонки IO_LIST первой точки пакета
                if (packet.ColumnValues.TryGetValue(key, out var v) && v.Length > 0)
                    return SanitizeNamePart(v);
                return m.Value; // неизвестный токен — литерал как есть
            });
            string preSanitize = name;
            name = SanitizeNamePart(name, out bool renamed);
            if (name.Length == 0) return MasterNameFor(masterNameBase, packet.No);
            // F69: предупреждение «ИМЯ:» при автозамене спецсимволов (в т.ч. серий «__»)
            if ((renamed || !string.Equals(name, preSanitize, StringComparison.Ordinal)) &&
                warnings != null && !string.Equals(name, preSanitize, StringComparison.Ordinal))
                warnings.Add($"ИМЯ: {ctx} «{preSanitize}» → «{name}» " +
                    "(спецсимволы заменены на «_»)");
            return name;
        }

        /// <summary>F17: имя POU по паттерну (PouNamePattern — основной файл,
        /// DataOutPouNamePattern — файл привязок). Пустой паттерн или пустой результат
        /// санитизации — «» (вызывающий оставляет историческое имя). ctx — контекст пакета
        /// (токены {Seq}/{Slave}/{Station}/{Ip}/{Port}/{Func}); null — только
        /// {Master}/{Date}/{Time}. {Date} = yyyyMMdd, {Time} = HHmmss на момент вызова.
        /// F69: при автозамене спецсимволов — сообщение «ИМЯ:» в warnings.</summary>
        public static string BuildPouName(string? pattern, string? masterNameBase,
            MbPacketPlan? ctx, List<string>? warnings = null)
        {
            string pat = (pattern ?? "").Trim();
            if (pat.Length == 0) return "";
            string raw = ResolvePouTokens(pat, masterNameBase, ctx);
            string name = SanitizeNamePart(raw, out bool renamed);
            if (renamed && warnings != null)
                warnings.Add($"ИМЯ: имя POU «{raw}» → «{name}» " +
                    "(спецсимволы заменены на «_»)");
            return name;
        }

        /// <summary>F61: комментарий (Disc) POU по паттерну — те же токены, что в
        /// BuildPouName, но БЕЗ санитизации итога: Disc — свободный текст, пробелы и
        /// знаки препинания допустимы (XML-экранирование делает XElement). Пустой
        /// паттерн — «» (вызывающий оставляет исторический Disc шаблона/пустой).</summary>
        public static string BuildPouComment(string? pattern, string? masterNameBase, MbPacketPlan? ctx)
        {
            string pat = (pattern ?? "").Trim();
            if (pat.Length == 0) return "";
            return ResolvePouTokens(pat, masterNameBase, ctx).Trim();
        }

        /// <summary>F17/F61: резолв токенов паттерна POU: {Master}/{Date}/{Time} — без
        /// контекста; {Seq}/{Slave}/{Station}/{Controller}/{Ip}/{Port}/{Func} и
        /// {ИмяКолонки} — из ctx (null — токены остаются литералом); значения служебных
        /// токенов санитизируются (как в именах блоков), сам итог — нет: его санитизирует
        /// BuildPouName (имя) либо оставляет как есть BuildPouComment (комментарий).</summary>
        private static string ResolvePouTokens(string pat, string? masterNameBase, MbPacketPlan? ctx)
        {
            return Regex.Replace(pat, @"\{([^{}]+)\}", m =>
            {
                string key = m.Groups[1].Value.Trim();
                switch (key) // токены без контекста пакета
                {
                    case "Master": return SanitizeNamePart(masterNameBase ?? "");
                    case "Date": return DateTime.Now.ToString("yyyyMMdd");
                    case "Time": return DateTime.Now.ToString("HHmmss");
                }
                if (ctx != null)
                {
                    switch (key) // токены контекста первого пакета (F17)
                    {
                        case "Seq": return ctx.No.ToString();
                        case "Slave": return ctx.SlaveId.ToString();
                        case "Station": return SanitizeNamePart(ctx.Station);
                        case "Controller": return SanitizeNamePart(ctx.Controller); // F37
                        case "Ip": return $"{ctx.Ip1}_{ctx.Ip2}_{ctx.Ip3}_{ctx.Ip4}";
                        case "Port": return ctx.Port.ToString();
                        case "Func": return ctx.FuncCode.ToString();
                    }
                    // F24: {ИмяКолонки} — значение колонки IO_LIST первой точки пакета
                    if (ctx.ColumnValues.TryGetValue(key, out var v) && v.Length > 0)
                        return SanitizeNamePart(v);
                }
                return m.Value; // неизвестный токен — литерал как есть
            });
        }

        /// <summary>F13.1: очистка имени блока — F69: ЛЮБОЙ спецсимвол (всё кроме
        /// букв/цифр/«_»/«.») → «_» и схлопывание серий «__» → «_» (два подчёркивания подряд
        /// в именах запрещены); «пустые» (порождённые заменой символа на краю) края
        /// срезаются. F62: ведущий/замыкающий «_» ИСХОДНОЙ строки сохраняется — паттерн
        /// «_MB_{M_SlaveStation}_{Typno}» даёт имя «_MB_…», а не «MB_…».
        /// F106: точка «.» — не аномальный символ: не заменяется на «_» внутри имени,
        /// но краевые точки (не записанные в исходной строке) срезаются как раньше
        /// (паттерн «.{Seq}» → «.3» → «3»).
        /// out renamed — true, если строка изменена (для предупреждения «ИМЯ:»).</summary>
        private static string SanitizeNamePart(string s, out bool renamed)
        {
            string raw = (s ?? "").Trim();
            bool keepLead = raw.StartsWith("_", StringComparison.Ordinal);
            bool keepTrail = raw.EndsWith("_", StringComparison.Ordinal);
            string v = SanitizeNameFull(raw, out renamed);
            // F106: краевые «_»/«.» срезаются по правилу F62 — ведущий/замыкающий «_»
            // ИСХОДНОЙ строки сохраняется, а краевые точки (как и раньше, когда они
            // превращались в «_») в имени не остаются: «.{Seq}» → «.3» → «3»
            if (!keepLead) v = v.TrimStart('_', '.');
            if (!keepTrail) v = v.TrimEnd('_', '.');
            if (!string.Equals(v, raw, StringComparison.Ordinal)) renamed = true;
            return v;
        }

        private static string SanitizeNamePart(string s) => SanitizeNamePart(s, out _);

        /// <summary>F69: полная санитизация строки имени (без краевой логики): все символы,
        /// кроме букв/цифр/«_»/«.», → «_» (серии спецсимволов — одним «_»), затем «__» → «_».
        /// F106: точка «.» — нормальный символ (разделитель члена/дробная часть адреса),
        /// НЕ заменяется на «_» и не считается аномалией (renamed не срабатывает).</summary>
        public static string SanitizeNameFull(string? s, out bool renamed)
        {
            string v = s ?? "";
            string r = CollapseUnderscores(Regex.Replace(v, @"[^\p{L}\p{Nd}_.]+", "_"));
            renamed = !string.Equals(r, v, StringComparison.Ordinal);
            return r;
        }

        public static string SanitizeNameFull(string? s) => SanitizeNameFull(s, out _);

        /// <summary>F69: схлопывание серий подчёркиваний «__» → «_».</summary>
        public static string CollapseUnderscores(string? s) =>
            Regex.Replace(s ?? "", "_{2,}", "_");

        /// <summary>F69/F106: проверка правильности имени: буквы/цифры/«_»/«.» и нет «__»
        /// подряд; пустое имя — валидно (валидируют вызывающие). Точка «.» допустима (F106).</summary>
        public static bool ValidateName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            foreach (char ch in name!)
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '.') return false;
            return !name!.Contains("__", StringComparison.Ordinal);
        }

        /// <summary>F69: имя объекта логики/шаблона исправляется ТОЛЬКО до первой точки
        /// («.busy», «.Xin», «.DataOut[0]» — член/путь: точка-разделитель допустима и не
        /// заменяется; F106 — точка нормальна и вне головы имени). true — имя изменено.</summary>
        public static string SanitizeObjectInfo(string? s, out bool renamed)
        {
            string v = s ?? "";
            int dot = v.IndexOf('.');
            string head = dot >= 0 ? v.Substring(0, dot) : v;
            string tail = dot >= 0 ? v.Substring(dot) : "";
            string fixedHead = SanitizeNameFull(head, out bool r1);
            string r = fixedHead + tail;
            renamed = r1 || !string.Equals(r, v, StringComparison.Ordinal);
            return r;
        }

        /// <summary>F69: содержит ли имя вхождение main-/reserve-токена мастера.</summary>
        public static bool ContainsMasterToken(string? name, string? mainToken, string? reserveToken)
        {
            string s = name ?? "";
            if (s.Length == 0) return false;
            string resT = (reserveToken ?? "").Trim();
            if (resT.Length > 0 && s.IndexOf(resT, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            string mainT = (mainToken ?? "").Trim();
            return mainT.Length > 0 && s.IndexOf(mainT, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>F69: подмена токенов имени блока мастера в имени/тексте объекта.
        /// Reserve-токен проверяется первым (может содержать main как подстроку); заменяются
        /// все вхождения. mainName — имя main-блока (в юните пакета — имя собственного
        /// клона), reserveName — имя reserve-блока пары (null/пусто — токен не заменяется,
        /// вызывающий предупреждает). Остальной текст (суффиксы «.busy», «_LINK»)
        /// сохраняется; его может переопределить маппинг шаблона.</summary>
        public static string SubstituteMasterTokens(string? text, string? mainToken,
            string? reserveToken, string? mainName, string? reserveName)
        {
            string s = text ?? "";
            if (s.Length == 0) return s;
            string resT = (reserveToken ?? "").Trim();
            if (resT.Length > 0 && s.IndexOf(resT, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (string.IsNullOrEmpty(reserveName)) return s;
                return Regex.Replace(s, Regex.Escape(resT),
                    _ => reserveName!, RegexOptions.IgnoreCase);
            }
            string mainT = (mainToken ?? "").Trim();
            if (mainT.Length > 0 && s.IndexOf(mainT, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (string.IsNullOrEmpty(mainName)) return s;
                return Regex.Replace(s, Regex.Escape(mainT),
                    _ => mainName, RegexOptions.IgnoreCase);
            }
            return s;
        }

        /// <summary>F102: Применить маппинг окончаний для объекта мастер-шаблона.
        /// Если есть маппинг для objName, заменяет окончание на NameSuffix из маппинга.
        /// Объект должен содержать токен мастера (уже заменённый).</summary>
        public static string ApplyMasterObjectSuffix(string objName, string? mainToken, string? reserveToken,
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? masterObjVars)
        {
            if (masterObjVars == null || string.IsNullOrEmpty(objName)) return objName;
            
            // Ищем точное совпадение с исходным именем (до замены токенов)
            // или с заменённым именем
            string mappedName = objName;
            
            // Пытаемся найти маппинг для текущего имени объекта
            if (masterObjVars.TryGetValue(objName, out var mapping))
            {
                if (!string.IsNullOrEmpty(mapping.NameSuffix))
                {
                    // Ищем позицию токена в имени
                    string resT = (reserveToken ?? "").Trim();
                    string mainT = (mainToken ?? "").Trim();
                    
                    int tokenPos = -1;
                    int tokenLength = 0;
                    
                    if (resT.Length > 0)
                    {
                        tokenPos = objName.IndexOf(resT, StringComparison.OrdinalIgnoreCase);
                        tokenLength = resT.Length;
                    }
                    
                    if (tokenPos < 0 && mainT.Length > 0)
                    {
                        tokenPos = objName.IndexOf(mainT, StringComparison.OrdinalIgnoreCase);
                        tokenLength = mainT.Length;
                    }
                    
                    if (tokenPos >= 0)
                    {
                        // Заменяем окончание после токена
                        string beforeToken = objName.Substring(0, tokenPos + tokenLength);
                        return beforeToken + mapping.NameSuffix;
                    }
                }
            }
            
            return mappedName;
        }

        /// <summary>F103: Замена токенов мастера с применением маппинга окончаний.
        /// Сначала заменяет токены мастеров, затем применяет маппинг окончаний из masterObjVars.</summary>
        public static string SubstituteWithMasterMapping(string text, string? mainToken,
            string? reserveToken, string? mainName, string? reserveName,
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? masterObjVars)
        {
            if (string.IsNullOrEmpty(text)) return text;
            
            // 1. Заменяем токены мастеров
            string substituted = SubstituteMasterTokens(text, mainToken, reserveToken, mainName, reserveName);
            
            // 2. Если после замены имя изменилось, пытаемся применить маппинг окончаний
            if (substituted != text && masterObjVars != null)
            {
                // Ищем точное совпадение с исходным именем
                if (masterObjVars.TryGetValue(text, out var origMapping) && 
                    !string.IsNullOrEmpty(origMapping.NameSuffix))
                {
                    // Применяем маппинг
                    string resT = (reserveToken ?? "").Trim();
                    string mainT = (mainToken ?? "").Trim();
                    
                    // Находим, какой токен был заменен
                    bool wasReserveToken = !string.IsNullOrEmpty(resT) && 
                        text.IndexOf(resT, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool wasMainToken = !wasReserveToken && !string.IsNullOrEmpty(mainT) && 
                        text.IndexOf(mainT, StringComparison.OrdinalIgnoreCase) >= 0;
                    
                    if (wasReserveToken || wasMainToken)
                    {
                        // Находим позицию токена в исходном имени
                        string tokenToFind = wasReserveToken ? resT : mainT;
                        int tokenPos = text.IndexOf(tokenToFind, StringComparison.OrdinalIgnoreCase);
                        
                        if (tokenPos >= 0)
                        {
                            // Заменяем имя: часть до токена + замена токена + маппинг суффикса
                            string beforeToken = tokenPos > 0 ? text.Substring(0, tokenPos) : "";
                            // F106: ?? "" — reserveName/mainName nullable (устранение CS8600);
                            // null и раньше давал пустую строку при конкатенации ниже
                            string tokenReplacement = wasReserveToken ? reserveName ?? "" : mainName ?? "";
                            
                            return beforeToken + tokenReplacement + origMapping.NameSuffix;
                        }
                    }
                }
                
                // Также проверяем маппинг по уже замененному имени
                if (masterObjVars.TryGetValue(substituted, out var subMapping) && 
                    !string.IsNullOrEmpty(subMapping.NameSuffix))
                {
                    // Находим позицию замененного токена в результирующем имени
                    // F106: ?? "" — reserveName/mainName nullable (устранение CS8600);
                    // null → "" и раньше проходил ту же проверку IsNullOrEmpty ниже
                    string tokenReplacement = substituted.Contains(reserveName ?? "") ? reserveName ?? "" : mainName ?? "";
                    
                    if (!string.IsNullOrEmpty(tokenReplacement))
                    {
                        int tokenPos = substituted.IndexOf(tokenReplacement, StringComparison.OrdinalIgnoreCase);
                        if (tokenPos >= 0)
                        {
                            return substituted.Substring(0, tokenPos + tokenReplacement.Length) + subMapping.NameSuffix;
                        }
                    }
                }
            }
            
            return substituted;
        }
        /// <summary>F34: стандартные входы мастера, заполняемые из плана при генерации;
        /// для RTU-мастера IpOctet_1..4/Port не синтезируются (у MB_RTU_MASTER их нет).</summary>
        public static readonly string[] MasterInputPorts =
        {
            "SlaveId", "Mode", "Address", "Count", "TimeOut",
            "IpOctet_1", "IpOctet_2", "IpOctet_3", "IpOctet_4", "Port"
        };

        /// <summary>F34/F35: значение входа мастера при генерации — строго из плана пакета
        /// (SlaveId/Mode/Address/Count/TimeOut/IpOctet_1..4/Port); скрытых источников нет
        /// (VarValues F23 удалён — недопустимы подстановки вне плана/таблиц маппинга).
        /// Порт вне списка — null.</summary>
        public static string? MasterInputValue(MbPacketPlan p, string port, ScadaMbGenSettings s)
        {
            return port switch
            {
                // F33: IP/порт/SlaveId/Timeout задаются входами блока по связям шаблона
                "SlaveId" => p.SlaveId.ToString(),
                "Mode" => p.Mode.ToString(),
                "Address" => FormatBlockAddress(p.Address, p.FuncCode, s.FormatAddress),
                "Count" => p.Count.ToString(),
                "TimeOut" => p.TimeoutMs.ToString(),
                "IpOctet_1" => p.Ip1.ToString(),
                "IpOctet_2" => p.Ip2.ToString(),
                "IpOctet_3" => p.Ip3.ToString(),
                "IpOctet_4" => p.Ip4.ToString(),
                "Port" => p.Port.ToString(),
                _ => null
            };
        }

        /// <summary>F35: позиционная строка IV блока мастера со значениями плана пакета —
        /// вместо синтеза блоков-констант F34. Карта позиций (с 1): 2=SlaveId, 3=TimeOut,
        /// 4=Mode, 5=Address, 7=Count (поз. 6/8 — буферы «(246(0))» скелета),
        /// 17-20=IpOctet_1..4, 21=Port; значения пишутся
        /// обычными числами (как в эталонных примерах). Пустой/усечённый IV шаблона
        /// дополняется скелетом эталонов (FALSE,0,0,0,0,(246(0)),0,(246(0)),FALSE,TRUE,
        /// 3(0),FALSE,0,65533,0,6(0),0,0,0,0,0). RTU-мастер: позиции 17-21 не пишутся
        /// (у MB_RTU_MASTER нет TCP-адреса; COM-порт задаёт шаблон RTU).</summary>
        public static string BuildMasterIv(string templateIv, MbPacketPlan p,
            ScadaMbGenSettings s, bool masterRtu)
        {
            const string skeleton =
                "FALSE,0,0,0,0,(246(0)),0,(246(0)),FALSE,TRUE,3(0),FALSE,0,65533,0,6(0),0,0,0,0,0";
            string[] parts = string.IsNullOrWhiteSpace(templateIv)
                ? skeleton.Split(',')
                : templateIv!.Split(',');
            if (parts.Length < 21) // усечённый IV шаблона дополняется скелетом справа
            {
                var ext = skeleton.Split(',');
                Array.Copy(parts, ext, parts.Length);
                parts = ext;
            }
            void Set(int pos, string? val)
            {
                if (!string.IsNullOrEmpty(val) && pos >= 1 && pos <= parts.Length)
                    parts[pos - 1] = val!;
            }
            Set(2, MasterInputValue(p, "SlaveId", s));
            Set(3, MasterInputValue(p, "TimeOut", s));
            Set(4, MasterInputValue(p, "Mode", s));
            Set(5, MasterInputValue(p, "Address", s));
            Set(7, MasterInputValue(p, "Count", s));
            if (!masterRtu)
            {
                Set(17, MasterInputValue(p, "IpOctet_1", s));
                Set(18, MasterInputValue(p, "IpOctet_2", s));
                Set(19, MasterInputValue(p, "IpOctet_3", s));
                Set(20, MasterInputValue(p, "IpOctet_4", s));
                Set(21, MasterInputValue(p, "Port", s));
            }
            return string.Join(",", parts);
        }

        // ================== Генерация ==================

        /// <summary>Внутренняя модель блока шаблона.</summary>
        private sealed class TBlock
        {
            public XElement El = null!;
            public int T11;
            public int Type;          // GROBJTYPE
            public string Info = "";
            public int IsaObjId;
            public int CardId;

            /// <summary>F15: блок мастера — опознан по имени объекта (не по IsaObjId).</summary>
            public bool IsMaster;
        }

        /// <summary>F76: простой (безымянный) блок — Info это имя типа или значение, а не
        /// уникальное имя: константы 34, функции 35/36 (NOT/AND/«=»), функциональные блоки 37
        /// без карточки (SR/F_TRIG/…). Имя берётся из шаблона строго 1:1 — без сдвига номера
        /// пакета, санитизации, подмены токенов и уникальности (дубли Info легальны: сам
        /// шаблон содержит 2×AND/2×NOT/2×«=»/2×константу в одном POU); теги 31 и именованные
        /// инстансы (cardId&gt;0, в т.ч. мастера) обрабатываются как раньше.</summary>
        private static bool IsSimpleBlock(TBlock b) => b.Type != 31 && b.CardId <= 0;

        /// <summary>F76: то же для готового XElement — склейка MergeSplitResults.</summary>
        private static bool IsSimpleBlockEl(XElement b)
        {
            string gt = (string?)b.Attribute("GROBJTYPE") ?? "";
            int cid = int.TryParse((string?)b.Element("Params")?.Attribute("cardId"), out int c)
                ? c : 0;
            return gt != "31" && cid <= 0;
        }

        /// <summary>F78: зазор (px) при переносе кластера вниз из-за наложения на ранее
        /// размещённые блоки.</summary>
        private const int F78ClusterGap = 50;

        /// <summary>Внутренняя модель связи шаблона.</summary>
        private sealed class TLink
        {
            public XElement El = null!;
            public int FromT11;
            public int ToT11;
        }

        /// <summary>F132: юнит мастера в модели Write — мастер(ы) пакета и блоки компоненты.
        /// Reserve != null — юнит main+RESERVE одного пакета Modbus (неделим).</summary>
        private sealed class UnitRef
        {
            public TBlock Master = null!;

            /// <summary>F132: второй мастер юнита (RESERVE) — null у обычного юнита.</summary>
            public TBlock? Reserve;

            /// <summary>Блоки компоненты связности юнита (мастер(ы) + обвязка).</summary>
            public List<TBlock> Unit = new();
        }

        /// <summary>F13: собрать BufScadaPOUS (пакеты) и BufScada (привязки DataOut) из плана
        /// пакетов по шаблону. F132: юнит = компонента связности с 1 мастером, либо с двумя —
        /// main + RESERVE одного пакета Modbus (резервированное соединение к тем же данным):
        /// такой юнит неделим и клонируется целиком в каждый main-пакет. Компоненты с 3+
        /// мастерами не размножаются (предупреждение); блоки без мастеров — общие, один раз.
        /// F38: dataVars/dataVarsTemplateKey — таблица объектов data-шаблонов (маппинг
        /// «колонка/шаблон/литерал») для подстановки ТЕКСТОВ примитивов [TEXT]: всё значение
        /// [TEXT] клона примитива заменяется резолвом строки текстового объекта
        /// (LOOPComment(Text) и др., идентификатор — первое слово [TEXT]); null/пусто —
        /// тексты копируются как в шаблоне (строгий режим F35).</summary>
        /// <param name="posBase">F50: стартовая позиция кластера в текущем файле (локальный
        /// отсчёт) — координаты блоков считаются от posBase+idx пакета, а не от глобального
        /// p.No: каждый новый файл/POU при раздельном экспорте начинается с верхней части
        /// листа (без «дыр» от пакетов других файлов); k=p.No остаётся для имен/ID/ключей.</param>
        /// <param name="placedRects">F78: общий список прямоугольников уже размещённых
        /// кластеров (между проходами WriteProtocolSplit) — при наложении bbox кластера
        /// переносится ниже; null — новый список (разовый вызов).</param>
        public GeneratedXml Write(IReadOnlyList<MbPacketPlan> packets, string templateXml, ScadaMbGenSettings s,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars = null,
            string dataVarsTemplateKey = "", int posBase = 0,
            List<(int X0, int Y0, int X1, int Y1)>? placedRects = null,
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? masterObjVars = null,
            IReadOnlyDictionary<MbPacketPlan, string>? templateByPacket = null)
        {
            if (packets == null) throw new ArgumentNullException(nameof(packets));
            if (s == null) throw new ArgumentNullException(nameof(s));
            var info = Parse(templateXml);
            if (!info.Valid) throw new InvalidOperationException("Шаблон: " + info.Error);

            var root = XDocument.Parse(templateXml!).Root!;
            var onePou = root.Element("POUS")!.Element("OnePOU")!;
            var grafTpl = onePou.Element("ISAGraf")!;
            var blocksEl = grafTpl.Element("Blocks")!;
            var linksEl = grafTpl.Element("Links");

            // —— модель шаблона ——
            var blocks = new List<TBlock>();
            foreach (var b in blocksEl.Elements("Block"))
            {
                var p = b.Element("Params");
                blocks.Add(new TBlock
                {
                    El = b,
                    T11 = int.TryParse((string?)b.Attribute("T11ID"), out int t) ? t : 0,
                    Type = int.TryParse((string?)b.Attribute("GROBJTYPE"), out int ty) ? ty : 0,
                    Info = (string?)b.Attribute("Info") ?? "",
                    IsaObjId = int.TryParse((string?)p?.Attribute("IsaObjId"), out int io) ? io : 0,
                    CardId = int.TryParse((string?)p?.Attribute("cardId"), out int c) ? c : 0
                });
            }

            // F15: блоки мастера — по имени объекта (IsaObjId не критерий: SCADA
            // переподставляет ID при импорте); ① связка блок ↔ rec ISAOBJSINFO,
            // ② fallback GROBJTYPE=37 + имя MB_TCP_MASTER*
            var masterSet = new HashSet<XElement>(FindMasterElements(blocksEl.Elements("Block"),
                root.Element("ISAOBJSINFO")?.Elements("rec") ?? Enumerable.Empty<XElement>()));
            foreach (var b in blocks) b.IsMaster = masterSet.Contains(b.El);

            var links = new List<TLink>();
            foreach (var l in linksEl?.Elements("Link") ?? Enumerable.Empty<XElement>())
            {
                var fp = ((string?)l.Element("FirstPoint")?.Attribute("FP") ?? "").Split('|');
                var lp = ((string?)l.Element("LastPoint")?.Attribute("LP") ?? "").Split('|');
                links.Add(new TLink
                {
                    El = l,
                    FromT11 = fp.Length > 0 && int.TryParse(fp[0], out int f) ? f : 0,
                    ToT11 = lp.Length > 0 && int.TryParse(lp[0], out int t) ? t : 0
                });
            }

            // —— F132: юниты мастера (компоненты связности блоков) ——
            // Юнит = «логика мастер-блока пакета»: компонента с одним мастером, либо компонента
            // с двумя мастерами — main + RESERVE одного пакета Modbus (резервированное
            // соединение к тем же данным): клонируется как ОДИН юнит, входы RESERVE берутся
            // из резервного подключения станции (twin F68).
            var analysis = AnalyzeUnits(grafTpl, root);
            var blockByT11 = new Dictionary<int, TBlock>();
            foreach (var b in blocks) if (!blockByT11.ContainsKey(b.T11)) blockByT11[b.T11] = b;
            TBlock? BlockOf(int t11) => blockByT11.TryGetValue(t11, out var bb) ? bb : null;
            var units = new List<UnitRef>();
            foreach (var au in analysis.Units)
            {
                var m0 = BlockOf(au.MasterT11[0]);
                if (m0 == null) continue;
                var uBlocks = au.BlockT11.Select(BlockOf).Where(x => x != null).Select(x => x!).ToList();
                units.Add(new UnitRef
                {
                    Master = m0,
                    Reserve = au.IsPair ? BlockOf(au.MasterT11[1]) : null,
                    Unit = uBlocks
                });
            }
            var unitT11Set = new HashSet<int>(units.SelectMany(x => x.Unit).Select(x => x.T11));
            if (units.Count == 0)
                throw new InvalidOperationException(
                    "в шаблоне нет юнита мастера: все мастеры связаны общей логикой" +
                    (analysis.AmbiguousGroups.Count > 0
                        ? $" ({string.Join("; ", analysis.AmbiguousGroups.Select(gx => string.Join(" + ", gx)))})"
                        : "") +
                    " — размножать нечего (разделите мастеров в SCADA или выберите другой мастер-шаблон)");
            // F132: резервный мастер юнита (main+RESERVE одной компонентой) и резервный юнит
            // (F73: отдельная компонента) — одна и та же роль «резервная сторона пакета»
            var reserveMasterT11 = units[0].Reserve?.T11 ??
                                   (units.Count > 1 ? units[1].Master.T11 : 0);

            // F19: активен только основной юнит — «мастер, указанный в XML-шаблоне»
            // (units[0]: порядок документа совпадает с MasterNameBase из Parse). Лишние
            // юниты-мастера не размножаются: их имена в превью отсутствуют, а размножение
            // давало дубли (ModbusTCP_2 ×2) и лишние блоки (ModbusTCP_3). Блоки/связи
            // исключённых юнитов в результат не попадают; предупреждение — в журнал/статус.
            var warnings = new List<string>();
            // F132: неоднозначные компоненты (3+ мастера) не размножаются
            foreach (var gx in analysis.AmbiguousGroups)
                warnings.Add($"F132: в шаблоне {gx.Count} мастера связаны общей логикой " +
                    $"[{string.Join(", ", gx)}] — такой юнит не размножается " +
                    "(разделите мастеров в SCADA)");
            // F73: units[1] (резервный мастер) клонируется в main-пакеты с twin;
            // units[2+] не клонируются (в превью один блок на пакет)
            if (units.Count > 2)
            {
                var extra = string.Join(", ", units.Skip(2).Select(u => u.Master.Info));
                warnings.Add($"F73: в шаблоне {units.Count} юнита мастера — юниты мастера " +
                    $"[{extra}] не клонируются");
            }
            // F132: юнит main+RESERVE уже содержит резервную сторону — третий мастер,
            // связанный отдельной компонентой, не клонируется (иначе 3 мастера на пакет)
            else if (units.Count == 2 && units[0].Reserve != null)
                warnings.Add($"F73: в шаблоне есть отдельный юнит мастера «{units[1].Master.Info}» " +
                    "при паре main+RESERVE — он не клонируется (резервная сторона уже в юните)");
            // F132: резервная сторона есть либо в юните (main+RESERVE одной компонентой),
            // либо отдельным юнитом (F73)
            bool hasReserveSide = units[0].Reserve != null || units.Count > 1;
            if (units.Count > 1 && units[0].Reserve == null &&
                packets.Any(pp => !pp.IsReserve && pp.ReserveTwin == null))
                warnings.Add("F73: шаблон содержит резервный мастер, но у пакета нет " +
                    "резервного подключения (M_SlaveIdBackup) — резервная сторона " +
                    "шаблона в этом пакете не клонирована");
            var activeT11 = new HashSet<int>(units[0].Unit.Select(x => x.T11));
            // F73: units[1] (резервный мастер) клонируется per-packet при наличии twin
            var unit1T11 = units.Count > 1
                ? new HashSet<int>(units[1].Unit.Select(x => x.T11))
                : new HashSet<int>();
            // F73: из исключённых юнитов — только units[2+]
            var droppedT11 = new HashSet<int>(unitT11Set.Where(t =>
                !activeT11.Contains(t) && !unit1T11.Contains(t)));

            // F70/F132: reserve-токен — настройка BlockTokenReserve, иначе имя второго мастера
            // шаблона (NAME_PACK_TCP_RESERVE): из юнита main+RESERVE либо отдельного юнита.
            // Один и тот же токен — во всех подменах Write
            string reserveTok = !string.IsNullOrWhiteSpace(s.BlockTokenReserve)
                ? s.BlockTokenReserve.Trim()
                : units[0].Reserve?.Info ?? (units.Count > 1 ? units[1].Master.Info : "");
            bool HasTok(TBlock x) =>
                ContainsMasterToken(x.Info, info.MasterNameBase, reserveTok);

            // F70: пул «сирот с токенами» — логика вне юнитов (мастера в шаблоне НЕ
            // связаны графически с логикой: SCADA-ссылки вида X.Busy работают по имени)
            // и не-мастерские блоки исключённых (F19) юнитов. Такая логика клонируется
            // в каждый main-пакет с подменой токенов (main → имя пакета, reserve → имя
            // twin); в twin-пакеты НЕ клонируется (иначе конфликт имён в одном клоне).
            // Компоненты совсем без токенов — по-прежнему «общие», пишутся один раз.
            var compOfT11 = new Dictionary<int, int>();   // F132: T11 → номер компоненты
            for (int ci = 0; ci < analysis.Components.Count; ci++)
                foreach (var t in analysis.Components[ci])
                    if (!compOfT11.ContainsKey(t)) compOfT11[t] = ci;
            var orphanTokenT11 = new HashSet<int>();
            foreach (var g in blocks.GroupBy(x => compOfT11.TryGetValue(x.T11, out int ci) ? ci : -1))
            {
                var list = g.ToList();
                if (list.Any(x => unitT11Set.Contains(x.T11))) continue; // F73: юниты — в unitBlocks
                if (list.All(x => activeT11.Contains(x.T11))) continue; // активный юнит — уже клонируется
                var nonMasters = list.Where(x => !x.IsMaster).ToList();
                if (!nonMasters.Any(HasTok)) continue; // без токенов — общие (как раньше)
                foreach (var x in nonMasters)
                    orphanTokenT11.Add(x.T11); // мастры «лишних» юнитов исключаются (F19)
            }
            var orphanBlocks = blocks.Where(x => orphanTokenT11.Contains(x.T11)).ToList();
            // набор клонируемых блоков пакета: main = юнит + сироты; twin = только юнит
            var cloneT11Main = new HashSet<int>(activeT11);
            foreach (var t in orphanTokenT11) cloneT11Main.Add(t);

            // —— счётчики клонов: продолжение после шаблонных ID ——
            int maxTplT11 = blocks.Count > 0 ? blocks.Max(b => b.T11) : 0;
            int nextT11 = Math.Max(s.BaseT11Id, maxTplT11 + 1);
            int maxTplCard = blocks.Count > 0 ? blocks.Max(b => b.CardId) : 0;
            int nextCard = Math.Max(s.BaseCardId, maxTplCard + 1);

            // F70: «общие» — без токенов (сироты с токенами клонируются в main-пакеты)
            var commonBlocks = blocks
                .Where(b => !cloneT11Main.Contains(b.T11) && !droppedT11.Contains(b.T11) &&
                            !unit1T11.Contains(b.T11))
                .ToList();
            // F73: T11 общей логики — клонируется per-packet вместе с юнитами
            var commonT11 = new HashSet<int>(commonBlocks.Select(x => x.T11));
            // F19: связи исключённых юнитов не включаются ни в «общие», ни в клоны —
            // иначе в результат утекут ссылки на блоки, которых в нём больше нет;
            // F70: связи пула сирот (оба конца ∈ cloneT11Main) тоже исключаются из
            // общих — они клонируются per-packet в main
            var commonLinks = links
                .Where(l => !cloneT11Main.Contains(l.FromT11) && !cloneT11Main.Contains(l.ToT11) &&
                            !droppedT11.Contains(l.FromT11) && !droppedT11.Contains(l.ToT11) &&
                            !unit1T11.Contains(l.FromT11) && !unit1T11.Contains(l.ToT11)).ToList();
            var outBlocks = new List<XElement>();
            var outLinks = new List<XElement>();
            var outPrims = new List<XElement>();
            var outCards = new List<XElement>();   // новые rec ISACARDSINFO (клоны)
            // F109: база имени → cardId: мастер и его члены (.Busy/.Error) делят одну
            // карточку (как в шаблоне SCADA); rec Info — база без окончания
            var cardByBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var masterMeta = new Dictionary<string, (int CardId, string Iv)>(StringComparer.OrdinalIgnoreCase);
            var tplPrims = onePou.Element("GrObj")?.Elements("OnePrim").ToList() ?? new List<XElement>();

            // общие блоки/связи — один раз, как в шаблоне
            // F69: объект вне юнита пакета с токеном мастера — подмена невозможна
            // (нет контекста пакета) — красное предупреждение, текст остаётся шаблонным
            // F73: при пустом списке пакетов — шаблон один раз (без подмен);
            // при пакетах общая логика клонируется per-packet ниже
            if (packets.Count == 0)
            {
            var tokenWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in commonBlocks)
            {
                if (ContainsMasterToken(b.Info, info.MasterNameBase, reserveTok) &&
                    tokenWarned.Add("blk|" + b.Info))
                    warnings.Add($"ИМЯ: объект «{b.Info}» вне юнита пакета (общий блок) — " +
                        "токен имени мастера не заменён: подмена применяется только к логике " +
                        "пакета (main/reserve); задайте строку маппинга объектов");
                outBlocks.Add(new XElement(b.El));
            }
            foreach (var l in commonLinks) outLinks.Add(new XElement(l.El));
            // F70: примитивы пула сирот (SourceT11 ∈ cloneT11Main) клонируются per-packet
            // в main — в общие не пишутся (иначе дубль в main-файле)
            foreach (var pr in tplPrims)
                if (!int.TryParse((string?)pr.Attribute("SourceT11ID"), out int st) ||
                    (!cloneT11Main.Contains(st) && !droppedT11.Contains(st)))
                {
                    // F69: [TEXT] общего примитива с токеном — предупреждение (без контекста пакета)
                    string ctext = pr.Element("PARAMS")?.Value ?? "";
                    var cm = Regex.Match(ctext, @"(?m)^\[TEXT\]=([^\r\n]*)");
                    if (cm.Success && ContainsMasterToken(cm.Groups[1].Value,
                            info.MasterNameBase, reserveTok) &&
                        tokenWarned.Add("prim|" + cm.Groups[1].Value))
                        warnings.Add($"ИМЯ: текст примитива «{cm.Groups[1].Value.Trim()}» вне " +
                            "юнита пакета — токен имени мастера не заменён (нет контекста пакета)");
                    outPrims.Add(new XElement(pr));
                }

            }
            int cols = Math.Max(1, s.ColumnsPerRow);
            // F78: bbox шаблона по блокам/примитивам, клонируемым в кластер (юниты
            // main/reserve при наличии twin-пакетов, сироты с токенами, общая логика;
            // units[2+] не клонируются) — кластеры геометрически идентичны и отличаются
            // только сдвигом (dx,dy), поэтому по bbox контролируются наложения между ними
            var bboxT11 = new HashSet<int>(cloneT11Main);
            if (units.Count > 1 && packets.Any(pt => !pt.IsReserve && pt.ReserveTwin != null))
                foreach (var t11u in unit1T11) bboxT11.Add(t11u);
            foreach (var t11c in commonT11) bboxT11.Add(t11c);
            int tplX0 = int.MaxValue, tplY0 = int.MaxValue;
            int tplX1 = int.MinValue, tplY1 = int.MinValue;
            foreach (var b in blocks)
            {
                if (!bboxT11.Contains(b.T11)) continue;
                var g0 = b.El.Element("Graphics");
                if (g0 == null) continue;
                int bx = int.TryParse((string?)g0.Attribute("X"), out int v1) ? v1 : 0;
                int by = int.TryParse((string?)g0.Attribute("Y"), out int v2) ? v2 : 0;
                int bw = int.TryParse((string?)g0.Attribute("WIDTH"), out int v3) ? v3 : 0;
                int bh = int.TryParse((string?)g0.Attribute("HEIGHT"), out int v4) ? v4 : 0;
                tplX0 = Math.Min(tplX0, bx);
                tplY0 = Math.Min(tplY0, by);
                tplX1 = Math.Max(tplX1, bx + bw);
                tplY1 = Math.Max(tplY1, by + bh);
            }
            // примитивы шаблона клонируются per-packet (F73) — включаем их в bbox
            foreach (var pr in tplPrims)
            {
                if (int.TryParse((string?)pr.Attribute("SourceT11ID"), out int st) &&
                    !bboxT11.Contains(st)) continue;
                int px = int.TryParse((string?)pr.Attribute("X"), out int v1) ? v1 : 0;
                int py = int.TryParse((string?)pr.Attribute("Y"), out int v2) ? v2 : 0;
                int pw = int.TryParse((string?)pr.Attribute("WIDTH"), out int v3) ? v3 : 0;
                int ph = int.TryParse((string?)pr.Attribute("HEIGHT"), out int v4) ? v4 : 0;
                tplX0 = Math.Min(tplX0, px);
                tplY0 = Math.Min(tplY0, py);
                tplX1 = Math.Max(tplX1, px + pw);
                tplY1 = Math.Max(tplY1, py + ph);
            }
            bool hasTplBBox = tplX1 > tplX0 && tplY1 > tplY0;
            // F78: размещённые прямоугольники кластеров — общий список между проходами
            // WriteProtocolSplit (разные POU одного экспорта не наезжают друг на друга)
            var placed = placedRects ?? new List<(int X0, int Y0, int X1, int Y1)>();
            bool rtuIpWarned = false;   // F35: RTU без IP/порта в IV — один раз на экспорт
            var textWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // F38: (пакет|объект)
            // F52: предупреждения «объект мастер-шаблона без строки маппинга» — один раз на объект
            var mainMapWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // F73: счётчик кластеров — twin при наличии reserve-мастера не кластеруется
            int clusterNo = 0;
            // F132: имена мастеров плана (main + reserve-twin) — для уникальности имён
            // резервных мастеров юнита, клонируемых без резервного twin-пакета
            var planMasterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ppn in packets)
                if (!string.IsNullOrWhiteSpace(ppn.MasterName)) planMasterNames.Add(ppn.MasterName.Trim());
            // F132: резервная сторона пакета: у юнита main+RESERVE она клонируется ВСЕГДА
            // (структура неделима), у отдельного reserve-юнита (F73) — только при twin;
            // предупреждение «без резервного подключения» — один раз на станцию
            bool IsReserveCloned(MbPacketPlan pp) =>
                !pp.IsReserve && hasReserveSide &&
                (units[0].Reserve != null || pp.ReserveTwin != null);
            var resNoTwinWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int idx = 0; idx < packets.Count; idx++)
            {
                var p = packets[idx];
                int k = p.No;   // F50: только имена/ID/предупреждения — глобальная уникальность
                // F50: координаты кластера — от локального порядкового номера пакета в файле
                // (posBase + idx), а не от глобального p.No: новый файл/POU начинается
                // с верхней части листа, без «дыр» и пропусков при раздельном экспорте (F37)
                if (p.IsReserve && hasReserveSide) continue; // F73/F132: резерв уже в main-клоне
                int pos = posBase + clusterNo;
                clusterNo++;
                int dx = (pos % cols) * Math.Max(1, s.ColumnStep);
                int dy = (pos / cols) * Math.Max(1, s.RowStep);
                // F78: bbox кластера накладывается на уже размещённые — весь кластер
                // (мастер-пакет + доп. логика) переносится ниже; геометрия шаблона
                // внутри кластера сохраняется (пакет не «сжимается»)
                if (hasTplBBox)
                {
                    bool moved = false;
                    while (true)
                    {
                        int rx0 = tplX0 + dx, ry0 = tplY0 + dy;
                        int rx1 = tplX1 + dx, ry1 = tplY1 + dy;
                        int below = int.MinValue;
                        bool hit = false;
                        foreach (var r in placed)
                            if (rx0 < r.X1 && r.X0 < rx1 && ry0 < r.Y1 && r.Y0 < ry1)
                            {
                                below = Math.Max(below, r.Y1);
                                hit = true;
                            }
                        if (!hit) break;
                        dy = below - tplY0 + F78ClusterGap;
                        moved = true;
                    }
                    if (moved)
                        warnings.Add($"F78: пакет «{p.MasterName}» перенесён ниже — " +
                            "наложение на ранее размещённые блоки");
                    placed.Add((tplX0 + dx, tplY0 + dy, tplX1 + dx, tplY1 + dy));
                }

                // F19: размножается только основной юнит — «мастер, указанный в XML-шаблоне»
                // (units[0]); имя мастера строго из плана (превью), без сдвига за счёт
                // дополнительных юнитов шаблона (units[1..] исключены, см. warnings)
                // F73: размножается СЬ шаблон per-packet: юнит main + юнит reserve
                // (units[1] при наличии twin) + сироты + общая логика
                {
                    var master = units[0].Master;
                    var unit = units[0].Unit;
                    var t11Map = new Dictionary<int, int>();
                    var cloneByT11 = new Dictionary<int, XElement>();
                    // F70: набор блоков пакета: main = юнит мастера + сиротская логика с
                    // токенами (клонируется per-packet с подменой); twin (IsReserve) — только
                    // юнит (иначе оба токена в twin-клоне дали бы одно имя — конфликт)
                    // F73: блоки пакета: юнит main + юнит reserve (units[1] при наличии
                    // twin) + сироты + общая логика — всё per-packet
                    // F132: юнит main+RESERVE неделим — оба мастера и обвязка уже в unit
                    var unitBlocks = new List<TBlock>(unit);
                    if (units[0].Reserve == null && units.Count > 1 &&
                        p.ReserveTwin != null && !p.IsReserve)
                        unitBlocks.AddRange(units[1].Unit);
                    unitBlocks.AddRange(orphanBlocks);
                    unitBlocks.AddRange(commonBlocks);
                    string masterName = p.MasterName;
                    // F69: reserve-имя пары: у main-пакета — имя twin, у twin-пакета —
                    // собственное имя (клон сам является reserve-блоком); reserve-блоков
                    // нет вовсе — null (резервный токен не заменяется + предупреждение)
                    // F132: у юнита main+RESERVE без резервного подключения — историческое
                    // «{имя main}_reserve» (уникальное в пределах экспорта)
                    string? reserveName69;
                    if (p.IsReserve) reserveName69 = p.MasterName;
                    else if (p.ReserveTwin != null) reserveName69 = p.ReserveTwin.MasterName;
                    else if (units[0].Reserve != null)
                        reserveName69 = ModbusBlockPlannerService.MakeUniqueName(
                            masterName + "_reserve", planMasterNames);
                    else reserveName69 = null;
                    // F70: уникальность Info в клонах — имя мастера резервируется заранее
                    // (подмена токенов у объекта может дать его же имя)
                    var usedInfo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    usedInfo.Add(masterName);
                    if (IsReserveCloned(p) && !string.IsNullOrEmpty(reserveName69))
                        usedInfo.Add(reserveName69!); // F73/F132: имя резервного мастера

                    foreach (var b in unitBlocks)
                    {
                        // F60: шаблонные T11ID/cardId НЕ переиспользуются ни при k=1, ни при
                        // k>1 — каждый клон получает свежие ID (раньше пакет №1 наследовал
                        // шаблонные ID и при импорте в проект SCADA, где шаблон уже существует,
                        // создание экземпляра первого блока падало с ошибкой уникальности)
                        int newT11 = nextT11++;
                        t11Map[b.T11] = newT11;
                        bool isMasterClone = b.T11 == master.T11;
                        // F76: резервный мастер пакета — имя тоже фиксировано планом
                        // (заранее в usedInfo — без проверки уникальности на своё же имя)
                        // F132: резервный мастер юнита main+RESERVE либо отдельного
                        // reserve-юнита (F73) — одна и та же роль
                        bool isReserveMasterClone = !isMasterClone && reserveMasterT11 != 0 &&
                            b.T11 == reserveMasterT11 && IsReserveCloned(p);
                        string name;
                        if (isMasterClone)
                        {
                            name = masterName;
                        }
                        else if (isReserveMasterClone)
                            name = reserveName69!; // F73/F132: резервный мастер — имя пары
                        else if (IsSimpleBlock(b))
                            name = b.Info; // F76: простой блок — имя 1:1 из шаблона
                        else if (ContainsMasterToken(b.Info, info.MasterNameBase, reserveTok))
                        {
                            // F69: подмена токенов имени мастера в имени объекта логики
                            // (NAME_PACK_TCP_MAINE.busy → {имя_этого_пакета}.busy,
                            // NAME_PACK_TCP_RESERVE_LINK → {reserve-имя}_LINK); суффикс/член
                            // после токена сохраняется, его может переопределить маппинг F52
                            name = SubstituteMasterTokens(b.Info, info.MasterNameBase,
                                reserveTok, p.MasterName, reserveName69);
                            string resT = reserveTok;
                            if (resT.Length > 0 &&
                                b.Info.IndexOf(resT, StringComparison.OrdinalIgnoreCase) >= 0 &&
                                string.IsNullOrEmpty(reserveName69))
                                warnings.Add($"ИМЯ: объект «{b.Info}» (пакет {p.MasterName}) — " +
                                    "резервный токен не заменён: у пакета нет reserve-блока " +
                                    "(проверьте M_SlaveIdBackup/токен reserve)");
                        }
                        else name = ShiftInstanceName(b.Info, k);

                        var clone = new XElement(b.El);
                        // F52: объекты основного шаблона (блоки 31/34 юнита, кроме мастера) —
                        // подстановка по строке маппинга «Объекты data-шаблонов» (Direction
                        // «мастер»): колонка/«{}» → канал ИМЕНИ (TagNameFor тега 31, значение
                        // как есть у константы 34), «Начальное значение» → <IV>; без строки
                        // маппинга — шаблонное Info без изменений. Входы мастера ПЕРЕБИВАЮТ
                        // маппинг плановыми значениями ниже (F35)
                        if (!isMasterClone)
                        {
                            string? mapped52 = ApplyMasterObjMapping101(clone, p, b.Info,
                                FindMasterObjRow(masterObjVars, b.Info), dataVars, dataVarsTemplateKey,
                                info.MasterNameBase, reserveTok, reserveName69,
                                warnings, mainMapWarned, out string? name101);
                            if (name101 != null) name = name101;
                            // F76: имя простого блока из шаблона не трогаем (без подмены
                            // токенов/санитизации); подстановка маппинга (mapped52) —
                            // осознанное действие пользователя, обрабатывается как раньше
                            bool keepTplName = IsSimpleBlock(b) && mapped52 == null;
                            if (!keepTplName)
                            {
                                // F69: подмена токена и в результате маппинга (литерал может
                                // содержать токен); затем валидация/автозамена имени объекта —
                                // до первой точки («.busy» — член, точка-разделитель сохраняется)
                                name = SubstituteMasterTokens(name, info.MasterNameBase,
                                    reserveTok, p.MasterName, reserveName69);
                                string fixedName = SanitizeObjectInfo(name, out bool renObj);
                                if (renObj)
                                    warnings.Add($"ИМЯ: объект «{name}» → «{fixedName}» " +
                                        "(спецсимволы заменены на «_»)");
                                name = fixedName;
                            }
                            // F69: значение константы (T11Text не-члена) с токеном — подмена
                            var t11v = clone.Element("Params")?.Attribute("T11Text");
                            if (t11v != null && !string.IsNullOrEmpty(t11v.Value) &&
                                !t11v.Value.StartsWith(".", StringComparison.Ordinal) &&
                                ContainsMasterToken(t11v.Value, info.MasterNameBase, reserveTok))
                                t11v.Value = SubstituteMasterTokens(t11v.Value, info.MasterNameBase,
                                    reserveTok, p.MasterName, reserveName69);
                        }
                        // F70: уникальность Info в пределах клона — подмена токенов может
                        // дать имя, совпадающее с другим объектом: первый блок сохраняет
                        // имя, повтор получает суффикс + красное предупреждение «ИМЯ:»
                        // (мастер исключён — его имя зафиксировано планом/превью)
                        // F76: простые блоки — без уникальности (дубли Info легальны);
                        // резервный мастер — имя зарезервировано планом, как и основной
                        if (!isMasterClone && !isReserveMasterClone && !IsSimpleBlock(b) &&
                            !usedInfo.Add(name))
                        {
                            string uniq = ModbusBlockPlannerService.MakeUniqueName(name, usedInfo);
                            warnings.Add($"ИМЯ: конфликт имени «{name}» в пакете " +
                                $"{p.MasterName} — блоку присвоено «{uniq}»");
                            name = uniq;
                        }
                        clone.SetAttributeValue("T11ID", newT11);
                        clone.SetAttributeValue("Info", name);
                        var g = clone.Element("Graphics");
                        if (g != null)
                        {
                            g.SetAttributeValue("X",
                                (int.TryParse((string?)g.Attribute("X"), out int x) ? x : 0) + dx);
                            g.SetAttributeValue("Y",
                                (int.TryParse((string?)g.Attribute("Y"), out int y) ? y : 0) + dy);
                        }
                        var pr = clone.Element("Params");
                        if (pr != null && b.CardId > 0)
                        {
                            // F109: карточка — по базе имени (мастер и члены .Busy/.Error
                            // делят одну карточку, как в шаблоне SCADA); rec Info — база
                            // без окончания: SCADA формирует тег UPPER(card.Info)+T11Text,
                            // иначе импорт даёт удвоение окончания (_X.BUSY.Busy)
                            string t11Text = (string?)pr.Attribute("T11Text") ?? "";
                            string cardBase = CardBaseName(name, t11Text);
                            if (!cardByBase.TryGetValue(cardBase, out int newCard))
                            {
                                newCard = NextCardId(ref nextCard);
                                cardByBase[cardBase] = newCard;
                                var tplRec = root.Element("ISACARDSINFO")?.Elements("rec")
                                    .FirstOrDefault(r => ((string?)r.Attribute("ID")) == b.CardId.ToString());
                                var rec = tplRec != null ? new XElement(tplRec) : new XElement("rec");
                                rec.SetAttributeValue("ID", newCard);
                                rec.SetAttributeValue("Info", cardBase);
                                if (rec.Attribute("IsRetain") == null) rec.SetAttributeValue("IsRetain", "1");
                                if (rec.Attribute("Name") == null) rec.SetAttributeValue("Name", "");
                                if (rec.Attribute("SSize") == null) rec.SetAttributeValue("SSize", "0");
                                if (rec.Attribute("KLPath") == null) rec.SetAttributeValue("KLPath", "");
                                outCards.Add(rec);
                            }
                            pr.SetAttributeValue("cardId", newCard);
                        }
                        cloneByT11[newT11] = clone;
                        outBlocks.Add(clone);
                    }

                    // подстановки значений входов мастера по связям шаблона (константе —
                    // Info/T11Text, тегу — IV); F35: остальные входы пишутся в <IV> мастера
                    // F132: входы РЕЗЕРВНОГО мастера юнита main+RESERVE — значения
                    // резервного подключения пакета (twin F68), без twin — параметры main
                    foreach (var l in links)
                    {
                        bool isMainIn = l.ToT11 == master.T11;
                        bool isResIn = !isMainIn && reserveMasterT11 != 0 &&
                                       l.ToT11 == reserveMasterT11 && IsReserveCloned(p);
                        bool isExtraResIn = !isMainIn && !isResIn && units[0].Reserve == null &&
                                            units.Count > 1 && p.ReserveTwin != null &&
                                            !p.IsReserve && l.ToT11 == units[1].Master.T11;
                        if (!isMainIn && !isResIn && !isExtraResIn) continue;
                        string port = PortOf(l.El.Element("LastPoint")?.Attribute("LP")?.Value);
                        if (port.Length == 0) continue;
                        // F73/F132: входы резервного мастера — значения его плана
                        MbPacketPlan side = isMainIn
                            ? p
                            : (IsReserveCloned(p) ? p.ReserveTwin ?? p : p.ReserveTwin!);
                        string? val = MasterInputValue(side, port, s);
                        if (val != null && t11Map.TryGetValue(l.FromT11, out int srcNew))
                            ApplyInputValue(cloneByT11[srcNew], val);
                    }

                    var masterClone = cloneByT11[t11Map[master.T11]];

                    // F35: синтез блоков-констант F34 отменён — недостающие входы мастера
                    // (Mode/Address/Count/IpOctet_1..4/Port и т.д.) пишутся в позиционную
                    // строку <IV> блока мастера (BuildMasterIv ниже)
                    // RTU-опознание — имя блока/пакета либо имя объекта библиотеки
                    // (rec ISAOBJSINFO по IsaObjId мастера: MB_RTU_MASTER)
                    string masterObjName =
                        root.Element("ISAOBJSINFO")?.Elements("rec")
                            .FirstOrDefault(r => (string?)r.Attribute("ID") ==
                                                 master.IsaObjId.ToString())?
                            .Attribute("Info")?.Value ?? "";
                    bool masterRtu =
                        masterName.IndexOf("RTU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        master.Info.IndexOf("RTU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        masterObjName.IndexOf("RTU", StringComparison.OrdinalIgnoreCase) >= 0;


                    // F35: позиционная строка IV мастера — значения плана по карте позиций
                    // (2=SlaveId, 3=TimeOut, 4=Mode, 5=Address, 7=Count, 17-20=IpOctet_1..4,
                    // 21=Port); пустой IV шаблона дополняется скелетом эталонных примеров;
                    // RTU-мастеру IP/порт (17-21) не пишутся (+ предупреждение один раз)
                    var mp = masterClone.Element("Params");
                    string srcIv = mp?.Element("IV")?.Value ?? "";
                    string newIv = BuildMasterIv(srcIv, p, s, masterRtu);
                    if (mp != null)
                    {
                        var ivEl = mp.Element("IV");
                        if (ivEl == null) { ivEl = new XElement("IV"); mp.Add(ivEl); }
                        ivEl.Value = newIv;
                    }
                    if (masterRtu && !rtuIpWarned)
                    {
                        rtuIpWarned = true;
                        warnings.Add("F35: RTU-мастер — IP/порт (позиции 17-21 IV) не " +
                            "записываются (у MB_RTU_MASTER их нет; COM-порт задаёт шаблон RTU)");
                    }
                    // cardId мастера пакета — из Params клона (учтён в cardMap)
                    int masterCard = mp != null && int.TryParse((string?)mp.Attribute("cardId"), out int mc)
                        ? mc : 0;
                    masterMeta[masterName] = (masterCard, newIv);
                    // F73/F132: резервный мастер (units[1] либо второй мастер юнита
                    // main+RESERVE) клонируется в main-пакете с именем пары — его IV/cardId
                    // тоже в метаданные (файл привязок и data-цепочки F71)
                    if (IsReserveCloned(p) && reserveMasterT11 != 0 &&
                        t11Map.TryGetValue(reserveMasterT11, out int t11Res))
                    {
                        var rc = cloneByT11[t11Res];
                        var rp = rc.Element("Params");
                        string srcIvR = rp?.Element("IV")?.Value ?? "";
                        string newIvR = BuildMasterIv(srcIvR, p.ReserveTwin ?? p, s, masterRtu);
                        if (rp != null)
                        {
                            var ivR = rp.Element("IV");
                            if (ivR == null) { ivR = new XElement("IV"); rp.Add(ivR); }
                            ivR.Value = newIvR;
                        }
                        int cardR = rp != null && int.TryParse((string?)rp.Attribute("cardId"), out int mr) ? mr : 0;
                        if (!string.IsNullOrEmpty(reserveName69))
                            masterMeta[reserveName69!] = (cardR, newIvR);
                        // F132: резервного подключения нет — мастер RESERVE получает
                        // параметры main (иначе блок «висел» бы с шаблонными входами)
                        if (p.ReserveTwin == null &&
                            resNoTwinWarned.Add((p.Controller ?? "") + "|" + (p.Station ?? "")))
                            warnings.Add($"F132: {p.Station}: у пакета «{masterName}» нет резервного " +
                                "подключения (M_SlaveIdBackup/IpReserve) — мастер RESERVE " +
                                "клонирован с параметрами main");
                    }

                    // связи пакета: PL сдвигается на (dx,dy), T11ID перенумеровываются
                    // F19: только блоки активного юнита — чужие юниты не включаются
                    // (иначе связи исключённых юнитов копировались с несмапленными T11);
                    // F70: main — юнит + сиротская логика с токенами; twin — только юнит
                    // F73: набор связей пакета — все блоки его клона (юниты+сироты+общие)
                    var cloneSet = new HashSet<int>(cloneT11Main);
                    if (units[0].Reserve == null && units.Count > 1 &&
                        p.ReserveTwin != null && !p.IsReserve)
                        foreach (var t11r in unit1T11) cloneSet.Add(t11r);
                    foreach (var t11c in commonT11) cloneSet.Add(t11c);
                    foreach (var l in links.Where(l =>
                                 cloneSet.Contains(l.FromT11) && cloneSet.Contains(l.ToT11)))
                    {
                        var clone = new XElement(l.El);
                        ShiftPointList(clone, dx, dy);
                        RemapEndPoint(clone, "FirstPoint", "FP", t11Map);
                        RemapEndPoint(clone, "LastPoint", "LP", t11Map);
                        outLinks.Add(clone);
                    }

                    // примитивы шаблона (заголовки), относящиеся к юниту — клонируются с пакетом
                    foreach (var pr in tplPrims)
                    {
                        if (!int.TryParse((string?)pr.Attribute("SourceT11ID"), out int st))
                        {
                            // F73: примитив без источника — клон per-packet со сдвигом
                            var prn = new XElement(pr);
                            prn.SetAttributeValue("X",
                                (int.TryParse((string?)prn.Attribute("X"), out int pxn) ? pxn : 0) + dx);
                            prn.SetAttributeValue("Y",
                                (int.TryParse((string?)prn.Attribute("Y"), out int pyn) ? pyn : 0) + dy);
                            ApplyPrimTextSubstitution(prn, p, dataVars, dataVarsTemplateKey,
                                warnings, textWarned, info.MasterNameBase, reserveTok);
                            outPrims.Add(prn);
                            continue;
                        }
                        if (!t11Map.TryGetValue(st, out int stNew)) continue; // пропущенная компонента
                        var prc = new XElement(pr);
                        prc.SetAttributeValue("SourceT11ID", stNew);
                        prc.SetAttributeValue("X",
                            (int.TryParse((string?)prc.Attribute("X"), out int px) ? px : 0) + dx);
                        prc.SetAttributeValue("Y",
                            (int.TryParse((string?)prc.Attribute("Y"), out int py) ? py : 0) + dy);
                        // F38: подстановка текста [TEXT] примитива по таблице объектов
                        // (LOOPComment(Text) и др.) — значение пишется пер-пакетно;
                        // F69: подмена токенов имени мастера в тексте
                        ApplyPrimTextSubstitution(prc, p, dataVars, dataVarsTemplateKey,
                            warnings, textWarned, info.MasterNameBase, reserveTok);
                        outPrims.Add(prc);
                    }
                }
            }

            // —— BufScadaPOUS ——
            var outRoot = new XElement("BufScadaPOUS");
            outRoot.Add(new XElement(root.Element("Common")!));
            var pou = new XElement(onePou);
            // F17: имя POU основного файла — по PouNamePattern (контекст — первый пакет);
            // пусто/не разрешилось — историческое NAME из шаблона (MB_Master_4)
            string pouName = BuildPouName(s.PouNamePattern, info.MasterNameBase,
                packets.Count > 0 ? packets[0] : null, warnings);
            if (pouName.Length > 0) pou.SetAttributeValue("NAME", pouName);
            // F61: комментарий POU основного файла — по PouCommentPattern (контекст — первый
            // пакет, как у имени); пусто — Disc шаблона (историческое поведение)
            string pouDisc = BuildPouComment(s.PouCommentPattern, info.MasterNameBase,
                packets.Count > 0 ? packets[0] : null);
            if (pouDisc.Length > 0) pou.SetAttributeValue("Disc", pouDisc);
            pou.Element("ISAGraf")?.Remove();
            pou.Element("GrObj")?.Remove();
            var pp = pou.Element("PARAMS");
            if (pp != null && packets.Count > 0)
            {
                int maxRow = (posBase + clusterNo - 1) / cols; // F73: по числу кластеров // F50: posBase — старт кластера
                int cwidth = Math.Max(int.TryParse((string?)pp.Attribute("WIDTH"), out int w) ? w : 0,
                        300 + cols * Math.Max(1, s.ColumnStep));
                int cheight = Math.Max(int.TryParse((string?)pp.Attribute("HEIGHT"), out int h) ? h : 0,
                        300 + (maxRow + 1) * Math.Max(1, s.RowStep));
                // F78: кластеры, перенесённые вниз при наложении, могут выйти за сеточный
                // холст — холст покрывает фактический bbox содержимого (+100, как F64)
                int actMaxX = 0, actMaxY = 0;
                foreach (var b in outBlocks)
                {
                    var g = b.Element("Graphics");
                    if (g == null) continue;
                    int bx = int.TryParse((string?)g.Attribute("X"), out int v1) ? v1 : 0;
                    int by = int.TryParse((string?)g.Attribute("Y"), out int v2) ? v2 : 0;
                    int bw = int.TryParse((string?)g.Attribute("WIDTH"), out int v3) ? v3 : 0;
                    int bh = int.TryParse((string?)g.Attribute("HEIGHT"), out int v4) ? v4 : 0;
                    actMaxX = Math.Max(actMaxX, bx + bw);
                    actMaxY = Math.Max(actMaxY, by + bh);
                }
                foreach (var pr in outPrims)
                {
                    int qx = int.TryParse((string?)pr.Attribute("X"), out int v1) ? v1 : 0;
                    int qy = int.TryParse((string?)pr.Attribute("Y"), out int v2) ? v2 : 0;
                    int qw = int.TryParse((string?)pr.Attribute("WIDTH"), out int v3) ? v3 : 0;
                    int qh = int.TryParse((string?)pr.Attribute("HEIGHT"), out int v4) ? v4 : 0;
                    actMaxX = Math.Max(actMaxX, qx + qw);
                    actMaxY = Math.Max(actMaxY, qy + qh);
                }
                cwidth = Math.Max(cwidth, actMaxX + 100);
                cheight = Math.Max(cheight, actMaxY + 100);
                pp.SetAttributeValue("WIDTH", cwidth);
                pp.SetAttributeValue("HEIGHT", cheight);
                // F64: печатный холст следует рабочему (PRINTWIDTH/PRINTHEIGHT = WIDTH/HEIGHT)
                pp.SetAttributeValue("PRINTWIDTH", cwidth);
                pp.SetAttributeValue("PRINTHEIGHT", cheight);
            }
            var iSAGraf = new XElement("ISAGraf");
            var blocksOutEl = new XElement("Blocks");
            foreach (var b in outBlocks) blocksOutEl.Add(b);
            iSAGraf.Add(blocksOutEl, new XElement("Gotos"));
            var linksOutEl = new XElement("Links");
            foreach (var l in outLinks) linksOutEl.Add(l);
            iSAGraf.Add(linksOutEl);
            pou.Add(iSAGraf);
            var grObj = new XElement("GrObj");
            foreach (var pr in outPrims) grObj.Add(pr);
            pou.Add(grObj);
            outRoot.Add(new XElement("POUS", pou));
            outRoot.Add(new XElement(root.Element("ISAOBJSINFO")!));
            // F19: карточки — только по блокам результата, Info rec = имя блока этого
            // результата (устраняет старые имена вида «MB_TCP_MASTER_4_1» и rec исключённых
            // юнитов-мастеров — как сироты); F60: rec шаблона не копируется для блоков
            // с новым cardId — их rec добавляются из outCards с именем клона
            var cardNames = new Dictionary<int, string>();
            foreach (var b in outBlocks)
            {
                var bp = b.Element("Params");
                if (bp != null && int.TryParse((string?)bp.Attribute("cardId"), out int cid) && cid > 0)
                    // F109: rec шаблона получает базу имени (без члена T11Text)
                    cardNames[cid] = CardBaseName((string?)b.Attribute("Info") ?? "",
                        (string?)bp.Attribute("T11Text") ?? "");
            }
            var cardsEl = new XElement("ISACARDSINFO");
            foreach (var rec in root.Element("ISACARDSINFO")?.Elements("rec") ?? Enumerable.Empty<XElement>())
            {
                if (!int.TryParse((string?)rec.Attribute("ID"), out int rid))
                { cardsEl.Add(new XElement(rec)); continue; }   // rec без ID — как в шаблоне
                if (!cardNames.TryGetValue(rid, out string? name))
                    continue;                                    // rec не используется блоками результата
                var rc = new XElement(rec);
                if (!string.IsNullOrEmpty(name)) rc.SetAttributeValue("Info", name);
                cardsEl.Add(rc);
            }
            foreach (var rec in outCards) cardsEl.Add(rec);
            outRoot.Add(cardsEl);

            var outDoc = new XDocument(new XDeclaration("1.0", "UTF-8", null), outRoot);
            string pousXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                             outDoc.ToString(SaveOptions.DisableFormatting);

            // —— файл привязок (корень <BufScada>): блок 31 «{Master}.DataOut[i]» ——
            // F15: IsaObjId блоков/rec берётся из шаблона (мастер опознан по имени;
            // при импорте SCADA переподставит свой ID); fallback — исторический 15003.
            int masterIsaId = info.MasterIsaId > 0 ? info.MasterIsaId : IsaMaster;
            int bindT11 = nextT11;
            int yBind = 260;
            var bindPairs = new HashSet<(string Block, int Offset)>();
            var bindBlocks = new XElement("Blocks");
            foreach (var p in packets)
                foreach (var b in p.Bindings)
                {
                    // F18: DataOut блока мастера — массив байт: индекс = байт
                    // (регистр → *2, бит → /8); дедупликация — по байтовому индексу
                    int bIdx = ModbusBlockPlannerService.DataOutByteIndex(b.Offset, p.IsBit);
                    if (!bindPairs.Add((b.BlockName, bIdx))) continue;
                    if (!masterMeta.TryGetValue(b.BlockName, out var meta)) continue;
                    bindBlocks.Add(new XElement("Block",
                        new XAttribute("GROBJTYPE", "31"),
                        new XAttribute("Info", $"{b.BlockName}.DataOut[{bIdx}]"),
                        new XAttribute("T11ID", bindT11++),
                        new XElement("Graphics",
                            new XAttribute("X", "700"), new XAttribute("Y", yBind),
                            new XAttribute("WIDTH", "220"), new XAttribute("HEIGHT", "20")),
                        new XElement("Params",
                            new XAttribute("T11Text", $".DataOut[{bIdx}]"),
                            new XAttribute("CI", "1"), new XAttribute("CO", "1"),
                            new XAttribute("VMODE", "0"), new XAttribute("Commented", "false"),
                            new XAttribute("IsaObjId", masterIsaId),
                            new XAttribute("cardId", meta.CardId),
                            new XElement("IV", meta.Iv))));
                    yBind += 40;
                }

            var bindCommon = new XElement(root.Element("Common")!);
            bindCommon.SetAttributeValue("PageMode", "4");
            bindCommon.SetAttributeValue("PageID", (string?)onePou.Attribute("ID") ?? "");
            var bindCards = new XElement("ISACARDSINFO");
            foreach (var kv in masterMeta)
            {
                var tplRec = root.Element("ISACARDSINFO")?.Elements("rec")
                    .FirstOrDefault(r => ((string?)r.Attribute("ID")) == kv.Value.CardId.ToString());
                var rec = tplRec != null ? new XElement(tplRec) : new XElement("rec");
                rec.SetAttributeValue("ID", kv.Value.CardId);
                rec.SetAttributeValue("Info", kv.Key);
                if (rec.Attribute("IsRetain") == null) rec.SetAttributeValue("IsRetain", "1");
                if (rec.Attribute("Name") == null) rec.SetAttributeValue("Name", "");
                if (rec.Attribute("SSize") == null) rec.SetAttributeValue("SSize", "0");
                if (rec.Attribute("KLPath") == null) rec.SetAttributeValue("KLPath", "");
                bindCards.Add(rec);
            }
            var bindObjsRec = root.Element("ISAOBJSINFO")?.Elements("rec")
                .FirstOrDefault(r => ((string?)r.Attribute("ID")) == masterIsaId.ToString());
            var bindObjs = new XElement("ISAOBJSINFO",
                bindObjsRec != null
                    ? new XElement(bindObjsRec)
                    : new XElement("rec",
                        new XAttribute("ID", masterIsaId),
                        new XAttribute("Info", "MB_TCP_MASTER"),
                        new XAttribute("LibName", "TenixRtLib")));
            var bindRoot = new XElement("BufScada", bindCommon,
                new XElement("ISAGraf", bindBlocks, new XElement("Gotos"), new XElement("Links")),
                new XElement("GrObj"), bindObjs, bindCards);
            var bindDoc = new XDocument(new XDeclaration("1.0", "UTF-8", null), bindRoot);
            string bindingsXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                                 bindDoc.ToString(SaveOptions.DisableFormatting);

            var gen = new GeneratedXml { PousXml = pousXml, BindingsXml = bindingsXml, ClusterCount = clusterNo };
            foreach (var kv in masterMeta) gen.MasterMeta[kv.Key] = kv.Value;
            foreach (var w in warnings) gen.Warnings.Add(w);
            return gen;
        }

        // ================== F22: генерация по протоколу станции (TCP/RTU) ==================

        /// <summary>F22: собрать BufScadaPOUS + привязки, разделив пакеты по протоколу станции:
        /// TCP-пакеты — по шаблону tcpTemplateXml (текущий шаблон редактора), RTU — по
        /// rtuTemplateXml (SCADA_MASTER_TEMPLATES, имя настройки MasterRtuTemplateName).
        /// RTU-шаблон не задан — RTU-пакеты пропускаются с предупреждением; при наличии обеих
        /// групп результаты склеиваются в один документ (T11/cardId/имена без конфликтов).</summary>
        public GeneratedXml WriteProtocolSplit(IReadOnlyList<MbPacketPlan> packets,
            string tcpTemplateXml, string? rtuTemplateXml, ScadaMbGenSettings s,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars = null,
            string dataVarsTemplateKey = "",
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? masterObjVars = null,
            IReadOnlyDictionary<MbPacketPlan, string>? templateByPacket = null) =>
            WriteProtocolSplit(packets, null, tcpTemplateXml, rtuTemplateXml, s, dataVars, dataVarsTemplateKey, masterObjVars, templateByPacket);

        /// <summary>F29: генерация с выбором шаблона пакетов по станции: templateByStation —
        /// «станция → тело шаблона» (SCADA_MB_SLAVE_RULES.MasterTemplate → SCADA_MASTER_TEMPLATES).
        /// Станция без правила/пустое имя — fallback по протоколу (tcpTemplateXml/rtuTemplateXml).
        /// Пакеты группируются по ТЕЛУ шаблона (одинаковые тела → один проход Write + склейка
        /// MergeSplitResults), поэтому несколько станций с одним шаблоном не дублируют генерацию.
        /// F38: dataVars/dataVarsTemplateKey — таблица объектов маппинга для подстановки текстов
        /// примитивов [TEXT] (см. Write).</summary>
        public GeneratedXml WriteProtocolSplit(IReadOnlyList<MbPacketPlan> packets,
            IReadOnlyDictionary<string, string>? templateByStation,
            string tcpTemplateXml, string? rtuTemplateXml, ScadaMbGenSettings s,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars = null,
            string dataVarsTemplateKey = "",
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? masterObjVars = null,
            IReadOnlyDictionary<MbPacketPlan, string>? templateByPacket = null)
        {
            if (packets == null) throw new ArgumentNullException(nameof(packets));
            if (s == null) throw new ArgumentNullException(nameof(s));

            // —— группировка по телу шаблона (правило станции → иначе fallback по протоколу) ——
            var groups = new Dictionary<string, List<MbPacketPlan>>(StringComparer.Ordinal);
            var fallbackWarnings = new List<string>();
            foreach (var p in packets)
            {
                string st = (p.Station ?? "").Trim();
                string? body = null;
                // F123: мастер-шаблон по Typno пакета приоритетнее шаблона станции (F29)
                if (templateByPacket != null)
                    templateByPacket.TryGetValue(p, out body);
                if (string.IsNullOrWhiteSpace(body) && templateByStation != null && st.Length > 0)
                    templateByStation.TryGetValue(st, out body);
                if (string.IsNullOrWhiteSpace(body))
                    body = p.IsRtu ? rtuTemplateXml : tcpTemplateXml;
                if (string.IsNullOrWhiteSpace(body))
                {
                    fallbackWarnings.Add($"пакеты Modbus RTU ({st}) пропущены: " +
                        "RTU-шаблон мастер-блока не задан (SCADA_MASTER_TEMPLATES → «RTU-шаблон»)");
                    continue;
                }
                if (!groups.TryGetValue(body!, out var list))
                    groups[body!] = list = new List<MbPacketPlan>();
                list.Add(p);
            }

            if (groups.Count == 0)
            {
                // все пакеты пропущены (или их нет) — валидный пустой документ + предупреждения
                var none = Write(new List<MbPacketPlan>(), tcpTemplateXml ?? "", s);
                foreach (var w in fallbackWarnings) none.Warnings.Add(w);
                return none;
            }

            // —— проходы по группам + склейка (вторая и далее — со сдвигом T11/cardId) ——
            GeneratedXml? acc = null;
            var settings = s;
            // F50: локальный отсчёт позиции между группами — кластер каждой группы
            // продолжает предыдущую группу: в склеенном POU нет ни наложений, ни «дыр»
            int posBaseGroups = 0;
            // F78: общие размещённые прямоугольники между группами (разные POU) — кластеры
            // второй группы не должны наезжать на уже размещённые кластеры первой
            var placedRects = new List<(int X0, int Y0, int X1, int Y1)>();
            foreach (var g in groups)
            {
                GeneratedXml gen;
                try
                {
                    gen = Write(g.Value, g.Key, settings, dataVars, dataVarsTemplateKey, posBaseGroups,
                        placedRects, masterObjVars);
                }
                catch (Exception ex)
                {
                    // F132: непригодный шаблон одной группы не обрушивает весь экспорт —
                    // группа пропускается (причина в warnings), остальные файлы формируются
                    var sts = string.Join(", ", g.Value.Select(x => (x.Station ?? "").Trim())
                        .Where(x => x.Length > 0).Distinct());
                    fallbackWarnings.Add($"F132: пакеты ({(sts.Length > 0 ? sts : "без станции")}) " +
                        $"не сгенерированы мастер-шаблоном: {ex.Message}");
                    continue;
                }
                posBaseGroups += gen.ClusterCount; // F73: без дыр от пропущенных twin
                acc = acc == null ? gen : MergeSplitResults(acc, gen);
                settings = ShiftSettingsForSecondPass(s, acc);
            }
            if (acc == null)
                throw new InvalidOperationException(string.Join("; ", fallbackWarnings));
            foreach (var w in fallbackWarnings) acc.Warnings.Add(w);
            return acc;
        }

        /// <summary>F22: настройки второго прохода — BaseT11Id/BaseCardId выше максимумов
        /// первого результата (блоки и привязки), чтобы клоны RTU не пересекались с TCP.
        /// F143: cardId читается через <see cref="MaxCardId"/> (Block/Params/@cardId и
        /// rec ISACARDSINFO/@ID) — прежний MaxIntAttr искал атрибут у самого Block и всегда
        /// давал 0, поэтому второй проход (другой мастер-шаблон в паре) начинал счётчик
        /// карточек с того же значения, что первый, и MergeSplitResults перенумеровывал его
        /// карточки — после чего MasterMeta переставал соответствовать PousXml.</summary>
        private static ScadaMbGenSettings ShiftSettingsForSecondPass(ScadaMbGenSettings s, GeneratedXml first)
        {
            var s2 = s.Clone();
            s2.BaseT11Id = Math.Max(s.BaseT11Id, MaxT11(first.PousXml, first.BindingsXml) + 1);
            int maxCard = MaxCardId(first.PousXml, first.BindingsXml);
            if (maxCard > 0)
                s2.BaseCardId = Math.Max(s.BaseCardId, maxCard + 1);
            return s2;
        }

        /// <summary>F22/F37: максимум T11ID среди Block во всех кусках XML (0 — нет блоков).</summary>
        public static int MaxT11(params string[] xmls)
        {
            int max = 0;
            foreach (var xml in xmls)
            {
                if (string.IsNullOrWhiteSpace(xml)) continue;
                try
                {
                    var root = XDocument.Parse(xml).Root;
                    if (root == null) continue;
                    foreach (var b in root.Descendants("Block"))
                        if (int.TryParse((string?)b.Attribute("T11ID"), out int t) && t > max) max = t;
                }
                catch (System.Xml.XmlException) { /* непарсенный кусок — игнорируем */ }
            }
            return max;
        }

        /// <summary>F22: максимум cardId среди Block в куске XML (Block/Params/@cardId) и
        /// rec ISACARDSINFO (0 — нет).
        /// F143: раньше здесь читался атрибут cardId у самого Block — такого атрибута в формате
        /// нет (cardId лежит в Params), функция всегда возвращала 0. Оставлена как обёртка над
        /// <see cref="MaxCardId"/>, чтобы не разъезжались правила чтения cardId.</summary>
        private static int MaxIntAttr(string xml, string attr)
        {
            if (!string.Equals(attr, "cardId", StringComparison.OrdinalIgnoreCase))
            {
                int m = 0;
                if (string.IsNullOrWhiteSpace(xml)) return m;
                try
                {
                    var root = XDocument.Parse(xml).Root;
                    foreach (var b in root?.Descendants("Block") ?? Enumerable.Empty<XElement>())
                        if (int.TryParse((string?)b.Attribute(attr), out int t) && t > m) m = t;
                }
                catch (System.Xml.XmlException) { }
                return m;
            }
            return MaxCardId(xml);
        }

        /// <summary>F37: максимум cardId во всех кусках XML — Block/@cardId, Block/Params/@cardId
        /// и rec ISACARDSINFO/@ID (0 — нет); используется для непрерывности счётчика карточек
        /// между файлами split-экспорта.</summary>
        public static int MaxCardId(params string[] xmls)
        {
            int max = 0;
            foreach (var xml in xmls)
            {
                if (string.IsNullOrWhiteSpace(xml)) continue;
                try
                {
                    var root = XDocument.Parse(xml).Root;
                    if (root == null) continue;
                    foreach (var b in root.Descendants("Block"))
                    {
                        if (int.TryParse((string?)b.Attribute("cardId"), out int c1) && c1 > max) max = c1;
                        if (int.TryParse((string?)b.Element("Params")?.Attribute("cardId"), out int c2) && c2 > max)
                            max = c2;
                    }
                    foreach (var r in root.Descendants("rec"))
                        if (int.TryParse((string?)r.Attribute("ID"), out int c3) && c3 > max) max = c3;
                }
                catch (System.Xml.XmlException) { /* непарсенный кусок — игнорируем */ }
            }
            return max;
        }

        /// <summary>F37: настройки следующего файла split-экспорта — BaseT11Id/BaseCardId выше
        /// максимумов уже сгенерированных файлов (T11ID/cardId не пересекаются между файлами
        /// при импорте в один проект SCADA).</summary>
        public static ScadaMbGenSettings ShiftSettingsForNextFile(ScadaMbGenSettings s, params string[] xmls)
        {
            var s2 = s.Clone();
            s2.BaseT11Id = Math.Max(s.BaseT11Id, MaxT11(xmls) + 1);
            s2.BaseCardId = Math.Max(s.BaseCardId, MaxCardId(xmls) + 10);
            return s2;
        }

        /// <summary>F38: подстановка текста примитива [OnePrim/&lt;PARAMS&gt;] — идентификатор
        /// (первое слово значения [TEXT], до пробела/запятой) сопоставляется с текстовым
        /// объектом таблицы маппинга (Var «ident(Text)», fallback — «ident»): строка маппинга
        /// ищется сначала по ключу активного data-шаблона (dataVarsTemplateKey), затем
        /// сквозным поиском по всем ключам (текст один на основной шаблон, а Typno-правило
        /// пакета может указывать любой data-шаблон). Найден — ВСЯ строка [TEXT] заменяется
        /// резолвом (ResolveDataVarValue: колонка/«{}»-шаблон по ColumnValues первой точки
        /// пакета, иначе литерал; [TEXT] — только канал значения, без TagNameFor — текст
        /// пишется как есть). Нет строки — текст без изменений + предупреждение один раз на
        /// (пакет, объект); неразрешённая колонка — фолбэк на литерал + предупреждение
        /// (семантика F36).</summary>
        private static void ApplyPrimTextSubstitution(XElement prim, MbPacketPlan p,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars,
            string dataVarsTemplateKey,
            List<string> warnings, HashSet<string> textWarned,
            // F69: токены имени мастера — подмена в тексте [TEXT] (шаблонном и маппинга)
            string? mainToken = null, string? reserveToken = null)
        {
            var pars = prim.Element("PARAMS");
            if (pars == null) return;
            string txt = pars.Value ?? "";
            var m = Regex.Match(txt, @"(?m)^\[TEXT\]=([^\r\n]*)");
            if (!m.Success) return;
            string value = m.Groups[1].Value.Trim();
            if (value.Length == 0) return;
            string ident = (value.Split(new[] { ' ', '\t', ',' },
                StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").Trim();
            if (ident.Length == 0) return;

            // F69: подмена токенов имени мастера (NAME_PACK_TCP_MAINE… → имя блока
            // пакета; reserve-токен → reserve-имя пары) — к шаблонному тексту и к
            // разрешённому значению маппинга
            string SubTokens(string t) => SubstituteMasterTokens(t, mainToken, reserveToken,
                p.MasterName, p.ReserveTwin?.MasterName);

            bool hasDv = dataVars != null && dataVars.Count > 0;
            // строка маппинга: активный ключ data-шаблона, затем сквозной поиск по всем
            (string IoColumn, string Literal, string BitMode, string BitNo) row = default;
            bool found = false;
            if (hasDv)
            {
                found = dataVarsTemplateKey.Length > 0 &&
                        dataVars!.TryGetValue(dataVarsTemplateKey, out var byKey) &&
                        FindTextRow(byKey, ident, out row);
                if (!found)
                    foreach (var kv in dataVars!)
                        if (FindTextRow(kv.Value, ident, out row)) { found = true; break; }
            }
            string warnKey = $"{p.No}|{ident}";
            if (!found)
            {
                if (hasDv && textWarned.Add(warnKey))
                    warnings.Add($"F38: примитив пакета {p.MasterName}: текст «{ident}» — " +
                        "нет строки объекта в маппинге («Объекты data-шаблонов», объект " +
                        $"«{ident}(Text)») — текст не подставлен");
                // F69: без строки маппинга — подмена токенов в шаблонном тексте [TEXT]
                if (ContainsMasterToken(value, mainToken, reserveToken))
                {
                    string subValue = SubTokens(value);
                    if (!string.Equals(subValue, value, StringComparison.Ordinal))
                        ApplyTextValue(pars, m, subValue);
                }
                return;
            }

            var colVals = p.Bindings != null && p.Bindings.Count > 0
                ? ModbusBlockPlannerService.PlanColumns(p.Bindings[0], p, null, warnings, textWarned)
                : null;
            string text = ScadaDataOutXmlService.ResolveDataVarValue(
                row.IoColumn, row.Literal, colVals, out string? unres, out _);
            if (unres != null && textWarned.Add(warnKey + "|unres"))
                warnings.Add($"F38: примитив пакета {p.MasterName}: текст «{ident}» — " +
                    $"колонка/шаблон «{row.IoColumn}» не разрешился ({unres}) — фолбэк на литерал");
            if (string.IsNullOrWhiteSpace(text))
            {
                if (textWarned.Add(warnKey + "|empty"))
                    warnings.Add($"F38: примитив пакета {p.MasterName}: текст «{ident}» — " +
                        "колонка/шаблон/литерал пусты — текст не подставлен");
                return;
            }

            // F69: подмена токенов и в разрешённом тексте маппинга
            text = SubTokens(text);

            // вся строка [TEXT]=… → разрешённый текст (пер-пакетно: значения ColumnValues
            // своей точки пакета); параметры [FONTID]/[HINT] и прочие не трогаются
            ApplyTextValue(pars, m, text);
        }

        /// <summary>F52: подстановка по маппингу объектов ОСНОВНОГО шаблона (блок 31/34 юнита
        /// мастера, кроме самого мастера). Строка маппинга ищется сначала по ключу активного
        /// data-шаблона (dataVarsTemplateKey), затем сквозным поиском по всем ключам (как
        /// F38-тексты; Direction «мастер», ключ — текущий data-шаблон). Найдена — константа
        /// 34 получает Info/T11Text = разрешённое значение (канал значения F36: имя
        /// константы — её значение), тег 31 при канале ИМЕНИ — TagNameFor(значение), начальное
        /// значение дополнительно пишется в &lt;IV&gt; (F49); только литерал — &lt;IV&gt;,
        /// Info без изменений. Возвращает новое имя блока или null (имя без изменений);
        /// значение разрешается по ColumnValues первой точки привязки пакета (F38-семантика).
        /// Входы мастера при экспорте перебивают маппинг плановыми значениями (F35, см. Write).</summary>
        private static string? ApplyMainObjectMapping(XElement clone, MbPacketPlan p,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars,
            string dataVarsTemplateKey, List<string> warnings, HashSet<string> warned)
        {
            if (dataVars == null || dataVars.Count == 0) return null;
            string gt = clone.Attribute("GROBJTYPE")?.Value ?? "";
            // F73: маппинг применяется к любому не-мастерскому объекту (раньше только 31/34)
            string objName = (clone.Attribute("Info")?.Value ?? "").Trim();
            if (objName.Length == 0) return null;

            (string IoColumn, string Literal, string BitMode, string BitNo) row = default;
            bool found = dataVarsTemplateKey.Length > 0 &&
                         dataVars.TryGetValue(dataVarsTemplateKey, out var byKey52) &&
                         byKey52.TryGetValue(objName, out row);
            if (!found)
                foreach (var kv in dataVars)
                    if (kv.Value.TryGetValue(objName, out row)) { found = true; break; }
            if (!found)
            {
                if ((gt == "31" || gt == "34") && warned.Add(objName)) // предупреждение — теги/константы
                    warnings.Add($"F52: объект основного шаблона «{objName}» — в маппинге " +
                        "«Объекты data-шаблонов» нет строки объекта — подстановка не выполнена " +
                        "(задайте колонку/шаблон или начальное значение и «Сохранить маппинг объектов»)");
                return null;
            }

            var colVals = p.Bindings != null && p.Bindings.Count > 0
                ? ModbusBlockPlannerService.PlanColumns(p.Bindings[0], p, null, warnings, warned)
                : null;
            string dval = ScadaDataOutXmlService.ResolveDataVarValue(
                row.IoColumn, row.Literal, colVals, out string? unres, out bool fromName);
            if (unres != null && warned.Add(objName + "|unres"))
                warnings.Add($"F52: объект основного шаблона «{objName}» — колонка/шаблон " +
                    $"«{row.IoColumn}» не разрешился ({unres}) — значение не подставлено");
            if (dval.Length == 0) return null;

            if (gt == "34")
            {
                // F36: значение константы — её Info/T11Text (канал значения)
                clone.SetAttributeValue("Info", dval);
                clone.Element("Params")?.SetAttributeValue("T11Text", dval);
                return dval;
            }
            if (fromName)
            {
                // F36/F49: канал ИМЕНИ — TagNameFor(значение); начальное значение → <IV>
                ScadaDataOutXmlService.SetIvValue(clone, (row.Literal ?? "").Trim());
                // F69: автозамена спецсимволов в марке — предупреждение «ИМЯ:»
                string nm52 = ScadaDataOutXmlService.TagNameFor(dval, out bool ren52);
                if (ren52)
                    warnings.Add($"ИМЯ: объект «{dval}» → «{nm52}» " +
                        "(спецсимволы заменены на «_»)");
                return nm52;
            }
            // F36: только литерал — канал ЗНАЧЕНИЯ (<IV>), Info без изменений
            ScadaDataOutXmlService.SetIvValue(clone, dval);
            return null;
        }
        /// <summary>F101: строка перечня «Объекты мастер-шаблона» по шаблонному имени объекта
        /// (masterObjVars — плоская карта «имя объекта → строка перечня»).</summary>
        private static (string NameSuffix, string IoColumn, string Literal)? FindMasterObjRow(
            IReadOnlyDictionary<string, (string NameSuffix, string IoColumn, string Literal)>? vars,
            string objName)
        {
            if (vars == null || objName.Length == 0) return null;
            return vars.TryGetValue(objName, out var row) ? row : null;
        }
        /// <summary>F101: общий маппинг объекта клона с учётом перечня «Объекты мастер-шаблона»:
        /// строка перечня (по шаблонному имени объекта) имеет приоритет над маппингом объектов
        /// data-шаблонов (F52). «Окончание» строки задаёт окончание имени — итог = авто-имя
        /// мастера пакета + окончание (пусто/нет строки — окончание из шаблона); для объектов
        /// с токеном мастера (ссылки вида X.Busy) канал имени F52 не применяется — имя
        /// детерминировано. name101 — явное имя (null — без изменений); возврат — результат
        /// F52-маппинга (для keepTplName).</summary>
        private static string? ApplyMasterObjMapping101(XElement clone, MbPacketPlan p,
            string objName, (string NameSuffix, string IoColumn, string Literal)? row101,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars,
            string dataVarsTemplateKey, string mainToken, string reserveToken, string? reserveName,
            List<string> warnings, HashSet<string> warned, out string? name101)
        {
            name101 = null;
            if (row101 != null)
            {
                string suff = (row101.Value.NameSuffix ?? "").Trim();
                if (suff.Length > 0 && (clone.Attribute("GROBJTYPE")?.Value ?? "") != "34")
                {
                    bool resObj = reserveToken.Length > 0 &&
                        objName.IndexOf(reserveToken, StringComparison.OrdinalIgnoreCase) >= 0;
                    string baseName = (resObj ? reserveName : p.MasterName) ?? "";
                    if (baseName.Length > 0)
                    {
                        // F109: члену (T11Text вида «.Busy») — окончание меняется и в
                        // T11Text: SCADA формирует тег UPPER(card.Info)+T11Text, иначе
                        // после «Окончания» импорт даёт удвоение (_X.MYBUSY.Busy)
                        var t11a = clone.Element("Params")?.Attribute("T11Text");
                        if (t11a != null && t11a.Value.StartsWith(".", StringComparison.Ordinal))
                        {
                            string ending = suff.StartsWith(".", StringComparison.Ordinal)
                                ? suff : "." + suff;
                            t11a.Value = ending;
                            name101 = baseName + ending;
                        }
                        else
                            name101 = baseName + suff;
                    }
                    else if (warned.Add("f101res|" + objName))
                        warnings.Add($"ИМЯ: объект «{objName}» (пакет {p.MasterName}) — резервный " +
                            "токен не заменён: у пакета нет reserve-блока " +
                            $"(окончание «{suff}» из маппинга не применено)");
                }
                string? valName = ApplyMasterObjValue(clone, p, row101.Value, warnings, warned, objName);
                if (valName != null) name101 = valName;
                return null;
            }
            string? mapped = ApplyMainObjectMapping(clone, p, dataVars,
                dataVarsTemplateKey, warnings, warned);
            if (mapped != null && ContainsMasterToken(objName, mainToken, reserveToken))
            {
                if (warned.Add("f101lock|" + objName))
                    warnings.Add($"F101: объект «{objName}» — имя задаётся перечнем «Объекты " +
                        "мастер-шаблона»: переименование строкой объектов data-шаблонов не применено");
                return null;
            }
            return mapped;
        }
        /// <summary>F101: объекты мастер-шаблона для перечня «Объекты мастер-шаблона»: блоки
        /// GROBJTYPE 31/34 всех POU шаблона, кроме блоков мастера и блоков-источников
        /// (.DataOut[/.DataIn[). DefaultEnding — окончание имени по умолчанию: хвост после
        /// токена мастера («.Busy», «_LINK»); пусто — токена в имени нет.</summary>
        public List<MasterTemplateObject> ParseMasterTemplateObjects(string? body)
        {
            var list = new List<MasterTemplateObject>();
            if (string.IsNullOrWhiteSpace(body)) return list;
            XDocument doc;
            try { doc = XDocument.Parse(body!); }
            catch (Exception) { return list; }
            var masters = new HashSet<int>();
            foreach (var m in FindMasterElements(doc))
                if (int.TryParse((string?)m.Attribute("T11ID"), out int mt)) masters.Add(mt);
            var info = Parse(body!);
            string mainTok = (info.MasterNameBase ?? "").Trim();
            string resTok = (info.ReserveTokenBase ?? "").Trim();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pou in doc.Root?.Element("POUS")?.Elements("OnePOU") ??
                             Enumerable.Empty<XElement>())
            foreach (var b in pou.Element("ISAGraf")?.Element("Blocks")?.Elements("Block") ??
                             Enumerable.Empty<XElement>())
            {
                string gt = (string?)b.Attribute("GROBJTYPE") ?? "";
                if (gt != "31" && gt != "34") continue;
                if (int.TryParse((string?)b.Attribute("T11ID"), out int t) && masters.Contains(t))
                    continue;
                string name = ((string?)b.Attribute("Info") ?? "").Trim();
                if (name.Length == 0) continue;
                if (name.IndexOf(".DataOut[", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf(".DataIn[", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!seen.Add(name)) continue;
                string end = "";
                int pos = resTok.Length > 0
                    ? name.IndexOf(resTok, StringComparison.OrdinalIgnoreCase) : -1;
                if (pos >= 0) end = name.Substring(pos + resTok.Length);
                else
                {
                    pos = mainTok.Length > 0
                        ? name.IndexOf(mainTok, StringComparison.OrdinalIgnoreCase) : -1;
                    if (pos >= 0) end = name.Substring(pos + mainTok.Length);
                }
                list.Add(new MasterTemplateObject
                {
                    Name = name,
                    GrobjType = int.Parse(gt),
                    DefaultEnding = end
                });
            }
            return list;
        }
        /// <summary>F101: канал значения строки перечня объектов мастер-шаблона: «Колонка/шаблон»
        /// (приоритет, рендер по колонкам первой точки привязки) либо «Начальное значение» →
        /// значение объекта: константа 34 — Info/T11Text (канал значения F36), тег 31 — <IV>.
        /// озвращает новое имя (константа) или null; пустое значение — без изменений.</summary>
        private static string? ApplyMasterObjValue(XElement clone, MbPacketPlan p,
            (string NameSuffix, string IoColumn, string Literal) row,
            List<string> warnings, HashSet<string> warned, string objName)
        {
            var colVals = p.Bindings != null && p.Bindings.Count > 0
                ? ModbusBlockPlannerService.PlanColumns(p.Bindings[0], p, null, warnings, warned)
                : null;
            string dval = ScadaDataOutXmlService.ResolveDataVarValue(
                row.IoColumn, row.Literal, colVals, out string? unres, out _);
            if (unres != null && warned.Add(objName + "|f101unres"))
                warnings.Add($"F101: объект мастер-шаблона «{objName}» — колонка/шаблон " +
                    $"«{row.IoColumn}» не разрешился ({unres}) — значение не подставлено");
            if (dval.Length == 0) return null;
            if ((clone.Attribute("GROBJTYPE")?.Value ?? "") == "34")
            {
                clone.SetAttributeValue("Info", dval);
                clone.Element("Params")?.SetAttributeValue("T11Text", dval);
                return dval;
            }
            ScadaDataOutXmlService.SetIvValue(clone, dval);
            return null;
        }

        /// <summary>F38/F44: заменить значение строки [TEXT] в &lt;PARAMS&gt; примитива на
        /// text (общий хелпер пакетного файла F38 и файла привязок F44); m — regex-match
        /// строки [TEXT] по pars.Value.</summary>
        public static void ApplyTextValue(XElement pars, Match m, string text)
        {
            string txt = pars.Value ?? "";
            pars.Value = txt.Substring(0, m.Groups[1].Index) + text +
                         txt.Substring(m.Groups[1].Index + m.Groups[1].Length);
        }

        /// <summary>F38/F44: строка текстового объекта в словаре маппинга шаблона — Var
        /// «ident(Text)» (маркер объекта из грида), fallback «ident» (без суффикса).</summary>
        public static bool FindTextRow(
            IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)> vars,
            string ident, out (string IoColumn, string Literal, string BitMode, string BitNo) row)
        {
            if (vars.TryGetValue(ident + "(Text)", out row)) return true;
            if (vars.TryGetValue(ident, out row)) return true;
            row = default;
            return false;
        }

        /// <summary>F137: публичная склейка двух результатов генерации (мастер-блок + data-цепочки
        /// одним документом для предпросмотра «что будет в проекте SCADA»): T11 второго
        /// сдвигаются выше максимума первого, конфликтующие cardId получают новые rec
        /// ISACARDSINFO, NAME/Info блоков дедуплицируются, ISAOBJSINFO объединяется.
        /// Пустой BindingsXml заменяется пустым каркасом &lt;BufScada/&gt; — иначе
        /// MergeSplitResults не сможет его разобрать (у data-стороны привязок нет).</summary>
        public GeneratedXml Merge(GeneratedXml first, GeneratedXml second)
        {
            if (first == null) throw new ArgumentNullException(nameof(first));
            if (second == null || string.IsNullOrWhiteSpace(second.PousXml)) return first;
            if (string.IsNullOrWhiteSpace(first.PousXml)) return second;
            if (string.IsNullOrWhiteSpace(first.BindingsXml))
                first.BindingsXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScada></BufScada>";
            if (string.IsNullOrWhiteSpace(second.BindingsXml))
                second.BindingsXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><BufScada></BufScada>";
            // MergeSplitResults собирает НОВЫЙ результат (PousXml/BindingsXml/Warnings/MasterMeta) —
            // возвращаем именно его (иначе data-часть склейки потерялась бы)
            return MergeSplitResults(first, second);
        }

        /// <summary>F22: склеить результат второго прохода (RTU) в документ первого (TCP):
        /// сдвиг T11 RTU-части вверх, конфликтующие cardId → новые (rec ISACARDSINFO
        /// копируются), NAME POU и Info блоков дедуплицируются, ISAOBJSINFO объединяется
        /// без дублей, MasterMeta/Warnings сливаются.</summary>
        private GeneratedXml MergeSplitResults(GeneratedXml g1, GeneratedXml g2)
        {
            g1.ClusterCount += g2.ClusterCount;
            var root1 = XDocument.Parse(g1.PousXml).Root!;
            var root2 = XDocument.Parse(g2.PousXml).Root!;

            // —— занятые T11/cardId первого результата ——
            var usedT11 = new HashSet<int>();
            var usedCard = new HashSet<int>();
            foreach (var b in root1.Descendants("Block"))
            {
                if (int.TryParse((string?)b.Attribute("T11ID"), out int t)) usedT11.Add(t);
                if (int.TryParse((string?)b.Element("Params")?.Attribute("cardId"), out int c) && c > 0)
                    usedCard.Add(c);
            }
            int maxT11 = usedT11.Count > 0 ? usedT11.Max() : 0;
            // F143: максимум cardId второго документа — по Block/Params и rec (MaxCardId),
            // иначе новая нумерация могла «сесть» на уже занятый id внутри второго документа
            int nextCard = Math.Max(usedCard.Count > 0 ? usedCard.Max() : 0,
                MaxCardId(g2.PousXml, g2.BindingsXml)) + 10;

            // —— сдвиг T11 части второго документа вверх (общие блоки шаблона — шаблонные T11) ——
            int minT11 = int.MaxValue;
            foreach (var b in root2.Descendants("Block"))
                if (int.TryParse((string?)b.Attribute("T11ID"), out int t)) minT11 = Math.Min(minT11, t);
            int offset = minT11 != int.MaxValue && minT11 <= maxT11 ? maxT11 + 1 - minT11 : 0;
            if (offset > 0)
            {
                foreach (var b in root2.Descendants("Block"))
                    if (int.TryParse((string?)b.Attribute("T11ID"), out int t))
                        b.SetAttributeValue("T11ID", t + offset);
                foreach (var l in root2.Descendants("Link"))
                {
                    foreach (var (el, attr) in new (string, string)[] { ("FirstPoint", "FP"), ("LastPoint", "LP") })
                    {
                        var a = l.Element(el)?.Attribute(attr);
                        if (a == null) continue;
                        var parts = a.Value.Split('|');
                        if (parts.Length > 0 && int.TryParse(parts[0], out int t))
                        {
                            parts[0] = (t + offset).ToString();
                            a.Value = string.Join("|", parts);
                        }
                    }
                }
                foreach (var pr in root2.Descendants("OnePrim"))
                    if (int.TryParse((string?)pr.Attribute("SourceT11ID"), out int t))
                        pr.SetAttributeValue("SourceT11ID", t + offset);
            }

            // —— дедуп Info блоков (общие блоки шаблонов могут совпадать по имени); F76:
            // простые блоки (не теги 31 без карточки) — Info 1:1 из шаблона, без суффиксов ——
            var usedInfo = new HashSet<string>(
                root1.Descendants("Block").Where(b => !IsSimpleBlockEl(b))
                    .Select(b => (string?)b.Attribute("Info") ?? ""),
                StringComparer.OrdinalIgnoreCase);
            foreach (var b in root2.Descendants("Block"))
            {
                if (IsSimpleBlockEl(b)) continue; // F76: простые блоки не дедуплицируются
                string info = (string?)b.Attribute("Info") ?? "";
                if (info.Length == 0 || usedInfo.Add(info)) continue;
                string uniq = info;
                int k = 2;
                while (!usedInfo.Add(uniq)) uniq = $"{info}_{k++}";
                b.SetAttributeValue("Info", uniq);
            }

            // —— cardId: конфликт → новый (rec из шаблона второго копируется с новым ID);
            // F109: блоки, делившие cardId во втором документе (мастер + члены
            // .Busy/.Error), получают ОДИН новый id через словарь — иначе склейка
            // разрывает общую карточку и копирует rec повторно ——
            var cards1 = root1.Element("ISACARDSINFO");
            var cards2 = root2.Element("ISACARDSINFO");
            var cardRemap2 = new Dictionary<int, int>();
            foreach (var b in root2.Descendants("Block"))
            {
                var bp = b.Element("Params");
                if (bp == null || !int.TryParse((string?)bp.Attribute("cardId"), out int cid) || cid <= 0)
                    continue;
                if (!cardRemap2.TryGetValue(cid, out int id))
                {
                    id = cid;
                    if (usedCard.Contains(cid))
                    {
                        id = nextCard;
                        nextCard += 10;
                    }
                    cardRemap2[cid] = id;
                    usedCard.Add(id);
                    if (cards1 != null && cards2 != null &&
                        !cards1.Elements("rec").Any(r => ((string?)r.Attribute("ID")) == id.ToString()))
                    {
                        var rec = cards2.Elements("rec")
                            .FirstOrDefault(r => ((string?)r.Attribute("ID")) == cid.ToString());
                        if (rec != null)
                        {
                            var rc = new XElement(rec);
                            rc.SetAttributeValue("ID", id);
                            cards1.Add(rc);
                        }
                    }
                }
                if (id != cid)
                    bp.SetAttributeValue("cardId", id);
            }

            MergeSplitTail(root1, root2, g1, g2, out string pousXml, out string bindingsXml);

            var merged = new GeneratedXml
            {
                PousXml = pousXml,
                BindingsXml = bindingsXml,
                ClusterCount = g1.ClusterCount // F132: число кластеров не теряется при склейке групп
            };
            foreach (var kv in g1.MasterMeta) merged.MasterMeta[kv.Key] = kv.Value;
            // F143: карточки второго документа могли быть перенумерованы (cardRemap2) —
            // метаданные мастеров обязаны идти за документом, иначе .DataIn/.DataOut
            // получат cardId чужого объекта (AIR32 вместо AOR32/DOR)
            foreach (var kv in g2.MasterMeta)
                merged.MasterMeta[kv.Key] =
                    cardRemap2.TryGetValue(kv.Value.CardId, out int remapped2) &&
                    remapped2 != kv.Value.CardId
                        ? (remapped2, kv.Value.Iv)
                        : kv.Value;
            foreach (var w in g1.Warnings) merged.Warnings.Add(w);
            foreach (var w in g2.Warnings) merged.Warnings.Add(w);
            // F143: страховка — метаданные мастеров сверяются с фактическими блоками
            // склеенного PousXml (расхождение исправляется по документу + предупреждение)
            SyncMasterMetaWithPousXml(merged);
            return merged;
        }

        /// <summary>F143: привести <see cref="GeneratedXml.MasterMeta"/> к карточкам склеенного
        /// PousXml. Источник истины — блок самого мастера (Info строго равен ключу метаданных),
        /// члены цепочки (.DataIn[…], .DataOut[…], .Busy/.Error) не учитываются — иначе
        /// испорченная привязка «легализовала» бы себя. Нужно потому, что MergeSplitResults
        /// перенумеровывает cardId второго документа, а метаданные мастеров остаются старыми.</summary>
        private static void SyncMasterMetaWithPousXml(GeneratedXml gen)
        {
            if (gen.MasterMeta.Count == 0 || string.IsNullOrWhiteSpace(gen.PousXml)) return;
            XElement? root;
            try { root = XDocument.Parse(gen.PousXml).Root; }
            catch (System.Xml.XmlException) { return; }
            if (root == null) return;
            var byInfo = new Dictionary<string, (int CardId, string Iv)>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in root.Descendants("Block"))
            {
                string info = ((string?)b.Attribute("Info") ?? "").Trim();
                if (info.Length == 0 || !gen.MasterMeta.ContainsKey(info) || byInfo.ContainsKey(info))
                    continue;
                var pr = b.Element("Params");
                if (pr == null || !int.TryParse((string?)pr.Attribute("cardId"), out int cid) || cid <= 0)
                    continue;
                byInfo[info] = (cid, pr.Element("IV")?.Value ?? "");
            }
            foreach (var key in gen.MasterMeta.Keys.ToList())
            {
                if (!byInfo.TryGetValue(key, out var actual)) continue;
                var meta = gen.MasterMeta[key];
                if (meta.CardId == actual.CardId) continue;
                gen.MasterMeta[key] = (actual.CardId, actual.Iv);
                gen.Warnings.Add($"F143: карточка мастера «{key}»: метаданные ({meta.CardId}) " +
                    $"не совпадали с документом ({actual.CardId}) — исправлено по PousXml " +
                    "(иначе блоки .DataIn/.DataOut ссылались на чужую карточку)");
            }
        }

        /// <summary>F22: вторая половина склейки — NAME POU, перенос блоков/связей/примитивов,
        /// ISAOBJSINFO без дублей, сборка итоговых PousXml/BindingsXml.</summary>
        private static void MergeSplitTail(XElement root1, XElement root2,
            GeneratedXml g1, GeneratedXml g2, out string pousXml, out string bindingsXml)
        {
            // —— NAME POU второго: дубль имени первого → суффикс _2/_3 ——
            var pou1 = root1.Element("POUS")?.Element("OnePOU");
            var pou2 = root2.Element("POUS")?.Element("OnePOU");
            if (pou1 != null && pou2 != null)
            {
                string n1 = (string?)pou1.Attribute("NAME") ?? "";
                string n2 = (string?)pou2.Attribute("NAME") ?? "";
                if (n2.Length > 0 && string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase))
                {
                    var usedPou = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { n1 };
                    string uniq = n2;
                    int k = 2;
                    while (!usedPou.Add(uniq)) uniq = $"{n2}_{k++}";
                    pou2.SetAttributeValue("NAME", uniq);
                }

                // —— перенос блоков/связей/примитивов второго в первый ——
                var ig1 = pou1.Element("ISAGraf");
                var ig2 = pou2.Element("ISAGraf");
                if (ig1 != null && ig2 != null)
                {
                    ig1.Element("Blocks")?.Add(ig2.Element("Blocks")?.Elements()
                        ?? Enumerable.Empty<XElement>());
                    ig1.Element("Gotos")?.Add(ig2.Element("Gotos")?.Elements()
                        ?? Enumerable.Empty<XElement>());
                    ig1.Element("Links")?.Add(ig2.Element("Links")?.Elements()
                        ?? Enumerable.Empty<XElement>());
                }
                pou1.Element("GrObj")?.Add(pou2.Element("GrObj")?.Elements()
                    ?? Enumerable.Empty<XElement>());

                // F50: холст объединённого POU — не уже холста каждого из документов:
                // кластер группы 2 начинается ниже кластера группы 1 (posBase), поэтому
                // его HEIGHT должен покрывать смещённое содержимое
                var pp1 = pou1.Element("PARAMS");
                var pp2 = pou2.Element("PARAMS");
                if (pp1 != null && pp2 != null)
                {
                    if (int.TryParse((string?)pp2.Attribute("WIDTH"), out int w2) &&
                        int.TryParse((string?)pp1.Attribute("WIDTH"), out int w1) && w2 > w1)
                        pp1.SetAttributeValue("WIDTH", w2);
                    if (int.TryParse((string?)pp2.Attribute("HEIGHT"), out int h2) &&
                        int.TryParse((string?)pp1.Attribute("HEIGHT"), out int h1) && h2 > h1)
                        pp1.SetAttributeValue("HEIGHT", h2);
                    // F64: печатный холст склеенного POU следует рабочему
                    pp1.SetAttributeValue("PRINTWIDTH",
                        int.TryParse((string?)pp1.Attribute("WIDTH"), out int pw) ? pw : 0);
                    pp1.SetAttributeValue("PRINTHEIGHT",
                        int.TryParse((string?)pp1.Attribute("HEIGHT"), out int ph) ? ph : 0);
                }
            }

            // —— ISAOBJSINFO: добавить rec, которых нет в первом (сравнение по тексту rec) ——
            var objs1 = root1.Element("ISAOBJSINFO");
            var objs2 = root2.Element("ISAOBJSINFO");
            if (objs1 != null && objs2 != null)
            {
                var have = objs1.Elements("rec").Select(r => r.ToString())
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var rec in objs2.Elements("rec"))
                    if (have.Add(rec.ToString()))
                        objs1.Add(new XElement(rec));
            }

            pousXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                new XDocument(new XDeclaration("1.0", "UTF-8", null), root1)
                    .ToString(SaveOptions.DisableFormatting);

            // —— файл привязок: блоки/карточки второго — в первый ——
            bindingsXml = g1.BindingsXml;
            var bRoot1 = XDocument.Parse(g1.BindingsXml).Root;
            var bRoot2 = XDocument.Parse(g2.BindingsXml).Root;
            if (bRoot1 == null || bRoot2 == null) return;
            bRoot1.Element("ISAGraf")?.Element("Blocks")?.Add(
                bRoot2.Element("ISAGraf")?.Element("Blocks")?.Elements()
                    ?? Enumerable.Empty<XElement>());
            var bc1 = bRoot1.Element("ISACARDSINFO");
            var bc2 = bRoot2.Element("ISACARDSINFO");
            if (bc1 != null && bc2 != null)
                foreach (var rec in bc2.Elements("rec"))
                {
                    string id = (string?)rec.Attribute("ID") ?? "";
                    if (!bc1.Elements("rec").Any(r => ((string?)r.Attribute("ID")) == id))
                        bc1.Add(new XElement(rec));
                }
            bindingsXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                new XDocument(new XDeclaration("1.0", "UTF-8", null), bRoot1)
                    .ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>F23: имена входов мастера из связей шаблона (LastPoint LP «…|True|Имя|rect»)
        /// в порядке появления — список «переменных» для маппинга SCADA_TEMPLATE_VARS.</summary>
        public List<string> ParseInputVariables(string? templateXml)
        {
            var list = new List<string>();
            try
            {
                var root = XDocument.Parse(templateXml ?? "").Root;
                var links = root?.Element("POUS")?.Element("OnePOU")?
                    .Element("ISAGraf")?.Element("Links");
                foreach (var l in links?.Elements("Link") ?? Enumerable.Empty<XElement>())
                {
                    string port = PortOf(l.Element("LastPoint")?.Attribute("LP")?.Value);
                    if (port.Length > 0 && !list.Contains(port, StringComparer.OrdinalIgnoreCase))
                        list.Add(port);
                }
            }
            catch (System.Xml.XmlException) { /* невалидный шаблон — пустой список */ }
            return list;
        }

        // ================== Утилиты генерации ==================

        /// <summary>F13: имя входа из LastPoint LP («…|True|SlaveId|rect»).</summary>
        private static string PortOf(string? lp)
        {
            var parts = (lp ?? "").Split('|');
            return parts.Length > 2 ? parts[2] : "";
        }

        /// <summary>F13: подставить значение входа в клон источника: константе (34) — Info+T11Text,
        /// тегу (31) — содержимое IV.</summary>
        private static void ApplyInputValue(XElement blockClone, string value)
        {
            if (blockClone.Attribute("GROBJTYPE")?.Value == "34")
            {
                blockClone.SetAttributeValue("Info", value);
                blockClone.Element("Params")?.SetAttributeValue("T11Text", value);
            }
            else
            {
                var iv = blockClone.Element("Params")?.Element("IV");
                if (iv != null) iv.Value = value;
                else blockClone.Element("Params")?.Add(new XElement("IV", value));
            }
        }

        /// <summary>F13: сдвинуть точки соединения связи PL на (dx,dy).</summary>
        private static void ShiftPointList(XElement linkClone, int dx, int dy)
        {
            var a = linkClone.Element("PointList")?.Attribute("PL");
            if (a == null) return;
            a.Value = Regex.Replace(a.Value, @"\((\d+),(\d+)\)",
                m => $"({int.Parse(m.Groups[1].Value) + dx},{int.Parse(m.Groups[2].Value) + dy})");
        }

        /// <summary>F13: перенумеровать T11ID в FirstPoint/LastPoint связи по карте клонов.</summary>
        private static void RemapEndPoint(XElement linkClone, string elName, string attrName,
            Dictionary<int, int> map)
        {
            var a = linkClone.Element(elName)?.Attribute(attrName);
            if (a == null) return;
            var parts = a.Value.Split('|');
            if (parts.Length > 0 && int.TryParse(parts[0], out int t) && map.TryGetValue(t, out int nt))
            {
                parts[0] = nt.ToString();
                a.Value = string.Join("|", parts);
            }
        }

        /// <summary>F13: следующий уникальный cardId клона (шаг 10).</summary>
        private static int NextCardId(ref int next)
        {
            int id = next;
            next += 10;
            return id;
        }

        /// <summary>F109: база имени блока — Info без члена T11Text («.Busy»).
        /// SCADA формирует тег UPPER(card.Info) + T11Text, поэтому rec карточки
        /// должен нести только базу, иначе окончание удваивается
        /// (_MB_..._MAIN_3.BUSY.Busy). Членом считается суффикс, начинающийся
        /// с «.»; без него (константы, _LINK, пустой T11Text) — имя без изменений.</summary>
        public static string CardBaseName(string name, string t11Text)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (string.IsNullOrEmpty(t11Text) || t11Text[0] != '.') return name;
            if (name.Length > t11Text.Length &&
                name.EndsWith(t11Text, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - t11Text.Length);
            return name;
        }

        /// <summary>F13: имя инстанса клона (TON_8 + k=2 → TON_9; нет цифр — «_k»).</summary>
        private static string ShiftInstanceName(string info, int k)
        {
            if (k == 1) return info;
            var m = Regex.Match(info, @"^(.*?)(\d+)$");
            if (m.Success && long.TryParse(m.Groups[2].Value, out long d))
                return m.Groups[1].Value + (d + k - 1);
            return info + "_" + k;
        }

        /// <summary>F13: найти файл шаблона по умолчанию: каталог exe → вверх по каталогам (Work\).
        /// null — файл не найден (F18: встроенных копий примеров в приложении больше нет —
        /// шаблон задаётся явно: файл или вставленный код).</summary>
        public static string? ResolveDefaultTemplatePath()
        {
            string direct = Path.Combine(AppContext.BaseDirectory, DefaultTemplateName);
            if (File.Exists(direct)) return direct;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                string p = Path.Combine(dir.FullName, "Work", DefaultTemplateName);
                if (File.Exists(p)) return p;
            }
            return null;
        }
    }
}

