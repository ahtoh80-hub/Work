using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F156.1: подпись схемы, лежащая ВНУТРИ прямоугольника блока. В шаблоне порядок
    /// отрисовки задаёт <c>MSORT</c> (у легенды FCOM16 он 35, у блока 33), но в формате POU
    /// этого атрибута нет — порядок слоёв после импорта определяет сама SCADA, и блок
    /// (FBD-слой) перекрывает подпись: текст на POU не виден.</summary>
    public sealed class ScadaPouCoveredLabel
    {
        /// <summary>ID примитива-подписи в шаблоне (<c>grprim/@ID</c>).</summary>
        public long Id { get; set; }

        /// <summary>Текст подписи (<c>[TEXT]</c>) целиком, переводы строк сохранены.</summary>
        public string Text { get; set; } = "";

        /// <summary>Что перекрывает: тип блока (TYPENAME) или текст/вид примитива.</summary>
        public string BlockText { get; set; } = "";

        /// <summary>Какая доля площади подписи попадает в прямоугольник блока (%).</summary>
        public int CoveredPercent { get; set; }

        /// <summary>ID перекрывающего блока в шаблоне (для переноса текста в блок, F156.2).</summary>
        public long BlockId { get; set; }

        /// <summary>Первая строка подписи (для предупреждения).</summary>
        public string FirstLine => Text.Replace("\r", "").Split('\n')[0].Trim();

        public override string ToString() => Id + " «" + FirstLine + "» ≈ " + BlockText + " (" + CoveredPercent + "%)";
    }

    /// <summary>F161: что генератор делает с текстом подписи, перекрытой блоком FBD. Решает
    /// <see cref="ScadaPouFileBuilder.CoveredLabelAction"/>; правило зависит от настроек и от
    /// того, есть ли у перекрывающего блока карточка: в SCADA тег карточки = UPPER(card.Info) +
    /// T11Text (F109), поэтому произвольный текст в T11Text блока с карточкой меняет имя тега.</summary>
    public enum ScadaPouCoveredLabelAction
    {
        /// <summary>Подписи в POU не выводятся (<c>Pou.IncludeLabels</c> выключен) — решать нечего.</summary>
        LabelsOff,

        /// <summary>Подпись не выводится: включено «Не выводить перекрытые подписи» (F161) —
        /// в POU она всё равно не видна (слой FBD выше графики), поэтому её можно не писать.</summary>
        Dropped,

        /// <summary>Опция «Текст подписей из-под блоков — в блок» выключена: текст остаётся
        /// только в невидимой подписи <c>GrObj/OnePrim</c>.</summary>
        SkippedOption,

        /// <summary>У блока есть карточка, а «писать и в блоки с карточкой» выключено: T11Text
        /// входит в тег карточки, поэтому блок не трогается (безопасное умолчание F161).</summary>
        SkippedCard,

        /// <summary>Текст переносится в <c>Params/@T11Text</c> перекрывающего блока.</summary>
        InBlock
    }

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

    /// <summary>F163: POU в формате КОПИРОВАНИЯ схемы SCADA — текст, который вставляется в
    /// открытый POU по Ctrl+V (<c>AGRAPH>></c> + <c>&lt;BufScada&gt;</c>, <c>Common PageMode="4"
    /// PageID</c>, без обёртки <c>POUS/OnePOU/PARAMS</c>). Формат снят с выгрузки заказчика
    /// <c>1000_D_SC_B03_2_DVG_v2_DVG0033_1.txt</c>: те же блоки/связи/графика, что и в нашем
    /// <c>.xml</c>; <c>ISACARDSINFO</c>/<c>ISAOBJSINFO</c> — только по этому POU.
    /// F163.1: цвета объектов записаны ЛИТЕРАЛАМИ (<see cref="ScadaPouFileBuilder.ResolveColorStyleRefs"/>),
    /// а раздел <c>COLORSTYLES</c> пуст: при вставке из буфера SCADA не сопоставляет стили по имени
    /// и не создаёт их (в отличие от импорта <c>.xml</c>), а ищет ID в палитре ПРОЕКТА, где нумерация
    /// другая (в библиотеке «№_TenixClosedWindow» — ID 160, в проекте заказчика — 180). Со ссылкой на
    /// библиотечный стиль SCADA писала «Ошибка определения BrushColor. Имя стиля не определено».
    /// Смысл: после ручной вставки объекты можно двигать средствами редактора SCADA, поэтому
    /// подписи удаётся поднять над блоками FBD — импорт POU-файла порядок слоёв не передаёт (F161.1).</summary>
    public sealed class ScadaPouClipboardPou
    {
        /// <summary>Имя POU в библиотеке SCADA (<c>OnePOU/@NAME</c>) — его открывают для вставки.</summary>
        public string PouName { get; set; } = "";

        /// <summary>Имя файла <c>.txt</c> (<see cref="ScadaPouFileBuilder.ClipboardFileName"/>).</summary>
        public string FileName { get; set; } = "";

        /// <summary>Номер .xml-файла группы, к которому относится POU (1, 2, …).</summary>
        public int FileSeq { get; set; }

        /// <summary>Номер POU внутри .xml-файла (1, 2, …).</summary>
        public int PouIndex { get; set; }

        /// <summary>ID страницы POU (<c>OnePOU/@ID</c>) — он же <c>Common/@PageID</c>.</summary>
        public long PageId { get; set; }

        /// <summary>Готовый текст: префикс <c>AGRAPH&gt;&gt;</c>, декларация, <c>&lt;BufScada&gt;</c>, CRLF.</summary>
        public string Text { get; set; } = "";

        public int BlockCount { get; set; }
        public int LinkCount { get; set; }
        public int PrimCount { get; set; }
        public int CardCount { get; set; }

        public string Summary =>
            $"{PouName}: блоков {BlockCount}, связей {LinkCount}, подписей {PrimCount}, " +
            $"карточек {CardCount} (PageID {PageId}, {FileName})";

        public override string ToString() => Summary;
    }

    /// <summary>F154: результат сборки POU по перечню тех.объектов — файлы, предупреждения и
    /// счётчики (POU, экземпляры/марки, блоки, связи, подписи, карточки).</summary>
    public sealed class ScadaPouBuildOutput
    {
        public List<(string FileName, string Xml)> Files { get; } = new();

        /// <summary>F163: те же POU, но в формате копирования схемы (<c>BufScada</c>) — по записи
        /// на POU, для ручной вставки в редактор SCADA.</summary>
        public List<ScadaPouClipboardPou> ClipboardPous { get; } = new();

        public List<string> Warnings { get; } = new();
        public int PouCount { get; set; }

        /// <summary>F155: сколько экземпляров шаблона (марок) разложено по POU.</summary>
        public int InstanceCount { get; set; }

        public int BlockCount { get; set; }
        public int LinkCount { get; set; }
        public int PrimCount { get; set; }

        /// <summary>F159: элементов графики среди <see cref="PrimCount"/> — рамки (2), линии (7)
        /// и прочие графические объекты шаблона, перенесённые в <c>GrObj</c> (не блоки FBD).</summary>
        public int ShapeCount { get; set; }

        public int CardCount { get; set; }

        /// <summary>F161: сколько подписей перекрыто блоками FBD (по шаблону POU).</summary>
        public int CoveredLabelCount { get; set; }

        /// <summary>F161: у скольких перекрытых подписей текст перенесён в блок (T11Text).</summary>
        public int CoveredTextCount { get; set; }

        /// <summary>F161: сколько перекрытых подписей не выведено в POU («не выводить
        /// перекрытые подписи» либо подписи выключены).</summary>
        public int CoveredDroppedCount { get; set; }

        public string Summary =>
            $"F154: файлов {Files.Count}, POU {PouCount} (экземпляров {InstanceCount}, " +
            $"блоков {BlockCount}, связей {LinkCount}, " +
            $"подписей {PrimCount}, из них графики {ShapeCount}), карточек {CardCount}, " +
            $"предупреждений {Warnings.Count}";
    }

    /// <summary>F154: сборка ПОЛНОГО POU SCADA (формат выгрузки экземпляра, <c>BufScadaPOUS</c>)
    /// по строке перечня тех.объектов и шаблону библиотеки. В отличие от F144 (каркас схемы)
    /// формируется всё, что нужно импорту: шапка <c>Common</c>, <c>OnePOU</c> с ID/POUNum/PARAMS,
    /// блоки с <c>Info</c> = имя карточки, <c>IsaObjId</c> и <c>IV</c> (INITIALVALUE состава),
    /// <c>Gotos</c>, связи с атрибутами, подписи с полным набором атрибутов, <c>ISAOBJSINFO</c>,
    /// <c>ISACARDSINFO</c> и <c>COLORSTYLES</c> (F156: палитра берётся из открытой библиотеки —
    /// без неё ссылки <c>PENCOLOR/BRUSHCOLOR</c> вида <c>0x20000000|(ID−1)</c> не разрешаются
    /// и SCADA красит подписи красным).
    /// F159: слой POU повторяет выгрузку SCADA — объекты логики (31/34/35/36/37) пишутся блоками
    /// <c>ISAGraf/Blocks</c>, а рамки (2), линии (7) и подписи (1) — элементами <c>GrObj/OnePrim</c>
    /// (рамка, записанная блоком, после импорта закрывала подписи: слой FBD рисуется поверх графики).
    /// Чего в библиотеке нет (и чем генерация отличается от выгрузки живого экземпляра):
    /// <c>Link/@Negative</c> и <c>UserEdit</c> (правки экземпляра — берутся из настроек),
    /// координаты после ручных перемещений, изменённые вручную тексты подписей.</summary>
    public static class ScadaPouFileBuilder
    {
        /// <summary>F163.2: в .NET (Core/5+) кодовые страницы вроде Windows-1251 доступны только после
        /// регистрации провайдера — иначе <c>Encoding.GetEncoding(1251)</c> бросает
        /// <c>NotSupportedException</c> и сборка кодов вставки падает. Регистрируем один раз на класс.</summary>
        static ScadaPouFileBuilder()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        /// <summary>Разделитель сегментов классификатора в выгрузке SCADA — символ 0x08.
        /// В XML его записать напрямую нельзя (недопустимый символ), поэтому при сериализации
        /// он заменяется плейсхолдером, а после — обратно.</summary>
        public const char GroupSeparator = '\u0008';

        /// <summary>Плейсхолдер разделителя в XML (символ области частного использования BMP:
        /// допустим в XML и не встречается в данных).</summary>
        public const string PathSeparatorPlaceholder = "\uE000";

        /// <summary>F163: префикс текста, который SCADA кладёт в буфер при копировании схемы
        /// POU («AGRAPH&gt;&gt;» — без перевода строки перед декларацией XML; иначе редактор не
        /// распознаёт вставляемый фрагмент).</summary>
        public const string ClipboardPrefix = "AGRAPH>>";

        /// <summary>F163: <c>Common/@PageMode</c> кадра копирования — 4 (страница FBD-схемы POU),
        /// как в выгрузке заказчика.</summary>
        public const int ClipboardPageMode = 4;

        /// <summary>F163: расширение файла с кодом для вставки (текст, ручное копирование).</summary>
        public const string ClipboardExtension = ".txt";

        /// <summary>F163: служебный файл-оглавление в папке кодов вставки (POU → файл → счётчики).</summary>
        public const string ClipboardIndexFileName = "_index.txt";

        /// <summary>F163.2: кодовая страница, которой редактор SCADA переводит буфер обмена в
        /// байты при вставке (Delphi-приложение читает буфер как ANSI). Поэтому кириллица в
        /// <c>.txt</c> пишется так же, как в образце заказчика: «Стат» → «РЎС‚Р°С‚». При обычной
        /// (правильной) записи ANSI-шаг даёт байты, не являющиеся UTF-8, и SCADA заменяет ВСЕ
        /// не-ASCII символы на «?»: «DVG_v2.????. ??? 9 - ???????;» при целых рамках и латинице.</summary>
        public const int ClipboardAnsiCodePage = 1251;

        /// <summary>Имена встроенных блоков (GROBJTYPE 35, у них пустой TYPENAME) по IsaObjId.
        /// Значения сняты с выгрузок SCADA заказчика (Work\_Шаблоны, Work\OUT): -1 «*»,
        /// -9 «=», -12 «AND», -32 «NOT», -33 «OR».</summary>
        public const string DefaultBuiltinNames = "-1=*;-9==;-12=AND;-32=NOT;-33=OR";

        /// <summary>F156: база ссылки на цветовой стиль в <c>PENCOLOR</c>/<c>BRUSHCOLOR</c>
        /// (<c>0x20000000</c>): значение = <c>база | (ID стиля − 1)</c>, т.е. ID = значение − база + 1.</summary>
        public const int ColorStyleRefBase = 0x20000000;

        /// <summary>F156: «цвета нет» (0x1FFFFFFF) — не ссылка на стиль.</summary>
        public const int NoColorValue = 0x1FFFFFFF;

        /// <summary>F156/F158: стили, отсутствующие в выгрузках библиотеки заказчика, но на которые
        /// ссылаются шаблоны (DVG0033 — подпись «Стат. бит 9…»). Цвет по данным заказчика —
        /// белый (16777215); дописывается в палитру, только если на ID реально есть ссылка
        /// и в настройке/библиотеке его нет. F158: имя — ПОЛНОЕ имя стиля проекта
        /// (<see cref="DefaultColorStyleName"/>), а не выдуманное ранее: по имени SCADA
        /// сопоставляет запись с палитрой проекта, иначе при импорте создаётся новый стиль.
        /// Правится вручную в поле «Цветовые стили».</summary>
        public const string DefaultColorStyles =
            "<rec ID=\"160\" Name=\"" + DefaultColorStyleName + "\" Color=\"16777215\"/>";

        /// <summary>F158/F160: полное имя дописываемого стиля ID 160 — как в палитре проекта
        /// заказчика. F160: символ «№» (U+2116), а не пара «N?» — «N?» появлялась при порче
        /// кодировки кириллического «№» (F155.1), и по такому имени SCADA не находила стиль
        /// проекта. Используется в <see cref="DefaultColorStyles"/> и в строке состояния палитры.</summary>
        public const string DefaultColorStyleName = "№_TenixClosedWindow";

        // ================== публичный вход ==================

        /// <summary>Собрать файлы POU по плану генерации (группы «контроллер × шаблон»,
        /// пагинация <see cref="ScadaPouGenSettings.PouPerFile"/>).</summary>
        public static ScadaPouBuildOutput Build(ScadaLibraryCatalog? catalog, ScadaPouGenResult? plan,
            ScadaPouGenSettings? settings = null,
            IReadOnlyDictionary<string, ScadaPouTemplateSettings>? templateSettings = null)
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
                // F157: настройки группы — общие с переопределением шаблона (марки в POU, имя,
                // раскладка, страница, POU в файле, ID); F155: один POU — до N РАЗНЫХ марок
                // одного шаблона, пагинация «POU в файле» считается по POU, а не по строкам
                var gs = GroupSettings(group, s, templateSettings);
                int perPou = Math.Max(1, gs.InstancesPerPou);
                var chunks = group.PouChunks(perPou).ToList();
                int per = gs.PouPerFile > 0 ? gs.PouPerFile : chunks.Count;
                int seq = 0;
                for (int start = 0; start < chunks.Count; start += per)
                {
                    seq++;
                    var cards = new List<ScadaPouCard>();
                    var isaInfos = new SortedDictionary<long, (string Info, string LibName)>();
                    var pous = new List<XElement>();
                    var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int end = Math.Min(start + per, chunks.Count);
                    for (int i = start; i < end; i++)
                    {
                        var pou = BuildOnePou(catalog, chunks[i], gs, i, seq, cards, isaInfos, output, usedNames,
                            group);
                        if (pou != null) pous.Add(pou);
                    }
                    if (pous.Count == 0) continue;
                    // F156: палитра и диагностика цветовых стилей — по шаблонам ЭТОГО файла
                    var fileTemplates = new List<ScadaLibraryTemplate>();
                    for (int i = start; i < end; i++)
                        foreach (var e in chunks[i])
                            if (e.Template != null && !fileTemplates.Contains(e.Template))
                                fileTemplates.Add(e.Template);
                    // F163: палитра считается ОДИН раз и передаётся и в .xml, и в коды вставки
                    var colorStyles = BuildColorStyles(gs, catalog, fileTemplates, output);
                    string xml = BuildDocument(pous, cards, isaInfos, gs, output, colorStyles);
                    output.Files.Add((group.BaseFileName + "_" + seq + ".xml", xml));
                    // F163: те же POU — в формате копирования схемы (вставка в открытый POU по Ctrl+V)
                    for (int k = 0; k < pous.Count; k++)
                        output.ClipboardPous.Add(BuildClipboardPou(pous[k], group.BaseFileName, seq, k + 1,
                            cards, isaInfos, colorStyles, output.Warnings, gs));
                    output.PouCount += pous.Count;
                    foreach (var card in cards) allCards.Add(card.Id);
                }
            }
            output.CardCount = allCards.Count;
            return output;
        }

        /// <summary>F157: эффективные настройки группы «контроллер × шаблон»: из плана (их
        /// положил BuildPlan), иначе — общие с переопределением шаблона по ключу группы.</summary>
        private static ScadaPouGenSettings GroupSettings(ScadaPouFileGroup group, ScadaPouGenSettings global,
            IReadOnlyDictionary<string, ScadaPouTemplateSettings>? templateSettings)
        {
            if (group.Settings != null) return group.Settings;
            return ScadaPouObjectService.EffectiveSettings(global,
                ScadaPouObjectService.TemplateSettingsOf(templateSettings, group.TemplateKey));
        }

        /// <summary>Собрать один POU (предпросмотр / проверка строки перечня). Результат —
        /// документ из одного POU с той же шапкой и карточками, что и при генерации.</summary>
        public static ScadaPouBuildOutput BuildPou(ScadaLibraryCatalog? catalog, ScadaLibraryTemplate? template,
            ScadaTechObjectRow? row, ScadaPouGenSettings? settings = null,
            IReadOnlyDictionary<string, ScadaPouTemplateSettings>? templateSettings = null)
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
            return Build(catalog, plan, settings, templateSettings);
        }

        // ================== один POU ==================

        private static XElement? BuildOnePou(ScadaLibraryCatalog catalog, IReadOnlyList<ScadaPouEntry> entries,
            ScadaPouGenSettings s, int index, int fileSeq, List<ScadaPouCard> cards,
            SortedDictionary<long, (string Info, string LibName)> isaInfos, ScadaPouBuildOutput output,
            HashSet<string> usedNames, ScadaPouFileGroup? group = null)
        {
            if (entries == null || entries.Count == 0) return null;
            // F165: экземпляр POU = сегмент (строка перечня + ЕЁ шаблон). В объединённом POU
            // (правило классификатора) сегменты строятся по разным шаблонам, поэтому блоки,
            // графика, подписи и карточки каждого сегмента считаются по своему шаблону
            var partsByKey = new Dictionary<string, PouParts>(StringComparer.OrdinalIgnoreCase);
            var instances = new List<ScadaPouInstance>();
            int cardSlot = 0;
            foreach (var entry in entries)
            {
                var template = entry.Template;
                if (template == null)
                {
                    output.Warnings.Add($"{entry.Marka}: шаблон не разрешён — POU пропущен");
                    return null;
                }
                string templateKey = ScadaPouObjectRules.TemplateKey(template.OwnerTypeName, template.Id);
                if (!partsByKey.TryGetValue(templateKey, out var parts))
                {
                    parts = BuildPouParts(catalog, template, s, output);
                    partsByKey[templateKey] = parts;
                }
                var inst = new ScadaPouInstance
                {
                    Entry = entry,
                    Marka = (entry.Marka ?? "").Trim(),
                    Parts = parts
                };
                inst.RowName = (entry.Row?.Name ?? "").Trim();
                if (inst.RowName.Length == 0)
                {
                    inst.RowName = inst.Marka;
                    if (inst.Marka.Length > 0)
                        output.Warnings.Add($"{inst.Marka}: пустое Наименование строки — имя карточек взято из Марки");
                }
                inst.CardIds = BuildCards(template, parts.IsaById, inst.Marka, inst.RowName, entry.Row, s,
                    index, ref cardSlot, cards, output);
                instances.Add(inst);
                output.InstanceCount++;
            }
            var cardInfoById = new Dictionary<long, string>();
            foreach (var card in cards) cardInfoById[card.Id] = card.Info;

            // F165: раскладка сегментов — курсор по ФАКТИЧЕСКИМ габаритам (шаблоны разные)
            LayoutInstances(instances, s);
            // переполнение шага ID: в объединённом POU карточек может быть больше, чем шаг
            if (cardSlot > Math.Max(1, s.IdStride))
                output.Warnings.Add($"F165: карточек в POU {cardSlot} больше шага ID {s.IdStride} — " +
                                    "ID следующего POU могут совпасть, увеличьте «Шаг ID»");

            long nextId = s.BaseT11Id + (long)index * s.IdStride;
            var blocks = new XElement("Blocks");
            var links = new XElement("Links");
            var prims = new XElement("GrObj");
            for (int i = 0; i < instances.Count; i++)
            {
                var inst = instances[i];
                var parts = inst.Parts;
                int dx = inst.Dx;
                int dy = inst.Dy;

                var blockIds = new Dictionary<long, long>();
                foreach (var p in parts.BlockPrims) blockIds[p.Id] = nextId++;
                nextId += parts.LinkPrims.Count;
                // F159: графика (рамки/линии) — ДО подписей: в GrObj порядок элементов и есть
                // z-порядок графики, поэтому подписи всегда оказываются поверх рамок и линий
                var shapeIds = new Dictionary<long, long>();
                foreach (var p in parts.ShapePrims) shapeIds[p.Id] = nextId++;
                var labelIds = new Dictionary<long, long>();
                foreach (var p in parts.LabelPrims) labelIds[p.Id] = nextId++;

                foreach (var p in parts.BlockPrims)
                {
                    long cardId = p.CardId > 0 && inst.CardIds.TryGetValue(p.CardId, out long mapped) ? mapped : 0;
                    string info = InfoOf(p, cardId > 0 && cardInfoById.TryGetValue(cardId, out string? ci) ? ci : null,
                        s, inst.Marka, output);
                    string iv = p.CardId > 0 && parts.IsaById.TryGetValue(p.CardId, out var isa)
                        ? ScadaPouObjectRules.RenderValue(isa.InitialValue, inst.Marka)
                        : "";
                    blocks.Add(BuildBlock(p, blockIds[p.Id], info, cardId, iv, dx, dy,
                        parts.BlockExtras.TryGetValue(p.Id, out string? extra) ? extra : ""));
                    output.BlockCount++;

                    if (p.ObjMsId > 0 && p.TypeName.Length > 0 && !isaInfos.ContainsKey(p.ObjMsId))
                        isaInfos[p.ObjMsId] = (p.TypeName, p.LibName);
                }

                foreach (var p in parts.LinkPrims)
                {
                    links.Add(BuildLink(p, blockIds, s, inst.Marka, dx, dy, output));
                    output.LinkCount++;
                }

                // F159: графика шаблона (рамки/линии) пишется ВСЕГДА — это часть схемы,
                // от настройки «подписи» (IncludeLabels) не зависит
                foreach (var p in parts.ShapePrims)
                {
                    prims.Add(BuildPrim(p, shapeIds[p.Id], inst.Marka, dx, dy));
                    output.ShapeCount++;
                    output.PrimCount++;
                }

                if (s.IncludeLabels)
                {
                    foreach (var p in parts.LabelPrims)
                    {
                        prims.Add(BuildLabel(p, labelIds[p.Id], inst.Marka, dx, dy));
                        output.PrimCount++;
                    }
                }
            }

            long pouId = s.BasePouId + (long)index;
            int pouNum = s.BasePouNum + index;
            var firstTemplate = instances[0].Parts.Template;
            string pouName = RenderPouName(firstTemplate, entries, instances, index, fileSeq, s, output,
                usedNames, group);
            var (width, height) = PageSizeOfInstances(instances, firstTemplate, s, output, pouName);
            // F165: объединённый POU — видно, сколько шаблонов на одной странице
            if (partsByKey.Count > 1)
                output.Warnings.Add($"{pouName}: на одном POU объединены объекты {partsByKey.Count} шаблонов " +
                                    $"({ShortTemplateList(string.Join("+", partsByKey.Values.Select(p => p.Template.Name)))}) — " +
                                    "проверьте схему в SCADA");
            // F156.1/F161: подпись внутри блока после импорта перекрывается FBD-слоем — сообщаем,
            // что именно с ней сделано (текст в блок / подпись не выведена / оставлена невидимой);
            // F165: предупреждения — по каждому шаблону объединённого POU
            foreach (var parts in partsByKey.Values)
            {
                if (s.IncludeLabels)
                    foreach (var covered in parts.CoveredLabels)
                    {
                        var action = parts.CoveredActions.TryGetValue(covered.BlockId, out var decided)
                            ? decided
                            : CoveredLabelAction(s, covered.BlockId > 0 &&
                                                    parts.BlockCardIds.TryGetValue(covered.BlockId, out long card) &&
                                                    card > 0);
                        output.Warnings.Add($"{pouName} ({parts.Template.Name}): подпись " +
                                            $"«{Shorten(covered.FirstLine, 40)}» перекрыта " +
                                            $"блоком {covered.BlockText} ({covered.CoveredPercent}% площади) — " +
                                            CoveredLabelActionName(action));
                    }
                // F159: рамки/линии шаблона раньше писались блоками FBD и после импорта закрывали
                // подписи (слой FBD рисуется поверх графики) — теперь это графика GrObj
                if (parts.ShapePrims.Count > 0)
                    output.Warnings.Add($"{pouName} ({parts.Template.Name}): рамки/линии шаблона " +
                                        $"({parts.ShapePrims.Count} шт.) перенесены в графику POU (GrObj) — " +
                                        "блоки FBD их больше не перекрывают");
            }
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
        /// ID = BaseCardId + номер POU × шаг + слот в POU (F155: слот сквозной по всем экземплярам,
        /// поэтому карточки разных марок одного POU не пересекаются).</summary>
        private static Dictionary<long, long> BuildCards(ScadaLibraryTemplate template,
            Dictionary<long, ScadaLibraryIsa> isaById, string marka, string rowName,
            ScadaTechObjectRow? row, ScadaPouGenSettings s, int index, ref int cardSlot,
            List<ScadaPouCard> cards, ScadaPouBuildOutput output)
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

            long baseCard = s.BaseCardId + (long)index * s.IdStride + cardSlot;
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
            cardSlot += planned.Count;
            return map;
        }

        /// <summary>F154: блок POU. F156.2: <paramref name="extraText"/> — текст подписи, которая
        /// лежит внутри этого блока (пишется в <c>Params/@T11Text</c>: блоки рисуются поверх
        /// графики, поэтому только так текст виден на POU).</summary>
        private static XElement BuildBlock(ScadaSchemePrimitive p, long t11Id, string info, long cardId, string iv,
            int dx, int dy, string extraText = "")
        {
            string blockText = (p.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(extraText))
                blockText = blockText.Length > 0 ? blockText + ";" + extraText : extraText;
            var par = new XElement("Params",
                new XAttribute("T11Text", blockText),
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
                    new XAttribute("X", p.X + dx), new XAttribute("Y", p.Y + dy),
                    new XAttribute("WIDTH", p.W), new XAttribute("HEIGHT", p.H)),
                par);
        }

        private static XElement BuildLink(ScadaSchemePrimitive p, Dictionary<long, long> blockIds,
            ScadaPouGenSettings s, string marka, int dx, int dy, ScadaPouBuildOutput output)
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
                new XElement("PointList",
                    new XAttribute("PL", OffsetPointList(p.Values.Get("PL").Trim(), dx, dy))),
                new XElement("FirstPoint", new XAttribute("FP", fp)),
                new XElement("LastPoint", new XAttribute("LP", lp)));
        }

        /// <summary>F154: подпись POU — <c>GrObj/OnePrim</c> с кодом объекта 1.</summary>
        private static XElement BuildLabel(ScadaSchemePrimitive p, long t11Id, string marka, int dx, int dy) =>
            BuildPrim(p, t11Id, marka, dx, dy);

        /// <summary>F159: элемент графики POU (<c>GrObj/OnePrim</c>) — подпись (1), рамка (2),
        /// линия (7) и прочие графические объекты шаблона. Код объекта переносится из шаблона
        /// как есть: в выгрузке SCADA рамка — это <c>OnePrim OBJTYPE="2"</c>, а не <c>Block</c>
        /// (слой FBD рисуется поверх графики и закрывал подписи).</summary>
        private static XElement BuildPrim(ScadaSchemePrimitive p, long t11Id, string marka, int dx, int dy)
        {
            string code = (p.GroBjType ?? "").Trim();
            if (code.Length == 0) code = "1";
            return new XElement("OnePrim",
                new XAttribute("SourceT11ID", t11Id),
                new XAttribute("X", p.X + dx),
                new XAttribute("Y", p.Y + dy),
                new XAttribute("WIDTH", p.W),
                new XAttribute("HEIGHT", p.H),
                new XAttribute("OBJTYPE", code),
                new XAttribute("GRNUM", p.GrNum),
                new XAttribute("DRAWTYPE", p.DrawType),
                new XAttribute("PenParams", p.PenParams),
                new XAttribute("PenColor", p.PenColor),
                new XAttribute("BrushColor", p.BrushColor),
                new XAttribute("GradColor", p.GradColor),
                new XAttribute("ScriptName", ""),
                new XElement("PARAMS", ScadaPouObjectRules.RenderValue(p.Params, marka)));
        }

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

        private static string BuildDocument(IEnumerable<XElement> pous,
            List<ScadaPouCard> cards, SortedDictionary<long, (string Info, string LibName)> isaInfos,
            ScadaPouGenSettings s, ScadaPouBuildOutput output, XElement? colorStyles)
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
            // F155: в POU объединены разные марки, поэтому Info карточек должны различаться;
            // совпадение (одна марка в двух строках или столкновение «марка + PREFIX») — предупреждение,
            // записи не выбрасываются: иначе блоки ссылались бы на отсутствующую карточку
            foreach (var dup in uniqueCards.GroupBy(c => c.Info, StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Key.Length > 0 && g.Count() > 1))
                output.Warnings.Add($"в файле повторяется Info карточки «{dup.Key}» " +
                                    $"({dup.Count()} записей: {string.Join(", ", dup.Select(c => c.Id))}) — " +
                                    "импорт может отказать, проверьте марки строк");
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

        // ================== F163: код для вставки в POU (BufScada) ==================

        /// <summary>F163: собрать текст «как из буфера обмена SCADA» для одного POU: корень
        /// <c>&lt;BufScada&gt;</c> с <c>Common PageMode="4" PageID=ID POU</c>, затем <c>ISAGraf</c>
        /// (блоки/связи как есть), <c>GrObj</c> (F163.1: ссылки на стили заменены литеральными
        /// цветами — см. <see cref="ResolveColorStyleRefs"/>), пустой <c>COLORSTYLES</c> и только
        /// по этому POU <c>ISAOBJSINFO</c>/<c>ISACARDSINFO</c>. Обёртки <c>POUS/OnePOU/PARAMS</c> нет:
        /// страница-приёмник уже открыта в SCADA, её имя и размер остаются своими (так же устроена
        /// выгрузка заказчика <c>…DVG0033_1.txt</c>).</summary>
        private static ScadaPouClipboardPou BuildClipboardPou(XElement pou, string baseFileName, int fileSeq,
            int pouIndex, List<ScadaPouCard> cards,
            SortedDictionary<long, (string Info, string LibName)> isaInfos, XElement? colorStyles,
            ICollection<string>? warnings, ScadaPouGenSettings s)
        {
            string pouName = ((string?)pou.Attribute("NAME") ?? "").Trim();
            long pageId = LongAttrOrZero(pou, "ID");
            var isaGraf = pou.Element("ISAGraf");
            var blocks = isaGraf?.Element("Blocks")?.Elements("Block").ToList() ?? new List<XElement>();
            var links = isaGraf?.Element("Links")?.Elements("Link").ToList() ?? new List<XElement>();
            var gotos = isaGraf?.Element("Gotos");
            var prims = pou.Element("GrObj")?.Elements("OnePrim").ToList() ?? new List<XElement>();

            // «Только используемое»: карточки и объекты состава — по ссылкам блоков (цвета
            // объектов пишутся литералами, палитра в кадре не нужна — см. F163.1 ниже)
            var usedCards = new HashSet<long>();
            var usedIsa = new HashSet<long>();
            foreach (var block in blocks)
            {
                var par = block.Element("Params");
                long cardId = LongAttrOrZero(par, "cardId");
                if (cardId > 0) usedCards.Add(cardId);
                long isaId = LongAttrOrZero(par, "IsaObjId");
                if (isaId != 0) usedIsa.Add(isaId);
            }


            var root = new XElement("BufScada",
                new XElement("Common",
                    new XAttribute("VER", s.FileVersion ?? ""),
                    new XAttribute("PageMode", ClipboardPageMode),
                    new XAttribute("PageID", pageId),
                    new XAttribute("Project", s.Project ?? ""),
                    new XAttribute("isCut", "false"),
                    new XAttribute("isFFB", "false"),
                    new XAttribute("ControllerTypeName", s.ControllerTypeName ?? ""),
                    new XAttribute("ControllerID", s.ControllerId ?? ""),
                    new XAttribute("ResuorceID", s.ResourceId ?? "")),
                new XElement("ISAGraf",
                    new XElement("Blocks", blocks.Select(b => new XElement(b))),
                    gotos != null ? new XElement(gotos) : new XElement("Gotos"),
                    new XElement("Links", links.Select(l => new XElement(l)))),
                new XElement("GrObj", prims.Select(p => new XElement(p))));

            // F163.1: цвета объектов — ЛИТЕРАЛАМИ из палитры, а не ссылками 0x20000000|(ID−1).
            // Вставка из буфера, в отличие от импорта файла, стили по ИМЕНИ не сопоставляет и ищет
            // их по ID в палитре ПРОЕКТА: «№_TenixClosedWindow» в библиотеке — ID 160, в проекте
            // заказчика — 180, поэтому ссылка 536871071 давала «Ошибка определения BrushColor.
            // Имя стиля не определено» даже при полной палитре в кадре. Цвет стиля статический,
            // поэтому литерал рисуется так же, но не зависит от нумерации стилей проекта.
            ResolveColorStyleRefs(root, colorStyles, warnings);

            // раздел остаётся (порядок как в образце заказчика), но ПУСТЫМ: ссылок на стили в кадре
            // нет, а записи палитры библиотеки в проекте не разрешаются
            root.Add(new XElement("COLORSTYLES"));

            if (usedIsa.Count > 0)
            {
                var isaUsed = isaInfos.Where(kv => usedIsa.Contains(kv.Key)).ToList();
                if (isaUsed.Count > 0)
                    root.Add(new XElement("ISAOBJSINFO", isaUsed.Select(kv =>
                        new XElement("rec",
                            new XAttribute("ID", kv.Key),
                            new XAttribute("Info", kv.Value.Info),
                            new XAttribute("LibName", kv.Value.LibName)))));
            }

            var cardList = cards
                .Where(c => usedCards.Contains(c.Id))
                .GroupBy(c => c.Id)
                .Select(g => g.First())
                .OrderBy(c => c.Info, StringComparer.Ordinal)
                .ThenBy(c => c.Id)
                .ToList();
            if (cardList.Count > 0)
                root.Add(new XElement("ISACARDSINFO", cardList.Select(c =>
                    new XElement("rec",
                        new XAttribute("ID", c.Id),
                        new XAttribute("Info", c.Info),
                        new XAttribute("IsRetain", c.IsRetain),
                        new XAttribute("Name", c.Name),
                        new XAttribute("SSize", c.SSize),
                        new XAttribute("KLPath", ToPlaceholder(c.KLPath))))));

            return new ScadaPouClipboardPou
            {
                PouName = pouName,
                FileName = ClipboardFileName(baseFileName, fileSeq, pouIndex, pouName),
                FileSeq = fileSeq,
                PouIndex = pouIndex,
                PageId = pageId,
                Text = FormatClipboardText(root, warnings),
                BlockCount = blocks.Count,
                LinkCount = links.Count,
                PrimCount = prims.Count,
                CardCount = cardList.Count
            };
        }

        /// <summary>F163: имя файла кода вставки — «База_N_MM_ИмяPOU.txt», где «База» — имя группы
        /// «Контроллер_Тип_Шаблон», N — номер .xml-файла группы, MM — номер POU в файле (два знака),
        /// «ИмяPOU» — имя POU по правилу F37 (пробелы и запрещённые символы → «_»). Имя POU в имени
        /// файла нужно потому, что после вставки открывают именно этот POU.</summary>
        public static string ClipboardFileName(string? baseFileName, int fileSeq, int pouIndex, string? pouName)
        {
            string b = ScadaPouObjectService.SafeFilePart(baseFileName, "POU");
            string p = ScadaPouObjectService.SafeFilePart(pouName, "POU");
            if (p.Length > 60) p = p.Substring(0, 60);
            string name = b + "_" + Math.Max(1, fileSeq).ToString(CultureInfo.InvariantCulture) + "_" +
                          Math.Max(1, pouIndex).ToString("00", CultureInfo.InvariantCulture) + "_" + p;
            if (name.Length > 150) name = name.Substring(0, 150);
            name = name.TrimEnd('_', '.', ' ');
            return name + ClipboardExtension;
        }

        /// <summary>F163.2: строка в том виде, в каком её должен содержать <c>.txt</c>: перевод буфера
        /// в ANSI (<see cref="ClipboardAnsiCodePage"/>) и обратный разбор как UTF-8 возвращают
        /// исходный текст. Т.е. <c>ToClipboardAnsi(s)</c> = <c>CP1251.GetString(UTF8.GetBytes(s))</c>:
        /// «Защита» → «Р—Р°С‰РёС‚Р°» — ровно так записан образец заказчика.</summary>
        public static string ToClipboardAnsi(string? text)
        {
            string src = text ?? "";
            return src.Length == 0 ? "" : ClipboardAnsiEncoding.GetString(Encoding.UTF8.GetBytes(src));
        }

        /// <summary>F163.2: что увидит SCADA — обратное к <see cref="ToClipboardAnsi"/>:
        /// ANSI-байты строки разбираются как UTF-8. Должно в точности совпасть с текстом
        /// <c>.xml</c> (кроме цветов, F163.1).</summary>
        public static string FromClipboardAnsi(string? text)
        {
            string src = text ?? "";
            return src.Length == 0 ? "" : Encoding.UTF8.GetString(ClipboardAnsiEncoding.GetBytes(src));
        }

        /// <summary>F163.2: кодовая страница буфера обмена SCADA (Windows-1251).</summary>
        private static Encoding ClipboardAnsiEncoding => Encoding.GetEncoding(ClipboardAnsiCodePage);

        /// <summary>F163: сериализация кадра копирования — префикс <c>AGRAPH&gt;&gt;</c> без перевода
        /// строки, декларация UTF-8, отступы 2 пробела, ТОЛЬКО CRLF, реальный байт 0x08 в KLPath,
        /// без BOM и без плейсхолдера разделителя (текст предназначен для вставки, а не для файла).
        /// F163.2: тело кадра переводится в ANSI-совместимый вид (<see cref="ToClipboardAnsi"/>) —
        /// иначе кириллица после вставки становится «?».</summary>
        public static string FormatClipboardText(XElement root, ICollection<string>? warnings = null)
        {
            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                NewLineChars = "\r\n",
                NewLineHandling = NewLineHandling.None,
                OmitXmlDeclaration = true,
                CheckCharacters = false
            };
            var sb = new StringBuilder();
            using (var writer = XmlWriter.Create(sb, settings)) root.Save(writer);
            string body = sb.ToString()
                .Replace(PathSeparatorPlaceholder, GroupSeparator.ToString())
                .Replace(" />", "/>");
            // редактор SCADA ждёт CRLF (в образце заказчика — только CRLF), голых LF не оставляем
            body = body.Replace("\r\n", "\n").Replace("\n", "\r\n");

            // F163.2: SCADA переводит буфер в ANSI и разбирает байты как UTF-8 — пишем кириллицу
            // в том же «двойном» виде, что и образец заказчика, иначе все не-ASCII символы → «?»
            string clipboard = ToClipboardAnsi(body);
            if (!string.Equals(FromClipboardAnsi(clipboard), body, StringComparison.Ordinal))
                warnings?.Add("F163.2: в тексте есть символы вне CP1251 — после вставки они станут «?» " +
                              "(проверьте подписи: допустимы кириллица, «»№, тире, латиница)");

            return ClipboardPrefix + "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" + clipboard + "\r\n";
        }

        /// <summary>F163: записать коды вставки в папку — по файлу на POU (UTF-8 БЕЗ BOM, CRLF)
        /// плюс <c>_index.txt</c> с соответствием «POU → файл → счётчики». Возвращает число
        /// записанных файлов POU (оглавление не считается). F163.2: кириллица в файле уже
        /// в ANSI-совместимом виде (см. <see cref="ToClipboardAnsi"/>), оглавление — обычным UTF-8.</summary>
        public static int WriteClipboardFiles(string? dir, IReadOnlyList<ScadaPouClipboardPou>? pous)
        {
            if (string.IsNullOrWhiteSpace(dir) || pous == null || pous.Count == 0) return 0;
            Directory.CreateDirectory(dir);
            var encoding = new UTF8Encoding(false);
            int written = 0;
            foreach (var pou in pous)
            {
                if (string.IsNullOrWhiteSpace(pou.FileName)) continue;
                File.WriteAllText(Path.Combine(dir, pou.FileName), pou.Text ?? "", encoding);
                written++;
            }
            File.WriteAllText(Path.Combine(dir, ClipboardIndexFileName), ClipboardIndexText(pous), encoding);
            return written;
        }

        /// <summary>F163: оглавление папки кодов вставки (колонки через табуляцию — открывается
        /// в Excel и читается глазами).</summary>
        public static string ClipboardIndexText(IReadOnlyList<ScadaPouClipboardPou>? pous)
        {
            var list = pous ?? (IReadOnlyList<ScadaPouClipboardPou>)Array.Empty<ScadaPouClipboardPou>();
            var sb = new StringBuilder();
            sb.Append("F163: код для вставки в POU (формат копирования SCADA: ")
              .Append(ClipboardPrefix).Append(" + BufScada, PageMode=")
              .Append(ClipboardPageMode.ToString(CultureInfo.InvariantCulture)).Append(")\r\n");
            sb.Append("Сформировано: ")
              .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
              .Append("\r\n");
            // F163.2: предупреждение для того, кто откроет папку
            sb.Append("ВНИМАНИЕ: кириллица в .txt записана в ANSI-совместимом виде (как в образце SCADA) —\r\n")
              .Append("в Блокноте она выглядит искажённой, это нормально. Файл НЕ пересохранять в другой\r\n")
              .Append("кодировке: откройте .txt, Ctrl+A / Ctrl+C и вставьте в открытый POU (Ctrl+V).\r\n");
            sb.Append("POU\tФайл\tБлоков\tСвязей\tПодписей\tКарточек\tPageID\tСимволов\r\n");
            foreach (var p in list)
                sb.Append(p.PouName ?? "").Append('\t').Append(p.FileName ?? "").Append('\t')
                  .Append(p.BlockCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(p.LinkCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(p.PrimCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(p.CardCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(p.PageId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append((p.Text ?? "").Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            return sb.ToString();
        }

        // ================== F156: цветовые стили (COLORSTYLES) ==================

        /// <summary>F156: ID стиля по значению <c>PENCOLOR</c>/<c>BRUSHCOLOR</c>:
        /// <c>0x20000000 | (ID − 1)</c> (536871071 → стиль 160, 536870939 → 28). Значения меньше
        /// базы — обычный цвет, <c>536870911</c> — «цвета нет»; null — не ссылка.</summary>
        public static int? ColorStyleIdOf(int value)
        {
            if (value < ColorStyleRefBase || value == NoColorValue) return null;
            long id = (long)value - ColorStyleRefBase + 1;
            return id > 0 && id <= 100000 ? (int)id : null;
        }

        /// <summary>F163.1: заменить в кадре <c>BufScada</c> (графика <c>GrObj</c>, блоки, связи)
        /// ссылки на цветовые стили (<c>PenColor/BrushColor/GradColor = 0x20000000|(ID−1)</c>)
        /// литеральными цветами из палитры. Нужно только КОДУ ВСТАВКИ: при вставке из буфера SCADA
        /// стили по имени не сопоставляет и новых не создаёт (в отличие от импорта <c>.xml</c>, где
        /// запись ищется по имени — F158/F160), а ищет ID в палитре ПРОЕКТА, нумерация которой другая
        /// (библиотека: «№_TenixClosedWindow» — 160, проект заказчика — 180 → «Ошибка определения
        /// BrushColor. Имя стиля не определено»). Цвет стиля статический, поэтому литерал рисуется
        /// так же. В <c>.xml</c> ссылки остаются как есть. Возвращает число заменённых атрибутов;
        /// стиль, которого нет в палитре, даёт <see cref="NoColorValue"/> и предупреждение.</summary>
        public static int ResolveColorStyleRefs(XElement? grObj, XElement? colorStyles,
            ICollection<string>? warnings = null)
        {
            if (grObj == null) return 0;
            var palette = new Dictionary<int, int>();
            if (colorStyles != null)
                foreach (var rec in colorStyles.DescendantsAndSelf().Where(e =>
                             string.Equals(e.Name.LocalName, "rec", StringComparison.OrdinalIgnoreCase)))
                {
                    long id = LongAttrOrZero(rec, "ID");
                    if (id <= 0 || id > int.MaxValue || palette.ContainsKey((int)id)) continue;
                    palette[(int)id] = (int)LongAttrOrZero(rec, "Color");
                }

            int replaced = 0;
            foreach (var element in grObj.DescendantsAndSelf())
                foreach (var attr in element.Attributes())
                {
                    string name = attr.Name.LocalName;
                    if (!IsColorAttr(name) ||
                        !int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out int value))
                        continue;
                    int? styleId = ColorStyleIdOf(value);
                    if (styleId == null) continue;
                    if (palette.TryGetValue(styleId.Value, out int color))
                    {
                        attr.Value = color.ToString(CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        attr.Value = NoColorValue.ToString(CultureInfo.InvariantCulture);
                        warnings?.Add($"F163.1: цветовой стиль ID {styleId} ({name}) отсутствует в " +
                                      "палитре — в коде вставки цвет снят («цвета нет»); добавьте " +
                                      "<rec ID=… Name=… Color=…/> в «Цветовые стили»");
                    }
                    replaced++;
                }
            return replaced;
        }

        /// <summary>F163.1: атрибут цвета примитива — <c>PenColor</c>/<c>BrushColor</c>/<c>GradColor</c>
        /// (в выгрузках SCADA — <c>PENCOLOR/BRUSHCOLOR/GRADCOLOR</c>).</summary>
        private static bool IsColorAttr(string name) =>
            string.Equals(name, "PenColor", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "BrushColor", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "GradColor", StringComparison.OrdinalIgnoreCase);

        /// <summary>F156: разобрать записи палитры <c>&lt;rec ID Name Color/&gt;</c> — с обёрткой
        /// <c>&lt;COLORSTYLES&gt;</c> или без; записи без ID пропускаются, дубли ID — первая.</summary>
        public static List<ScadaLibraryColorStyle> ParseColorStyles(string? text)
        {
            var list = new List<ScadaLibraryColorStyle>();
            string src = (text ?? "").Trim();
            if (src.Length == 0) return list;
            string xml = src.IndexOf("<COLORSTYLES", StringComparison.OrdinalIgnoreCase) >= 0
                ? src
                : "<COLORSTYLES>" + src + "</COLORSTYLES>";
            XElement root;
            try
            {
                root = XElement.Parse(xml, LoadOptions.None);
            }
            catch
            {
                return list;
            }
            foreach (var rec in root.DescendantsAndSelf().Where(e =>
                         string.Equals(e.Name.LocalName, "rec", StringComparison.OrdinalIgnoreCase)))
            {
                long id = LongAttrOrZero(rec, "ID");
                if (id <= 0 || list.Any(x => x.Id == id)) continue;
                list.Add(new ScadaLibraryColorStyle
                {
                    Id = id,
                    Name = (AttrOrNull(rec, "Name") ?? "").Trim(),
                    Color = (int)LongAttrOrZero(rec, "Color")
                });
            }
            return list;
        }

        /// <summary>F156: объединить палитры из нескольких источников: приоритет — порядок
        /// аргументов (первая запись с таким ID побеждает), результат — по возрастанию ID.</summary>
        public static List<ScadaLibraryColorStyle> MergeColorStyles(params string?[]? sources)
        {
            var map = new SortedDictionary<long, ScadaLibraryColorStyle>();
            foreach (string? src in sources ?? Array.Empty<string?>())
                foreach (var rec in ParseColorStyles(src))
                    if (!map.ContainsKey(rec.Id)) map[rec.Id] = rec;
            return map.Values.ToList();
        }

        /// <summary>F156: текст записей палитры (по записи на строку) — для поля «Цветовые стили».</summary>
        public static string FormatColorStyles(IEnumerable<ScadaLibraryColorStyle>? styles) =>
            string.Join("\r\n", (styles ?? Enumerable.Empty<ScadaLibraryColorStyle>())
                .OrderBy(c => c.Id)
                .Select(c => new XElement("rec",
                    new XAttribute("ID", c.Id),
                    new XAttribute("Name", c.Name ?? ""),
                    new XAttribute("Color", c.Color)).ToString(SaveOptions.DisableFormatting)));

        /// <summary>F156: ссылки шаблонов на цветовые стили: ID стиля → число ссылок и пример
        /// примитива (текст подписи), чтобы предупреждение было понятным.</summary>
        public static SortedDictionary<long, (int Uses, string Sample)> ColorStyleRefs(
            IEnumerable<ScadaLibraryTemplate>? templates)
        {
            var refs = new SortedDictionary<long, (int Uses, string Sample)>();
            if (templates == null) return refs;
            foreach (var template in templates)
            {
                if (template == null) continue;
                foreach (var p in template.Primitives)
                    foreach (int value in new[] { p.PenColor, p.BrushColor })
                    {
                        int? id = ColorStyleIdOf(value);
                        if (id == null) continue;
                        long key = id.Value;
                        if (refs.TryGetValue(key, out var seen))
                            refs[key] = (seen.Uses + 1, seen.Sample);
                        else
                            refs[key] = (1, PrimSample(p));
                    }
            }
            return refs;
        }

        /// <summary>F156: строка состояния палитры для окна генерации — что взято из настройки,
        /// что из библиотеки, что дополнено по умолчанию и какие ID не разрешены.</summary>
        public static string ColorStylesStatus(string? settingsText, ScadaLibraryCatalog? catalog,
            IEnumerable<ScadaLibraryTemplate>? templates)
        {
            var refs = ColorStyleRefs(templates);
            var fromSettings = ParseColorStyles(settingsText);
            var styles = MergeColorStyles(settingsText, catalog?.ColorStylesText);
            var defaults = new List<ScadaLibraryColorStyle>();
            foreach (var rec in ParseColorStyles(DefaultColorStyles))
                if (refs.ContainsKey(rec.Id) && styles.All(x => x.Id != rec.Id))
                {
                    styles.Add(rec);
                    defaults.Add(rec);
                }
            var missing = refs.Keys.Where(id => styles.All(x => x.Id != id)).ToList();
            var parts = new List<string>
            {
                $"стилей в настройке: {fromSettings.Count}",
                $"в библиотеке: {catalog?.ColorStyleCount ?? 0}"
            };
            if (defaults.Count > 0)
                parts.Add("дополнено: " + string.Join(", ",
                    defaults.Select(d => $"ID {d.Id} «{d.Name}» (цвет {d.Color})")));
            parts.Add(refs.Count == 0
                ? "ссылок на стили в шаблонах нет"
                : missing.Count == 0
                    ? $"ссылки шаблонов разрешены все (стилей {styles.Count})"
                    : "не хватает: ID " +
                      string.Join(", ", missing.Select(id => id.ToString(CultureInfo.InvariantCulture))) +
                      " — SCADA подставит красный");
            return string.Join("; ", parts);
        }

        /// <summary>Подпись примитива для предупреждений о стилях: «подпись «Стат. бит 9…»».</summary>
        private static string PrimSample(ScadaSchemePrimitive p)
        {
            string text = (p.Text ?? "").Replace("\n", " ").Trim();
            if (text.Length > 40) text = text.Substring(0, 40) + "…";
            return text.Length > 0 ? p.KindText + " «" + text + "»" : p.KindText + " #" + p.Id;
        }

        /// <summary>F156: раздел <c>COLORSTYLES</c> — палитра проекта. Источники по приоритету:
        /// поле настроек, палитра открытой библиотеки, затем недостающие стили, на которые есть
        /// реальные ссылки (<see cref="DefaultColorStyles"/>; F158 — с полным проектным именем
        /// стиля, чтобы SCADA не создавала при импорте новый стиль). Раздел пишется ВСЕГДА, когда
        /// палитра непустая: без него SCADA не разрешает ссылки <c>0x20000000|…</c> и красит красным.
        /// F163.1: это относится к <c>.xml</c> (импорт сопоставляет стили по имени); в коде вставки
        /// цвета литеральные и раздел пуст — см. <see cref="ResolveColorStyleRefs"/>.</summary>
        private static XElement? BuildColorStyles(ScadaPouGenSettings s, ScadaLibraryCatalog? catalog,
            IEnumerable<ScadaLibraryTemplate>? templates, ScadaPouBuildOutput output)
        {
            var refs = ColorStyleRefs(templates);
            var styles = MergeColorStyles(s.ColorStyles, catalog?.ColorStylesText);
            if (refs.Count > 0)
                foreach (var rec in ParseColorStyles(DefaultColorStyles))
                    if (refs.ContainsKey(rec.Id) && styles.All(x => x.Id != rec.Id))
                        styles.Add(rec);

            foreach (var kv in refs)
            {
                if (styles.Any(x => x.Id == kv.Key)) continue;
                output.Warnings.Add($"цветовой стиль ID {kv.Key} ({kv.Value.Sample}, ссылок {kv.Value.Uses}) " +
                                    "отсутствует в палитре COLORSTYLES — SCADA подставит красный; " +
                                    "добавьте <rec ID=… Name=… Color=…/> в «Цветовые стили» " +
                                    "или возьмите палитру из библиотеки");
            }

            if (styles.Count == 0) return null;
            var element = new XElement("COLORSTYLES");
            foreach (var c in styles.OrderBy(c => c.Id))
                element.Add(new XElement("rec",
                    new XAttribute("ID", c.Id),
                    new XAttribute("Name", c.Name ?? ""),
                    new XAttribute("Color", c.Color)));
            return element;
        }

        /// <summary>F156.1: подписи шаблона, лежащие ВНУТРИ прямоугольников блоков (доля площади
        /// не меньше <paramref name="minPercent"/>). Так в библиотеке сделаны подписи входов
        /// FCOM16/FCOM8 (<c>DVG0033</c>, <c>DVG15002</c>, <c>KLPD4101</c>): в шаблоне они видны —
        /// порядок отрисовки задаёт <c>MSORT</c>, а в файле POU его нет, поэтому слой блоков
        /// (FBD) перекрывает подпись и текст на POU не читается.
        /// F159: перекрывающими считаются только блоки FBD (31/34/35/36/37) — рамки (2) и линии (7)
        /// переносятся в графику <c>GrObj</c> и, как и подписи, лежат НИЖЕ слоя FBD.</summary>
        public static List<ScadaPouCoveredLabel> CoveredLabels(ScadaLibraryTemplate? template, int minPercent = 60)
        {
            var list = new List<ScadaPouCoveredLabel>();
            if (template == null) return list;
            int threshold = Math.Max(1, Math.Min(100, minPercent));
            var blocks = template.Primitives
                .Where(p => IsFbdBlock(p) && p.W > 0 && p.H > 0)
                .ToList();
            if (blocks.Count == 0) return list;
            foreach (var label in template.Primitives.Where(IsLabel))
            {
                if (label.W <= 0 || label.H <= 0) continue;
                long area = (long)label.W * label.H;
                foreach (var block in blocks)
                {
                    long dx = Math.Min(label.X + label.W, block.X + block.W) - Math.Max(label.X, block.X);
                    long dy = Math.Min(label.Y + label.H, block.Y + block.H) - Math.Max(label.Y, block.Y);
                    if (dx <= 0 || dy <= 0) continue;
                    int percent = (int)(dx * dy * 100 / area);
                    if (percent < threshold) continue;
                    list.Add(new ScadaPouCoveredLabel
                    {
                        Id = label.Id,
                        Text = label.Text ?? "",
                        BlockText = BlockName(block),
                        BlockId = block.Id,
                        CoveredPercent = percent
                    });
                    break;
                }
            }
            return list;
        }

        /// <summary>F161: правило для текста перекрытой подписи. Порядок проверок — от самого
        /// «сильного» решения: подписи выключены → «не выводить» → «в блок» выключено →
        /// у блока есть карточка (её тег = UPPER(Info)+T11Text, F109) и «писать и в блоки
        /// с карточкой» не разрешено → перенос в <c>T11Text</c>. Одна и та же функция решает
        /// и саму сборку, и текст предупреждения, поэтому обе стороны не расходятся.</summary>
        public static ScadaPouCoveredLabelAction CoveredLabelAction(ScadaPouGenSettings? settings, bool blockHasCard)
        {
            var s = settings ?? new ScadaPouGenSettings();
            if (!s.IncludeLabels) return ScadaPouCoveredLabelAction.LabelsOff;
            if (s.DropCoveredLabels) return ScadaPouCoveredLabelAction.Dropped;
            if (!s.CoveredLabelsInBlock) return ScadaPouCoveredLabelAction.SkippedOption;
            if (blockHasCard && !s.CoveredLabelsInCardBlocks) return ScadaPouCoveredLabelAction.SkippedCard;
            return ScadaPouCoveredLabelAction.InBlock;
        }

        /// <summary>F161: что сделано с текстом перекрытой подписи — для предупреждений
        /// и журнала (видно, почему легенда не попала в блок).</summary>
        public static string CoveredLabelActionName(ScadaPouCoveredLabelAction action) => action switch
        {
            ScadaPouCoveredLabelAction.InBlock => "текст перенесён в блок (Params/@T11Text)",
            ScadaPouCoveredLabelAction.Dropped => "подпись не выведена в POU (настройка «не выводить " +
                                                 "перекрытые подписи») — в POU она всё равно не видна",
            ScadaPouCoveredLabelAction.SkippedCard => "текст в блок НЕ перенесён: у блока есть карточка, " +
                                                      "а её тег в SCADA = UPPER(Info)+T11Text — включите " +
                                                      "«…и в блоки с карточкой» только после проверки импорта",
            ScadaPouCoveredLabelAction.SkippedOption => "текст в блок не перенесён — настройка «текст " +
                                                        "подписей из-под блоков — в блок» выключена",
            _ => "подписи схемы не выводятся"
        };

        /// <summary>Имя блока для предупреждений: TYPENAME, текст константы или вид примитива.</summary>
        private static string BlockName(ScadaSchemePrimitive block)
        {
            if (block.TypeName.Length > 0) return block.TypeName;
            string text = Shorten(block.Text, 30);
            return text.Length > 0 ? block.KindText + " «" + text + "»" : block.KindText;
        }

        /// <summary>F165: список имён шаблонов для предупреждения (не больше трёх, дальше «…»).</summary>
        private static string ShortTemplateList(string names)
        {
            var parts = (names ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 3) return string.Join("+", parts);
            return string.Join("+", parts.Take(3)) + "…";
        }

        /// <summary>Обрезать текст для предупреждения (переводы строк → пробелы).</summary>
        private static string Shorten(string? text, int max)
        {
            string value = (text ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            while (value.Contains("  ", StringComparison.Ordinal)) value = value.Replace("  ", " ");
            return value.Length > max ? value.Substring(0, max) + "…" : value;
        }

        /// <summary>Атрибут элемента без учёта регистра имени (нет — null).</summary>
        private static string? AttrOrNull(XElement element, string name) =>
            element.Attributes().FirstOrDefault(a =>
                string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;

        /// <summary>Числовой атрибут элемента (нет элемента/атрибута/нечисло — 0).</summary>
        private static long LongAttrOrZero(XElement? element, string name) =>
            element != null && long.TryParse((AttrOrNull(element, name) ?? "").Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out long value) ? value : 0;

        private static string ToPlaceholder(string path) =>
            string.IsNullOrEmpty(path) ? "" : path.Replace(GroupSeparator.ToString(), PathSeparatorPlaceholder);

        // ================== F155: несколько марок в одном POU ==================

        /// <summary>Точка ломаной <c>[PL]</c> «(x,y)» с необязательным маркером «*» — тот же
        /// формат, что разбирает <see cref="ScadaLibraryService"/>.</summary>
        private static readonly Regex PointRe = new(
            @"(?<star>\*)?\(\s*(?<x>-?\d+)\s*,\s*(?<y>-?\d+)\s*\)", RegexOptions.Compiled);

        /// <summary>F155: сдвинуть ломаную <c>[PL]</c> экземпляра — координаты всех точек +(dx,dy),
        /// маркер «*» и остальной текст сохраняются; без сдвига строка не меняется.</summary>
        public static string OffsetPointList(string? rawPl, int dx, int dy)
        {
            string text = rawPl ?? "";
            if (text.Length == 0 || (dx == 0 && dy == 0)) return text;
            return PointRe.Replace(text, m =>
            {
                int x = int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture) + dx;
                int y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture) + dy;
                return (m.Groups["star"].Success ? "*" : "") + "(" +
                       x.ToString(CultureInfo.InvariantCulture) + "," +
                       y.ToString(CultureInfo.InvariantCulture) + ")";
            });
        }

        /// <summary>F155: габариты экземпляра по фактическим примитивам шаблона (блоки и подписи —
        /// прямоугольники, связи — точки <c>[PL]</c>); пустой шаблон — размер его страницы.</summary>
        public static (int MinX, int MinY, int MaxX, int MaxY) InstanceBox(ScadaLibraryTemplate template)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            void Grow(int x, int y, int w, int h)
            {
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x + w > maxX) maxX = x + w;
                if (y + h > maxY) maxY = y + h;
            }
            foreach (var p in template.Primitives)
            {
                if (p.IsConnection)
                {
                    foreach (Match m in PointRe.Matches(p.Values.Get("PL")))
                        Grow(int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                             int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture), 0, 0);
                    continue;
                }
                Grow(p.X, p.Y, p.W, p.H);
            }
            if (minX == int.MaxValue)
                return (0, 0, Math.Max(1, template.Width), Math.Max(1, template.Height));
            return (minX, minY, maxX, maxY);
        }

        /// <summary>F155: смещение экземпляра <paramref name="i"/> при раскладке «Вертикально» /
        /// «Горизонтально» / «Сетка» (зазоры из настроек, столбцов в сетке — не меньше 1).</summary>
        public static (int Dx, int Dy) InstanceOffset(int i, int boxW, int boxH,
            ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            int gapX = Math.Max(0, s.InstanceGapX);
            int gapY = Math.Max(0, s.InstanceGapY);
            switch (ScadaInstanceLayout.Normalize(s.InstanceLayout))
            {
                case ScadaInstanceLayout.Horizontal:
                    return (i * (Math.Max(1, boxW) + gapX), 0);
                case ScadaInstanceLayout.Grid:
                    int cols = Math.Max(1, s.InstanceColumns);
                    return ((i % cols) * (Math.Max(1, boxW) + gapX),
                            (i / cols) * (Math.Max(1, boxH) + gapY));
                default:
                    return (0, i * (Math.Max(1, boxH) + gapY));
            }
        }

        // ================== F165: сегменты объединённого POU (разные шаблоны) ==================

        /// <summary>F165: части POU, зависящие только от ШАБЛОНА (кэш на один POU): объекты
        /// состава, слои примитивов (блоки FBD, графика, подписи, связи), габарит и решения по
        /// перекрытым подписям. В объединённом POU каждый сегмент берёт свои части.</summary>
        private sealed class PouParts
        {
            public ScadaLibraryTemplate Template { get; set; } = null!;
            public Dictionary<long, ScadaLibraryIsa> IsaById { get; } = new();
            public List<ScadaSchemePrimitive> BlockPrims { get; } = new();
            public List<ScadaSchemePrimitive> ShapePrims { get; } = new();
            public List<ScadaSchemePrimitive> LabelPrims { get; } = new();
            public List<ScadaSchemePrimitive> LinkPrims { get; } = new();
            public List<ScadaPouCoveredLabel> CoveredLabels { get; } = new();
            public Dictionary<long, ScadaPouCoveredLabelAction> CoveredActions { get; } = new();
            public Dictionary<long, string> BlockExtras { get; } = new();
            public Dictionary<long, long> BlockCardIds { get; } = new();
            public int MinX { get; set; }
            public int MinY { get; set; }
            public int MaxX { get; set; }
            public int MaxY { get; set; }

            /// <summary>Ширина/высота габарита сегмента по фактическим примитивам.</summary>
            public int BoxW => Math.Max(1, MaxX - MinX);
            public int BoxH => Math.Max(1, MaxY - MinY);
        }

        /// <summary>F165: подготовить части шаблона для POU (тип состава, слои примитивов,
        /// габарит, решения по перекрытым подписям) — один раз на шаблон в пределах POU.
        /// F159: в FBD-слой идут только объекты логики, рамки/линии — графика <c>GrObj</c>.</summary>
        private static PouParts BuildPouParts(ScadaLibraryCatalog catalog, ScadaLibraryTemplate template,
            ScadaPouGenSettings s, ScadaPouBuildOutput output)
        {
            var parts = new PouParts { Template = template };
            var type = catalog.FindType(template.OwnerTypeId) ?? catalog.FindTypeByName(template.OwnerTypeName);
            if (type == null)
                output.Warnings.Add($"«{template.Name}»: тип «{template.OwnerTypeName}» не найден в библиотеке — " +
                                    "карточки будут без PREFIX/DISC/INITIALVALUE");
            if (type != null)
                foreach (var isa in type.IsaObjects) parts.IsaById[isa.Id] = isa;

            parts.BlockPrims.AddRange(template.Primitives.Where(IsFbdBlock).OrderByDescending(GroBjTypeNumber));
            parts.ShapePrims.AddRange(template.Primitives
                .Where(p => !p.IsConnection && !IsLabel(p) && !IsFbdBlock(p)));
            parts.LinkPrims.AddRange(template.Primitives.Where(p => p.IsConnection));
            // F156.2: перекрытые блоком подписи — в конец графики («на первый план»);
            // F161: «не выводить перекрытые подписи» — такие подписи в POU не пишутся вовсе
            var coveredLabels = CoveredLabels(template);
            var coveredIds = new HashSet<long>(coveredLabels.Select(c => c.Id));
            parts.LabelPrims.AddRange(template.Primitives.Where(IsLabel)
                .Where(p => !(s.DropCoveredLabels && coveredIds.Contains(p.Id)))
                .OrderBy(p => coveredIds.Contains(p.Id) ? 1 : 0));
            parts.CoveredLabels.AddRange(coveredLabels);
            foreach (var p in parts.BlockPrims) parts.BlockCardIds[p.Id] = p.CardId;
            // F156.2/F161: текст подписи, перекрытой блоком, — в Params/@T11Text блока
            // (блок с карточкой — только по явному разрешению: тег карточки = UPPER(Info)+T11Text)
            if (s.IncludeLabels)
                foreach (var covered in coveredLabels)
                {
                    bool hasCard = covered.BlockId > 0 &&
                                   parts.BlockCardIds.TryGetValue(covered.BlockId, out long card) && card > 0;
                    var action = CoveredLabelAction(s, hasCard);
                    if (!parts.CoveredActions.ContainsKey(covered.BlockId))
                        parts.CoveredActions[covered.BlockId] = action;
                    output.CoveredLabelCount++;
                    if (action == ScadaPouCoveredLabelAction.Dropped) output.CoveredDroppedCount++;
                    if (action != ScadaPouCoveredLabelAction.InBlock) continue;
                    string text = (covered.Text ?? "").Trim();
                    if (covered.BlockId == 0 || text.Length == 0) continue;
                    output.CoveredTextCount++;
                    parts.BlockExtras[covered.BlockId] =
                        parts.BlockExtras.TryGetValue(covered.BlockId, out string? run) && run.Length > 0
                            ? run + ";" + text
                            : text;
                }
            var box = InstanceBox(template);
            parts.MinX = box.MinX;
            parts.MinY = box.MinY;
            parts.MaxX = box.MaxX;
            parts.MaxY = box.MaxY;
            return parts;
        }


        /// <summary>F165: смещения сегментов POU — курсор по фактическим габаритам каждого
        /// шаблона (в объединённом POU они разные). Раскладка «Горизонтально» — в ряд,
        /// «Вертикально» — друг под другом, «Сетка» — по столбцам максимальной ширины/высоты.
        /// Для одинаковых шаблонов смещения совпадают с <see cref="InstanceOffset"/> (F155).</summary>
        private static void LayoutInstances(List<ScadaPouInstance> instances, ScadaPouGenSettings s)
        {
            if (instances == null || instances.Count == 0) return;
            if (instances.Count == 1)
            {
                instances[0].Dx = 0;
                instances[0].Dy = 0;
                return;
            }
            int gapX = Math.Max(0, s.InstanceGapX);
            int gapY = Math.Max(0, s.InstanceGapY);
            string layout = ScadaInstanceLayout.Normalize(s.InstanceLayout);
            int anchorX = instances[0].Parts.MinX;
            int anchorY = instances[0].Parts.MinY;
            int cols = Math.Max(1, s.InstanceColumns);
            int colW = instances.Max(i => i.Parts.BoxW);
            int rowH = instances.Max(i => i.Parts.BoxH);
            int cursorX = 0, cursorY = 0;
            for (int i = 0; i < instances.Count; i++)
            {
                var parts = instances[i].Parts;
                int targetX, targetY;
                switch (layout)
                {
                    case ScadaInstanceLayout.Horizontal:
                        targetX = cursorX + anchorX;
                        targetY = anchorY;
                        cursorX += parts.BoxW + gapX;
                        break;
                    case ScadaInstanceLayout.Grid:
                        targetX = (i % cols) * (colW + gapX) + anchorX;
                        targetY = (i / cols) * (rowH + gapY) + anchorY;
                        break;
                    default:
                        targetX = anchorX;
                        targetY = cursorY + anchorY;
                        cursorY += parts.BoxH + gapY;
                        break;
                }
                instances[i].Dx = targetX - parts.MinX;
                instances[i].Dy = targetY - parts.MinY;
            }
        }

        /// <summary>F165: страница POU по ФАКТИЧЕСКИМ габаритам сегментов (шаблоны разные) —
        /// размеры из настроек (0 — из шаблона); при «Страница под раскладку» растёт до
        /// <see cref="LayoutNeedInstances"/>, иначе — предупреждение о выходе за страницу.</summary>
        private static (int Width, int Height) PageSizeOfInstances(IReadOnlyList<ScadaPouInstance> instances,
            ScadaLibraryTemplate template, ScadaPouGenSettings s, ScadaPouBuildOutput output, string pouName)
        {
            int width = s.PouWidth > 0 ? s.PouWidth : template.Width;
            int height = s.PouHeight > 0 ? s.PouHeight : template.Height;
            if (width <= 0) width = 2000;
            if (height <= 0) height = 2000;
            if (instances.Count <= 1) return (width, height);
            var need = LayoutNeedInstances(instances);
            if (!s.AutoGrowPage)
            {
                if (need.Width > width || need.Height > height)
                    output.Warnings.Add($"{pouName}: экземпляров {instances.Count} на странице {width}×{height} " +
                                        $"не хватает (нужно {need.Width}×{need.Height}) — включите «Страница под раскладку»");
                return (width, height);
            }
            return (Math.Max(width, need.Width), Math.Max(height, need.Height));
        }

        /// <summary>F165: потребность страницы по фактическим сегментам POU — правый/нижний край
        /// с учётом смещений каждого шаблона.</summary>
        private static (int Width, int Height) LayoutNeedInstances(IReadOnlyList<ScadaPouInstance> instances)
        {
            int right = 0, bottom = 0;
            foreach (var inst in instances)
            {
                right = Math.Max(right, inst.Parts.MaxX + inst.Dx);
                bottom = Math.Max(bottom, inst.Parts.MaxY + inst.Dy);
            }
            return (Math.Max(1, right), Math.Max(1, bottom));
        }

        /// <summary>F155: минимальный размер страницы под раскладку N экземпляров.</summary>
        public static (int Width, int Height) LayoutNeed(int count, ScadaLibraryTemplate template,

            ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            var box = InstanceBox(template);
            int boxW = Math.Max(1, box.MaxX - box.MinX);
            int boxH = Math.Max(1, box.MaxY - box.MinY);
            int gapX = Math.Max(0, s.InstanceGapX);
            int gapY = Math.Max(0, s.InstanceGapY);
            int n = Math.Max(1, count);
            int cols = 1, rows = n;
            switch (ScadaInstanceLayout.Normalize(s.InstanceLayout))
            {
                case ScadaInstanceLayout.Horizontal:
                    cols = n;
                    rows = 1;
                    break;
                case ScadaInstanceLayout.Grid:
                    cols = Math.Min(Math.Max(1, s.InstanceColumns), n);
                    rows = (n + cols - 1) / cols;
                    break;
            }
            return (box.MaxX + (cols - 1) * (boxW + gapX), box.MaxY + (rows - 1) * (boxH + gapY));
        }

        /// <summary>F155: страница POU — размеры из настроек (0 — из шаблона); при нескольких
        /// экземплярах и включённом «Страница под раскладку» — не меньше <see cref="LayoutNeed"/>.</summary>
        public static (int Width, int Height) PageSize(int count, ScadaLibraryTemplate template,
            ScadaPouGenSettings? settings = null)
        {
            var s = settings ?? new ScadaPouGenSettings();
            int width = s.PouWidth > 0 ? s.PouWidth : template.Width;
            int height = s.PouHeight > 0 ? s.PouHeight : template.Height;
            if (width <= 0) width = 2000;
            if (height <= 0) height = 2000;
            if (count <= 1 || !s.AutoGrowPage) return (width, height);
            var need = LayoutNeed(count, template, s);
            return (Math.Max(width, need.Width), Math.Max(height, need.Height));
        }

        /// <summary>F155: имя POU из шаблона имени; пустой шаблон — правило F154 (марка, а при
        /// нескольких марках — марки через «+»). F165: у объединённого POU по умолчанию имя —
        /// ключ объединения (значение общего признака, например «1120-PZIA-22104»), а не список
        /// марок; шаблон имени может использовать токены {Ключ}/{Классификатор}.
        /// Имя уникально в файле: дубль получает «_2», «_3».</summary>
        private static string RenderPouName(ScadaLibraryTemplate template, IReadOnlyList<ScadaPouEntry> entries,
            List<ScadaPouInstance> instances, int index, int fileSeq, ScadaPouGenSettings s,
            ScadaPouBuildOutput output, HashSet<string> usedNames, ScadaPouFileGroup? group = null)
        {
            var markas = instances.Select(i => i.Marka).Where(m => m.Length > 0).ToList();
            string mergeKey = group != null && group.IsMerged ? (entries[0].MergeKey ?? "").Trim() : "";
            string classifier = group != null && group.IsMerged
                ? group.Classifier
                : (entries[0].Classifier ?? "");
            string fallback = mergeKey.Length > 0
                ? mergeKey
                : markas.Count > 0
                    ? markas[0]
                    : (template.Name.Length > 0 ? template.Name : "tpl_" + template.Id);
            string name;
            string tpl = (s.PouNameTemplate ?? "").Trim();
            bool plainMarka = tpl.Length == 0 ||
                              (string.Equals(tpl, ScadaPouNameRules.MarkaToken, StringComparison.OrdinalIgnoreCase) &&
                               markas.Count == 1);
            if (plainMarka)
            {
                name = mergeKey.Length > 0
                    ? mergeKey
                    : markas.Count > 1 ? string.Join("+", markas) : fallback;
            }
            else
            {
                var warnings = new List<string>();
                name = ScadaPouNameRules.Render(tpl, new ScadaPouNameContext
                {
                    Template = template.Name,
                    OwnerTypeName = template.OwnerTypeName,
                    Controller = (entries[0].Controller ?? "").Trim(),
                    Markas = markas,
                    MergeKey = mergeKey,
                    Classifier = classifier,
                    PouNumber = index + 1,
                    FileNumber = fileSeq
                }, warnings);
                foreach (string w in warnings) output.Warnings.Add($"{fallback}: {w}");
                name = (name ?? "").Trim();
                if (name.Length == 0) name = fallback;
            }

            if (usedNames != null && name.Length > 0)
            {
                string baseName = name;
                int n = 2;
                while (!usedNames.Add(name) && n < 1000)
                {
                    name = baseName + "_" + n.ToString(CultureInfo.InvariantCulture);
                    n++;
                }
                if (!string.Equals(name, baseName, StringComparison.Ordinal))
                    output.Warnings.Add($"{baseName}: имя POU уже занято в файле — POU назван «{name}»");
            }
            return name;
        }

        /// <summary>F155: экземпляр шаблона внутри POU — марка, имя строки и карта ID карточек.</summary>
        private sealed class ScadaPouInstance
        {
            public ScadaPouEntry Entry { get; set; } = new();
            public string Marka { get; set; } = "";
            public string RowName { get; set; } = "";
            public Dictionary<long, long> CardIds { get; set; } = new();

            /// <summary>F165: части POU своего шаблона (в объединённом POU шаблоны разные).</summary>
            public PouParts Parts { get; set; } = null!;

            /// <summary>F165: смещение сегмента по X/Y (курсор раскладки по габаритам).</summary>
            public int Dx { get; set; }
            public int Dy { get; set; }
        }


        // ================== помощники ==================

        private static bool IsLabel(ScadaSchemePrimitive p) => (p.GroBjType ?? "").Trim() == "1";

        /// <summary>F159: объект FBD-слоя POU — канал (31), константа (34), операция/функция/вызов ФБ
        /// (35/36/37). Рамки (2), линии (7) и прочая графика объектами логики не являются и
        /// переносятся в <c>GrObj</c> как <c>OnePrim</c> (как в выгрузке SCADA, F159).</summary>
        private static bool IsFbdBlock(ScadaSchemePrimitive p)
        {
            string code = (p.GroBjType ?? "").Trim();
            return p.IsFunctional || code == "31" || code == "34";
        }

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
