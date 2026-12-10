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
    /// F13.1/F18: генератор XML привязок «out → tagname» из отдельного шаблона (не путать с шаблоном
    /// блоков MB_TCP_MASTER). Шаблон — BufScadaPOUS, где каждый OnePOU = эталонная цепочка
    /// одного типа сигнала; тип эталона — в Disc OnePOU (BOOL/INT/DINT/REAL, регистронезависимо;
    /// пустой Disc — NAME). F18: в наборах «шаблон на один тип сигнала» (Disc пуст, напр.
    /// Data_Out_шаблоны_32-Bit Floating_V2) единственный эталон — fallback для любых типов.
    /// Внутри эталона: блок(и)-источник(и) (GROBJTYPE 31, T11Text «.DataOut[k]») и блок-приёмник
    /// (31, Info без «.DataOut[», конечный узел — тег, марка или член «.Xin»). На каждую пару
    /// (пакет, привязка) клонирует цепочку эталона: F18 — источники подставляются БАЙТОВЫМИ
    /// индексами «{Block}.DataOut[{byteBase+j}]» (DataOut мастера — массив байт MB_USINT_0_249;
    /// byteBase = Offset*2 для FC03/04, Offset/8 для FC01/02; число байт задаёт сам эталон —
    /// float V2 = 4 источника), cardId/IV от мастера пакета; приёмник — тег из IO_LIST
    /// (тире/пробелы → «_», ведущий «_» = марка) с новой карточкой ISACARDSINFO.</summary>
    public sealed class ScadaDataOutXmlService
    {
        /// <summary>Имя файла шаблона по умолчанию (поиск: каталог exe → вверх в Work\).</summary>
        public const string DefaultTemplateName = "Data_Out_пример.xml";

        /// <summary>F13.1: результат разбора шаблона привязок (валидность + эталоны + статус).</summary>
        public sealed class DataOutTemplateInfo
        {
            /// <summary>true — шаблон пригоден (хотя бы один эталон).</summary>
            public bool Valid;

            /// <summary>Текст ошибки валидации (пуст, если Valid).</summary>
            public string Error = "";

            /// <summary>F129: предупреждения разбора — недопустимые символы заменены (0x08 → \b),
            /// кодировка файла и т.п. Показываются в статусе и журнале.</summary>
            public List<string> Warnings { get; } = new();

            /// <summary>Эталоны по типам (BOOL/INT/DINT/REAL, ключ — Disc/NAME OnePOU).</summary>
            public Dictionary<string, Exemplar> Exemplars { get; } =
                new(StringComparer.OrdinalIgnoreCase);

            /// <summary>Число эталонов в шаблоне.</summary>
            public int ExemplarCount => Exemplars.Count;

            /// <summary>Итоговый текст для статуса окна.</summary>
            public string Summary =>
                Valid
                    ? $"эталоны: {Exemplars.Count} ({string.Join(", ", Exemplars.Keys.OrderBy(k => k))})"
                    : Error;
        }

        /// <summary>F13.1: эталонная цепочка одного типа сигнала.</summary>
        public sealed class Exemplar
        {
            /// <summary>Ключ типа (Disc/NAME OnePOU).</summary>
            public string TypeKey = "";

            /// <summary>Блоки цепочки (XML как в шаблоне).</summary>
            public List<XElement> Blocks { get; } = new();

            /// <summary>Связи цепочки.</summary>
            public List<XElement> Links { get; } = new();

            /// <summary>F44: примитивы эталона (GrObj/OnePrim OnePOU) — текстовые подписи
            /// [TEXT], клонируются с каждой цепочкой в файл привязок (см. Write).</summary>
            public List<XElement> Prims { get; } = new();

            /// <summary>Блок-источник (Info с «.DataOut[k]»).</summary>
            public XElement SourceTpl = null!;

            /// <summary>Блок-приёмник (тег/член тега).</summary>
            public XElement TargetTpl = null!;

            /// <summary>true — XML-элемент является блоком-источником «.DataOut[…]».</summary>
            public static bool IsSourceBlock(XElement b) =>
                b.Attribute("GROBJTYPE")?.Value == "31" &&
                (b.Attribute("Info")?.Value ?? "").Contains(".DataOut[", StringComparison.OrdinalIgnoreCase);

            /// <summary>F30: true — блок-приёмник записи «.DataIn[…]» (datain-эталон:
            /// тег → Word_to_MB → Block.DataIn[j]).</summary>
            public static bool IsDataInBlock(XElement b) =>
                b.Attribute("GROBJTYPE")?.Value == "31" &&
                (b.Attribute("Info")?.Value ?? "").Contains(".DataIn[", StringComparison.OrdinalIgnoreCase);

            /// <summary>F30: true — write-эталон (цепочка записи: есть блоки «.DataIn[…]»;
            /// направление инвертировано — тег-источник подставляется вместо DataOut-выхода).</summary>
            public bool IsWrite => Blocks.Any(IsDataInBlock);

            /// <summary>F46: true — простой эталон «тег → тег» (MB_DI_TO_LOOP): в цепочке нет
            /// блоков .DataOut[/.DataIn[ — корень (SourceTpl, блок 31/34 без входящих связей)
            /// и приёмник (TargetTpl, тег 31 без исходящих) оба переменные-объекты маппинга
            /// (автоподстановки DataOut/тега привязки нет — подстановка ТОЛЬКО по строке
            /// «Объекты data-шаблонов»).</summary>
            public bool IsSimple => !IsWrite && !Blocks.Any(IsSourceBlock);

            /// <summary>Число блоков-источников цепочки = ширина сигнала в байтах
            /// (F18: float V2 = 4 источника; BOOL — 1 байт).
            /// F30: для write-эталона — число блоков «.DataIn[…]» (= ширина в байтах).
            /// F46: простой эталон «тег → тег» — 1 (один вход цепочки).</summary>
            public int SourceCount => IsWrite ? Blocks.Count(IsDataInBlock)
                : IsSimple ? 1
                : Blocks.Count(IsSourceBlock);
        }

        // ================== Разбор/валидация шаблона ==================

        /// <summary>F13.1: разобрать шаблон привязок: корень BufScadaPOUS, ≥1 OnePOU-эталон
        /// (Disc/NAME = тип), в каждом эталоне — блок-источник и блок-приёмник.</summary>
        public DataOutTemplateInfo Parse(string? templateXml)
        {
            var r = new DataOutTemplateInfo();
            if (string.IsNullOrWhiteSpace(templateXml)) { r.Error = "шаблон пуст"; return r; }
            // F129: разбор через XmlTextGuard — недопустимые символы (0x08 и др.) заменяются
            // текстовыми escape с предупреждением, а структурная ошибка возвращается текстом
            // (раньше исключение XDocument.Parse глоталось выше по стеку и объектов не находилось)
            XDocument? doc = LoadBody(templateXml!, r);
            if (doc == null) return r;
            if (doc.Root == null || doc.Root.Name != "BufScadaPOUS")
            { r.Error = "корень — не BufScadaPOUS"; return r; }

            var pous = doc.Root.Element("POUS")?.Elements("OnePOU").ToList() ?? new List<XElement>();
            if (pous.Count == 0) { r.Error = "в шаблоне нет POUS/OnePOU-эталонов"; return r; }

            foreach (var pou in pous)
            {
                // F18: Disc может присутствовать пустым (V2: Disc="") — тогда ключ = NAME
                string key = ((string?)pou.Attribute("Disc") ?? "").Trim();
                if (key.Length == 0) key = ((string?)pou.Attribute("NAME") ?? "").Trim();
                if (key.Length == 0) { r.Error = $"у эталона ID={pou.Attribute("ID")} нет Disc/NAME типа"; return r; }
                key = key.ToUpperInvariant();
                if (r.Exemplars.ContainsKey(key))
                { r.Error = $"два эталона одного типа «{key}» (Disc/NAME OnePOU)"; return r; }

                var graf = pou.Element("ISAGraf");
                var blocks = graf?.Element("Blocks")?.Elements("Block").ToList() ?? new List<XElement>();
                if (blocks.Count == 0) { r.Error = $"эталон «{key}»: нет блоков"; return r; }

                var sources = blocks.Where(Exemplar.IsSourceBlock).ToList();
                var dataIns = blocks.Where(Exemplar.IsDataInBlock).ToList();
                // F30: два вида эталонов — чтение (блок-источник «.DataOut[…]» → тег) и
                // запись (тег → блок-приёмник «.DataIn[…]»; в datain-шаблонах нет .DataOut[)
                bool writeEx = sources.Count == 0 && dataIns.Count > 0;
                // F46: простой эталон «тег → тег» (MB_DI_TO_LOOP): нет ни .DataOut[, ни
                // .DataIn[ — корень без входящих связей → приёмник без исходящих; оба блока
                // переменные-объекты маппинга (ParseTemplateObjects), автоподстановки нет
                bool simpleEx = sources.Count == 0 && dataIns.Count == 0;

                // связи эталона
                var links = graf?.Element("Links")?.Elements("Link").ToList() ?? new List<XElement>();
                var outgoing = new HashSet<int>(links.Select(l => T11Of(l.Element("FirstPoint")?.Attribute("FP")?.Value)));
                var incoming = new HashSet<int>(links.Select(l => T11Of(l.Element("LastPoint")?.Attribute("LP")?.Value)));

                XElement root;
                XElement target;
                if (writeEx)
                {
                    // F30: корень цепочки — тег-блок (31, без .DataIn[/.DataOut[, без входящих связей)
                    var roots = blocks.Where(b =>
                        b.Attribute("GROBJTYPE")?.Value == "31" &&
                        !Exemplar.IsDataInBlock(b) && !Exemplar.IsSourceBlock(b) &&
                        !incoming.Contains(T11Of(b.Attribute("T11ID")?.Value))).ToList();
                    if (roots.Count == 0)
                    { r.Error = $"эталон записи «{key}»: нет тега-источника (корня цепочки)"; return r; }
                    root = roots[0];
                    target = dataIns[0]; // приёмник «.DataIn[» — подставится байтовым индексом
                }
                else if (simpleEx)
                {
                    // F46: простой эталон «тег → тег» — корень блок 31/34 без входящих связей,
                    // приёмник — тег 31 без исходящих; одиночный блок (корень=приёмник) — ошибка
                    if (blocks.Count < 2)
                    { r.Error = $"эталон «{key}»: цепочка «тег → тег» — нужно минимум 2 блока (корень → приёмник)"; return r; }
                    var sroots = blocks.Where(b =>
                        (b.Attribute("GROBJTYPE")?.Value == "31" || b.Attribute("GROBJTYPE")?.Value == "34") &&
                        !incoming.Contains(T11Of(b.Attribute("T11ID")?.Value))).ToList();
                    var stargets = blocks.Where(b =>
                        b.Attribute("GROBJTYPE")?.Value == "31" &&
                        !outgoing.Contains(T11Of(b.Attribute("T11ID")?.Value))).ToList();
                    if (sroots.Count == 0)
                    { r.Error = $"эталон «{key}»: нет корня цепочки (блок 31/34 без входящих связей)"; return r; }
                    if (stargets.Count == 0)
                    { r.Error = $"эталон «{key}»: нет блока-приёмника (тег, конечный узел)"; return r; }
                    root = sroots[0];
                    // приёмник — первый конечный узел, отличный от корня; если связей нет
                    // вовсе, проверка компоненты ниже корректно даст ошибку
                    target = stargets.FirstOrDefault(t => !ReferenceEquals(t, root)) ?? stargets[0];
                }
                else
                {
                    // приёмник — конечный узел цепочки (31, Info без .DataOut[, без исходящих связей)
                    var targets = blocks.Where(b =>
                        b.Attribute("GROBJTYPE")?.Value == "31" &&
                        !Exemplar.IsSourceBlock(b) &&
                        !outgoing.Contains(T11Of(b.Attribute("T11ID")?.Value))).ToList();
                    if (targets.Count == 0)
                    { r.Error = $"эталон «{key}»: нет блока-приёмника (тег, конечный узел)"; return r; }
                    root = sources[0];
                    target = targets[0];
                }

                // цепочка эталона — компонента связности корня (все блоки/связи компоненты)
                var comp = ComponentOf(blocks, links, root);
                var ex = new Exemplar { TypeKey = key, SourceTpl = root, TargetTpl = target };
                ex.Blocks.AddRange(comp.Blocks);
                ex.Links.AddRange(comp.Links);
                // F44: примитивы эталона (текстовые подписи [TEXT]) — для клонирования
                // с каждой цепочкой и поиска объектов-текстов (ParseTextObjects)
                ex.Prims.AddRange(pou.Element("GrObj")?.Elements("OnePrim") ??
                                  Enumerable.Empty<XElement>());
                if (!ex.Blocks.Contains(ex.TargetTpl))
                { r.Error = $"эталон «{key}»: приёмник не в цепочке источника"; return r; }
                r.Exemplars[key] = ex;
            }
            r.Valid = r.Exemplars.Count > 0;
            if (!r.Valid) r.Error = "в шаблоне нет ни одного эталона";
            return r;
        }

        /// <summary>F129: разобрать тело шаблона с диагностикой: недопустимые символы XML
        /// заменяются escape (примечание — в Warnings), структурная ошибка — в Error.
        /// null — тело не разобрано.</summary>
        private static XDocument? LoadBody(string? body, DataOutTemplateInfo? info)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            bool ok = XmlTextGuard.TryParse(body, out var doc, out var report);
            if (info != null)
            {
                info.Warnings.AddRange(report.Notes);
                if (report.HasIssues) info.Warnings.Add(report.IssueSummary);
                if (!ok) info.Error = report.Error.Length > 0
                    ? "XML не разбирается: " + report.Error
                    : report.IssueSummary;
            }
            return ok ? doc : null;
        }

        /// <summary>F33 (этап 6): авто-размер переменной data-шаблона по числу источников
        /// первого эталона: 4 → 32bit (4 байта), 2 → 16bit, 8 → 64bit, 1 → bit (bool-like
        /// ключ Disc/NAME: BOOL/COIL/DI/DO/DISCRETE/BIT) либо 8bit; иначе "" — не определить.
        /// Sources — число источников эталона (слотов DataOut/DataIn).</summary>
        public (int Sources, string Size) DetectTemplateSize(string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return (0, "");
            DataOutTemplateInfo inf;
            try { inf = Parse(body); }
            catch (Exception) { return (0, ""); }
            if (!inf.Valid || inf.Exemplars.Count == 0) return (0, "");
            var ex = inf.Exemplars.Values.First();
            int n = ex.SourceCount;
            string size = n switch
            {
                4 => "32bit", 2 => "16bit", 8 => "64bit",
                1 => IsBoolLikeKey(ex.TypeKey) ? "bit" : "8bit",
                _ => ""
            };
            return (n, size);
        }

        /// <summary>F33: bool-like ключ эталона (дискретные шаблоны: каждый DataOut — бит).</summary>
        private static bool IsBoolLikeKey(string key) =>
            key.IndexOf("BOOL", StringComparison.OrdinalIgnoreCase) >= 0 ||
            key.IndexOf("COIL", StringComparison.OrdinalIgnoreCase) >= 0 ||
            key.IndexOf("DISCRETE", StringComparison.OrdinalIgnoreCase) >= 0 ||
            key.IndexOf("BIT", StringComparison.OrdinalIgnoreCase) >= 0 ||
            key.StartsWith("DI", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("DO", StringComparison.OrdinalIgnoreCase);

        // ===== F33 (этап 7): объекты data-шаблонов (переменные) =====

        /// <summary>F33 (этап 7): объект data-шаблона — блок-переменная эталона: константа
        /// (GROBJTYPE 34) или тег (31) вне цепочки DataOut/DataIn и без имени приёмника.</summary>
        public sealed class TemplateObject
        {
            /// <summary>Ключ эталона (Disc/NAME OnePOU).</summary>
            public string ExemplarKey { get; set; } = "";

            /// <summary>Имя переменной (Info блока).</summary>
            public string Name { get; set; } = "";

            /// <summary>GROBJTYPE блока: 34 — константа, 31 — тег.</summary>
            public int GrobjType { get; set; }

            /// <summary>Значение по умолчанию (для константы 34 — Info/T11Text шаблона).</summary>
            public string DefaultValue { get; set; } = "";
        }

        /// <summary>F33 (этап 7): перечислить объекты-переменные data-шаблона: блоки
        /// GROBJTYPE 31/34, НЕ источники (.DataOut[/.DataIn[); функции-блоки (36/37 и др.)
        /// не включаются. F34: блок-приёмник (TargetTpl, напр. DCSTAG) включается — его
        /// Info можно переопределить маппингом объектов; при пустом теге привязки
        /// сохраняется Info шаблона (не пустая строка). F46: корень-тег write-эталона
        /// (SLAVE_SWAP_BYTES в MB_AO_WORD16) и корень простого эталона «тег → тег»
        /// (DCSTAG_IN в MB_DI_TO_LOOP) тоже включаются — раньше исключались как SourceTpl
        /// и не были видны в гриде «Объекты data-шаблонов»; у read-эталонов SourceTpl —
        /// блок .DataOut[…], он и так отсекается проверкой IsSourceBlock.</summary>
        public List<TemplateObject> ParseTemplateObjects(string? body) =>
            ParseTemplateObjects(body, out _);

        /// <summary>F129: перечислить объекты-переменные шаблона ПРЯМЫМ обходом блоков
        /// (GROBJTYPE 31/34, кроме «.DataOut[»/«.DataIn[»), без проверки «одна цепочка на
        /// эталон». Экспорт POU из SCADA (например 242134234234.xml, Disc=1000-Z-9000)
        /// содержит несколько независимых цепочек в одном OnePOU: Parse считал такой шаблон
        /// невалидным («приёмник не в цепочке источника») и объектов не возвращал, хотя
        /// «Заполнить из шаблона» должен видеть все переменные. Ошибка разбора теперь
        /// возвращается текстом (<paramref name="error"/>), а не молча пустым списком.</summary>
        public List<TemplateObject> ParseTemplateObjects(string? body, out string error)
        {
            var list = new List<TemplateObject>();
            error = "";
            if (string.IsNullOrWhiteSpace(body)) { error = "шаблон пуст"; return list; }
            if (!XmlTextGuard.TryParse(body, out var doc, out var report))
            {
                error = report.Message.Length > 0 ? report.Message : "XML не разбирается";
                return list;
            }
            var root = doc!.Root;
            if (root == null) { error = "XML без корневого элемента"; return list; }
            var pous = root.Name.LocalName == "OnePOU"
                ? new List<XElement> { root }
                : root.Descendants().Where(e => e.Name.LocalName == "OnePOU").ToList();
            if (pous.Count == 0) { error = "в шаблоне нет POUS/OnePOU"; return list; }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int pouNo = 0;
            foreach (var pou in pous)
            {
                pouNo++;
                string key = ((string?)pou.Attribute("Disc") ?? "").Trim();
                if (key.Length == 0) key = ((string?)pou.Attribute("NAME") ?? "").Trim();
                if (key.Length == 0) key = ((string?)pou.Attribute("ID") ?? "").Trim();
                if (key.Length == 0) key = "POU" + pouNo;
                key = key.ToUpperInvariant();
                var blocks = pou.Element("ISAGraf")?.Element("Blocks")?.Elements("Block")?.ToList()
                             ?? pou.Descendants().Where(e => e.Name.LocalName == "Block").ToList();
                foreach (var blk in blocks)
                {
                    string gt = blk.Attribute("GROBJTYPE")?.Value ?? "";
                    if (gt != "31" && gt != "34") continue;
                    if (Exemplar.IsSourceBlock(blk) || Exemplar.IsDataInBlock(blk)) continue;
                    string name = (blk.Attribute("Info")?.Value ?? "").Trim();
                    if (name.Length == 0) continue;
                    if (!seen.Add(key + "|" + name)) continue;
                    list.Add(new TemplateObject
                    {
                        ExemplarKey = key,
                        Name = name,
                        GrobjType = int.Parse(gt),
                        DefaultValue = gt == "34" ? name : ""
                    });
                }
            }
            if (list.Count == 0) error = "в эталонах нет блоков-переменных (GROBJTYPE 31/34)";
            return list;
        }

        /// <summary>F38: перечислить текстовые объекты шаблона — примитивы
        /// &lt;OnePrim&gt; с параметром [TEXT]=, идентификатор — ПЕРВОЕ СЛОВО значения
        /// (до пробела/запятой): «[TEXT]=LOOPComment, AdressComment…» → «LOOPComment(Text)».
        /// Всё значение [TEXT] при экспорте заменяется результатом резолва строки маппинга
        /// (см. ScadaTemplateXmlService.ApplyPrimTextSubstitution); дубли имён между
        /// примитивами отбрасываются (IgnoreCase), порядок — появления в документе.
        /// F44: обходятся ВСЕ OnePOU шаблона (data-шаблоны с эталонами BOOL/INT/DINT/REAL
        /// в отдельных POU) — для основного шаблона (один POU) поведение не меняется.</summary>
        public List<string> ParseTextObjects(string? templateXml)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(templateXml)) return list;
            // F129: недопустимые символы в тексте подписей не должны «съедать» весь разбор
            if (!XmlTextGuard.TryParse(templateXml, out var doc, out _) || doc == null) return list;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pou in doc.Root?.Element("POUS")?.Elements("OnePOU") ??
                         Enumerable.Empty<XElement>())
            foreach (var prim in pou.Element("GrObj")?.Elements("OnePrim") ??
                         Enumerable.Empty<XElement>())
            {
                string txt = prim.Element("PARAMS")?.Value ?? "";
                var m = Regex.Match(txt, @"(?m)^\[TEXT\]=([^\r\n]*)");
                if (!m.Success) continue;
                string ident = (m.Groups[1].Value.Trim()
                    .Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault() ?? "").Trim();
                if (ident.Length == 0) continue;
                if (seen.Add(ident + "(Text)"))
                    list.Add(ident + "(Text)");
            }
            return list;
        }

        // ===== Генерация =====

        /// <summary>F13.1: собрать BufScadaPOUS привязок: на каждый пакет — OnePOU (NAME = имя
        /// блока мастера), внутри — цепочка эталона на каждую привязку с подстановкой блока/
        /// индекса/тега. masterMeta — (cardId, IV) блоков мастера из основной генерации.
        /// F14/F16: typnoMap — «Typno → (шаблон, эталон)» (SCADA_TYPNO_MAP): эталон выбирается
        /// по правилу Typno; указанное имя шаблона (Template) ищется в namedTemplates —
        /// цепочка клонируется из него, не найден/невалиден — пропуск (F33).
        /// F33 (этап 5): typnoMap != null → маппинг Typno обязателен: точка без правила,
        /// правило с ненайденным шаблоном или отсутствие эталона типа — привязка
        /// ПРОПУСКАЕТСЯ с предупреждением (исторические fallback «по M_DataType»/«INT»/
        /// «основной шаблон» отключены); typnoMap == null — историческое поведение F13.
        /// F30: dataInTemplates — именованные DataIn-шаблоны (SCADA_DATAIN_TEMPLATES) для
        /// привязок записи (пакеты FC05/06/15/16): эталон ищется по правилу Typno среди
        /// datain, затем по typeKey среди datain (см. ChooseWriteTemplate); без write-эталона —
        /// предупреждение и пропуск цепочки записи.</summary>
        /// F51: правил Typno у Typno может быть НЕСКОЛЬКО (по одному на шаблон привязок) —
        /// каждое правило клонирует СВОЮ цепочку для этой привязки; карта — список правил
        /// на Typno. Старый формат «один шаблон на Typno» — перегрузка Write (обёртка).</summary>
        /// <summary>F112: true when template has no DataOut/DataIn blocks.</summary>
        public static bool IsSimpleTemplate(DataOutTemplateInfo info) =>
            info.Valid && info.Exemplars.Count > 0 && info.Exemplars.Values.All(e => e.IsSimple);

        /// <summary>F119: вид XML-шаблона по телу — от него зависит ХРАНИЛИЩЕ:
        /// «логика» живёт только в SCADA_ALGO_TEMPLATES, чтение (есть «.DataOut[») —
        /// в SCADA_DATAOUT_TEMPLATES, запись (есть «.DataIn[») — в SCADA_DATAIN_TEMPLATES.
        /// Unknown — тело не разобрано (шаблон сохраняется историческим путём, чтобы
        /// не потерять ввод пользователя).</summary>
        public enum TemplateKind
        {
            /// <summary>Тело не разобрано (нет BufScadaPOUS/эталонов/цепочек).</summary>
            Unknown,
            /// <summary>Логика: нет ни «.DataOut[», ни «.DataIn[» (F46/F112).</summary>
            Logic,
            /// <summary>Чтение: в эталонах есть блоки-источники «.DataOut[».</summary>
            Read,
            /// <summary>Запись: в эталонах есть блоки-приёмники «.DataIn[».</summary>
            Write
        }

        /// <summary>F119: классифицировать XML-шаблон по телу (см. <see cref="TemplateKind"/>).</summary>
        public static TemplateKind ClassifyTemplate(string? templateXml)
        {
            if (string.IsNullOrWhiteSpace(templateXml)) return TemplateKind.Unknown;
            DataOutTemplateInfo info;
            try { info = new ScadaDataOutXmlService().Parse(templateXml); }
            catch (Exception) { return TemplateKind.Unknown; }
            if (!info.Valid || info.Exemplars.Count == 0) return TemplateKind.Unknown;
            var exemplars = info.Exemplars.Values.ToList();
            if (exemplars.Any(e => e.IsWrite)) return TemplateKind.Write;
            if (exemplars.Any(e => e.Blocks.Any(Exemplar.IsSourceBlock))) return TemplateKind.Read;
            if (exemplars.Any(e => e.IsSimple)) return TemplateKind.Logic;
            return TemplateKind.Unknown;
        }

        /// <summary>F119: true — тело является логическим шаблоном (нет .DataOut[/.DataIn[).</summary>
        public static bool IsLogicTemplate(string? templateXml) =>
            ClassifyTemplate(templateXml) == TemplateKind.Logic;

        public string WriteMulti(IReadOnlyList<MbPacketPlan> packets, string templateXml,
            IReadOnlyDictionary<string, (int CardId, string Iv)> masterMeta, ScadaMbGenSettings s,
            List<string>? warnings = null,
            IReadOnlyDictionary<string, List<(string Template, string Exemplar, string Size)>>? typnoMap = null,
            IReadOnlyDictionary<string, string>? namedTemplates = null,
            IReadOnlyDictionary<string, string>? dataInTemplates = null,
            // F33 (этап 7): маппинг объектов data-шаблонов «имя шаблона → объект → (колонка, литерал)»
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars = null,
            string dataVarsTemplateKey = "",
            // F69: имя блока мастера шаблона (main-токен подмены в объектах data-шаблона);
            // null — подмена main-токена не выполняется (обратная совместимость)
            string? masterNameBase = null,
            // F70: имя второго мастера шаблона — fallback reserve-токена, когда
            // настройка BlockTokenReserve пуста
            string? reserveTokenBase = null,
            // F119.9: Tagname-генерация (логика по записям IO_LIST) — без битовой привязки F75/F80
            bool noBitBinding = false,
            // F135: false — у генерации НЕТ «основного» data-шаблона: правило Typno без шаблона
            // не клонирует техническую основу (привязка остаётся простой, с предупреждением).
            // true — историческое поведение (основной шаблон окна как fallback правил).
            bool allowDefaultTemplate = true)
        {
            if (packets == null) throw new ArgumentNullException(nameof(packets));
            if (s == null) throw new ArgumentNullException(nameof(s));
            warnings ??= new List<string>();
            // F68: цепочки строятся от main-пакетов — резервный блок попадает в цепочку
            // источником НИЖНЕЙ половины (ReserveTwin), twin-пакет отдельной цепочкой
            // не клонируется (иначе цепочки задвоились бы)
            packets = packets.Where(p => p != null && !p.IsReserve).ToList();
            // F69: токены подмены имён объектов data-шаблона (main — имя мастера шаблона,
            // reserve — настройка BlockTokenReserve); F70: reserve-фолбэк — имя второго
            // мастера шаблона (NAME_PACK_TCP_RESERVE)
            string mainTokenF69 = (masterNameBase ?? "").Trim();
            string reserveTokenF69 = !string.IsNullOrWhiteSpace(s.BlockTokenReserve)
                ? s.BlockTokenReserve.Trim()
                : (reserveTokenBase ?? "").Trim();
            var info = Parse(templateXml);
            if (!info.Valid) throw new InvalidOperationException("Шаблон привязок: " + info.Error);

            // F16: кэш разбора именованных шаблонов (имя → эталоны); невалидный XML
            // пропускается — при обращении выдаётся предупреждение «не найден/невалиден»
            var namedInfo = new Dictionary<string, DataOutTemplateInfo>(StringComparer.OrdinalIgnoreCase);
            if (namedTemplates != null)
                foreach (var kv in namedTemplates)
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                    {
                        try { namedInfo[kv.Key] = Parse(kv.Value); }
                        catch (Exception) { /* невалиден — отмечется предупреждением ниже */ }
                    }

            // F30: кэш DataIn-шаблонов (write-эталоны: тег → Block.DataIn[…])
            var writeInfo = new Dictionary<string, DataOutTemplateInfo>(StringComparer.OrdinalIgnoreCase);
            if (dataInTemplates != null)
                foreach (var kv in dataInTemplates)
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                    {
                        try { writeInfo[kv.Key] = Parse(kv.Value); }
                        catch (Exception) { /* невалиден — предупреждение при обращении */ }
                    }

            var simpleTemplates = namedInfo
                .Where(kv => IsSimpleTemplate(kv.Value))
                .Select(kv => kv.Key)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            string mainSimpleKey = (dataVarsTemplateKey ?? "").Trim();
            if (mainSimpleKey.Length > 0 && IsSimpleTemplate(info))
            {
                if (!namedInfo.ContainsKey(mainSimpleKey)) namedInfo[mainSimpleKey] = info;
                // typnoMap == null: the default rule already uses info; adding a synthetic
                // rule would duplicate the same simple chain.
                if (typnoMap != null &&
                    !simpleTemplates.Contains(mainSimpleKey, StringComparer.OrdinalIgnoreCase))
                    simpleTemplates.Add(mainSimpleKey);
            }
            var tplRoot = XmlTextGuard.TryParse(templateXml, out var tplDoc, out _) && tplDoc?.Root != null
                ? tplDoc.Root
                : throw new InvalidOperationException("Шаблон привязок: XML не разбирается");

            // счётчики уникальности клонов (продолжение после шаблонных ID)
            int maxTplT11 = info.Exemplars.Values.SelectMany(e => e.Blocks)
                .Select(b => T11Of(b.Attribute("T11ID")?.Value)).DefaultIfEmpty(0).Max();
            int nextT11 = Math.Max(s.BaseT11Id, maxTplT11 + 1);
            int maxTplCard = info.Exemplars.Values.SelectMany(e => e.Blocks)
                .Select(CardOf).DefaultIfEmpty(0).Max();
            int nextCard = Math.Max(s.BaseCardId, maxTplCard + 10);

            var outPous = new XElement("POUS");
            var usedPouNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // F17: уникальность NAME POU
            // F35: предупреждение «маппинг шаблона не найден» — один раз на ключ
            var noMappingWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // F35: предупреждение «приёмник без строки маппинга» — один раз на (пакет, объект)
            var noMapWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // F44: предупреждения «текст примитива без строки маппинга» — один раз на (пакет, объект)
            var primTextWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int f68SplitChains = 0; // F68: цепочек разделено main/reserve (для итога)
            var outCards = new List<XElement>();   // карточки тегов + мастеров
            var seenCards = new HashSet<int>();

            // F38: пакеты data группируются по N на один POU (файл привязок): пакет АТОМАРЕН
            // (все его цепочки целиком на одном POU, между POU не рвётся); чанки по N пакетов
            // подряд, имя POU — по первому пакету чанка; N=1 — историческое «один POU на
            // пакет» (F13). Зазор +100 между пакетами чанка — цепочки не налагаются
            int packetsPerPou = Math.Max(1, s.DataPacketsPerPage);
            for (int pi = 0; pi < packets.Count; pi += packetsPerPou)
            {
                var chunk = packets.Skip(pi).Take(packetsPerPou).ToList();
                var pouBlocks = new XElement("Blocks");
                var pouLinks = new XElement("Links");
                var pouPrims = new List<XElement>(); // F44: примитивы (тексты [TEXT]) цепочек POU
                int yBase = 200;
                foreach (var p in chunk)
                {
                // F37.4: один data-объект на адрес — несколько привязок одного пакета с одним
                // DataOutExpr (DO-биты одного регистра, 1115-MHS-…A/B/C/F) клонируют цепочку
                // ОДИН раз по первой привязке (данные — из первого попавшегося по адресу тега);
                // M_BusBlock/M_BusDataOut в IO_LIST пишутся для всех тегов адреса (WriteBindings)
                var seenExpr = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var b in p.Bindings)
                {
                    bool exprSeen = b.DataOutExpr != null && b.DataOutExpr.Length > 0 &&
                                    !seenExpr.Add(b.DataOutExpr);
                    if (exprSeen && simpleTemplates.Count == 0) continue;

                    // F14/F16/F119.6: СТРОГАЯ привязка — привязка получает цепочки ТОЛЬКО тех
                    // шаблонов, которые указаны в правилах её Typno (SCADA_TYPNO_MAP).
                    // Нет правила — привязка пропускается с предупреждением F33.
                    var rulesF51 = new List<(string Template, string Exemplar, string Size)>();
                    if (typnoMap != null)
                    {
                        if (!string.IsNullOrWhiteSpace(b.Typno) &&
                            typnoMap.TryGetValue(b.Typno.Trim(), out var ruleListF51) &&
                            ruleListF51.Count > 0)
                            rulesF51.AddRange(ruleListF51);
                        else
                        {
                            warnings.Add($"F33: {b.Tag}: Typno «{b.Typno}» не сопоставлен в " +
                                         "SCADA_TYPNO_MAP — привязка пропущена (добавьте правило " +
                                         "«Typno → шаблон привязок»)");
                            continue;
                        }
                    }
                    else
                        rulesF51.Add(default);

                    // F119.6: историческое F112-поведение (все логические шаблоны — дополнительные
                    // к любой привязке) осталось ТОЛЬКО для вызова без карты Typno (typnoMap == null).
                    // В обычной генерации F13 логика применяется строго по правилам Typno.
                    if (typnoMap == null)
                        foreach (var st in simpleTemplates)
                            if (!(IsSimpleTemplate(info) && mainSimpleKey.Length > 0 &&
                                  string.Equals(st, mainSimpleKey, StringComparison.OrdinalIgnoreCase)) &&
                                !rulesF51.Any(r => string.Equals((r.Template ?? "").Trim(), st,
                                    StringComparison.OrdinalIgnoreCase)))
                                rulesF51.Add((st, "", "logic"));

                    foreach (var rule in rulesF51)
                    {
                    string mappedEx = (rule.Exemplar ?? "").Trim();
                    string mappedTplName = (rule.Template ?? "").Trim();
                    bool haveRule = typnoMap != null;
                    bool simpleRule = mappedTplName.Length > 0 &&
                        simpleTemplates.Contains(mappedTplName, StringComparer.OrdinalIgnoreCase);
                    if (exprSeen && !simpleRule) continue;

                    // F135: шаблон привязок задаётся ТОЛЬКО правилом Typno — правило без шаблона
                    // не подставляет «основной» шаблон: привязка остаётся простой (без цепочки)
                    if (!allowDefaultTemplate && !simpleRule && !b.IsWrite && mappedTplName.Length == 0)
                    {
                        warnings.Add($"F135: {b.Tag}: в правиле Typno «{(b.Typno ?? "").Trim()}» не задан " +
                                     "шаблон привязок — цепочка не строится (привязка без шаблона)");
                        continue;
                    }

                    // F33: тип эталона — из правила Typno; правило без эталона → тип точки
                    // (подсказка для единственного эталона шаблона)
                    string typeKey = !string.IsNullOrWhiteSpace(mappedEx)
                        ? mappedEx!.Trim()
                        : MapTypeKey(b.DataType);

                    // F16/F30: active template by rule type/name; F112 simple rule always uses named template
                    var active = info;
                    if (simpleRule)
                    {
                        if (namedInfo.TryGetValue(mappedTplName, out var simpleActive) && simpleActive.Valid)
                            active = simpleActive;
                    }
                    else if (b.IsWrite)
                    {
                        var wact = ChooseWriteTemplate(writeInfo, namedInfo, mappedTplName, typeKey);
                        if (wact == null)
                        {
                            warnings.Add($"F30: {b.Tag}: datain-эталон «{typeKey}» не найден среди " +
                                         "DataIn-шаблонов (SCADA_DATAIN_TEMPLATES) — привязка записи пропущена");
                            continue;
                        }
                        active = wact;
                    }
                    else if (mappedTplName.Length > 0)
                    {
                        if (namedInfo.TryGetValue(mappedTplName, out var ni) && ni.Valid)
                            active = ni;
                        else
                        {
                            // F33: правило указало шаблон — без него привязка НЕ генерится
                            // (раньше — fallback на основной шаблон)
                            warnings.Add($"F33: {b.Tag}: шаблон привязок «{mappedTplName}» из " +
                                         "правила Typno не найден среди сохранённых или невалиден " +
                                         "— привязка пропущена");
                            continue;
                        }
                    }

                    Exemplar ex;
                    if (simpleRule)
                    {
                        ex = active.Exemplars.TryGetValue(typeKey, out var simpleEx)
                            ? simpleEx : active.Exemplars.Values.First();
                    }
                    else if (b.IsWrite)
                    {
                        // F30: datain-шаблон обычно один — ключ эталона = имя POU (не тип);
                        // единственный write-эталон берётся без предупреждений
                        if (active.Exemplars.TryGetValue(typeKey, out var wex) && wex.IsWrite)
                            ex = wex;
                        else
                        {
                            var wx = active.Exemplars.Values.Where(e => e.IsWrite).ToList();
                            if (wx.Count == 1) { ex = wx[0]; }
                            else
                            {
                                warnings.Add($"F30: {b.Tag}: в DataIn-шаблоне нет write-эталона «{typeKey}» " +
                                             "— привязка записи пропущена");
                                continue;
                            }
                        }
                    }
                    else if (active.Exemplars.TryGetValue(typeKey, out var rex))
                    {
                        ex = rex;
                    }
                    else if (active.Exemplars.Count == 1)
                    {
                        // F18: в шаблоне ровно один эталон (набор «шаблон на один тип
                        // сигнала» — напр. Data_Out_шаблоны_32-Bit Floating_V2) —
                        // берём его для всех типов точек
                        ex = active.Exemplars.Values.First();
                        warnings.Add($"F18: {b.Tag}: эталон «{typeKey}» не найден — взят " +
                                     $"единственный эталон шаблона «{ex.TypeKey}» " +
                                     $"(источников/байт: {ex.SourceCount})");
                    }
                    else
                    {
                        // F33: без эталона типа привязка не генерится (исторические
                        // fallback «основной шаблон»/«взят INT» отключены)
                        warnings.Add($"F33: {p.MasterName}.DataOut[{b.Offset}] ({b.Tag}): " +
                                     $"в шаблоне нет эталона «{typeKey}» — привязка пропущена");
                        continue;
                    }

                    // F30: направление эталона должно совпадать с привязкой — read-эталон
                    // в записи (и наоборот) даёт неверную цепочку
                    if (!ex.IsSimple && b.IsWrite != ex.IsWrite)
                    {
                        if (haveRule)
                        {
                            // F84: правило Typno ЯВНО задаёт шаблон — направление цепочки
                            // следует за шаблоном (напр. AO16 → MB_AO_WORD16 при опросе пакета
                            // FC04): цепочка строится, о несовпадении — предупреждение F84
                            warnings.Add($"F84: {p.MasterName}.DataOut[{b.Offset}] ({b.Tag}): шаблон " +
                                $"«{mappedTplName}» — {(ex.IsWrite ? "запись" : "чтение")}, а привязка " +
                                $"{(b.IsWrite ? "запись" : "чтение")} (FC{p.FuncCode}) — цепочка построена " +
                                "по шаблону правила Typno");
                        }
                        else
                        {
                            warnings.Add(b.IsWrite
                                ? $"F30: {b.Tag}: для записи нужен datain-эталон (блок .DataIn[), взят " +
                                  $"эталон чтения «{ex.TypeKey}» — пропущено"
                                : $"F30: {b.Tag}: для чтения взят write-эталон «{ex.TypeKey}» — пропущено");
                            continue;
                        }
                    }

                    int nSrc = ex.SourceCount;
                    // F68: разделение источников цепочки main/reserve — чётное число ≥2
                    // и у пакета есть резервный twin: верхняя половина источников → main-блок,
                    // нижняя → reserve-блок (байты в каждой половине повторяются — адресация
                    // идентична). Байтов на ОДИН блок — половина (nBlock)
                    bool f68Split = !ex.IsSimple && p.ReserveTwin != null &&
                        !string.IsNullOrEmpty(p.ReserveTwin.MasterName) &&
                        nSrc >= 2 && nSrc % 2 == 0;
                    int nBlock = f68Split ? nSrc / 2 : nSrc;
                    if (f68Split) f68SplitChains++;

                    // F33 (этап 6): валидация Size правила Typno — размер должен соответствовать
                    // эталону шаблона (число источников = байт/слотов) и типу функции пакета;
                    // расхождение — предупреждение (клонирование идёт по шаблону — эталон истины)
                    if (haveRule && !ex.IsSimple)
                    {
                        string ruleSize = MbTypnoMapRule.NormalizeSize(rule.Size);
                        if (ruleSize == "bit" && !p.IsBit)
                            warnings.Add($"F33: {b.Tag}: Size=bit (каждый DataOut — бит), а пакет " +
                                         $"регистровый (FC{p.FuncCode}) — проверьте правило Typno");
                        else if (ruleSize != "" && ruleSize != "bit" && p.IsBit)
                            warnings.Add($"F33: {b.Tag}: Size={ruleSize}, а пакет битовый " +
                                         $"(FC{p.FuncCode}) — проверьте правило Typno");
                        else if (ruleSize != "" && ruleSize != "bit" &&
                                 MbTypnoMapRule.SizeBytes(ruleSize) != nBlock)
                            warnings.Add($"F33: {b.Tag}: Size={ruleSize} " +
                                         $"({MbTypnoMapRule.SizeBytes(ruleSize)} байт/слотов), а эталон " +
                                         $"«{ex.TypeKey}» в шаблоне — {nBlock} источников(а) на блок — " +
                                         "проверьте правило Typno/шаблон");
                    }
                    // F18: граница привязки — DataOut мастера массив байт (MB_USINT_0_249);
                    // F33: для битовых функций каждый элемент dataOut — bool по АДРЕСУ пакета
                    // (индекс = адрес), граница — в адресах (Count); для регистров — байты
                    // F68: граница — по байтам одного блока (nBlock при разделении main/reserve)
                    int byteBase = ModbusBlockPlannerService.DataOutByteIndex(b.Offset, p.IsBit);
                    int bytesAvail = p.IsBit ? p.Count : p.Count * 2;
                    if (!ex.IsSimple && byteBase + nBlock - 1 >= bytesAvail)
                    {
                        warnings.Add(p.IsBit
                            ? $"F18: {p.MasterName}: привязка {b.Tag} (адрес {byteBase}, эталон " +
                              $"{ex.TypeKey} на {nBlock} элемент(ов)) выходит за данные пакета " +
                              $"({bytesAvail} адресов, Count={p.Count}) — пропущено"
                            : $"F18: {p.MasterName}: привязка {b.Tag} (байт {byteBase}, эталон " +
                              $"{ex.TypeKey} на {nBlock} байт(ов)) выходит за данные пакета " +
                              $"({bytesAvail} байт, Count={p.Count}) — пропущено");
                        continue;
                    }

                    // клон цепочки эталона (T11ID перенумеровываются, Y смещается на строку)
                    // F33 (этап 7): маппинг объектов активного шаблона — переменные-объекты
                    // (блоки 31/34) получают значение колонки/шаблона/литерала
                    // F35: строго по ключу — правило Typno (Template), иначе настройка
                    // шаблона; ключ не найден — подстановок НЕТ (fallback «единственного
                    // шаблона» F34 удалён — недопустимы скрытые подстановки)
                    string activeTplName = !string.IsNullOrEmpty(mappedTplName)
                        ? mappedTplName : (dataVarsTemplateKey ?? "");
                    IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>? dv = null;
                    if (dataVars != null && activeTplName.Length > 0 &&
                        dataVars.TryGetValue(activeTplName, out var dvFound))
                        dv = dvFound;
                    if (dv == null && dataVars != null && dataVars.Count > 0 &&
                        noMappingWarned.Add(activeTplName))
                        warnings.Add($"F35: {activeTplName}: маппинг объектов data-шаблона " +
                            "не найден — подстановки не выполняются");
                    var t11Map = new Dictionary<int, int>();
                    var removedT11 = new HashSet<int>(); // F105: T11ID удалённых битовых объектов
                    // F118: цепочка целиком (блоки + подписи) выравнивается по ВЕРХНЕЙ
                    // границе bbox своего эталона: Y клона = Y шаблона - MinY + yBase.
                    // Без этого цепочки разных эталонов (разные Y, высоты блоков,
                    // подписи) приземлялись вплотную и наезжали друг на друга
                    var chainBox = ChainBBox(ex);
                    int yShift = yBase - chainBox.Min;
                    foreach (var blk in ex.Blocks)
                    {
                        int oldT11 = T11Of(blk.Attribute("T11ID")?.Value);
                        int newT11 = nextT11++;
                        t11Map[oldT11] = newT11;
                        var clone = new XElement(blk);
                        clone.SetAttributeValue("T11ID", newT11);
                        clone.Element("Graphics")?.SetAttributeValue("Y",
                            (int.TryParse((string?)blk.Element("Graphics")?.Attribute("Y"), out int by) ? by : 0) + yShift);
                        bool keepClone = ApplyBindingSubstitutions(clone, blk, p, b, ex, masterMeta,
                            ref nextCard, outCards, seenCards, dv, warnings, noMapWarned,
                            f68Split, mainTokenF69, reserveTokenF69,
                            s.RemoveUnboundBitObjects, noBitBinding); // F105/F119.9
                        if (keepClone)
                            pouBlocks.Add(clone);
                        else
                            removedT11.Add(newT11); // F105: блок не добавлен — связи/подписи прунятся
                    }
                    foreach (var l in ex.Links)
                    {
                        var clone = new XElement(l);
                        RemapEndPoint(clone, "FirstPoint", "FP", t11Map);
                        RemapEndPoint(clone, "LastPoint", "LP", t11Map);
                        // F105: связь с удалённым битовым объектом не переносится
                        if (removedT11.Count > 0 &&
                            (removedT11.Contains(T11Of(clone.Element("FirstPoint")?.Attribute("FP")?.Value?.Split('|')[0])) ||
                             removedT11.Contains(T11Of(clone.Element("LastPoint")?.Attribute("LP")?.Value?.Split('|')[0]))))
                            continue;
                        ShiftPointListY(clone, yShift);
                        pouLinks.Add(clone);
                    }

                    // F44: примитивы эталона (текстовые подписи [TEXT]) — клонируются с КАЖДОЙ
                    // цепочкой: Y смещается как у блоков; SourceT11ID перенумеровывается при
                    // ссылке на блок этой цепочки, иначе остаётся (плавающая подпись, как в
                    // MB_AI_REAL32); [TEXT] заменяется маппингом объектов активного
                    // data-шаблона (dv) — значение колонки/литерала СВОЕЙ точки привязки
                    foreach (var pr in ex.Prims)
                    {
                        var prc = new XElement(pr);
                        string? stS = pr.Attribute("SourceT11ID")?.Value;
                        if (stS != null && int.TryParse(stS, out int st) &&
                            t11Map.TryGetValue(st, out int stNew))
                        {
                            // F105: подпись удалённого битового объекта не переносится
                            if (removedT11.Contains(stNew))
                                continue;
                            prc.SetAttributeValue("SourceT11ID", stNew);
                        }
                        prc.SetAttributeValue("Y",
                            (int.TryParse((string?)prc.Attribute("Y"), out int py) ? py : 0) + yShift);
                        ApplyPrimTextSubstitution(prc, p, b, dv, warnings, primTextWarned,
                            mainTokenF69, reserveTokenF69);
                        pouPrims.Add(prc);
                    }

                    // F61: между цепочками (шаблонами data) — настраиваемый дополнительный
                    // зазор DataChainGap; 0 (default) — историческая плотная раскладка;
                    // F64/F118: шаг цепочки — не меньше высоты bbox эталона (блоки с HEIGHT
                    // и подписи) + 60: цепочка целиком в своём шаге; DataChainStep > 0 — только увеличить
                    int chainHeight = Math.Max(0, chainBox.Max - chainBox.Min);
                    int step = Math.Max(120, chainHeight + 60);
                    if (s.DataChainStep > 0) step = Math.Max(step, s.DataChainStep);
                    yBase += step
                        + Math.Max(0, s.DataChainGap);
                    } // foreach (правило Typno — F51: цепочка каждого шаблона)
                }

                    // F38/F63: следующий пакет чанка размещается ниже цепочек предыдущего
                    // (+ настраиваемый зазор DataPacketGap, default 10; 0 — вплотную,
                    // чтобы цепочки пакетов не наложились друг на друга)
                    yBase += Math.Max(0, s.DataPacketGap);
                }

                if (pouBlocks.Elements("Block").Any())
                {
                    // F17/F38: имя POU чанка — по DataOutPouNamePattern (контекст — первый
                    // пакет чанка); пусто/не разрешилось — историческое «имя блока мастера»;
                    // дубликаты внутри файла → суффиксы _2, _3 (SCADA требует уникальности POU)
                    var first = chunk[0];
                    string pouName = ScadaTemplateXmlService.BuildPouName(
                        s.DataOutPouNamePattern, first.MasterName, first);
                    if (pouName.Length == 0) pouName = first.MasterName;
                    pouName = MakeUniquePouName(pouName, usedPouNames);
                    // F61: комментарий POU чанка — по DataOutPouCommentPattern (контекст —
                    // первый пакет чанка, как у имени); пусто — Disc="" (слово «Обработка»
                    // захардкожено больше не ставится)
                    string pouComment = ScadaTemplateXmlService.BuildPouComment(
                        s.DataOutPouCommentPattern, first.MasterName, first);
                    outPous.Add(BuildPacketPou(tplRoot, pouBlocks, pouLinks, pouName,
                        pouComment, pouPrims));
                }
            }

            // карточки мастеров (Info = имя блока)
            // F68: итог разделения источников цепочек main/reserve
            if (f68SplitChains > 0)
                warnings.Add($"F68: цепочек разделено main/reserve (верхняя половина " +
                    $"источников → main, нижняя → reserve): {f68SplitChains}");
            // F143: только карточки мастеров, реально используемые блоками файла — раньше в
            // ISACARDSINFO попадали карточки ВСЕХ мастеров пары (7–14 лишних rec), а лишняя
            // карточка при импорте SCADA превращается в лишнюю переменную POU
            var usedCardIds = new HashSet<int>();
            foreach (var b in outPous.Descendants("Block"))
                if (int.TryParse((string?)b.Element("Params")?.Attribute("cardId"), out int uc) && uc > 0)
                    usedCardIds.Add(uc);
            foreach (var kv in masterMeta)
                if (usedCardIds.Contains(kv.Value.CardId) && seenCards.Add(kv.Value.CardId))
                    outCards.Add(NewCard(kv.Value.CardId, kv.Key));

            var outRoot = new XElement("BufScadaPOUS",
                new XElement(tplRoot.Element("Common") ?? new XElement("Common")),
                outPous,
                new XElement(tplRoot.Element("ISAOBJSINFO") ?? new XElement("ISAOBJSINFO")),
                new XElement("ISACARDSINFO"));
            var cardsEl = outRoot.Element("ISACARDSINFO")!;
            foreach (var rec in outCards) cardsEl.Add(rec);

            var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null), outRoot);
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + doc.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>F51: обратная совместимость — карта правил с ОДНИМ (шаблоном, эталоном,
        /// размером) на Typno оборачивается в список из одного правила и уходит в WriteMulti
        /// (поведение F14–F50 без изменений). Новые вызовы (VM) — WriteMulti.</summary>
        public string Write(IReadOnlyList<MbPacketPlan> packets, string templateXml,
            IReadOnlyDictionary<string, (int CardId, string Iv)> masterMeta, ScadaMbGenSettings s,
            List<string>? warnings = null,
            IReadOnlyDictionary<string, (string Template, string Exemplar, string Size)>? typnoMap = null,
            IReadOnlyDictionary<string, string>? namedTemplates = null,
            IReadOnlyDictionary<string, string>? dataInTemplates = null,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars = null,
            string dataVarsTemplateKey = "",
            // F69: имя блока мастера шаблона (main-токен подмены в объектах data-шаблона)
            string? masterNameBase = null,
            // F70: имя второго мастера шаблона — fallback reserve-токена
            string? reserveTokenBase = null)
        {
            System.Collections.Generic.Dictionary<string,
                List<(string Template, string Exemplar, string Size)>>? map = null;
            if (typnoMap != null)
            {
                map = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var kv in typnoMap)
                    map[kv.Key] = new List<(string Template, string Exemplar, string Size)> { kv.Value };
            }
            return WriteMulti(packets, templateXml, masterMeta, s, warnings, map, namedTemplates,
                dataInTemplates, dataVars, dataVarsTemplateKey, masterNameBase, reserveTokenBase);
        }

        // ================== Утилиты генерации ==================

        /// <summary>F13.1: ключ эталона по M_DataType: BOOL → BOOL; 8/16-Bit → INT;
        /// 32-Bit целые → DINT; 32/64-Bit Floating → REAL; прочее → INT.</summary>
        public static string MapTypeKey(string? dataType)
        {
            string t = (dataType ?? "").Trim();
            if (t.Length == 0) return "INT";
            if (t.Equals("BOOL", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("Bit", StringComparison.OrdinalIgnoreCase)) return "BOOL";
            if (t.IndexOf("Floating", StringComparison.OrdinalIgnoreCase) >= 0) return "REAL";
            if (t.StartsWith("32-Bit", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("64-Bit", StringComparison.OrdinalIgnoreCase)) return "DINT";
            return "INT";
        }

        /// <summary>F30: выбор DataIn-шаблона для привязки записи: (1) имя правила Typno среди
        /// datain; (2) имя правила среди data-шаблонов, но только с write-эталоном typeKey;
        /// (3) любой datain-шаблон с write-эталоном typeKey (по имени — детерминированно);
        /// (4) datain-шаблон с единственным эталоном (single-fallback F18). null — нет
        /// write-эталона (привязка записи пропускается с предупреждением).</summary>
        private static DataOutTemplateInfo? ChooseWriteTemplate(
            Dictionary<string, DataOutTemplateInfo> writeInfo,
            Dictionary<string, DataOutTemplateInfo> namedInfo,
            string mappedTplName, string typeKey)
        {
            bool Has(DataOutTemplateInfo ti) =>
                ti.Valid && (ti.Exemplars.ContainsKey(typeKey) ||
                             (ti.Exemplars.Count == 1 && ti.Exemplars.Values.First().IsWrite));
            if (mappedTplName.Length > 0 &&
                writeInfo.TryGetValue(mappedTplName, out var byRule) && Has(byRule))
                return byRule;
            if (mappedTplName.Length > 0 &&
                namedInfo.TryGetValue(mappedTplName, out var byRule2) && Has(byRule2))
                return byRule2;
            foreach (var kv in writeInfo.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                if (Has(kv.Value)) return kv.Value;
            foreach (var kv in namedInfo.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                if (kv.Value.Valid && kv.Value.Exemplars.Values.Any(e => e.IsWrite) && Has(kv.Value))
                    return kv.Value;
            return null;
        }

        /// <summary>F13.1: имя тега-приёмника из IO_LIST: тире/пробелы → «_», ведущий «_»
        /// (правило F12 MakeMarka). F69: ЛЮБОЙ спецсимвол (всё кроме букв/цифр/«_») → «_»,
        /// серии «__» → «_»; F106: точка «.» — нормальный символ, сохраняется («TAG.1» →
        /// «_TAG.1»). out renamed — true при факте замены (предупреждение «ИМЯ:»).</summary>
        public static string TagNameFor(string? tag) => TagNameFor(tag, out _);

        public static string TagNameFor(string? tag, out bool renamed)
        {
            string v = (tag ?? "").Trim();
            v = ScadaTemplateXmlService.SanitizeNameFull(v, out renamed); // только факт замены спецсимволов
            if (v.Length > 0 && !v.StartsWith("_", StringComparison.Ordinal)) v = "_" + v;
            return v;
        }

        /// <summary>F35: колонки IO_LIST точки привязки — источник разрешения маппинга
        /// «Объекты data-шаблонов» для ЭТОЙ привязки (пер-точечные значения: M_Marka
        /// адреса 579 ≠ M_Marka адреса 580); пусто — колонки первой точки пакета
        /// (историческое поведение F23/F33).</summary>
        private static IReadOnlyDictionary<string, string> BindColumns(MbBinding b, MbPacketPlan p) =>
            b.ColumnValues != null && b.ColumnValues.Count > 0 ? b.ColumnValues : p.ColumnValues;

        /// <summary>F75: колонки точки с нужным M_Bit для объекта Bit0..Bit15:
        /// колонки строки привязки и всех точек её адреса (SharedColumns, F75);
        /// нет бита — null (объект остаётся шаблонным).</summary>
        private static IReadOnlyDictionary<string, string>? FindBitColumns(MbBinding b, int wantBit)
        {
            bool Match(IReadOnlyDictionary<string, string>? c) =>
                c != null && c.TryGetValue("M_Bit", out var bs) &&
                int.TryParse((bs ?? "").Trim(), out var bv) && bv == wantBit;
            if (Match(b.ColumnValues)) return b.ColumnValues;
            if (b.SharedColumns != null)
                foreach (var c in b.SharedColumns)
                    if (Match(c)) return c;
            return null;
        }

        /// <summary>F13.1/F18: подстановки в клон цепочки: источник(и) — «{Block}.DataOut[{byteBase+j}]»
        /// (байтовый индекс: byteBase по смещению привязки + позиция источника в эталоне),
        /// cardId/IV от мастера пакета; приёмник — тег (+член эталона «.Xin») и новая карточка.
        /// F33 (этап 7): dataVars — маппинг объектов шаблона — переменные-объекты (блоки 31/34
        /// вне цепочки источников/приёмника). F36: канал подстановки определяется типом
        /// источника маппинга — колонка/строковый шаблон «{}» → ИМЯ (Info = TagNameFor(значение),
        /// IV шаблона не трогается; константа 34 — Info/T11Text её значения, как и литерал);
        /// литерал → ЗНАЧЕНИЕ (&lt;IV&gt; тега, Info шаблонный). Тот же разделитель — у приёмника.
        /// F49: «Колонка/шаблон» + «Начальное значение» (бывш. «Литерал») заполнены вместе —
        /// канал ИМЕНИ переименовывает, начальное значение ДОПОЛНИТЕЛЬНО пишется в &lt;IV&gt;
        /// (объект 31/приёмник/константа 34); только начальное значение — шаблонное Info
        /// + &lt;IV&gt; (F36, без изменений); колонка не заполнена — Info шаблонный.</summary>
        /// <summary>F69: подмена токенов имени мастера + валидация/автозамена имени объекта
        /// data-шаблона (до первой точки; «.Xin»/«.busy» — член сохраняется). Подмена по
        /// вхождению main-токена (имя мастера шаблона) → имя main-блока пакета, reserve-токена
        /// (BlockTokenReserve) → имя reserve-блока пары; reserve без блока — предупреждение
        /// «ИМЯ:». Маппинг «Объекты data-шаблонов» ищется по ШАБЛОННОМУ имени и имеет
        /// приоритет (вызывающий подменяет до/вместо маппинга по своей ветке).</summary>
        private static string FixDataObjectName(string objName, MbPacketPlan p, MbBinding b,
            string? mainToken, string? reserveToken, List<string>? warnings)
        {
            string s = objName;
            if (ScadaTemplateXmlService.ContainsMasterToken(s, mainToken, reserveToken))
            {
                string sub = ScadaTemplateXmlService.SubstituteMasterTokens(s, mainToken,
                    reserveToken, b.BlockName, p.ReserveTwin?.MasterName);
                string resT = (reserveToken ?? "").Trim();
                if (resT.Length > 0 &&
                    s.IndexOf(resT, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    string.IsNullOrEmpty(p.ReserveTwin?.MasterName))
                    warnings?.Add($"ИМЯ: объект «{s}» (пакет {p.MasterName}) — резервный " +
                        "токен не заменён: у пакета нет reserve-блока " +
                        "(проверьте M_SlaveIdBackup/токен reserve)");
                s = sub;
            }
            string fixedS = ScadaTemplateXmlService.SanitizeObjectInfo(s, out bool ren);
            if (ren)
                warnings?.Add($"ИМЯ: объект «{s}» → «{fixedS}» (спецсимволы заменены на «_»)");
            return fixedS;
        }

        private bool ApplyBindingSubstitutions(XElement clone, XElement blk, MbPacketPlan p,
            MbBinding b, Exemplar ex,
            IReadOnlyDictionary<string, (int CardId, string Iv)> masterMeta,
            ref int nextCard, List<XElement> outCards, HashSet<int> seenCards,
            IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>? dataVars = null,
            List<string>? warnings = null,
            // F35: дедупликация предупреждений «приёмник без строки маппинга»
            HashSet<string>? noMapWarned = null,
            // F68: true — чётное число источников и у пакета есть ReserveTwin:
            // верхняя половина источников → main-блок, нижняя → reserve-блок
            bool splitReserve = false,
            // F69: токены подмены имён объектов data-шаблона (main/reserve)
            string? mainToken = null, string? reserveToken = null,
            // F105: удалять непривязанные битовые объекты (BIT0..BIT15) из цепочки
            bool removeUnboundBits = false,
            // F119.9: Tagname-генерация — битовая привязка (F75/F80) не применяется
            bool noBitBinding = false)
        {
            // F33 (этап 7): переменная data-шаблона — блок-константа (34) или тег (31),
            // не источник/приёмник цепочки; подстановка значения из маппинга объектов
            // F34: приёмник (TargetTpl) тоже участвует — его строка маппинга имеет приоритет
            // над тегом привязки (см. ветку «блок-приёмник» ниже)
            // F46: корень write-эталона (SLAVE_SWAP_BYTES) и корень простого эталона
            // «тег → тег» (DCSTAG_IN) — переменная при наличии строки маппинга: колонка/«{}»
            // → канал ИМЕНИ, литерал → канал ЗНАЧЕНИЯ (F36); маппинг ПЕРЕБИВАЕТ автотег
            // write-корня (F30); без строки — write-корень получает тег привязки как раньше,
            // простой корень — Info шаблона без изменений + предупреждение F37
            bool isWriteRoot46 = ex.IsWrite && ReferenceEquals(blk, ex.SourceTpl);
            bool isSimpleRoot46 = ex.IsSimple && ReferenceEquals(blk, ex.SourceTpl);
            bool rootVarRow46 = false; // F46: у корня write-/simple-эталона есть строка маппинга
            string gtVar = clone.Attribute("GROBJTYPE")?.Value ?? "";
            bool isVarBlock = (gtVar == "31" || gtVar == "34") &&
                !Exemplar.IsSourceBlock(blk) && !Exemplar.IsDataInBlock(blk) &&
                !ReferenceEquals(blk, ex.SourceTpl) && !ReferenceEquals(blk, ex.TargetTpl);
            bool isRootVar46 = (isWriteRoot46 || isSimpleRoot46) &&
                (gtVar == "31" || gtVar == "34");
            if (dataVars != null)
            {
                if (isVarBlock || isRootVar46)
                {
                    string objName = (blk.Attribute("Info")?.Value ?? "").Trim();
                    // F69: подмена токенов + валидация/автозамена шаблонного имени объекта
                    // (маппинг ниже ищется по ШАБЛОННОМУ objName и имеет приоритет);
                    // F97: fixedObj — имя объекта по умолчанию для Info/карточки, когда
                    // строка/колонка в БД не найдена (FALSE в имя не подставляется)
                    string fixedObj = objName.Length > 0
                        ? FixDataObjectName(objName, p, b, mainToken, reserveToken, warnings)
                        : objName;
                    if (!string.Equals(fixedObj, objName, StringComparison.Ordinal))
                        clone.SetAttributeValue("Info", fixedObj);
                    // F80: строка маппинга объекта — режим привязки «Адрес»/«Адрес/бит»
                    bool hasRowV = dataVars.TryGetValue(objName, out var drow);
                    string bitMode80 = hasRowV ? (drow.BitMode ?? "").Trim() : "";
                    string bitNo80 = hasRowV ? (drow.BitNo ?? "").Trim() : "";
                    // F75/F80: битовый объект — колонки точки с нужным M_Bit:
                    //   F80 «Адрес/бит» — явный бит из строки маппинга (BitNo, без «Смещения бит»);
                    //   F80 «Адрес» — привязка только по адресу (битовая ветка не выполняется);
                    //   режим не задан — прежнее F75-авто по имени Bit_i (+ «Смещение бит»);
                    //   бит не найден в IO_LIST → имя объекта по умолчанию (F97, FALSE запрещён).
                    IReadOnlyDictionary<string, string>? bitCols75 = null;
                    string bitMarka75 = "";
                    string litRow75 = "";
                    bool bitSkip75 = false;
                    bool bitApplied75 = false;
                    bool bitFalse80 = false;
                    // F80: регистронезависимо — в шаблонах объекты BIT0..BIT15 (заглавные)
                    var bitM75 = Regex.Match(objName, @"^Bit(\d{1,2})$",
                        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
                    int bitI75 = -1;
                    bool nameIsBit75 = bitM75.Success && int.TryParse(bitM75.Groups[1].Value, out bitI75);
                    int wantE80 = -1;
                    bool explicitBit80 = !noBitBinding &&
                        string.Equals(bitMode80, "Адрес/бит", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(bitNo80, out wantE80) && wantE80 >= 0 && wantE80 <= 16;
                    bool addressOnly80 = noBitBinding ||
                        string.Equals(bitMode80, "Адрес", StringComparison.OrdinalIgnoreCase);
                    int? want75 = null;
                    if (explicitBit80) want75 = wantE80;
                    else if (!addressOnly80 && nameIsBit75) want75 = bitI75 + (p.BitOffset ? 1 : 0);
                    if (want75 is int w75)
                    {
                        bitCols75 = FindBitColumns(b, w75);
                        if (bitCols75 == null)
                        {
                            bitSkip75 = true;
                            bitFalse80 = true;
                            // F97: бит не привязан — Info/карточка = имя объекта по
                            // умолчанию (Literal в имя не подставляется, FALSE запрещён)
                            if (warnings != null &&
                                (noMapWarned == null || noMapWarned.Add($"F80|{p.MasterName}|{w75}")))
                                warnings.Add($"F80: {p.MasterName}: бит {w75} не привязан в IO_LIST -" +
                                    $" объект «{objName}» → {fixedObj}");
                        }
                        else if (bitCols75.TryGetValue("M_Marka", out var bm75) &&
                                 !string.IsNullOrWhiteSpace(bm75))
                            bitMarka75 = bm75.Trim();
                    }
                    // F105: настройка включена, объект битовый, марка не привязалась
                    // (бит не найден в IO_LIST либо у точки пустая M_Marka). Проверка
                    // выполняется до маппинга: строка {M_Marka}/литерал сама по себе не
                    // является привязкой, а карточка удалённого объекта не создаётся.
                    if (removeUnboundBits && (isVarBlock || isRootVar46 || isSimpleRoot46) &&
                        (nameIsBit75 || explicitBit80) && want75 is int &&
                        (bitFalse80 || bitMarka75.Length == 0))
                    {
                        if (warnings != null &&
                            (noMapWarned == null ||
                             noMapWarned.Add($"F105|{p.MasterName}|{objName}")))
                            warnings.Add($"F105: {p.MasterName}: объект «{objName}» — марка " +
                                "не привязана (бит не найден в IO_LIST / M_Marka пуста) — " +
                                "объект удалён из цепочки");
                        return false;
                    }
                    if (hasRowV)
                    {
                        rootVarRow46 = isRootVar46;
                        litRow75 = (drow.Literal ?? "").Trim();
                        string dval; string? dUnresolved; bool dFromName;
                        if (bitSkip75)
                        {
                            dval = ""; dUnresolved = null; dFromName = false;
                        }
                        else
                        {
                            dval = ResolveDataVarValue(drow.IoColumn, drow.Literal,
                                bitCols75 ?? BindColumns(b, p), out dUnresolved, out dFromName);
                        }
                        // F69: подмена токенов и в значении маппинга (литерал/колонка может
                        // содержать токен имени блока мастера)
                        dval = ScadaTemplateXmlService.SubstituteMasterTokens(dval, mainToken,
                            reserveToken, b.BlockName, p.ReserveTwin?.MasterName);
                        if (dUnresolved != null)
                            warnings?.Add($"F33: {b.Tag}: объект шаблона «{objName}» — " +
                                $"колонка/шаблон «{dUnresolved}» не разрешился — значение не подставлено");
                        if (dval.Length > 0)
                        {
                            if (gtVar == "34")
                            {
                                // F36: константа — её значение и есть Info/T11Text: замена
                                // и для колонки (имя константы), и для литерала — без изменений;
                                // F49: «колонка + начальное значение» — Info/T11Text = значение
                                // колонки, литерал дополнительно в <IV> (оба канала разом)
                                clone.SetAttributeValue("Info", dval);
                                clone.Element("Params")?.SetAttributeValue("T11Text", dval);
                                if (dFromName)
                                    SetIvValue(clone, (drow.Literal ?? "").Trim());
                            }
                            else if (dFromName)
                            {
                                // F36: колонка/строковый шаблон «{}» — канал ИМЕНИ: Info тега
                                // переименовывается по правилу F12 (TagNameFor, как у приёмника),
                                // карточка — с новым именем; F49: «колонка + начальное значение»
                                // — литерал дополнительно в <IV> (оба канала разом; раньше
                                // литерал при заданной колонке игнорировался)
                                // F69: автозамена спецсимволов — предупреждение «ИМЯ:»
                                string newNameV = TagNameFor(dval, out bool renNV);
                                if (renNV)
                                    warnings?.Add($"ИМЯ: объект «{dval}» → «{newNameV}» " +
                                        "(спецсимволы заменены на «_»)");
                                clone.SetAttributeValue("Info", newNameV);
                                int newCardV = nextCard;
                                nextCard += 10;
                                clone.Element("Params")?.SetAttributeValue("cardId", newCardV);
                                if (seenCards.Add(newCardV))
                                    outCards.Add(NewCard(newCardV, newNameV));
                                SetIvValue(clone, (drow.Literal ?? "").Trim());
                            }
                            else if (dUnresolved != null)
                            {
                                // F97: колонка/шаблон не разрешился (нет колонки/пусто у
                                // точки) — Info/карточка = имя объекта по умолчанию
                                // (FALSE/Literal в имя не подставляются); Literal — канал
                                // значения в <IV> (механизм F36/F49 не меняется)
                                clone.SetAttributeValue("Info", fixedObj);
                                int defCard96 = nextCard;
                                nextCard += 10;
                                clone.Element("Params")?.SetAttributeValue("cardId", defCard96);
                                if (seenCards.Add(defCard96))
                                    outCards.Add(NewCard(defCard96, fixedObj));
                                SetIvValue(clone, dval);
                            }
                            else
                            {
                                // F36: литерал («Начальное значение») — канал ЗНАЧЕНИЯ:
                                // подстановка в <IV> тега, Info шаблонный без изменений
                                SetIvValue(clone, dval);
                            }
                            bitApplied75 = true;
                        }
                        // F97: неразрешённая колонка с пустым литералом у битового
                        // объекта — Info/карточка = имя объекта по умолчанию (FALSE
                        // запрещён) — шаблонного/пустого значения не остаётся
                        else if (dUnresolved != null && want75 is int && gtVar != "34")
                        {
                            clone.SetAttributeValue("Info", fixedObj);
                            int defBit96 = nextCard;
                            nextCard += 10;
                            clone.Element("Params")?.SetAttributeValue("cardId", defBit96);
                            if (seenCards.Add(defBit96))
                                outCards.Add(NewCard(defBit96, fixedObj));
                        }
                    }
                    else if (warnings != null && objName.Length > 0 && !bitFalse80 &&
                             // F46: write-корень без строки — не ошибка: выполняется автотег F30
                             (isVarBlock || isSimpleRoot46) &&
                             (noMapWarned == null || noMapWarned.Add($"var|{objName}")) &&
                             (bitMarka75.Length == 0))
                    {
                        // F37.1: var-объект без строки маппинга — подстановка НЕ выполняется;
                        // раньше молчало (в отличие от приёмника F35) — баг «литерал не пишется
                        // в <IV>» оставался невидимым: проверьте имя объекта/ключ шаблона
                        warnings.Add($"F37: объект шаблона «{objName}» — в маппинге «Объекты " +
                            $"data-шаблонов» нет строки объекта — подстановка не выполнена " +
                            "(имя строки маппинга должно совпадать с Info блока шаблона точно, " +
                            "например SLAVE_BYTES_ORGER — как в шаблоне)");
                    }
                    // F75: битовый объект без подстановки - имя = марка точки с битом
                    if (!bitApplied75 && bitMarka75.Length > 0)
                    {
                        string bitName75 = TagNameFor(bitMarka75, out bool bitRen75);
                        if (bitRen75)
                            warnings?.Add($"Я: «{bitMarka75}» -> «{bitName75}»");
                        clone.SetAttributeValue("Info", bitName75);
                        int bitCard75 = nextCard;
                        nextCard += 10;
                        clone.Element("Params")?.SetAttributeValue("cardId", bitCard75);
                        if (seenCards.Add(bitCard75))
                            outCards.Add(NewCard(bitCard75, bitName75));
                        SetIvValue(clone, litRow75);
                    }
                    // F97: бит не привязан (нет точки с M_Bit) — Info/карточка = имя
                    // объекта по умолчанию (FALSE/Literal в имя не подставляются);
                    // Literal «Начальное значение» — только в <IV> (канал значения
                    // F36/F49 без изменений)
                    if (bitFalse80 && !bitApplied75)
                    {
                        clone.SetAttributeValue("Info", fixedObj);
                        int bitCard80 = nextCard;
                        nextCard += 10;
                        clone.Element("Params")?.SetAttributeValue("cardId", bitCard80);
                        if (seenCards.Add(bitCard80))
                            outCards.Add(NewCard(bitCard80, fixedObj));
                        SetIvValue(clone, litRow75);
                    }
                }
            }
            else if (isVarBlock || isSimpleRoot46 || isRootVar46)
            {
                // F69/F110: таблицы маппинга не передана — подмена токенов/валидация
                // шаблонного имени var-объекта/простого или write-корня; битовый корень
                // ниже участвует в проверке F105.
                string objName69 = (blk.Attribute("Info")?.Value ?? "").Trim();
                if (objName69.Length > 0)
                {
                    string fixedObj69 = FixDataObjectName(objName69, p, b, mainToken,
                        reserveToken, warnings);
                    if (!string.Equals(fixedObj69, objName69, StringComparison.Ordinal))
                        clone.SetAttributeValue("Info", fixedObj69);
                    // F105: строк маппинга нет (dv == null) — явных привязок сохранить
                    // нельзя; битовый объект/корень с непривязанной маркой удаляется при
                    // включённой настройке
                    if (removeUnboundBits && (isVarBlock || isRootVar46 || isSimpleRoot46))
                    {
                        var bitM69 = Regex.Match(objName69, @"^Bit(\d{1,2})$",
                            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
                        if (bitM69.Success && int.TryParse(bitM69.Groups[1].Value, out int bitI69))
                        {
                            int want69 = bitI69 + (p.BitOffset ? 1 : 0);
                            var bitCols69 = FindBitColumns(b, want69);
                            bool bound69 = bitCols69 != null &&
                                bitCols69.TryGetValue("M_Marka", out var bm69) &&
                                !string.IsNullOrWhiteSpace(bm69);
                            if (!bound69)
                            {
                                if (warnings != null &&
                                    (noMapWarned == null ||
                                     noMapWarned.Add($"F105N|{p.MasterName}|{objName69}")))
                                    warnings.Add($"F105: {p.MasterName}: объект «{objName69}» — " +
                                        "марка не привязана (бит не найден в IO_LIST / M_Marka " +
                                        "пуста) — объект удалён из цепочки");
                                return false;
                            }
                        }
                    }
                }
            }
            // F30: write-эталон — направление инвертировано: блок-приёмник «.DataIn[…]»
            // подставляет путь записи мастера, тег-корень — имя тега IO_LIST
            if (ex.IsWrite)
            {
                if (Exemplar.IsDataInBlock(blk))
                {
                    // F68: блок-приёмник записи — main/reserve по правилу разделения
                    // (верхняя половина → main, нижняя → reserve, байт внутри половины
                    // = позиция по шаблонному DataIn[k] + byteBase); иначе — как раньше
                    var (srcW, newOffset) = MapSourceBlock(blk, ex, p, b, true, splitReserve);
                    clone.SetAttributeValue("Info", $"{srcW}.DataIn[{newOffset}]");
                    clone.Element("Params")?.SetAttributeValue("T11Text", $".DataIn[{newOffset}]");
                    if (masterMeta.TryGetValue(srcW, out var metaW))
                    {
                        var prW = clone.Element("Params");
                        prW?.SetAttributeValue("cardId", metaW.CardId);
                        var ivW = prW?.Element("IV");
                        if (ivW != null) ivW.Value = metaW.Iv;
                        else prW?.Add(new XElement("IV", metaW.Iv));
                    }
                    // F143: мастера нет в метаданных — блок остаётся с cardId шаблона
                    // (молчаливая подстановка чужой карточки больше не проходит незамеченной)
                    else if (warnings != null &&
                             (noMapWarned == null || noMapWarned.Add($"F143IN|{srcW}")))
                        warnings.Add($"F143: {p.MasterName}: блок «{srcW}.DataIn[{newOffset}]» — " +
                            "мастер не найден в метаданных генерации, cardId остался шаблонным " +
                            "(проверьте пару main/reserve пакета и мастер-шаблон Typno)");
                    return true;
                }
                if (ReferenceEquals(blk, ex.SourceTpl) && !rootVarRow46)
                {
                    // тег-корень цепочки — имя тега IO_LIST (как приёмник в цепочках чтения);
                    // F46: если у корня есть строка маппинга «Объекты data-шаблонов» —
                    // подстановка уже выполнена выше (маппинг перебивает автотег)
                    // F69: автозамена спецсимволов в марке — предупреждение «ИМЯ:»
                    string tagW = TagNameFor(b.Tag, out bool renTW);
                    if (renTW)
                        warnings?.Add($"ИМЯ: тег «{b.Tag}» → «{tagW}» " +
                            "(спецсимволы заменены на «_»)");
                    string suffixW = MemberSuffixOf(ex.SourceTpl);
                    clone.SetAttributeValue("Info", tagW + suffixW);
                    int newCardW = nextCard;
                    nextCard += 10;
                    clone.Element("Params")?.SetAttributeValue("cardId", newCardW);
                    if (seenCards.Add(newCardW))
                        outCards.Add(NewCard(newCardW, tagW));
                }
                return true; // промежуточные блоки (Word_to_MB/swap) — без изменений
            }

            // блок-источник «.DataOut[…]»
            if (Exemplar.IsSourceBlock(blk))
            {
                // F68: main/reserve по правилу разделения (верхняя половина источников →
                // main-блок, нижняя → reserve-блок, байт внутри половины = позиция по
                // шаблонному DataOut[k] + byteBase); иначе — историческое поведение
                var (srcBlock, newOffset) = MapSourceBlock(blk, ex, p, b, false, splitReserve);
                clone.SetAttributeValue("Info", $"{srcBlock}.DataOut[{newOffset}]");
                clone.Element("Params")?.SetAttributeValue("T11Text", $".DataOut[{newOffset}]");
                if (masterMeta.TryGetValue(srcBlock, out var meta))
                {
                    var pr = clone.Element("Params");
                    pr?.SetAttributeValue("cardId", meta.CardId);
                    var iv = pr?.Element("IV");
                    if (iv != null) iv.Value = meta.Iv;
                    else pr?.Add(new XElement("IV", meta.Iv));
                }
                // F143: мастера нет в метаданных — cardId остаётся шаблонным (предупреждение)
                else if (warnings != null &&
                         (noMapWarned == null || noMapWarned.Add($"F143OUT|{srcBlock}")))
                    warnings.Add($"F143: {p.MasterName}: блок «{srcBlock}.DataOut[{newOffset}]» — " +
                        "мастер не найден в метаданных генерации, cardId остался шаблонным " +
                        "(проверьте пару main/reserve пакета и мастер-шаблон Typno)");
                return true;
            }

            // блок-приёмник (тег/член тега)
            if (ReferenceEquals(blk, ex.TargetTpl))
            {
                string suffix = MemberSuffixOf(ex.TargetTpl); // напр. «.Xin» из T11Text
                // F35: приёмник — подстановка ТОЛЬКО по строке маппинга «Объекты
                // data-шаблонов» (колонка/строковый шаблон/литерал, значение — по колонкам
                // СВОЕЙ точки привязки). Тег привязки НЕ подставляется — скрытых подстановок
                // нет; без маппинга Info шаблона не изменяется.
                string objName = (blk.Attribute("Info")?.Value ?? "").Trim();
                // F69: подмена токенов + валидация/автозамена шаблонного имени приёмника
                // (маппинг ищется по ШАБЛОННОМУ objName и имеет приоритет; подставленное
                // имя остаётся, когда строки маппинга нет)
                string fixedTarget = objName.Length > 0
                    ? FixDataObjectName(objName, p, b, mainToken, reserveToken, warnings)
                    : objName;
                if (!string.Equals(fixedTarget, objName, StringComparison.Ordinal))
                    clone.SetAttributeValue("Info", fixedTarget);
                string cardTarget = fixedTarget; // F36: карточка по имени приёмника
                // F80: строка маппинга приёмника — режим «Адрес»/«Адрес/бит»
                (string IoColumn, string Literal, string BitMode, string BitNo) drowT = default;
                bool hasRowT = dataVars != null && objName.Length > 0 &&
                    dataVars.TryGetValue(objName, out drowT);
                string bitModeT80 = hasRowT ? (drowT.BitMode ?? "").Trim() : "";
                string bitNoT80 = hasRowT ? (drowT.BitNo ?? "").Trim() : "";
                IReadOnlyDictionary<string, string>? bitColsT75 = null;
                string bitMarkaT75 = "";
                bool bitSkipT75 = false;
                bool bitFalseT80 = false;
                // F80: регистронезависимо — в шаблонах объекты BIT0..BIT15 (заглавные)
                var bitMT75 = Regex.Match(objName, @"^Bit(\d{1,2})$",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
                int bitIT75 = -1;
                bool nameIsBitT75 = bitMT75.Success && int.TryParse(bitMT75.Groups[1].Value, out bitIT75);
                int wantET80 = -1;
                bool explicitBitT80 = !noBitBinding &&
                    string.Equals(bitModeT80, "Адрес/бит", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(bitNoT80, out wantET80) && wantET80 >= 0 && wantET80 <= 16;
                bool addressOnlyT80 = noBitBinding ||
                    string.Equals(bitModeT80, "Адрес", StringComparison.OrdinalIgnoreCase);
                int? wantT75 = null;
                if (explicitBitT80) wantT75 = wantET80;
                else if (!addressOnlyT80 && nameIsBitT75) wantT75 = bitIT75 + (p.BitOffset ? 1 : 0);
                if (wantT75 is int wT75)
                {
                    bitColsT75 = FindBitColumns(b, wT75);
                    if (bitColsT75 == null)
                    {
                        bitSkipT75 = true;
                        bitFalseT80 = true;
                        noMapWarned?.Add($"{p.MasterName}|{objName}");
                        // F97: бит приёмника не привязан — Info/карточка = имя объекта
                        // по умолчанию (Literal в имя не подставляется, FALSE запрещён)
                        if (warnings != null &&
                            (noMapWarned == null ||
                             noMapWarned.Add($"F80T|{p.MasterName}|{objName}|{wT75}")))
                            warnings.Add($"F80: {p.MasterName}: бит {wT75} приёмника «{objName}» " +
                                $"не привязан в IO_LIST - объект → {fixedTarget}");
                    }
                    else if (bitColsT75.TryGetValue("M_Marka", out var bmT75) && !string.IsNullOrWhiteSpace(bmT75))
                        bitMarkaT75 = bmT75.Trim();
                }
                // F105: приёмник-бит с непривязанной маркой удаляется из цепочки
                // (карточка ниже не создаётся). Строка маппинга {M_Marka}/литерал
                // сама по себе не подтверждает привязку нужного бита.
                if (removeUnboundBits && (nameIsBitT75 || explicitBitT80) &&
                    wantT75 is int && (bitFalseT80 || bitMarkaT75.Length == 0))
                {
                    if (warnings != null &&
                        (noMapWarned == null ||
                         noMapWarned.Add($"F105T|{p.MasterName}|{objName}")))
                        warnings.Add($"F105: {p.MasterName}: приёмник «{objName}» — марка " +
                            "не привязана (бит не найден в IO_LIST / M_Marka пуста) — " +
                            "объект удалён из цепочки");
                    return false;
                }
                string? mappedName = null;
                bool mappedFromName = false;
                string litRow49 = ""; // F49: литерал («Начальное значение») строки маппинга
                if (hasRowT)
                {
                    litRow49 = (drowT.Literal ?? "").Trim();
                    mappedName = ResolveDataVarValue(drowT.IoColumn, drowT.Literal,
                        bitColsT75 ?? BindColumns(b, p), out string? dUnT, out mappedFromName);
                    if (dUnT != null && !bitSkipT75)
                        warnings?.Add($"F35: {b.Tag}: приёмник «{objName}» — колонка/шаблон " +
                            $"«{dUnT}» не разрешился — значение не подставлено");
                    if (string.IsNullOrEmpty(mappedName)) mappedName = null;
                    if (bitSkipT75) { mappedName = null; mappedFromName = false; }
                    // F69: подмена токенов и в значении маппинга приёмника
                    if (mappedName != null)
                        mappedName = ScadaTemplateXmlService.SubstituteMasterTokens(mappedName,
                            mainToken, reserveToken, b.BlockName, p.ReserveTwin?.MasterName);
                }
                // F75: приёмник Bit_i без значения маппинга - имя = марка точки с битом
                if (mappedName == null && bitMarkaT75.Length > 0)
                {
                    mappedName = bitMarkaT75;
                    mappedFromName = true;
                }
                if (mappedName != null && mappedFromName)
                {
                    // F36: колонка/строковый шаблон «{}» — канал ИМЕНИ: значение маппинга —
                    // имя тега по правилу F12 («1130-MXA-…» → «_1130_MXA_…», уже подчёркнутое —
                    // без изменений) + член эталона (.Xin); F49: «колонка + начальное значение»
                    // — литерал дополнительно в <IV> приёмника (оба канала разом; раньше
                    // литерал при заданной колонке игнорировался)
                    // F69: автозамена спецсимволов — предупреждение «ИМЯ:»
                    string mappedTag = TagNameFor(mappedName, out bool renMT);
                    if (renMT)
                        warnings?.Add($"ИМЯ: приёмник «{mappedName}» → «{mappedTag}» " +
                            "(спецсимволы заменены на «_»)");
                    cardTarget = mappedTag;
                    clone.SetAttributeValue("Info", mappedTag + suffix);
                    SetIvValue(clone, litRow49);
                }
                else if (mappedName != null)
                {
                    // F36: литерал («Начальное значение») — канал ЗНАЧЕНИЯ: подстановка
                    // в <IV> приёмника; F97: неразрешённая колонка — Info/карточка
                    // остаются именем объекта по умолчанию (Literal в имя не
                    // подставляется), член эталона suffix сохраняется
                    SetIvValue(clone, mappedName);
                }
                else
                {
                    // F35: маппинг не задан/не разрешился — Info клона остаётся шаблонным
                    // БЕЗ изменений (в т.ч. шаблонный Info может уже содержать член, как
                    // «…_FAIL.Xin»); предупреждение — только когда таблица маппинга передана,
                    // но без строки объекта
                    if (!bitFalseT80 && dataVars != null &&
                        (noMapWarned == null || noMapWarned.Add($"{p.MasterName}|{objName}")))
                        warnings?.Add($"F35: {p.MasterName}: блок-приёмник «{objName}» — в маппинге " +
                            "«Объекты data-шаблонов» нет строки объекта — Info шаблона оставлен без изменений");
                }
                // F97: бит приёмника не привязан — Info/карточка = имя объекта по
                // умолчанию (FALSE/Literal в имя не подставляются); Literal «Начальное
                // значение» — только в <IV> (канал значения F36/F49 без изменений)
                if (bitFalseT80 && litRow49.Length > 0)
                    SetIvValue(clone, litRow49);
                int newCard = nextCard;
                nextCard += 10;
                clone.Element("Params")?.SetAttributeValue("cardId", newCard);
                if (seenCards.Add(newCard))
                    // F36: карточка называется по ИМЕНИ приёмника: колонка/шаблон — новое имя
                    // (TagNameFor), литерал/отсутствие маппинга — имя шаблона (F69: после
                    // подмены токенов/автозамены); F109: rec несёт базу имени БЕЗ члена
                    // T11Text — SCADA формирует тег UPPER(card.Info)+T11Text
                    outCards.Add(NewCard(newCard, ScadaTemplateXmlService.CardBaseName(cardTarget, suffix)));
            }
            return true; // F105: блок остаётся в цепочки (удаление — только return false выше)
        }

        /// <summary>F44: подстановка [TEXT] в клоне примитива цепочки data-шаблона (файл
        /// привязок). Строка маппинга ищется в ТЕКУЩЕМ словаре dv (ключ — активный
        /// data-шаблон: правило Typno/шаблон редактора), порядок — «ident(Text)» →
        /// fallback «ident» (ScadaTemplateXmlService.FindTextRow). Резолв — КАНАЛ ЗНАЧЕНИЯ
        /// по колонкам СВОЕЙ точки привязки (RenderVarTemplate «{}»/колонка/литерал,
        /// без TagNameFor — как [TEXT] в пакетном файле F38); неразрешённая колонка —
        /// фолбэк на литерал. Нет строки/пусто — текст как в шаблоне + предупреждение
        /// один раз на (пакет, объект); dv==null — без подстановок и предупреждений.</summary>
        private static void ApplyPrimTextSubstitution(XElement prim, MbPacketPlan p, MbBinding b,
            IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>? dv,
            List<string>? warnings, HashSet<string> warned,
            // F69: токены подмены имён в тексте [TEXT] (шаблонном и маппинга)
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

            // F69: подмена токенов имени мастера — к шаблонному тексту и значению маппинга
            string SubTokens(string t) => ScadaTemplateXmlService.SubstituteMasterTokens(
                t, mainToken, reserveToken, b.BlockName, p.ReserveTwin?.MasterName);

            bool hasDv = dv != null && dv.Count > 0;
            if (!hasDv || !ScadaTemplateXmlService.FindTextRow(dv!, ident, out var row))
            {
                if (hasDv && warned.Add($"{p.No}|{ident}"))
                    warnings?.Add($"F44: {p.MasterName}: примитив цепочки — текст «{ident}» — " +
                        "нет строки объекта в маппинге («Объекты data-шаблонов», объект " +
                        $"«{ident}(Text)») — текст не подставлен");
                // F69: без строки маппинга — подмена токенов в шаблонном тексте [TEXT]
                if (ScadaTemplateXmlService.ContainsMasterToken(value, mainToken, reserveToken))
                {
                    string subV = SubTokens(value);
                    if (!string.Equals(subV, value, StringComparison.Ordinal))
                        ScadaTemplateXmlService.ApplyTextValue(pars, m, subV);
                }
                return;
            }
            string text = ScadaDataOutXmlService.ResolveDataVarValue(
                row.IoColumn, row.Literal, BindColumns(b, p), out string? unres, out _);
            if (unres != null && warned.Add($"{p.No}|{ident}|unres"))
                warnings?.Add($"F44: {p.MasterName}: примитив цепочки — текст «{ident}» — " +
                    $"колонка/шаблон «{row.IoColumn}» не разрешился ({unres}) — фолбэк на литерал");
            if (string.IsNullOrWhiteSpace(text))
            {
                if (warned.Add($"{p.No}|{ident}|empty"))
                    warnings?.Add($"F44: {p.MasterName}: примитив цепочки — текст «{ident}» — " +
                        "колонка/шаблон/литерал пусты — текст не подставлен");
                return;
            }
            // F69: подмена токенов и в разрешённом тексте маппинга
            text = SubTokens(text);
            ScadaTemplateXmlService.ApplyTextValue(pars, m, text);
        }

        /// <summary>F33 (этап 7)/F36: значение маппинга объекта data-шаблона — строка с «{}» →
        /// рендер по ColumnValues пакета (F32, неизвестный токен → unresolved); имя колонки →
        /// значение колонки СВОЕЙ точки привязки; иначе литерал. Пусто — значение не подставить.
        /// F36: fromName=true — значение из колонки/строкового шаблона «{}» (канал ИМЕНИ —
        /// переименование Info по правилу F12, IV шаблона не трогается); fromName=false —
        /// литерал (канал ЗНАЧЕНИЯ — подстановка в &lt;IV&gt;, Info шаблонный).
        /// F38: public — резолв переиспользуется ScadaTemplateXmlService для текстов
        /// примитивов ([TEXT] — только канал значения, без TagNameFor).
        /// F49: «Колонка/шаблон» + «Начальное значение» заполнены вместе — канал ИМЕНИ
        /// переименовывает Info, а НАЧАЛЬНОЕ ЗНАЧЕНИЕ (литерал) дополнительно пишется
        /// в &lt;IV&gt; (см. SetIvValue в ветках ApplyBindingSubstitutions); «Начальное
        /// значение» в UI — бывший «Литерал» (поле Literal в БД без изменений).</summary>
        /// F74: «олонка/шаблон» с постоянным текстом (не колонка точки) — текст
        /// возвращается с fromName=true: объект СТСЯ с этим именем; литерал —
        /// запасной канал только при пустом поле.
        public static string ResolveDataVarValue(string? ioColumn, string? literal,
            IReadOnlyDictionary<string, string>? columnValues, out string? unresolved,
            out bool fromName)

        {
            unresolved = null;
            fromName = false;
            string col = (ioColumn ?? "").Trim();
            if (col.Length > 0)
            {
                if (columnValues != null)
                {
                    if (col.IndexOf('{') >= 0)
                    {
                        string rendered = ModbusBlockPlannerService.RenderVarTemplate(
                            col, columnValues, out var unres);
                        if (unres.Count > 0) unresolved = string.Join(",", unres);
                        if (unresolved == null || rendered != col)
                        {
                            fromName = true;
                            return rendered;
                        }
                    }
                    else if (columnValues.TryGetValue(col, out var cv))
                    {
                        if (!string.IsNullOrWhiteSpace(cv))
                        {
                            fromName = true;
                            return cv.Trim();
                        }
                        unresolved = col;
                    }
                    else
                    {
                        // F74: постоянный текст = имя объекта (fromName -> TagNameFor),
                        // раньше считался неразрешённым и объект не создавался
                        fromName = true;
                        return col;
                    }
                }
                else if (col.IndexOf('{') < 0)
                {
                    // F74: таблицы точек нет - текст без {} также считаем именем
                    fromName = true;
                    return col;
                }
            }
            return (literal ?? "").Trim();
        }

        /// <summary>F49: «Начальное значение» (бывший «Литерал», поле Literal) в &lt;IV&gt;
        /// Params клона — элемент создаётся, если отсутствует; пустое/пробельное — без
        /// изменений (false). Используется в канале ЗНАЧЕНИЯ (F36) и для «колонка +
        /// начальное значение» разом (F49). F52: public — подключение и в основном
        /// шаблоне (ScadaTemplateXmlService: объекты мастер-шаблона в маппинге).</summary>
        public static bool SetIvValue(XElement clone, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var pr = clone.Element("Params");
            if (pr == null) return false;
            var iv = pr.Element("IV");
            if (iv != null) iv.Value = value;
            else pr.Add(new XElement("IV", value));
            return true;
        }

        /// <summary>F13.1: индекс DataOut из T11Text/Info блока-источника эталона («.DataOut[k]»).</summary>
        private static int DataOutIndexOf(XElement blk)
        {
            string s = (string?)blk.Element("Params")?.Attribute("T11Text") ??
                       (string?)blk.Attribute("Info") ?? "";
            var m = Regex.Match(s, @"\.DataOut\[(\d+)\]");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        /// <summary>F68: Y/X блока эталона (Graphics) — для сортировки источников сверху
        /// вниз (верхний источник цепочки → main-блок, нижний → reserve-блок).</summary>
        private static int GraphicsY(XElement b) =>
            int.TryParse((string?)b.Element("Graphics")?.Attribute("Y"), out int y) ? y : 0;

        private static int GraphicsX(XElement b) =>
            int.TryParse((string?)b.Element("Graphics")?.Attribute("X"), out int x) ? x : 0;

        /// <summary>F68: сопоставление блока-источника цепочки с (блок мастера, байтовый
        /// индекс). splitReserve=true (чётное число источников ≥2 и у пакета есть
        /// ReserveTwin): источники сортируются сверху вниз (Y, затем X, затем порядок в
        /// документе) и делятся пополам — верхняя половина → main-блок (b.BlockName),
        /// нижняя → reserve-блок (ReserveTwin.MasterName); байт внутри половины — позиция
        /// по шаблонному DataOut[k]/DataIn[k] внутри СВОЕЙ половины + byteBase (адресация
        /// main и reserve идентична: main1,main2 = [bb+0],[bb+1]; reserve1,reserve2 —
        /// те же [bb+0],[bb+1]). splitReserve=false — историческое поведение: все
        /// источники на main-блоке, байт — позиция по шаблонному индексу.</summary>
        private static (string Block, int Byte) MapSourceBlock(XElement blk, Exemplar ex,
            MbPacketPlan p, MbBinding b, bool dataIn, bool splitReserve)
        {
            int byteBase = ModbusBlockPlannerService.DataOutByteIndex(b.Offset, p.IsBit);
            var srcs = ex.Blocks
                .Where(x => dataIn ? Exemplar.IsDataInBlock(x) : Exemplar.IsSourceBlock(x))
                .ToList();
            int n = srcs.Count;
            Func<XElement, int> idxOf = x => dataIn ? DataInIndexOf(x) : DataOutIndexOf(x);

            if (splitReserve && p.ReserveTwin != null &&
                !string.IsNullOrEmpty(p.ReserveTwin.MasterName) && n >= 2 && n % 2 == 0)
            {
                var byY = srcs.OrderBy(GraphicsY).ThenBy(GraphicsX).ToList();
                int pos = byY.IndexOf(blk);
                int half = n / 2;
                bool isMain = pos >= 0 && pos < half;
                var halfList = (isMain ? byY.Take(half) : byY.Skip(half)).ToList();
                // байт внутри половины — по шаблонному DataOut[k]/DataIn[k] (стабильная
                // сортировка: при равных k сохраняется порядок сверху вниз)
                int j = halfList.OrderBy(idxOf).ToList().IndexOf(blk);
                if (j < 0) j = Math.Max(0, pos % half);
                string name = isMain ? b.BlockName : p.ReserveTwin.MasterName;
                return (name, byteBase + j);
            }

            // историческое поведение F13/F18: все источники на main-блоке
            int legacy = srcs.OrderBy(idxOf).ToList().IndexOf(blk);
            if (legacy < 0) legacy = 0;
            return (b.BlockName, byteBase + legacy);
        }

        /// <summary>F30: индекс DataIn из T11Text/Info блока-приёмника записи («.DataIn[k]»).</summary>
        private static int DataInIndexOf(XElement blk)
        {
            string s = (string?)blk.Element("Params")?.Attribute("T11Text") ??
                       (string?)blk.Attribute("Info") ?? "";
            var m = Regex.Match(s, @"\.DataIn\[(\d+)\]");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        /// <summary>F13.1: член тега приёмника эталона — суффикс T11Text, начинающийся с «.»
        /// («.Xin»); пусто — тег без члена.</summary>
        private static string MemberSuffixOf(XElement target)
        {
            string t = (string?)target.Element("Params")?.Attribute("T11Text") ?? "";
            return t.StartsWith(".") ? t : "";
        }

        /// <summary>F13.1/F118: bbox цепочки эталона по Y — блоки (Y + HEIGHT) и
        /// подписи GrObj/OnePrim (Y + HEIGHT). Клоны выравниваются по верхней
        /// границе (Y минус MinY), шаг — по высоте bbox: иначе цепочки разных
        /// эталонов (разные Y, высоты блоков, подписи) наезжают друг на друга.</summary>
        private static (int Min, int Max) ChainBBox(Exemplar ex)
        {
            int min = int.MaxValue, max = int.MinValue;
            void Add(int y, int h)
            {
                if (y < min) min = y;
                if (y + Math.Max(0, h) > max) max = y + Math.Max(0, h);
            }
            foreach (var b in ex.Blocks)
            {
                var g = b.Element("Graphics");
                if (g != null) Add(IntOf(g, "Y"), IntOf(g, "HEIGHT"));
            }
            foreach (var p in ex.Prims)
                Add(IntOf(p, "Y"), IntOf(p, "HEIGHT"));
            return min == int.MaxValue ? (0, 0) : (min, max);
        }

        /// <summary>F118: целое значение атрибута элемента (нет/не число — 0).</summary>
        private static int IntOf(XElement? el, string attr) =>
            int.TryParse((string?)el?.Attribute(attr), out int v) ? v : 0;

        /// <summary>F13.1/F17: OnePOU пакета: атрибуты — от первого эталона шаблона,
        /// NAME — имя POU пакета (BuildPouName по DataOutPouNamePattern, пусто — имя
        /// блока мастера; MakeUniquePouName — уже уникально в файле), F61: Disc —
        /// комментарий по DataOutPouCommentPattern (пусто — «», слово «Обработка» больше
        /// не ставится), ISAGraf — блоки/связи цепочек пакета. F44: prims — текстовые
        /// примитивы цепочек (GrObj, после ISAGraf, как в шаблоне); пусто — GrObj не
        /// добавляется. F64: (1) ID/POUNum — verbatim из шаблона для ВСЕХ экземпляров
        /// POU (не монотонный счётчик 20000+; при импорте SCADA присвоит свои ID);
        /// (2) холст PARAMS подгоняется под фактический bbox контента POU (+100 px):
        /// HEIGHT/PRINTHEIGHT = maxY + 100, WIDTH/PRINTWIDTH = maxX + 100; прочие
        /// атрибуты PARAMS — из шаблона (PARAMS создаётся, если в шаблоне его нет).</summary>
        private static XElement BuildPacketPou(XElement tplRoot,
            XElement blocks, XElement links, string pouName, string pouDisc,
            List<XElement>? prims = null)
        {
            var tplPou = tplRoot.Element("POUS")?.Element("OnePOU");
            var pou = new XElement("OnePOU",
                new XAttribute("ID", (string?)tplPou?.Attribute("ID") ?? "20000"),
                new XAttribute("NAME", pouName),
                new XAttribute("isFBD", (string?)tplPou?.Attribute("isFBD") ?? "1"),
                new XAttribute("GroupID", (string?)tplPou?.Attribute("GroupID") ?? ""),
                new XAttribute("Enabled", "1"),
                new XAttribute("POUNum", (string?)tplPou?.Attribute("POUNum") ?? "0"),
                new XAttribute("Disc", pouDisc));
            // F64: bbox фактического контента чанка — блоки (Graphics X/Y + WIDTH/HEIGHT)
            // и текстовые примитивы (OnePrim X/Y, размеры если есть)
            int maxX = 0, maxY = 0;
            foreach (var g in blocks.Descendants("Graphics"))
            {
                int x = int.TryParse((string?)g.Attribute("X"), out int gx) ? gx : 0;
                int y = int.TryParse((string?)g.Attribute("Y"), out int gy) ? gy : 0;
                int w = int.TryParse((string?)g.Attribute("WIDTH"), out int gw) ? gw : 0;
                int h = int.TryParse((string?)g.Attribute("HEIGHT"), out int gh) ? gh : 0;
                maxX = Math.Max(maxX, x + w);
                maxY = Math.Max(maxY, y + h);
            }
            foreach (var pr in prims ?? Enumerable.Empty<XElement>())
            {
                int x = int.TryParse((string?)pr.Attribute("X"), out int px) ? px : 0;
                int y = int.TryParse((string?)pr.Attribute("Y"), out int py) ? py : 0;
                int w = int.TryParse((string?)pr.Attribute("WIDTH"), out int pw) ? pw : 0;
                int h = int.TryParse((string?)pr.Attribute("HEIGHT"), out int ph) ? ph : 0;
                maxX = Math.Max(maxX, x + w);
                maxY = Math.Max(maxY, y + h);
            }
            var tplParams = tplPou?.Element("PARAMS");
            var pouParams = tplParams != null ? new XElement(tplParams) : new XElement("PARAMS");
            pouParams.SetAttributeValue("WIDTH", maxX + 100);
            pouParams.SetAttributeValue("HEIGHT", maxY + 100);
            pouParams.SetAttributeValue("PRINTWIDTH", maxX + 100);
            pouParams.SetAttributeValue("PRINTHEIGHT", maxY + 100);
            pou.Add(pouParams);
            pou.Add(new XElement("ISAGraf", blocks, new XElement("Gotos"), links));
            // F44: текстовые примитивы цепочек — в элемент GrObj (порядок как в шаблоне)
            if (prims != null && prims.Count > 0)
            {
                var gr = new XElement("GrObj");
                foreach (var pr in prims) gr.Add(pr);
                pou.Add(gr);
            }
            return pou;
        }

        /// <summary>F13.1: rec ISACARDSINFO для новой карточки (Info = имя тега/блока).</summary>
        private static XElement NewCard(int id, string info) => new("rec",
            new XAttribute("ID", id),
            new XAttribute("Info", info),
            new XAttribute("IsRetain", "-1"),
            new XAttribute("Name", ""),
            new XAttribute("SSize", "0"),
            new XAttribute("KLPath", ""));

        /// <summary>F13.1: T11ID/ID из значения атрибута (не число → 0).</summary>
        private static int T11Of(string? s) => int.TryParse(s, out int v) ? v : 0;

        /// <summary>F17: уникализация имени POU в пределах файла: повторное имя →
        /// суффикс _2, _3… (HashSet — регистронезависимый, как имена в SCADA).</summary>
        private static string MakeUniquePouName(string name, HashSet<string> used)
        {
            string candidate = name;
            int n = 1;
            while (!used.Add(candidate))
            {
                n++;
                candidate = $"{name}_{n}";
            }
            return candidate;
        }

        /// <summary>F13.1: cardId блока из Params (нет → 0).</summary>
        private static int CardOf(XElement b) =>
            int.TryParse((string?)b.Element("Params")?.Attribute("cardId"), out int c) ? c : 0;

        /// <summary>F13.1: компонента связности, содержащая стартовый блок (union-find по T11ID).</summary>
        private static (List<XElement> Blocks, List<XElement> Links) ComponentOf(
            List<XElement> blocks, List<XElement> links, XElement start)
        {
            int IdOf(XElement b) => T11Of(b.Attribute("T11ID")?.Value);
            var parent = new Dictionary<int, int>();
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { parent[Find(a)] = Find(b); }
            foreach (var b in blocks) parent[IdOf(b)] = IdOf(b);
            foreach (var l in links)
            {
                int f = T11Of(l.Element("FirstPoint")?.Attribute("FP")?.Value?.Split('|')[0]);
                int t = T11Of(l.Element("LastPoint")?.Attribute("LP")?.Value?.Split('|')[0]);
                if (parent.ContainsKey(f) && parent.ContainsKey(t)) Union(f, t);
            }
            int root = Find(IdOf(start));
            var compBlocks = blocks.Where(b => Find(IdOf(b)) == root).ToList();
            var compT11 = new HashSet<int>(compBlocks.Select(IdOf));
            var compLinks = links.Where(l =>
                compT11.Contains(T11Of(l.Element("FirstPoint")?.Attribute("FP")?.Value?.Split('|')[0])) &&
                compT11.Contains(T11Of(l.Element("LastPoint")?.Attribute("LP")?.Value?.Split('|')[0]))).ToList();
            return (compBlocks, compLinks);
        }

        /// <summary>F13.1: перенумеровать T11ID в FirstPoint/LastPoint связи по карте клонов.</summary>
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

        /// <summary>F13.1: сдвинуть точки соединения связи PL по Y.</summary>
        private static void ShiftPointListY(XElement linkClone, int dy)
        {
            var a = linkClone.Element("PointList")?.Attribute("PL");
            if (a == null) return;
            a.Value = Regex.Replace(a.Value, @"\((\d+),(\d+)\)",
                m => $"({m.Groups[1].Value},{int.Parse(m.Groups[2].Value) + dy})");
        }

        // ================== Поиск шаблона ==================

        /// <summary>F13.1: найти файл шаблона привязок по умолчанию: каталог exe → вверх (Work\);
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
