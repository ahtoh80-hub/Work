using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IO_PJT.Models
{
    /// <summary>F13: политика пакетирования адресов в запрос Modbus (переключатель в окне
    /// «Генерация блоков Modbus (XML)»). Contiguous — разрыв адресов → новый блок
    /// (читаем только нужное); Cover — одно поле min..max, пока Count ≤ лимита (прорехи
    /// читаются вхолостую); FixedSize — фиксированные пакеты по лимиту Count адресов подряд
    /// от начального адреса группы; Gap — как Contiguous, но промежуток ≤ MaxGap
    /// допускается в одном пакете (читается вхолостую), > MaxGap → новый блок.</summary>
    public enum MbPacketPolicy
    {
        Contiguous = 0,
        Cover = 1,
        FixedSize = 2,
        Gap = 3
    }

    /// <summary>F13: привязка одной точки IO_LIST к выходу DataOut блока мастера
    /// (MB_TCP_MASTER_4_1.DataOut[0] — индекс = адрес точки − Address пакета).</summary>
    public sealed class MbBinding
    {
        /// <summary>Тег точки IO_LIST (Tag) — представитель адреса (F56: первый попавшийся).</summary>
        public string Tag { get; set; } = "";

        /// <summary>F71: имя reserve-блока пары (пусто, если у пакета нет twin) — колонка
        /// «Reserve (M_BusBlockRes)» таблицы привязок F13. Заполняется в BuildPlan.</summary>
        public string ReserveBlockName { get; set; } = "";

        /// <summary>F71: путь привязки reserve-блока ({имяРезерва}.DataOut[i]/DataIn[i] с тем же
        /// байтовым индексом, что у main) — колонка «Путь reserve (M_BusDataOutRes)» F13.</summary>
        public string ReserveDataOutExpr { get; set; } = "";

        /// <summary>F56: остальные теги IO_LIST с ТЕМ ЖЕ адресом этой точки (несколько
        /// сигналов на одном адресе — одна точка): при записи привязок получают тот же
        /// путь M_BusBlock/M_BusDataOut (и M_BusBlockRes/M_BusDataOutRes при резерве).</summary>
        public List<string> SharedTags { get; } = new();

        /// <summary>F75: колонки IO_LIST всех точек адреса (параллельно SharedTags; первая
        /// точка адреса — ColumnValues самой привязки) — источник значений объектов
        /// Bit0..Bit15 data-шаблона: марка (M_Marka/колонка маппинга) точки с нужным M_Bit.</summary>
        public List<Dictionary<string, string>> SharedColumns { get; } = new();

        /// <summary>F61: ссылка на пакет привязки (MbPacketPlan) — мастер-detail превью F13:
        /// колонки «Пакет/Контроллер/Станция» таблицы «Привязки DataOut» и фильтр привязок
        /// по выбранному в превью пакету. Заполняется в BuildPlan.</summary>
        public MbPacketPlan? Packet { get; set; }

        /// <summary>F61: направление привязки для превью («чтение»/«запись»).</summary>
        public string Direction => IsWrite ? "запись" : "чтение";

        /// <summary>Адрес точки в устройстве (M_Address).</summary>
        public int Address { get; set; }

        /// <summary>Смещение адреса внутри пакета (Address − Address пакета) — индекс DataOut.</summary>
        public int Offset { get; set; }

        /// <summary>Имя блока мастера пакета (MB_TCP_MASTER_4_1).</summary>
        public string BlockName { get; set; } = "";

        /// <summary>Путь привязки данных: «{BlockName}.DataOut[{Offset}]» для чтения;
        /// F30: для записи (FC05/06/15/16) — «{BlockName}.DataIn[{байт}]» (та же колонка
        /// M_BusDataOut в IO_LIST хранит путь привязки).</summary>
        public string DataOutExpr { get; set; } = "";

        /// <summary>F30: true — привязка записи (пакет FC05/06/15/16, путь DataIn[]).</summary>
        public bool IsWrite { get; set; }

        /// <summary>F13.1: ширина точки в регистрах (1/2) — для выбора пары источников
        /// эталона привязки (REAL 32-бит = 2 регистра).</summary>
        public int Width { get; set; } = 1;

        /// <summary>F13.1: тип значения точки (M_DataType, напр. «32-Bit Floating») —
        /// определяет эталон цепочки привязки (BOOL/INT/DINT/REAL).</summary>
        public string DataType { get; set; } = "";

        /// <summary>F14: типовой алгоритм точки (IO_LIST Typno) — ключ ручного сопоставления
        /// SCADA_TYPNO_MAP (Typno → эталон шаблона привязок). Пуст — точка не участвует
        /// в генерации F14 (отфильтрована в BuildPlan).</summary>
        public string Typno { get; set; } = "";

        /// <summary>F35: колонки IO_LIST СВОЕЙ точки привязки (ColumnValuesOf(IoPoint),
        /// заполняются в BuildPlan) — источник разрешения маппинга «Объекты data-шаблонов»
        /// для этой привязки (пер-точечные значения: адрес 579 → _1130_MXA_01301A из
        /// M_Marka этой точки, а не первой точки пакета). Пусто — колонки пакета.</summary>
        public Dictionary<string, string> ColumnValues { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>F13: план одного запроса (пакета) — ровно один блок мастера из XML-шаблона,
    /// размноженный по пакетам (имя — от имени мастера шаблона + номер пакета).
    /// F34: INPC — параметры пакета редактируются в превью (SlaveId/FuncCode/Address/Count/
    /// TimeoutMs/IP:порт), правки применяются при экспорте.</summary>
    public sealed class MbPacketPlan : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        private int _no;
        /// <summary>Порядковый номер пакета (с 1).</summary>
        public int No { get => _no; set => Set(ref _no, value); }

        private string _station = "";
        /// <summary>Станция Modbus (M_SlaveStation) — для отображения/группировки.</summary>
        public string Station { get => _station; set => Set(ref _station, value ?? ""); }

        private string _controller = "";
        /// <summary>F37: контроллер IO_LIST (Identification.Controller) — ключ группировки
        /// пакетов (Controller, Station, Typno, IP, порт, функция): одна станция в разных
        /// контроллерах даёт раздельные пакеты и своё адресное пространство.</summary>
        public string Controller { get => _controller; set => Set(ref _controller, value ?? ""); }

        // —— параметры запроса (входы MB_TCP_MASTER) ——
        private int _ip1;
        /// <summary>IP-адрес устройства (первый октет из M_SlaveIdMain).</summary>
        public int Ip1 { get => _ip1; set { if (Set(ref _ip1, value)) OnChanged(nameof(Endpoint)); } }
        private int _ip2;
        public int Ip2 { get => _ip2; set { if (Set(ref _ip2, value)) OnChanged(nameof(Endpoint)); } }
        private int _ip3;
        public int Ip3 { get => _ip3; set { if (Set(ref _ip3, value)) OnChanged(nameof(Endpoint)); } }
        private int _ip4;
        public int Ip4 { get => _ip4; set { if (Set(ref _ip4, value)) OnChanged(nameof(Endpoint)); } }

        private int _port = 502;
        /// <summary>Порт Modbus TCP (из M_SlaveIdMain, иначе настройка DefaultPort).</summary>
        public int Port { get => _port; set { if (Set(ref _port, value)) OnChanged(nameof(Endpoint)); } }

        private int _slaveId = 1;
        /// <summary>SlaveId (1-255) — по правилу «станция → SlaveId», иначе DefaultSlaveId.</summary>
        public int SlaveId { get => _slaveId; set => Set(ref _slaveId, value); }

        private string _protocol = "TCP";
        /// <summary>F21: протокол станции из SCADA_MB_SLAVE_RULES («TCP»/«RTU»; без правила —
        /// «TCP»). Определяет, какой мастер-шаблон использовать при генерации (F22).</summary>
        public string Protocol { get => _protocol; set => Set(ref _protocol, value ?? "TCP"); }

        /// <summary>F21: true — станция Modbus RTU (COM-порт/шина вместо TCP/IP).</summary>
        public bool IsRtu => string.Equals(Protocol, "RTU", StringComparison.OrdinalIgnoreCase);

        // —— F68: резервное подключение (main/reserve IP станции) ——
        private bool _isReserve;
        /// <summary>F68: true — резервный twin-пакет (IP из M_SlaveIdBackup/IпReserve
        /// станции): идентичная адресация main-пакету, но свой IP и имя блока.
        /// false — основной (main) пакет.</summary>
        public bool IsReserve { get => _isReserve; set => Set(ref _isReserve, value); }

        private MbPacketPlan? _reserveTwin;
        /// <summary>F68: резервный twin-пакет этого main-пакета (null — у станции нет
        /// reserve IP / RTU). Заполняется в BuildPlan; data-генерация (WriteMulti)
        /// использует имя блока twin-а для нижней половины источников цепочки.</summary>
        public MbPacketPlan? ReserveTwin { get => _reserveTwin; set => Set(ref _reserveTwin, value); }

        /// <summary>F68: подпись соединения для превью («main»/«reserve»).</summary>
        public string ConnectionKind => IsReserve ? "reserve" : "main";

        private bool _bitOffset;
        /// <summary>F75: смещение бит M_Bit (галочка «Смещение бит» в перечне блоков
        /// мастер TCP, превью F13): false — объект Bit_i data-шаблона получает марку
        /// точки с M_Bit = i (0..15); true — M_Bit = i+1 (Bit0 ← 1 … Bit15 ← 16) для
        /// данных с нумерацией битов 1..16. рименяется в WriteMulti при экспорте (F75).</summary>
        public bool BitOffset { get => _bitOffset; set => Set(ref _bitOffset, value); }

        private bool _nameRenamed;
        /// <summary>F69: true — имя блока пакета получено/исправлено автозаменой
        /// спецсимволов (предупреждение «ИМЯ:»). Красная подсветка превью убрана (F72):
        /// сообщения «ИМЯ:» — только в нижнем блоке окна и в журнале событий.</summary>
        public bool NameRenamed { get => _nameRenamed; set => Set(ref _nameRenamed, value); }

        /// <summary>F23/F24: значения колонок IO_LIST первой точки пакета (колонка → текст;
        /// только непустые) — источник токенов {ИмяКолонки} в именах блоков/POU и маппинга
        /// переменных шаблона. Заполняется в BuildPlan.</summary>
        public Dictionary<string, string> ColumnValues { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);

        // F35: VarValues (маппинг входов мастера F23, приоритет в MasterInputValue) удалён —
        // недопустимы скрытые подстановки; входы мастера строго из плана (превью)

        private int _funcCode = 3;
        /// <summary>Код функции чтения (1/2/3/4) — Mode блока MB_TCP_MASTER.</summary>
        public int FuncCode
        {
            get => _funcCode;
            set
            {
                if (!Set(ref _funcCode, value)) return;
                // F34: вычисляемые от кода функции — обновляются в превью при правке
                OnChanged(nameof(Mode));
                OnChanged(nameof(IsBit));
                OnChanged(nameof(IsWrite));
                OnChanged(nameof(Direction));
            }
        }

        /// <summary>Mode входа блока (= код функции чтения).</summary>
        public int Mode => FuncCode;

        private int _address;
        /// <summary>Начальный адрес пакета (минимальный адрес точек пакета).</summary>
        public int Address { get => _address; set => Set(ref _address, value); }

        private string _addressInput = "";
        /// <summary>F14: значение входа Address блока в формате «регистр + адрес»
        /// (FormatBlockAddress при включённой настройке FormatAddress); заполняется
        /// в BuildPlan для отображения в превью.</summary>
        public string AddressInput { get => _addressInput; set => Set(ref _addressInput, value ?? ""); }

        private int _count;
        /// <summary>Число адресов в пакете (Count блока; регистры или биты).</summary>
        public int Count { get => _count; set => Set(ref _count, value); }

        private int _timeoutMs = 200;
        /// <summary>Таймаут ответа, мс (общий тег MB_*_TIMEOUT; min по точкам группы).</summary>
        public int TimeoutMs { get => _timeoutMs; set => Set(ref _timeoutMs, value); }

        /// <summary>true — битовая функция (01/02), Count в битах; false — регистровая (03/04).
        /// F30: 05/15 (запись битов) тоже битовые.</summary>
        public bool IsBit => FuncCode == 1 || FuncCode == 2 || FuncCode == 5 || FuncCode == 15;

        /// <summary>F30: true — пакет записи (FC05/06/15/16); привязки точек пакета —
        /// DataIn[] вместо DataOut[], направление data-цепочки инвертировано (тег → DataIn).</summary>
        public bool IsWrite => FuncCode == 5 || FuncCode == 6 || FuncCode == 15 || FuncCode == 16;

        /// <summary>F30: направление для превью («чтение»/«запись»).</summary>
        public string Direction => IsWrite ? "запись" : "чтение";

        // —— имена/привязки ——
        private string _masterName = "";
        /// <summary>Имя блока мастера пакета (от имени мастера шаблона: MB_TCP_MASTER_4_1 → _4_2, …).</summary>
        public string MasterName { get => _masterName; set => Set(ref _masterName, value ?? ""); }

        private string _firstTag = "";
        /// <summary>Объект-подпись пакета (PLC Tag первого объекта).</summary>
        public string FirstTag { get => _firstTag; set => Set(ref _firstTag, value ?? ""); }

        /// <summary>PLC-теги, попавшие в пакет (M_PlcTag, по порядку адресов).</summary>
        public List<string> Tags { get; } = new();

        /// <summary>Привязки точек пакета к выходам DataOut блока мастера.</summary>
        public List<MbBinding> Bindings { get; } = new();

        /// <summary>Число точек пакета (F56: по адресному пространству — сигналы, делящие
        /// один адрес, считаются одной точкой).</summary>
        public int PointCount => Tags.Count;

        /// <summary>Строка «a.b.c.d:port» для отображения/редактирования (F34: сеттер
        /// парсит введённый адрес — Ip1..Ip4/Port; невалидная строка игнорируется).</summary>
        public string Endpoint
        {
            get => $"{Ip1}.{Ip2}.{Ip3}.{Ip4}:{Port}";
            set
            {
                var parts = (value ?? "").Trim().Split(':', 2);
                var oct = parts[0].Split('.');
                if (parts.Length != 2 || oct.Length != 4) return;
                if (!int.TryParse(parts[1], out int port) || port < 0 || port > 65535) return;
                var ip = new int[4];
                for (int i = 0; i < 4; i++)
                    if (!int.TryParse(oct[i], out ip[i]) || ip[i] < 0 || ip[i] > 255) return;
                Ip1 = ip[0]; Ip2 = ip[1]; Ip3 = ip[2]; Ip4 = ip[3]; Port = port;
            }
        }
    }

    /// <summary>F13: результат планирования блоков (пакеты + статистика/предупреждения).</summary>
    public sealed class MbPlanResult
    {
        /// <summary>Планы пакетов (по одному блоку MB_TCP_MASTER на пакет).</summary>
        public List<MbPacketPlan> Packets { get; } = new();

        /// <summary>Точек с адресацией Modbus (M_PlcTag) — кандидаты.</summary>
        public int WithAddressing { get; set; }

        /// <summary>Точек пропущено (нет M_PlcTag / адресации Modbus).</summary>
        public int SkippedNoAddressing { get; set; }

        /// <summary>Точек с записью (FuncCode 06/15/16 — запись не генерируется).</summary>
        public int SkippedWrite { get; set; }

        /// <summary>Точек с неразборчивым адресом (M_Address не число).</summary>
        public int SkippedBadAddress { get; set; }

        /// <summary>Точек с неразборчивым IP (M_SlaveIdMain не содержит адреса).</summary>
        public int SkippedBadEndpoint { get; set; }

        /// <summary>Точек с неподдерживаемым кодом функции (не 01-04/06).</summary>
        public int SkippedBadFunc { get; set; }

        /// <summary>F14: точек без Typno — вне генерации (не в пакетах, не в привязках).</summary>
        public int SkippedNoTypno { get; set; }

        /// <summary>F56: сигналов, схлопнутых по совпадающей адресации (вторая и последующие
        /// точки одного адреса — одна точка, тег-представитель — первый попавшийся).</summary>
        public int DedupedSignals { get; set; }

        /// <summary>F68: резервных (twin-)пакетов сгенерировано (IP main + reserve у станции).</summary>
        public int ReservePackets { get; set; }

        /// <summary>Предупреждения (разные таймауты в группе, усечённые имена, …).</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>Всего точек во всех пакетах.</summary>
        public int TotalPoints { get { int n = 0; foreach (var p in Packets) n += p.PointCount; return n; } }
    }

    /// <summary>F58: строка превью «все теги выбранной станции» — привязка одной точки пакета
    /// (либо один из её общих адресных тегов F56) плюс контекст пакета через ссылку Packet.
    /// Пакетные колонки грида биндятся путём Packet.* — F34-правки пакета (IP:порт, SlaveId,
    /// FuncCode, Address, Count, Тайм. мс) из этого превью продолжают работать.</summary>
    public sealed class MbStationTagRow
    {
        /// <summary>Пакет-владелец привязки (тот же экземпляр MbPacketPlan, что в плане).</summary>
        public MbPacketPlan Packet { get; set; } = null!;

        /// <summary>Тег IO_LIST (Tag привязки либо общий адресный тег F56).</summary>
        public string Tag { get; set; } = "";

        /// <summary>Роль строки: «точка» — тег-представитель адреса; «общий адрес» —
        /// остальные теги того же адреса (F56, одна точка адресного пространства).</summary>
        public string Role { get; set; } = "точка";

        /// <summary>Типовой алгоритм точки (IO_LIST Typno).</summary>
        public string Typno { get; set; } = "";

        /// <summary>Тип значения точки (M_DataType, напр. «32-Bit Floating»).</summary>
        public string DataType { get; set; } = "";

        /// <summary>Ширина точки в регистрах (1/2).</summary>
        public int Width { get; set; } = 1;

        /// <summary>Адрес точки в устройстве (M_Address).</summary>
        public int Address { get; set; }

        /// <summary>Смещение адреса внутри пакета (индекс DataOut).</summary>
        public int Offset { get; set; }

        /// <summary>Имя блока мастера пакета (M_BusBlock).</summary>
        public string BlockName { get; set; } = "";

        /// <summary>Путь привязки данных (M_BusDataOut: Block.DataOut[i] / DataIn[байт]).</summary>
        public string Path { get; set; } = "";
    }

    /// <summary>F13/F21: правило «станция Modbus (M_SlaveStation) → SlaveId и параметры
    /// станции» — таблица SCADA_MB_SLAVE_RULES. Числовой SlaveId в IO_LIST отсутствует,
    /// поэтому задаётся правилом или значением по умолчанию. F21: станция хранит параметры
    /// подключения (IP main/reserve, протокол, скорость, UART, таймаут, макс. длина) —
    /// авто-поля заполняются из IO_LIST («Заполнить из IO_LIST»), редактируются вручную.</summary>
    public sealed class MbSlaveIdRule : INotifyPropertyChanged
    {
        // F53: INPC — колонка «Генерировать» уведомляет VM (подсказка «Генерить станций X из Y»)
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>ID строки в SCADA_MB_SLAVE_RULES (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get; set; }

        private int _no;
        /// <summary>F53: порядковый номер строки в гриде (только UI, в БД не пишется);
        /// INPC — перенумерация после добавления/удаления строк видна в гриде сразу.</summary>
        public int No
        {
            get => _no;
            set
            {
                if (_no == value) return;
                _no = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(No)));
            }
        }

        private bool _generate = true;
        /// <summary>F53: галочка «Генерировать» — пакеты станции участвуют в экспорте/записи
        /// привязок; снятие галочки исключает станцию (SCADA_MB_SLAVE_RULES.Generate;
        /// у старых строк NULL читается как true).</summary>
        public bool Generate
        {
            get => _generate;
            set
            {
                if (_generate == value) return;
                _generate = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Generate)));
            }
        }

        private string _controller = "";
        /// <summary>F37: контроллер IO_LIST (Identification.Controller); пусто — правило
        /// универсальное (действует для всех контроллеров станции). Сравнение IgnoreCase.
        /// F58: INPC — правка ячейки в гриде пересобирает превью тегов выбранной станции.</summary>
        public string Controller
        {
            get => _controller;
            set
            {
                if (_controller == value) return;
                _controller = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Controller)));
            }
        }

        private string _station = "";
        /// <summary>Станция Modbus (M_SlaveStation, напр. «IMCS EBSM102»); сравнение IgnoreCase.
        /// F58: INPC — правка ячейки в гриде пересобирает превью тегов выбранной станции.</summary>
        public string Station
        {
            get => _station;
            set
            {
                if (_station == value) return;
                _station = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Station)));
            }
        }

        /// <summary>SlaveId устройства (1-255) — вход SlaveId блока MB_TCP_MASTER.</summary>
        public int SlaveId { get; set; } = 1;

        // —— F21: параметры станции (авто из IO_LIST либо вручную) ——

        /// <summary>Основной адрес (M_SlaveIdMain: IP/маска/port либо COM-интерфейс) — авто.</summary>
        public string IpMain { get; set; } = "";

        /// <summary>Резервный адрес (M_SlaveIdBackup) — авто.</summary>
        public string IpReserve { get; set; } = "";

        // F111: split IP fields (M_IP_*), old combined columns stay legacy
        public string IpMaskMain { get; set; } = "";
        public string IpMaskReserve { get; set; } = "";
        public string IpPortMain { get; set; } = "";
        public string IpPortReserve { get; set; } = "";
        public string LegacyIpMain { get; set; } = "";
        public string LegacyIpReserve { get; set; } = "";

        /// <summary>Протокол: «TCP»/«RTU» (эвристика: в IpMain есть IPv4 → TCP, непустой
        /// не-IP → RTU; заполняется для новых/пустых, редактируется вручную).</summary>
        public string Protocol { get; set; } = "";

        /// <summary>Скорость обмена (M_Speed, напр. «100Mbps»/«9600») — авто.</summary>
        public string Speed { get; set; } = "";

        /// <summary>Чётность (вход Parity блока MB_RTU_MASTER; ручное в БД отсутствует).</summary>
        public bool Parity { get; set; }

        /// <summary>Стоп-биты (1/2; вход StopBit) — ручное.</summary>
        public int StopBit { get; set; } = 1;

        /// <summary>Биты данных (7/8; вход DataBit) — ручное.</summary>
        public int DataBit { get; set; } = 8;

        /// <summary>Реверс обмена (reverse) — ручное.</summary>
        public bool Reverse { get; set; }

        /// <summary>Таймаут станции, мс (M_Timeout, «100ms» → 100; 0 — пусто) — авто.</summary>
        public int Timeout { get; set; }

        /// <summary>Максимальная длина пакета (maximum length) — ручное.</summary>
        public int MaxLength { get; set; }

        /// <summary>F133: <b>признак резервирования мастер-блока</b> — станция имеет резервное
        /// подключение: при генерации для каждого основного пакета создаётся пара main + RESERVE
        /// (twin-пакет с резервным IP из правила/точек, F68). false — только основной мастер
        /// (резервные блоки не создаются даже при заполненных резервных IP); NULL в старых БД
        /// читается как true (историческое поведение). Заменил колонку «Мастер шаблона» (F29):
        /// мастер-шаблон теперь выбирается по Typno (F123, M_Typno), затем по протоколу (F125).</summary>
        public bool Reserve
        {
            get => _reserve;
            set
            {
                if (_reserve == value) return;
                _reserve = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Reserve)));
            }
        }
        private bool _reserve = true;

        /// <summary>F29 (устарело, F133): имя шаблона пакетов SCADA_MASTER_TEMPLATES для станции.
        /// Для выбора мастер-шаблона НЕ используется — шаблон берётся по Typno (SCADA_TYPNO_MAP,
        /// F123) либо по протоколу станции (F125). Колонка сохранена в БД, чтобы не терять
        /// данные старых баз; в интерфейсе не показывается.</summary>
        public string MasterTemplate { get; set; } = "";
    }

    /// <summary>F14/F16/F33: правило ручного сопоставления «Typno → (шаблон привязок, эталон,
    /// размер)» — таблица SCADA_TYPNO_MAP. Typno выбирает, из какого именованного шаблона Data_Out
    /// (F16, пусто — основной/текущий шаблон редактора) и какой эталон (Disc OnePOU)
    /// клонировать для сигналов этого алгоритма; все Tag с тем же Typno получают цепочки
    /// этого эталона (по одной цепочке на тег). F33: Size — размер переменной шаблона
    /// (32bit = 4 байта = DataOut[0..3], 16bit = 2, 8bit, bit = каждый DataOut[i] — бит
    /// 0/1, 64bit = 8); заполняется автоматически по выбранному шаблону, пусто — авто по
    /// M_DataType.</summary>
    public sealed class MbTypnoMapRule : INotifyPropertyChanged
    {
        // F33: INPC — колонка «Размер» обновляется в гриде при автозаполнении из шаблона
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        private long _id;
        /// <summary>ID строки в SCADA_TYPNO_MAP (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get => _id; set => Set(ref _id, value); }

        private string _typno = "";
        /// <summary>Типовой алгоритм (IO_LIST Typno, напр. «PID1200-01R»); сравнение IgnoreCase.</summary>
        public string Typno { get => _typno; set => Set(ref _typno, value ?? ""); }

        private string _template = "";
        /// <summary>F16: имя шаблона привязок из SCADA_DATAOUT_TEMPLATES (IgnoreCase);
        /// пусто — основной шаблон (файл/вставленный код редактора).</summary>
        public string Template { get => _template; set => Set(ref _template, value ?? ""); }

        private string _exemplar = "";
        /// <summary>Ключ эталона в шаблоне привязок (Disc/NAME OnePOU: BOOL/INT/DINT/REAL).</summary>
        public string Exemplar { get => _exemplar; set => Set(ref _exemplar, value ?? ""); }

        private string _size = "";
        /// <summary>F33: размер переменной (колонка Size): 32bit/16bit/8bit/bit/64bit;
        /// пусто — авто по M_DataType. Автозаполняется при выборе шаблона привязок.</summary>
        public string Size { get => _size; set => Set(ref _size, value ?? ""); }

        private string _masterTemplate = "";
        /// <summary>F123: имя мастер-шаблона Modbus-блока (SCADA_MASTER_TEMPLATES) для этого
        /// Typno; пусто — шаблон станции (F29) или шаблон по протоколу (TCP/RTU).</summary>
        public string MasterTemplate
        {
            get => _masterTemplate;
            set => Set(ref _masterTemplate, value ?? "");
        }

        /// <summary>F33: допустимые значения размера (первая — пустая = авто по M_DataType).</summary>
        public static readonly string[] ValidSizes = { "", "bit", "8bit", "16bit", "32bit", "64bit" };

        /// <summary>F33: нормализация размера (trim + lower; недопустимое значение → "").</summary>
        public static string NormalizeSize(string? size)
        {
            string v = (size ?? "").Trim().ToLowerInvariant();
            return Array.IndexOf(ValidSizes, v) >= 0 ? v : "";
        }

        /// <summary>F33: размер → число байтов данных (слотов DataOut/DataIn); bit → 1 элемент.</summary>
        public static int SizeBytes(string? size) => NormalizeSize(size) switch
        {
            "8bit" => 1, "16bit" => 2, "32bit" => 4, "64bit" => 8,
            "bit" => 1, _ => 0
        };

        /// <summary>F33: размер → число регистров в запросе (FC03/04/06/16);
        /// bit/пусто → 0 (для битовых функций ширина всегда 1 адрес).</summary>
        public static int SizeRegisters(string? size) => NormalizeSize(size) switch
        {
            "8bit" => 1, "16bit" => 1, "32bit" => 2, "64bit" => 4, _ => 0
        };
    }

    /// <summary>F33 (этап 7): строка маппинга объекта data-шаблона — «переменная шаблона
    /// (блок-константа 34 / тег 31, кроме источников .DataOut[/.DataIn[ и приёмника-тега)
    /// → колонка IO_LIST / строковый шаблон «{Кол}…» / литерал». Хранится в
    /// SCADA_TEMPLATE_VARS (Scope=dataout для чтения, datain для записи;
    /// TemplateName — имя data-шаблона, Var — имя объекта).</summary>
    public sealed class MbDataTemplateVarRow : INotifyPropertyChanged
    {
        // F85: INPC so the bit ComboBox reacts to BitMode changes live.
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        public string TemplateName { get; set; } = "";
        public string Direction { get; set; } = "";
        public string Var { get; set; } = "";
        private string _ioColumn = "";
        /// <summary>F127.1: INPC — вставка свойств обновляет грид сразу (без перезагрузки).</summary>
        public string IoColumn { get => _ioColumn; set => Set(ref _ioColumn, value ?? ""); }
        private string _literal = "";
        /// <summary>F127.1: INPC — вставка свойств обновляет грид сразу.</summary>
        public string Literal { get => _literal; set => Set(ref _literal, value ?? ""); }

        private string _bitMode = "";
        public string BitMode { get => _bitMode; set { if (Set(ref _bitMode, value ?? "") && _bitMode.IndexOf('/') < 0) BitNo = ""; } }

        private bool _modeEditable = true;
        /// <summary>F119.9: можно задавать режим объекта («Адрес»/«Адрес/бит»). false — шаблон
        /// в режиме Tagname: режим объекта не показывается и не применяется (ячейка пустая).</summary>
        public bool ModeEditable { get => _modeEditable; set => Set(ref _modeEditable, value); }

        private string _bitNo = "";
        public string BitNo { get => _bitNo; set => Set(ref _bitNo, value ?? ""); }
        private string _nameSuffix = "";
        public string NameSuffix { get => _nameSuffix; set => Set(ref _nameSuffix, value ?? ""); }

        private string _defaultEnding = "";
        /// <summary>F150: окончание имени из шаблона — хвост после имени блока мастера
        /// («.Busy», «.Error», «_LINK»). Только для отображения (колонка «По шаблону»):
        /// в БД не пишется; применяется, когда «Окончание» пустое.</summary>
        public string DefaultEnding { get => _defaultEnding; set => Set(ref _defaultEnding, value ?? ""); }
    }

    /// <summary>F16: именованный шаблон привязок Data_Out — таблица SCADA_DATAOUT_TEMPLATES.
    /// Каждый сохранённый шаблон (файл или вставленный код, присвоено имя) может
    /// использоваться в генерации: Typno → имя шаблона в SCADA_TYPNO_MAP.</summary>
    public sealed class MbDataOutTemplate
    {
        /// <summary>ID строки в SCADA_DATAOUT_TEMPLATES (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get; set; }

        /// <summary>Имя шаблона (идентификатор для SCADA_TYPNO_MAP); IgnoreCase, уникально.</summary>
        public string Name { get; set; } = "";

        /// <summary>XML-тело шаблона (BufScadaPOUS с эталонами BOOL/INT/DINT/REAL).</summary>
        public string Body { get; set; } = "";

        /// <summary>F81: имя файла-источника БЕЗ пути (пусто — сохранён «из кода»);
        /// пути к файлам не хранятся — шаблон живёт только в БД.</summary>
        public string FilePath { get; set; } = "";

        /// <summary>F81: версия шаблона — +1 при каждом сохранении.</summary>
        public int Version { get; set; }

        /// <summary>F81: дата последнего сохранения, «yyyy.MM.dd HH:mm» (2026.11.10 18:30).</summary>
        public string SavedAt { get; set; } = "";

        /// <summary>F119.8: режим шаблона — «Адрес» / «Адрес/бит» / «Tagname» (data-шаблоны
        /// по умолчанию «Адрес»).</summary>
        public string Mode { get; set; } = "Адрес";
    }

    /// <summary>F22: именованный мастер-шаблон блоков Modbus — таблица SCADA_MASTER_TEMPLATES.
    /// Protocol (TCP/RTU) выбирает шаблон для пакетов соответствующей станции при экспорте;
    /// эвристика при сохранении: в имени есть «RTU» → RTU, иначе TCP.</summary>
    public sealed class MbMasterTemplate
    {
        /// <summary>ID строки в SCADA_MASTER_TEMPLATES (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get; set; }

        /// <summary>Имя шаблона (идентификатор для SCADA_MB_SETTINGS MasterTcp/RtuTemplateName).</summary>
        public string Name { get; set; } = "";

        /// <summary>Протокол шаблона: «TCP»/«RTU» (нормализуется при сохранении).</summary>
        public string Protocol { get; set; } = "TCP";

        /// <summary>XML-тело шаблона (BufScadaPOUS с блоком мастера).</summary>
        public string Body { get; set; } = "";

        /// <summary>F81: имя файла-источника БЕЗ пути (пусто — сохранён «из кода»).</summary>
        public string FilePath { get; set; } = "";

        /// <summary>F81: версия шаблона — +1 при каждом сохранении.</summary>
        public int Version { get; set; }

        /// <summary>F81: дата последнего сохранения, «yyyy.MM.dd HH:mm».</summary>
        public string SavedAt { get; set; } = "";
    }

    /// <summary>F22: именованный шаблон привязок DataIn — таблица SCADA_DATAIN_TEMPLATES
    /// (вход DataIn = массив записи в Slave). Хранение/список/маппинг F23; генерации
    /// привязок DataIn нет — шаблоны добавляются по мере появления.</summary>
    public sealed class MbDataInTemplate
    {
        /// <summary>ID строки в SCADA_DATAIN_TEMPLATES (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get; set; }

        /// <summary>Имя шаблона (из имени файла при загрузке); IgnoreCase, уникально.</summary>
        public string Name { get; set; } = "";

        /// <summary>XML-тело шаблона.</summary>
        public string Body { get; set; } = "";

        /// <summary>F81: имя файла-источника БЕЗ пути (пусто — сохранён «из кода»).</summary>
        public string FilePath { get; set; } = "";

        /// <summary>F81: версия шаблона — +1 при каждом сохранении.</summary>
        public int Version { get; set; }

        /// <summary>F81: дата последнего сохранения, «yyyy.MM.dd HH:mm».</summary>
        public string SavedAt { get; set; } = "";

        /// <summary>F119.8: режим шаблона — «Адрес» / «Адрес/бит» / «Tagname» (по умолчанию
        /// «Адрес»; Tagname — генерация по записям IO_LIST).</summary>
        public string Mode { get; set; } = "Адрес";
    }

    /// <summary>F23: строка маппинга «переменная (вход) мастер-шаблона → колонка IO_LIST
    /// или литерал» — таблица SCADA_TEMPLATE_VARS (Scope='master'; dataout/datain — скрытые
    /// скоупы для будущего применения). Приоритет: IoColumn (значение колонки первой точки
    /// пакета) → Literal → источник из плана (SlaveId/Mode/Address/Count/TimeOut).</summary>
    public sealed class MbTemplateVar
    {
        /// <summary>ID строки в SCADA_TEMPLATE_VARS (COUNTER); 0 — ещё не сохранено.</summary>
        public long Id { get; set; }

        /// <summary>Скоуп: «master»/«dataout»/«datain».</summary>
        public string Scope { get; set; } = "master";

        /// <summary>Имя шаблона-владельца (пусто — общий маппинг скоупа).</summary>
        public string TemplateName { get; set; } = "";

        /// <summary>Переменная — имя входа мастера (SlaveId/TimeOut/Mode/Address/Count/…).</summary>
        public string Var { get; set; } = "";

        /// <summary>Колонка IO_LIST (FieldRegistry); пусто — используется Literal.</summary>
        public string IoColumn { get; set; } = "";

        /// <summary>Фиксированное значение, когда колонка не задана.</summary>
        public string Literal { get; set; } = "";

        /// <summary>F80: режим привязки объекта: «Адрес» — тег по адресу точки;
        /// «Адрес/бит» — адрес + M_Bit = BitNo; пусто — прежнее поведение
        /// (F75-авто по имени Bit_i с «Смещением бит»).</summary>
        public string BitMode { get; set; } = "";

        /// <summary>F80: искомый номер бита (0..15, значение M_Bit) при режиме «Адрес/бит».</summary>
        public string BitNo { get; set; } = "";

        /// <summary>F101: Окончание имени объекта мастер-шаблона («.Busy», «_LINK»):
        /// итоговое имя = авто-имя мастера пакета + окончание; пусто — окончание из шаблона.</summary>
        public string NameSuffix { get; set; } = "";
    }

    /// <summary>F31: строка объединённого перечня data-шаблонов окна генерации — шаблон
    /// привязок чтения (SCADA_DATAOUT_TEMPLATES, «DataOut[] → тег») или записи
    /// (SCADA_DATAIN_TEMPLATES, «тег → DataIn[]»). Тело (Body) живёт в исходных списках —
    /// строка только отображает принадлежность и путь.</summary>
    /// <summary>F101: объект мастер-шаблона (перечень «Объекты мастер-шаблона»): блок 31/34
    /// шаблона пакетов, кроме блоков мастера и блоков-источников.</summary>
    public sealed class MasterTemplateObject
    {
        /// <summary>Имя объекта (Info блока шаблона).</summary>
        public string Name { get; set; } = "";

        /// <summary>GROBJTYPE блока: 34 — константа, 31 — тег.</summary>
        public int GrobjType { get; set; }

        /// <summary>Окончание имени по умолчанию: хвост после токена мастера («.Busy», «_LINK»);
        /// пусто — токена в имени нет.</summary>
        public string DefaultEnding { get; set; } = "";
    }
    public sealed class MbDataTemplateRow : INotifyPropertyChanged
    {
        // F149: INPC — после замены шаблона из файла перечень сразу показывает новую
        // версию и время импорта (раньше ячейки оставались со значениями на момент открытия окна)
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        private string _kind = "чтение";
        /// <summary>Направление: «чтение» (DataOut) / «запись» (DataIn) / «логика» (ALGO).</summary>
        public string Kind
        {
            get => _kind;
            set
            {
                if (!Set(ref _kind, value ?? "чтение")) return;
                OnChanged(nameof(IsWrite));
                OnChanged(nameof(IsLogic));
            }
        }

        /// <summary>true — шаблон записи (SCADA_DATAIN_TEMPLATES).</summary>
        public bool IsWrite => Kind == "запись";

        /// <summary>F112: simple logic template (no DataOut/DataIn blocks).</summary>
        public bool IsLogic => Kind == "логика";

        private string _name = "";
        /// <summary>Имя шаблона (ключ SCADA_TYPNO_MAP / идентификатор).</summary>
        public string Name { get => _name; set => Set(ref _name, value ?? ""); }

        private string _filePath = "";
        /// <summary>F81: имя файла-источника БЕЗ пути (пусто — сохранён «из кода»).</summary>
        public string FilePath { get => _filePath; set => Set(ref _filePath, value ?? ""); }

        private int _version;
        /// <summary>F81: версия шаблона — +1 при каждом сохранении (F149: не сбрасывается
        /// при смене вида шаблона — ревизия сквозная по трём хранилищам).</summary>
        public int Version { get => _version; set => Set(ref _version, value); }

        private string _savedAt = "";
        /// <summary>F81: дата последнего сохранения, «yyyy.MM.dd HH:mm».</summary>
        public string SavedAt { get => _savedAt; set => Set(ref _savedAt, value ?? ""); }

        private string _mode = "";
        /// <summary>F119.8: режим шаблона («Адрес» / «Адрес/бит» / «Tagname») — для перечня
        /// «Data-шаблоны»; у логики по умолчанию Tagname.</summary>
        public string Mode { get => _mode; set => Set(ref _mode, value ?? ""); }
    }

    /// <summary>F13/F71: итог записи привязок в IO_LIST (M_BusBlock / M_BusDataOut /
    /// M_BusBlockRes / M_BusDataOutRes) — кнопка «Записать привязки в IO_LIST».</summary>
    public sealed class MbBindingsWriteResult
    {
        /// <summary>Обновлено точек IO_LIST (изменены привязки M_Bus*).</summary>
        public int Updated { get; set; }

        /// <summary>Очищено точек (есть адресация M_PlcTag, но в пакеты не попали — привязки сняты).</summary>
        public int Cleared { get; set; }

        /// <summary>Тегов привязок не найден в IO_LIST.</summary>
        public int NotFound { get; set; }

        /// <summary>Ошибки (не Modbus-сигнал по IO Type и т.п. — привязка не записана).</summary>
        public List<string> Errors { get; } = new();

        /// <summary>п.8: предупреждения (расхождение IP/Port при обратной записи в M_SlaveIdMain).</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>Итоговый текст для MessageBox.</summary>
        public string Summary =>
            $"Привязки записаны в IO_LIST: обновлено точек: {Updated}; очищено (не в пакетах): {Cleared}; " +
            $"тегов не найдено: {NotFound}; ошибок: {Errors.Count}" +
            (Warnings.Count > 0 ? $"; предупреждений: {Warnings.Count}" : "");
    }

    /// <summary>F13: настройки генерации блоков Modbus (XML) — персистятся в SCADA_MB_SETTINGS
    /// (Name/Value), переживают перезапуск. Значения по умолчанию сняты с образца
    /// «MB_TCP_MASTER_пример.xml» и документации блока (IO_PJT/Modbus RTU_TCP block.md).</summary>
    public sealed class ScadaMbGenSettings : INotifyPropertyChanged
    {
        // F33: уведомление UI об изменении свойства — TwoWay-привязки окна F13 («Обзор»,
        // выбор шаблонов) сразу отражаются в полях формы
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        // —— пакетирование ——
        private MbPacketPolicy _policy = MbPacketPolicy.Contiguous;
        /// <summary>Политика пакетирования (по умолчанию — непрерывные диапазоны).</summary>
        public MbPacketPolicy Policy { get => _policy; set => Set(ref _policy, value); }

        private int _maxCountRegisters = 100;
        /// <summary>F20: максимум регистров в пакете (FC03/04); фактический лимит =
        /// min(MaxCountRegisters, 123 — лимит блока). 0 — без ограничения пользователя
        /// (= константа блока). Валидация: 0..123 (подрезка min с MaxRegisters).</summary>
        public int MaxCountRegisters { get => _maxCountRegisters; set => Set(ref _maxCountRegisters, value); }

        private int _maxCountBits = 100;
        /// <summary>F20: максимум битов в пакете (FC01/02); фактический лимит =
        /// min(MaxCountBits, 246 — лимит блока). 0 — без ограничения пользователя
        /// (= константа блока). Валидация: 0..246 (подрезка min с MaxBits).</summary>
        public int MaxCountBits { get => _maxCountBits; set => Set(ref _maxCountBits, value); }

        private int _maxGap = 0;
        /// <summary>F13.1: допустимый промежуток адресов внутри пакета (политика Gap):
        /// разрыв ≤ MaxGap — сигналы в одном блоке (прореха читается вхолостую),
        /// > MaxGap — новый блок. 0 — без промежутков (= Contiguous).</summary>
        public int MaxGap { get => _maxGap; set => Set(ref _maxGap, value); }

        private bool _splitByControllerStation = true;
        /// <summary>F37: экспорт отдельными файлами «Контроллер_Станция_№» (блоки Modbus) +
        /// «Контроллер_Станция_Typno_№» (data-объекты по Typno) в выбранную папку;
        /// false — исторический сводный экспорт (один PousXml + «_bindings.xml» рядом
        /// с файлом из диалога сохранения).</summary>
        public bool SplitByControllerStation
        {
            get => _splitByControllerStation;
            set => Set(ref _splitByControllerStation, value);
        }

        private int _dataPacketsPerPage = 1;
        /// <summary>F38: сколько пакетов data (файл привязок) помещается на одном POU
        /// (странице). Пакет атомарен — целиком размещается на одном POU; пакеты
        /// группируются по N подряд в один OnePOU (имя POU — по первому пакету чанка,
        /// зазор между пакетами не даёт цепочкам наложиться). 1 — историческое
        /// «один POU на пакет» (F13). Минимум функционально — 1 (все данные одного
        /// Modbus-пакета на одном POU выполняются всегда).</summary>
        public int DataPacketsPerPage
        {
            get => _dataPacketsPerPage;
            set => Set(ref _dataPacketsPerPage, value);
        }

        private int _dataChainGap = 0;
        /// <summary>F61: дополнительный зазор между цепочками data (шаблонами привязок)
        /// внутри POU файла привязок, px: к вертикальному шагу цепочки (ChainStep — высота
        /// bbox эталона + отступ) прибавляется этот зазор. 0 (default) — историческая
        /// плотная раскладка (цепочки вплотную, XML байт-в-байт как раньше).</summary>
        public int DataChainGap { get => _dataChainGap; set => Set(ref _dataChainGap, value); }

        private int _dataPacketGap = 10;
        /// <summary>F63: вертикальный зазор между пакетами чанка (несколькими пакетами
        /// data на одном POU файла привязок, F38), px. 0 — пакеты вплотную (без наложения).
        /// До F63 был жёсткими +100; теперь default 10, настраивается.</summary>
        public int DataPacketGap { get => _dataPacketGap; set => Set(ref _dataPacketGap, value); }

        private int _dataChainStep = 0;
        /// <summary>F64: вертикальный шаг между цепочками data (шаблонами привязок) внутри
        /// POU файла привязок, px. 0 (default) — естественный шаг шаблона (высота bbox
        /// эталона + отступ, историческое поведение); > 0 — жёсткий шаг, задаётся глобально
        /// для всех цепочек. Зазор DataChainGap прибавляется сверх шага.</summary>
        public int DataChainStep { get => _dataChainStep; set => Set(ref _dataChainStep, value); }

        private bool _removeUnboundBitObjects = false;
        /// <summary>F105: удалять непривязанные битовые объекты (BIT0..BIT15) при генерации
        /// data-цепочек: бит не найден в IO_LIST (M_Bit) или у точки пустая M_Marka →
        /// блок/связь/карточка не создаются, объект не попадает в файл привязок. Строка
        /// маппинга {M_Marka} или литерал сама по себе не считается привязкой марки;
        /// объект сохраняется, если выбран режим «Адрес». Default false — регресс
        /// (историческое поведение).</summary>
        public bool RemoveUnboundBitObjects
        {
            get => _removeUnboundBitObjects;
            set => Set(ref _removeUnboundBitObjects, value);
        }

        private bool _logicByControllerOnly = false;
        /// <summary>F119.8: генерировать логику (режим Tagname) одним файлом на КОНТРОЛЛЕР
        /// (массовая генерация, станции игнорируются). Default false — по (Контроллер, Станция).</summary>
        public bool LogicByControllerOnly
        {
            get => _logicByControllerOnly;
            set => Set(ref _logicByControllerOnly, value);
        }

        private string _pouCommentPattern = "";
        /// <summary>F61: шаблон комментария (Disc) POU основного файла BufScadaPOUS.
        /// Пусто (default) — Disc шаблона (историческое поведение). Токены те же, что в
        /// PouNamePattern: {Master}, {Seq}, {Slave}, {Station}, {Controller}, {Ip},
        /// {Port}, {Func}, {Date}, {Time}, {ИмяКолонки}; текст — свободный (пробелы
        /// допустимы, санитизации имени нет).</summary>
        public string PouCommentPattern
        {
            get => _pouCommentPattern;
            set => Set(ref _pouCommentPattern, value ?? "");
        }

        private string _dataOutPouCommentPattern = "";
        /// <summary>F61: шаблон комментария (Disc) POU файла привязок (один на POU чанка,
        /// контекст — первый пакет чанка, как у имени POU). Пусто (default) — Disc=""
        /// (слово «Обработка» захардкожено больше не ставится). Токены те же, что в
        /// DataOutPouNamePattern.</summary>
        public string DataOutPouCommentPattern
        {
            get => _dataOutPouCommentPattern;
            set => Set(ref _dataOutPouCommentPattern, value ?? "");
        }

        private int _defaultPort = 502;
        /// <summary>Порт по умолчанию, если в M_SlaveIdMain не указан (Modbus TCP — 502).</summary>
        public int DefaultPort { get => _defaultPort; set => Set(ref _defaultPort, value); }

        private int _defaultSlaveId = 1;
        /// <summary>SlaveId по умолчанию, если станция не описана правилом SCADA_MB_SLAVE_RULES.</summary>
        public int DefaultSlaveId { get => _defaultSlaveId; set => Set(ref _defaultSlaveId, value); }

        private int _defaultTimeoutMs = 200;
        /// <summary>Таймаут по умолчанию, мс, если M_Timeout пуст (ивалон — 200).</summary>
        public int DefaultTimeoutMs { get => _defaultTimeoutMs; set => Set(ref _defaultTimeoutMs, value); }

        /// <summary>F22: копия настроек — для второго прохода Write по RTU-шаблону
        /// (с BaseT11Id/BaseCardId, сдвинутыми за пределы первого результата).</summary>
        public ScadaMbGenSettings Clone() => new ScadaMbGenSettings
        {
            Policy = Policy, MaxCountRegisters = MaxCountRegisters, MaxCountBits = MaxCountBits,
            MaxGap = MaxGap, DefaultPort = DefaultPort, DefaultSlaveId = DefaultSlaveId,
            SplitByControllerStation = SplitByControllerStation, // F37
            DefaultTimeoutMs = DefaultTimeoutMs, // F108: TemplateMode/TemplateFilePath/DataOutTemplateMode/DataOutTemplateFilePath убраны — шаблоны только из БД
            MasterTcpTemplateName = MasterTcpTemplateName, MasterRtuTemplateName = MasterRtuTemplateName,
            BlockNamePattern = BlockNamePattern, BlockNamePatternRtu = BlockNamePatternRtu,
            BlockNamePatternReserve = BlockNamePatternReserve, // F68
            BlockTokenReserve = BlockTokenReserve, // F69
            PouNamePattern = PouNamePattern, DataOutPouNamePattern = DataOutPouNamePattern,
            FormatAddress = FormatAddress, BaseT11Id = BaseT11Id, BaseCardId = BaseCardId,
            ColumnsPerRow = ColumnsPerRow, RowStep = RowStep, ColumnStep = ColumnStep,
            DataPacketsPerPage = DataPacketsPerPage, // F38
            DataChainGap = DataChainGap, // F61
            DataPacketGap = DataPacketGap, // F63
            DataChainStep = DataChainStep, // F64
            RemoveUnboundBitObjects = RemoveUnboundBitObjects, // F105
            LogicByControllerOnly = LogicByControllerOnly, // F119.8
            PouCommentPattern = PouCommentPattern, DataOutPouCommentPattern = DataOutPouCommentPattern // F61
        };

        // —— XML-шаблон (F108: TemplateMode/TemplateFilePath удалены — шаблоны только из БД) ——
        private string _masterTcpTemplateName = "";
        /// <summary>F22: имя мастер-шаблона Modbus TCP из SCADA_MASTER_TEMPLATES, которым
        /// генерируются пакеты TCP; пуст — текущий шаблон редактора (историческое).</summary>
        public string MasterTcpTemplateName { get => _masterTcpTemplateName; set => Set(ref _masterTcpTemplateName, value ?? ""); }

        private string _masterRtuTemplateName = "";
        /// <summary>F22: имя мастер-шаблона Modbus RTU из SCADA_MASTER_TEMPLATES для пакетов
        /// RTU-станций; пуст — RTU-пакеты пропускаются с предупреждением.</summary>
        public string MasterRtuTemplateName { get => _masterRtuTemplateName; set => Set(ref _masterRtuTemplateName, value ?? ""); }

        // —— F13.1: шаблон привязок (out → tagname) и имя блока ——
        // F108: DataOutTemplateMode/DataOutTemplateFilePath удалены — шаблон только из БД
        // F135: «основной data-шаблон» (Settings.DataOutTemplateName) удалён — шаблон
        // привязок выбирается ТОЛЬКО правилом «Typno → шаблон привязок» (SCADA_TYPNO_MAP)

        private string _blockNamePattern = "";
        /// <summary>F13.1: шаблон имени блока мастера. Пуст — историческое правило
        /// (цифры имени шаблона + номер пакета). Иначе — маска с токенами:
        /// {Seq} — номер пакета, {Slave} — SlaveId, {Station} — станция M_SlaveStation,
        /// {Ip} — IP через «_», {Func} — код функции. Пример: «MB_TCP_Master_{Slave}_{Seq}».</summary>
        public string BlockNamePattern { get => _blockNamePattern; set => Set(ref _blockNamePattern, value ?? ""); }

        private string _blockNamePatternRtu = "";
        /// <summary>F14: шаблон имени блока для Modbus RTU (мастер шаблона с «RTU» в имени).
        /// Пуст — fallback на BlockNamePattern. Токены те же.</summary>
        public string BlockNamePatternRtu { get => _blockNamePatternRtu; set => Set(ref _blockNamePatternRtu, value ?? ""); }

        private string _blockNamePatternReserve = "";
        /// <summary>F68: шаблон имени РЕЗЕРВНОГО блока мастера TCP (twin-пакет с IP из
        /// M_SlaveIdBackup). Пуст — имя main-блока пакета + «_reserve». Токены те же,
        /// что у BlockNamePattern ({Seq}/{Slave}/{Station}/{Ip}/{Func}/{Port}/{ИмяКолонки});
        /// {Ip} резолвится в резервный IP пакета.</summary>
        public string BlockNamePatternReserve { get => _blockNamePatternReserve; set => Set(ref _blockNamePatternReserve, value ?? ""); }

        private string _blockTokenReserve = "";
        /// <summary>F69: токен reserve-блока в шаблонах (например NAME_PACK_TCP_RESERVE) —
        /// вхождение в имени объекта логики/data-шаблона заменяется на сгенерённое имя
        /// reserve-блока пакета. Пусто — reserve-подмена не выполняется. main-токен —
        /// имя блока мастера шаблона (MasterNameBase), задаётся автоматически.</summary>
        public string BlockTokenReserve { get => _blockTokenReserve; set => Set(ref _blockTokenReserve, value ?? ""); }

        private string _pouNamePattern = "";
        /// <summary>F17: шаблон имени POU в основном файле BufScadaPOUS (мастер-блоки).
        /// Пуст — историческое поведение: NAME из шаблона (MB_Master_4). Токены:
        /// {Master} — имя мастера шаблона, {Station}/{Slave}/{Ip}/{Port}/{Func}/{Seq} —
        /// контекст ПЕРВОГО пакета (POU один на все пакеты), {Date}/{Time} — момент экспорта.</summary>
        public string PouNamePattern { get => _pouNamePattern; set => Set(ref _pouNamePattern, value ?? ""); }

        private string _dataOutPouNamePattern = "";
        /// <summary>F17: шаблон имени POU в файле привязок (dataout) — один POU на пакет.
        /// Пуст — историческое поведение: NAME = имя блока мастера пакета
        /// (MB_TCP_MASTER_4_1). Токены: {Master} — имя блока мастера пакета, {Seq} — №
        /// пакета, {Slave}, {Station}, {Ip}, {Port}, {Func}, {Date}/{Time}; дубли имени
        /// внутри файла получают суффиксы _2, _3 (SCADA требует уникальности POU).</summary>
        public string DataOutPouNamePattern { get => _dataOutPouNamePattern; set => Set(ref _dataOutPouNamePattern, value ?? ""); }

        private bool _formatAddress = true;
        /// <summary>F14: формат входа Address блока: true (default) — «регистр + адрес»
        /// (FC3: 1 → 4001, 602 → 4602, 1506 → 41506; адрес ≥ 10000 — как есть);
        /// false — сырой адрес M_Address.</summary>
        public bool FormatAddress { get => _formatAddress; set => Set(ref _formatAddress, value); }

        // —— графика/раскладка ——
        private int _baseT11Id = 1000000;
        /// <summary>Стартовый T11ID для клонов шаблона (уникальность — счётчиком от максимума шаблона).</summary>
        public int BaseT11Id { get => _baseT11Id; set => Set(ref _baseT11Id, value); }

        private int _baseCardId = 500000;
        /// <summary>Стартовый cardId для клонов (уникальность — счётчиком, шаг 10).</summary>
        public int BaseCardId { get => _baseCardId; set => Set(ref _baseCardId, value); }

        private int _columnsPerRow = 2;
        /// <summary>Число запросов в строке раскладки POU (ивалон — 2).</summary>
        public int ColumnsPerRow { get => _columnsPerRow; set => Set(ref _columnsPerRow, value); }

        private int _rowStep = 560;
        /// <summary>Шаг по вертикали между запросами, px.</summary>
        public int RowStep { get => _rowStep; set => Set(ref _rowStep, value); }

        private int _columnStep = 1150;
        /// <summary>Шаг по горизонтали между запросами, px.</summary>
        public int ColumnStep { get => _columnStep; set => Set(ref _columnStep, value); }
    }
}


