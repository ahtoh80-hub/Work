using System;
using System.Collections.Generic;
using System.Linq;

namespace IO_PJT.Models
{
    /// <summary>F142: каталог библиотеки типов SCADA — результат разбора экспорта
    /// (например «Библиотека.xml», SCADATA_VER 29): группы типов → типы → шаблоны схем (TEMPLATES),
    /// объекты ISA (ISAOBJLIST), каналы (OBJTYPEPARAMS/PARAM), записи HMI (OBJMS/MSONE).
    /// Разбор потоковый (XmlReader), дерево типов читается по одному элементу.</summary>
    public sealed class ScadaLibraryCatalog
    {
        /// <summary>Полный путь к разобранному файлу.</summary>
        public string FilePath { get; set; } = "";

        /// <summary>Версия формата из дерева (<c>SCADATA_VER/@VER</c>), например «29».</summary>
        public string FormatVersion { get; set; } = "";

        /// <summary>Текст секции (<c>SECTION/@Text</c>), например «ТЕХ.ОБЪЕКТЫ».</summary>
        public string SectionText { get; set; } = "";

        /// <summary>SHA-256 файла — отпечаток редакции библиотеки (совет спецификации v29).</summary>
        public string Sha256 { get; set; } = "";

        /// <summary>Размер файла в байтах.</summary>
        public long FileBytes { get; set; }

        /// <summary>Группы типов (в экспорте — <c>OTHER/OBJTYPE</c> с вложенными <c>CHILD/OBJTYPE</c>).</summary>
        public List<ScadaLibraryGroup> Groups { get; } = new();

        /// <summary>Плоский список библиотечных типов (в порядке файла).</summary>
        public List<ScadaLibraryType> Types { get; } = new();

        /// <summary>Плоский список шаблонов схем (TEMPLATES/TEMPLATE).</summary>
        public List<ScadaLibraryTemplate> Templates { get; } = new();

        /// <summary>F156: палитра цветовых стилей проекта (<c>COLORSTYLES/rec</c>) в порядке файла.
        /// В шаблонах цвет подписи хранится НЕ цветом, а ссылкой на стиль
        /// (<c>0x20000000 | (ID − 1)</c>), поэтому без этой палитры импорт SCADA не может
        /// определить заливку и пишет «Ошибка определения BrushColor … не найден раздел:
        /// "COLORSTYLES"», подставляя красный.</summary>
        public List<ScadaLibraryColorStyle> ColorStyles { get; } = new();

        /// <summary>F156: исходный текст записей палитры (по записи на строку) — им заполняется
        /// поле «Цветовые стили» параметров POU.</summary>
        public string ColorStylesText { get; set; } = "";

        /// <summary>F156: число записей палитры цветовых стилей.</summary>
        public int ColorStyleCount => ColorStyles.Count;

        /// <summary>F156: запись палитры по её ID (ID = индекс ссылки + 1).</summary>
        public ScadaLibraryColorStyle? FindColorStyle(long id) => ColorStyles.FirstOrDefault(c => c.Id == id);

        /// <summary>Предупреждения разбора (пустой шаблон, DEFPOUID без шаблона, неразрешённые концы).</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>Число примитивов по GROBJTYPE (20/21 — соединения, 31 — канал, 34 — константа, …).</summary>
        public Dictionary<string, int> PrimitiveTypeCounts { get; } = new(StringComparer.Ordinal);

        public int TypeCount => Types.Count;
        public int TemplateCount => Templates.Count;
        public int PrimitiveCount => Templates.Sum(t => t.Primitives.Count);
        public int EdgeCount => Templates.Sum(t => t.Edges.Count);
        public int IsaCount => Types.Sum(t => t.IsaObjects.Count);
        public int ChannelCount => Types.Sum(t => t.Channels.Count);
        public int HmiCount => Types.Sum(t => t.HmiMnemoCount + t.HmiWindowCount);

        /// <summary>Соединений с концом, указывающим на отсутствующий примитив (диагностика «missing»).</summary>
        public int UnresolvedEdgeCount => Templates.Sum(t => t.UnresolvedEdgeCount);

        /// <summary>Шаблонов без примитивов (в реальной библиотеке 7).</summary>
        public int EmptyTemplateCount => Templates.Count(t => t.Primitives.Count == 0);

        /// <summary>Типов, у которых <c>DEFPOUID</c> не указывает на существующий шаблон (в реальной
        /// библиотеке 8): выбор шаблона открыт, штатного «по умолчанию» нет.</summary>
        public int TypesWithoutDefaultTemplate => Types.Count(t => !t.HasDefaultTemplate);

        /// <summary>Типы без пригодного (непустого) шаблона — черновик схемы для них невозможен.</summary>
        public IEnumerable<ScadaLibraryType> UnusableTypes =>
            Types.Where(t => !t.Templates.Any(tp => tp.Primitives.Count > 0));

        /// <summary>Строка сводки для окна/статуса.</summary>
        public string Summary =>
            $"типов: {TypeCount}, групп: {Groups.Count}, шаблонов: {TemplateCount} " +
            $"(пустых: {EmptyTemplateCount}), примитивов: {PrimitiveCount}, соединений: {EdgeCount} " +
            $"(не разрешено: {UnresolvedEdgeCount}), каналов: {ChannelCount}, ISA: {IsaCount}, HMI: {HmiCount}";

        /// <summary>Шаблон по ID (TEMPLATE/@ID; он же DEFPOUID типа).</summary>
        public ScadaLibraryTemplate? FindTemplate(long id) => Templates.FirstOrDefault(t => t.Id == id);

        /// <summary>Тип по ID (OBJTYPE/@ID).</summary>
        public ScadaLibraryType? FindType(long id) => Types.FirstOrDefault(t => t.Id == id);

        /// <summary>Тип по имени (без учёта регистра; сравнение по Name, затем по ISATNAME).</summary>
        public ScadaLibraryType? FindTypeByName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string key = name!.Trim();
            return Types.FirstOrDefault(t => string.Equals(t.Name, key, StringComparison.OrdinalIgnoreCase))
                ?? Types.FirstOrDefault(t => t.IsaObjects.Any(i =>
                       string.Equals(i.IsaTName, key, StringComparison.OrdinalIgnoreCase)));
        }
    }
    /// <summary>F156: запись палитры цветовых стилей проекта (<c>COLORSTYLES/rec</c>).
    /// Ссылка в примитиве (<c>PENCOLOR</c>/<c>BRUSHCOLOR</c>) = <c>0x20000000 | (ID − 1)</c>:
    /// 536871071 → стиль ID 160, 536870939 → ID 28; <c>536870911</c> — «цвета нет».</summary>
    public sealed class ScadaLibraryColorStyle
    {
        /// <summary>Идентификатор записи (<c>rec/@ID</c>); по нему разрешается ссылка.</summary>
        public long Id { get; set; }

        /// <summary>Имя стиля (<c>rec/@Name</c>), например «я_TenixClosedWindow».</summary>
        public string Name { get; set; } = "";

        /// <summary>Цвет в формате SCADA (0x00BBGGRR; 255 — красный, 16777215 — белый).</summary>
        public int Color { get; set; }

        /// <summary>Подпись для окна: «160 — №_TenixClosedWindow (16777215)» (F160: «№», U+2116).</summary>
        public string Display => Id + (Name.Length > 0 ? " — " + Name : "") + " (" + Color + ")";

        public override string ToString() => Display;
    }

    /// <summary>F142: группа библиотечных типов (в экспорте — <c>OTHER/OBJTYPE</c> с <c>CHILD/OBJTYPE</c>).</summary>
    public sealed class ScadaLibraryGroup
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Disc { get; set; } = "";

        /// <summary>Типы группы (в порядке файла).</summary>
        public List<ScadaLibraryType> Types { get; } = new();

        public string Display => (Name.Length > 0 ? Name : "группа " + Id) + " (" + Types.Count + ")";

        public override string ToString() => Display;
    }

    /// <summary>F142: библиотечный тип (OBJTYPE): свойства, объекты ISA, каналы, шаблоны схем, записи HMI.</summary>
    public sealed class ScadaLibraryType
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Disc { get; set; } = "";
        public long GroupId { get; set; }
        public bool IsGroup { get; set; }

        /// <summary>Шаблон POU по умолчанию (<c>DEFPOUID</c>; он же TEMPLATES/TEMPLATE/@ID).</summary>
        public long DefPouId { get; set; }

        /// <summary>Шаблоны схем типа (TEMPLATES/TEMPLATE).</summary>
        public List<ScadaLibraryTemplate> Templates { get; } = new();

        /// <summary>Объекты ISA типа (ISAOBJLIST/ISAOBJ) — состав и внешние библиотеки.</summary>
        public List<ScadaLibraryIsa> IsaObjects { get; } = new();

        /// <summary>Каналы типа (OBJTYPEPARAMS/PARAM) — адресные строки PLC_VARNAME.</summary>
        public List<ScadaLibraryChannel> Channels { get; } = new();

        /// <summary>Мнемосимволы (OBJMS/MSONE с isMS = 3).</summary>
        public int HmiMnemoCount { get; set; }

        /// <summary>Окна/кадры (OBJMS/MSONE с isMS = 4).</summary>
        public int HmiWindowCount { get; set; }

        /// <summary>Прочие записи HMI (isMS не 3 и не 4) — только считаются.</summary>
        public int HmiOtherCount { get; set; }

        /// <summary><c>DEFPOUID</c> указывает на существующий шаблон типа.</summary>
        public bool HasDefaultTemplate => Templates.Any(t => t.Id == DefPouId);

        /// <summary>Шаблон по умолчанию или первый непустой (для показа схемы).</summary>
        public ScadaLibraryTemplate? DefaultTemplate =>
            Templates.FirstOrDefault(t => t.Id == DefPouId && t.Primitives.Count > 0)
            ?? Templates.FirstOrDefault(t => t.Primitives.Count > 0)
            ?? Templates.FirstOrDefault();

        /// <summary>Подпись типа для дерева: «AD — Аналоговый датчик».</summary>
        public string Display => Disc.Length > 0 && !string.Equals(Disc, Name, StringComparison.OrdinalIgnoreCase)
            ? Name + " — " + Disc
            : Name;

        /// <summary>Счётчики шаблонов/примитивов типа для подсказки.</summary>
        public string CountsText => $"шаблонов: {Templates.Count}, примитивов: {Templates.Sum(t => t.Primitives.Count)}, " +
                                    $"соединений: {Templates.Sum(t => t.Edges.Count)}";

        public override string ToString() => Display;
    }

    /// <summary>F142: объект ISA типа (ISAOBJLIST/ISAOBJ) — состав блока (например AD_v2 из TACSfbl).</summary>
    public sealed class ScadaLibraryIsa
    {
        public long Id { get; set; }
        public string IsaTName { get; set; } = "";
        public string LibName { get; set; } = "";
        public string KindObj { get; set; } = "";
        public string Prefix { get; set; } = "";
        public string Local { get; set; } = "";
        public string InitialValue { get; set; } = "";
        public string SSize { get; set; } = "";

        /// <summary>F154: DISC объекта состава — окончание имени карточки при генерации POU
        /// («Неисправность», «Подсчет наработки»): в SCADA карточка называется
        /// «{NAME строки} {DISC}», а Info — «{Марка}{PREFIX}».</summary>
        public string Disc { get; set; } = "";

        /// <summary>Подпись: «TACSfbl.AD_v2» (внешняя библиотека + тип).</summary>
        public string Display => LibName.Length > 0 ? LibName + "." + IsaTName : IsaTName;

        public override string ToString() => Display;
    }

    /// <summary>F142: канал типа (OBJTYPEPARAMS/PARAM) — адресная строка <c>PLC_VARNAME</c>
    /// и связь с составом (<c>PGROUPID</c>: меньше нуля — ISAOBJ с ID = −PGROUPID, больше нуля — PARAM).</summary>
    public sealed class ScadaLibraryChannel
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string ValType { get; set; } = "";
        public string PlcVarName { get; set; } = "";
        public string Disc { get; set; } = "";
        public long PGroupId { get; set; }
        public string IsLocal { get; set; } = "";
        public string SendGroup { get; set; } = "";
        public string IsManual { get; set; } = "";
        public string IsEv { get; set; } = "";

        /// <summary>Владелец связи: «ISAOBJ», «PARAM» или пусто (PGROUPID = 0).</summary>
        public string GroupKind => PGroupId < 0 ? "ISAOBJ" : PGroupId > 0 ? "PARAM" : "";

        /// <summary>ID владельца связи без знака (0 — связи нет).</summary>
        public long GroupRefId => Math.Abs(PGroupId);

        public override string ToString() => Name;
    }
    /// <summary>F142: шаблон схемы типа (TEMPLATES/TEMPLATE) — примитивы CONTENTS/grprim и связи
    /// (GROBJTYPE 20/21) с разрешёнными/неразрешёнными концами.</summary>
    public sealed class ScadaLibraryTemplate
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public long OwnerTypeId { get; set; }
        public string OwnerTypeName { get; set; } = "";

        /// <summary>Совпадение ID шаблона и DEFPOUID типа — шаблон «по умолчанию».</summary>
        public bool IsDefault { get; set; }

        public int Width { get; set; }
        public int Height { get; set; }
        public string Disc { get; set; } = "";

        /// <summary>Примитивы схемы (CONTENTS/grprim) в порядке файла.</summary>
        public List<ScadaSchemePrimitive> Primitives { get; } = new();

        /// <summary>Соединения (примитивы GROBJTYPE 20/21) с разобранными концами.</summary>
        public List<ScadaSchemeEdge> Edges { get; } = new();

        /// <summary>Соединений с концом, который не разрешён (нет примитива / пусто / 0).</summary>
        public int UnresolvedEdgeCount => Edges.Count(e => !e.IsResolved);

        /// <summary>Идентификаторы страниц (PAGEID), встречающиеся в шаблоне.</summary>
        public IEnumerable<long> PageIds => Primitives.Select(p => p.PageId).Distinct();

        /// <summary>Каналы состава, на которые ссылаются примитивы (CARDID).</summary>
        public IEnumerable<long> UsedIsaIds => Primitives.Where(p => p.CardId > 0).Select(p => p.CardId).Distinct();

        /// <summary>Подпись шаблона для списка: «1315 — AVR (по умолчанию)».</summary>
        public string Display => Id + " — " + (Name.Length > 0 ? Name : "без имени") + (IsDefault ? " (по умолчанию)" : "");

        /// <summary>Краткая статистика для списка шаблонов.</summary>
        public string CountsText => $"примитивов: {Primitives.Count}, соединений: {Edges.Count}" +
                                    (UnresolvedEdgeCount > 0 ? $", не разрешено: {UnresolvedEdgeCount}" : "");

        public override string ToString() => Display;
    }
    /// <summary>F142: примитив схемы библиотеки (CONTENTS/grprim). Набор полей — схемный grprim
    /// (PAGEID/CARDID/FIELDSID/TYPENAME/LIBNAME); экранный grprim (OBJMSGRELEM) сюда не попадает.</summary>
    public sealed class ScadaSchemePrimitive
    {
        public long Id { get; set; }

        /// <summary>Код графического объекта: 1 подпись, 2 рамка, 7 линия, 20/21 соединение,
        /// 31 канал, 34 константа, 35 операция, 36 функция, 37 вызов ФБ.</summary>
        public string GroBjType { get; set; } = "";

        public long PageId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public int Msort { get; set; }

        /// <summary>Исходная строка PARAMS (ключи [TEXT], [CI], [CO], [FP], [LP], [PL], …).</summary>
        public string Params { get; set; } = "";

        /// <summary>Разобранные ключи PARAMS с исходным регистром.</summary>
        public ScadaSchemeParams Values { get; set; } = ScadaSchemeParams.Empty;

        public int DrawType { get; set; }
        public int PenColor { get; set; }
        public int BrushColor { get; set; }
        public int PenParams { get; set; }

        /// <summary>ID объекта состава (ISAOBJ), на который ссылается примитив (31/37).</summary>
        public long CardId { get; set; }

        /// <summary>ID записи HMI (OBJMSID); отрицательные значения — служебные константы.</summary>
        public long ObjMsId { get; set; }

        public int GrNum { get; set; }
        public int GradColor { get; set; }
        public string Name { get; set; } = "";
        public long GroupId { get; set; }

        /// <summary>ID поля библиотеки полей (FIELDSID).</summary>
        public long FieldSId { get; set; }

        public int LayerNum { get; set; }
        public long TemplateGrObjId { get; set; }
        public string ExpParams { get; set; } = "";

        /// <summary>Тип вызываемого блока (TYPENAME), например AD_v2, ABS.</summary>
        public string TypeName { get; set; } = "";

        /// <summary>Библиотека-источник блока (LIBNAME): TACSfbl, Системная, Пользовательская.</summary>
        public string LibName { get; set; } = "";

        /// <summary>Значение параметра экземпляра (IV) для вызова ФБ.</summary>
        public string Iv { get; set; } = "";

        /// <summary>Подпись [TEXT] (для подписей и суффикса канала).</summary>
        public string Text => Values.Get("TEXT");

        /// <summary>Подсказка [HINT].</summary>
        public string Hint => Values.Get("HINT");

        public int Ci => Values.GetInt("CI");
        public int Co => Values.GetInt("CO");
        public int Order => Values.GetInt("Order");
        public bool IsComment => Values.GetBool("COMMENT");
        public int VMode => Values.GetInt("VMODE");

        /// <summary>Соединение (GROBJTYPE 20/21) — у него есть [FP]/[LP]/[PL].</summary>
        public bool IsConnection => GroBjType == "20" || GroBjType == "21";

        /// <summary>Функциональный блок FBD (оператор/функция/вызов ФБ) — 35/36/37.</summary>
        public bool IsFunctional => GroBjType == "35" || GroBjType == "36" || GroBjType == "37";

        /// <summary>Русское название вида примитива (для таблиц и подсказок).</summary>
        public string KindText => GroBjType switch
        {
            "1" => "подпись",
            "2" => "рамка",
            "7" => "линия",
            "20" => "соединение",
            "21" => "соединение",
            "31" => "канал",
            "34" => "константа",
            "35" => "операция",
            "36" => "функция",
            "37" => "вызов ФБ",
            _ => "примитив " + GroBjType
        };

        /// <summary>Что вызывает примитив: «TACSfbl.AD_v2» / текст подписи / адрес канала.</summary>
        public string TargetText =>
            TypeName.Length > 0 ? (LibName.Length > 0 ? LibName + "." + TypeName : TypeName) : Text;

        public override string ToString() => Id + " " + KindText;
    }
    /// <summary>F142: статусы концов соединения (по спецификации v29): <c>resolved</c> — целевой
    /// примитив есть в шаблоне; <c>empty</c> — пустая запись; <c>zero</c> — явно указан ID 0;
    /// <c>missing</c> — ненулевой ID отсутствует в графе шаблона.</summary>
    public static class ScadaEdgeStatus
    {
        public const string Resolved = "resolved";
        public const string Empty = "empty";
        public const string Zero = "zero";
        public const string Missing = "missing";
    }

    /// <summary>F142: конец соединения — запись <c>[FP]</c> (выход источника) или <c>[LP]</c>
    /// (вход приёмника) в формате «ID|флаг|порт|a,b,c,d». Первое/последнее поле — только концы
    /// записи: направление сигнала по ним не выводится (нужны флаги).</summary>
    public sealed class ScadaSchemeEnd
    {
        /// <summary>Исходная запись FP/LP целиком.</summary>
        public string Raw { get; set; } = "";

        /// <summary>ID примитива на другом конце (0 — не указан).</summary>
        public long Id { get; set; }

        /// <summary>Флаг записи (в исходном виде: False/True).</summary>
        public bool Flag { get; set; }

        /// <summary>Порт (имя пина или числовой индекс ISaGRAF).</summary>
        public string Port { get; set; } = "";

        /// <summary>Четыре числа записи (a,b,c,d) — как в источнике.</summary>
        public string Quad { get; set; } = "";

        /// <summary>Статус разрешения (см. <see cref="ScadaEdgeStatus"/>).</summary>
        public string Status { get; set; } = ScadaEdgeStatus.Empty;

        public bool IsResolved => Status == ScadaEdgeStatus.Resolved;

        /// <summary>Подпись для таблицы: «1258835 | True | Stat».</summary>
        public string Display => Raw.Length == 0
            ? "(пусто)"
            : Id + " | " + (Flag ? "True" : "False") +
              (Port.Length > 0 ? " | " + Port : "") + " [" + Status + "]";

        public override string ToString() => Display;
    }

    /// <summary>F142: соединение схемы (примитив GROBJTYPE 20/21): ломаная [PL], концы [FP]/[LP].</summary>
    public sealed class ScadaSchemeEdge
    {
        /// <summary>ID примитива-соединения.</summary>
        public long PrimitiveId { get; set; }

        public long PageId { get; set; }

        /// <summary>Начало записи — <c>[FP]</c> (первый конец).</summary>
        public ScadaSchemeEnd From { get; set; } = new();

        /// <summary>Конец записи — <c>[LP]</c> (последний конец).</summary>
        public ScadaSchemeEnd To { get; set; } = new();

        /// <summary>Точки ломаной <c>[PL]</c> (маркеры «*» отмечены отдельно, координаты сохранены).</summary>
        public List<(int X, int Y)> Points { get; } = new();

        /// <summary>Число точек с маркером «*» (в источнике — «*(x,y)»).</summary>
        public int StarPoints { get; set; }

        /// <summary>Исходная строка <c>[PL]</c>.</summary>
        public string RawPl { get; set; } = "";

        /// <summary>Соединение полностью разрешено: ОБА конца указывают на примитив шаблона.
        /// Незаполненный конец (empty), явный 0 (zero) и отсутствующий примитив (missing) —
        /// «неразрешённое соединение» (так же считает эталонный каталог спецификации v29:
        /// 58 неразрешённых соединений при 61 отсутствующем, 12 пустых и 4 нулевых концах).</summary>
        public bool IsResolved => From.Status == ScadaEdgeStatus.Resolved && To.Status == ScadaEdgeStatus.Resolved;

        /// <summary>У соединения есть конец, указывающий на отсутствующий примитив.</summary>
        public bool HasMissingEnd => From.Status == ScadaEdgeStatus.Missing || To.Status == ScadaEdgeStatus.Missing;

        /// <summary>Подпись для таблицы: «1258837: 1258835 → 1258836».</summary>
        public string Display => PrimitiveId + ": " + From.Id + " (" + From.Status + ") → " +
                                 To.Id + " (" + To.Status + ")";

        public override string ToString() => Display;
    }
    /// <summary>F142: разобранная строка PARAMS примитива схемы — набор ключей вида
    /// <c>[KEY]=value</c> (значение может занимать несколько строк). Ключи хранятся с исходным
    /// регистром (<c>[Order]</c>, <c>[COMMENT]</c>), поиск — без учёта регистра.</summary>
    public sealed class ScadaSchemeParams
    {
        /// <summary>Пустой набор (PARAMS отсутствует).</summary>
        public static readonly ScadaSchemeParams Empty = new(new List<KeyValuePair<string, string>>());

        private readonly List<KeyValuePair<string, string>> _items;
        private readonly Dictionary<string, string> _map;

        private ScadaSchemeParams(List<KeyValuePair<string, string>> items)
        {
            _items = items;
            _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in items)
                if (!_map.ContainsKey(kv.Key)) _map[kv.Key] = kv.Value;
        }

        /// <summary>Ключи и значения в порядке исходной строки (для подсказок/таблиц).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Items => _items;

        public int Count => _items.Count;

        public bool Has(string key) => !string.IsNullOrEmpty(key) && _map.ContainsKey(key);

        /// <summary>Значение ключа (без учёта регистра); нет ключа — <paramref name="fallback"/>.</summary>
        public string Get(string key, string fallback = "") =>
            !string.IsNullOrEmpty(key) && _map.TryGetValue(key, out var v) ? v : fallback;

        /// <summary>Целое значение ключа (нечисловое/отсутствующее — 0).</summary>
        public int GetInt(string key)
        {
            string raw = Get(key).Trim();
            return int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 0;
        }

        /// <summary>Логическое значение ключа (True/1/Да — истина).</summary>
        public bool GetBool(string key)
        {
            string raw = Get(key).Trim();
            return raw.Equals("True", StringComparison.OrdinalIgnoreCase)
                || raw.Equals("1", StringComparison.Ordinal)
                || raw.Equals("Да", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Разбор PARAMS: строки «[KEY]=значение»; строка без ключа — продолжение
        /// предыдущего значения (в [TEXT] встречаются переводы строк). «[KEY]» без «=» — пустое значение.</summary>
        public static ScadaSchemeParams Parse(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return Empty;
            var items = new List<KeyValuePair<string, string>>();
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var lines = raw!.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (var line in lines)
            {
                if (line.Length > 0 && line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close > 1)
                    {
                        string key = line.Substring(1, close - 1).Trim();
                        string rest = line.Substring(close + 1);
                        if (rest.StartsWith("=", StringComparison.Ordinal)) rest = rest.Substring(1);
                        if (index.TryGetValue(key, out int at))
                        {
                            items[at] = new KeyValuePair<string, string>(key, rest);
                        }
                        else
                        {
                            index[key] = items.Count;
                            items.Add(new KeyValuePair<string, string>(key, rest));
                        }
                        continue;
                    }
                }
                // продолжение предыдущего значения (многострочный [TEXT])
                if (items.Count > 0)
                {
                    var last = items[items.Count - 1];
                    items[items.Count - 1] = new KeyValuePair<string, string>(last.Key, last.Value + "\n" + line);
                }
            }
            return items.Count == 0 ? Empty : new ScadaSchemeParams(items);
        }

        /// <summary>Подпись для подсказки: «[TEXT]=…; [CI]=9; …» (одна строка).</summary>
        public string Summary => _items.Count == 0
            ? ""
            : string.Join("; ", _items.Select(kv => "[" + kv.Key + "]=" +
                kv.Value.Replace("\n", "\\n")));
    }
}
