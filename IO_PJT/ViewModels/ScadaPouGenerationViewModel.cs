using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>F142/F144: окно «Генерация технологических объектов на POU» — открывает библиотеку
    /// типов SCADA (<c>.xml</c>) и перечень технологических объектов (<c>.xls</c> 97-2003 или
    /// <c>.xlsx</c>, лист <c>TEHOBJ</c> либо любой лист с шапкой F12 — F148)
    /// и показывает СТРУКТУРУ схемы: типы → шаблоны (TEMPLATES) → примитивы (CONTENTS/grprim),
    /// связи с концами FP/LP/PL, состав типа (ISA) и каналы. Схема открывается в окне предпросмотра
    /// POU (F128/F136) — тот же рендерер, что у шаблонов из БД.
    /// F144: режимы «Технологические объекты» (шаблон строки — поле «Шаблон», <c>{var}</c> → Марка,
    /// генерация POU с раскладкой файлов по контроллерам и шаблонам) и «IO_LIST» (привязки объектов
    /// шаблона и TYPNO → шаблон библиотеки; генерация XML из IO_LIST — следующий шаг).</summary>
    public sealed class ScadaPouGenerationViewModel : ViewModelBase
    {
        private readonly ScadaLibraryService _library = new();
        private readonly ScadaTechObjectReader _reader = new();
        private readonly AppServices? _services;
        private readonly ScadaPouObjectService? _pouObjects;

        public ScadaPouGenerationViewModel(AppServices? services = null)
        {
            _services = services;
            _pouObjects = services != null ? new ScadaPouObjectService(services.DbPath) : null;
            OpenLibraryCommand = new RelayCommand(OpenLibrary);
            OpenTechObjectsCommand = new RelayCommand(OpenTechObjects);
            ShowSchemeCommand = new RelayCommand(ShowScheme, () => SelectedTemplate != null);
            ShowSchemeForRowCommand = new RelayCommand(ShowSchemeForRow, () => SelectedTechObject != null);
            ClearLibraryCommand = new RelayCommand(ClearLibrary, () => Catalog != null);
            FillObjectsCommand = new RelayCommand(() => ReloadObjects(), () => SelectedTemplate != null);
            FillAllObjectsCommand = new RelayCommand(() => ReloadObjects(allCatalog: true), () => Catalog != null);
            SaveObjectsCommand = new RelayCommand(SaveObjects, () => SelectedTemplate != null && _pouObjects != null);
            ResetObjectsCommand = new RelayCommand(() => ReloadObjects(), () => SelectedTemplate != null);
            ShowPouPreviewCommand = new RelayCommand(ShowPouPreview,
                () => Catalog != null && (SelectedTemplate != null || SelectedTechObject != null));
            GenerateXmlCommand = new RelayCommand(GenerateXmlFiles,
                () => Catalog != null && TechObjectRows.Count > 0 && !IsIoListMode);
            // F163: тот же POU, но в формате копирования схемы SCADA — .txt для ручной вставки
            GenerateClipboardCommand = new RelayCommand(GenerateClipboardFiles,
                () => Catalog != null && TechObjectRows.Count > 0 && !IsIoListMode);
            FillTypnoCommand = new RelayCommand(FillTypnoFromTypnoTable, () => _services != null);
            SaveTypnoCommand = new RelayCommand(SaveTypnoMap, () => _pouObjects != null);
            SavePouSettingsCommand = new RelayCommand(SavePouSettings, () => _pouObjects != null);
            TakeColorStylesCommand = new RelayCommand(TakeColorStylesFromLibrary);
            // F157: параметры POU по шаблонам (общие + переопределения, таблица шаблонов)
            RefreshTemplateSettingsCommand = new RelayCommand(RefreshTemplateSettings);
            SaveTemplateSettingsCommand = new RelayCommand(SaveTemplateSettings, () => _pouObjects != null);
            ResetTemplateSettingsCommand = new RelayCommand(ResetTemplateSettings,
                () => TemplateSettings.Count > 0);
            CopyTemplateSettingsCommand = new RelayCommand(CopyTemplateSettingsToMarked,
                () => SelectedTemplateSetting != null && TemplateSettings.Count > 1);
            MarkAllTemplateSettingsCommand = new RelayCommand(MarkAllTemplateSettings,
                () => TemplateSettings.Count > 0);
            ClearTemplateFieldCommand = new RelayCommand<string>(ClearTemplateField,
                _ => SelectedTemplateSetting != null);
            // F165: правила объединения разных шаблонов одного классификатора на одном POU
            AddMergeRuleCommand = new RelayCommand(AddMergeRule);
            RemoveMergeRuleCommand = new RelayCommand(RemoveMergeRule, () => SelectedMergeRule != null);
            FillMergeRulesCommand = new RelayCommand(FillMergeRulesFromRows, () => TechObjectRows.Count > 0);
            if (_pouObjects != null)
            {
                LoadTypnoMap();
                LoadPouSettings();
            }
            RefreshTemplateSettings();
            UpdateColorStylesStatus();
        }

        /// <summary>Открыть схему в окне предпросмотра POU: (заголовок, XML, «что показано», предупреждения).</summary>
        public Action<string, string, string?, IEnumerable<string>?>? ShowPreview { get; set; }

        public RelayCommand OpenLibraryCommand { get; }
        public RelayCommand OpenTechObjectsCommand { get; }
        public RelayCommand ShowSchemeCommand { get; }
        public RelayCommand ShowSchemeForRowCommand { get; }
        public RelayCommand ClearLibraryCommand { get; }

        // F144: режим, объекты шаблона, привязки TYPNO, генерация
        public RelayCommand FillObjectsCommand { get; }
        public RelayCommand FillAllObjectsCommand { get; }
        public RelayCommand SaveObjectsCommand { get; }
        public RelayCommand ResetObjectsCommand { get; }
        public RelayCommand ShowPouPreviewCommand { get; }
        public RelayCommand GenerateXmlCommand { get; }

        /// <summary>F163: коды для ручной вставки в POU — .txt на каждый POU в формате копирования
        /// схемы SCADA (<c>AGRAPH&gt;&gt;</c> + <c>BufScada</c>), папка выбирается диалогом.</summary>
        public RelayCommand GenerateClipboardCommand { get; }
        public RelayCommand FillTypnoCommand { get; }
        public RelayCommand SaveTypnoCommand { get; }

        /// <summary>F154: сохранить параметры POU (SCADA_TEHOBJ_SETTINGS, ключи «Pou.*»).</summary>
        public RelayCommand SavePouSettingsCommand { get; }

        /// <summary>F156: заполнить «Цветовые стили» палитрой открытой библиотеки (COLORSTYLES).</summary>
        public RelayCommand TakeColorStylesCommand { get; }

        /// <summary>F157: перечитать параметры по шаблонам (библиотека + база).</summary>
        public RelayCommand RefreshTemplateSettingsCommand { get; }

        /// <summary>F157: сохранить параметры по шаблонам (SCADA_POU_TEMPLATE_SETTINGS).</summary>
        public RelayCommand SaveTemplateSettingsCommand { get; }

        /// <summary>F157: сбросить отмеченные шаблоны к общим настройкам.</summary>
        public RelayCommand ResetTemplateSettingsCommand { get; }

        /// <summary>F157: скопировать настройки выбранного шаблона в отмеченные.</summary>
        public RelayCommand CopyTemplateSettingsCommand { get; }

        /// <summary>F157: отметить/снять все шаблоны (массовые операции).</summary>
        public RelayCommand MarkAllTemplateSettingsCommand { get; }

        /// <summary>F157: очистить одно поле строки (кнопка «↺» — наследовать общее значение).</summary>
        public RelayCommand<string> ClearTemplateFieldCommand { get; }

        /// <summary>F165: добавить правило объединения (классификатор + признак + раскладка).</summary>
        public RelayCommand AddMergeRuleCommand { get; }

        /// <summary>F165: удалить выбранное правило объединения.</summary>
        public RelayCommand RemoveMergeRuleCommand { get; }

        /// <summary>F165: собрать правила по классификаторам открытого перечня тех.объектов.</summary>
        public RelayCommand FillMergeRulesCommand { get; }


        private ScadaLibraryCatalog? _catalog;

        /// <summary>Разобранная библиотека (null — файл не открыт).</summary>
        public ScadaLibraryCatalog? Catalog
        {
            get => _catalog;
            private set
            {
                if (!Set(ref _catalog, value, nameof(Catalog))) return;
                LibrarySummary = value == null ? "" : value.Summary;
                LibraryWarnings = value == null ? "" : string.Join("\n", value.Warnings.Select(w => "• " + w));
                Groups.Clear();
                if (value != null)
                    foreach (var g in value.Groups) Groups.Add(g);
                UpdateColorStylesStatus();
                // F157: список шаблонов для параметров POU — из открытой библиотеки
                RefreshTemplateSettings();
            }
        }

        /// <summary>Группы типов для дерева (группа → типы).</summary>
        public ObservableCollection<ScadaLibraryGroup> Groups { get; } = new();

        private string _libraryPath = "";
        public string LibraryPath { get => _libraryPath; private set => Set(ref _libraryPath, value, nameof(LibraryPath)); }

        private string _librarySummary = "";
        public string LibrarySummary { get => _librarySummary; private set => Set(ref _librarySummary, value, nameof(LibrarySummary)); }

        private string _libraryWarnings = "";
        public string LibraryWarnings { get => _libraryWarnings; private set => Set(ref _libraryWarnings, value, nameof(LibraryWarnings)); }

        private string _libraryHash = "";
        public string LibraryHash { get => _libraryHash; private set => Set(ref _libraryHash, value, nameof(LibraryHash)); }
        private ScadaLibraryType? _selectedType;

        /// <summary>Выбранный в дереве тип: заполняет шаблоны, состав (ISA), каналы.</summary>
        public ScadaLibraryType? SelectedType
        {
            get => _selectedType;
            set
            {
                if (!Set(ref _selectedType, value, nameof(SelectedType))) return;
                Templates.Clear();
                IsaObjects.Clear();
                Channels.Clear();
                if (value != null)
                {
                    foreach (var t in value.Templates) Templates.Add(t);
                    foreach (var i in value.IsaObjects) IsaObjects.Add(i);
                    foreach (var c in value.Channels) Channels.Add(c);
                }
                TypeDetails = value == null
                    ? ""
                    : $"тип {value.Name} (ID {value.Id}) — {value.Disc}; шаблон по умолчанию: " +
                      (value.HasDefaultTemplate ? value.DefPouId.ToString() : "нет (DEFPOUID = " + value.DefPouId + ")") +
                      $"; {value.CountsText}; каналов: {value.Channels.Count}, ISA: {value.IsaObjects.Count}, " +
                      $"мнемосимволов: {value.HmiMnemoCount}, окон: {value.HmiWindowCount}";
                SelectedTemplate = Templates.FirstOrDefault();
            }
        }

        public ObservableCollection<ScadaLibraryTemplate> Templates { get; } = new();
        public ObservableCollection<ScadaLibraryIsa> IsaObjects { get; } = new();
        public ObservableCollection<ScadaLibraryChannel> Channels { get; } = new();

        private string _typeDetails = "";
        public string TypeDetails { get => _typeDetails; private set => Set(ref _typeDetails, value, nameof(TypeDetails)); }

        private ScadaLibraryTemplate? _selectedTemplate;

        /// <summary>Выбранный шаблон: заполняет примитивы и связи.</summary>
        public ScadaLibraryTemplate? SelectedTemplate
        {
            get => _selectedTemplate;
            set
            {
                if (!Set(ref _selectedTemplate, value, nameof(SelectedTemplate))) return;
                Primitives.Clear();
                Edges.Clear();
                if (value != null)
                {
                    foreach (var p in value.Primitives) Primitives.Add(p);
                    foreach (var e in value.Edges) Edges.Add(e);
                }
                TemplateDetails = value == null
                    ? ""
                    : $"шаблон {value.Id} «{(value.Name.Length > 0 ? value.Name : "без имени")}»" +
                      (value.IsDefault ? " (по умолчанию)" : "") +
                      $"; {value.CountsText}; страниц: {value.PageIds.Count()}; " +
                      $"каналов состава задействовано: {value.UsedIsaIds.Count()}";
                ReloadObjects();
            }
        }

        public ObservableCollection<ScadaSchemePrimitive> Primitives { get; } = new();
        public ObservableCollection<ScadaSchemeEdge> Edges { get; } = new();

        private string _templateDetails = "";
        public string TemplateDetails { get => _templateDetails; private set => Set(ref _templateDetails, value, nameof(TemplateDetails)); }
        // ================== технологические объекты (TEHOBJ) ==================

        /// <summary>Результат чтения файла тех.объектов (предупреждения/ошибка чтения).</summary>
        public ScadaTechObjectFile? TechObjectsFile { get; private set; }

        public ObservableCollection<ScadaTechObjectRow> TechObjectRows { get; } = new();

        private string _techObjectsPath = "";
        public string TechObjectsPath { get => _techObjectsPath; private set => Set(ref _techObjectsPath, value, nameof(TechObjectsPath)); }

        private string _techObjectsSummary = "";
        public string TechObjectsSummary { get => _techObjectsSummary; private set => Set(ref _techObjectsSummary, value, nameof(TechObjectsSummary)); }

        private ScadaTechObjectRow? _selectedTechObject;
        public ScadaTechObjectRow? SelectedTechObject
        {
            get => _selectedTechObject;
            set
            {
                if (!Set(ref _selectedTechObject, value, nameof(SelectedTechObject))) return;
                UpdateObjectMarka();
            }
        }

        // ================== F144: режим и объекты шаблона ==================

        /// <summary>Варианты режима: «Технологические объекты» / «IO_LIST».</summary>
        public IReadOnlyList<string> Modes => ScadaPouMode.All;

        /// <summary>Варианты источника значения объекта шаблона.</summary>
        public IReadOnlyList<string> ObjectSources => ScadaPouObjectSource.All;

        private string _mode = ScadaPouMode.TechObjects;

        /// <summary>Режим работы окна (F144).</summary>
        public string Mode
        {
            get => _mode;
            set
            {
                if (!Set(ref _mode, value, nameof(Mode))) return;
                Raise(nameof(IsIoListMode));
                Raise(nameof(IsTechObjectsMode));
                Raise(nameof(ModeHint));
                UpdateObjectMarka();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>Режим «IO_LIST» — привязки объектов и TYPNO (генерация XML — следующий шаг).</summary>
        public bool IsIoListMode => Mode == ScadaPouMode.IoList;

        /// <summary>Режим «Технологические объекты» — генерация POU по перечню TEHOBJ.</summary>
        public bool IsTechObjectsMode => !IsIoListMode;

        /// <summary>Пояснение к режиму (показывается в шапке окна).</summary>
        public string ModeHint => IsIoListMode
            ? "IO_LIST: логика генерируется на основании данных IO_LIST — нужны привязки объектов шаблона " +
              "и привязка TYPNO к шаблону библиотеки. Генерация XML из IO_LIST — следующий шаг (F145)."
            : "Технологические объекты: строка перечня TEHOBJ → POU; шаблон берётся из поля «Шаблон», " +
              "{var} заменяется Маркой; привязки объектов не требуются, файлы делятся по контроллерам и шаблонам.";

        /// <summary>Объекты выбранного шаблона (или всей библиотеки) — каналы, константы, вызовы, подписи.</summary>
        public ObservableCollection<ScadaPouObject> PouObjects { get; } = new();

        private string _objectsScope = "";

        /// <summary>Что показано в гриде объектов.</summary>
        public string ObjectsScope { get => _objectsScope; private set => Set(ref _objectsScope, value, nameof(ObjectsScope)); }

        private string _objectsSummary = "";

        /// <summary>Сводка по объектам: всего / с {var} / каналов / привязок.</summary>
        public string ObjectsSummary { get => _objectsSummary; private set => Set(ref _objectsSummary, value, nameof(ObjectsSummary)); }

        private bool _autoPrefixChannels = true;

        /// <summary>Авто-префикс марки для каналов без токена (<c>.IN0</c> → <c>МАРКА.IN0</c>).</summary>
        public bool AutoPrefixChannels
        {
            get => _autoPrefixChannels;
            set
            {
                if (!Set(ref _autoPrefixChannels, value, nameof(AutoPrefixChannels))) return;
                foreach (var o in PouObjects) o.AutoPrefixChannels = value;
            }
        }

        private bool _includeLabels = true;

        /// <summary>Включать подписи схемы (GROBJTYPE 1) в генерируемый POU.</summary>
        public bool IncludeLabels
        {
            get => _includeLabels;
            set => Set(ref _includeLabels, value, nameof(IncludeLabels));
        }

        // ================== F154: параметры полного POU SCADA ==================

        private string _pouVersion = "29";
        /// <summary>Версия формата проекта SCADA (Common/@VER).</summary>
        public string PouVersion { get => _pouVersion; set => Set(ref _pouVersion, value ?? "", nameof(PouVersion)); }

        private string _pouProject = @"C:\_ScadaV\DB\Sinopec\SCADABD.GDB";
        /// <summary>Путь проекта SCADA (Common/@Project).</summary>
        public string PouProject { get => _pouProject; set => Set(ref _pouProject, value ?? "", nameof(PouProject)); }

        private string _pouControllerType = "TENIX-CPU850";
        /// <summary>Тип контроллера (Common/@ControllerTypeName).</summary>
        public string PouControllerType
        {
            get => _pouControllerType;
            set => Set(ref _pouControllerType, value ?? "", nameof(PouControllerType));
        }

        private string _pouControllerId = "227897";
        /// <summary>ID контроллера (Common/@ControllerID).</summary>
        public string PouControllerId
        {
            get => _pouControllerId;
            set => Set(ref _pouControllerId, value ?? "", nameof(PouControllerId));
        }

        private string _pouResourceId = "657";
        /// <summary>ID ресурса (Common/@ResuorceID).</summary>
        public string PouResourceId
        {
            get => _pouResourceId;
            set => Set(ref _pouResourceId, value ?? "", nameof(PouResourceId));
        }

        private string _pouBasePouId = "20000";
        /// <summary>Первый ID POU (OnePOU/@ID).</summary>
        public string PouBasePouId
        {
            get => _pouBasePouId;
            set => Set(ref _pouBasePouId, value ?? "", nameof(PouBasePouId));
        }

        private string _pouBasePouNum = "1";
        /// <summary>Первый номер POU (OnePOU/@POUNum).</summary>
        public string PouBasePouNum
        {
            get => _pouBasePouNum;
            set => Set(ref _pouBasePouNum, value ?? "", nameof(PouBasePouNum));
        }

        private string _pouBaseT11Id = "20000000";
        /// <summary>Первый ID блоков/связей/подписей (T11ID).</summary>
        public string PouBaseT11Id
        {
            get => _pouBaseT11Id;
            set => Set(ref _pouBaseT11Id, value ?? "", nameof(PouBaseT11Id));
        }

        private string _pouBaseCardId = "900000";
        /// <summary>Первый ID карточек (ISACARDSINFO/@ID = cardId блоков).</summary>
        public string PouBaseCardId
        {
            get => _pouBaseCardId;
            set => Set(ref _pouBaseCardId, value ?? "", nameof(PouBaseCardId));
        }

        private string _pouIdStride = "1000";
        /// <summary>Шаг ID между POU одного файла.</summary>
        public string PouIdStride
        {
            get => _pouIdStride;
            set => Set(ref _pouIdStride, value ?? "", nameof(PouIdStride));
        }

        private string _pouWidth = "2000";
        /// <summary>Ширина страницы POU (0 — из шаблона).</summary>
        public string PouWidth { get => _pouWidth; set => Set(ref _pouWidth, value ?? "", nameof(PouWidth)); }

        private string _pouHeight = "2000";
        /// <summary>Высота страницы POU (0 — из шаблона).</summary>
        public string PouHeight { get => _pouHeight; set => Set(ref _pouHeight, value ?? "", nameof(PouHeight)); }

        private string _pouDisc = "";
        /// <summary>Окончание OnePOU/@Disc (в выгрузке SCADA пусто).</summary>
        public string PouDisc { get => _pouDisc; set => Set(ref _pouDisc, value ?? "", nameof(PouDisc)); }

        private bool _dropUserGroupRoot = true;
        /// <summary>Отбрасывать корень «[ВСЕ]» в классификаторе карточек.</summary>
        public bool DropUserGroupRoot
        {
            get => _dropUserGroupRoot;
            set => Set(ref _dropUserGroupRoot, value, nameof(DropUserGroupRoot));
        }

        private bool _linkNegative;
        /// <summary>Значение Link/@Negative для новых связей.</summary>
        public bool LinkNegative
        {
            get => _linkNegative;
            set => Set(ref _linkNegative, value, nameof(LinkNegative));
        }

        private bool _linkUserEdit;
        /// <summary>Значение Link/@UserEdit для новых связей.</summary>
        public bool LinkUserEdit
        {
            get => _linkUserEdit;
            set => Set(ref _linkUserEdit, value, nameof(LinkUserEdit));
        }

        private string _pouBuiltinNames = ScadaPouFileBuilder.DefaultBuiltinNames;
        /// <summary>Имена встроенных блоков по IsaObjId («-33=OR;-12=AND;…»).</summary>
        public string PouBuiltinNames
        {
            get => _pouBuiltinNames;
            set => Set(ref _pouBuiltinNames, value ?? "", nameof(PouBuiltinNames));
        }

        private string _pouColorStyles = "";
        /// <summary>F156: записи палитры COLORSTYLES (&lt;rec …/&gt;). Пусто — палитра берётся из
        /// открытой библиотеки; заполненное поле имеет приоритет.</summary>
        public string PouColorStyles
        {
            get => _pouColorStyles;
            set => Set(ref _pouColorStyles, value ?? "", nameof(PouColorStyles));
        }

        private bool _pouCoveredLabelsInBlock;

        /// <summary>F156.2: текст подписи, лежащей внутри блока, дополнительно писать в блок
        /// (<c>Params/@T11Text</c>) — блоки рисуются поверх графики, координаты не меняются.</summary>
        public bool PouCoveredLabelsInBlock
        {
            get => _pouCoveredLabelsInBlock;
            set => Set(ref _pouCoveredLabelsInBlock, value, nameof(PouCoveredLabelsInBlock));
        }

        private bool _pouCoveredLabelsInCardBlocks;

        /// <summary>F161: разрешить перенос текста перекрытой подписи в блок с карточкой.
        /// По умолчанию выключено: в SCADA тег карточки = UPPER(card.Info) + T11Text (F109),
        /// поэтому такой перенос меняет имя тега — включать только после проверки импорта.</summary>
        public bool PouCoveredLabelsInCardBlocks
        {
            get => _pouCoveredLabelsInCardBlocks;
            set => Set(ref _pouCoveredLabelsInCardBlocks, value, nameof(PouCoveredLabelsInCardBlocks));
        }

        private bool _pouDropCoveredLabels;

        /// <summary>F161: не выводить в POU подписи, целиком перекрытые блоком (они не видны:
        /// слой FBD выше графики) — файл не загромождается невидимыми объектами.</summary>
        public bool PouDropCoveredLabels
        {
            get => _pouDropCoveredLabels;
            set => Set(ref _pouDropCoveredLabels, value, nameof(PouDropCoveredLabels));
        }

        private string _pouColorStylesStatus = "";

        /// <summary>F156: состояние палитры — сколько записей в настройке и в библиотеке, что
        /// дополнено по умолчанию и каких ID стилей не хватает (иначе SCADA красит красным).</summary>
        public string PouColorStylesStatus
        {
            get => _pouColorStylesStatus;
            private set => Set(ref _pouColorStylesStatus, value, nameof(PouColorStylesStatus));
        }

        private string _pouSettingsStatus = "";

        /// <summary>F154: статус чтения/сохранения параметров POU.</summary>
        public string PouSettingsStatus
        {
            get => _pouSettingsStatus;
            private set => Set(ref _pouSettingsStatus, value, nameof(PouSettingsStatus));
        }

        private string _pouPerFileText = "0";

        /// <summary>POU в одном файле (0 — без ограничения: все POU пары контроллер×шаблон).</summary>
        public string PouPerFileText
        {
            get => _pouPerFileText;
            set => Set(ref _pouPerFileText, value ?? "", nameof(PouPerFileText));
        }

        // ================== F155: несколько марок в одном POU ==================

        private string _pouInstancesPerPou = "1";

        /// <summary>Сколько РАЗНЫХ марок (строк) одного шаблона объединять в один POU
        /// (1 — прежнее поведение: строка = POU).</summary>
        public string PouInstancesPerPou
        {
            get => _pouInstancesPerPou;
            set
            {
                if (!Set(ref _pouInstancesPerPou, value ?? "", nameof(PouInstancesPerPou))) return;
                // F157: общее N — «общие» в таблице шаблонов и прогноз POU
                RebuildTemplateSettingsCounters();
                RefreshTemplateNames();
            }
        }

        private string _pouNameTemplate = "";

        /// <summary>Шаблон имени POU (токены {Марка}/{Марки}/{Шаблон}/…); пусто — как в F154:
        /// марка, а при нескольких марках — марки через «+».</summary>
        public string PouNameTemplate
        {
            get => _pouNameTemplate;
            set
            {
                if (!Set(ref _pouNameTemplate, value ?? "", nameof(PouNameTemplate))) return;
                // F157: у шаблонов без своего имени пример имени берётся из общего шаблона
                RefreshTemplateNames();
            }
        }

        private string _pouInstanceLayout = ScadaInstanceLayout.Vertical;

        /// <summary>Раскладка экземпляров внутри POU: «Вертикально» / «Горизонтально» / «Сетка».</summary>
        public string PouInstanceLayout
        {
            get => _pouInstanceLayout;
            set => Set(ref _pouInstanceLayout, ScadaInstanceLayout.Normalize(value), nameof(PouInstanceLayout));
        }

        /// <summary>Варианты раскладки для выпадающего списка.</summary>
        public string[] PouInstanceLayouts => ScadaInstanceLayout.All;

        /// <summary>Подсказка токенов шаблона имени POU.</summary>
        public string PouNameTokensHint => ScadaPouNameRules.TokensHint;

        private string _pouInstanceColumns = "2";

        /// <summary>Столбцов в раскладке «Сетка».</summary>
        public string PouInstanceColumns
        {
            get => _pouInstanceColumns;
            set => Set(ref _pouInstanceColumns, value ?? "", nameof(PouInstanceColumns));
        }

        private string _pouInstanceGapX = "100";

        /// <summary>Зазор между экземплярами по X.</summary>
        public string PouInstanceGapX
        {
            get => _pouInstanceGapX;
            set => Set(ref _pouInstanceGapX, value ?? "", nameof(PouInstanceGapX));
        }

        private string _pouInstanceGapY = "100";

        /// <summary>Зазор между экземплярами по Y.</summary>
        public string PouInstanceGapY
        {
            get => _pouInstanceGapY;
            set => Set(ref _pouInstanceGapY, value ?? "", nameof(PouInstanceGapY));
        }

        private bool _pouAutoGrowPage = true;

        /// <summary>Считать страницу POU под раскладку нескольких марок.</summary>
        public bool PouAutoGrowPage
        {
            get => _pouAutoGrowPage;
            set => Set(ref _pouAutoGrowPage, value, nameof(PouAutoGrowPage));
        }

        private string _generationReport = "";

        /// <summary>Отчёт последней генерации (строки, файлы, пропуски, предупреждения).</summary>
        public string GenerationReport
        {
            get => _generationReport;
            private set => Set(ref _generationReport, value, nameof(GenerationReport));
        }

        // ================== F144: TYPNO → шаблон библиотеки ==================

        /// <summary>Привязки TYPNO к шаблонам библиотеки (таблица SCADA_POU_TYPNO_MAP).</summary>
        public ObservableCollection<ScadaPouTypnoBinding> TypnoBindings { get; } = new();

        private string _typnoSummary = "";

        /// <summary>Сводка привязок TYPNO (в том числе проблемы: TYPNO без шаблона / шаблон не найден).</summary>
        public string TypnoSummary { get => _typnoSummary; private set => Set(ref _typnoSummary, value, nameof(TypnoSummary)); }

        // ================== статус ==================

        private string _statusText = "Откройте библиотеку типов SCADA (.xml) и/или перечень технологических объектов (.xls/.xlsx, лист TEHOBJ или лист с шапкой F12)";
        public string StatusText { get => _statusText; private set => Set(ref _statusText, value, nameof(StatusText)); }

        // ================== F144: объекты шаблона, предпросмотр и генерация ==================

        /// <summary>Пересобрать грид объектов: выбранный шаблон (или вся библиотека) + сохранённые
        /// привязки (scope pouobj) из базы.</summary>
        private void ReloadObjects(bool allCatalog = false)
        {
            PouObjects.Clear();
            if (allCatalog && _catalog != null)
            {
                var all = ScadaPouObjectService.CollectAll(_catalog, includeLabels: true);
                var savedAll = _pouObjects?.LoadAllBindings()
                               ?? new Dictionary<string, List<ScadaPouObject>>();
                foreach (var group in all.GroupBy(o => o.TemplateKey, StringComparer.OrdinalIgnoreCase))
                    if (savedAll.TryGetValue(group.Key, out var saved))
                        ScadaPouObjectService.ApplyBindings(group.ToList(), saved);
                foreach (var o in all) PouObjects.Add(o);
                ObjectsScope = $"вся библиотека: шаблонов {_catalog.Templates.Count}";
            }
            else if (SelectedTemplate != null)
            {
                var list = ScadaPouObjectService.Collect(SelectedTemplate, includeLabels: true);
                string key = ScadaPouObjectRules.TemplateKey(SelectedTemplate.OwnerTypeName, SelectedTemplate.Id);
                var saved = _pouObjects?.LoadBindings(key) ?? new List<ScadaPouObject>();
                ScadaPouObjectService.ApplyBindings(list, saved);
                foreach (var o in list) PouObjects.Add(o);
                ObjectsScope = $"шаблон {SelectedTemplate.Id} «{SelectedTemplate.Name}» типа " +
                               $"{SelectedTemplate.OwnerTypeName}" +
                               (saved.Count > 0 ? $"; привязок из БД: {saved.Count}" : "");
            }
            else
            {
                ObjectsScope = "шаблон не выбран — выберите тип и шаблон в дереве слева";
            }

            foreach (var o in PouObjects) o.AutoPrefixChannels = AutoPrefixChannels;
            UpdateObjectMarka();
            ObjectsSummary = PouObjects.Count == 0
                ? "объектов нет"
                : ScadaPouObjectService.SummaryOf(PouObjects);
        }

        /// <summary>Марка выбранной строки тех.объектов — для предпросмотра имён объектов.</summary>
        private void UpdateObjectMarka()
        {
            string marka = (SelectedTechObject?.Marka ?? "").Trim();
            foreach (var o in PouObjects) o.Marka = marka;
        }

        private ScadaPouGenSettings CurrentSettings() => new()
        {
            AutoPrefixChannels = AutoPrefixChannels,
            IncludeLabels = IncludeLabels,
            PouPerFile = ParsePouPerFile(),
            // F154: полный POU SCADA — шапка, базы ID, страница, карточки, связи, оформление
            FileVersion = (PouVersion ?? "").Trim(),
            Project = (PouProject ?? "").Trim(),
            ControllerTypeName = (PouControllerType ?? "").Trim(),
            ControllerId = (PouControllerId ?? "").Trim(),
            ResourceId = (PouResourceId ?? "").Trim(),
            BasePouId = ParseLongText(PouBasePouId, 20000),
            BasePouNum = (int)ParseLongText(PouBasePouNum, 1),
            BaseT11Id = ParseLongText(PouBaseT11Id, 20000000),
            BaseCardId = ParseLongText(PouBaseCardId, 900000),
            IdStride = ParseLongText(PouIdStride, 1000),
            PouWidth = (int)ParseLongText(PouWidth, 2000),
            PouHeight = (int)ParseLongText(PouHeight, 2000),
            // F155: несколько марок одного шаблона в одном POU, имя POU и раскладка экземпляров
            InstancesPerPou = (int)Math.Max(1, Math.Min(64, ParseLongText(PouInstancesPerPou, 1))),
            PouNameTemplate = (PouNameTemplate ?? "").Trim(),
            InstanceLayout = ScadaInstanceLayout.Normalize(PouInstanceLayout),
            InstanceColumns = (int)Math.Max(1, ParseLongText(PouInstanceColumns, 2)),
            InstanceGapX = (int)Math.Max(0, ParseLongText(PouInstanceGapX, 100)),
            InstanceGapY = (int)Math.Max(0, ParseLongText(PouInstanceGapY, 100)),
            AutoGrowPage = PouAutoGrowPage,
            PouDisc = (PouDisc ?? "").Trim(),
            DropUserGroupRoot = DropUserGroupRoot,
            LinkNegative = LinkNegative,
            LinkUserEdit = LinkUserEdit,
            BuiltinNames = (PouBuiltinNames ?? "").Trim(),
            ColorStyles = PouColorStyles ?? "",
            // F156.2: текст перекрытых подписей — в блок (Params/@T11Text), координаты не меняются
            // F161: в блок с карточкой — только по явному разрешению (тег карточки = UPPER(Info)+T11Text)
            CoveredLabelsInBlock = PouCoveredLabelsInBlock,
            CoveredLabelsInCardBlocks = PouCoveredLabelsInCardBlocks,
            DropCoveredLabels = PouDropCoveredLabels,
            // F165: правила объединения разных шаблонов одного классификатора (строка на правило)
            MergeRules = ScadaPouMergeRule.SerializeAll(MergeRules)
        };

        private static long ParseLongText(string? text, long fallback) =>
            long.TryParse((text ?? "").Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long value) ? value : fallback;

        /// <summary>F154: параметры POU из базы (ключи «Pou.*» таблицы SCADA_TEHOBJ_SETTINGS).</summary>
        private void LoadPouSettings()
        {
            if (_pouObjects == null) return;
            try
            {
                var s = _pouObjects.LoadGenSettings();
                PouVersion = s.FileVersion;
                PouProject = s.Project;
                PouControllerType = s.ControllerTypeName;
                PouControllerId = s.ControllerId;
                PouResourceId = s.ResourceId;
                PouBasePouId = s.BasePouId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouBasePouNum = s.BasePouNum.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouBaseT11Id = s.BaseT11Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouBaseCardId = s.BaseCardId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouIdStride = s.IdStride.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouWidth = s.PouWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouHeight = s.PouHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouDisc = s.PouDisc;
                DropUserGroupRoot = s.DropUserGroupRoot;
                IncludeLabels = s.IncludeLabels;
                LinkNegative = s.LinkNegative;
                LinkUserEdit = s.LinkUserEdit;
                PouBuiltinNames = s.BuiltinNames;
                PouColorStyles = s.ColorStyles;
                PouCoveredLabelsInBlock = s.CoveredLabelsInBlock;
                PouCoveredLabelsInCardBlocks = s.CoveredLabelsInCardBlocks;
                PouDropCoveredLabels = s.DropCoveredLabels;
                PouPerFileText = s.PouPerFile > 0 ? s.PouPerFile.ToString() : "0";
                // F155: несколько марок в одном POU, имя POU и раскладка экземпляров
                PouInstancesPerPou = Math.Max(1, s.InstancesPerPou).ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouNameTemplate = s.PouNameTemplate ?? "";
                PouInstanceLayout = ScadaInstanceLayout.Normalize(s.InstanceLayout);
                PouInstanceColumns = Math.Max(1, s.InstanceColumns).ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouInstanceGapX = Math.Max(0, s.InstanceGapX).ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouInstanceGapY = Math.Max(0, s.InstanceGapY).ToString(System.Globalization.CultureInfo.InvariantCulture);
                PouAutoGrowPage = s.AutoGrowPage;
                // F165: правила объединения разных шаблонов одного классификатора на одном POU
                LoadMergeRules(s.MergeRules);
                PouSettingsStatus = "параметры POU прочитаны из базы";
            }
            catch (Exception ex)
            {
                PouSettingsStatus = "параметры POU не прочитаны: " + ex.Message;
            }
        }

        /// <summary>F154: сохранить параметры POU в базу.</summary>
        private void SavePouSettings()
        {
            if (_pouObjects == null)
            {
                PouSettingsStatus = "база данных не открыта — параметры POU сохранять некуда";
                return;
            }
            try
            {
                var settings = CurrentSettings();
                _pouObjects.SaveGenSettings(settings);
                PouSettingsStatus = $"параметры POU сохранены ({ScadaPouObjectService.GenSettingKeys.Length} ключей " +
                                    $"{ScadaPouObjectService.GenSettingPrefix}* в SCADA_TEHOBJ_SETTINGS; " +
                                    $"правил объединения: {MergeRules.Count})";
                StatusText = PouSettingsStatus;
            }
            catch (Exception ex)
            {
                PouSettingsStatus = "параметры POU не сохранены: " + ex.Message;
            }
        }

        private int ParsePouPerFile() =>
            int.TryParse((PouPerFileText ?? "").Trim(), out int n) && n > 0 ? n : 0;

        // ================== F157: параметры POU по шаблонам ==================

        private readonly List<ScadaPouTemplateSettings> _allTemplateSettings = new();

        /// <summary>F157: строки таблицы «Параметры по шаблонам» (с учётом фильтра «только из
        /// перечня» и поиска); одна строка на шаблон библиотеки, ключ «Тип|ID».</summary>
        public ObservableCollection<ScadaPouTemplateSettings> TemplateSettings { get; } = new();

        private ScadaPouTemplateSettings? _selectedTemplateSetting;

        /// <summary>F157: выбранный шаблон — его настройки показываются в форме справа.</summary>
        public ScadaPouTemplateSettings? SelectedTemplateSetting
        {
            get => _selectedTemplateSetting;
            set
            {
                if (!Set(ref _selectedTemplateSetting, value, nameof(SelectedTemplateSetting))) return;
                Raise(nameof(TemplateSettingHint));
            }
        }

        /// <summary>F157: подсказка к выбранной строке — что переопределено, прогноз POU и пример имени.</summary>
        public string TemplateSettingHint => SelectedTemplateSetting == null
            ? "выберите шаблон в списке слева — справа его параметры POU"
            : SelectedTemplateSetting.OverrideSummary +
              "; марок в перечне: " + SelectedTemplateSetting.MarkaCount +
              "; POU: " + SelectedTemplateSetting.PouCountText +
              " (с общими: " + SelectedTemplateSetting.GlobalPouCountText + ")" +
              (SelectedTemplateSetting.NamePreview.Length > 0
                  ? "; имя POU: " + SelectedTemplateSetting.NamePreview
                  : "");

        private bool _templateSettingsOnlyUsed;

        /// <summary>F157: показывать только шаблоны из перечня (и строки со своими настройками).</summary>
        public bool TemplateSettingsOnlyUsed
        {
            get => _templateSettingsOnlyUsed;
            set
            {
                if (!Set(ref _templateSettingsOnlyUsed, value, nameof(TemplateSettingsOnlyUsed))) return;
                ApplyTemplateSettingsFilter();
            }
        }

        private string _templateSettingsSearch = "";

        /// <summary>F157: поиск по ключу, имени шаблона или типу.</summary>
        public string TemplateSettingsSearch
        {
            get => _templateSettingsSearch;
            set
            {
                if (!Set(ref _templateSettingsSearch, value ?? "", nameof(TemplateSettingsSearch))) return;
                ApplyTemplateSettingsFilter();
            }
        }

        private string _templateSettingsStatus = "";

        /// <summary>F157: статус чтения/сохранения параметров по шаблонам.</summary>
        public string TemplateSettingsStatus
        {
            get => _templateSettingsStatus;
            private set => Set(ref _templateSettingsStatus, value, nameof(TemplateSettingsStatus));
        }

        private string _templateSettingsSummary = "";

        /// <summary>F157: сводка — шаблонов, со своими настройками, марок → POU, проблемы значений.</summary>
        public string TemplateSettingsSummary
        {
            get => _templateSettingsSummary;
            private set => Set(ref _templateSettingsSummary, value, nameof(TemplateSettingsSummary));
        }

        /// <summary>F157: переопределения для генерации/предпросмотра — только строки с настройками.</summary>
        private IReadOnlyDictionary<string, ScadaPouTemplateSettings> TemplateOverrides() =>
            ScadaPouObjectService.ByTemplateKey(_allTemplateSettings.Where(r => r.IsOverridden));

        // ================== F165: объединение разных шаблонов одного классификатора ==================

        /// <summary>F165: правила объединения строк одного классификатора (например SAI1000-01R)
        /// на одном POU — по правилу на классификатор; хранятся в настройке <c>Pou.MergeRules</c>.</summary>
        public ObservableCollection<ScadaPouMergeRule> MergeRules { get; } = new();

        private ScadaPouMergeRule? _selectedMergeRule;

        /// <summary>F165: выбранное правило (подсказка показывает, что под него попадает).</summary>
        public ScadaPouMergeRule? SelectedMergeRule
        {
            get => _selectedMergeRule;
            set
            {
                if (!Set(ref _selectedMergeRule, value, nameof(SelectedMergeRule))) return;
                Raise(nameof(MergeRuleHint));
            }
        }

        /// <summary>F165: признаки объединения для выпадающего списка (код + название).</summary>
        public IReadOnlyList<ScadaPouMergeKeyFieldOption> MergeKeyFieldOptions => ScadaPouMergeKeyFields.Options;

        /// <summary>F165: варианты раскладки объединённого POU.</summary>
        public string[] MergeLayouts => ScadaInstanceLayout.All;

        private string _mergeRulesStatus = "";

        /// <summary>F165: статус операций с правилами (добавлено/удалено/собрано из перечня).</summary>
        public string MergeRulesStatus
        {
            get => _mergeRulesStatus;
            private set => Set(ref _mergeRulesStatus, value, nameof(MergeRulesStatus));
        }

        private string _mergeRulesSummary = "";

        /// <summary>F165: сводка вкладки — правил/включено, строк → POU, проблемы значений.</summary>
        public string MergeRulesSummary
        {
            get => _mergeRulesSummary;
            private set => Set(ref _mergeRulesSummary, value, nameof(MergeRulesSummary));
        }

        /// <summary>F165: подсказка к выбранному правилу — прогноз и порядок.</summary>
        public string MergeRuleHint => SelectedMergeRule == null
            ? "выберите правило в списке — подсказка покажет строки перечня, попадающие под него"
            : SelectedMergeRule.Display + "; " + SelectedMergeRule.PreviewText +
              "; " + SelectedMergeRule.OrderHint +
              "; объектов в POU: " + (SelectedMergeRule.CapPerPou == 0
                  ? "все"
                  : SelectedMergeRule.CapPerPou.ToString(System.Globalization.CultureInfo.InvariantCulture));


        /// <summary>F165: добавить пустое правило (классификатор задаёт пользователь).</summary>
        private void AddMergeRule()
        {
            var rule = new ScadaPouMergeRule();
            rule.PropertyChanged += OnMergeRuleChanged;
            MergeRules.Add(rule);
            SelectedMergeRule = rule;
            RefreshMergeRulesCounters();
            MergeRulesStatus = "правило добавлено — задайте классификатор (например SAI1000-01R) " +
                               "и включите «Объединять»";
        }

        /// <summary>F165: удалить выбранное правило.</summary>
        private void RemoveMergeRule()
        {
            if (SelectedMergeRule == null) return;
            var rule = SelectedMergeRule;
            rule.PropertyChanged -= OnMergeRuleChanged;
            MergeRules.Remove(rule);
            SelectedMergeRule = MergeRules.FirstOrDefault();
            RefreshMergeRulesCounters();
            MergeRulesStatus = "правило удалено";
        }

        /// <summary>F165: собрать правила по классификаторам открытого перечня TEHOBJ (последний
        /// сегмент USERGROUP, например SAI1000-01R); новые правила выключены — включает пользователь.</summary>
        private void FillMergeRulesFromRows()
        {
            var known = new HashSet<string>(MergeRules.Select(r => r.Classifier),
                StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (string classifier in TechObjectRows
                         .Select(r => ScadaPouMergeRule.ClassifierOf(r.UserGroup))
                         .Where(c => c.Length > 0)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                if (!known.Add(classifier)) continue;
                var rule = new ScadaPouMergeRule { Classifier = classifier };
                rule.PropertyChanged += OnMergeRuleChanged;
                MergeRules.Add(rule);
                added++;
            }
            SelectedMergeRule ??= MergeRules.FirstOrDefault();
            RefreshMergeRulesCounters();
            MergeRulesStatus = added == 0
                ? "новых классификаторов в перечне нет — все уже есть в правилах"
                : $"добавлено правил: {added} (по умолчанию выключены — отметьте «Объединять»)";
        }

        /// <summary>F165: правка правила — пересчитать счётчики строк/ключей (классификатор,
        /// признак, включение) или только сводку (раскладка, порядок, объектов в POU).</summary>
        private void OnMergeRuleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ScadaPouMergeRule.Classifier) ||
                e.PropertyName == nameof(ScadaPouMergeRule.KeyField) ||
                e.PropertyName == nameof(ScadaPouMergeRule.Enabled))
                RefreshMergeRulesCounters();
            else
                UpdateMergeRulesSummary();
        }

        /// <summary>F165: по каждому правилу — сколько строк перечня подходит и сколько разных
        /// значений признака (столько POU получится при включении).</summary>
        private void RefreshMergeRulesCounters()
        {
            foreach (var rule in MergeRules)
            {
                var rows = TechObjectRows.Where(r => rule.Matches(r.UserGroup)).ToList();
                rule.RowCount = rows.Count;
                rule.KeyCount = rows
                    .Select(r => rule.KeyOf(r))
                    .Where(k => k.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();
            }
            UpdateMergeRulesSummary();
            Raise(nameof(MergeRuleHint));
        }

        /// <summary>F165: сводка вкладки — правил/включено, строк → POU, проблемы значений.</summary>
        private void UpdateMergeRulesSummary()
        {
            var active = MergeRules.Where(r => r.IsActive).ToList();
            int rows = active.Sum(r => r.RowCount);
            int pou = active.Sum(r => r.KeyCount);
            var problems = MergeRules.SelectMany(r => r.Validate()).ToList();
            MergeRulesSummary = MergeRules.Count == 0
                ? "правил нет — POU собираются как раньше (строка = POU либо марок шаблона на POU)"
                : $"правил: {MergeRules.Count} (включено: {active.Count}); строк: {rows} → POU: {pou}" +
                  (pou > 0 && rows > pou ? $" (было бы {rows})" : "") +
                  (problems.Count == 0
                      ? "; проблем нет"
                      : $"; проблем: {problems.Count} — " + string.Join("; ", problems.Take(5)));
        }

        /// <summary>F165: прочитать правила объединения из настроек (строка на правило).</summary>
        private void LoadMergeRules(string? text)
        {
            var warnings = new List<string>();
            var rules = ScadaPouMergeRule.ParseList(text, warnings);
            foreach (var rule in MergeRules) rule.PropertyChanged -= OnMergeRuleChanged;
            MergeRules.Clear();
            foreach (var rule in rules)
            {
                rule.PropertyChanged += OnMergeRuleChanged;
                MergeRules.Add(rule);
            }
            SelectedMergeRule = MergeRules.FirstOrDefault();
            RefreshMergeRulesCounters();
            if (warnings.Count > 0)
                MergeRulesStatus = string.Join("; ", warnings.Take(3));
        }

        private void RefreshTemplateSettings()
        {
            var saved = new List<ScadaPouTemplateSettings>();
            if (_pouObjects == null)
            {
                TemplateSettingsStatus = "база данных не открыта — параметры по шаблонам только в памяти";
            }
            else
            {
                try
                {
                    saved = _pouObjects.LoadTemplateSettings();
                    TemplateSettingsStatus = saved.Count > 0
                        ? $"параметры по шаблонам прочитаны: строк {saved.Count} " +
                          $"(таблица {IO_PJT.Data.Schema.ScadaPouTemplateSettingsTable})"
                        : "сохранённых параметров по шаблонам нет — все шаблоны используют общие настройки";
                }
                catch (Exception ex)
                {
                    TemplateSettingsStatus = "параметры по шаблонам не прочитаны: " + ex.Message;
                }
            }

            var byKey = ScadaPouObjectService.ByTemplateKey(saved);
            var rows = new List<ScadaPouTemplateSettings>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_catalog != null)
                foreach (var t in _catalog.Templates)
                {
                    string key = ScadaPouObjectRules.TemplateKey(t.OwnerTypeName, t.Id);
                    if (!keys.Add(key)) continue;
                    byKey.TryGetValue(key, out var over);
                    rows.Add(NewTemplateSettingsRow(t.OwnerTypeName, t.Name, t.Id, key, over));
                }
            // сохранённые строки шаблонов, которых нет в открытой библиотеке (другая библиотека
            // или перенумерованный шаблон) — показываем как есть, чтобы настройку можно было снять
            foreach (var over in saved)
                if (keys.Add(over.TemplateKey))
                    rows.Add(NewTemplateSettingsRow(over.OwnerTypeName, over.TemplateName,
                        over.TemplateId, over.TemplateKey, over));

            foreach (var row in _allTemplateSettings) row.PropertyChanged -= OnTemplateSettingChanged;
            _allTemplateSettings.Clear();
            _allTemplateSettings.AddRange(rows
                .OrderBy(r => r.OwnerTypeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.TemplateName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.TemplateId));
            foreach (var row in _allTemplateSettings) row.PropertyChanged += OnTemplateSettingChanged;
            RebuildTemplateSettingsCounters();
            RefreshTemplateNames();
            ApplyTemplateSettingsFilter();
        }

        /// <summary>F157: показать строки по фильтру «только из перечня» и поиску, восстановить выбор.</summary>
        private void ApplyTemplateSettingsFilter()
        {
            var previous = SelectedTemplateSetting;
            TemplateSettings.Clear();
            string search = (TemplateSettingsSearch ?? "").Trim();
            foreach (var row in _allTemplateSettings)
            {
                if (TemplateSettingsOnlyUsed && row.MarkaCount == 0 && !row.IsOverridden) continue;
                if (search.Length > 0 &&
                    row.TemplateKey.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (row.TemplateName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (row.OwnerTypeName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                TemplateSettings.Add(row);
            }
            var keep = previous == null
                ? null
                : TemplateSettings.FirstOrDefault(r => ReferenceEquals(r, previous));
            SelectedTemplateSetting = keep ?? TemplateSettings.FirstOrDefault();
            UpdateTemplateSettingsSummary();
        }

        /// <summary>F157: строка таблицы шаблонов (имя/тип/ID из библиотеки + переопределения из базы).</summary>
        private static ScadaPouTemplateSettings NewTemplateSettingsRow(string ownerTypeName,
            string templateName, long templateId, string templateKey, ScadaPouTemplateSettings? over)
        {
            var row = new ScadaPouTemplateSettings
            {
                TemplateKey = templateKey ?? "",
                TemplateName = templateName ?? "",
                OwnerTypeName = ownerTypeName ?? "",
                TemplateIdText = templateId > 0
                    ? templateId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : ""
            };
            if (over != null) CopyTemplateTexts(over, row);
            return row;
        }

        /// <summary>F157: перенос переопределений (тексты 1:1 с колонками) из одной строки в другую.</summary>
        private static void CopyTemplateTexts(ScadaPouTemplateSettings from, ScadaPouTemplateSettings to)
        {
            to.InstancesPerPouText = from.InstancesPerPouText;
            to.PouNameTemplateText = from.PouNameTemplateText;
            to.InstanceLayoutText = from.InstanceLayoutText;
            to.InstanceColumnsText = from.InstanceColumnsText;
            to.InstanceGapXText = from.InstanceGapXText;
            to.InstanceGapYText = from.InstanceGapYText;
            to.AutoGrowPageText = from.AutoGrowPageText;
            to.PouWidthText = from.PouWidthText;
            to.PouHeightText = from.PouHeightText;
            to.PouPerFileText = from.PouPerFileText;
            to.IncludeLabelsText = from.IncludeLabelsText;
            to.CoveredLabelsInBlockText = from.CoveredLabelsInBlockText;
            to.CoveredLabelsInCardBlocksText = from.CoveredLabelsInCardBlocksText;
            to.DropCoveredLabelsText = from.DropCoveredLabelsText;
            to.BasePouIdText = from.BasePouIdText;
            to.BasePouNumText = from.BasePouNumText;
            to.BaseT11IdText = from.BaseT11IdText;
            to.BaseCardIdText = from.BaseCardIdText;
            to.IdStrideText = from.IdStrideText;
        }

        /// <summary>F157: сброс строки к общим настройкам (все переопределения — пустые).</summary>
        private static void ClearTemplateTexts(ScadaPouTemplateSettings row) =>
            CopyTemplateTexts(new ScadaPouTemplateSettings(), row);

        /// <summary>F157: посчитать по перечню TEHOBJ «марок шаблона» и первую марку (пример
        /// имени POU), записать общее «марок на POU» в каждую строку.</summary>
        private void RebuildTemplateSettingsCounters(IEnumerable<ScadaPouTemplateSettings>? rows = null)
        {
            int globalN = (int)Math.Max(1, Math.Min(64, ParseLongText(PouInstancesPerPou, 1)));
            var counts = new Dictionary<string, (int Count, string First)>(StringComparer.OrdinalIgnoreCase);
            if (_catalog != null)
                foreach (var row in TechObjectRows)
                {
                    string marka = (row.Marka ?? "").Trim();
                    if (marka.Length == 0) continue;
                    var lookup = ScadaPouObjectService.ResolveTemplate(_catalog, row.Template, row.ObjType);
                    if (lookup.Template == null) continue;
                    string key = ScadaPouObjectRules.TemplateKey(lookup.Template.OwnerTypeName,
                        lookup.Template.Id);
                    counts.TryGetValue(key, out var counter);
                    counts[key] = (counter.Count + 1,
                        string.IsNullOrEmpty(counter.First) ? marka : counter.First);
                }
            foreach (var row in rows ?? _allTemplateSettings)
            {
                row.GlobalInstancesPerPou = globalN;
                counts.TryGetValue(row.TemplateKey, out var c);
                row.MarkaCount = c.Count;
                row.MarkaExample = string.IsNullOrEmpty(c.First) ? row.TemplateName : c.First;
            }
        }

        /// <summary>F157: пересчитать пример имени POU у всех строк (после правки общего
        /// шаблона имени, копирования настроек, сброса).</summary>
        private void RefreshTemplateNames()
        {
            foreach (var row in _allTemplateSettings) row.NamePreview = RenderTemplateName(row);
            UpdateTemplateSettingsSummary();
        }

        /// <summary>F157: пример имени POU по первой марке шаблона — своё имя шаблона, иначе
        /// общее (токены F155); неизвестный токен виден в примере («⚠»).</summary>
        private string RenderTemplateName(ScadaPouTemplateSettings row)
        {
            string template = row.PouNameTemplateText.Length > 0
                ? row.PouNameTemplateText
                : (PouNameTemplate ?? "").Trim();
            string marka = row.MarkaExample.Length > 0 ? row.MarkaExample : row.TemplateName;
            var warnings = new List<string>();
            string name = ScadaPouNameRules.Render(template, new ScadaPouNameContext
            {
                Template = row.TemplateName,
                OwnerTypeName = row.OwnerTypeName,
                Markas = marka.Length > 0 ? new[] { marka } : Array.Empty<string>(),
                PouNumber = 1,
                FileNumber = 1
            }, warnings);
            if (name.Length == 0) name = marka;
            return warnings.Count > 0 ? name + "  ⚠ " + warnings[0] : name;
        }

        /// <summary>F157: сводка вкладки — сколько шаблонов, со своими настройками, прогноз POU
        /// (и сколько было бы с общими), проблемы значений.</summary>
        private void UpdateTemplateSettingsSummary()
        {
            var rows = _allTemplateSettings;
            int used = rows.Count(r => r.MarkaCount > 0);
            int own = rows.Count(r => r.IsOverridden);
            int markas = rows.Sum(r => r.MarkaCount);
            int pou = rows.Sum(r => r.MarkaCount <= 0
                ? 0
                : (r.MarkaCount + r.EffectiveInstancesPerPou - 1) / r.EffectiveInstancesPerPou);
            int globalPou = rows.Sum(r => r.MarkaCount <= 0
                ? 0
                : (r.MarkaCount + r.GlobalInstancesPerPou - 1) / r.GlobalInstancesPerPou);
            var problems = rows.SelectMany(r => r.Validate()).ToList();
            TemplateSettingsSummary =
                $"шаблонов: {rows.Count} (в перечне: {used}); со своими настройками: {own}; " +
                $"марок: {markas} → POU: {pou}" +
                (pou != globalPou ? $" (с общими настройками: {globalPou})" : "") +
                (problems.Count == 0
                    ? "; проблем нет"
                    : $"; проблем: {problems.Count} — " + string.Join("; ", problems.Take(5)) +
                      (problems.Count > 5 ? $" … всего {problems.Count}" : ""));
            Raise(nameof(TemplateSettingHint));
        }

        /// <summary>F157: правка строки в форме — обновить пример имени и сводку (отметка
        /// «☑» сводку не меняет).</summary>
        private void OnTemplateSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ScadaPouTemplateSettings.IsSelected)) return;
            if (sender is ScadaPouTemplateSettings row) row.NamePreview = RenderTemplateName(row);
            UpdateTemplateSettingsSummary();
        }

        /// <summary>F157: сохранить параметры по шаблонам (полная замена таблицы; строки без
        /// переопределений не пишутся).</summary>
        private void SaveTemplateSettings()
        {
            if (_pouObjects == null)
            {
                TemplateSettingsStatus = "база данных не открыта — параметры по шаблонам сохранять некуда";
                return;
            }
            try
            {
                var problems = _allTemplateSettings.SelectMany(r => r.Validate()).ToList();
                int n = _pouObjects.SaveTemplateSettings(_allTemplateSettings);
                TemplateSettingsStatus = $"параметры по шаблонам сохранены: строк {n} " +
                                         $"(таблица {IO_PJT.Data.Schema.ScadaPouTemplateSettingsTable})" +
                                         (problems.Count > 0
                                             ? $"; замечаний: {problems.Count} — " +
                                               string.Join("; ", problems.Take(3))
                                             : "");
                StatusText = TemplateSettingsStatus;
                UpdateTemplateSettingsSummary();
                CommandManager.InvalidateRequerySuggested();
            }
            catch (Exception ex)
            {
                TemplateSettingsStatus = "параметры по шаблонам не сохранены: " + ex.Message;
            }
        }

        /// <summary>F157: сбросить отмеченные шаблоны к общим настройкам (строки удаляются из
        /// таблицы; без отметок — выбранная строка).</summary>
        private void ResetTemplateSettings()
        {
            var marked = _allTemplateSettings.Where(r => r.IsSelected).ToList();
            if (marked.Count == 0 && SelectedTemplateSetting != null) marked.Add(SelectedTemplateSetting);
            if (marked.Count == 0)
            {
                TemplateSettingsStatus = "отметьте шаблоны (колонка «☑») или выберите строку — " +
                                         "что сбрасывать к общим настройкам";
                return;
            }
            int removed = 0;
            try
            {
                if (_pouObjects != null)
                    removed = _pouObjects.DeleteTemplateSettings(marked.Select(r => r.TemplateKey));
            }
            catch (Exception ex)
            {
                TemplateSettingsStatus = "сброс к общим настройкам не выполнен: " + ex.Message;
                return;
            }
            foreach (var row in marked)
            {
                ClearTemplateTexts(row);
                row.IsSelected = false;
            }
            RefreshTemplateNames();
            ApplyTemplateSettingsFilter();
            TemplateSettingsStatus = $"сброшено к общим настройкам шаблонов: {marked.Count}" +
                                     (removed > 0 ? $"; удалено строк из базы: {removed}" : "");
            StatusText = TemplateSettingsStatus;
        }

        /// <summary>F157: скопировать настройки выбранного шаблона в отмеченные (☑) — один
        /// шаблон настраивается один раз, остальные получают те же значения.</summary>
        private void CopyTemplateSettingsToMarked()
        {
            var source = SelectedTemplateSetting;
            if (source == null) return;
            var targets = _allTemplateSettings
                .Where(r => r.IsSelected && !ReferenceEquals(r, source))
                .ToList();
            if (targets.Count == 0)
            {
                TemplateSettingsStatus = "отметьте строки (колонка «☑»), куда скопировать настройки " +
                                         "шаблона «" + source.TemplateName + "»";
                return;
            }
            foreach (var row in targets) CopyTemplateTexts(source, row);
            RefreshTemplateNames();
            UpdateTemplateSettingsSummary();
            TemplateSettingsStatus = $"настройки шаблона «{source.TemplateName}» скопированы в отмеченные: " +
                                     $"{targets.Count}; не забудьте «Сохранить всё»";
            StatusText = TemplateSettingsStatus;
        }

        /// <summary>F157: отметить все видимые строки (повторно — снять отметки).</summary>
        private void MarkAllTemplateSettings()
        {
            bool mark = TemplateSettings.Any(r => !r.IsSelected);
            foreach (var row in TemplateSettings) row.IsSelected = mark;
            TemplateSettingsStatus = mark ? "отмечены все видимые шаблоны" : "отметки сняты";
        }

        /// <summary>F157: очистить одно поле выбранной строки (кнопка «↺» — наследовать общее).</summary>
        private void ClearTemplateField(string? field)
        {
            var row = SelectedTemplateSetting;
            if (row == null) return;
            switch ((field ?? "").Trim())
            {
                case nameof(ScadaPouTemplateSettings.InstancesPerPouText):
                    row.InstancesPerPouText = ""; break;
                case nameof(ScadaPouTemplateSettings.PouNameTemplateText):
                    row.PouNameTemplateText = ""; break;
                case nameof(ScadaPouTemplateSettings.InstanceLayoutText):
                    row.InstanceLayoutText = ""; break;
                case nameof(ScadaPouTemplateSettings.InstanceColumnsText):
                    row.InstanceColumnsText = ""; break;
                case nameof(ScadaPouTemplateSettings.InstanceGapXText):
                    row.InstanceGapXText = ""; break;
                case nameof(ScadaPouTemplateSettings.InstanceGapYText):
                    row.InstanceGapYText = ""; break;
                case nameof(ScadaPouTemplateSettings.AutoGrowPageText):
                    row.AutoGrowPageText = ""; break;
                case nameof(ScadaPouTemplateSettings.PouWidthText):
                    row.PouWidthText = ""; break;
                case nameof(ScadaPouTemplateSettings.PouHeightText):
                    row.PouHeightText = ""; break;
                case nameof(ScadaPouTemplateSettings.PouPerFileText):
                    row.PouPerFileText = ""; break;
                case nameof(ScadaPouTemplateSettings.IncludeLabelsText):
                    row.IncludeLabelsText = ""; break;
                case nameof(ScadaPouTemplateSettings.CoveredLabelsInBlockText):
                    row.CoveredLabelsInBlockText = ""; break;
                case nameof(ScadaPouTemplateSettings.CoveredLabelsInCardBlocksText):
                    row.CoveredLabelsInCardBlocksText = ""; break;
                case nameof(ScadaPouTemplateSettings.DropCoveredLabelsText):
                    row.DropCoveredLabelsText = ""; break;
                case nameof(ScadaPouTemplateSettings.BasePouIdText):
                    row.BasePouIdText = ""; break;
                case nameof(ScadaPouTemplateSettings.BasePouNumText):
                    row.BasePouNumText = ""; break;
                case nameof(ScadaPouTemplateSettings.BaseT11IdText):
                    row.BaseT11IdText = ""; break;
                case nameof(ScadaPouTemplateSettings.BaseCardIdText):
                    row.BaseCardIdText = ""; break;
                case nameof(ScadaPouTemplateSettings.IdStrideText):
                    row.IdStrideText = ""; break;
            }
        }

        // ================== F156: цветовые стили (COLORSTYLES) ==================

        /// <summary>F156: взять палитру цветовых стилей из открытой библиотеки — без раздела
        /// <c>COLORSTYLES</c> ссылки <c>0x20000000|(ID−1)</c> не разрешаются и SCADA красит
        /// подписи красным. Записи поля сохраняются и имеют приоритет.</summary>
        private void TakeColorStylesFromLibrary()
        {
            if (_catalog == null)
            {
                PouSettingsStatus = "сначала откройте библиотеку типов SCADA — палитра цветовых стилей берётся из неё";
                StatusText = PouSettingsStatus;
                return;
            }
            if (_catalog.ColorStyleCount == 0)
            {
                PouSettingsStatus = "в открытом файле библиотеки нет раздела COLORSTYLES — " +
                                    "вставьте записи <rec ID=… Name=… Color=…/> из выгрузки POU вручную";
                StatusText = PouSettingsStatus;
                return;
            }
            var merged = ScadaPouFileBuilder.MergeColorStyles(PouColorStyles, _catalog.ColorStylesText);
            PouColorStyles = ScadaPouFileBuilder.FormatColorStyles(merged);
            UpdateColorStylesStatus();
            PouSettingsStatus = $"цветовые стили взяты из библиотеки: записей {merged.Count} " +
                                $"(в файле {_catalog.ColorStyleCount})";
            StatusText = PouSettingsStatus + "; " + PouColorStylesStatus;
        }

        /// <summary>F156: пересчитать строку состояния палитры (сколько записей, что дополнено,
        /// каких ID не хватает).</summary>
        private void UpdateColorStylesStatus()
        {
            try
            {
                PouColorStylesStatus = ScadaPouFileBuilder.ColorStylesStatus(PouColorStyles, _catalog,
                    ColorStyleTemplates());
            }
            catch (Exception ex)
            {
                PouColorStylesStatus = "состояние цветовых стилей не посчитано: " + ex.Message;
            }
        }

        /// <summary>F156: шаблоны, по которым идёт генерация или предпросмотр (для сверки ссылок
        /// на стили); ничего не выбрано — вся библиотека.</summary>
        private List<ScadaLibraryTemplate> ColorStyleTemplates()
        {
            var list = new List<ScadaLibraryTemplate>();
            if (SelectedTemplate != null) list.Add(SelectedTemplate);
            if (SelectedTechObject != null && _catalog != null)
            {
                var lookup = ScadaPouObjectService.ResolveTemplate(_catalog,
                    SelectedTechObject.Template, SelectedTechObject.ObjType);
                if (lookup.Template != null && !list.Contains(lookup.Template)) list.Add(lookup.Template);
            }
            if (list.Count == 0 && _catalog != null) list.AddRange(_catalog.Templates);
            return list;
        }

        /// <summary>Сохранить привязки объектов выбранного шаблона (scope pouobj).</summary>
        private void SaveObjects()
        {
            var template = SelectedTemplate;
            if (template == null)
            {
                StatusText = "выберите шаблон — привязки сохраняются по шаблону";
                return;
            }
            if (_pouObjects == null)
            {
                StatusText = "база данных не открыта — привязки сохранять некуда";
                return;
            }
            string key = ScadaPouObjectRules.TemplateKey(template.OwnerTypeName, template.Id);
            try
            {
                int n = _pouObjects.SaveBindings(key, PouObjects);
                int bound = PouObjects.Count(o => o.Source != ScadaPouObjectSource.Var);
                ObjectsScope = $"шаблон {template.Id} «{template.Name}» типа {template.OwnerTypeName}; " +
                               $"привязок из БД: {n}";
                StatusText = $"привязки объектов сохранены (scope {ScadaPouObjectService.ScopePou}, " +
                             $"ключ «{key}»): строк {n}, с источником не «{{var}}»: {bound}";
            }
            catch (Exception ex)
            {
                StatusText = "привязки не сохранены: " + ex.Message;
            }
        }

        /// <summary>F144: предпросмотр POU по выбранной строке тех.объектов (шаблон из поля
        /// «Шаблон», <c>{var}</c> → Марка) — в окне предпросмотра POU (F128/F136).</summary>
        private void ShowPouPreview()
        {
            if (_catalog == null)
            {
                StatusText = "сначала откройте библиотеку типов SCADA";
                return;
            }
            var row = SelectedTechObject;
            ScadaLibraryTemplate? template;
            string note = "";
            string marka = "";
            if (row != null)
            {
                marka = (row.Marka ?? "").Trim();
                var lookup = ScadaPouObjectService.ResolveTemplate(_catalog, row.Template, row.ObjType);
                template = lookup.Template;
                note = lookup.Ok ? lookup.Note : lookup.Error;
            }
            else
            {
                template = SelectedTemplate;
            }
            if (template == null)
            {
                StatusText = "шаблон не определён: " + (note.Length > 0 ? note : "выберите строку перечня или шаблон");
                return;
            }
            var settings = CurrentSettings();
            // F157: эффективные настройки шаблона — свои (из таблицы по шаблонам) или общие
            var overrides = TemplateOverrides();
            string templateKey = ScadaPouObjectRules.TemplateKey(template.OwnerTypeName, template.Id);
            var effective = ScadaPouObjectService.EffectiveSettings(settings,
                ScadaPouObjectService.TemplateSettingsOf(overrides, templateKey));
            var built = ScadaPouFileBuilder.BuildPou(_catalog, template, row, settings, overrides);
            string xml = built.Files.Count > 0 ? built.Files[0].Xml : "";
            if (xml.Length == 0)
            {
                StatusText = "POU не собран: " +
                             (built.Warnings.Count > 0 ? string.Join("; ", built.Warnings.Take(3))
                                                       : "шаблон пуст — POU построить нечем");
                return;
            }
            var warnings = new List<string>();
            warnings.AddRange(built.Warnings);
            if (row != null && marka.Length == 0)
                warnings.Add("Марка строки пустая — {var} не подставлен, имя POU взято из шаблона");
            if (note.Length > 0) warnings.Add(note);
            var objects = ScadaPouObjectService.Collect(template);
            var withVar = objects.Where(o => o.HasVarToken)
                .Select(o => $"{o.Var} → {ScadaPouObjectRules.Substitute(o.Var, marka)}")
                .ToList();
            if (withVar.Count > 0)
                warnings.Add("подстановка {var}: " + string.Join(", ", withVar.Take(10)) +
                             (withVar.Count > 10 ? $" … всего {withVar.Count}" : ""));
            string summary = $"Библиотечный шаблон {template.Id} «{template.Name}» типа {template.OwnerTypeName}; " +
                             $"строка: «{(row?.Kks ?? "")}»; Марка: «{marka}»; " +
                             $"{ScadaPouObjectService.SummaryOf(objects)}; " +
                             $"марки в POU: {effective.InstancesPerPou}" +
                             (effective.PouNameTemplate.Length > 0
                                 ? $", имя POU «{effective.PouNameTemplate}»"
                                 : "") +
                             $"; авто-префикс каналов: {(settings.AutoPrefixChannels ? "вкл" : "выкл")}";
            StatusText = marka.Length > 0
                ? $"POU по шаблону «{template.Name}» открыт в окне предпросмотра (Марка {marka})"
                : $"POU по шаблону «{template.Name}» открыт в окне предпросмотра";
            ShowPreview?.Invoke("POU по шаблону библиотеки — " +
                                (marka.Length > 0 ? marka : template.Name), xml, summary, warnings);
        }

        /// <summary>F144: генерация XML по перечню тех.объектов — файл на пару «контроллер ×
        /// шаблон библиотеки» (имена «Контроллер_Тип_Шаблон_N.xml»).</summary>
        private void GenerateXmlFiles()
        {
            if (IsIoListMode)
            {
                StatusText = "режим IO_LIST: генерация XML из IO_LIST — следующий шаг (F145); " +
                             "сейчас доступны привязки объектов и TYPNO → шаблон";
                return;
            }
            if (_catalog == null)
            {
                StatusText = "сначала откройте библиотеку типов SCADA";
                return;
            }
            if (TechObjectRows.Count == 0)
            {
                StatusText = "откройте перечень технологических объектов (.xls/.xlsx, лист TEHOBJ)";
                return;
            }
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "F144: папка для сгенерированных POU (по контроллерам и шаблонам)"
            };
            if (dlg.ShowDialog() != true)
            {
                StatusText = "выбор папки отменён — файлы не записаны";
                return;
            }
            try
            {
                var settings = CurrentSettings();
                // F157: параметры POU по шаблонам (марки в POU, имя, раскладка, страница, ID)
                var overrides = TemplateOverrides();
                var plan = ScadaPouObjectService.BuildPlan(_catalog, TechObjectRows, settings, overrides);
                foreach (var group in plan.Groups)
                {
                    var over = ScadaPouObjectService.TemplateSettingsOf(overrides, group.TemplateKey);
                    if (over == null) continue;
                    plan.Warnings.AddRange(over.Validate());
                }
                // F154: полный POU SCADA — шапка Common, блоки с карточками и IV, связи, подписи,
                // ISAOBJSINFO/ISACARDSINFO/COLORSTYLES
                var built = ScadaPouFileBuilder.Build(_catalog, plan, settings, overrides);
                var files = built.Files;
                string dir = dlg.FolderName;
                Directory.CreateDirectory(dir);
                foreach (var (fileName, xml) in files)
                    File.WriteAllText(Path.Combine(dir, fileName), xml, new System.Text.UTF8Encoding(true));

                // F143: проверка привязки карточек (в KLPath лежит символ 0x08 — для разбора XML убираем)
                var audit = ScadaCardAuditService.Audit(files.Select(f => (f.FileName, f.Xml.Replace("\b", ""))));
                var report = new List<string> { plan.Summary, built.Summary, $"папка: {dir}", audit.Summary };
                var warnings = plan.Warnings.Concat(built.Warnings).ToList();
                if (warnings.Count > 0)
                    report.Add("предупреждения: " + string.Join("; ", warnings.Take(10)) +
                               (warnings.Count > 10 ? $" … всего {warnings.Count}" : ""));
                if (audit.Errors.Count > 0)
                    report.Add("ошибки карточек: " + string.Join("; ", audit.Errors.Take(3)));
                GenerationReport = string.Join("; ", report);
                StatusText = files.Count > 0
                    ? $"записано файлов: {files.Count} ({built.Summary}; {audit.Summary})"
                    : $"файлы не сформированы: {built.Summary}";
            }
            catch (Exception ex)
            {
                StatusText = "сбой генерации POU: " + ex.Message;
            }
        }

        /// <summary>F163: коды для РУЧНОЙ вставки в POU — тот же план и та же сборка, что у XML, но
        /// каждый POU пишется отдельным <c>.txt</c> в формате копирования схемы SCADA
        /// (<c>AGRAPH&gt;&gt;</c> + <c>&lt;BufScada PageMode="4"&gt;</c>, только используемые
        /// карточки/объекты состава; F163.1: цвета объектов — литералами из палитры, раздел
        /// <c>COLORSTYLES</c> пуст, т.к. при вставке SCADA ищет стили по ID в палитре ПРОЕКТА).
        /// Импорт POU-файла порядок слоёв не передаёт (F161.1), а вставленный фрагмент можно
        /// двигать в редакторе — так подписи поднимаются над блоками FBD.</summary>
        private void GenerateClipboardFiles()
        {
            if (IsIoListMode)
            {
                StatusText = "режим IO_LIST: коды вставки собираются из перечня тех.объектов — " +
                             "переключите режим «Технологические объекты»";
                return;
            }
            if (_catalog == null)
            {
                StatusText = "сначала откройте библиотеку типов SCADA";
                return;
            }
            if (TechObjectRows.Count == 0)
            {
                StatusText = "откройте перечень технологических объектов (.xls/.xlsx, лист TEHOBJ)";
                return;
            }
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "F163: папка для кодов вставки в POU (по .txt на POU, формат копирования SCADA)"
            };
            if (dlg.ShowDialog() != true)
            {
                StatusText = "выбор папки отменён — коды вставки не записаны";
                return;
            }
            try
            {
                var settings = CurrentSettings();
                // F157: параметры POU по шаблонам — те же, что у генерации XML
                var overrides = TemplateOverrides();
                var plan = ScadaPouObjectService.BuildPlan(_catalog, TechObjectRows, settings, overrides);
                foreach (var group in plan.Groups)
                {
                    var over = ScadaPouObjectService.TemplateSettingsOf(overrides, group.TemplateKey);
                    if (over == null) continue;
                    plan.Warnings.AddRange(over.Validate());
                }
                // F163: сборка одна и та же — берём готовые коды вставки из результата
                var built = ScadaPouFileBuilder.Build(_catalog, plan, settings, overrides);
                string dir = dlg.FolderName;
                int written = ScadaPouFileBuilder.WriteClipboardFiles(dir, built.ClipboardPous);

                // F143: проверка привязки карточек по тем же POU (в KLPath лежит 0x08 — убираем)
                var audit = ScadaCardAuditService.Audit(
                    built.Files.Select(f => (f.FileName, f.Xml.Replace("\b", ""))));
                var report = new List<string>
                {
                    plan.Summary, built.Summary, $"папка: {dir}",
                    $"кодов вставки: {written} (по .txt на POU, оглавление " +
                    $"{ScadaPouFileBuilder.ClipboardIndexFileName})",
                    audit.Summary
                };
                var warnings = plan.Warnings.Concat(built.Warnings).ToList();
                if (warnings.Count > 0)
                    report.Add("предупреждения: " + string.Join("; ", warnings.Take(10)) +
                               (warnings.Count > 10 ? $" … всего {warnings.Count}" : ""));
                if (audit.Errors.Count > 0)
                    report.Add("ошибки карточек: " + string.Join("; ", audit.Errors.Take(3)));
                GenerationReport = string.Join("; ", report);
                StatusText = written > 0
                    ? $"записано кодов вставки: {written} .txt ({built.Summary}) — откройте .txt, " +
                      "Ctrl+A / Ctrl+C и вставьте в открытый POU (Ctrl+V); кириллица в .txt " +
                      "записана ANSI-совместимо (в Блокноте выглядит искажённой — так и должно быть)"
                    : $"коды вставки не сформированы: {built.Summary}";
            }
            catch (Exception ex)
            {
                StatusText = "сбой сборки кодов вставки: " + ex.Message;
            }
        }

        // ================== F144: TYPNO → шаблон библиотеки ==================

        /// <summary>Прочитать привязки TYPNO → шаблон из базы (SCADA_POU_TYPNO_MAP).</summary>
        private void LoadTypnoMap()
        {
            if (_pouObjects == null)
            {
                TypnoSummary = "база данных не открыта — привязки TYPNO недоступны";
                return;
            }
            try
            {
                TypnoBindings.Clear();
                foreach (var row in _pouObjects.LoadTypnoMap()) TypnoBindings.Add(row);
                UpdateTypnoSummary();
            }
            catch (Exception ex)
            {
                TypnoSummary = "привязки TYPNO не прочитаны: " + ex.Message;
            }
        }

        /// <summary>Сводка привязок TYPNO с проверкой «нет шаблона» / «шаблон не найден».</summary>
        private void UpdateTypnoSummary()
        {
            var problems = ScadaPouObjectService.ValidateTypnoMap(_catalog, TypnoBindings);
            TypnoSummary = $"привязок TYPNO: {TypnoBindings.Count}" +
                           (problems.Count == 0
                               ? (TypnoBindings.Count > 0 ? "; проблем нет" : "; заполните кнопкой «Заполнить из TYPNO»")
                               : $"; проблем: {problems.Count} — " + string.Join("; ", problems.Take(5)) +
                                 (problems.Count > 5 ? $" … всего {problems.Count}" : ""));
        }

        /// <summary>Добавить в привязки строки справочника TYPNO (шаблон библиотеки указывается
        /// вручную либо остаётся пустым — видно в сводке как проблема).</summary>
        private void FillTypnoFromTypnoTable()
        {
            if (_services == null)
            {
                StatusText = "база данных не открыта — справочник TYPNO недоступен";
                return;
            }
            try
            {
                var rows = _services.AlgoTemplates.LoadTypno();
                int added = 0;
                foreach (var t in rows)
                {
                    string typno = (t.Typno ?? "").Trim();
                    if (typno.Length == 0) continue;
                    if (TypnoBindings.Any(b => string.Equals(b.Typno, typno, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    TypnoBindings.Add(new ScadaPouTypnoBinding
                    {
                        Typno = typno,
                        Template = (t.Template ?? "").Trim(),
                        Note = "из справочника TYPNO"
                    });
                    added++;
                }
                UpdateTypnoSummary();
                StatusText = $"справочник TYPNO: строк {rows.Count}, добавлено {added}; " +
                             "проверьте соответствие шаблонов библиотеке";
            }
            catch (Exception ex)
            {
                StatusText = "справочник TYPNO не прочитан: " + ex.Message;
            }
        }

        /// <summary>Сохранить привязки TYPNO → шаблон библиотеки.</summary>
        private void SaveTypnoMap()
        {
            if (_pouObjects == null)
            {
                StatusText = "база данных не открыта — привязки TYPNO сохранять некуда";
                return;
            }
            try
            {
                int n = _pouObjects.SaveTypnoMap(TypnoBindings);
                UpdateTypnoSummary();
                StatusText = $"привязки TYPNO сохранены: строк {n} " +
                             $"(таблица {IO_PJT.Data.Schema.ScadaPouTypnoMapTable})";
            }
            catch (Exception ex)
            {
                StatusText = "привязки TYPNO не сохранены: " + ex.Message;
            }
        }

        // ================== команды ==================

        private void OpenLibrary()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Библиотека SCADA (*.xml)|*.xml|Все файлы (*.*)|*.*",
                Title = "Библиотека типов SCADA (экспорт .xml)"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                StatusText = "разбор библиотеки: " + dlg.FileName;
                var catalog = _library.Load(dlg.FileName);
                LibraryPath = catalog.FilePath;
                LibraryHash = catalog.Sha256.Length > 0 ? "SHA-256: " + catalog.Sha256 : "";
                Catalog = catalog;
                SelectedType = catalog.Groups.SelectMany(g => g.Types).FirstOrDefault();
                StatusText = $"библиотека разобрана: {catalog.Summary}";
                CommandManager.InvalidateRequerySuggested();
            }
            catch (Exception ex)
            {
                StatusText = "библиотека не разобрана: " + ex.Message;
            }
        }

        private void ClearLibrary()
        {
            Catalog = null;
            LibraryPath = "";
            LibraryHash = "";
            SelectedType = null;
            SelectedTemplate = null;
            TypeDetails = "";
            TemplateDetails = "";
            StatusText = "библиотека закрыта";
        }

        private void OpenTechObjects()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Перечень тех.объектов (*.xls;*.xlsx;*.xlsm)|*.xls;*.xlsx;*.xlsm|" +
                         "Книга Excel 97-2003 (*.xls)|*.xls|Книга Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|" +
                         "Все файлы (*.*)|*.*",
                Title = "Перечень технологических объектов (.xls 97-2003 / .xlsx, лист TEHOBJ)"
            };
            if (dlg.ShowDialog() != true) return;
            var file = _reader.Read(dlg.FileName);
            TechObjectsFile = file;
            TechObjectRows.Clear();
            foreach (var row in file.Rows) TechObjectRows.Add(row);
            TechObjectsPath = file.FilePath;
            TechObjectsSummary = file.Summary +
                                 (file.Warnings.Count > 0 ? " — " + string.Join("; ", file.Warnings) : "");
            // F157: «марок шаблона» и прогноз POU в таблице параметров по шаблонам
            RebuildTemplateSettingsCounters();
            RefreshTemplateNames();
            ApplyTemplateSettingsFilter();
            // F165: классификаторы перечня — счётчики правил объединения и прогноз POU
            RefreshMergeRulesCounters();
            CommandManager.InvalidateRequerySuggested();
            StatusText = file.Error.Length > 0
                ? file.Error
                : $"перечень открыт: строк {file.Count} (с Маркой: {file.WithMarka}), лист «{file.SheetName}»" +
                  (file.SheetPickedByHeader ? $" — выбран по шапке F12 (листа {ScadaTechObjectReader.DefaultSheet} нет)" : "") +
                  (file.Format.Length > 0 ? $", формат {file.Format}" : "");
            CommandManager.InvalidateRequerySuggested();
        }
        private void ShowScheme()
        {
            var template = SelectedTemplate;
            if (template == null)
            {
                StatusText = "выберите шаблон в списке";
                return;
            }
            ShowTemplate(template);
        }

        /// <summary>F142/F144: схема по строке технологического объекта — шаблон разрешается по
        /// полю «Шаблон» (F144: «Тип|Шаблон» → имя шаблона → шаблон по умолчанию → имя типа),
        /// для найденного шаблона показывается схема.</summary>
        private void ShowSchemeForRow()
        {
            var row = SelectedTechObject;
            if (row == null) return;
            if (_catalog == null)
            {
                StatusText = "сначала откройте библиотеку типов SCADA";
                return;
            }
            var lookup = ScadaPouObjectService.ResolveTemplate(_catalog, row.Template, row.ObjType);
            var template = lookup.Template;
            if (template == null)
            {
                StatusText = $"шаблон по строке не найден: {lookup.Error} " +
                             "(в перечне колонка «Шаблон» должна содержать имя шаблона или тип библиотеки)";
                return;
            }
            var type = _catalog.FindType(template.OwnerTypeId);
            if (type != null)
            {
                SelectedType = type;
                SelectedTemplate = template;
            }
            if (lookup.Note.Length > 0) StatusText = lookup.Note;
            ShowTemplate(template);
        }

        /// <summary>Показать схему шаблона: XML собирается в формате BufScadaPOUS, поэтому
        /// используется существующее окно предпросмотра POU (F128/F136); внешние блоки видны
        /// вызовами, их тела в экспорт библиотеки не входят.</summary>
        private void ShowTemplate(ScadaLibraryTemplate template)
        {
            string body = ScadaLibraryService.BuildPouXml(template);
            if (body.Length == 0)
            {
                StatusText = "шаблон пуст — схему построить нечем";
                return;
            }
            var warnings = new List<string>();
            foreach (var e in template.Edges.Where(e => e.HasMissingEnd).Take(20))
                warnings.Add($"соединение {e.PrimitiveId}: конец {e.Display} отсутствует в шаблоне");
            int unresolved = template.UnresolvedEdgeCount;
            if (unresolved > 20)
                warnings.Add($"… всего соединений с неразрешённым концом: {unresolved}");
            string summary = $"Библиотека SCADA: тип «{template.OwnerTypeName}», шаблон {template.Id} " +
                             $"«{template.Name}»; примитивов: {template.Primitives.Count}, " +
                             $"соединений: {template.Edges.Count}; внешние блоки (TACSfbl/Системная) " +
                             "показаны вызовами — их тела в экспорт библиотеки не входят";
            StatusText = "схема открыта в окне предпросмотра POU";
            ShowPreview?.Invoke("Схема шаблона библиотеки — " + template.Display, body, summary, warnings);
        }
    }
}


