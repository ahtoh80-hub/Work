using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// F13: планировщик блоков Modbus для генерации XML SCADA (меню «SCADA → Генерация
    /// блоков Modbus (XML)»). Источник — строки текущей таблицы с адресацией Modbus
    /// (M_PlcTag); из точек формируются пакеты-запросы «IP станции × код функции»
    /// с разбивкой по политике (непрерывные диапазоны / покрытие / фиксированные),
    /// по одному блоку MB_TCP_MASTER на пакет (образец «MB_TCP_MASTER_пример.xml»,
    /// структура — SCADA_XML_STRUCTURE.md). Настройки — SCADA_MB_SETTINGS,
    /// правила «станция → SlaveId» — SCADA_MB_SLAVE_RULES (числовой SlaveId в IO_LIST
    /// отсутствует). XML эмитит ScadaPouXmlWriter.
    /// </summary>
    public sealed class ModbusBlockPlannerService
    {
        /// <summary>Лимит Count блока MB_TCP_MASTER для регистровых режимов (документация блока).</summary>
        public const int MaxRegisters = 123;

        /// <summary>Лимит Count блока MB_TCP_MASTER для битовых режимов (документация блока).</summary>
        public const int MaxBits = 246;

        private readonly string _dbPath;

        /// <summary>F45: схема уже гарантирована для этого инстанса (сервис живёт в AppServices
        /// весь сеанс, переинстанцируется при смене БД) — повторные EnsureTables пропускаются.</summary>
        private bool _ensured;

        public ModbusBlockPlannerService(string dbPath) => _dbPath = dbPath;

        private string ConnStr => DbProbe.ConnStrWithTimeout(_dbPath);

        /// <summary>Гарантия таблиц SCADA_MB_SETTINGS / SCADA_MB_SLAVE_RULES (идемпотентно).
        /// F45: после первого успешного вызова повторные — пропуск (окно F13 зовёт EnsureTables
        /// на каждом Load*; EnsureServiceTables перечисляет метаданные каталога — узкое место).</summary>
        public void EnsureTables()
        {
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return;
            if (_ensured) return;
            new TableCreator(_dbPath).EnsureServiceTables();
            _ensured = true;
        }

        // ================== Парсы M_-полей ==================

        /// <summary>F13: разбор M_SlaveIdMain (колонка E «Interface parameters») — многострочное
        /// значение вида «192.168.4.10(Default)↵255.255.255.0↵port 502»: первый IPv4-адрес →
        /// октеты, «port N» → порт (иначе defaultPort). Нечисловой фрагмент — null.</summary>
        // F111: split old combined endpoint text into IP / mask / port
        public static (string Ip, string Mask, string Port) ParseIpParts(string? text)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0) return ("", "", "");
            var ips = System.Text.RegularExpressions.Regex.Matches(s,
                @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}");
            string ip = ips.Count > 0 ? ips[0].Value : "";
            string mask = ips.Count > 1 ? ips[1].Value : "";
            var pm = System.Text.RegularExpressions.Regex.Match(s, @"port\s*(\d{1,5})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string port = pm.Success ? pm.Groups[1].Value : "";
            return (ip, mask, port);
        }

        // F111: parse clean IP + port into octets
        public static (int Ip1, int Ip2, int Ip3, int Ip4, int Port)? ParseEndpoint(string? ip, string? port, int defaultPort)
        {
            string s = (ip ?? "").Trim();
            if (s.Length == 0) return null;
            var m = System.Text.RegularExpressions.Regex.Match(s, @"(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})");
            if (!m.Success) return null;
            int o1 = int.Parse(m.Groups[1].Value);
            int o2 = int.Parse(m.Groups[2].Value);
            int o3 = int.Parse(m.Groups[3].Value);
            int o4 = int.Parse(m.Groups[4].Value);
            if (o1 > 255 || o2 > 255 || o3 > 255 || o4 > 255) return null;
            int pt = defaultPort;
            if (int.TryParse((port ?? "").Trim(), out int p) && p >= 1 && p <= 65535) pt = p;
            return (o1, o2, o3, o4, pt);
        }

        // F111: new columns first, legacy combined value as fallback
        public static (string Ip, string Mask, string Port) ResolveEndpointParts(
            string? ip, string? mask, string? port, string? legacy)
        {
            string ipT = (ip ?? "").Trim();
            string maskT = (mask ?? "").Trim();
            string portT = (port ?? "").Trim();
            if (ipT.Length == 0)
            {
                var l = ParseIpParts(legacy);
                if (ipT.Length == 0) ipT = l.Ip;
                if (maskT.Length == 0) maskT = l.Mask;
                if (portT.Length == 0) portT = l.Port;
            }
            return (ipT, maskT, portT);
        }

        public static (int Ip1, int Ip2, int Ip3, int Ip4, int Port)? ParseSlaveIdMain(string? text, int defaultPort)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0) return null;
            var m = Regex.Match(s, @"(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})");
            if (!m.Success) return null;
            int o1 = int.Parse(m.Groups[1].Value);
            int o2 = int.Parse(m.Groups[2].Value);
            int o3 = int.Parse(m.Groups[3].Value);
            int o4 = int.Parse(m.Groups[4].Value);
            if (o1 > 255 || o2 > 255 || o3 > 255 || o4 > 255) return null;
            int port = defaultPort;
            var pm = Regex.Match(s, @"port\s*(\d{1,5})", RegexOptions.IgnoreCase);
            if (pm.Success)
            {
                int p = int.Parse(pm.Groups[1].Value);
                if (p >= 1 && p <= 65535) port = p;
            }
            return (o1, o2, o3, o4, port);
        }

        /// <summary>F13: разбор M_Timeout («100ms»/«100»/«1000ms») → мс; нечисловой/пустой — null.</summary>
        public static int? ParseTimeoutMs(string? text)
        {
            var m = Regex.Match((text ?? "").Trim(), @"(\d{1,7})");
            if (!m.Success) return null;
            int v = int.Parse(m.Groups[1].Value);
            return v > 0 ? v : null;
        }

        /// <summary>F13: ширина значения в регистрах по M_DataType (BOOL/биты → 1 бит;
        /// 8/16-Bit → 1 регистр; 32-Bit → 2; 64-Bit → 4; неизвестный → 1).</summary>
        public static int GetRegisterWidth(string? dataType)
        {
            string s = (dataType ?? "").Trim();
            if (s.Length == 0) return 1;
            if (s.Contains("64")) return 4;
            if (s.Contains("32")) return 2;
            return 1;
        }

        /// <summary>F13: true — тип данных хранится по 1 биту на сигнал (BOOL) для FC01/02.</summary>
        public static bool IsBitDataType(string? dataType) =>
            (dataType ?? "").Trim().Equals("BOOL", StringComparison.OrdinalIgnoreCase);

        /// <summary>F13: нормализация M_FuncCode («02»/«2»/« 3 ») → int; не 01-16 → null.</summary>
        /// <summary>F13/F30: код функции из M_FuncCode («02»/« 03 »/«16» → 2/3/16); мусор/0 → null.
        /// F30: диапазон расширен до 23 — 22/23 распознаются и явно отклоняются предупреждением
        /// в BuildPlan (Mask/ReadWrite Register не поддерживаются планировщиком).</summary>
        public static int? NormalizeFuncCode(string? funcCode)
        {
            string s = (funcCode ?? "").Trim().TrimStart('0');
            if (s.Length == 0) s = "0";
            return int.TryParse(s, out int v) && v >= 1 && v <= 23 ? v : null;
        }

        /// <summary>F13: разбор начального адреса из M_Address («602», «0500», «12.3» → 12).</summary>
        public static int? ParseAddress(string? address)
        {
            string s = (address ?? "").Trim();
            if (s.Length == 0) return null;
            int dot = s.IndexOf('.');
            if (dot >= 0) s = s.Substring(0, dot); // «адрес.бит» → адрес
            return int.TryParse(s, out int v) && v >= 0 && v <= 65535 ? v : null;
        }

        // ================== Построение плана ==================

        /// <summary>F37: черновая точка плана — параметры запроса + Controller (Identification);
        /// Controller — ключ группировки пакетов: одна станция у разных контроллеров
        /// планируется раздельно (свои пакеты и своё адресное пространство).</summary>
        private readonly record struct RawPoint(int Ip1, int Ip2, int Ip3, int Ip4, int Port,
            int FuncCode, int Address, int Width, string PlcTag, string Station, int Timeout,
            string Tag, string DataType, string Typno, string Controller, IoPoint Point,
            // F68: резервный endpoint (M_SlaveIdBackup точки / IpReserve правила станции)
            bool HasRes, int ResIp1, int ResIp2, int ResIp3, int ResIp4, int ResPort);

        /// <summary>F13/F30: построить пакеты-запросы из точек таблицы. Отбираются точки с заполненной
        /// адресацией Modbus (M_PlcTag — как в F12); группировка: (Controller, F37) станция,
        /// IP из M_SlaveIdMain, порт,
        /// код функции — F30 в пакете всегда один M_FuncCode, чтение и запись не смешиваются);
        /// внутри группы — сортировка по M_Address и разбивка по политике
        /// settings.Policy с лимитом min(MaxCountRegisters/MaxCountBits — F20, лимит блока).
        /// F30: FC05/06/15/16 (запись) включаются в план — привязка DataIn[bайт];
        /// F56: FC05/06 пакетируются по адресному пространству (блок записи по документации
        /// пишет все регистры Address..Count), одинаковая адресация сигналов — одна точка.
        /// SlaveId — по правилу «станция → SlaveId».
        /// Имя блока мастера и привязки DataOut/DataIn считаются от имени мастера шаблона
        /// (ScadaTemplateXmlService.MasterNameFor).</summary>
        public MbPlanResult BuildPlan(IReadOnlyList<IoPoint> points,
            ScadaMbGenSettings settings, IReadOnlyList<MbSlaveIdRule> slaveRules,
            string? masterNameBase,
            IReadOnlyDictionary<string, string>? sizeByTypno = null)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            slaveRules ??= Array.Empty<MbSlaveIdRule>();
            var result = new MbPlanResult();

            // правила «станция → SlaveId» + параметры станции (F21: протокол) (IgnoreCase);
            // F37: точный ключ (Controller|Station) для правил с контроллером, отдельно —
            // универсальные правила без Controller (покрывают станцию всех контроллеров)
            var ruleByCs = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
            var ruleByStation = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in slaveRules)
            {
                if (string.IsNullOrWhiteSpace(r.Station)) continue;
                string stR = r.Station.Trim();
                string ctR = (r.Controller ?? "").Trim();
                string keyR = ctR + "|" + stR;
                if (!ruleByCs.ContainsKey(keyR)) ruleByCs[keyR] = r;
                if (ctR.Length == 0 && !ruleByStation.ContainsKey(stR)) ruleByStation[stR] = r;
            }

            // черновые точки запроса (Tag — тег IO_LIST, нужен для привязок M_BusBlock/M_BusDataOut)
            var raw = new List<RawPoint>();

            foreach (var p in points)
            {
                var mb = p.Modbus;
                if (mb == null || string.IsNullOrWhiteSpace(mb.PlcTag))
                {
                    result.SkippedNoAddressing++;
                    continue;
                }
                result.WithAddressing++;

                // F14: без Typno сигнал не участвует в генерации xml (пакеты + привязки)
                string typno = (p.Modbus?.MTypno ?? "").Trim(); // F124: Modbus — M_Typno
                if (typno.Length == 0)
                {
                    result.SkippedNoTypno++;
                    continue;
                }

                int? fc = NormalizeFuncCode(mb.FuncCode);
                if (fc == null) { result.SkippedBadFunc++; continue; }
                // F30: чтение 01-04, запись 05/06/15/16 — оба входят в план (запись → DataIn[]);
                // 22/23 и прочее за пределами 1-16 — неподдерживаемая функция
                bool isWriteFc = fc == 5 || fc == 6 || fc == 15 || fc == 16;
                if (!isWriteFc && (fc < 1 || fc > 4)) { result.SkippedBadFunc++; continue; }
                if (fc == 22 || fc == 23)
                {
                    result.SkippedBadFunc++;
                    result.Warnings.Add($"F30: {p.Tag}: функция {fc} (Mask/ReadWrite Register) " +
                        "не поддерживается планировщиком — точка пропущена");
                    continue;
                }

                int? addr = ParseAddress(mb.Address);
                if (addr == null) { result.SkippedBadAddress++; continue; }

                var partsMain = ResolveEndpointParts(mb.IpMain, mb.IpMaskMain, mb.IpPortMain, mb.SlaveIdMain);
                var ep = ParseEndpoint(partsMain.Ip, partsMain.Port, settings.DefaultPort);
                if (ep == null) { result.SkippedBadEndpoint++; continue; }

                bool isBitFunc = fc == 1 || fc == 2 || fc == 5 || fc == 15;
                // F33 (этап 6): размер переменной из правила Typno (Size) приоритетен над
                // M_DataType: 8/16bit → 1 регистр, 32bit → 2, 64bit → 4; битовые функции
                // всегда 1 адрес на точку (bit — каждый DataOut[i] = бит 0/1)
                int width;
                if (!isBitFunc && sizeByTypno != null &&
                    sizeByTypno.TryGetValue(typno, out var sizeVal) &&
                    MbTypnoMapRule.SizeRegisters(sizeVal) > 0)
                    width = MbTypnoMapRule.SizeRegisters(sizeVal);
                else
                    width = isBitFunc && IsBitDataType(mb.DataType) ? 1 : GetRegisterWidth(mb.DataType);

                string plcTag = mb.PlcTag.Trim();
                int comma = plcTag.IndexOf(',');
                if (comma >= 0) // несколько регистров через запятую — первый (как в F12)
                {
                    plcTag = plcTag.Substring(0, comma).Trim();
                    result.Warnings.Add($"F13: {p.Tag}: в M_PlcTag несколько значений через запятую — взят первый («{plcTag}»)");
                }

                int timeout = ParseTimeoutMs(mb.Timeout) ?? settings.DefaultTimeoutMs;
                string station = (mb.SlaveStation ?? "").Trim();
                string controller = (p.Identification.Controller ?? "").Trim(); // F37

                // F68: резервный IP — M_SlaveIdBackup точки; пусто — IpReserve правила
                // станции (SCADA_MB_SLAVE_RULES, автосбор из IO_LIST); порт — из текста
                // адреса, иначе порт main. Неразборчивый адрес — предупреждение, без twin.
                bool hasRes = false;
                int r1 = 0, r2 = 0, r3 = 0, r4 = 0, rPort = 0;
                (int Ip1, int Ip2, int Ip3, int Ip4, int Port)? rep = null;
                string backup = (mb.IpReserve ?? "").Trim();
                if (backup.Length == 0) backup = (mb.SlaveIdBackup ?? "").Trim();
                if (backup.Length > 0)
                {
                    var partsRes = ResolveEndpointParts(mb.IpReserve, mb.IpMaskReserve, mb.IpPortReserve, backup);
                    rep = ParseEndpoint(partsRes.Ip, partsRes.Port, ep.Value.Port);
                    if (rep == null)
                        result.Warnings.Add(
                            $"F68: {p.Tag}: M_SlaveIdBackup не содержит IP-адреса — резервный блок не создан");
                }
                else
                {
                    MbSlaveIdRule? rrule = null;
                    bool hasRule = (controller.Length > 0 &&
                                    ruleByCs.TryGetValue(controller + "|" + station, out rrule)) ||
                                   ruleByStation.TryGetValue(station, out rrule);
                    if (hasRule && (!string.IsNullOrWhiteSpace(rrule!.IpReserve) ||
                                    !string.IsNullOrWhiteSpace(rrule.LegacyIpReserve)))
                    {
                        var partsRule = ResolveEndpointParts(rrule.IpReserve, rrule.IpMaskReserve, rrule.IpPortReserve, rrule.LegacyIpReserve);
                        rep = ParseEndpoint(partsRule.Ip, partsRule.Port, ep.Value.Port);
                    }
                }
                if (rep != null)
                {
                    hasRes = true;
                    r1 = rep.Value.Ip1; r2 = rep.Value.Ip2;
                    r3 = rep.Value.Ip3; r4 = rep.Value.Ip4;
                    rPort = rep.Value.Port;
                }

                raw.Add(new RawPoint(ep.Value.Ip1, ep.Value.Ip2, ep.Value.Ip3, ep.Value.Ip4,
                    ep.Value.Port, fc.Value, addr.Value, width, plcTag, station, timeout,
                    (p.Tag ?? "").Trim(), (mb.DataType ?? "").Trim(), typno, controller, p,
                    hasRes, r1, r2, r3, r4, rPort));
            }

            // F33 (этап 4) + F37: группировка (Controller, станция, Typno, IP, порт, код функции)
            // — один пакет = один Typno; одна станция у разных контроллеров планируется
            // раздельно (свои пакеты и своё адресное пространство); порядок пакетов:
            // Typno → IP → порт → функция → адрес (внутри группы)
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reserveIpWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // F68
            int no = 0;
            foreach (var g in raw.GroupBy(r => (r.Controller, r.Station, r.Typno,
                                     r.Ip1, r.Ip2, r.Ip3, r.Ip4, r.Port, r.FuncCode))
                                 .OrderBy(g => g.Key.Typno, StringComparer.OrdinalIgnoreCase)
                                 .ThenBy(g => g.Key.Ip1).ThenBy(g => g.Key.Ip2)
                                 .ThenBy(g => g.Key.Ip3).ThenBy(g => g.Key.Ip4)
                                 .ThenBy(g => g.Key.Port).ThenBy(g => g.Key.FuncCode)
                                 .ThenBy(g => g.Key.Station, StringComparer.OrdinalIgnoreCase)
                                 .ThenBy(g => g.Key.Controller, StringComparer.OrdinalIgnoreCase))
            {
                var items = g.OrderBy(r => r.Address).ThenBy(r => r.PlcTag).ToList();
                // F56: несколько сигналов с одинаковой адресацией — ОДНА точка (по адресному
                // пространству с учётом типа данных, а не по числу сигналов): остаётся первый
                // попавшийся тег, Width — максимум по точкам адреса; все теги адреса —
                // в sharedByAddr (M_BusBlock/M_BusDataOut пишется каждому сигналу адреса)
                var sharedByAddr = new Dictionary<int, List<string>>();
                var dedupedItems = new List<RawPoint>();
                // F96: все точки адреса (ДО дедупликации F56) — колонки битовых объектов
                // data-шаблона (Bit_i ← M_Bit) ищутся по ВСЕМ строкам адреса: после F56
                // в pointByTag остаётся только первая точка адреса, из-за чего биты 0..15
                // кроме первого не находились и получали default FALSE
                var pointsByAddr = new Dictionary<int, List<IoPoint>>();
                foreach (var addrGroup in items.GroupBy(r => r.Address))
                {
                    var first = addrGroup.First();
                    int maxW = addrGroup.Max(r => r.Width);
                    if (maxW != first.Width) first = first with { Width = maxW };
                    var addrTags = addrGroup.Select(r => r.Tag)
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (addrTags.Count > 0) sharedByAddr[addrGroup.Key] = addrTags;
                    pointsByAddr[addrGroup.Key] = addrGroup.Select(r => r.Point).ToList();
                    if (addrGroup.Count() > 1)
                        result.DedupedSignals += addrGroup.Count() - 1;
                    dedupedItems.Add(first);
                }
                items = dedupedItems;
                int gfc = g.Key.FuncCode;
                bool isBitFunc = gfc == 1 || gfc == 2 || gfc == 5 || gfc == 15;
                // F20: раздельные лимиты — FC01/02/05/15 (бит) по MaxCountBits, FC03/04/06/16
                // (регистры) по MaxCountRegisters; каждый дополнительно ограничен константой блока
                // (246 бит / 123 регистра); < 1 — без ограничения пользователя (= константа).
                int blockLimit = isBitFunc ? MaxBits : MaxRegisters;
                int userLimit = isBitFunc ? settings.MaxCountBits : settings.MaxCountRegisters;
                int limit = Math.Min(userLimit, blockLimit);
                if (limit < 1) limit = blockLimit;
                // F56: FC05/FC06 — пакет по адресному пространству (бывш. «ровно 1 операция
                // на запрос»): блок записи пишет все регистры Address..Count, соседние адреса
                // объектов остаются в одном пакете/блоке мастера — как при чтении FC03
                int groupTimeout = items.Min(r => r.Timeout);
                if (items.Any(r => r.Timeout != groupTimeout))
                    result.Warnings.Add(
                        $"F13: {items[0].Ip1}.{items[0].Ip2}.{items[0].Ip3}.{items[0].Ip4}: " +
                        $"разные таймауты в группе — взят минимальный ({groupTimeout} мс)");

                string station = items.First(r => r.Station.Length > 0).Station;
                string controller = (items.Where(r => r.Controller.Length > 0)
                    .Select(r => r.Controller).FirstOrDefault() ?? "").Trim(); // F37
                // F21/F37: SlaveId и протокол станции — из правила SCADA_MB_SLAVE_RULES;
                // точное правило (Controller|Station) приоритетнее универсального без Controller
                MbSlaveIdRule? srule;
                bool hasRule = (controller.Length > 0 && ruleByCs.TryGetValue(controller + "|" + station, out srule))
                               || ruleByStation.TryGetValue(station, out srule);
                int slaveId = hasRule ? Math.Clamp(srule!.SlaveId, 1, 255) : settings.DefaultSlaveId;
                string protocol = hasRule && !string.IsNullOrWhiteSpace(srule!.Protocol)
                    ? NormalizeProtocol(srule.Protocol) : "TCP";

                foreach (var (start, count, members) in PackItems(items, settings.Policy, limit, isBitFunc, result,
                    Math.Max(0, settings.MaxGap)))
                {
                    no++;
                    // F23/F24: IoPoint первой точки пакета — колонки IO_LIST (токены/маппинг)
                    var pointByTag = new Dictionary<string, IoPoint>(StringComparer.OrdinalIgnoreCase);
                    foreach (var i in items)
                        if (!pointByTag.ContainsKey(i.Tag)) pointByTag[i.Tag] = i.Point;
                    IoPoint firstPoint = pointByTag.TryGetValue(members[0].Tag, out var fp) ? fp : items[0].Point;
                    var packet = new MbPacketPlan
                    {
                        No = no,
                        Station = station,
                        Controller = controller, // F37
                        Ip1 = g.Key.Ip1, Ip2 = g.Key.Ip2, Ip3 = g.Key.Ip3, Ip4 = g.Key.Ip4,
                        Port = g.Key.Port,
                        SlaveId = slaveId,
                        Protocol = protocol,
                        FuncCode = g.Key.FuncCode,
                        Address = start,
                        AddressInput = ScadaTemplateXmlService.FormatBlockAddress(
                            start, g.Key.FuncCode, settings.FormatAddress),
                        Count = count,
                        TimeoutMs = groupTimeout,
                        FirstTag = members[0].PlcTag,
                        // F23/F24: колонки IO_LIST первой точки пакета — источник токенов
                        // {ИмяКолонки} в именах и маппинга переменных шаблона
                        ColumnValues = ColumnValuesOf(firstPoint)
                    };
                    int wBeforeName = result.Warnings.Count; // F69
                    packet.MasterName = MakeUniqueName(
                        ScadaTemplateXmlService.ApplyBlockNamePattern(
                            ScadaTemplateXmlService.SelectBlockNamePattern(
                                settings, masterNameBase),
                            packet, masterNameBase, result.Warnings), usedNames);
                    if (result.Warnings.Count > wBeforeName) packet.NameRenamed = true;

                    // F13.1: тип точки по тегу (M_DataType) — выбор эталона цепочки привязки
                    var dtByTag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var i in items)
                        if (!dtByTag.ContainsKey(i.Tag)) dtByTag[i.Tag] = i.DataType;
                    // F14: Typno точки по тегу — ключ сопоставления SCADA_TYPNO_MAP
                    var typnoByTag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var i in items)
                        if (!typnoByTag.ContainsKey(i.Tag)) typnoByTag[i.Tag] = i.Typno;

                    foreach (var m in members)
                    {
                        packet.Tags.Add(m.PlcTag);
                        // смещение в адресации пакета: FC03/04/06/16 — регистры, FC01/02/05/15 — биты
                        int offset = m.Address - start;
                        // F30: чтение → DataOut[байт], запись → DataIn[байт] (одинаковый байтовый
                        // индекс); M_BusDataOut в IO_LIST хранит путь независимо от направления
                        string exprField = packet.IsWrite ? "DataIn" : "DataOut";
                        packet.Bindings.Add(new MbBinding
                        {
                            Tag = m.Tag,
                            Address = m.Address,
                            Offset = offset,
                            BlockName = packet.MasterName,
                            Packet = packet, // F61: мастер-detail превью (фильтр/колонки «Привязки DataOut»)
                            // F18/F33: индекс по DataOutByteIndex: регистр → байт (2 на
                            // регистр), бит — адрес в пределах пакета (каждый dataOut — bool)
                            DataOutExpr = $"{packet.MasterName}.{exprField}[{DataOutByteIndex(offset, packet.IsBit)}]",
                            IsWrite = packet.IsWrite, // F30
                            Width = Math.Max(1, m.Width),
                            DataType = dtByTag.TryGetValue(m.Tag, out var dt) ? dt : "",
                            Typno = typnoByTag.TryGetValue(m.Tag, out var tn) ? tn : "",
                            // F35: колонки IO_LIST СВОЕЙ точки — пер-точечный маппинг
                            // «Объекты data-шаблонов» (M_Marka адреса 579 ≠ M_Marka 580)
                            ColumnValues = pointByTag.TryGetValue(m.Tag, out var bpt)
                                ? ColumnValuesOf(bpt)
                                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        });
                    }
                    // F56: сигналы того же адреса (одна точка адресного пространства) —
                    // тот же путь привязки: каждый сигнал адреса получает M_BusBlock/M_BusDataOut
                    foreach (var bnd in packet.Bindings)
                        if (sharedByAddr.TryGetValue(bnd.Address, out var shTags))
                            foreach (var shTag in shTags)
                                if (!string.Equals(shTag, bnd.Tag, StringComparison.OrdinalIgnoreCase))
                                    bnd.SharedTags.Add(shTag);
                    // F75/F96: колонки ВСЕХ точек адреса (включая строку привязки) -
                    // источник значений битовых объектов data-шаблона (Bit_i по M_Bit);
                    // F96: берём из pointsByAddr (все строки адреса до дедупликации F56),
                    // а не из pointByTag — там после F56 только первая точка адреса
                    foreach (var bnd in packet.Bindings)
                        if (pointsByAddr.TryGetValue(bnd.Address, out var pts75))
                            foreach (var pt75 in pts75)
                            {
                                var c75 = ColumnValuesOf(pt75);
                                if (c75.Count > 0) bnd.SharedColumns.Add(c75);
                            }
                    result.Packets.Add(packet);
                    AddReserveTwin(packet, items); // F68: twin с резервным IP сразу за main
                    // F71: резервная привязка main-пакета для превью F13 — имя и путь
                    // reserve-блока с тем же байтовым индексом, что у main
                    if (packet.ReserveTwin != null)
                    {
                        var resName = packet.ReserveTwin.MasterName;
                        foreach (var bnd in packet.Bindings)
                        {
                            bnd.ReserveBlockName = resName;
                            bnd.ReserveDataOutExpr =
                                $"{resName}.{(packet.IsWrite ? "DataIn" : "DataOut")}[{DataOutByteIndex(bnd.Offset, packet.IsBit)}]";
                        }
                    }
                }
            }
            // F56: сигналы, схлопнутые по одинаковой адресации (одна точка — первый тег)
            if (result.DedupedSignals > 0)
                result.Warnings.Add($"F56: сигналов с повторяющейся адресацией учтено как " +
                    $"одна точка: {result.DedupedSignals} (в привязке — первый тег)");
            // F68: резервный twin-пакет main-пакета — идентичная адресация (SlaveId,
            // FuncCode, Address, Count, Timeout, привязки), но резервный IP/порт
            // (M_SlaveIdBackup точки / IpReserve правила станции) и отдельное имя блока
            // (BlockNamePatternReserve, пусто — имя main + «_reserve»). Twin добавляется
            // в план сразу за main-пакетом; RTU-станции резерва не имеют (нет IP).
            void AddReserveTwin(MbPacketPlan mainPkt, List<RawPoint> group)
            {
                if (mainPkt.IsRtu) return;
                var rp = group.FirstOrDefault(r => r.HasRes);
                if (!rp.HasRes) return;

                // F133: признак резервирования станции (SCADA_MB_SLAVE_RULES.Reserve) —
                // резервные IP есть, но резервирование отключено: пара main+RESERVE не создаётся
                string ctrlKey = mainPkt.Controller ?? "";
                MbSlaveIdRule? rrule;
                bool hasRule133 = (ctrlKey.Length > 0 &&
                                   ruleByCs.TryGetValue(ctrlKey + "|" + mainPkt.Station, out rrule)) ||
                                  ruleByStation.TryGetValue(mainPkt.Station, out rrule);
                if (hasRule133 && !rrule!.Reserve)
                {
                    if (reserveIpWarned.Add("off|" + ctrlKey + "|" + mainPkt.Station))
                        result.Warnings.Add($"F133: {mainPkt.Station}: резервирование отключено " +
                            "(признак «Резерв. master» в SCADA_MB_SLAVE_RULES) — резервный " +
                            "мастер-блок не создаётся, хотя резервный IP заполнен");
                    return;
                }

                // консистентность резервных IP точек группы (станция должна иметь один
                // reserve IP) — предупреждение один раз на группу, берётся первый
                foreach (var r in group)
                    if (r.HasRes && (r.ResIp1 != rp.ResIp1 || r.ResIp2 != rp.ResIp2 ||
                                     r.ResIp3 != rp.ResIp3 || r.ResIp4 != rp.ResIp4 ||
                                     r.ResPort != rp.ResPort))
                    {
                        string keyW = "diff|" + mainPkt.Controller + "|" + mainPkt.Station;
                        if (reserveIpWarned.Add(keyW))
                            result.Warnings.Add(
                                $"F68: {mainPkt.Station}: у точек группы разные резервные IP — " +
                                $"взят {rp.ResIp1}.{rp.ResIp2}.{rp.ResIp3}.{rp.ResIp4}:{rp.ResPort}");
                        break;
                    }

                // reserve IP совпадает с main — второй блок бессмыслен
                if (rp.ResIp1 == mainPkt.Ip1 && rp.ResIp2 == mainPkt.Ip2 &&
                    rp.ResIp3 == mainPkt.Ip3 && rp.ResIp4 == mainPkt.Ip4 &&
                    rp.ResPort == mainPkt.Port)
                {
                    if (reserveIpWarned.Add("same|" + mainPkt.Controller + "|" + mainPkt.Station))
                        result.Warnings.Add(
                            $"F68: {mainPkt.Station}: резервный IP совпадает с main " +
                            $"({mainPkt.Endpoint}) — резервный блок не создан");
                    return;
                }

                no++;
                var twin = new MbPacketPlan
                {
                    No = no,
                    Station = mainPkt.Station,
                    Controller = ctrlKey, // F133: тот же контроллер (см. проверку резервирования выше)
                    Ip1 = rp.ResIp1, Ip2 = rp.ResIp2, Ip3 = rp.ResIp3, Ip4 = rp.ResIp4,
                    Port = rp.ResPort,
                    SlaveId = mainPkt.SlaveId,
                    Protocol = mainPkt.Protocol,
                    FuncCode = mainPkt.FuncCode,
                    Address = mainPkt.Address,
                    AddressInput = mainPkt.AddressInput,
                    Count = mainPkt.Count,
                    TimeoutMs = mainPkt.TimeoutMs,
                    FirstTag = mainPkt.FirstTag,
                    ColumnValues = mainPkt.ColumnValues, // F24: те же токены колонок
                    IsReserve = true
                };
                // имя: BlockNamePatternReserve (токены, {Ip} — резервный IP), пусто —
                // историческое имя main-блока + «_reserve»; уникальность — общий usedNames
                string resPat = (settings.BlockNamePatternReserve ?? "").Trim();
                int wBeforeRes = result.Warnings.Count; // F69
                string resName = resPat.Length > 0
                    ? ScadaTemplateXmlService.ApplyBlockNamePattern(resPat, twin,
                        masterNameBase, result.Warnings, "имя блока reserve")
                    : mainPkt.MasterName + "_reserve";
                twin.MasterName = MakeUniqueName(resName, usedNames);
                if (result.Warnings.Count > wBeforeRes) twin.NameRenamed = true;

                // привязки — копия main-привязок с именем резервного блока (пути
                // {Reserve}.DataOut/DataIn[байт] — байтовый индекс тот же, адресация
                // идентична)
                foreach (var b in mainPkt.Bindings)
                {
                    var tb = new MbBinding
                    {
                        Tag = b.Tag,
                        Address = b.Address,
                        Offset = b.Offset,
                        BlockName = twin.MasterName,
                        Packet = twin, // F61: мастер-detail превью
                        DataOutExpr = $"{twin.MasterName}." +
                            $"{(b.IsWrite ? "DataIn" : "DataOut")}" +
                            $"[{DataOutByteIndex(b.Offset, mainPkt.IsBit)}]",
                        IsWrite = b.IsWrite,
                        Width = b.Width,
                        DataType = b.DataType,
                        Typno = b.Typno,
                        ColumnValues = b.ColumnValues
                    };
                    foreach (var sh in b.SharedTags) tb.SharedTags.Add(sh);
                    foreach (var sc75 in b.SharedColumns) tb.SharedColumns.Add(sc75);
                    twin.Bindings.Add(tb);
                }
                mainPkt.ReserveTwin = twin;
                result.Packets.Add(twin);
                result.ReservePackets++;
            }

            // F14: обобщённое предупреждение по точкам без Typno (не в пакетах и не в привязках)
            if (result.SkippedNoTypno > 0)
                result.Warnings.Add(
                    $"F14: точек с адресацией без Typno — {result.SkippedNoTypno}: " +
                    "сигнал не участвует в генерации xml (заполните колонку Typno)");
            return result;
        }

        /// <summary>F13: разбивка отсортированного по адресу списка на пакеты по политике.
        /// Возвращает (начальный адрес, покрывающий Count, участники).</summary>
        private static List<(int Start, int Count, List<(int Address, int Width, string PlcTag, string Tag)> Members)>
            PackItems(List<RawPoint> items,
            MbPacketPolicy policy, int limit, bool isBitFunc, MbPlanResult result, int maxGap)
        {
            var packets = new List<(int Start, int Count, List<(int Address, int Width, string PlcTag, string Tag)> Members)>();

            switch (policy)
            {
                case MbPacketPolicy.FixedSize:
                {
                    // фиксированные пакеты по limit адресов подряд от начального адреса группы
                    int start0 = items[0].Address;
                    int end0 = items[items.Count - 1].Address;
                    for (int s = start0; s <= end0; s += limit)
                    {
                        int e = Math.Min(s + limit - 1, end0);
                        var inPacket = items.Where(i => i.Address >= s && i.Address <= e).ToList();
                        if (inPacket.Count == 0) continue;
                        var members = inPacket.Select(i => (i.Address, i.Width, i.PlcTag, i.Tag)).ToList();
                        packets.Add((s, e - s + 1, members));
                    }
                    break;
                }
                case MbPacketPolicy.Cover:
                {
                    // одно поле min..max, пока покрытие ≤ лимита (прорехи читаются вхолостую)
                    int start = items[0].Address;
                    int maxEnd = items[0].Address + items[0].Width - 1;
                    var members = new List<(int Address, int Width, string PlcTag, string Tag)> { (items[0].Address, items[0].Width, items[0].PlcTag, items[0].Tag) };
                    for (int i = 1; i < items.Count; i++)
                    {
                        int newEnd = Math.Max(maxEnd, items[i].Address + items[i].Width - 1);
                        if (newEnd - start + 1 > limit)
                        {
                            packets.Add((start, maxEnd - start + 1, members));
                            start = items[i].Address;
                            newEnd = items[i].Address + items[i].Width - 1;
                            members = new List<(int Address, int Width, string PlcTag, string Tag)>();
                        }
                        maxEnd = newEnd;
                        members.Add((items[i].Address, items[i].Width, items[i].PlcTag, items[i].Tag));
                    }
                    if (members.Count > 0)
                        packets.Add((start, maxEnd - start + 1, members));
                    break;
                }
                default: // Contiguous — разрыв адресов → новый блок
                {
                    int start = items[0].Address;
                    int maxEnd = items[0].Address + items[0].Width - 1;
                    var members = new List<(int Address, int Width, string PlcTag, string Tag)> { (items[0].Address, items[0].Width, items[0].PlcTag, items[0].Tag) };
                    for (int i = 1; i < items.Count; i++)
                    {
                        bool contiguous = items[i].Address <= maxEnd + 1;
                        int newEnd = Math.Max(maxEnd, items[i].Address + items[i].Width - 1);
                        if (!contiguous || newEnd - start + 1 > limit)
                        {
                            packets.Add((start, maxEnd - start + 1, members));
                            start = items[i].Address;
                            newEnd = items[i].Address + items[i].Width - 1;
                            members = new List<(int Address, int Width, string PlcTag, string Tag)>();
                        }
                        maxEnd = newEnd;
                        members.Add((items[i].Address, items[i].Width, items[i].PlcTag, items[i].Tag));
                    }
                    if (members.Count > 0)
                        packets.Add((start, maxEnd - start + 1, members));
                    break;
                }
                case MbPacketPolicy.Gap:
                {
                    // F13.1: как Contiguous, но прореха ≤ maxGap остаётся в пакете
                    // (читается вхолостую); больше maxGap → новый блок
                    int start = items[0].Address;
                    int maxEnd = items[0].Address + items[0].Width - 1;
                    var members = new List<(int Address, int Width, string PlcTag, string Tag)> { (items[0].Address, items[0].Width, items[0].PlcTag, items[0].Tag) };
                    for (int i = 1; i < items.Count; i++)
                    {
                        bool close = items[i].Address <= maxEnd + 1 + maxGap;
                        int newEnd = Math.Max(maxEnd, items[i].Address + items[i].Width - 1);
                        if (!close || newEnd - start + 1 > limit)
                        {
                            packets.Add((start, maxEnd - start + 1, members));
                            start = items[i].Address;
                            newEnd = items[i].Address + items[i].Width - 1;
                            members = new List<(int Address, int Width, string PlcTag, string Tag)>();
                        }
                        maxEnd = newEnd;
                        members.Add((items[i].Address, items[i].Width, items[i].PlcTag, items[i].Tag));
                    }
                    if (members.Count > 0)
                        packets.Add((start, maxEnd - start + 1, members));
                    break;
                }
            }

            // контроль лимита протокола (не должно случиться при корректном limit)
            foreach (var p in packets)
                if (p.Item2 > (isBitFunc ? MaxBits : MaxRegisters))
                    result.Warnings.Add($"F13: пакет Address={p.Item1} Count={p.Item2} превышает лимит блока");

            return packets;
        }

        /// <summary>F13: уникальное имя в пределах POU (коллизия → суффикс _2, _3, …).</summary>
        public static string MakeUniqueName(string name, HashSet<string> used)
        {
            string baseName = string.IsNullOrEmpty(name) ? "MB_OBJ" : name;
            string candidate = baseName;
            int n = 1;
            while (!used.Add(candidate))
            {
                n++;
                candidate = $"{baseName}_{n}";
            }
            return candidate;
        }

        // ================== Персист настроек и правил ==================

        /// <summary>F13: ключи настроек в SCADA_MB_SETTINGS (Name/Value). Структура/имена схемы —
        /// из XML-шаблона; устаревшие ключи (PouName/MasterPrefix/…) при сохранении удаляются.</summary>
        public static readonly string[] SettingKeys =
        {
            "Policy", "MaxCountRegisters", "MaxCountBits", "MaxGap", "DefaultPort", "DefaultSlaveId", "DefaultTimeoutMs",
            // F108: TemplateMode/TemplateFilePath/DataOutTemplateMode/DataOutTemplateFilePath убраны —
            // шаблоны только из БД, внешние пути в настройках не хранятся
            "MasterTcpTemplateName", "MasterRtuTemplateName",
            "BlockNamePattern",
            "BlockNamePatternRtu", "FormatAddress",
            // F135: DataOutTemplateName удалён — основной data-шаблон больше не выбирается,
            // шаблон привязок задаётся правилом «Typno → шаблон привязок» (SCADA_TYPNO_MAP)
            "BlockNamePatternReserve", // F68: имя резервного (reserve) блока мастера TCP
            "BlockTokenReserve", // F69: токен reserve-блока в шаблонах (подмена имён)
            "PouNamePattern", "DataOutPouNamePattern",
            "BaseT11Id", "BaseCardId", "ColumnsPerRow", "RowStep", "ColumnStep",
            "DataChainGap", "PouCommentPattern", "DataOutPouCommentPattern", // F61
            "DataPacketGap", // F63: зазор между пакетами чанка на одном POU
            "DataChainStep", // F64: шаг цепочки data (0 = естественный шаг шаблона)
            "RemoveUnboundBitObjects", // F105: удалять непривязанные битовые объекты (false)
            "LogicByControllerOnly" // F119.8: логика (Tagname) — 1 файл на контроллер
        };

        /// <summary>F13: устаревшие ключи SCADA_MB_SETTINGS (были в F13 v1 до шаблонной генерации);
        /// удаляются при сохранении настроек. F108: + пути/режимы шаблонов — внешние файлы
        /// при генерации не используются, ключи вычищаются из старых БД.</summary>
        public static readonly string[] ObsoleteSettingKeys =
        {
            "PulsePeriodMs", "TimeoutTagName", "PouName", "MasterPrefix", "ArrayPrefix",
            "NoLinkPrefix", "PouId", "PouNum", "ControllerTypeName", "ControllerId",
            "ResourceId", "ShowTitles",
            "MaxCount", // F20: единый лимит заменён на MaxCountRegisters/MaxCountBits — удаляется при сохранении
            "TemplateMode", "TemplateFilePath", // F108: шаблоны только из БД
            "DataOutTemplateMode", "DataOutTemplateFilePath", // F108
            "DataOutTemplateName" // F135: «основной data-шаблон» удалён — шаблон из правил Typno
        };

        /// <summary>F13: загрузить настройки генерации из SCADA_MB_SETTINGS
        /// (нет таблицы/нет значения — defaults).</summary>
        public ScadaMbGenSettings LoadSettings()
        {
            var s = new ScadaMbGenSettings();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(_dbPath) && File.Exists(_dbPath))
            {
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        using var cn = new OleDbConnection(ConnStr);
                        cn.Open();
                        using var cmd = new OleDbCommand(
                            $"SELECT [Name], [Value] FROM [{Schema.ScadaMbSettingsTable}]", cn);
                        cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                        using var rd = cmd.ExecuteReader();
                        while (rd.Read())
                        {
                            string key = rd.IsDBNull(0) ? "" : rd.GetString(0);
                            if (key.Length > 0) values[key] = rd.IsDBNull(1) ? "" : rd.GetString(1);
                        }
                        break;
                    }
                    catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                    {
                        System.Threading.Thread.Sleep(300 * attempt);
                    }
                }
            }
            if (values.TryGetValue("Policy", out var pol) && Enum.TryParse(pol, true, out MbPacketPolicy pp))
                s.Policy = pp;
            // F20: раздельные лимиты; миграция старых баз — единый ключ MaxCount применяется
            // к обоим лимитам, только когда новые ключи ещё не записаны.
            int mcrv = 0, mcbv = 0;
            bool hasMcR = values.TryGetValue("MaxCountRegisters", out var mcr) && int.TryParse(mcr, out mcrv);
            bool hasMcB = values.TryGetValue("MaxCountBits", out var mcb) && int.TryParse(mcb, out mcbv);
            if (hasMcR) s.MaxCountRegisters = mcrv;
            if (hasMcB) s.MaxCountBits = mcbv;
            if (!hasMcR && !hasMcB && values.TryGetValue("MaxCount", out var mc) && int.TryParse(mc, out int mcv))
            { s.MaxCountRegisters = mcv; s.MaxCountBits = mcv; }
            if (values.TryGetValue("DefaultPort", out var dp) && int.TryParse(dp, out int dpv)) s.DefaultPort = dpv;
            if (values.TryGetValue("DefaultSlaveId", out var ds) && int.TryParse(ds, out int dsv)) s.DefaultSlaveId = dsv;
            if (values.TryGetValue("DefaultTimeoutMs", out var dt) && int.TryParse(dt, out int dtv)) s.DefaultTimeoutMs = dtv;
            // F108: TemplateMode/TemplateFilePath/DataOutTemplateMode/DataOutTemplateFilePath
            // больше не читаются — шаблоны берутся только из БД/редактора
            if (values.TryGetValue("MasterTcpTemplateName", out var mtc)) s.MasterTcpTemplateName = mtc;
            if (values.TryGetValue("MasterRtuTemplateName", out var mtr)) s.MasterRtuTemplateName = mtr;
            if (values.TryGetValue("MaxGap", out var mg) && int.TryParse(mg, out int mgv)) s.MaxGap = mgv;
            // F135: DataOutTemplateName не читается — шаблон привязок задаётся правилами Typno
            if (values.TryGetValue("BlockNamePattern", out var bnp)) s.BlockNamePattern = bnp;
            if (values.TryGetValue("BlockNamePatternRtu", out var bnr)) s.BlockNamePatternRtu = bnr;
            if (values.TryGetValue("BlockNamePatternReserve", out var bnres)) // F68
                s.BlockNamePatternReserve = bnres;
            if (values.TryGetValue("BlockTokenReserve", out var btok)) // F69
                s.BlockTokenReserve = btok;
            if (values.TryGetValue("PouNamePattern", out var pnp)) s.PouNamePattern = pnp;
            if (values.TryGetValue("DataOutPouNamePattern", out var dopp)) s.DataOutPouNamePattern = dopp;
            if (values.TryGetValue("FormatAddress", out var fa) &&
                bool.TryParse(fa, out bool fav)) s.FormatAddress = fav;
            if (values.TryGetValue("SplitByControllerStation", out var sbcs) && // F37
                bool.TryParse(sbcs, out bool sbcsv)) s.SplitByControllerStation = sbcsv;
            if (values.TryGetValue("BaseT11Id", out var bt) && int.TryParse(bt, out int btv)) s.BaseT11Id = btv;
            if (values.TryGetValue("BaseCardId", out var bc) && int.TryParse(bc, out int bcv)) s.BaseCardId = bcv;
            if (values.TryGetValue("ColumnsPerRow", out var cpr) && int.TryParse(cpr, out int cprv)) s.ColumnsPerRow = cprv;
            if (values.TryGetValue("RowStep", out var rs) && int.TryParse(rs, out int rsv)) s.RowStep = rsv;
            if (values.TryGetValue("ColumnStep", out var cs) && int.TryParse(cs, out int csv)) s.ColumnStep = csv;
            if (values.TryGetValue("DataPacketsPerPage", out var dpp) && // F38
                int.TryParse(dpp, out int dppv)) s.DataPacketsPerPage = dppv;
            if (values.TryGetValue("DataChainGap", out var dcg) && // F61
                int.TryParse(dcg, out int dcgv)) s.DataChainGap = dcgv;
            if (values.TryGetValue("DataPacketGap", out var dpg) && // F63
                int.TryParse(dpg, out int dpgv)) s.DataPacketGap = dpgv;
            if (values.TryGetValue("DataChainStep", out var dcs) && // F64
                int.TryParse(dcs, out int dcsv)) s.DataChainStep = dcsv;
            if (values.TryGetValue("RemoveUnboundBitObjects", out var rub) && // F105
                bool.TryParse(rub, out bool rubv)) s.RemoveUnboundBitObjects = rubv;
            if (values.TryGetValue("LogicByControllerOnly", out var lbc) && // F119.8
                bool.TryParse(lbc, out bool lbcv)) s.LogicByControllerOnly = lbcv;
            if (values.TryGetValue("PouCommentPattern", out var pcp)) s.PouCommentPattern = pcp; // F61
            if (values.TryGetValue("DataOutPouCommentPattern", out var dopc)) // F61
                s.DataOutPouCommentPattern = dopc;
            return s;
        }

        /// <summary>F13: сохранить настройки в SCADA_MB_SETTINGS (полная замена ключей SettingKeys).</summary>
        public void SaveSettings(ScadaMbGenSettings s)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            EnsureTables();
            var pairs = new List<(string Key, string Value)>
            {
                ("Policy", s.Policy.ToString()),
                ("MaxCountRegisters", s.MaxCountRegisters.ToString()),
                ("MaxCountBits", s.MaxCountBits.ToString()),
                ("DefaultPort", s.DefaultPort.ToString()),
                ("DefaultSlaveId", s.DefaultSlaveId.ToString()),
                ("DefaultTimeoutMs", s.DefaultTimeoutMs.ToString()),
                // F108: ключи путей/режимов шаблонов не пишутся (в ObsoleteSettingKeys —
                // удалятся из старых БД при первом сохранении настроек)
                ("MasterTcpTemplateName", s.MasterTcpTemplateName ?? ""),
                ("MasterRtuTemplateName", s.MasterRtuTemplateName ?? ""),
                ("MaxGap", s.MaxGap.ToString()),
                // F135: DataOutTemplateName не пишется (в ObsoleteSettingKeys)
                ("BlockNamePattern", s.BlockNamePattern ?? ""),
                ("BlockNamePatternRtu", s.BlockNamePatternRtu ?? ""),
                ("BlockNamePatternReserve", s.BlockNamePatternReserve ?? ""), // F68
                ("BlockTokenReserve", s.BlockTokenReserve ?? ""), // F69
                ("PouNamePattern", s.PouNamePattern ?? ""),
                ("DataOutPouNamePattern", s.DataOutPouNamePattern ?? ""),
                ("FormatAddress", s.FormatAddress ? "True" : "False"),
                ("SplitByControllerStation", s.SplitByControllerStation ? "True" : "False"), // F37
                ("DataPacketsPerPage", Math.Max(1, s.DataPacketsPerPage).ToString()), // F38
                ("DataChainGap", Math.Max(0, s.DataChainGap).ToString()), // F61: зазор цепочек data
                ("DataPacketGap", Math.Max(0, s.DataPacketGap).ToString()), // F63: зазор пакетов чанка
                ("DataChainStep", Math.Max(0, s.DataChainStep).ToString()), // F64: шаг цепочки data
                ("RemoveUnboundBitObjects", s.RemoveUnboundBitObjects ? "True" : "False"), // F105
                ("LogicByControllerOnly", s.LogicByControllerOnly ? "True" : "False"), // F119.8
                ("PouCommentPattern", s.PouCommentPattern ?? ""), // F61
                ("DataOutPouCommentPattern", s.DataOutPouCommentPattern ?? ""), // F61
                ("BaseT11Id", s.BaseT11Id.ToString()),
                ("BaseCardId", s.BaseCardId.ToString()),
                ("ColumnsPerRow", s.ColumnsPerRow.ToString()),
                ("RowStep", s.RowStep.ToString()),
                ("ColumnStep", s.ColumnStep.ToString())
            };
            for (int attempt = 1; ; attempt++)
            {
                try { SaveSettingsOnce(pairs); return; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private void SaveSettingsOnce(List<(string Key, string Value)> pairs)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaMbSettingsTable}]", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    del.ExecuteNonQuery();
                }
                using var ins = new OleDbCommand(
                    $"INSERT INTO [{Schema.ScadaMbSettingsTable}] ([Name], [Value]) VALUES (?, ?)", cn, tr);
                ins.CommandTimeout = DbProbe.TimeoutSeconds;
                foreach (var (key, value) in pairs)
                {
                    ins.Parameters.Clear();
                    OleDbArgs.Add(ins, key);
                    OleDbArgs.Add(ins, value);
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F13: загрузить правила «станция → SlaveId» из SCADA_MB_SLAVE_RULES (по Station).</summary>
        public List<MbSlaveIdRule> LoadSlaveRules()
        {
            var list = new List<MbSlaveIdRule>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT ID, [Controller], [Station], [SlaveId], [IpMain], [IpReserve],
                                   [M_IP_Main], [M_IP_Reserve], [M_IP_Mask_Main], [M_IP_Mask_Reserve],
                                   [M_IP_Port_Main], [M_IP_Port_Reserve], [Protocol], [Speed],
                                   [Parity], [StopBit], [DataBit], [Reverse], [Timeout], [MaxLength],
                                   [MasterTemplate], [Generate], [Reserve]
                            FROM [{Schema.ScadaMbSlaveRulesTable}] ORDER BY ID", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                    {
                        var r = new MbSlaveIdRule
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Controller = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Station = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            SlaveId = rd.IsDBNull(3) ? 1 : Convert.ToInt32(rd.GetValue(3)),
                            LegacyIpMain = rd.IsDBNull(4) ? "" : rd.GetString(4),
                            LegacyIpReserve = rd.IsDBNull(5) ? "" : rd.GetString(5),
                            IpMain = rd.IsDBNull(6) ? "" : rd.GetString(6),
                            IpReserve = rd.IsDBNull(7) ? "" : rd.GetString(7),
                            IpMaskMain = rd.IsDBNull(8) ? "" : rd.GetString(8),
                            IpMaskReserve = rd.IsDBNull(9) ? "" : rd.GetString(9),
                            IpPortMain = rd.IsDBNull(10) ? "" : rd.GetString(10),
                            IpPortReserve = rd.IsDBNull(11) ? "" : rd.GetString(11),
                            Protocol = rd.IsDBNull(12) ? "" : rd.GetString(12),
                            Speed = rd.IsDBNull(13) ? "" : rd.GetString(13),
                            Parity = !rd.IsDBNull(14) && Convert.ToBoolean(rd.GetValue(14)),
                            StopBit = rd.IsDBNull(15) ? 1 : Convert.ToInt32(rd.GetValue(15)),
                            DataBit = rd.IsDBNull(16) ? 8 : Convert.ToInt32(rd.GetValue(16)),
                            Reverse = !rd.IsDBNull(17) && Convert.ToBoolean(rd.GetValue(17)),
                            Timeout = rd.IsDBNull(18) ? 0 : Convert.ToInt32(rd.GetValue(18)),
                            MaxLength = rd.IsDBNull(19) ? 0 : Convert.ToInt32(rd.GetValue(19)),
                            MasterTemplate = rd.IsDBNull(20) ? "" : rd.GetString(20),
                            Generate = rd.IsDBNull(21) || Convert.ToBoolean(rd.GetValue(21)),
                            // F133: NULL (старые БД) — резервирование включено (историческое поведение)
                            Reserve = rd.IsDBNull(22) || Convert.ToBoolean(rd.GetValue(22))
                        };
                        var pm = ResolveEndpointParts(r.IpMain, r.IpMaskMain, r.IpPortMain, r.LegacyIpMain);
                        r.IpMain = pm.Ip; r.IpMaskMain = pm.Mask; r.IpPortMain = pm.Port;
                        var pr = ResolveEndpointParts(r.IpReserve, r.IpMaskReserve, r.IpPortReserve, r.LegacyIpReserve);
                        r.IpReserve = pr.Ip; r.IpMaskReserve = pr.Mask; r.IpPortReserve = pr.Port;
                        list.Add(r);
                    }
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F13: сохранить правила «станция → SlaveId» (полная замена; пустые станции
        /// и SlaveId вне 1-255 отбрасываются).</summary>
        public int SaveSlaveRules(IEnumerable<MbSlaveIdRule> rules)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("Database is not set");
            var list = rules
                .Where(r => !string.IsNullOrWhiteSpace(r.Station) && r.SlaveId >= 1 && r.SlaveId <= 255)
                .Select(r => new MbSlaveIdRule
                {
                    Controller = (r.Controller ?? "").Trim(),
                    Station = r.Station.Trim(),
                    SlaveId = r.SlaveId,
                    IpMain = r.IpMain ?? "",
                    IpReserve = r.IpReserve ?? "",
                    IpMaskMain = r.IpMaskMain ?? "",
                    IpMaskReserve = r.IpMaskReserve ?? "",
                    IpPortMain = r.IpPortMain ?? "",
                    IpPortReserve = r.IpPortReserve ?? "",
                    LegacyIpMain = r.LegacyIpMain ?? "",
                    LegacyIpReserve = r.LegacyIpReserve ?? "",
                    Protocol = (r.Protocol ?? "").Trim(),
                    Speed = r.Speed ?? "",
                    Parity = r.Parity,
                    StopBit = r.StopBit,
                    DataBit = r.DataBit,
                    Reverse = r.Reverse,
                    Timeout = r.Timeout,
                    MaxLength = r.MaxLength,
                    MasterTemplate = (r.MasterTemplate ?? "").Trim(),
                    Reserve = r.Reserve, // F133
                    Generate = r.Generate
                })
                .ToList();
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try { return SaveSlaveRulesOnce(list); }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private int SaveSlaveRulesOnce(List<MbSlaveIdRule> list)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaMbSlaveRulesTable}]", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    del.ExecuteNonQuery();
                }
                using var ins = new OleDbCommand(
                    $@"INSERT INTO [{Schema.ScadaMbSlaveRulesTable}]
                       ([Controller], [Station], [SlaveId], [IpMain], [IpReserve],
                        [M_IP_Main], [M_IP_Reserve], [M_IP_Mask_Main], [M_IP_Mask_Reserve],
                        [M_IP_Port_Main], [M_IP_Port_Reserve], [Protocol], [Speed],
                        [Parity], [StopBit], [DataBit], [Reverse], [Timeout], [MaxLength],
                        [MasterTemplate], [Generate], [Reserve])
                       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)", cn, tr);
                ins.CommandTimeout = DbProbe.TimeoutSeconds;
                foreach (var r in list)
                {
                    ins.Parameters.Clear();
                    OleDbArgs.Add(ins, r.Controller ?? "");
                    OleDbArgs.Add(ins, r.Station);
                    OleDbArgs.Add(ins, r.SlaveId);
                    OleDbArgs.Add(ins, r.LegacyIpMain);
                    OleDbArgs.Add(ins, r.LegacyIpReserve);
                    OleDbArgs.Add(ins, r.IpMain);
                    OleDbArgs.Add(ins, r.IpReserve);
                    OleDbArgs.Add(ins, r.IpMaskMain);
                    OleDbArgs.Add(ins, r.IpMaskReserve);
                    OleDbArgs.Add(ins, r.IpPortMain);
                    OleDbArgs.Add(ins, r.IpPortReserve);
                    OleDbArgs.Add(ins, r.Protocol);
                    OleDbArgs.Add(ins, r.Speed);
                    OleDbArgs.Add(ins, r.Parity);
                    OleDbArgs.Add(ins, r.StopBit);
                    OleDbArgs.Add(ins, r.DataBit);
                    OleDbArgs.Add(ins, r.Reverse);
                    OleDbArgs.Add(ins, r.Timeout);
                    OleDbArgs.Add(ins, r.MaxLength);
                    OleDbArgs.Add(ins, r.MasterTemplate);
                    OleDbArgs.Add(ins, r.Generate);
                    OleDbArgs.Add(ins, r.Reserve); // F133
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
                return list.Count;
            }
            catch
            {
                try { tr.Rollback(); } catch { }
                throw;
            }
        }

        // ================== F21: параметры станций (protocol/автосбор из IO_LIST) ==================

        /// <summary>F53: отфильтровать пакеты плана по галочке «Генерировать» правил станций
        /// (SCADA_MB_SLAVE_RULES): пакеты станций с Generate=false отбрасываются; станция
        /// правила сопоставляется сначала точным ключом «Controller|Station», затем
        /// универсальным (пустой Controller в правиле — для всех контроллеров станции);
        /// пакеты станций без правил или с Generate=true генерятся.</summary>
        public static List<MbPacketPlan> FilterPacketsByStationRules(
            IEnumerable<MbPacketPlan> packets, IEnumerable<MbSlaveIdRule> rules)
        {
            var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                string st = (r.Station ?? "").Trim();
                if (st.Length == 0 || r.Generate) continue;
                off.Add((r.Controller ?? "").Trim() + "|" + st);
            }
            var list = packets.ToList();
            if (off.Count == 0) return list;
            return list.Where(p =>
            {
                string st = (p.Station ?? "").Trim();
                string ctrl = (p.Controller ?? "").Trim();
                return !(off.Contains(ctrl + "|" + st) || off.Contains("|" + st));
            }).ToList();
        }

        /// <summary>F58: пакеты одной станции для превью «все теги станции» — сопоставление
        /// как в FilterPacketsByStationRules: сначала точный ключ «Controller|Station»
        /// (непустой controller), затем универсальный (пустой controller — все контроллеры
        /// станции); флаг Generate правил НЕ учитывается (показываются все теги станции,
        /// включая станции, исключённые из генерации). Пустая station — все пакеты.</summary>
        public static List<MbPacketPlan> StationPackets(
            IEnumerable<MbPacketPlan> packets, string? controller, string? station)
        {
            string st = (station ?? "").Trim();
            string ctrl = (controller ?? "").Trim();
            // F68: резервные twin-пакеты не показываются — теги/привязки main-пакета
            // уже представлены в превью (без дублей строк)
            var list = packets.Where(p => !p.IsReserve).ToList();
            if (st.Length == 0) return list; // станция не выбрана — все пакеты плана
            if (ctrl.Length > 0)
            {
                // точный ключ «Контроллер|Станция» приоритетнее универсального
                var exact = list.Where(p =>
                    string.Equals((p.Station ?? "").Trim(), st, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((p.Controller ?? "").Trim(), ctrl, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (exact.Count > 0) return exact;
            }
            return list.Where(p =>
                string.Equals((p.Station ?? "").Trim(), st, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        /// <summary>F21: нормализация Protocol станции — «RTU» (IgnoreCase) → «RTU»,
        /// всё прочее → «TCP» (историческое поведение планировщика).</summary>
        public static string NormalizeProtocol(string? protocol) =>
            string.Equals((protocol ?? "").Trim(), "RTU", StringComparison.OrdinalIgnoreCase)
                ? "RTU" : "TCP";

        /// <summary>F21: эвристика протокола по M_SlaveIdMain — есть IPv4 → «TCP» (Modbus
        /// TCP/IP); непустое значение без IPv4 (COM-порт/шина) → «RTU»; пусто → «TCP».</summary>
        public static string DetectProtocol(string? slaveIdMain)
        {
            string s = (slaveIdMain ?? "").Trim();
            if (s.Length == 0) return "TCP"; // адрес не задан — историческое поведение TCP
            return System.Text.RegularExpressions.Regex.IsMatch(s,
                @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") ? "TCP" : "RTU";
        }

        /// <summary>F21: автосбор станций slave из точек IO_LIST (M_SlaveStation, M_SlaveIdMain,
        /// M_SlaveIdBackup, M_Speed, M_Timeout) с merge по Station: авто-поля (IP main/reserve,
        /// Speed, Timeout) обновляются из данных, ручные (SlaveId, Parity, StopBit, DataBit,
        /// Reverse, MaxLength) и Protocol сохраняются; Protocol заполняется эвристикой только
        /// для новых/пустых строк. Станции из правил без точек в IO_LIST не теряются.</summary>
        public static List<MbSlaveIdRule> MergeSlaveRulesFromPoints(
            IEnumerable<MbSlaveIdRule>? current, IEnumerable<IoPoint>? points)
        {
            var byKey = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
            var byStation = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in current ?? Array.Empty<MbSlaveIdRule>())
            {
                if (string.IsNullOrWhiteSpace(r.Station)) continue;
                string stR = r.Station.Trim();
                string ctR = (r.Controller ?? "").Trim();
                string keyR = ctR + "|" + stR;
                if (!byKey.ContainsKey(keyR)) byKey[keyR] = r;
                if (ctR.Length == 0 && !byStation.ContainsKey(stR)) byStation[stR] = r;
            }

            var auto = new Dictionary<string,
                (string Ctrl, string St, string IpMain, string IpReserve, string MaskMain, string MaskReserve,
                 string PortMain, string PortReserve, string Speed, int TimeoutMs)>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var p in points ?? Array.Empty<IoPoint>())
            {
                string st = (p.Modbus?.SlaveStation ?? "").Trim();
                if (st.Length == 0) continue;
                string ct = (p.Identification.Controller ?? "").Trim();
                string key = ct + "|" + st;
                var main = ResolveEndpointParts(p.Modbus?.IpMain, p.Modbus?.IpMaskMain, p.Modbus?.IpPortMain, p.Modbus?.SlaveIdMain);
                var res = ResolveEndpointParts(p.Modbus?.IpReserve, p.Modbus?.IpMaskReserve, p.Modbus?.IpPortReserve, p.Modbus?.SlaveIdBackup);
                string speed = (p.Modbus?.Speed ?? "").Trim();
                int timeout = ParseTimeoutMs(p.Modbus?.Timeout) ?? 0;
                if (!auto.TryGetValue(key, out var a))
                    auto[key] = (ct, st, main.Ip, res.Ip, main.Mask, res.Mask, main.Port, res.Port, speed, timeout);
                else
                    auto[key] = (a.Ctrl, a.St,
                        a.IpMain.Length > 0 ? a.IpMain : main.Ip,
                        a.IpReserve.Length > 0 ? a.IpReserve : res.Ip,
                        a.MaskMain.Length > 0 ? a.MaskMain : main.Mask,
                        a.MaskReserve.Length > 0 ? a.MaskReserve : res.Mask,
                        a.PortMain.Length > 0 ? a.PortMain : main.Port,
                        a.PortReserve.Length > 0 ? a.PortReserve : res.Port,
                        a.Speed.Length > 0 ? a.Speed : speed,
                        a.TimeoutMs > 0 ? a.TimeoutMs : timeout);
            }

            var result = new List<MbSlaveIdRule>();
            foreach (var kv in auto)
            {
                var a = kv.Value;
                MbSlaveIdRule? rule;
                if (byKey.TryGetValue(kv.Key, out rule))
                {
                }
                else if (a.Ctrl.Length > 0 && byStation.TryGetValue(a.St, out rule))
                {
                }
                else
                {
                    rule = new MbSlaveIdRule { Station = a.St, Controller = a.Ctrl };
                    byKey[kv.Key] = rule;
                    if (a.Ctrl.Length == 0) byStation[a.St] = rule;
                }
                // F133: у новой станции признак резервирования — по наличию резервного IP
                // (существующие правила сохраняют выбор пользователя)
                if (rule.Id == 0 && string.IsNullOrEmpty(rule.IpReserve))
                    rule.Reserve = a.IpReserve.Length > 0;
                rule.IpMain = a.IpMain;
                rule.IpReserve = a.IpReserve;
                rule.IpMaskMain = a.MaskMain;
                rule.IpMaskReserve = a.MaskReserve;
                rule.IpPortMain = a.PortMain;
                rule.IpPortReserve = a.PortReserve;
                rule.Speed = a.Speed;
                rule.Timeout = a.TimeoutMs;
                if (string.IsNullOrWhiteSpace(rule.Protocol))
                    rule.Protocol = DetectProtocol(rule.IpMain);
                if (!result.Contains(rule))
                    result.Add(rule);
            }
            foreach (var r in byKey.Values)
                if (!result.Contains(r))
                    result.Add(r);
            return result
                .OrderBy(r => (r.Controller ?? "").Trim(), StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Station, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // ================== F23: переменные шаблона (SCADA_TEMPLATE_VARS) ==================

        /// <summary>F23/F24: значения колонок FieldRegistry точки (колонка → текст; только
        /// непустые) — источник токенов {ИмяКолонки} и маппинга переменных шаблона.</summary>
        public static Dictionary<string, string> ColumnValuesOf(IoPoint p)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (p == null) return d;
            foreach (var col in FieldRegistry.Columns)
            {
                string v = (Convert.ToString(FieldRegistry.GetValue(p, col)) ?? "").Trim();
                if (v.Length > 0) d[col] = v;
            }
            return d;
        }

        /// <summary>F145: колонки IO_LIST для резолва «{ИмяКолонки}»-токенов в объектах
        /// шаблонов. Четырьмя полями привязки управляет ПЛАН: M_BusBlock/M_BusDataOut —
        /// блок и путь текущего пакета (BlockName/DataOutExpr), M_BusBlockRes/
        /// M_BusDataOutRes — резервная пара (twin F68). Колонки IO_LIST пишутся только
        /// кнопкой «Записать привязки в IO_LIST» и могут отставать от плана (смена
        /// BlockNamePattern, суффикс уникальности, снятие резерва) — тогда
        /// «{M_BusBlock}_LINK» получал имя блока от ПРЕЖНЕЙ настройки
        /// («_MB_…_AI32_LINK» вместо «_MB_…_AI32_M_LINK»). Плановое значение
        /// приоритетно; пусто в плане — колонка убирается (токен не разрешается →
        /// явное предупреждение F33/F44 вместо ссылки на несуществующий блок).
        /// Расхождение непустых значений — предупреждение F145 один раз на
        /// (пакет, колонку), если передан warned. overrides — колонки своей точки
        /// (битовой строки F75), null — колонки привязки с fallback на колонки
        /// пакета (F35/F23).</summary>
        public static IReadOnlyDictionary<string, string> PlanColumns(MbBinding b, MbPacketPlan p,
            IReadOnlyDictionary<string, string>? overrides = null,
            List<string>? warnings = null, HashSet<string>? warned = null)
        {
            var src = overrides ?? (b.ColumnValues != null && b.ColumnValues.Count > 0
                ? b.ColumnValues : p.ColumnValues);
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (src != null)
                foreach (var kv in src)
                    if (!string.IsNullOrWhiteSpace(kv.Value)) d[kv.Key] = kv.Value;

            void Put(string col, string? value)
            {
                string v = (value ?? "").Trim();
                d.TryGetValue(col, out var old);
                d.Remove(col);
                if (v.Length == 0) return;
                if (!string.IsNullOrEmpty(old) &&
                    !string.Equals(old, v, StringComparison.Ordinal) &&
                    warnings != null && (warned == null || warned.Add($"F145|{p.No}|{col}")))
                    warnings.Add($"F145: {(b.Tag ?? "").Trim()}: колонка {col} — в IO_LIST " +
                        $"«{old}», в плане «{v}» — для объектов шаблона взято значение плана");
                d[col] = v;
            }

            Put("M_BusBlock", b.BlockName);
            Put("M_BusBlockRes", p.ReserveTwin?.MasterName ?? b.ReserveBlockName);
            Put("M_BusDataOut", b.DataOutExpr);
            Put("M_BusDataOutRes", b.ReserveDataOutExpr);
            return d;
        }

        /// <summary>F32: резолв строкового шаблона привязки «{M_DcsTag} Adress: {M_Address}» —
        /// токены {ИмяКолонки} заменяются значениями колонок точки, литералы между нами
        /// сохраняются; неизвестная/пустая колонка → её токен остаётся литералом и попадает
        /// в unresolved (для предупреждений). Пустой/нешаблонный вход возвращает как есть
        /// (вызывающий сам решает: колонка или литерал).</summary>
        public static string RenderVarTemplate(string? template,
            IReadOnlyDictionary<string, string> columnValues, out List<string> unresolved)
        {
            var found = new List<string>();
            unresolved = found;
            string t = template ?? "";
            if (t.IndexOf('{') < 0) return t;
            return System.Text.RegularExpressions.Regex.Replace(t, @"\{([^{}]+)\}", m =>
            {
                string col = m.Groups[1].Value.Trim();
                if (columnValues != null &&
                    columnValues.TryGetValue(col, out var cv) && cv.Length > 0)
                    return cv;
                found.Add(col);
                return m.Value; // неизвестная/пустая колонка → токен-литерал
            });
        }

        /// <summary>F23: прочитать все строки маппинга скоупа ('master'/'dataout'/'datain')
        /// без фильтра по шаблону, ORDER BY Var.</summary>
        public List<MbTemplateVar> LoadTemplateVars(string scope) =>
            LoadTemplateVarsCore(scope, null);

        /// <summary>F25: прочитать маппинг скоупа для конкретного шаблона (TemplateName =
        /// имя файла без расширения, «current» — вставленный код): строки своего ключа +
        /// легаси-строки с пустым/NULL именем (общий fallback); при совпадении Var
        /// приоритет у строк своего ключа. ORDER BY Var.</summary>
        public List<MbTemplateVar> LoadTemplateVars(string scope, string? templateName) =>
            LoadTemplateVarsCore(scope, (templateName ?? "").Trim());

        /// <summary>Общий читатель SCADA_TEMPLATE_VARS: key == null — все строки скоупа
        /// (F23); иначе — строки ключа + легаси (пустое имя) с приоритетом ключа (F25).</summary>
        private List<MbTemplateVar> LoadTemplateVarsCore(string scope, string? key)
        {
            var list = new List<MbTemplateVar>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    string sql = key == null
                        ? $@"SELECT ID, [Scope], [TemplateName], [Var], [IoColumn], [Literal], [BitMode], [BitNo], [NameSuffix]
                            FROM [{Schema.ScadaTemplateVarsTable}] WHERE [Scope] = ?
                            ORDER BY [Var]"
                        : $@"SELECT ID, [Scope], [TemplateName], [Var], [IoColumn], [Literal], [BitMode], [BitNo], [NameSuffix]
                            FROM [{Schema.ScadaTemplateVarsTable}]
                            WHERE [Scope] = ? AND ([TemplateName] = ? OR [TemplateName] = ''
                                  OR [TemplateName] IS NULL)
                            ORDER BY [Var]";
                    using var cmd = new OleDbCommand(sql, cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, scope);
                    if (key != null) OleDbArgs.Add(cmd, key);
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new MbTemplateVar
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Scope = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            TemplateName = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            Var = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            IoColumn = rd.IsDBNull(4) ? "" : rd.GetString(4),
                            Literal = rd.IsDBNull(5) ? "" : rd.GetString(5),
                            BitMode = rd.IsDBNull(6) ? "" : rd.GetString(6),
                            BitNo = rd.IsDBNull(7) ? "" : rd.GetString(7), NameSuffix = rd.IsDBNull(8) ? "" : rd.GetString(8)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            if (key == null) return list;

            // F25: легаси (пустое TemplateName) как fallback, строки ключа — приоритет
            var dict = new Dictionary<string, MbTemplateVar>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in list)
                if (string.IsNullOrWhiteSpace(v.TemplateName) && !string.IsNullOrWhiteSpace(v.Var))
                    dict[v.Var] = v;
            foreach (var v in list)
                if (string.Equals(v.TemplateName?.Trim(), key, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(v.Var))
                    dict[v.Var] = v;
            return dict.Values
                .OrderBy(v => v.Var, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>F45: прочитать все строки маппинга скоупа ОДНИМ запросом и сгруппировать по
        /// TemplateName (Trim): ключ словаря — имя шаблона своего ключа; строки с пустым именем —
        /// легаси-строки (общий fallback). Окно F13 при открытии звало LoadTemplateVars(scope, name)
        /// по каждому шаблону — N запросов + N EnsureTables вместо одного прохода.</summary>
        public Dictionary<string, List<MbTemplateVar>> LoadTemplateVarsAll(string scope,
            out List<MbTemplateVar> legacy)
        {
            var byName = new Dictionary<string, List<MbTemplateVar>>(StringComparer.OrdinalIgnoreCase);
            legacy = new List<MbTemplateVar>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return byName;
            var all = new List<MbTemplateVar>();
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    string sql = $@"SELECT ID, [Scope], [TemplateName], [Var], [IoColumn], [Literal], [BitMode], [BitNo], [NameSuffix]
                        FROM [{Schema.ScadaTemplateVarsTable}] WHERE [Scope] = ?
                        ORDER BY [TemplateName], [Var]";
                    using var cmd = new OleDbCommand(sql, cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, scope);
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        all.Add(new MbTemplateVar
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Scope = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            TemplateName = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            Var = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            IoColumn = rd.IsDBNull(4) ? "" : rd.GetString(4),
                            Literal = rd.IsDBNull(5) ? "" : rd.GetString(5),
                            BitMode = rd.IsDBNull(6) ? "" : rd.GetString(6),
                            BitNo = rd.IsDBNull(7) ? "" : rd.GetString(7), NameSuffix = rd.IsDBNull(8) ? "" : rd.GetString(8)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            foreach (var v in all)
            {
                string key = (v.TemplateName ?? "").Trim();
                if (key.Length == 0) { legacy.Add(v); continue; }
                if (!byName.TryGetValue(key, out var list)) byName[key] = list = new List<MbTemplateVar>();
                list.Add(v);
            }
            return byName;
        }

        /// <summary>F45: мерж строк своего шаблона и легаси-строк (пустое имя) — семантика
        /// LoadTemplateVarsCore (F25): легаси как fallback, строки ключа приоритетны;
        /// результат упорядочен по Var.</summary>
        public static List<MbTemplateVar> MergeTemplateVars(
            List<MbTemplateVar> own, List<MbTemplateVar> legacy)
        {
            var dict = new Dictionary<string, MbTemplateVar>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in legacy)
                if (!string.IsNullOrWhiteSpace(v.Var)) dict[v.Var] = v;
            foreach (var v in own)
                if (!string.IsNullOrWhiteSpace(v.Var)) dict[v.Var] = v;
            return dict.Values
                .OrderBy(v => v.Var, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>F23: сохранить маппинг переменных в легаси-строки скоупа (пустое имя
        /// шаблона — общий fallback; строки без имени переменной отбрасываются).</summary>
        public int SaveTemplateVars(string scope, IEnumerable<MbTemplateVar> vars) =>
            SaveTemplateVars(scope, "", vars);

        /// <summary>F25: сохранить маппинг переменных конкретного шаблона: заменяются только
        /// строки [Scope]+[TemplateName] (чужие шаблоны не затираются); строки без имени
        /// переменной отбрасываются.</summary>
        public int SaveTemplateVars(string scope, string? templateName, IEnumerable<MbTemplateVar> vars)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            string key = (templateName ?? "").Trim();
            var list = (vars ?? Array.Empty<MbTemplateVar>())
                .Where(v => !string.IsNullOrWhiteSpace(v.Var))
                .Select(v => new MbTemplateVar
                {
                    Scope = (scope ?? "").Trim(),
                    TemplateName = key,
                    Var = v.Var.Trim(),
                    IoColumn = (v.IoColumn ?? "").Trim(),
                    Literal = v.Literal ?? "",
                    BitMode = (v.BitMode ?? "").Trim(),
                    BitNo = (v.BitNo ?? "").Trim(), NameSuffix = (v.NameSuffix ?? "").Trim()
                })
                .ToList();
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try { SaveTemplateVarsOnce(scope?.Trim() ?? "", key, list); return list.Count; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F149: замена шаблона — «старый шаблон удаляется полностью». В маппинге
        /// объектов (SCADA_TEMPLATE_VARS) остаются только строки объектов, которые есть в НОВОМ
        /// теле шаблона (совпадение имени объекта, IgnoreCase): значения колонки/литерала/режима
        /// у них сохраняются. Строки исчезнувших объектов удаляются, легаси-строки (пустое имя
        /// шаблона) и строки чужих шаблонов не трогаются. Пустой <paramref name="allowedVars"/>
        /// — no-op (0): при неразобранном теле маппинг не теряем. Возвращает число удалённых строк.</summary>
        public int PruneTemplateVars(string scope, string? templateName, IReadOnlySet<string> allowedVars)
        {
            string name = (templateName ?? "").Trim();
            if (name.Length == 0 || allowedVars == null || allowedVars.Count == 0) return 0;
            var all = LoadTemplateVarsAll(scope, out _);
            if (!all.TryGetValue(name, out var rows) || rows.Count == 0) return 0;
            var keep = rows.Where(v => allowedVars.Contains((v.Var ?? "").Trim())).ToList();
            int removed = rows.Count - keep.Count;
            if (removed > 0) SaveTemplateVars(scope, name, keep);
            return removed;
        }

        /// <summary>F115: удалить из dataout/datain-маппинга логического data-шаблона строки,
        /// которые являются объектами мастер-шаблона (scope masterobj), но не входят в сам
        /// XML логического шаблона. Возвращает число удалённых строк.</summary>
        public int CleanupMasterObjectRows(string scope, string? templateName,
            IReadOnlySet<string> masterObjectNames, IReadOnlySet<string> allowedObjectNames)
        {
            string name = (templateName ?? "").Trim();
            if (name.Length == 0 || masterObjectNames.Count == 0) return 0;
            var all = LoadTemplateVarsAll(scope, out _);
            if (!all.TryGetValue(name, out var rows) || rows.Count == 0) return 0;
            var keep = rows.Where(v =>
                !masterObjectNames.Contains((v.Var ?? "").Trim()) ||
                allowedObjectNames.Contains((v.Var ?? "").Trim())).ToList();
            int removed = rows.Count - keep.Count;
            if (removed > 0) SaveTemplateVars(scope, name, keep);
            return removed;
        }

        private void SaveTemplateVarsOnce(string scope, string key, List<MbTemplateVar> list)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                // F25: DELETE только по своему ключу; пустой ключ — и NULL-строки (легаси)
                string delSql = key.Length == 0
                    ? $@"DELETE FROM [{Schema.ScadaTemplateVarsTable}]
                         WHERE [Scope] = ? AND ([TemplateName] = '' OR [TemplateName] IS NULL)"
                    : $@"DELETE FROM [{Schema.ScadaTemplateVarsTable}]
                         WHERE [Scope] = ? AND [TemplateName] = ?";
                using (var del = new OleDbCommand(delSql, cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, scope);
                    if (key.Length > 0) OleDbArgs.Add(del, key);
                    del.ExecuteNonQuery();
                }
                using (var ins = new OleDbCommand(
                    $@"INSERT INTO [{Schema.ScadaTemplateVarsTable}]
                       ([Scope], [TemplateName], [Var], [IoColumn], [Literal], [BitMode], [BitNo], [NameSuffix])
                       VALUES (?, ?, ?, ?, ?, ?, ?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    foreach (var v in list)
                    {
                        ins.Parameters.Clear();
                        OleDbArgs.Add(ins, v.Scope);
                        OleDbArgs.Add(ins, v.TemplateName);
                        OleDbArgs.Add(ins, v.Var);
                        OleDbArgs.Add(ins, v.IoColumn);
                        OleDbArgs.Add(ins, v.Literal);
                        OleDbArgs.Add(ins, v.BitMode);
                        OleDbArgs.Add(ins, v.BitNo);
                        OleDbArgs.Add(ins, v.NameSuffix);
                        ins.ExecuteNonQuery();
                    }
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        // ================== Сопоставление Typno (SCADA_TYPNO_MAP, F14) ==================

        /// <summary>F14/F16/F33: загрузить правила «Typno → (шаблон, эталон, размер)»
        /// из SCADA_TYPNO_MAP.</summary>
        public List<MbTypnoMapRule> LoadTypnoMap()
        {
            var list = new List<MbTypnoMapRule>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $"SELECT ID, [Typno], [Template], [Exemplar], [Size], [MasterTemplate] FROM [{Schema.ScadaTypnoMapTable}] ORDER BY ID", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new MbTypnoMapRule
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Typno = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Template = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            Exemplar = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            // F33: размер нормализуется при чтении (недопустимое → пусто = авто)
                            Size = rd.IsDBNull(4) ? "" : MbTypnoMapRule.NormalizeSize(rd.GetString(4)),
                            // F123: мастер-шаблон Modbus-блока для этого Typno (пусто — станция/протокол)
                            MasterTemplate = rd.IsDBNull(5) ? "" : rd.GetString(5)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F14/F16: сохранить сопоставление «Typno → (шаблон, эталон)» (полная замена;
        /// строки без Typno или без эталона отбрасываются, значения обрезаются). F51: один
        /// Typno может иметь НЕСКОЛЬКО правил — по одному на шаблон привязок; дубль ключа
        /// (Typno, Template) — выигрывает последний, но каноническое написание Typno
        /// остаётся от первого вхождения (привязка к строке IO_LIST регистронезависима).
        /// F16: пустой Template — «основной шаблон редактора».</summary>
        public int SaveTypnoMap(IEnumerable<MbTypnoMapRule> rules)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            var byKey = new Dictionary<string, MbTypnoMapRule>(StringComparer.OrdinalIgnoreCase);
            var canonByTypno = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                string typno = (r.Typno ?? "").Trim();
                string exemplar = (r.Exemplar ?? "").Trim();
                string template = (r.Template ?? "").Trim();
                // F120: пустой «Эталон» допустим — при генерации выбирается по типу
                // сигнала (M_DataType: BOOL/INT/DINT/REAL); без Typno правило не нужно
                if (typno.Length == 0) continue;
                canonByTypno.TryGetValue(typno, out string? canon);
                if (canon == null) canonByTypno[typno] = canon = typno;
                string key = typno + "\u0001" + template;
                byKey[key] = new MbTypnoMapRule
                {
                    Typno = canon!, Exemplar = exemplar, Template = template,
                    Size = MbTypnoMapRule.NormalizeSize(r.Size),
                    MasterTemplate = (r.MasterTemplate ?? "").Trim() // F123
                };
            }
            var list = byKey.Values.ToList();
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try { return SaveTypnoMapOnce(list); }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private int SaveTypnoMapOnce(List<MbTypnoMapRule> list)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaTypnoMapTable}]", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    del.ExecuteNonQuery();
                }
                using var ins = new OleDbCommand(
                    $"INSERT INTO [{Schema.ScadaTypnoMapTable}] ([Typno], [Template], [Exemplar], [Size], [MasterTemplate]) " +
                    "VALUES (?, ?, ?, ?, ?)", cn, tr);
                ins.CommandTimeout = DbProbe.TimeoutSeconds;
                foreach (var r in list)
                {
                    ins.Parameters.Clear();
                    OleDbArgs.Add(ins, r.Typno);
                    OleDbArgs.Add(ins, r.Template);
                    OleDbArgs.Add(ins, r.Exemplar);
                    OleDbArgs.Add(ins, r.Size); // F33
                    OleDbArgs.Add(ins, r.MasterTemplate); // F123
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
                return list.Count;
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        // ================== Шаблон (SCADA_MB_TEMPLATE) и привязки ==================

        /// <summary>F13: имя строки хранения вставленного кода шаблона (MEMO).</summary>
        public const string InlineTemplateName = "current";

        /// <summary>F13.1: имя строки хранения вставленного шаблона привязок Data_Out (MEMO).</summary>
        public const string InlineDataOutTemplateName = "dataout";

        /// <summary>F18/F33: индекс DataOut/DataIn блока мастера из смещения привязки.
        /// F33 (BOOL): FC01/02/05/15 — каждый элемент dataOut(dataIn) — bool по одному
        /// адресу пакета, индекс = смещение адреса в пределах пакета (адрес 10 →
        /// dataout(10); новый пакет → нумерация от 0 начала пакета);
        /// FC03/04/06/16 — смещение в регистрах, регистр = 2 байта (offset*2).</summary>
        public static int DataOutByteIndex(int offset, bool isBitFunc) =>
            isBitFunc ? offset : offset * 2;

        /// <summary>F13: прочитать вставленный шаблон (SCADA_MB_TEMPLATE, строка «current»);
        /// null — шаблона нет.</summary>
        public string? LoadInlineTemplate() => LoadInlineTemplate(InlineTemplateName);

        /// <summary>F13.1: прочитать вставленный шаблон по имени строки («current»/«dataout»).</summary>
        public string? LoadInlineTemplate(string rowName)
        {
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $"SELECT [Body] FROM [{Schema.ScadaMbTemplateTable}] WHERE [Name] = ?", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, rowName);
                    object? v = cmd.ExecuteScalar();
                    return v == null || v is DBNull ? null : Convert.ToString(v);
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return null;
        }

        /// <summary>F13: сохранить вставленный шаблон в SCADA_MB_TEMPLATE (строка «current», замена).</summary>
        public void SaveInlineTemplate(string xml) => SaveInlineTemplate(InlineTemplateName, xml);

        /// <summary>F13.1: сохранить вставленный шаблон по имени строки («current»/«dataout», замена).</summary>
        public void SaveInlineTemplate(string rowName, string xml)
        {
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            // F129: тело редактора с недопустимыми символами XML в БД не пишется
            XmlTextGuard.EnsureSavable(xml, $"шаблон «{rowName}» (редактор)");
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try { SaveInlineTemplateOnce(rowName, xml ?? ""); return; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private void SaveInlineTemplateOnce(string rowName, string xml)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaMbTemplateTable}] WHERE [Name] = ?", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, rowName);
                    del.ExecuteNonQuery();
                }
                using (var ins = new OleDbCommand(
                    $"INSERT INTO [{Schema.ScadaMbTemplateTable}] ([Name], [Body]) VALUES (?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, rowName);
                    OleDbArgs.Add(ins, xml);
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        // ================== Именованные шаблоны привязок (SCADA_DATAOUT_TEMPLATES, F16) ==================

        /// <summary>F16: прочитать все именованные шаблоны привязок Data_Out
        /// (имя → XML-тело + путь файла-источника), ORDER BY Name.</summary>
        public List<MbDataOutTemplate> LoadDataOutTemplates()
        {
            var list = new List<MbDataOutTemplate>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT ID, [Name], [Body], [FilePath], [Version], [SavedAt], [Mode]
                            FROM [{Schema.ScadaDataOutTemplatesTable}] ORDER BY [Name]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new MbDataOutTemplate
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Name = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Body = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            FilePath = rd.IsDBNull(3) ? "" : Path.GetFileName(rd.GetString(3)),
                            Version = rd.IsDBNull(4) ? 0 : Convert.ToInt32(rd.GetValue(4)),
                            SavedAt = rd.IsDBNull(5) ? "" : rd.GetString(5),
                            // F119.8: режим data-шаблона (по умолчанию «Адрес»)
                            Mode = rd.IsDBNull(6) || rd.GetString(6).Trim().Length == 0
                                ? "Адрес" : rd.GetString(6).Trim()
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F16/F119: сохранить именованный шаблон привязок (замена по имени IgnoreCase).
        /// Имя обязательно (пустое — InvalidOperationException). F119: ЛОГИКА (тело без
        /// «.DataOut[»/«.DataIn[») сохраняется в SCADA_ALGO_TEMPLATES и удаляется из
        /// data-таблиц — возвращается фактический вид шаблона (для статуса окна).</summary>
        public ScadaDataOutXmlService.TemplateKind SaveDataOutTemplate(string name, string body,
            string? filePath = null, int? version = null)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) throw new InvalidOperationException("Имя шаблона привязок не задано");
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            // F129: недопустимые символы XML / неразбираемое тело в БД не пишутся
            XmlTextGuard.EnsureSavable(body, $"шаблон «{n}»");
            EnsureTables();
            var kind = ScadaTemplateStore.Classify(body);
            if (kind == ScadaDataOutXmlService.TemplateKind.Logic)
            {
                new ScadaTemplateStore(_dbPath).SaveLogic(n, body ?? "", filePath, version);
                return kind;
            }
            for (int attempt = 1; ; attempt++)
            {
                try { SaveDataOutTemplateOnce(n, body ?? "", filePath ?? "", version); break; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            // F119: шаблон перестал быть логикой — логическое зеркало не храним
            new ScadaTemplateStore(_dbPath).DeleteLogic(n);
            // F119.1: маппинг объектов — в scope «dataout»
            new ScadaTemplateStore(_dbPath).RelocateVarsScope(n, ScadaTemplateStore.ScopeDataOut);
            return kind;
        }

        private void SaveDataOutTemplateOnce(string name, string body, string filePath, int? version = null)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                // F81: версия (+1) и имя файла-источника — читаем до удаления строки;
                // путь не хранится — только имя файла (пустой аргумент сохраняет прежнее)
                int ver = 0; string oldSrc = ""; string oldMode = "";
                using (var sel = new OleDbCommand(
                    $"SELECT [Version], [FilePath], [Mode] FROM [{Schema.ScadaDataOutTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(sel, name);
                    using var rd = sel.ExecuteReader();
                    if (rd.Read())
                    {
                        ver = rd.IsDBNull(0) ? 0 : Convert.ToInt32(rd.GetValue(0));
                        oldSrc = rd.IsDBNull(1) ? "" : rd.GetString(1);
                        oldMode = rd.IsDBNull(2) ? "" : rd.GetString(2);
                    }
                }
                string source = Path.GetFileName(filePath.Trim().Length > 0 ? filePath : oldSrc);
                // F149: ревизия сквозная (ALGO/DATAOUT/DATAIN) — при возврате шаблона из
                // логики в чтение версия продолжается, а не сбрасывается в 1
                ver = Math.Max(ver, ScadaTemplateStore.MaxVersion(cn, tr, name));
                ver = (version.HasValue && version.Value >= 0) ? version.Value : ver + 1;
                string savedAt = DateTime.Now.ToString("yyyy.MM.dd HH:mm");
                // F119.8: режим data-шаблона (по умолчанию «Адрес»)
                string mode = string.IsNullOrWhiteSpace(oldMode) ? "Адрес" : oldMode.Trim();
                // ACE SQL сравнивает текст без учёта регистра → замена дубля IgnoreCase
                using (var del = new OleDbCommand(
                    $"DELETE FROM [{Schema.ScadaDataOutTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, name);
                    del.ExecuteNonQuery();
                }
                using (var ins = new OleDbCommand(
                    $@"INSERT INTO [{Schema.ScadaDataOutTemplatesTable}]
                       ([Name], [Body], [FilePath], [Version], [SavedAt], [Mode]) VALUES (?, ?, ?, ?, ?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, name);
                    OleDbArgs.Add(ins, body);
                    OleDbArgs.Add(ins, source);
                    OleDbArgs.Add(ins, ver);
                    OleDbArgs.Add(ins, savedAt);
                    OleDbArgs.Add(ins, mode);
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F16: удалить именованный шаблон по имени (IgnoreCase); true — строка удалена.</summary>
        public bool DeleteDataOutTemplate(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || string.IsNullOrEmpty(_dbPath)) return false;
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $"DELETE FROM [{Schema.ScadaDataOutTemplatesTable}] WHERE [Name] = ?", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, n);
                    return cmd.ExecuteNonQuery() > 0;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        // ================== F22: мастер-шаблоны (SCADA_MASTER_TEMPLATES) ==================

        /// <summary>F22: прочитать все именованные мастер-шаблоны блоков (Name + Protocol
        /// TCP/RTU → XML-тело + путь файла), ORDER BY Name.</summary>
        public List<MbMasterTemplate> LoadMasterTemplates()
        {
            var list = new List<MbMasterTemplate>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT ID, [Name], [Protocol], [Body], [FilePath], [Version], [SavedAt]
                            FROM [{Schema.ScadaMasterTemplatesTable}] ORDER BY [Name]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new MbMasterTemplate
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Name = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Protocol = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            Body = rd.IsDBNull(3) ? "" : rd.GetString(3),
                            FilePath = rd.IsDBNull(4) ? "" : Path.GetFileName(rd.GetString(4)),
                            Version = rd.IsDBNull(5) ? 0 : Convert.ToInt32(rd.GetValue(5)),
                            SavedAt = rd.IsDBNull(6) ? "" : rd.GetString(6)
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F22: сохранить мастер-шаблон (замена по имени IgnoreCase). Protocol пуст —
        /// эвристика: «RTU» в имени шаблона → RTU, иначе TCP; явный — нормализуется.</summary>
        public void SaveMasterTemplate(string name, string body, string protocol, string? filePath = null, int? version = null)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) throw new InvalidOperationException("Имя мастер-шаблона не задано");
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            string proto = string.IsNullOrWhiteSpace(protocol)
                ? (n.Contains("RTU", StringComparison.OrdinalIgnoreCase) ? "RTU" : "TCP")
                : NormalizeProtocol(protocol);
            // F129: недопустимые символы XML / неразбираемое тело в БД не пишутся
            XmlTextGuard.EnsureSavable(body, $"мастер-шаблон «{n}»");
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try { SaveMasterTemplateOnce(n, proto, body ?? "", filePath ?? "", version); return; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        private void SaveMasterTemplateOnce(string name, string protocol, string body, string filePath, int? version = null)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                // F81: версия (+1) и имя файла-источника (без пути) — до удаления строки
                int ver = 0; string oldSrc = "";
                using (var sel = new OleDbCommand(
                    $"SELECT [Version], [FilePath] FROM [{Schema.ScadaMasterTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(sel, name);
                    using var rd = sel.ExecuteReader();
                    if (rd.Read())
                    {
                        ver = rd.IsDBNull(0) ? 0 : Convert.ToInt32(rd.GetValue(0));
                        oldSrc = rd.IsDBNull(1) ? "" : rd.GetString(1);
                    }
                }
                string source = Path.GetFileName(filePath.Trim().Length > 0 ? filePath : oldSrc);
                ver = (version.HasValue && version.Value >= 0) ? version.Value : ver + 1;
                string savedAt = DateTime.Now.ToString("yyyy.MM.dd HH:mm");
                using (var del = new OleDbCommand(
                    $@"DELETE FROM [{Schema.ScadaMasterTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, name);
                    del.ExecuteNonQuery();
                }
                using (var ins = new OleDbCommand(
                    $@"INSERT INTO [{Schema.ScadaMasterTemplatesTable}]
                       ([Name], [Protocol], [Body], [FilePath], [Version], [SavedAt]) VALUES (?, ?, ?, ?, ?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, name);
                    OleDbArgs.Add(ins, protocol);
                    OleDbArgs.Add(ins, body);
                    OleDbArgs.Add(ins, source);
                    OleDbArgs.Add(ins, ver);
                    OleDbArgs.Add(ins, savedAt);
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F22: удалить мастер-шаблон по имени (IgnoreCase); true — строка удалена.</summary>
        public bool DeleteMasterTemplate(string name) =>
            DeleteTemplateRow(Schema.ScadaMasterTemplatesTable, name);

        // ================== F22: шаблоны привязок DataIn (SCADA_DATAIN_TEMPLATES) ==================

        /// <summary>F22: прочитать все именованные шаблоны DataIn (хранение/список/маппинг F23;
        /// генерации привязок DataIn нет).</summary>
        public List<MbDataInTemplate> LoadDataInTemplates()
        {
            var list = new List<MbDataInTemplate>();
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath)) return list;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    EnsureTables();
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand(
                        $@"SELECT ID, [Name], [Body], [FilePath], [Version], [SavedAt], [Mode]
                            FROM [{Schema.ScadaDataInTemplatesTable}] ORDER BY [Name]", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                        list.Add(new MbDataInTemplate
                        {
                            Id = Convert.ToInt64(rd.GetValue(0)),
                            Name = rd.IsDBNull(1) ? "" : rd.GetString(1),
                            Body = rd.IsDBNull(2) ? "" : rd.GetString(2),
                            FilePath = rd.IsDBNull(3) ? "" : Path.GetFileName(rd.GetString(3)),
                            Version = rd.IsDBNull(4) ? 0 : Convert.ToInt32(rd.GetValue(4)),
                            SavedAt = rd.IsDBNull(5) ? "" : rd.GetString(5),
                            // F119.8: режим data-шаблона (по умолчанию «Адрес»)
                            Mode = rd.IsDBNull(6) || rd.GetString(6).Trim().Length == 0
                                ? "Адрес" : rd.GetString(6).Trim()
                        });
                    break;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            return list;
        }

        /// <summary>F22/F119: сохранить шаблон DataIn (замена по имени IgnoreCase).
        /// F119: тело маршрутизируется по виду — логика → SCADA_ALGO_TEMPLATES,
        /// чтение → SCADA_DATAOUT_TEMPLATES, запись → SCADA_DATAIN_TEMPLATES.</summary>
        public ScadaDataOutXmlService.TemplateKind SaveDataInTemplate(string name, string body,
            string? filePath = null, int? version = null)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) throw new InvalidOperationException("Имя шаблона DataIn не задано");
            if (string.IsNullOrEmpty(_dbPath)) throw new InvalidOperationException("База данных не задана");
            // F129: недопустимые символы XML / неразбираемое тело в БД не пишутся
            XmlTextGuard.EnsureSavable(body, $"шаблон DataIn «{n}»");
            EnsureTables();
            var kind = ScadaTemplateStore.Classify(body);
            if (kind != ScadaDataOutXmlService.TemplateKind.Write)
                return new ScadaTemplateStore(_dbPath).Save(n, body ?? "", filePath, version,
                    ScadaDataOutXmlService.TemplateKind.Write);
            for (int attempt = 1; ; attempt++)
            {
                try { SaveDataInTemplateOnce(n, body ?? "", filePath ?? "", version); break; }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
            new ScadaTemplateStore(_dbPath).DeleteLogic(n); // F119: логики в data-таблицах нет
            // F119.1: маппинг объектов — в scope «datain»
            new ScadaTemplateStore(_dbPath).RelocateVarsScope(n, ScadaTemplateStore.ScopeDataIn);
            return kind;
        }

        private void SaveDataInTemplateOnce(string name, string body, string filePath, int? version = null)
        {
            using var cn = new OleDbConnection(ConnStr);
            cn.Open();
            using var tr = cn.BeginTransaction();
            try
            {
                // F81: версия (+1) и имя файла-источника (без пути) — до удаления строки
                int ver = 0; string oldSrc = ""; string oldMode = "";
                using (var sel = new OleDbCommand(
                    $"SELECT [Version], [FilePath], [Mode] FROM [{Schema.ScadaDataInTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    sel.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(sel, name);
                    using var rd = sel.ExecuteReader();
                    if (rd.Read())
                    {
                        ver = rd.IsDBNull(0) ? 0 : Convert.ToInt32(rd.GetValue(0));
                        oldSrc = rd.IsDBNull(1) ? "" : rd.GetString(1);
                        oldMode = rd.IsDBNull(2) ? "" : rd.GetString(2);
                    }
                }
                string source = Path.GetFileName(filePath.Trim().Length > 0 ? filePath : oldSrc);
                // F149: ревизия сквозная (ALGO/DATAOUT/DATAIN) — версия не сбрасывается в 1
                ver = Math.Max(ver, ScadaTemplateStore.MaxVersion(cn, tr, name));
                ver = (version.HasValue && version.Value >= 0) ? version.Value : ver + 1;
                string savedAt = DateTime.Now.ToString("yyyy.MM.dd HH:mm");
                // F119.8: режим data-шаблона (по умолчанию «Адрес»)
                string mode = string.IsNullOrWhiteSpace(oldMode) ? "Адрес" : oldMode.Trim();
                using (var del = new OleDbCommand(
                    $@"DELETE FROM [{Schema.ScadaDataInTemplatesTable}] WHERE [Name] = ?", cn, tr))
                {
                    del.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(del, name);
                    del.ExecuteNonQuery();
                }
                using (var ins = new OleDbCommand(
                    $@"INSERT INTO [{Schema.ScadaDataInTemplatesTable}]
                       ([Name], [Body], [FilePath], [Version], [SavedAt], [Mode]) VALUES (?, ?, ?, ?, ?, ?)", cn, tr))
                {
                    ins.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(ins, name);
                    OleDbArgs.Add(ins, body);
                    OleDbArgs.Add(ins, source);
                    OleDbArgs.Add(ins, ver);
                    OleDbArgs.Add(ins, savedAt);
                    OleDbArgs.Add(ins, mode);
                    ins.ExecuteNonQuery();
                }
                tr.Commit();
            }
            catch
            {
                try { tr.Rollback(); } catch { /* соединение могло упасть — не мешаем исходной ошибке */ }
                throw;
            }
        }

        /// <summary>F22: удалить шаблон DataIn по имени (IgnoreCase); true — строка удалена.</summary>
        public bool DeleteDataInTemplate(string name) =>
            DeleteTemplateRow(Schema.ScadaDataInTemplatesTable, name);

        /// <summary>F22: общий DELETE по таблице шаблонов (имя — параметр запроса).</summary>
        private bool DeleteTemplateRow(string table, string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0 || string.IsNullOrEmpty(_dbPath)) return false;
            EnsureTables();
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var cmd = new OleDbCommand($"DELETE FROM [{table}] WHERE [Name] = ?", cn);
                    cmd.CommandTimeout = DbProbe.TimeoutSeconds;
                    OleDbArgs.Add(cmd, n);
                    return cmd.ExecuteNonQuery() > 0;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }

        /// <summary>F13/F71: «Записать привязки в IO_LIST» — заполнить M_BusBlock (имя блока мастера),
        /// M_BusDataOut (путь «Block.DataOut[i]») и, при наличии резервной пары (F68 twin),
        /// M_BusBlockRes (имя reserve-блока) / M_BusDataOutRes (путь reserve-блока с тем же
        /// байтовым индексом) у точек, попавших в пакеты плана; точки с адресацией, не попавшие
        /// ни в один пакет, очищаются (все четыре поля → NULL). Ограничение F9.4 сохраняется:
        /// привязка пишется только для Modbus-сигнала (IO Type «M…»/«COM»). Аудит — Update
        /// по каждому изменённому полю (одна сессия репозитория).</summary>
        public MbBindingsWriteResult WriteBindings(MbPlanResult plan, IIOListRepository repo)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (repo == null) throw new ArgumentNullException(nameof(repo));
            var result = new MbBindingsWriteResult();

            // индекс IO_LIST по Tag (дубли тегов — первая запись)
            var byTag = new Dictionary<string, IoPoint>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in repo.GetAll())
                if (!string.IsNullOrWhiteSpace(p.Tag))
                    byTag.TryAdd(p.Tag!.Trim(), p);

            // ожидаемые привязки: Tag → (main-блок, main-путь, reserve-блок, reserve-путь, IP/Port/SlaveId)
            var wanted = new Dictionary<string, (string Block, string DataOut, string ResBlock, string ResDataOut, int FuncCode, bool BitOffset, int Ip1, int Ip2, int Ip3, int Ip4, int Port, int SlaveId)>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var packet in plan.Packets)
            {
                if (packet.IsReserve) continue; // F68: в IO_LIST — путь main-блока (резерв — в M_Bus*Res)
                foreach (var b in packet.Bindings)
                {
                    // F71: имя/путь reserve-блока пары (пусто, если у пакета нет twin) —
                    // тот же байтовый индекс, что у main (адресация идентична, F68)
                    var resBlock = packet.ReserveTwin?.MasterName ?? "";
                    var resDataOut = resBlock.Length > 0
                        ? $"{resBlock}.{(packet.IsWrite ? "DataIn" : "DataOut")}[{DataOutByteIndex(b.Offset, packet.IsBit)}]"
                        : "";
                    if (b.Tag.Length > 0)
                        wanted[b.Tag] = (b.BlockName, b.DataOutExpr, resBlock, resDataOut, packet.FuncCode, packet.BitOffset,
                            packet.Ip1, packet.Ip2, packet.Ip3, packet.Ip4, packet.Port, packet.SlaveId);
                    // F56: остальные сигналы того же адреса (одна точка адресного пространства) —
                    // тот же блок/путь (и reserve): их M_Bus* обновляются, а не очищаются
                    foreach (var sh in b.SharedTags)
                        if (sh.Length > 0)
                            wanted[sh] = (b.BlockName, b.DataOutExpr, resBlock, resDataOut, packet.FuncCode, packet.BitOffset,
                                packet.Ip1, packet.Ip2, packet.Ip3, packet.Ip4, packet.Port, packet.SlaveId);
                }
            }

            repo.BeginSession();
            try
            {
                foreach (var kv in wanted)
                {
                    if (!byTag.TryGetValue(kv.Key, out var p))
                    {
                        result.NotFound++;
                        continue;
                    }
                    if (!ModbusLinkService.IsModbusSignal(p))
                    {
                        result.Errors.Add(
                            $"привязка не записана: «{kv.Key}» — IO Type «{p.Identification.IoType ?? "?"}» " +
                            "не Modbus-сигнала (нет признака M*/COM)");
                        continue;
                    }
                    p.Modbus ??= new Modbus();
                    p.Modbus.BusBlock = kv.Value.Block;
                    p.Modbus.BusDataOut = kv.Value.DataOut;
                    // F71: reserve-пара (F68 twin) — имя/путь резервного блока либо NULL
                    p.Modbus.BusBlockRes = kv.Value.ResBlock.Length > 0 ? kv.Value.ResBlock : null;
                    p.Modbus.BusDataOutRes = kv.Value.ResDataOut.Length > 0 ? kv.Value.ResDataOut : null;
                    // F85 (p.8): persist edited Function code + bit-offset flag to IO_LIST
                    if (NormalizeFuncCode(p.Modbus.FuncCode) != kv.Value.FuncCode) p.Modbus.FuncCode = kv.Value.FuncCode.ToString("D2");
                    var bo85 = kv.Value.BitOffset ? "1" : "0";
                    if ((p.Modbus.BitOffset ?? "") != bo85) p.Modbus.BitOffset = bo85;
                    // п.8: write back IP/Port to M_SlaveIdMain (preserve mask, update IP/port)
                    string newIp8 = $"{kv.Value.Ip1}.{kv.Value.Ip2}.{kv.Value.Ip3}.{kv.Value.Ip4}";
                    string curMain8 = p.Modbus.SlaveIdMain ?? "";
                    string updMain8;
                    if (curMain8.Length > 0)
                    {
                        updMain8 = Regex.Replace(curMain8, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}", newIp8);
                        if (Regex.IsMatch(updMain8, @"port\s*\d", RegexOptions.IgnoreCase))
                            updMain8 = Regex.Replace(updMain8, @"port\s*\d{1,5}", $"port {kv.Value.Port}", RegexOptions.IgnoreCase);
                        else
                            updMain8 = $"{updMain8} port {kv.Value.Port}";
                    }
                    else
                    {
                        updMain8 = $"{newIp8} port {kv.Value.Port}";
                    }
                    if (updMain8 != curMain8)
                    {
                        p.Modbus.SlaveIdMain = updMain8;
                        result.Warnings.Add($"IP/порт обновлён: «{kv.Key}» {curMain8} → {updMain8}");
                    }
                    if (repo.Update(p) > 0) result.Updated++; // аудит Update по изменённым полям (F7)
                }

                // очистка: адресация есть, а в пакеты точка не попала
                foreach (var p in byTag.Values)
                {
                    if (string.IsNullOrWhiteSpace(p.Modbus?.PlcTag)) continue;
                    if (wanted.ContainsKey(p.Tag!.Trim())) continue;
                    if (string.IsNullOrEmpty(p.Modbus!.BusBlock) && string.IsNullOrEmpty(p.Modbus.BusDataOut)
                        && string.IsNullOrEmpty(p.Modbus.BusBlockRes) && string.IsNullOrEmpty(p.Modbus.BusDataOutRes))
                        continue;
                    if (!ModbusLinkService.IsModbusSignal(p)) continue;
                    p.Modbus.BusBlock = null;
                    p.Modbus.BusDataOut = null;
                    p.Modbus.BusBlockRes = null;   // F71
                    p.Modbus.BusDataOutRes = null; // F71
                    if (repo.Update(p) > 0) result.Cleared++;
                }
                repo.EndSession();
            }
            catch (Exception)
            {
                repo.AbortSession();
                throw;
            }
            return result;
        }

        /// <summary>F85: mark rows generation status (M_GEN_STS). Generated signals get
        /// the value, others are cleared (empty cell).</summary>
        public int MarkGenerationStatus(string tableName, IReadOnlyCollection<string>? generatedTags)
        {
            if (string.IsNullOrEmpty(_dbPath) || !File.Exists(_dbPath) || string.IsNullOrWhiteSpace(tableName))
                return 0;
            new TableCreator(_dbPath).EnsureColumns(tableName);
            var set = new HashSet<string>(generatedTags ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            int marked = 0;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var cn = new OleDbConnection(ConnStr);
                    cn.Open();
                    using var tr = cn.BeginTransaction();
                    try
                    {
                        using (var clr = new OleDbCommand($"UPDATE [{tableName}] SET [M_GEN_STS] = NULL", cn, tr))
                        {
                            clr.CommandTimeout = DbProbe.TimeoutSeconds;
                            clr.ExecuteNonQuery();
                        }
                        using (var upd = new OleDbCommand($"UPDATE [{tableName}] SET [M_GEN_STS] = ? WHERE [Tag] = ?", cn, tr))
                        {
                            upd.CommandTimeout = DbProbe.TimeoutSeconds;
                            foreach (var tag in set)
                            {
                                if (string.IsNullOrWhiteSpace(tag)) continue;
                                upd.Parameters.Clear();
                                OleDbArgs.Add(upd, "сгенерирован");
                                OleDbArgs.Add(upd, tag.Trim());
                                marked += upd.ExecuteNonQuery();
                            }
                        }
                        tr.Commit();
                    }
                    catch
                    {
                        try { tr.Rollback(); } catch { }
                        throw;
                    }
                    return marked;
                }
                catch (OleDbException ex) when (attempt < 3 && DbProbe.IsLockError(ex.Message))
                {
                    System.Threading.Thread.Sleep(300 * attempt);
                }
            }
        }
    }
}



