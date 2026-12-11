using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Data;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.Views;

namespace IO_PJT.ViewModels
{
    /// <summary>F13: окно «SCADA → Генерация блоков Modbus (XML)» — шаблоны из БД
    /// (SCADA_MASTER_TEMPLATES / SCADA_ALGO_/SCADA_DATAOUT_/SCADA_DATAIN_TEMPLATES),
    /// планирование пакетов из точек с адресацией Modbus (M_PlcTag),
    /// превью пакетов и привязок «MB_TCP_MASTER_4_1.DataOut[i]», запись привязок в IO_LIST
    /// (M_BusBlock/M_BusDataOut, резервная пара F71 — M_BusBlockRes/M_BusDataOutRes) и экспорт BufScadaPOUS + файла привязок. Настройки —
    /// SCADA_MB_SETTINGS, правила «станция → SlaveId» — SCADA_MB_SLAVE_RULES.
    /// F134: инлайн-редакторы XML из окна убраны — активный шаблон выбирается в перечнях
    /// («Сделать основным»), правка тела — только в окне «Код»; SCADA_MB_TEMPLATE —
    /// легаси-хранилище, один раз мигрируется в именованные шаблоны.</summary>
    public sealed class ScadaModbusBlocksViewModel : ViewModelBase
    {
        private readonly AppServices _s;
        private readonly ScadaTemplateXmlService _xml = new();

        /// <summary>Редактируемые настройки; персистятся SaveSettingsCommand.</summary>
        public ScadaMbGenSettings Settings { get; }

        /// <summary>Правила «станция → SlaveId» (редактируются в гриде).</summary>
        public ObservableCollection<MbSlaveIdRule> SlaveRules { get; } = new();

        /// <summary>F14: сопоставление «Typno → эталон шаблона привязок» (SCADA_TYPNO_MAP).</summary>
        public ObservableCollection<MbTypnoMapRule> TypnoRules { get; } = new();

        /// <summary>F16: сохранённые именованные шаблоны привязок (SCADA_DATAOUT_TEMPLATES).</summary>
        public ObservableCollection<MbDataOutTemplate> DataOutTemplates { get; } = new();

        /// <summary>F16: имена сохранённых шаблонов — список для колонки
        /// «Шаблон привязок» в гриде Typno.</summary>
        public ObservableCollection<string> DataOutTemplateNames { get; } = new();

        /// <summary>F119: логические шаблоны (SCADA_ALGO_TEMPLATES) — ЕДИНСТВЕННОЕ хранилище
        /// логики: в SCADA_DATAOUT_/SCADA_DATAIN_TEMPLATES логических строк нет. В перечне
        /// «Data-шаблоны» они показываются с видом «логика» (нужны для маппинга объектов
        /// F112/F115), сохраняются/удаляются через роутер ScadaTemplateStore.</summary>
        public ObservableCollection<AlgoTemplate> AlgoTemplates { get; } = new();

        /// <summary>F33 (этап 6): список значений размера для колонки «Размер» грида Typno
        /// (бит/8/16/32/64bit; пустое значение — авто по M_DataType, вводится вручную).</summary>
        public string[] TypnoSizes { get; } =
            MbTypnoMapRule.ValidSizes.Where(v => v.Length > 0).ToArray();

        // —— F22: залитые шаблоны: мастер-блоки (TCP/RTU) и привязки DataIn ——

        /// <summary>F22: все залитые мастер-шаблоны блоков (SCADA_MASTER_TEMPLATES).</summary>
        public ObservableCollection<MbMasterTemplate> MasterTemplates { get; } = new();

        /// <summary>F123: имена мастер-шаблонов (SCADA_MASTER_TEMPLATES) для колонки
        /// «Мастер-шаблон Modbus» в правилах Typno.</summary>
        public ObservableCollection<string> MasterTemplateNames { get; } = new();

        public ObservableCollection<MbDataTemplateVarRow> MasterObjectVars { get; } = new(); // F101

        /// <summary>F101: MasterObjectVars с фильтром по выбранному мастер-шаблону.</summary>
        public ICollectionView MasterObjectVarsView { get; }

        private MbMasterTemplate? _selectedMasterTemplate;
        /// <summary>F22: выбранный мастер-шаблон в списке.</summary>
        public MbMasterTemplate? SelectedMasterTemplate
        {
            get => _selectedMasterTemplate;
            set
            {
                if (Set(ref _selectedMasterTemplate, value, nameof(SelectedMasterTemplate)))
                {
                    MasterObjectVarsView?.Refresh(); // F101
                    RefreshMasterObjEndings();       // F150: «По шаблону» для выбранного шаблона
                }
            }
        }

        /// <summary>F22: все залитые шаблоны привязок DataIn (SCADA_DATAIN_TEMPLATES).</summary>
        public ObservableCollection<MbDataInTemplate> DataInTemplates { get; } = new();

        /// <summary>F33 (этап 7): маппинг объектов data-шаблонов — «шаблон | направление |
        /// объект | колонка/шаблон | литерал» (SCADA_TEMPLATE_VARS scope dataout/datain).
        /// F34: маппинг входов мастер-шаблона (F23/F25, scope=master) из UI убран — входы
        /// заполняются автоматически из плана.</summary>

        // F127: буфер копирования настроек объектов/шаблонов (в памяти, на сеанс)
        public sealed record DataVarProps(string IoColumn, string Literal, string BitMode, string BitNo);
        private DataVarProps? _copiedObjProps;
        private string _copiedObjName = "";
        private Dictionary<string, DataVarProps>? _copiedTplProps;
        private string _copiedTplName = "";

        private MbDataTemplateVarRow? _selectedDataTemplateVar;
        /// <summary>F127: выбранный объект в гриде «Объекты data-шаблонов».</summary>
        public MbDataTemplateVarRow? SelectedDataTemplateVar
        {
            get => _selectedDataTemplateVar;
            set => Set(ref _selectedDataTemplateVar, value, nameof(SelectedDataTemplateVar));
        }
        public RelayCommand<MbDataTemplateVarRow> CopyObjectPropsCommand { get; }
        public RelayCommand<MbDataTemplateVarRow> PasteObjectPropsCommand { get; }
        public RelayCommand<MbDataTemplateRow> CopyTemplatePropsCommand { get; }
        public RelayCommand<MbDataTemplateRow> PasteTemplatePropsCommand { get; }
        public ObservableCollection<MbDataTemplateVarRow> DataTemplateVars { get; } = new();

        /// <summary>F46: представление грида «Объекты data-шаблонов» — та же коллекция
        /// DataTemplateVars с фильтром по выделенному data-шаблону в перечне «Data-шаблоны»
        /// (SelectedDataTemplate): показываются только объекты этого шаблона; выделение
        /// снято — все строки. Фильтр — уровень представления: «Заполнить из шаблонов» и
        /// «Сохранить маппинг объектов» работают со всей коллекцией.</summary>
        public ICollectionView DataTemplateVarsView { get; }

        /// <summary>Превью пакетов (по одному блоку мастера на строку). F45: AddRange одним Reset.</summary>
        public RangeObservableCollection<MbPacketPlan> Preview { get; } = new();

        /// <summary>Превью привязок точек к выходам DataOut блоков. F45: AddRange одним Reset.</summary>
        public RangeObservableCollection<MbBinding> BindingsPreview { get; } = new();

        /// <summary>F61: превью пакетов — только станции с включённой галочкой «Генерировать»
        /// (FilterPacketsByStationRules — тот же фильтр, что у экспорта/записи привязок;
        /// станции без правил — генерятся). Строка превью = пакет (F58-грид тегов заменён);
        /// F45: AddRange одним Reset.</summary>
        public RangeObservableCollection<MbPacketPlan> PreviewPackets { get; } = new();

        private MbPacketPlan? _selectedPreviewPacket;
        /// <summary>F61: выбранный пакет превью (мастер-detail): «Таблица data привязок из IO List»
        /// внизу показывает привязки этого пакета; снятие выбора (повторный клик по строке —
        /// PreviewGrid_PreviewMouseLeftButtonDown) — все привязки пакетов превью.</summary>
        public MbPacketPlan? SelectedPreviewPacket
        {
            get => _selectedPreviewPacket;
            set
            {
                if (Set(ref _selectedPreviewPacket, value, nameof(SelectedPreviewPacket)))
                    RefreshBindingsView();
            }
        }

        /// <summary>F53: подсказка выбора станций («генерить станций: X из Y») — по галочкам
        /// «Генерировать» в перечне SCADA_MB_SLAVE_RULES.</summary>
        private string _stationsHint = "";
        public string StationsHint
        {
            get => _stationsHint;
            set => Set(ref _stationsHint, value, nameof(StationsHint));
        }

        /// <summary>F28: выбрать все станции.</summary>
        public RelayCommand SelectAllStationsCommand { get; }

        /// <summary>F28: снять все станции.</summary>
        public RelayCommand ClearAllStationsCommand { get; }

        /// <summary>Последний разобранный шаблон (валидация + имя мастера).</summary>
        private ScadaTemplateXmlService.TemplateInfo? _template;

        /// <summary>Последний текст шаблона (для генерации при экспорте).</summary>
        private string? _templateText;

        /// <summary>F143: файлы последнего экспорта — вход аудита привязки карточек
        /// («Проверить привязку карточек…»); пусто — аудит по выбранной папке.</summary>
        private readonly List<string> _lastExportFiles = new();

        /// <summary>F13.1: сервис разбора шаблонов привязок Data_Out.</summary>
        private readonly ScadaDataOutXmlService _dataOut = new();

        /// <summary>F134: тела легаси-строк SCADA_MB_TEMPLATE, которые НЕ удалось перенести в
        /// именованные шаблоны (ошибка записи в БД) — используются как резервный источник,
        /// пока перенос не выполнится. Пусто — резерва нет.</summary>
        private string? _legacyMasterFallback;
        private string? _legacyDataFallback;

        /// <summary>Подсказка по источникам данных.</summary>
        public string FieldsHint =>
            "Источник — точки текущей таблицы с адресацией Modbus (M_PlcTag). Шаблон задаёт структуру одного запроса " +
            "(мастер MB_TCP_MASTER + обвязка); генератор размножает его по пакетам, заменяя SlaveId/Mode/Address/Count/таймаут/IP. " +
            "Привязки (M_BusBlock/M_BusDataOut, M_BusBlockRes/M_BusDataOutRes) пишутся кнопкой «Записать привязки в IO_LIST».";

        private string _statusText = "Загрузите шаблон, настройте пакетирование и нажмите «Построить превью»";
        public string StatusText { get => _statusText; set => Set(ref _statusText, value, nameof(StatusText)); }

        private string _statsText = "";
        public string StatsText { get => _statsText; set => Set(ref _statsText, value, nameof(StatsText)); }

        private string _dataTemplatesText = "";
        /// <summary>F98: строка превью «какой data-шаблон подходит и его версия» — статус
        /// ворот основного шаблона привязок (файл/код, валидность) + соответствие
        /// «Typno плана → именованный шаблон SCADA_DATAOUT_TEMPLATES (версия, дата)».</summary>
        public string DataTemplatesText { get => _dataTemplatesText; set => Set(ref _dataTemplatesText, value, nameof(DataTemplatesText)); }

        private string _nameWarningsText = "";
        /// <summary>F69: красный список сообщений «ИМЯ:» (автозамена спецсимволов в именах
        /// блоков/объектов/марках) — собирается после построения превью и экспорта.</summary>
        public string NameWarningsText
        {
            get => _nameWarningsText;
            set => Set(ref _nameWarningsText, value, nameof(NameWarningsText));
        }

        /// <summary>F69: заменить красный блок предупреждений «ИМЯ:» (список заменяется
        /// каждой операцией: построение превью / экспорт).</summary>
        private void SetNameWarnings(IEnumerable<string>? warnings)
        {
            NameWarningsText = warnings == null
                ? ""
                : string.Join(Environment.NewLine,
                    warnings.Where(w => w != null &&
                        w.StartsWith("ИМЯ:", StringComparison.Ordinal)));
        }

        private string _templateStatus = "Шаблон не загружен";
        /// <summary>F134: статус активного мастер-шаблона (сводка разбора или ошибка).</summary>
        public string TemplateStatus { get => _templateStatus; set => Set(ref _templateStatus, value, nameof(TemplateStatus)); }

        private string _activeMasterTemplatesText = "";
        /// <summary>F134: подпись под перечнем мастер-шаблонов — какие шаблоны активны
        /// (используются генерацией, если правило Typno F123 не переопределило шаблон).</summary>
        public string ActiveMasterTemplatesText
        {
            get => _activeMasterTemplatesText;
            set => Set(ref _activeMasterTemplatesText, value, nameof(ActiveMasterTemplatesText));
        }

        private string _masterCheckText = "";
        /// <summary>F134: результат «Проверить» по ВЫБРАННОЙ строке перечня мастер-шаблонов.
        /// Отдельная подпись: <see cref="TemplateStatus"/> продолжает описывать активный шаблон
        /// (проверка другой строки не должна подменять состояние основного шаблона).</summary>
        public string MasterCheckText
        {
            get => _masterCheckText;
            set => Set(ref _masterCheckText, value, nameof(MasterCheckText));
        }

        private string _templateMigrationNote = "";
        /// <summary>F134: сообщение о переносе легаси-кода редактора в именованные шаблоны —
        /// дописывается к строке состояния после загрузки окна (иначе терялось).</summary>
        public string TemplateMigrationNote
        {
            get => _templateMigrationNote;
            set => Set(ref _templateMigrationNote, value, nameof(TemplateMigrationNote));
        }

        // —— F108: режимов «Файл/Код» больше нет — источник шаблона всегда БД/редактор ——

        // —— F135: «основного» data-шаблона больше нет ——
        // Шаблон привязок выбирается ТОЛЬКО правилом «Typno → шаблон привязок» (SCADA_TYPNO_MAP);
        // нет правила/шаблона — привязка остаётся простой (цепочка не клонируется), с предупреждением.

        private string _dataCheckText = "";
        /// <summary>F134: результат «Проверить» по ВЫБРАННОЙ строке перечня «Data-шаблоны»
        /// (тело строки разбирается тем же парсером, что и генерация).</summary>
        public string DataCheckText
        {
            get => _dataCheckText;
            set => Set(ref _dataCheckText, value, nameof(DataCheckText));
        }

        /// <summary>Последний построенный результат (для экспорта/записи привязок).</summary>
        private MbPlanResult? _built;

        /// <summary>Индекс политики пакетирования для ComboBox (Settings.Policy).</summary>
        private int _policyIndex;
        public int PolicyIndex
        {
            get => _policyIndex;
            set
            {
                if (Set(ref _policyIndex, value, nameof(PolicyIndex)))
                    Settings.Policy = (MbPacketPolicy)Math.Clamp(value, 0, 3);
            }
        }

        public RelayCommand BuildCommand { get; }
        public RelayCommand ExportCommand { get; }
        public RelayCommand WriteBindingsCommand { get; }
        /// <summary>F134: проверить/перечитать активный мастер-шаблон (TCP) — используется
        /// генерацией, если правило Typno F123 не переопределило шаблон.</summary>
        public RelayCommand CheckMasterTemplateCommand { get; }
        public RelayCommand SaveSettingsCommand { get; }
        public RelayCommand SaveAllSettingsCommand { get; } // F85 p8: save all settings at once
        public RelayCommand SaveRulesCommand { get; }
        public RelayCommand AddRuleCommand { get; }
        public RelayCommand DeleteRuleCommand { get; }
        public RelayCommand AddTypnoRuleCommand { get; }
        public RelayCommand DeleteTypnoRuleCommand { get; }
        public RelayCommand SaveTypnoMapCommand { get; }
        public RelayCommand FillTypnoRulesCommand { get; }
        /// <summary>F21: автосбор станций slave из IO_LIST («Заполнить из IO_LIST»).</summary>
        public RelayCommand FillSlaveRulesCommand { get; }
        public RelayCommand WriteSlaveRulesToIoListCommand { get; } // F111
        /// <summary>F22: удаление мастер-шаблона (SCADA_MASTER_TEMPLATES).</summary>
        public RelayCommand DeleteMasterTemplateCommand { get; }
        /// <summary>F134: «Сделать основным» — мастер-шаблон для своего протокола (TCP/RTU).</summary>
        public RelayCommand MakePrimaryMasterCommand { get; }
        /// <summary>F134: «Проверить» — разбор тела выбранного мастер-шаблона (без смены активного).</summary>
        public RelayCommand CheckSelectedMasterTemplateCommand { get; }
        /// <summary>F134: «Проверить» — разбор тела выбранной строки перечня data-шаблонов.</summary>
        public RelayCommand CheckSelectedDataTemplateCommand { get; }
        /// <summary>F143: «Проверить привязку карточек…» — аудит ISACARDSINFO ⇄ Block
        /// в файлах последнего экспорта (или в выбранной папке): блок не должен ссылаться
        /// на карточку чужого объекта.</summary>
        public RelayCommand CardAuditCommand { get; }
        /// <summary>F31: объединённый перечень data-шаблонов (чтение+запись) — «второе место»
        /// окна по ТЗ; шаблоны пакетов (Master) живут отдельно (MasterTemplates).</summary>
        public ObservableCollection<MbDataTemplateRow> DataTemplates { get; } = new();
        private MbDataTemplateRow? _selectedDataTemplate;
        public MbDataTemplateRow? SelectedDataTemplate
        {
            get => _selectedDataTemplate;
            set
            {
                if (Set(ref _selectedDataTemplate, value, nameof(SelectedDataTemplate)))
                    DataTemplateVarsView?.Refresh(); // F46: переживаем фильтр объектов по шаблону
            }
        }
        /// <summary>F31: «Открыть шаблон из файла…» — авто-тип (DataIn[ → запись), сохранение в БД.</summary>
        public RelayCommand OpenDataTemplateCommand { get; }
        /// <summary>F31: «Удалить» — по типу выбранной строки (SCADA_DATAOUT_/SCADA_DATAIN_).</summary>
        public RelayCommand DeleteDataTemplateCommand { get; }
        /// <summary>F31: «Из файла…» — мастер-шаблон пакетов из XML-файла в SCADA_MASTER_TEMPLATES.</summary>
        public RelayCommand OpenMasterTemplateCommand { get; }
        /// <summary>F33 (этап 7): перечень объектов-переменных data-шаблонов и их маппинг.</summary>
        public RelayCommand FillDataTemplateVarsCommand { get; }
        public RelayCommand SaveDataTemplateVarsCommand { get; }
        public RelayCommand FillMasterObjectVarsCommand { get; }   // F101
        public RelayCommand SaveMasterObjectVarsCommand { get; }   // F101

        private MbSlaveIdRule? _selectedRule;
        public MbSlaveIdRule? SelectedRule
        {
            get => _selectedRule;
            set
            {
                if (ReferenceEquals(_selectedRule, value)) return;
                // F58: подписка на правку Контроллера/Станции выбранного правила (INPC) —
                // превью тегов пересобирается сразу при редактировании ячейки в гриде
                if (_selectedRule != null) _selectedRule.PropertyChanged -= OnSelectedRuleChanged;
                if (value != null) value.PropertyChanged += OnSelectedRuleChanged;
                Set(ref _selectedRule, value, nameof(SelectedRule));
                RefreshPreviewPackets(); // F61: ключ правила участвует в фильтре Generate-станций
            }
        }

        private MbTypnoMapRule? _selectedTypnoRule;
        /// <summary>F14: выбранное правило «Typno → эталон» в гриде.</summary>
        public MbTypnoMapRule? SelectedTypnoRule
        {
            get => _selectedTypnoRule;
            set => Set(ref _selectedTypnoRule, value, nameof(SelectedTypnoRule));
        }

        public ScadaModbusBlocksViewModel(AppServices services)
        {
            _s = services;
            // F46: фильтр грида «Объекты data-шаблонов» — только объекты выделенного
            // data-шаблона из перечня «Data-шаблоны»; выделение снято — все строки
            DataTemplateVarsView = CollectionViewSource.GetDefaultView(DataTemplateVars);
            DataTemplateVarsView.Filter = o =>
                _selectedDataTemplate == null ||
                (o is MbDataTemplateVarRow row && string.Equals(
                    row.TemplateName, _selectedDataTemplate.Name,
                    StringComparison.OrdinalIgnoreCase));
            MasterObjectVarsView = CollectionViewSource.GetDefaultView(MasterObjectVars);
            MasterObjectVarsView.Filter = o =>
                _selectedMasterTemplate == null ||
                (o is MbDataTemplateVarRow row && string.Equals(
                    row.TemplateName, _selectedMasterTemplate.Name,
                    StringComparison.OrdinalIgnoreCase));
            Settings = _s.ModbusBlocks.LoadSettings();
            _policyIndex = (int)Settings.Policy;
            // F134: имена активных шаблонов правятся и вручную (TextBox «Имя шаблона»,
            // настройки) — подписи и разобранное тело обновляются сразу, а не только по
            // «Сохранить настройки» (иначе подпись показывала прежний шаблон).
            Settings.PropertyChanged += OnSettingsPropertyChanged;
            BuildCommand = new RelayCommand(Build);
            ExportCommand = new RelayCommand(Export, () => Preview.Count > 0);
            WriteBindingsCommand = new RelayCommand(WriteBindingsToDb, () => Preview.Count > 0);
            CheckMasterTemplateCommand = new RelayCommand(CheckMasterTemplate);
            SaveSettingsCommand = new RelayCommand(SaveSettings);
            SaveAllSettingsCommand = new RelayCommand(SaveAllSettings); // F85 p8
            SaveRulesCommand = new RelayCommand(SaveRules);
            AddRuleCommand = new RelayCommand(AddRule);
            DeleteRuleCommand = new RelayCommand(DeleteRule, () => SelectedRule != null);
            AddTypnoRuleCommand = new RelayCommand(AddTypnoRule);
            DeleteTypnoRuleCommand = new RelayCommand(DeleteTypnoRule, () => SelectedTypnoRule != null);
            SaveTypnoMapCommand = new RelayCommand(SaveTypnoMap);
            FillTypnoRulesCommand = new RelayCommand(FillTypnoRules);
            FillSlaveRulesCommand = new RelayCommand(FillSlaveRules);
            WriteSlaveRulesToIoListCommand = new RelayCommand(WriteSlaveRulesToIoList); // F111
            DeleteMasterTemplateCommand = new RelayCommand(DeleteMasterTemplate,
                () => SelectedMasterTemplate != null);
            // F134: выбор активного шаблона и проверка строки — в перечнях (редакторов XML нет)
            MakePrimaryMasterCommand = new RelayCommand(MakePrimaryMaster,
                () => SelectedMasterTemplate != null);
            CheckSelectedMasterTemplateCommand = new RelayCommand(CheckSelectedMasterTemplate,
                () => SelectedMasterTemplate != null);
            CheckSelectedDataTemplateCommand = new RelayCommand(CheckSelectedDataTemplate,
                () => SelectedDataTemplate != null);
            // F143: аудит привязки карточек в файлах последнего экспорта (кнопка работает
            // и без превью — проверяются уже записанные файлы)
            CardAuditCommand = new RelayCommand(AuditCards);
            OpenDataTemplateCommand = new RelayCommand(OpenDataTemplate);            // F31
            DeleteDataTemplateCommand = new RelayCommand(DeleteDataTemplate,
                () => SelectedDataTemplate != null);                                 // F31
            OpenMasterTemplateCommand = new RelayCommand(OpenMasterTemplate);         // F31
            // F23/F25: команды маппинга мастер-шаблона убраны (F34) — входы заполняются из плана
            FillDataTemplateVarsCommand = new RelayCommand(FillDataTemplateVars);  // F33
            SaveDataTemplateVarsCommand = new RelayCommand(SaveDataTemplateVars);  // F33
            // F127: копирование настроек объектов/шаблонов (правая кнопка мыши)
            CopyObjectPropsCommand = new RelayCommand<MbDataTemplateVarRow>(CopyObjectProps,
                r => r != null && !string.IsNullOrWhiteSpace(r.Var));
            PasteObjectPropsCommand = new RelayCommand<MbDataTemplateVarRow>(PasteObjectProps,
                r => r != null && _copiedObjProps != null);
            CopyTemplatePropsCommand = new RelayCommand<MbDataTemplateRow>(CopyTemplateProps,
                r => r != null && !string.IsNullOrWhiteSpace(r.Name));
            PasteTemplatePropsCommand = new RelayCommand<MbDataTemplateRow>(PasteTemplateProps,
                r => r != null && _copiedTplProps != null && _copiedTplProps.Count > 0);
            FillMasterObjectVarsCommand = new RelayCommand(FillMasterObjectVars);  // F101
            SaveMasterObjectVarsCommand = new RelayCommand(SaveMasterObjectVars);  // F101
            SelectAllStationsCommand = new RelayCommand(() => SetAllStations(true));   // F28
            ClearAllStationsCommand = new RelayCommand(() => SetAllStations(false));   // F28
            // F45: PERF-замеры загрузки (открытие окна F13) — этапы в журнал INFO;
            // узкое место до оптимизации — EnsureTables на каждом Load* (см. IOclass.md F45)
            var swPerf = System.Diagnostics.Stopwatch.StartNew();
            var swStage = System.Diagnostics.Stopwatch.StartNew();
            void Perf(string stage) => _s.Log.Info($"F45 PERF: конструктор F13/{stage} — " +
                $"{swStage.ElapsedMilliseconds} мс; с начала — {swPerf.ElapsedMilliseconds} мс");
            LoadRules();                                Perf("LoadRules");
            swStage.Restart();
            LoadTypnoRules();                           Perf("LoadTypnoRules");
            swStage.Restart();
            LoadAlgoTemplateList();                     Perf("LoadAlgoTemplateList"); // F119
            swStage.Restart();
            LoadDataOutTemplateList();                  Perf("LoadDataOutTemplateList"); // F16
            swStage.Restart();
            LoadMasterTemplateList();                   Perf("LoadMasterTemplateList");  // F22
            swStage.Restart();
            LoadDataInTemplateList();                   Perf("LoadDataInTemplateList");  // F22
            swStage.Restart();
            LoadDataTemplateVars();                     // F33 (этап 7): PERF — внутри метода
            LoadMasterObjectVars(); // F101
            swStage.Restart();
            // F134: коды шаблонов в редакторе больше не хранятся — легаси-строки
            // SCADA_MB_TEMPLATE («current»/«dataout») один раз переносятся в именованные
            // шаблоны; дальше источник тела — только БД.
            MigrateLegacyInlineTemplates();
            swStage.Restart();
            CheckMasterTemplate();                      Perf("CheckMasterTemplate"); // автозагрузка шаблона
            swStage.Restart();
            RefreshActiveTemplateText();
            _s.Log.Info($"F45 PERF: конструктор F13 (итого) — {swPerf.ElapsedMilliseconds} мс");
            StatusText = $"Настройки загружены. Правил «станция → SlaveId»: {SlaveRules.Count}. " +
                         "Постройте превью для просмотра пакетов." +
                         (TemplateMigrationNote.Length > 0 ? " F134: " + TemplateMigrationNote : "");
        }

        /// <summary>F134/F135: активный мастер-шаблон задаётся и вручную (имя в настройках окна) —
        /// смена имени сбрасывает разобранное тело и обновляет подписи перечней.</summary>
        private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ScadaMbGenSettings.MasterTcpTemplateName)
                or nameof(ScadaMbGenSettings.MasterRtuTemplateName))
            {
                InvalidateTemplateCache();
                RefreshActiveTemplateText();
            }
        }

        /// <summary>Прочитать правила SlaveId из SCADA_MB_SLAVE_RULES.</summary>
        private void LoadRules()
        {
            try
            {
                SlaveRules.Clear();
                foreach (var r in _s.ModbusBlocks.LoadSlaveRules())
                {
                    HookStationRule(r); // F53: галочка «Генерировать» → подсказка
                    SlaveRules.Add(r);
                }
                RenumberSlaveRules(); // F53: колонка «№»
                UpdateStationsHint(); // F53
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F13: ошибка чтения SCADA_MB_SLAVE_RULES: {msg}");
                StatusText = $"Ошибка чтения правил SlaveId: {msg}";
            }
        }
        // ================== Шаблоны: активный мастер-шаблон ==================

        /// <summary>F134: текст активного мастер-шаблона — ТОЛЬКО из БД (SCADA_MASTER_TEMPLATES)
        /// по имени Settings.MasterTcpTemplateName; внешних файлов, путей и кода редактора нет
        /// (правка тела — в окне «Код», выбор активного — «Сделать основным» в перечне).
        /// Правила Typno (F123) могут переопределить шаблон для конкретного пакета.</summary>
        private (string? Text, string Source) LoadTemplateText()
        {
            var fb = TryLoadMasterTemplateFromDb();
            if (fb != null)
                return (fb, $"БД «{(Settings.MasterTcpTemplateName ?? "").Trim()}»");
            if (!string.IsNullOrWhiteSpace(_legacyMasterFallback))
                return (_legacyMasterFallback, "SCADA_MB_TEMPLATE «current» (резерв: перенос в БД не удался)");
            string name = (Settings.MasterTcpTemplateName ?? "").Trim();
            return (null, name.Length > 0
                ? $"шаблон «{name}» не найден в SCADA_MASTER_TEMPLATES — выберите шаблон в перечне " +
                  "и нажмите «Сделать основным» (либо загрузите файл кнопкой «Из файла…»)"
                : "мастер-шаблон не выбран — выберите строку в перечне «Мастер-шаблоны пакетов» " +
                  "и нажмите «Сделать основным»");
        }

        /// <summary>F88: попытка загрузить тело мастер-шаблона из БД (SCADA_MASTER_TEMPLATES)
        /// по имени Settings.MasterTcpTemplateName; null — нет шаблона или тело пустое.</summary>
        private string? TryLoadMasterTemplateFromDb()
        {
            string name = (Settings.MasterTcpTemplateName ?? "").Trim();
            if (name.Length == 0) return null;
            var tpl = MasterTemplates.FirstOrDefault(t =>
                string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            return tpl != null && !string.IsNullOrWhiteSpace(tpl.Body) ? tpl.Body : null;
        }

        /// <summary>F134: сбросить разобранные тела шаблонов — следующий Build/Export/«Проверить»
        /// перечитает их из БД (правился код, менялся активный шаблон, удалялись строки).</summary>
        public void InvalidateTemplateCache()
        {
            _template = null;
            _templateText = null;
        }

        /// <summary>F134: перечитать и провалидировать активный мастер-шаблон (кнопка
        /// «Проверить шаблон» и любая генерация — единый источник тела).</summary>
        public void CheckMasterTemplate()
        {
            try
            {
                var (text, source) = LoadTemplateText();
                _templateText = text;
                if (text == null)
                {
                    _template = null;
                    TemplateStatus = $"Шаблон: {source}";
                    StatusText = $"Шаблон не загружен: {source}.";
                    return;
                }
                _template = _xml.Parse(text);
                TemplateStatus = _template.Valid
                    ? $"Шаблон ({source}): {_template.Summary}"
                    : $"Шаблон ({source}): ОШИБКА — {_template.Error}";
                StatusText = _template.Valid
                    ? "Шаблон загружен. Нажмите «Построить превью»."
                    : $"Ошибка шаблона: {_template.Error}";
            }
            catch (Exception ex)
            {
                _template = null;
                TemplateStatus = $"Ошибка чтения шаблона: {ex.Message}";
                StatusText = TemplateStatus;
            }
        }

        /// <summary>F134: «Проверить» — разбор тела выбранной строки мастер-шаблона.
        /// Активный шаблон (Settings/кэш) НЕ меняется: просмотр другого шаблона не должен
        /// подменять тело для превью/экспорта.</summary>
        private void CheckSelectedMasterTemplate()
        {
            var t = SelectedMasterTemplate;
            if (t == null)
            {
                StatusText = "Выберите мастер-шаблон в перечне «Мастер-шаблоны пакетов».";
                return;
            }
            string status = ValidateMasterTemplateText(t.Body ?? "");
            MasterCheckText = $"Проверка «{t.Name}» ({t.Protocol}): {status}";
            StatusText = MasterCheckText;
            _s.Log.Info($"F134: проверка мастер-шаблона «{t.Name}»: {status}");
        }

        /// <summary>F134: разобрать произвольное тело мастер-шаблона (окно «Код» → «Проверить»);
        /// возвращает сводку или текст ошибки, состояние окна не меняет.</summary>
        public string ValidateMasterTemplateText(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return "тело пустое";
                var tpl = _xml.Parse(text);
                return tpl.Valid ? tpl.Summary : $"ОШИБКА — {tpl.Error}";
            }
            catch (Exception ex)
            {
                return $"ОШИБКА — {ex.Message}";
            }
        }

        /// <summary>F134: «Сделать основным» — выбранный мастер-шаблон становится активным для
        /// своего протокола (TCP/RTU); настройки сохраняются сразу, тело перечитывается.
        /// Активный шаблон применяется к пакетам, которым правило Typno (F123) шаблон не задало.</summary>
        private void MakePrimaryMaster()
        {
            var t = SelectedMasterTemplate;
            if (t == null || string.IsNullOrWhiteSpace(t.Name))
            {
                StatusText = "Выберите мастер-шаблон в перечне «Мастер-шаблоны пакетов».";
                return;
            }
            string protocol = string.Equals((t.Protocol ?? "").Trim(), "RTU",
                StringComparison.OrdinalIgnoreCase) ? "RTU" : "TCP";
            try
            {
                if (protocol == "RTU") Settings.MasterRtuTemplateName = t.Name.Trim();
                else Settings.MasterTcpTemplateName = t.Name.Trim();
                _s.ModbusBlocks.SaveSettings(Settings); // F134: выбор активен сразу (не только по кнопке)
                InvalidateTemplateCache();
                CheckMasterTemplate();
                RefreshActiveTemplateText();
                StatusText = $"Основной {protocol}-шаблон: «{t.Name}». Применяется к пакетам, " +
                             "которым правило Typno (F123) шаблон не назначило.";
                _s.Log.Info($"F134: основной {protocol}-шаблон — «{t.Name}» (SCADA_MB_SETTINGS)");
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F134: ошибка назначения основного мастер-шаблона: {msg}");
                StatusText = $"Не удалось назначить основной {protocol}-шаблон: {msg}";
            }
        }

        // ================== F13.1/F135: data-шаблоны привязок ==================
        // «Основного» data-шаблона больше нет: шаблон привязок задаётся ТОЛЬКО правилом
        // «Typno → шаблон привязок» (SCADA_TYPNO_MAP). Правило без шаблона/без правила —
        // привязка остаётся простой (цепочка шаблона не клонируется), предупреждение F135
        // пишется в журнал и статус генерации. Тела правятся в окне «Код», проверяются
        // кнопкой «Проверить» выбранной строки перечня.

        /// <summary>F134: «Проверить» — разбор тела выбранной строки data-шаблона
        /// (чтение/логика/запись). Активный шаблон НЕ меняется.</summary>
        private void CheckSelectedDataTemplate()
        {
            var r = SelectedDataTemplate;
            if (r == null)
            {
                StatusText = "Выберите шаблон в перечне «Data-шаблоны».";
                return;
            }
            string body = TemplateBodyOf(r) ?? "";
            string status = ValidateDataTemplateText(body);
            DataCheckText = $"Проверка «{r.Name}» ({r.Kind}): {status}";
            StatusText = DataCheckText;
            _s.Log.Info($"F134: проверка data-шаблона «{r.Name}» ({r.Kind}): {status}");
        }

        /// <summary>F134: разобрать произвольное тело data-шаблона (окно «Код» → «Проверить»);
        /// тот же парсер, что и генерация (<see cref="ScadaDataOutXmlService.Parse"/>).</summary>
        public string ValidateDataTemplateText(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return "тело пустое";
                var tpl = _dataOut.Parse(text);
                string warn = tpl.Warnings.Count > 0
                    ? " | F129: " + string.Join("; ", tpl.Warnings) : "";
                return (tpl.Valid ? tpl.Summary : $"ОШИБКА — {tpl.Error}") + warn;
            }
            catch (Exception ex)
            {
                return $"ОШИБКА — {ex.Message}";
            }
        }

        /// <summary>F134/F135: подпись под перечнем мастер-шаблонов — какие шаблоны активны
        /// (F125 подставляет первый шаблон протокола; правила Typno F123 приоритетнее).
        /// Подписи data-шаблонов больше нет: основной data-шаблон не выбирается.</summary>
        private void RefreshActiveTemplateText()
        {
            string tcp = (Settings.MasterTcpTemplateName ?? "").Trim();
            string rtu = (Settings.MasterRtuTemplateName ?? "").Trim();
            ActiveMasterTemplatesText =
                $"Активные: TCP — {(tcp.Length > 0 ? $"«{tcp}»" : "нет")}; " +
                $"RTU — {(rtu.Length > 0 ? $"«{rtu}»" : "нет")}" +
                " (правила Typno могут назначать шаблон отдельным пакетам)";
        }

        // ================== F134: миграция легаси SCADA_MB_TEMPLATE ==================

        /// <summary>F134: одноразовый перенос кодов редактора (SCADA_MB_TEMPLATE: «current» —
        /// мастер-шаблон, «dataout» — data-шаблон) в именованные шаблоны БД. Тело, уже
        /// присутствующее в БД, не дублируется — строка просто очищается. При ошибке записи
        /// тело НЕ теряется: строка остаётся и читается как резервный источник.</summary>
        private void MigrateLegacyInlineTemplates()
        {
            string? master = SafeLoadInline(ModbusBlockPlannerService.InlineTemplateName);
            if (!string.IsNullOrWhiteSpace(master))
                MigrateLegacyMasterTemplate(master!);

            string? data = SafeLoadInline(ModbusBlockPlannerService.InlineDataOutTemplateName);
            if (!string.IsNullOrWhiteSpace(data))
                MigrateLegacyDataTemplate(data!);
        }

        /// <summary>F134: прочитать легаси-строку SCADA_MB_TEMPLATE (ошибки чтения — в журнал).</summary>
        private string? SafeLoadInline(string rowName)
        {
            try { return _s.ModbusBlocks.LoadInlineTemplate(rowName); }
            catch (Exception ex)
            {
                _s.Log.Warn($"F134: не удалось прочитать SCADA_MB_TEMPLATE «{rowName}»: {ex.Message}");
                return null;
            }
        }

        /// <summary>F134: очистить легаси-строку после успешного переноса (тело уже в БД).</summary>
        private void ClearInlineRow(string rowName)
        {
            try { _s.ModbusBlocks.SaveInlineTemplate(rowName, ""); }
            catch (Exception ex)
            {
                _s.Log.Warn($"F134: не удалось очистить SCADA_MB_TEMPLATE «{rowName}»: {ex.Message}");
            }
        }

        /// <summary>F134: «current» → мастер-шаблон (протокол TCP — так строка использовалась
        /// генерацией до F134); имя «Из_редактора_&lt;дата&gt;»; основной шаблон назначается,
        /// если активного нет.</summary>
        private void MigrateLegacyMasterTemplate(string body)
        {
            var same = MasterTemplates.FirstOrDefault(t =>
                string.Equals((t.Body ?? "").Trim(), body.Trim(), StringComparison.Ordinal));
            if (same != null)
            {
                ClearInlineRow(ModbusBlockPlannerService.InlineTemplateName);
                _s.Log.Info($"F134: код редактора мастера совпал с шаблоном «{same.Name}» — " +
                            "легаси-строка очищена");
                TemplateMigrationNote = AppendNote(
                    TemplateMigrationNote.Length > 0 ? TemplateMigrationNote : null,
                    $"код мастер-шаблона уже есть в БД («{same.Name}») — легаси-строка очищена");
                return;
            }
            string name = UniqueTemplateName($"Из_редактора_{DateTime.Now:yyyyMMdd_HHmmss}",
                n => MasterTemplates.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase)));
            // F134: «активного TCP-шаблона не было» проверяем ДО сохранения и перечитывания
            // перечня: LoadMasterTemplateList → F125 уже подставил бы первый TCP-шаблон,
            // и перенесённый код никогда не стал бы основным.
            bool hadPrimary = MasterNameExists(Settings.MasterTcpTemplateName, "TCP");
            try
            {
                _s.ModbusBlocks.SaveMasterTemplate(name, body, "TCP", null);
                LoadMasterTemplateList();
                ClearInlineRow(ModbusBlockPlannerService.InlineTemplateName);
                if (!hadPrimary)
                {
                    Settings.MasterTcpTemplateName = name;
                    _s.ModbusBlocks.SaveSettings(Settings);
                }
                _s.Log.Info($"F134: код редактора мастера перенесён в шаблон «{name}» " +
                            "(SCADA_MASTER_TEMPLATES); SCADA_MB_TEMPLATE «current» очищена");
                TemplateMigrationNote = AppendNote(
                    TemplateMigrationNote.Length > 0 ? TemplateMigrationNote : null,
                    $"код мастер-шаблона из редактора перенесён в «{name}»" +
                    (hadPrimary ? " (основной TCP-шаблон не менялся)" : " и назначен основным (TCP)"));
            }
            catch (Exception ex)
            {
                _legacyMasterFallback = body;
                _s.Log.Warn($"F134: мастер-шаблон из редактора не перенесён ({ex.Message}) — " +
                            "тело используется как резервный источник (SCADA_MB_TEMPLATE «current»)");
            }
        }

        /// <summary>F134: «dataout» → data-шаблон (хранилище по виду тела: логика → ALGO,
        /// запись → DATAIN, чтение → DATAOUT); основной шаблон назначается, если активного нет.</summary>
        private void MigrateLegacyDataTemplate(string body)
        {
            string? sameName = AlgoTemplates.FirstOrDefault(t =>
                    string.Equals((t.Body ?? "").Trim(), body.Trim(), StringComparison.Ordinal))?.Name
                ?? DataOutTemplates.FirstOrDefault(t =>
                    string.Equals((t.Body ?? "").Trim(), body.Trim(), StringComparison.Ordinal))?.Name
                ?? DataInTemplates.FirstOrDefault(t =>
                    string.Equals((t.Body ?? "").Trim(), body.Trim(), StringComparison.Ordinal))?.Name;
            if (!string.IsNullOrWhiteSpace(sameName))
            {
                ClearInlineRow(ModbusBlockPlannerService.InlineDataOutTemplateName);
                _s.Log.Info($"F134: код редактора data совпал с шаблоном «{sameName}» — " +
                            "легаси-строка очищена");
                TemplateMigrationNote = AppendNote(
                    TemplateMigrationNote.Length > 0 ? TemplateMigrationNote : null,
                    $"код data-шаблона уже есть в БД («{sameName}») — легаси-строка очищена");
                return;
            }
            bool NameTaken(string n) =>
                AlgoTemplates.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase)) ||
                DataOutTemplates.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase)) ||
                DataInTemplates.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase));
            string name = UniqueTemplateName($"Из_редактора_data_{DateTime.Now:yyyyMMdd_HHmmss}", NameTaken);
            try
            {
                var kind = _s.Templates.Save(name, body); // F119: хранилище по виду тела
                LoadAlgoTemplateList();
                LoadDataOutTemplateList();
                LoadDataInTemplateList();
                ClearInlineRow(ModbusBlockPlannerService.InlineDataOutTemplateName);
                _s.Log.Info($"F134: код редактора data перенесён в шаблон «{name}» ({kind}); " +
                            "SCADA_MB_TEMPLATE «dataout» очищена");
                // F135: «основного» data-шаблона больше нет — перенос только сохраняет тело
                // в именованном шаблоне; правило «Typno → шаблон привязок» задаётся вручную
                TemplateMigrationNote = AppendNote(
                    TemplateMigrationNote.Length > 0 ? TemplateMigrationNote : null,
                    $"код data-шаблона из редактора перенесён в «{name}» ({kind}) — " +
                    "назначьте его правилом «Typno → шаблон привязок»");
            }
            catch (Exception ex)
            {
                _legacyDataFallback = body;
                _s.Log.Warn($"F134: data-шаблон из редактора не перенесён ({ex.Message}) — " +
                            "тело используется как резервный источник (SCADA_MB_TEMPLATE «dataout»)");
            }
        }

        /// <summary>F134: уникальное имя шаблона (суффикс _2, _3 … при совпадении).</summary>
        private static string UniqueTemplateName(string baseName, Func<string, bool> taken)
        {
            if (!taken(baseName)) return baseName;
            for (int i = 2; i < 1000; i++)
            {
                string candidate = $"{baseName}_{i}";
                if (!taken(candidate)) return candidate;
            }
            return $"{baseName}_{DateTime.Now:HHmmssfff}";
        }

        // ================== F16: именованные шаблоны привязок ==================

        /// <summary>F16: перечитать список сохранённых шаблонов (SCADA_DATAOUT_TEMPLATES)
        /// и список имён для колонки «Шаблон привязок» грида Typno.
        /// F26.1 (баг-fix): без Clear() — поштучная синхронизация. Reset-событие
        /// ObservableCollection у DataOutTemplateNames сбрасывает ItemsSource редактируемого
        /// ComboBox в гриде Typno; ComboBox затирал Text и TwoWay-привязкой обнулял
        /// MbTypnoMapRule.Template у всех правил — «Сохранить настройки» «слетало» привязки.</summary>
        private void LoadDataOutTemplateList()
        {
            try
            {
                // F116: редактируемый ComboBox в гриде Typno может временно очистить Text
                // при изменении ItemsSource. Запоминаем непустые Template правил и
                // восстанавливаем их после синхронизации списка.
                var typnoTemplates = TypnoRules
                    .Select(r => (Rule: r, Value: (r.Template ?? "").Trim()))
                    .Where(x => x.Value.Length > 0)
                    .ToList();
                var loaded = _s.ModbusBlocks.LoadDataOutTemplates();

                // 1) объектный список (ComboBox «сохранённые шаблоны»): удалить отсутствующие,
                //    обновить Body/путь у существующих (сопоставление по имени, IgnoreCase —
                //    как уникальность в БД), добавить новые. SelectedItem не сбрасывается.
                foreach (var gone in DataOutTemplates
                    .Where(old => !loaded.Any(t => string.Equals(t.Name, old.Name, StringComparison.OrdinalIgnoreCase)))
                    .ToList())
                    DataOutTemplates.Remove(gone);
                foreach (var t in loaded)
                {
                    var cur = DataOutTemplates.FirstOrDefault(
                        old => string.Equals(t.Name, old.Name, StringComparison.OrdinalIgnoreCase));
                    if (cur == null) DataOutTemplates.Add(t);
                    // F149: версия и время импорта тоже обновляем — раньше перечень
                    // «Data-шаблоны» показывал значения, прочитанные при открытии окна
                    else
                    {
                        cur.Id = t.Id; cur.Body = t.Body; cur.FilePath = t.FilePath; cur.Mode = t.Mode; // F119.9
                        cur.Version = t.Version; cur.SavedAt = t.SavedAt;
                    }
                }

                // 2) список имён для грида Typno: те же поштучные Add/Remove (без Clear).
                // F116: имена, на которые ссылаются правила Typno, нельзя удалять из
                // ItemsSource редактируемого ComboBox — иначе Text может очиститься и
                // «Сохранить настройки» запишет Template="" (пропадают сопоставления).
                var referencedTypnoTemplates = new HashSet<string>(
                    typnoTemplates.Select(x => x.Value),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var gone in DataOutTemplateNames
                    .Where(n => !loaded.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))
                             && !referencedTypnoTemplates.Contains(n))
                    .ToList())
                    DataOutTemplateNames.Remove(gone);
                foreach (var t in loaded)
                    if (!DataOutTemplateNames.Any(n => string.Equals(n, t.Name, StringComparison.OrdinalIgnoreCase)))
                        DataOutTemplateNames.Add(t.Name);
                // F116: оставить в списке имена из правил Typno, даже если шаблон ещё не
                // сохранён/не найден в SCADA_DATAOUT_TEMPLATES — ComboBox не должен терять Text.
                foreach (var name in referencedTypnoTemplates)
                    if (!DataOutTemplateNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                        DataOutTemplateNames.Add(name);

                // F116: ComboBox не должен «стереть» Template из-за обновления ItemsSource.
                RefreshDataTemplates(); // F31: объединённый перечень data-шаблонов
                foreach (var item in typnoTemplates)
                    if (string.IsNullOrWhiteSpace(item.Rule.Template))
                        item.Rule.Template = item.Value;
                LoadDataTemplateVars(); // F33 (этап 7): перечитать маппинг объектов
                LoadMasterObjectVars(); // F101
                InvalidateTemplateCache(); // F134: состав/тела data-шаблонов изменились
                RefreshActiveTemplateText();
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F16: ошибка чтения SCADA_DATAOUT_TEMPLATES: {msg}");
                StatusText = $"Ошибка чтения списка шаблонов привязок: {msg}";
            }
        }

        // ================== F119: логические шаблоны (SCADA_ALGO_TEMPLATES) ==================

        /// <summary>F119: перечитать логические шаблоны из SCADA_ALGO_TEMPLATES (единственное
        /// хранилище логики) + однократная миграция логических строк из data-таблиц.
        /// Перечень «Data-шаблоны»/маппинг объектов/Typno-правила получают логику отсюда.</summary>
        private void LoadAlgoTemplateList()
        {
            try
            {
                _s.AlgoTemplates.EnsureTables(); // F119: ALTER Version/SavedAt + миграция логики
                var migration = _s.AlgoTemplates.LastMigration;
                if (migration != null && migration.Changed)
                    _s.Log.Info($"{migration} (SCADA_ALGO_TEMPLATES)");
                if (migration != null && migration.Error.Length > 0)
                    _s.Log.Warn($"F119: миграция логических шаблонов не выполнена: {migration.Error}");

                var loaded = _s.AlgoTemplates.LoadTemplates();
                foreach (var gone in AlgoTemplates
                    .Where(old => !loaded.Any(t => string.Equals(t.Name, old.Name, StringComparison.OrdinalIgnoreCase)))
                    .ToList())
                    AlgoTemplates.Remove(gone);
                foreach (var t in loaded)
                {
                    var cur = AlgoTemplates.FirstOrDefault(old =>
                        string.Equals(t.Name, old.Name, StringComparison.OrdinalIgnoreCase));
                    if (cur == null) AlgoTemplates.Add(t);
                    else
                    {
                        cur.Id = t.Id; cur.Body = t.Body; cur.FilePath = t.FilePath;
                        cur.Version = t.Version; cur.SavedAt = t.SavedAt;
                        cur.Mode = t.Mode; // F119.9: режим шаблона должен обновляться в списке
                    }
                }
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F119: ошибка чтения SCADA_ALGO_TEMPLATES: {msg}");
                StatusText = $"Ошибка чтения логических шаблонов: {msg}";
            }
        }

        /// <summary>F81: тело выбранного data-шаблона для окна редактора кода
        /// (null — нет строки или тела в БД).</summary>
        public string? GetDataTemplateCode(MbDataTemplateRow? r)
        {
            if (r == null)
            {
                StatusText = "Выберите шаблон в перечне «Data-шаблоны».";
                return null;
            }
            string? body = r.IsWrite
                ? DataInTemplates.FirstOrDefault(t => string.Equals(t.Name, r.Name, StringComparison.OrdinalIgnoreCase))?.Body
                : r.IsLogic
                    ? (AlgoTemplates.FirstOrDefault(t => string.Equals(t.Name, r.Name, StringComparison.OrdinalIgnoreCase))?.Body
                       ?? DataOutTemplates.FirstOrDefault(t => string.Equals(t.Name, r.Name, StringComparison.OrdinalIgnoreCase))?.Body
                       ?? DataInTemplates.FirstOrDefault(t => string.Equals(t.Name, r.Name, StringComparison.OrdinalIgnoreCase))?.Body)
                    : DataOutTemplates.FirstOrDefault(t => string.Equals(t.Name, r.Name, StringComparison.OrdinalIgnoreCase))?.Body;
            if (body == null)
            {
                StatusText = $"Шаблон «{r.Name}» не найден в БД — обновите перечень.";
                return null;
            }
            return body;
        }

        /// <summary>F81: сохранить отредактированное тело data-шаблона в БД
        /// (Version +1, SavedAt; путь файла-источника не используется).</summary>
        public void SaveTemplateCode(MbDataTemplateRow? r, string text, string? newName = null, int? version = null)
        {
            if (r == null) return;
            try
            {
                string name = string.IsNullOrWhiteSpace(newName) ? r.Name : newName.Trim();
                // F129: при недопустимых символах XML — «Отменить сохранение» / «Заменить на \b»
                if (!TemplateXmlUi.ConfirmOrFix(name, ref text, out string fixNote))
                {
                    var rep = XmlTextGuard.Validate(text);
                    string why = rep.HasIssues ? rep.Message : "XML не разбирается";
                    _s.Log.Error($"F129: код шаблона «{name}» не сохранён — {why}");
                    StatusText = $"Шаблон «{name}» НЕ сохранён: {why}.";
                    return;
                }
                if (fixNote.Length > 0) _s.Log.Warn($"F129: шаблон «{name}»: {fixNote}");
                // F119: хранилище выбирается по ТЕЛУ (логика → SCADA_ALGO_TEMPLATES,
                // «.DataIn[» → DATAIN, «.DataOut[» → DATAOUT) — прежняя эвристика по виду
                // строки перечня убрана, логика в data-таблицы больше не попадает
                var kind = r.IsWrite
                    ? _s.ModbusBlocks.SaveDataInTemplate(name, text, null, version)
                    : _s.ModbusBlocks.SaveDataOutTemplate(name, text, null, version);
                // F149: тело заменено — из маппинга объектов убираем строки исчезнувших
                // объектов (совпавшие по имени сохраняют колонку/литерал/режим)
                int removedVars = PruneTemplateVarsForBody(name, text, kind, out string parseError);
                if (parseError.Length > 0)
                    _s.Log.Warn($"F149: «{name}» — объекты нового тела не разобраны ({parseError}); " +
                                "маппинг объектов не чистился");
                LoadAlgoTemplateList();
                LoadDataOutTemplateList();
                LoadDataInTemplateList();
                FillDataTemplateVarsCore(true); // F149: объекты нового тела — без модальных окон
                DataTemplateVarsView?.Refresh();
                string expectedKind = kind switch
                {
                    ScadaDataOutXmlService.TemplateKind.Logic => "логика",
                    ScadaDataOutXmlService.TemplateKind.Write => "запись",
                    ScadaDataOutXmlService.TemplateKind.Read => "чтение",
                    _ => r.Kind
                };
                SelectedDataTemplate = DataTemplates.FirstOrDefault(x =>
                    string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.Kind == expectedKind);
                // F134: после правки тела кэш сбрасывается — генерация сразу видит новое тело
                InvalidateTemplateCache();
                RefreshActiveTemplateText();
                string where = kind switch
                {
                    ScadaDataOutXmlService.TemplateKind.Logic => "SCADA_ALGO_TEMPLATES",
                    ScadaDataOutXmlService.TemplateKind.Write => "SCADA_DATAIN_TEMPLATES",
                    _ => "SCADA_DATAOUT_TEMPLATES"
                };
                _s.Log.Info($"F81/F119: код шаблона «{r.Name}» сохранён в БД ({where})");
                StatusText = (kind == ScadaDataOutXmlService.TemplateKind.Logic
                    ? $"Логический шаблон «{r.Name}» сохранён в SCADA_ALGO_TEMPLATES (в data-шаблоны не пишется)."
                    : $"Шаблон «{r.Name}» сохранён в {where} (версия обновлена).")
                    + (removedVars > 0
                        ? $" Из маппинга объектов удалено {removedVars}: таких объектов нет в новом теле."
                        : "")
                    + (fixNote.Length > 0 ? $" {fixNote}." : "");
            }
            catch (TemplateXmlException txe)
            {
                // F129: шлюз записи отклонил тело — показываем отчёт с примером
                TemplateXmlUi.ShowError(r.Name, txe);
                _s.Log.Error($"F129: шаблон «{r.Name}» не записан в БД: {txe.Report.Message}");
                StatusText = $"Шаблон «{r.Name}» НЕ сохранён: {txe.Report.Message}";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F81: ошибка сохранения кода шаблона: {msg}");
                StatusText = $"Ошибка сохранения шаблона: {msg}";
            }
        }

        /// <summary>F81: тело выбранного мастер-шаблона для окна редактора кода.</summary>
        public string? GetMasterTemplateCode()
        {
            var t = SelectedMasterTemplate;
            if (t == null)
            {
                StatusText = "Выберите мастер-шаблон в перечне.";
                return null;
            }
            return t.Body ?? "";
        }

        /// <summary>F81: сохранить отредактированный код мастер-шаблона в БД
        /// (Version +1, SavedAt; Protocol сохраняется).</summary>
        public void SaveMasterTemplateCode(string text, string? newName = null, int? version = null)
        {
            var t = SelectedMasterTemplate;
            if (t == null) return;
            try
            {
                string name = string.IsNullOrWhiteSpace(newName) ? t.Name : newName.Trim();
                // F129: недопустимые символы XML — «Отменить сохранение» / «Заменить на \b»
                if (!TemplateXmlUi.ConfirmOrFix(name, ref text, out string fixNote))
                {
                    var rep = XmlTextGuard.Validate(text);
                    string why = rep.HasIssues ? rep.Message : "XML не разбирается";
                    _s.Log.Error($"F129: код мастер-шаблона «{name}» не сохранён — {why}");
                    StatusText = $"Мастер-шаблон «{name}» НЕ сохранён: {why}.";
                    return;
                }
                if (fixNote.Length > 0) _s.Log.Warn($"F129: мастер-шаблон «{name}»: {fixNote}");
                _s.ModbusBlocks.SaveMasterTemplate(name, text, t.Protocol, null, version);
                LoadMasterTemplateList();
                SelectedMasterTemplate = MasterTemplates.FirstOrDefault(x =>
                    string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                // F134: тело активного шаблона берётся из БД — после правки кэш сбрасывается,
                // иначе превью/экспорт работали бы по старому телу
                InvalidateTemplateCache();
                CheckMasterTemplate();
                RefreshActiveTemplateText();

                _s.Log.Info($"F81: код мастер-шаблона «{t.Name}» сохранён в БД");
                StatusText = $"Мастер-шаблон «{t.Name}» сохранён в БД (версия обновлена)."
                             + (fixNote.Length > 0 ? $" {fixNote}." : "");
            }
            catch (TemplateXmlException txe)
            {
                TemplateXmlUi.ShowError(t.Name, txe);
                _s.Log.Error($"F129: мастер-шаблон «{t.Name}» не записан в БД: {txe.Report.Message}");
                StatusText = $"Мастер-шаблон «{t.Name}» НЕ сохранён: {txe.Report.Message}";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F81: ошибка сохранения кода мастер-шаблона: {msg}");
                StatusText = $"Ошибка сохранения мастер-шаблона: {msg}";
            }
        }

        /// <summary>F119.2/F135: удалённый шаблон не должен «воскресать» — сбрасываем разобранные
        /// тела и обновляем подписи (основного data-шаблона больше нет: правило Typno, которое
        /// ссылалось на удалённое имя, при генерации даст предупреждение F33/F135).</summary>
        private void ForgetDeletedTemplate(string name)
        {
            InvalidateTemplateCache();
            RefreshActiveTemplateText();
            _s.Log.Info($"F119.2: шаблон «{name}» удалён — разобранные тела сброшены; " +
                        "правила Typno, ссылавшиеся на него, нужно обновить");
        }



        // ================== Планирование/экспорт/привязки ==================

        /// <summary>F13: построить превью пакетов по текущему шаблону, настройкам и правилам.</summary>
        /// <summary>F126: минимальная достаточность данных для Modbus — какие обязательные поля
        /// пусты/некорректны (M_PlcTag, M_Typno, M_FuncCode, M_Address, M_SlaveIdMain/IP).</summary>
        public static List<(string Field, int Count)> MissingModbusFields(IEnumerable<IoPoint> points)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Add(string f) => counts[f] = counts.TryGetValue(f, out var n) ? n + 1 : 1;
            foreach (var p in points)
            {
                var mb = p.Modbus;
                if (mb == null || string.IsNullOrWhiteSpace(mb.PlcTag)) { Add("M_PlcTag"); continue; }
                if (string.IsNullOrWhiteSpace(mb.MTypno)) Add("M_Typno");
                if (ModbusBlockPlannerService.NormalizeFuncCode(mb.FuncCode) == null) Add("M_FuncCode");
                if (ModbusBlockPlannerService.ParseAddress(mb.Address) == null) Add("M_Address");
                var ep = ModbusBlockPlannerService.ResolveEndpointParts(mb.IpMain, mb.IpMaskMain, mb.IpPortMain, mb.SlaveIdMain);
                if (ModbusBlockPlannerService.ParseEndpoint(ep.Ip, ep.Port, 502) == null) Add("M_SlaveIdMain (IP)");
            }
            return counts.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value)).ToList();
        }

        /// <summary>F126: текст статуса, когда ни один пакет не сформирован.</summary>
        public static string BuildMissingFieldsMessage(
            IReadOnlyList<(string Field, int Count)> missing, int totalPoints)
        {
            if (missing.Count == 0)
                return $"Пакеты не сформированы ({totalPoints} точек): обязательные поля заполнены — проверьте правила станций и фильтры превью.";
            return "Пакеты не сформированы — не заполнены обязательные поля: " +
                string.Join("; ", missing.Select(m => $"{m.Field} — {m.Count}")) +
                ". Заполните перечисленные поля и повторите превью.";
        }

        private void Build()
        {
            var swPerf = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                CheckMasterTemplate(); // F134: тело активного шаблона — всегда из БД (кэш не «залипает»)
                if (_template == null || !_template.Valid)
                {
                    StatusText = $"Превью не построено: {_template?.Error ?? "шаблон не загружен"}.";
                    return;
                }
                var swStage = System.Diagnostics.Stopwatch.StartNew();
                var points = _s.Repo.GetAll();
                _s.Log.Info($"F45 PERF: Build/Repo.GetAll ({points.Count} точек) — {swStage.ElapsedMilliseconds} мс");
                swStage.Restart();
                var rules = SlaveRules.Where(r => !string.IsNullOrWhiteSpace(r.Station)).ToList();
                // F33 (этап 6): размеры переменных правил Typno (Size) — приоритет над
                // M_DataType в ширине пакета (бит/8/16bit → 1 регистр, 32 → 2, 64 → 4)
                var sizeByTypno = new System.Collections.Generic.Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var r in TypnoRules)
                    if (r.Typno.Trim().Length > 0 && !sizeByTypno.ContainsKey(r.Typno.Trim()))
                        sizeByTypno[r.Typno.Trim()] = MbTypnoMapRule.NormalizeSize(r.Size);
                var result = _s.ModbusBlocks.BuildPlan(points, Settings, rules, _template.MasterNameBase, sizeByTypno);
                _s.Log.Info($"F45 PERF: Build/BuildPlan ({result.Packets.Count} пакетов) — {swStage.ElapsedMilliseconds} мс");
                foreach (var w in result.Warnings) _s.Log.Warn(w); // F69: предупреждения в журнал
                SetNameWarnings(result.Warnings); // F69: красный блок «ИМЯ:»
                swStage.Restart();
                _built = result;
                // F45: батч-заполнение одним событием Reset вместо N CollectionChanged
                Preview.Clear();
                Preview.AddRange(result.Packets);
                RefreshPreviewPackets(); // F61: превью = пакеты Generate-станций + привязки внизу
                _s.Log.Info($"F45 PERF: Build/заполнение превью ({Preview.Count} пакетов, " +
                            $"{BindingsPreview.Count} привязок) — {swStage.ElapsedMilliseconds} мс");
                RefreshStationPacketsHint(); // F53: подсказка «Генерить станций X из Y» + пакетов
                StatsText = $"Пакетов (блоков мастера): {result.Packets.Count} " +
                            $"(в т.ч. резервных reserve: {result.ReservePackets}); " + // F68
                            $"привязок DataOut: {BindingsPreview.Count}; " +
                            $"точек в пакетах: {result.TotalPoints} из {result.WithAddressing} с адресацией; " +

                            $"дублей адресации (одна точка): {result.DedupedSignals}; " +
                            $"пропущено: без адресации {result.SkippedNoAddressing}, " +
                            $"без Typno {result.SkippedNoTypno}, " +
                            $"запись {result.SkippedWrite}, адрес {result.SkippedBadAddress}, " +
                            $"IP {result.SkippedBadEndpoint}, функция {result.SkippedBadFunc}; " +
                            $"Typno без маппинга: {CountUnmappedTypno(result)} (F33: привязки пропускаются); " +
                            $"предупреждений: {result.Warnings.Count}";
                // F98/F135: какой data-шаблон подходит и его версия — подпись строится по
                // правилам «Typno → шаблон привязок» (основного шаблона больше нет)
                DataTemplatesText = BuildDataTemplatesText(CollectPlanTypnos(result),
                    TypnoRules, DataOutTemplates,
                    "шаблоны по правилам Typno (SCADA_TYPNO_MAP)", AlgoTemplates, DataInTemplates);
                if (result.Packets.Count > 0)
                    StatusText = "Превью построено. Кнопки: «Записать привязки в IO_LIST», «Сформировать XML...».";
                else
                {
                    var missing126 = MissingModbusFields(points);
                    StatusText = BuildMissingFieldsMessage(missing126, points.Count);
                    _s.Log.Warn("F126: " + StatusText);
                }
                _s.Log.Info($"F45 PERF: Build (итого) — {swPerf.ElapsedMilliseconds} мс");
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F13: ошибка планирования: {msg}");
                StatusText = $"Ошибка планирования: {msg}";
            }
        }

        /// <summary>F53: подписка на правило станции — обновление подсказки при переключении
        /// галочки «Генерировать» (Generate — INPC, TwoWay-привязка пишет напрямую).</summary>
        private void HookStationRule(MbSlaveIdRule r)
        {
            r.PropertyChanged -= OnStationRuleChanged;
            r.PropertyChanged += OnStationRuleChanged;
        }

        /// <summary>F53: изменение правила станции → пересчёт подсказки; галочка
        /// «Генерировать» дополнительно пересобирает превью пакетов (F61).</summary>
        private void OnStationRuleChanged(object? sender,
            System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MbSlaveIdRule.Generate))
            {
                UpdateStationsHint();
                RefreshPreviewPackets(); // F61: фильтр превью — по галочкам станций
            }
        }

        /// <summary>F61: правка Контроллера/Станции у ВЫБРАННОГО правила (INPC) — пересборка
        /// превью пакетов (ключи правила участвуют в FilterPacketsByStationRules).</summary>
        private void OnSelectedRuleChanged(object? sender,
            System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MbSlaveIdRule.Station) or nameof(MbSlaveIdRule.Controller))
                RefreshPreviewPackets();
        }

        /// <summary>F53: нумерация строк перечня станций (колонка «№» грида).</summary>
        private void RenumberSlaveRules()
        {
            for (int i = 0; i < SlaveRules.Count; i++) SlaveRules[i].No = i + 1;
        }

        /// <summary>F53: «Выбрать все»/«Снять все» — галочки «Генерировать» перечня станций
        /// (SCADA_MB_SLAVE_RULES; кнопки в тулбаре грида станций).</summary>
        private void SetAllStations(bool selected)
        {
            foreach (var r in SlaveRules) r.Generate = selected;
            UpdateStationsHint();
            RefreshPreviewPackets(); // F61: массовые галочки пересобирают превью пакетов
        }

        /// <summary>F53: подсказка «генерить станций: X из Y» по галочкам перечня станций.</summary>
        private void UpdateStationsHint()
        {
            int sel = SlaveRules.Count(r => r.Generate);
            StationsHint = SlaveRules.Count > 0
                ? $"Генерить станций: {sel} из {SlaveRules.Count}" +
                  (_built != null ? $"; пакетов в плане: {_built.Packets.Count}" : "")
                : "Правила станций не заданы — генерятся все станции плана.";
        }

        /// <summary>F53: обновить подсказку после построения превью.</summary>
        private void RefreshStationPacketsHint() => UpdateStationsHint();

        /// <summary>F61: превью = пакеты станций с включённой галочкой «Генерировать»
        /// (FilterPacketsByStationRules: точный ключ «Контроллер|Станция», затем
        /// универсальный; станции без правил — генерятся). Выбор пакета сбрасывается,
        /// привязки внизу — все привязки пакетов превью. Пересборка — на «Построить
        /// превью», переключении галочек/кнопок станций, смене/правке правила (F61).</summary>
        private void RefreshPreviewPackets()
        {
            PreviewPackets.Clear();
            Set(ref _selectedPreviewPacket, null, nameof(SelectedPreviewPacket));
            if (_built == null) { BindingsPreview.Clear(); return; }
            var packets = ModbusBlockPlannerService.FilterPacketsByStationRules(
                _built.Packets, SlaveRules);
            PreviewPackets.AddRange(packets);
            RefreshBindingsView(); // F61: привязки без выбора — всех пакетов превью
            _s.Log.Info($"F61: превью — пакетов {PreviewPackets.Count} из {_built.Packets.Count}, " +
                        $"привязок {BindingsPreview.Count}");
        }

        /// <summary>F61: «Таблица data привязок из IO List» (мастер-detail) — привязки выбранного
        /// пакета превью; выбора нет — все привязки пакетов, отображённых в превью.</summary>
        private void RefreshBindingsView()
        {
            BindingsPreview.Clear();
            if (_built == null) return;
            System.Collections.Generic.IEnumerable<MbBinding> binds = SelectedPreviewPacket != null
                ? SelectedPreviewPacket.Bindings
                : PreviewPackets.SelectMany(p => p.Bindings);
            BindingsPreview.AddRange(binds);
        }

        /// <summary>F53: пакеты плана без станций, отключённых галочкой «Генерировать»
        /// (ModbusBlockPlannerService.FilterPacketsByStationRules: точный ключ
        /// «Контроллер|Станция», затем универсальный «Станция»); все станции отключены —
        /// null (ошибка экспорта/записи привязок).</summary>
        private List<MbPacketPlan>? SelectedStationPackets()
        {
            if (_built == null) return null;
            var filtered = ModbusBlockPlannerService.FilterPacketsByStationRules(
                _built.Packets, SlaveRules);
            if (filtered.Count == 0 && _built.Packets.Count > 0) return null;
            return filtered;
        }

        /// <summary>F28: копия плана с пакетами только выбранных станций (для WriteBindings/экспорта);
        /// счётчики и предупреждения переносятся как есть.</summary>
        private MbPlanResult? FilteredPlan()
        {
            var packets = SelectedStationPackets();
            if (packets == null) return null;
            var plan = new MbPlanResult
            {
                WithAddressing = _built!.WithAddressing,
                SkippedNoAddressing = _built.SkippedNoAddressing,
                SkippedWrite = _built.SkippedWrite,
                SkippedBadAddress = _built.SkippedBadAddress,
                SkippedBadEndpoint = _built.SkippedBadEndpoint,
                SkippedBadFunc = _built.SkippedBadFunc,
                SkippedNoTypno = _built.SkippedNoTypno
            };
            foreach (var p in packets) plan.Packets.Add(p);
            plan.Warnings.AddRange(_built.Warnings);
            return plan;
        }

        /// <summary>F13/F71: «Записать привязки в IO_LIST» — M_BusBlock/M_BusDataOut и
        /// M_BusBlockRes/M_BusDataOutRes (резервная пара, F68) по плану
        /// (MessageBox со счётчиками, аудит Update).</summary>
        private void WriteBindingsToDb()
        {
            if (_built == null) return;
            try
            {
                // F28: привязки пишутся только для выбранных станций (иначе M_BusBlock
                // заполнится у станций, которые не генерились)
                var plan = FilteredPlan();
                if (plan == null)
                {
                    StatusText = "Запись привязок невозможна: сняты все галочки «Генерировать» в перечне станций.";
                    return;
                }
                var r = _s.ModbusBlocks.WriteBindings(plan, _s.Repo);
                _s.Log.Info($"F13: {r.Summary}");
                foreach (var e in r.Errors) _s.Log.Warn(e);
                foreach (var w in r.Warnings) _s.Log.Warn(w); // п.8
                string msg8 = r.Summary;
                if (r.Warnings.Count > 0) msg8 += "\n\n" + string.Join("\n", r.Warnings.Take(10));
                if (r.Errors.Count > 0) msg8 += "\n\n" + string.Join("\n", r.Errors.Take(10));
                System.Windows.MessageBox.Show(
                    msg8,
                    "Привязки Modbus (IO_LIST)",
                    System.Windows.MessageBoxButton.OK,
                    (r.Errors.Count > 0 || r.Warnings.Count > 0) ? System.Windows.MessageBoxImage.Warning : System.Windows.MessageBoxImage.Information);
                StatusText = r.Summary;
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F13: ошибка записи привязок: {msg}");
                StatusText = $"Ошибка записи привязок: {msg}";
            }
        }

        /// <summary>F13: экспорт BufScadaPOUS + файла привязок (рядом, «{имя}_bindings.xml»).</summary>
        private void Export()
        {
            if (Preview.Count == 0 || _built == null) return;
            try
            {
                CheckMasterTemplate(); // F134: тело активного шаблона — всегда из БД (кэш не «залипает»)
                if (_templateText == null || _template == null || !_template.Valid)
                {
                    StatusText = $"Экспорт невозможен: {_template?.Error ?? "шаблон не загружен"}.";
                    return;
                }
                // F37: split-режим (по умолчанию) — диалог ПАПКИ и файлы «Контроллер_Станция…»;
                // сводный режим — исторический SaveFileDialog (один PousXml + _bindings рядом)
                string? splitDir = null;
                string? outFile = null;
                if (Settings.SplitByControllerStation)
                {
                    var fdlg = new Microsoft.Win32.OpenFolderDialog
                    {
                        Title = "F37: папка для файлов экспорта (Контроллер_Станция[_Typno]_№)"
                    };
                    if (fdlg.ShowDialog() != true) return;
                    splitDir = fdlg.FolderName;
                }
                else
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog
                    {
                        Filter = "XML (*.xml)|*.xml|Все файлы (*.*)|*.*",
                        FileName = $"{_template.MasterNameBase}_{DateTime.Now:yyyyMMdd_HHmmss}.xml"
                    };
                    if (dlg.ShowDialog() != true) return;
                    outFile = dlg.FileName;
                }

                // F53: экспорт только станций с галочкой «Генерировать» (перечень правил)
                var packets = SelectedStationPackets();
                if (packets == null)
                {
                    StatusText = "Экспорт невозможен: сняты все галочки «Генерировать» в перечне станций.";
                    return;
                }
                int stationsTotal = SlaveRules.Count;
                int stSel = SlaveRules.Count(r => r.Generate); // F53

                // F22: пакеты разделяются по протоколу станции (SCADA_MB_SLAVE_RULES.Protocol):
                // RTU-пакеты генерируются по шаблону SCADA_MASTER_TEMPLATES (MasterRtuTemplateName),
                // без него — пропускаются с предупреждением (все warnings — в журнал ниже)
                string? rtuText = ResolveRtuTemplateText(); // F22/F137: единый источник тела RTU-шаблона
                // F133: F29 отменён — мастер-шаблон больше НЕ выбирается по станции
                // (SCADA_MB_SLAVE_RULES.MasterTemplate): он задаётся по Typno (F123, M_Typno),
                // иначе по протоколу станции (F125). Колонка осталась в БД (данные не теряем),
                // но на генерацию не влияет — предупреждение, если значения ещё заполнены.
                var legacyStationTpl = SlaveRules
                    .Where(r => !string.IsNullOrWhiteSpace(r.MasterTemplate))
                    .Select(r => (r.Station ?? "").Trim())
                    .Where(s => s.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (legacyStationTpl.Count > 0)
                    _s.Log.Warn("F133: мастер-шаблон по станции больше не используется " +
                        $"(станции: {string.Join(", ", legacyStationTpl)}) — шаблон берётся по Typno " +
                        "(SCADA_TYPNO_MAP.MasterTemplate) или по протоколу станции");
                var templateByStation = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                // F123: мастер-шаблон Modbus-блока по Typno (SCADA_TYPNO_MAP.MasterTemplate):
                // у пакета — по Typno его привязок; иначе шаблон протокола TCP/RTU (F125)
                var masterTplWarns123 = new List<string>();
                var masterBodies123 = MasterTemplates
                    .Where(t => !string.IsNullOrWhiteSpace(t.Name) && !string.IsNullOrWhiteSpace(t.Body))
                    .GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Body, StringComparer.OrdinalIgnoreCase);
                var bodyByTypno123 = MasterTemplateByTypno(TypnoRules, masterBodies123, masterTplWarns123);
                var templateByPacket123 = MasterTemplateByPacket(packets, bodyByTypno123, masterTplWarns123);
                foreach (var w in masterTplWarns123.Distinct()) _s.Log.Warn(w);

                // F37: раздельный экспорт — файлы по (Controller, Station) в выбранную папку
                if (splitDir != null)
                {
                    ExportSplit(packets, splitDir, templateByStation, rtuText, templateByPacket123);
                MarkGenerated(packets);
                    return;
                }

                // F14/F16/F33/F37: карты Typno/шаблонов/dataVars — общий хелпер
                // (тот же набор использует split-экспорт ExportSplit);
                // F38: dataVars нужен и WriteProtocolSplit — тексты примитивов [TEXT]
                var (typnoMap, namedTemplates, dataInTemplates, dataVars) = BuildDataMaps();
                var masterObjMap = BuildMasterObjMap(); // F101
                // F119.7: логика — отдельный проход по записям IO_LIST (без адресов Modbus)
                var modbusMap = ModbusOnlyTypnoMap(typnoMap);
                var logicWarnings = new List<string>();

                var gen = _s.ModbusBlocksXml.WriteProtocolSplit(
                    packets, templateByStation, _templateText!, rtuText, Settings,
                    dataVars, "", masterObjMap, templateByPacket123); // F135: основного data-шаблона нет
                foreach (var w in gen.Warnings) _s.Log.Warn(w);
                var nameWarns = new List<string>(gen.Warnings); // F69: красный блок «ИМЯ:»
                File.WriteAllText(outFile!, gen.PousXml, new System.Text.UTF8Encoding(true));
                string dir = Path.GetDirectoryName(outFile!) ?? "";
                string baseName = Path.GetFileNameWithoutExtension(outFile!);
                string bindingsPath = Path.Combine(dir, baseName + "_bindings.xml");

                // F13.1/F135: привязки строятся по цепочкам шаблонов ТОЛЬКО из правил
                // «Typno → шаблон привязок» (SCADA_TYPNO_MAP); нет правил/шаблона — исторический
                // простой файл привязок из Write + предупреждение (привязки без шаблона)
                string bindingsXml = gen.BindingsXml;
                bool fromTemplate = false;
                string? ruleTplText = FirstRuleTemplateText(namedTemplates);
                if (ruleTplText != null)
                {
                    var warnings = new System.Collections.Generic.List<string>();
                    bindingsXml = _dataOut.WriteMulti(packets, ruleTplText,
                        gen.MasterMeta, Settings, warnings, modbusMap, namedTemplates, dataInTemplates,
                        dataVars, "",                        // F135: основного шаблона нет — маппинг по имени шаблона правила
                        _template?.MasterNameBase,      // F69: main-токен подмены имён
                        _template?.ReserveTokenBase,    // F70: резервный токен (2-й мастер)
                        allowDefaultTemplate: false);   // F135: правило без шаблона не клонирует цепочку
                    fromTemplate = true;
                    foreach (var w in warnings) _s.Log.Warn(w);
                    nameWarns.AddRange(warnings);
                }
                else
                {
                    _s.Log.Warn("F135: нет ни одного правила «Typno → шаблон привязок» — " +
                                "привязки сформированы простыми (без шаблона)");
                    StatusText = "Привязки сформированы БЕЗ шаблона: в «Сопоставление Typno» " +
                                 "не задан ни один шаблон привязок.";
                }
                SetNameWarnings(nameWarns); // F69: красный блок «ИМЯ:»
                File.WriteAllText(bindingsPath, bindingsXml, new System.Text.UTF8Encoding(true));
                MarkGenerated(packets);
                // F143: файлы последнего экспорта (сводный режим) — для аудита карточек
                _lastExportFiles.Clear();
                _lastExportFiles.Add(outFile!);
                _lastExportFiles.Add(bindingsPath);
                // F119.7: файлы логики по записям IO_LIST (адрес Modbus не важен)
                var logicSettings = Settings.Clone();
                int logicSeq = 0;
                int logicFiles = ExportLogicFiles(dir, baseName, typnoMap, namedTemplates, dataVars,
                    ref logicSeq, ref logicSettings, _lastExportFiles, logicWarnings);
                foreach (var w in logicWarnings) _s.Log.Warn(w);
                nameWarns.AddRange(logicWarnings);
                _s.Log.Info($"F13: XML сформирован: {outFile} + привязки {bindingsPath} " +
                            $"(станций: {stSel}/{stationsTotal}, пакетов: {packets.Count}, привязок: {BindingsPreview.Count}, " +
                            (fromTemplate ? "шаблон привязок Data_Out)" : "простые привязки)") +
                            (logicFiles > 0 ? $"; файлов логики: {logicFiles}" : ""));
                StatusText = $"Файлы сформированы: {outFile} и {bindingsPath} " +
                             $"(станций {stSel}/{stationsTotal}, пакетов {packets.Count}, " +
                             (fromTemplate ? "цепочки из шаблона привязок)." : "простые привязки).") +
                             (logicFiles > 0 ? $" Логика по записям IO_LIST: файлов {logicFiles}." : "");
                if (gen.Warnings.Count > 0)
                    StatusText += $" Предупреждений: {gen.Warnings.Count} — подробности в журнале.";
            }
            catch (Exception ex)
            {
                _s.Log.Error($"F13: ошибка экспорта XML: {ex.Message}");
                StatusText = $"Ошибка экспорта: {ex.Message}";
            }
        }

        // ================== F137: предпросмотр POU по строке превью ==================

        /// <summary>F137: «Предпросмотр POU» из контекстного меню таблицы пакетов и таблицы
        /// data-привязок — генерация ПО КЛИКУ, без записи в БД/файлы: тот же XML, что уйдёт
        /// в файл при экспорте (мастер — WriteProtocolSplit, data — WriteMulti по правилам
        /// Typno, allowDefaultTemplate: false). Значения подставлены: входы мастера — из
        /// строки плана; объекты data-шаблона — из колонок IO_LIST привязки (F35); имена
        /// POU/блоков — по настройкам (F17/F69/F70). Снимок в БД не нужен: все входы
        /// (шаблоны, правила Typno, маппинги, настройки, строка плана) — актуальные.</summary>
        public MbPreviewResult BuildPreview(MbPreviewKind kind, MbPacketPlan? packet, MbBinding? binding = null)
        {
            string title = binding != null
                ? MbPreviewScope.TitleForBinding(binding)
                : packet != null ? MbPreviewScope.TitleForPacket(packet) : "строка не выбрана";
            if (_built == null)
                return MbPreviewResult.Fail(kind, title, "План не построен — нажмите «Построить превью».");
            if (binding == null && packet == null)
                return MbPreviewResult.Fail(kind, title, "Не выбрана строка превью (пакет или привязка).");
            try
            {
                CheckMasterTemplate(); // F134: тело активного шаблона — всегда из БД
                if (_templateText == null || _template == null || !_template.Valid)
                    return MbPreviewResult.Fail(kind, title,
                        "Мастер-шаблон не загружен: " + (_template?.Error ?? "не выбран"));

                var allPackets = _built.Packets;
                var selectedPacket = packet ?? binding!.Packet;
                var mainPacket = MbPreviewScope.MainPacketOf(selectedPacket, allPackets) ?? selectedPacket;
                // мастер-блок показываем для ВЫБРАННОГО пакета (reserve — тоже: у него свой
                // IP/имя); data-цепочки — всегда от main-пакета (F68), для привязки — от
                // пакета, зауженного до одной этой привязки
                var masterTarget = selectedPacket ?? mainPacket;
                if (masterTarget == null)
                    return MbPreviewResult.Fail(kind, title, "У строки нет пакета плана — постройте превью заново.");
                var dataPacket = binding != null
                    ? MbPreviewScope.ScopeToBinding(binding, allPackets)
                    : mainPacket;

                var (typnoMap, namedTemplates, dataInTemplates, dataVars) = BuildDataMaps();
                var masterObjMap = BuildMasterObjMap(); // F101
                var byStation = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? rtuText = ResolveRtuTemplateText(); // F22
                var tplWarns = new List<string>();
                var bodies = MasterTemplates
                    .Where(t => !string.IsNullOrWhiteSpace(t.Name) && !string.IsNullOrWhiteSpace(t.Body))
                    .GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Body, StringComparer.OrdinalIgnoreCase);
                var bodyByTypno = MasterTemplateByTypno(TypnoRules, bodies, tplWarns); // F123

                var oneMaster = new List<MbPacketPlan> { masterTarget };
                var byPacketMaster = MasterTemplateByPacket(oneMaster, bodyByTypno, tplWarns);
                var masterGen = _s.ModbusBlocksXml.WriteProtocolSplit(oneMaster, byStation,
                    _templateText!, rtuText, Settings, dataVars, "", masterObjMap, byPacketMaster);

                string tplName = TemplateNameForBody(
                    byPacketMaster.TryGetValue(masterTarget, out var masterBody) ? masterBody : null);
                title = binding != null
                    ? MbPreviewScope.TitleForBinding(binding, tplName)
                    : MbPreviewScope.TitleForPacket(masterTarget, tplName);
                string summary = binding != null
                    ? MbPreviewScope.SummaryForBinding(binding, tplName)
                    : MbPreviewScope.SummaryForPacket(masterTarget, tplName);
                var warns = new List<string>(masterGen.Warnings);
                warns.AddRange(tplWarns);

                // —— data-цепочки: по правилам Typno (allowDefaultTemplate: false, F135) ——
                string dataXml = "";
                if (kind != MbPreviewKind.Master)
                {
                    var oneData = new List<MbPacketPlan> { dataPacket! };
                    // мастер-часть нужна ради MasterMeta (cardId/IV мастеров) и простых
                    // привязок; для зауженного пакета привязки — отдельный проход
                    ScadaTemplateXmlService.GeneratedXml dataGen;
                    if (ReferenceEquals(dataPacket, masterTarget)) dataGen = masterGen;
                    else
                    {
                        var byPacketData = MasterTemplateByPacket(oneData, bodyByTypno, tplWarns);
                        dataGen = _s.ModbusBlocksXml.WriteProtocolSplit(oneData, byStation,
                            _templateText!, rtuText, Settings, dataVars, "", masterObjMap, byPacketData);
                        warns.AddRange(dataGen.Warnings);
                    }
                    string? ruleTplText = FirstRuleTemplateText(namedTemplates);
                    if (ruleTplText != null)
                        dataXml = _dataOut.WriteMulti(oneData, ruleTplText, dataGen.MasterMeta, Settings,
                            warns, ModbusOnlyTypnoMap(typnoMap), namedTemplates, dataInTemplates, dataVars,
                            "",                                 // F135: основного data-шаблона нет
                            _template?.MasterNameBase,          // F69: main-токен имён объектов
                            _template?.ReserveTokenBase,        // F70: резервный токен (2-й мастер)
                            allowDefaultTemplate: false);       // F135: правило без шаблона — без цепочки
                    else
                    {
                        // F135: нет ни одного правила «Typno → шаблон привязок» — привязки простые
                        dataXml = dataGen.BindingsXml;
                        warns.Add("F135: нет ни одного правила «Typno → шаблон привязок» — " +
                                  "привязки построены простыми (без шаблона)");
                    }
                }

                string xml;
                switch (kind)
                {
                    case MbPreviewKind.Master:
                        xml = masterGen.PousXml;
                        break;
                    case MbPreviewKind.Data:
                        xml = dataXml;
                        break;
                    default:
                        // «мастер + data»: один документ — как после импорта обоих файлов
                        xml = string.Equals(dataXml, masterGen.PousXml, StringComparison.Ordinal)
                            ? masterGen.PousXml
                            : _s.ModbusBlocksXml.Merge(masterGen,
                                new ScadaTemplateXmlService.GeneratedXml { PousXml = dataXml }).PousXml;
                        break;
                }
                if (xml.Length == 0)
                    return MbPreviewResult.Fail(kind, title,
                        "Генерация вернула пустой XML — проверьте мастер-шаблон и правила Typno.");

                if (kind != MbPreviewKind.Master && binding == null)
                    summary += " · data-цепочки всего пакета (как сводный файл привязок)";
                summary += $" · ID условные (Base T11 {Settings.BaseT11Id}, card {Settings.BaseCardId})";

                var result = new MbPreviewResult { Kind = kind, Title = title, Xml = xml, Summary = summary };
                result.AddWarnings(warns.Distinct(StringComparer.Ordinal));
                _s.Log.Info($"F137: предпросмотр {MbPreviewResult.KindLabel(kind)} — {title}: " +
                            $"XML {xml.Length} симв., предупреждений {result.Warnings.Count}");
                StatusText = $"Предпросмотр POU ({MbPreviewResult.KindLabel(kind)}): {title}";
                return result;
            }
            catch (Exception ex)
            {
                _s.Log.Error($"F137: ошибка предпросмотра POU ({title}): {ex.Message}");
                return MbPreviewResult.Fail(kind, title, ex.Message);
            }
        }

        /// <summary>F137: имя мастер-шаблона по телу (для заголовка/сводки предпросмотра);
        /// нет совпадения — пусто (значит, действует шаблон протокола по настройке).</summary>
        private string TemplateNameForBody(string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            var t = MasterTemplates.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Body) &&
                string.Equals(x.Body.Trim(), body!.Trim(), StringComparison.Ordinal));
            return t == null ? "" : (t.Name ?? "").Trim();
        }

        /// <summary>F137: тело RTU-мастер-шаблона из настройки MasterRtuTemplateName (F22) —
        /// единая точка для экспорта и предпросмотра (RTU-пакет без Typno-шаблона).</summary>
        /// <summary>F143: проверка привязки карточек (ISACARDSINFO ⇄ Block/Params/@cardId).
        /// Без аргументов — файлы последнего экспорта; если экспорта ещё не было — диалог
        /// выбора папки (*.xml). Ошибка = блок ссылается на карточку ЧУЖОГО объекта
        /// (реальный дефект: .DataIn/.DataOut AOR32 получал карточку AIR32).</summary>
        private void AuditCards()
        {
            try
            {
                var files = _lastExportFiles.Where(File.Exists).OrderBy(x => x).ToList();
                string source = "файлы последнего экспорта";
                if (files.Count == 0)
                {
                    var fdlg = new Microsoft.Win32.OpenFolderDialog
                    {
                        Title = "F143: папка с XML для проверки привязки карточек"
                    };
                    if (fdlg.ShowDialog() != true) return;
                    files = Directory.GetFiles(fdlg.FolderName, "*.xml").OrderBy(x => x).ToList();
                    source = fdlg.FolderName;
                    if (files.Count == 0)
                    {
                        StatusText = $"F143: в папке «{fdlg.FolderName}» нет XML-файлов для проверки.";
                        return;
                    }
                }

                var report = ScadaCardAuditService.AuditFiles(files);
                foreach (var w in report.Warnings) _s.Log.Info(w);
                foreach (var e in report.Errors) _s.Log.Warn(e);
                string head = $"{report.Summary} — {source}.";
                StatusText = head;
                // ошибки — в красную панель (как «ИМЯ:»), замечания — только в журнал
                SetNameWarnings(report.Errors);

                var msg = new System.Text.StringBuilder(head);
                if (report.Errors.Count > 0)
                {
                    msg.AppendLine().AppendLine("Ошибки (блок ↔ чужая карточка):");
                    foreach (var e in report.Errors.Take(10)) msg.AppendLine("• " + e);
                    if (report.Errors.Count > 10)
                        msg.AppendLine($"… ещё {report.Errors.Count - 10} (см. журнал)");
                }
                if (report.Warnings.Count > 0)
                {
                    msg.AppendLine().AppendLine("Замечания:");
                    foreach (var w in report.Warnings.Take(5)) msg.AppendLine("• " + w);
                    if (report.Warnings.Count > 5)
                        msg.AppendLine($"… ещё {report.Warnings.Count - 5} (см. журнал)");
                }
                System.Windows.MessageBox.Show(msg.ToString(), "F143: привязка карточек",
                    System.Windows.MessageBoxButton.OK,
                    report.Errors.Count > 0
                        ? System.Windows.MessageBoxImage.Error
                        : System.Windows.MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText = $"F143: проверка привязки карточек не выполнена — {ex.Message}";
                _s.Log.Warn(StatusText);
            }
        }

        private string? ResolveRtuTemplateText()
        {
            if (string.IsNullOrWhiteSpace(Settings.MasterRtuTemplateName)) return null;
            return MasterTemplates.FirstOrDefault(t => string.Equals(
                t.Name, Settings.MasterRtuTemplateName.Trim(), StringComparison.OrdinalIgnoreCase))?.Body;
        }

        /// <summary>F37: раздельный экспорт — на каждую пару (Controller, Station) файл блоков
        /// «Контроллер_Станция_№.xml» (WriteProtocolSplit: протокол/шаблон станции F22/F29) и
        /// отдельные файлы data-объектов «Контроллер_Станция_Typno_№.xml» по каждому Typno
        /// (dataout-шаблон); без dataout-шаблона — «…№_bindings.xml» простыми привязками.
        /// № — сквозная нумерация по порядку внутри экспорта; счётчики T11ID/cardId
        /// продолжаются от файла к файлу (ShiftSettingsForNextFile) — уникальность ID при
        /// импорте нескольких файлов в один проект SCADA. Сводный режим — см. Export.</summary>
        private void ExportSplit(List<MbPacketPlan> packets, string dir,
            Dictionary<string, string> templateByStation, string? rtuText,
            IReadOnlyDictionary<MbPacketPlan, string>? templateByPacket = null)
        {
            var (typnoMap, namedTemplates, dataInTemplates, dataVars) = BuildDataMaps();
            var masterObjMap = BuildMasterObjMap(); // F101
            // F135: data-цепочки строятся ТОЛЬКО по правилам «Typno → шаблон привязок»;
            // нет правила/шаблона — привязка остаётся простой (предупреждение F135/F33)
            string? ruleTplText = FirstRuleTemplateText(namedTemplates);
            bool dataTplValid = ruleTplText != null;
            string dText = ruleTplText ?? "";
            string dKey = ""; // F135: основного шаблона нет — маппинг объектов по имени шаблона правила
            // F119.7: логика — отдельный проход по записям IO_LIST (без адресов Modbus)
            var modbusMap = ModbusOnlyTypnoMap(typnoMap);
            var logicWarnings = new List<string>();
            int logicFiles = 0;
            if (!dataTplValid)
                _s.Log.Warn("F135: нет ни одного правила «Typno → шаблон привязок» — " +
                            "data-файлы формируются простыми привязками (без шаблона)");
            var utf8 = new System.Text.UTF8Encoding(true);
            var settings = Settings.Clone();
            int seq = 0;
            var written = new List<string>();
            var nameWarns69 = new List<string>(); // F69: красный блок «ИМЯ:» по всем файлам

            foreach (var grp in packets.GroupBy(p => new
                     {
                         Ctrl = (p.Controller ?? "").Trim(),
                         St = (p.Station ?? "").Trim()
                     })
                     .OrderBy(g => g.Key.Ctrl, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(g => g.Key.St, StringComparer.OrdinalIgnoreCase))
            {
                var groupPackets = grp.OrderBy(p => p.No).ToList();
                string ctrlPart = SanitizeFilePart(grp.Key.Ctrl, "БезКонтроллера");
                string stPart = SanitizeFilePart(grp.Key.St, "БезСтанции");

                // —— файл блоков Modbus пары (Controller, Station) ——
                seq++;
                ScadaTemplateXmlService.GeneratedXml gen;
                try
                {
                    gen = _s.ModbusBlocksXml.WriteProtocolSplit(
                        groupPackets, templateByStation, _templateText!, rtuText, settings,
                        dataVars, dKey, masterObjMap, templateByPacket); // F38/F123
                }
                catch (Exception ex)
                {
                    // F132: непригодный мастер-шаблон одной пары не обрушивает split-экспорт:
                    // файл пары пропускается (причина — в журнал/статус), остальные пишутся
                    string msg132 = $"F132: {grp.Key.Ctrl}/{grp.Key.St}: файл блоков Modbus " +
                                    $"не сформирован — {ex.Message}";
                    _s.Log.Warn(msg132);
                    nameWarns69.Add(msg132);
                    continue;
                }
                foreach (var w in gen.Warnings) _s.Log.Warn(w);
                nameWarns69.AddRange(gen.Warnings); // F69
                string blockPath = Path.Combine(dir, $"{ctrlPart}_{stPart}_{seq}.xml");
                File.WriteAllText(blockPath, gen.PousXml, utf8);
                written.Add(blockPath);
                settings = ScadaTemplateXmlService.ShiftSettingsForNextFile(
                    settings, gen.PousXml, gen.BindingsXml);

                // —— файлы data-объектов: по одному на (Typno, шаблон привязок) внутри пары ——
                // F51: Typno может иметь несколько правил (шаблонов) — цепочки каждого шаблона
                // генерятся в свой отдельный XML-файл (импорт в разные POU); в WriteMulti
                // передаётся карта только с правилами текущего шаблона (пустое имя шаблона
                // в правиле — основной шаблон редактора, в имени файла — «main»)
                if (dataTplValid)
                {
                    var warnings = new System.Collections.Generic.List<string>();
                    foreach (var tg in groupPackets.GroupBy(p =>
                                 p.Bindings.Count > 0 ? p.Bindings[0].Typno.Trim() : "")
                             .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        if (tg.Key.Length == 0) continue;
                        var byTpl = new Dictionary<string,
                            List<(string Template, string Exemplar, string Size)>>(
                            StringComparer.OrdinalIgnoreCase);
                        if (modbusMap.TryGetValue(tg.Key, out var rulesF51))
                            foreach (var r in rulesF51)
                            {
                                // F135: правило без шаблона привязок цепочек не даёт — пропускаем
                                // (привязка остаётся простой, предупреждение — в журнал/статус)
                                if (r.Template.Length == 0)
                                {
                                    warnings.Add($"F135: {tg.Key}: в правиле Typno не задан шаблон " +
                                                 "привязок — цепочка не строится (привязка без шаблона)");
                                    continue;
                                }
                                string tn = r.Template;
                                if (!byTpl.TryGetValue(tn, out var listF51))
                                    byTpl[tn] = listF51 = new List<(string Template, string Exemplar, string Size)>();
                                listF51.Add(r);
                            }
                        foreach (var ftg in byTpl.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                        {
                            seq++;
                            string typnoPart = SanitizeFilePart(tg.Key, "NoTypno");
                            string tplPart = SanitizeFilePart(ftg.Key, "main");
                            // F51: карта только с правилами текущего шаблона — цепочки
                            // других шаблонов Typno в этот файл не попадают
                            var mapF51 = new Dictionary<string,
                                List<(string Template, string Exemplar, string Size)>>(
                                StringComparer.OrdinalIgnoreCase) { [tg.Key] = ftg.Value };
                            string dataXml;
                            try
                            {
                                dataXml = _dataOut.WriteMulti(tg.ToList(), dText,
                                    gen.MasterMeta, settings, warnings, mapF51, namedTemplates,
                                    dataInTemplates, dataVars, dKey,
                                    _template?.MasterNameBase,      // F69: main-токен подмены имён
                                    _template?.ReserveTokenBase,    // F70: резервный токен
                                    allowDefaultTemplate: false);   // F135: правило без шаблона — без цепочки
                            }
                            catch (Exception ex)
                            {
                                // F132: ошибка data-цепочки одного Typno не отменяет файл
                                // блоков и остальные Typno — сообщение в журнал/статус
                                warnings.Add($"F132: {tg.Key}/{ftg.Key}: data-файл не сформирован — {ex.Message}");
                                continue;
                            }
                            string dataPath = Path.Combine(dir,
                                $"{ctrlPart}_{stPart}_{typnoPart}_{tplPart}_{seq}.xml");
                            File.WriteAllText(dataPath, dataXml, utf8);
                            written.Add(dataPath);
                            settings = ScadaTemplateXmlService.ShiftSettingsForNextFile(settings, dataXml);
                        }
                    }
                    foreach (var w in warnings) _s.Log.Warn(w);
                    nameWarns69.AddRange(warnings); // F69
                }
                else if (!string.IsNullOrEmpty(gen.BindingsXml))
                {
                    // dataout-шаблон не загружен/невалиден — простые привязки пары (F13)
                    seq++;
                    string bindPath = Path.Combine(dir, $"{ctrlPart}_{stPart}_{seq}_bindings.xml");
                    File.WriteAllText(bindPath, gen.BindingsXml, utf8);
                    written.Add(bindPath);
                    settings = ScadaTemplateXmlService.ShiftSettingsForNextFile(settings, gen.BindingsXml);
                }
            }

            // F119.7: файлы логики — по количеству записей IO_LIST с Typno (адрес не важен)
            logicFiles = ExportLogicFiles(dir, "", typnoMap, namedTemplates, dataVars,
                ref seq, ref settings, written, logicWarnings);
            foreach (var w in logicWarnings) _s.Log.Warn(w);
            nameWarns69.AddRange(logicWarnings);

            int stSel53 = SlaveRules.Count(r => r.Generate); // F53
            int stationsTotal53 = SlaveRules.Count;
            // F143: запомнить файлы последнего экспорта — вход кнопки «Проверить привязку карточек…»
            _lastExportFiles.Clear();
            _lastExportFiles.AddRange(written);
            _s.Log.Info($"F37: split-экспорт в «{dir}»: файлов {written.Count} " +
                        $"(станций: {stSel53}/{stationsTotal53}, пакетов: {packets.Count}): " +
                        string.Join(", ", written.Select(Path.GetFileName)));
            StatusText = $"Файлов сформировано: {written.Count} в папке {dir} " +
                         $"(станций {stSel53}/{stationsTotal53}, пакетов {packets.Count}; " +
                         (dataTplValid
                             ? "блоки Modbus + data-объекты по правилам Typno"
                             : "простые привязки") +
                         (logicFiles > 0 ? $"; логика по записям IO_LIST: файлов {logicFiles}" : "") + ")." +
                         (nameWarns69.Count > 0
                             ? $" Предупреждений: {nameWarns69.Count} — подробности в журнале."
                             : "");
            SetNameWarnings(nameWarns69); // F69: красный блок «ИМЯ:»
        }

        /// <summary>F135: техническая «основа» для <see cref="ScadaDataOutXmlService.WriteMulti"/> —
        /// тело первого ВАЛИДНОГО шаблона, на который ссылается правило «Typno → шаблон привязок».
        /// Цепочки по нему НЕ строятся (WriteMulti вызывается с allowDefaultTemplate: false):
        /// основа нужна только для разбора структуры/счётчиков T11ID и cardId. null — правил с
        /// шаблоном нет: data-привязки формируются простыми (без шаблона) с предупреждением.</summary>
        private string? FirstRuleTemplateText(IReadOnlyDictionary<string, string> namedTemplates)
        {
            foreach (var r in TypnoRules)
            {
                string n = (r.Template ?? "").Trim();
                if (n.Length == 0) continue;
                if (!namedTemplates.TryGetValue(n, out var body) || string.IsNullOrWhiteSpace(body))
                    continue;
                try
                {
                    if (_dataOut.Parse(body).Valid) return body;
                }
                catch (Exception) { /* невалидное тело — пробуем следующее правило */ }
            }
            return null;
        }

        /// <summary>F119.8/F119.9: режимы шаблона — только «Адрес» (адресная генерация data) и
        /// «Tagname» (логика по записям IO_LIST). «Адрес/бит» — только у объекта (BitMode+BitNo).</summary>
        public string[] TemplateModes { get; } = { "Адрес", "Tagname" };

        /// <summary>F119.8: сохранить режим шаблона из перечня «Data-шаблоны» в его хранилище
        /// (логика → ALGO, чтение → DATAOUT, запись → DATAIN).</summary>
        public void SaveTemplateMode(MbDataTemplateRow? row)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Name)) return;
            row.Mode = TemplateModeOf(row.Mode, row.IsLogic); // F119.8: пусто → дефолт по виду
            var kind = row.IsLogic ? ScadaDataOutXmlService.TemplateKind.Logic
                : row.IsWrite ? ScadaDataOutXmlService.TemplateKind.Write
                : ScadaDataOutXmlService.TemplateKind.Read;
            try
            {
                int n = _s.Templates.SaveTemplateMode(kind, row.Name, row.Mode);
                LoadAlgoTemplateList();
                LoadDataOutTemplateList();
                LoadDataInTemplateList();
                // F119.9: сразу перечитать объекты — у Tagname-шаблона режим станет пустым/disabled,
                // при возврате в «Адрес» вернутся дефолты «Адрес»/«Адрес/бит»
                LoadDataTemplateVars();
                _s.Log.Info($"F119.8: режим шаблона «{row.Name}» → «{row.Mode}»");
                StatusText = n > 0
                    ? $"Режим шаблона «{row.Name}»: {row.Mode}"
                    : $"Режим шаблона «{row.Name}» не сохранён (шаблон не найден в БД).";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F119.8: ошибка сохранения режима шаблона: {msg}");
                StatusText = $"Ошибка сохранения режима шаблона: {msg}";
            }
        }

        /// <summary>F119.7: логические шаблоны генерируются ПО ЗАПИСЯМ IO_LIST, а не по адресному
        /// пространству Modbus: на каждую запись с данным Typno — одна цепочка логического шаблона
        /// (M_Address/M_PlcTag/пакеты не используются). Возвращает синтетические «пакеты»:
        /// (Typno, шаблон, эталон, размер, пакет с привязками всех записей группы Controller+Station).
        /// Публичный статический — покрывается смоук-проверками.</summary>
        public static List<(string Typno, string Template, string Exemplar, string Size, MbPacketPlan Packet)>
            BuildLogicPackets(
                IEnumerable<IoPoint> points,
                IReadOnlyDictionary<string, List<(string Template, string Exemplar, string Size)>> typnoMap,
                IReadOnlyCollection<string> logicTemplateNames,
                bool byControllerOnly = false)
        {
            var result = new List<(string, string, string, string, MbPacketPlan)>();
            var logic = new HashSet<string>(logicTemplateNames ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            if (points == null || typnoMap == null || logic.Count == 0) return result;

            var byTypno = new Dictionary<string, List<IoPoint>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in points)
            {
                string tn = (p.Identification?.Typno ?? "").Trim();
                if (tn.Length == 0) continue;
                if (!byTypno.TryGetValue(tn, out var list)) byTypno[tn] = list = new List<IoPoint>();
                list.Add(p);
            }

            int no = 0;
            foreach (var kv in typnoMap)
            {
                string typno = (kv.Key ?? "").Trim();
                if (typno.Length == 0 || !byTypno.TryGetValue(typno, out var pts)) continue;
                foreach (var rule in kv.Value)
                {
                    string tpl = (rule.Template ?? "").Trim();
                    if (tpl.Length == 0 || !logic.Contains(tpl)) continue;
                    foreach (var grp in pts.GroupBy(p => (
                                 Ctrl: (p.Identification?.Controller ?? "").Trim(),
                                 // F119.8: «только по контроллерам» — станции игнорируются
                                 St: byControllerOnly ? "" : (p.Modbus?.SlaveStation ?? "").Trim())))
                    {
                        var pkt = new MbPacketPlan
                        {
                            No = ++no,
                            Controller = grp.Key.Ctrl,
                            Station = grp.Key.St,
                            MasterName = "LOGIC_" + typno
                        };
                        // F119.10: контекст пакета для токенов имени POU ({ИмяКолонки}):
                        // значения берутся из первой записи группы — иначе {M_SlaveStation}
                        // и {Typno} в DataOutPouNamePattern остаются литералами и все
                        // логические файлы получают одно имя «MB_M_SlaveStation_data_Typno»
                        foreach (var cv in ModbusBlockPlannerService.ColumnValuesOf(grp.First()))
                            pkt.ColumnValues[cv.Key] = cv.Value;
                        // Typno группы — авторитетный источник токена {Typno} (колонка могла быть пустой)
                        pkt.ColumnValues["Typno"] = typno;
                        foreach (var pt in grp)
                            pkt.Bindings.Add(new MbBinding
                            {
                                Tag = (pt.Identification?.Tag ?? "").Trim(),
                                Typno = typno,
                                DataType = (pt.Identification?.IoType ?? "").Trim(),
                                ColumnValues = ModbusBlockPlannerService.ColumnValuesOf(pt)
                            });
                        result.Add((typno, tpl, (rule.Exemplar ?? "").Trim(),
                            (rule.Size ?? "").Trim(), pkt));
                    }
                }
            }
            return result;
        }

        /// <summary>F119.9: режим шаблона — только «Адрес» или «Tagname» (пусто → Tagname у логики,
        /// «Адрес» у data; «Адрес/бит» и прочее нормализуются в «Адрес»; data-шаблон не бывает
        /// Tagname — приводится к «Адрес»).</summary>
        public static string TemplateModeOf(string? mode, bool isLogic)
        {
            string m = (mode ?? "").Trim();
            if (m.Length == 0) return isLogic ? "Tagname" : "Адрес";
            if (string.Equals(m, "Tagname", StringComparison.OrdinalIgnoreCase))
                return isLogic ? "Tagname" : "Адрес";
            return "Адрес"; // «Адрес/бит» — только у объекта
        }

        /// <summary>F119.9: шаблон в режиме Tagname (режим объектов не применяется/не показывается).</summary>
        private bool IsTagnameTemplate(string? name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return false;
            return AlgoTemplates.Any(t => string.Equals(t.Name.Trim(), n, StringComparison.OrdinalIgnoreCase) &&
                                          TemplateModeOf(t.Mode, true) == "Tagname") ||
                   DataOutTemplates.Any(t => string.Equals(t.Name.Trim(), n, StringComparison.OrdinalIgnoreCase) &&
                                             TemplateModeOf(t.Mode, false) == "Tagname") ||
                   DataInTemplates.Any(t => string.Equals(t.Name.Trim(), n, StringComparison.OrdinalIgnoreCase) &&
                                            TemplateModeOf(t.Mode, false) == "Tagname");
        }

        /// <summary>F119.7: карта правил Typno БЕЗ логических шаблонов (они генерируются отдельным
        /// проходом по записям IO_LIST) — используется для файлов блоков/чтения/записи.</summary>
        private Dictionary<string, List<(string Template, string Exemplar, string Size)>> ModbusOnlyTypnoMap(
            IReadOnlyDictionary<string, List<(string Template, string Exemplar, string Size)>> typnoMap)
        {
            // F119.8: в логический проход (по записям) идут ТОЛЬКО шаблоны с режимом Tagname;
            // логика с режимом «Адрес»/«Адрес/бит» остаётся в адресной генерации.
            var logic = new HashSet<string>(AlgoTemplates
                .Where(t => string.Equals(TemplateModeOf(t.Mode, true), "Tagname",
                    StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Name.Trim()), StringComparer.OrdinalIgnoreCase);
            var map = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var kv in typnoMap)
            {
                var list = kv.Value
                    .Where(r => !logic.Contains((r.Template ?? "").Trim()))
                    .ToList();
                if (list.Count > 0) map[kv.Key] = list;
            }
            return map;
        }

        /// <summary>F125: без ComboBox «TCP-шаблон»/«RTU-шаблон» генерация берёт первый шаблон
        /// нужного протокола из перечня; пустое или удалённое имя заменяется автоматически
        /// (правила Typno F123 и станции F29 по-прежнему приоритетнее).</summary>
        public static void ApplyDefaultMasterTemplateNames(
            IEnumerable<MbMasterTemplate> templates, ScadaMbGenSettings settings)
        {
            var list = (templates ?? Enumerable.Empty<MbMasterTemplate>())
                .Where(t => !string.IsNullOrWhiteSpace(t.Name)).ToList();
            bool Has(string? name, string protocol) =>
                !string.IsNullOrWhiteSpace(name) && list.Any(t =>
                    string.Equals(t.Name.Trim(), name!.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(t.Protocol, protocol, StringComparison.OrdinalIgnoreCase));
            string First(string protocol) =>
                list.FirstOrDefault(t => string.Equals(t.Protocol, protocol, StringComparison.OrdinalIgnoreCase))
                    ?.Name.Trim() ?? "";
            if (!Has(settings.MasterTcpTemplateName, "TCP")) settings.MasterTcpTemplateName = First("TCP");
            if (!Has(settings.MasterRtuTemplateName, "RTU")) settings.MasterRtuTemplateName = First("RTU");
        }

        /// <summary>F123: «Typno → тело мастер-шаблона Modbus-блока» по правилам
        /// SCADA_TYPNO_MAP.MasterTemplate (имя → SCADA_MASTER_TEMPLATES). Пустое имя — нет
        /// переопределения; имя не найдено — предупреждение (fallback станция/протокол);
        /// несколько разных шаблонов у одного Typno — предупреждение, берётся первый.</summary>
        public static Dictionary<string, string> MasterTemplateByTypno(
            IEnumerable<MbTypnoMapRule> rules,
            IReadOnlyDictionary<string, string> templateBodies,
            ICollection<string>? warnings = null)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                string tn = (r.Typno ?? "").Trim();
                string mt = (r.MasterTemplate ?? "").Trim();
                if (tn.Length == 0 || mt.Length == 0) continue;
                if (!templateBodies.TryGetValue(mt, out var body) || string.IsNullOrWhiteSpace(body))
                {
                    warnings?.Add($"F123: Typno «{tn}»: мастер-шаблон «{mt}» не найден в " +
                        "SCADA_MASTER_TEMPLATES — взят шаблон по протоколу станции (TCP/RTU)");
                    continue;
                }
                // F132: шаблон должен содержать юнит мастера (компонента с 1–2 мастерами:
                // main+RESERVE одной компонентой — допустимый один юнит пакета); шаблон,
                // где все мастера связаны в 3+ компоненту, непригоден — fallback ниже
                var tplInfo132 = new ScadaTemplateXmlService().Parse(body);
                if (!tplInfo132.Valid || !tplInfo132.Splittable)
                {
                    warnings?.Add($"F123: Typno «{tn}»: мастер-шаблон «{mt}» непригоден " +
                        $"({tplInfo132.Error}) — взят шаблон по протоколу станции (TCP/RTU)");
                    continue;
                }
                if (map.TryGetValue(tn, out var old) && !string.Equals(old, body, StringComparison.Ordinal))
                {
                    warnings?.Add($"F123: Typno «{tn}»: несколько разных мастер-шаблонов — взят первый");
                    continue;
                }
                map[tn] = body;
            }
            return map;
        }

        /// <summary>F123: тело мастер-шаблона для КАЖДОГО пакета по Typno его привязок
        /// (один шаблон у пакета); если в пакете разные шаблоны — предупреждение и fallback
        /// на шаблон станции/протокола (пакет в карту не попадает).</summary>
        public static Dictionary<MbPacketPlan, string> MasterTemplateByPacket(
            IEnumerable<MbPacketPlan> packets,
            IReadOnlyDictionary<string, string> bodyByTypno,
            ICollection<string>? warnings = null)
        {
            var map = new Dictionary<MbPacketPlan, string>();
            if (packets == null || bodyByTypno == null) return map;
            foreach (var p in packets)
            {
                var bodies = new List<string>();
                foreach (var b in p.Bindings)
                {
                    string tn = (b.Typno ?? "").Trim();
                    if (tn.Length == 0) continue;
                    if (!bodyByTypno.TryGetValue(tn, out var body) || string.IsNullOrWhiteSpace(body)) continue;
                    if (!bodies.Any(x => string.Equals(x, body, StringComparison.Ordinal))) bodies.Add(body);
                }
                if (bodies.Count == 1) map[p] = bodies[0];
                else if (bodies.Count > 1)
                    warnings?.Add($"F123: пакет «{p.MasterName}» ({p.Station}): разные мастер-шаблоны по Typno — взят шаблон по протоколу станции (TCP/RTU)");
            }
            return map;
        }

        /// <summary>F119.7: записать файлы логики по записям IO_LIST (адрес Modbus не важен):
        /// на каждую комбинацию (Typno, шаблон, Контроллер, Станция) — файл, в котором по одной
        /// цепочке на каждую запись этого Typno. Возвращает число файлов.</summary>
        private int ExportLogicFiles(string dir, string prefix,
            IReadOnlyDictionary<string, List<(string Template, string Exemplar, string Size)>> typnoMap,
            IReadOnlyDictionary<string, string> namedTemplates,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string,
                (string IoColumn, string Literal, string BitMode, string BitNo)>>? dataVars,
            ref int seq, ref ScadaMbGenSettings settings, List<string> written, List<string> warnings)
        {
            var logicNames = AlgoTemplates
                .Where(t => string.Equals(TemplateModeOf(t.Mode, true), "Tagname",
                    StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Name.Trim()).ToList();
            if (logicNames.Count == 0) return 0;
            bool byCtrl = settings.LogicByControllerOnly; // F119.8: 1 файл на контроллер
            var packets = BuildLogicPackets(_s.Repo.GetAll(), typnoMap, logicNames, byCtrl);
            if (packets.Count == 0) return 0;
            var utf8 = new System.Text.UTF8Encoding(true);
            int files = 0;
            var markPackets = new List<MbPacketPlan>();
            foreach (var (typno, tpl, exemplar, size, pkt) in packets)
            {
                if (!namedTemplates.TryGetValue(tpl, out var body) || string.IsNullOrWhiteSpace(body))
                {
                    warnings.Add($"F119.7: логический шаблон «{tpl}» не найден — Typno «{typno}» пропущен");
                    continue;
                }
                seq++;
                string ctrlPart = SanitizeFilePart(pkt.Controller, "БезКонтроллера");
                string stPart = SanitizeFilePart(pkt.Station, "БезСтанции");
                string typnoPart = SanitizeFilePart(typno, "NoTypno");
                string tplPart = SanitizeFilePart(tpl, "logic");
                var map = new Dictionary<string, List<(string Template, string Exemplar, string Size)>>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    [typno] = new List<(string, string, string)> { (tpl, exemplar, size) }
                };
                string xml = _dataOut.WriteMulti(new[] { pkt }, body,
                    new Dictionary<string, (int CardId, string Iv)>(), settings, warnings, map,
                    namedTemplates, null, dataVars, tpl,
                    _template?.MasterNameBase, _template?.ReserveTokenBase,
                    noBitBinding: true); // F119.9: Tagname — без битовой привязки
                string path = Path.Combine(dir,
                    $"{(prefix.Length > 0 ? prefix + "_" : "")}{ctrlPart}_" +
                    (byCtrl ? "" : stPart + "_") +
                    $"{typnoPart}_{tplPart}_{seq}.xml");
                File.WriteAllText(path, xml, utf8);
                written.Add(path);
                settings = ScadaTemplateXmlService.ShiftSettingsForNextFile(settings, xml);
                files++;
                markPackets.Add(pkt);
            }
            if (markPackets.Count > 0) MarkGenerated(markPackets); // F119.7: M_GEN_STS записей логики
            return files;
        }

        /// <summary>F37: карты генерации data-привязок — «Typno → список (шаблон, эталон, размер)»
        /// (SCADA_TYPNO_MAP; F51: несколько правил на Typno — по одному на шаблон), именованные
        /// dataout- (F16) и datain-шаблоны (F30) и маппинг объектов data-шаблонов
        /// (F33/F37 «шаблон → объект → (колонка, литерал)»).</summary>
        private (Dictionary<string, List<(string Template, string Exemplar, string Size)>> Typno,
                 Dictionary<string, string> Named,
                 Dictionary<string, string> DataIn,
                 Dictionary<string, IReadOnlyDictionary<string, (string IoColumn, string Literal, string BitMode, string BitNo)>> Vars)
            BuildDataMaps()
        {
            // F51: один Typno — несколько правил (по шаблону); порядок строк сохраняется
            var typnoMap = new System.Collections.Generic.Dictionary<string,
                List<(string Template, string Exemplar, string Size)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in TypnoRules)
                // F120: «Эталон» может быть пустым — тогда тип берётся из M_DataType
                // привязки (BOOL/INT/DINT/REAL); правило без Typno не имеет смысла
                if (r.Typno.Trim().Length > 0)
                {
                    string key = r.Typno.Trim();
                    if (!typnoMap.TryGetValue(key, out var listRules))
                        typnoMap[key] = listRules = new List<(string Template, string Exemplar, string Size)>();
                    listRules.Add((r.Template.Trim(), r.Exemplar.Trim(),
                        MbTypnoMapRule.NormalizeSize(r.Size)));
                }
            var namedTemplates = new System.Collections.Generic.Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            // F119: логика — из SCADA_ALGO_TEMPLATES (в data-таблицах её нет)
            foreach (var t in AlgoTemplates)
                if (t.Name.Trim().Length > 0 && !string.IsNullOrWhiteSpace(t.Body))
                    namedTemplates[t.Name.Trim()] = t.Body;
            foreach (var t in DataOutTemplates)
                if (t.Name.Trim().Length > 0 && !string.IsNullOrWhiteSpace(t.Body))
                    namedTemplates[t.Name.Trim()] = t.Body;
            var dataInTemplates = new System.Collections.Generic.Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var t in DataInTemplates)
                if (t.Name.Trim().Length > 0 && !string.IsNullOrWhiteSpace(t.Body))
                {
                    dataInTemplates[t.Name.Trim()] = t.Body;
                    // F119: legacy — логический шаблон мог лежать в DataIn; делаем его видимым
                    // для поиска ПО ПРАВИЛУ Typno (строгая привязка — только по правилам)
                    if (ScadaDataOutXmlService.IsSimpleTemplate(_dataOut.Parse(t.Body)) &&
                        !namedTemplates.ContainsKey(t.Name.Trim()))
                        namedTemplates[t.Name.Trim()] = t.Body;
                }
            var dataVars = new System.Collections.Generic.Dictionary<string,
                System.Collections.Generic.IReadOnlyDictionary<string,
                    (string IoColumn, string Literal, string BitMode, string BitNo)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in DataTemplateVars)
            {
                string tn = row.TemplateName.Trim();
                string vn = row.Var.Trim();
                if (tn.Length == 0 || vn.Length == 0) continue;
                System.Collections.Generic.Dictionary<string,
                    (string IoColumn, string Literal, string BitMode, string BitNo)> m;
                if (dataVars.TryGetValue(tn, out var existing))
                    m = (System.Collections.Generic.Dictionary<string,
                        (string IoColumn, string Literal, string BitMode, string BitNo)>)existing;
                else
                {
                    m = new System.Collections.Generic.Dictionary<string,
                        (string IoColumn, string Literal, string BitMode, string BitNo)>(StringComparer.OrdinalIgnoreCase);
                    dataVars[tn] = m;
                }
                m[vn] = (row.IoColumn.Trim(), row.Literal.Trim(),
                    row.BitMode.Trim(), row.BitNo.Trim());
            }
            return (typnoMap, namedTemplates, dataInTemplates, dataVars);
        }

        /// <summary>F37: часть имени файла из Controller/Station/Typno — недопустимые символы
        /// → «_», пробелы → «_»; пустое значение → fallback («БезКонтроллера»/«БезСтанции»).</summary>
        private static string SanitizeFilePart(string? s, string fallback)
        {
            string v = (s ?? "").Trim();
            if (v.Length == 0) return fallback;
            foreach (var c in Path.GetInvalidFileNameChars())
                v = v.Replace(c, '_');
            v = v.Replace(' ', '_');
            return v.Length > 0 ? v : fallback;
        }

        // ================== Персист ==================

        /// <summary>F13/F18/F134: сохранить настройки в SCADA_MB_SETTINGS (переживают перезапуск).
        /// Тела шаблонов живут только в своих таблицах (правка — окно «Код»), поэтому здесь —
        /// только проверка имён активных мастер-шаблонов: несуществующие/чужие по протоколу имена
        /// сбрасываются, чтобы генерация не искала удалённые строки (F119.2/F125).
        /// F135: «основного» data-шаблона больше нет — проверяется только выбор мастер-шаблонов.</summary>
        private void SaveSettings()
        {
            try
            {
                string? dNote = null;
                string tcp = (Settings.MasterTcpTemplateName ?? "").Trim();
                if (tcp.Length > 0 && !MasterNameExists(tcp, "TCP"))
                {
                    Settings.MasterTcpTemplateName = "";
                    dNote = AppendNote(dNote,
                        $"мастер-шаблон «{tcp}» не найден для TCP — выбор сброшен");
                }
                string rtu = (Settings.MasterRtuTemplateName ?? "").Trim();
                if (rtu.Length > 0 && !MasterNameExists(rtu, "RTU"))
                {
                    Settings.MasterRtuTemplateName = "";
                    dNote = AppendNote(dNote,
                        $"мастер-шаблон «{rtu}» не найден для RTU — выбор сброшен");
                }
                _s.ModbusBlocks.SaveSettings(Settings);
                LoadMasterTemplateList(); // F125: пустые имена заполняются шаблоном своего протокола
                InvalidateTemplateCache();
                CheckMasterTemplate();
                RefreshActiveTemplateText();
                _s.Log.Info("F13: настройки генерации сохранены " +
                            $"({ModbusBlockPlannerService.SettingKeys.Length} параметров; SCADA_MB_SETTINGS)");
                StatusText = "Настройки сохранены (SCADA_MB_SETTINGS)" +
                             (dNote != null ? "; " + dNote : "") + ".";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F13: ошибка сохранения настроек: {msg}");
                StatusText = $"Ошибка сохранения настроек: {msg}";
            }
        }

        /// <summary>F134: пояснения к сохранению настроек — дописываются через точку с запятой.</summary>
        private static string AppendNote(string? current, string add) =>
            string.IsNullOrWhiteSpace(current) ? add : current + "; " + add;

        /// <summary>F125/F134: имя основного мастер-шаблона существует и относится к протоколу.</summary>
        private bool MasterNameExists(string? name, string protocol) =>
            MasterTemplates.Any(t =>
                string.Equals(t.Name.Trim(), name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((t.Protocol ?? "").Trim(), protocol, StringComparison.OrdinalIgnoreCase));



        /// <summary>F85 (p.8): one button saves generation settings + SlaveId rules + Typno map.
        /// F116: Typno map сохраняется ДО SaveSettings — обновление списка шаблонов
        /// (ComboBox ItemsSource) не должно успеть очистить Template у правил.
        /// F150: правила SlaveId и сопоставление Typno сохраняются только здесь (отдельные
        /// кнопки «Сохранить правила SlaveId»/«Сохранить сопоставление Typno» удалены —
        /// они полностью дублировали эту команду и затирали её статус).</summary>
        private void SaveAllSettings()
        {
            int typno = SaveTypnoMapCore(out string? typnoErr, out int typnoWarn);
            int rules = SaveRulesCore(out string? rulesErr);
            SaveSettings();
            LoadTypnoRules(); // F116: после обновления шаблонов показать значения из БД
            var errs = new List<string>();
            if (rulesErr != null) errs.Add("правила SlaveId — " + rulesErr);
            if (typnoErr != null) errs.Add("сопоставление Typno — " + typnoErr);
            if (errs.Count > 0)
            {
                StatusText = "Ошибка сохранения: " + string.Join("; ", errs);
                return;
            }
            string status = $"Настройки сохранены (правил SlaveId: {rules}, сопоставлений Typno: {typno}).";
            if (typnoWarn > 0) status += $" Предупреждений (направление): {typnoWarn}.";
            StatusText = status;
        }

        /// <summary>F13: сохранить правила «станция → SlaveId» в SCADA_MB_SLAVE_RULES (полная замена).
        /// F150: возвращает число сохранённых правил (−1 — ошибка в error); статус формирует
        /// вызывающий («Сохранить настройки»).</summary>
        private int SaveRulesCore(out string? error)
        {
            error = null;
            try
            {
                int n = _s.ModbusBlocks.SaveSlaveRules(SlaveRules);
                _s.Log.Info($"F13: правил SlaveId сохранено: {n} (SCADA_MB_SLAVE_RULES)");
                LoadRules(); // перечитать с ID
                return n;
            }
            catch (Exception ex)
            {
                error = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F13: ошибка сохранения SCADA_MB_SLAVE_RULES: {error}");
                return -1;
            }
        }

        /// <summary>F13: команда сохранения только правил SlaveId (в UI кнопки нет с F150 —
        /// используется «Сохранить настройки»; оставлена для программных вызовов).</summary>
        private void SaveRules()
        {
            int n = SaveRulesCore(out string? error);
            StatusText = error == null
                ? $"Сохранено правил SlaveId: {n}. (обычно достаточно «Сохранить настройки»)"
                : $"Ошибка сохранения правил: {error}";
        }

        private void AddRule()
        {
            var r = new MbSlaveIdRule { Station = "", SlaveId = Settings.DefaultSlaveId };
            HookStationRule(r); // F53
            SlaveRules.Add(r);
            RenumberSlaveRules(); // F53
            SelectedRule = r;
            StatusText = $"Правило добавлено (не сохранено): {SlaveRules.Count}. " +
                "Не забудьте «Сохранить настройки».";
        }

        private void DeleteRule()
        {
            if (SelectedRule == null) return;
            SlaveRules.Remove(SelectedRule);
            SelectedRule = null;
            RenumberSlaveRules(); // F53
            StatusText = $"Правило удалено (не сохранено): {SlaveRules.Count}. " +
                "Не забудьте «Сохранить настройки».";
        }

        // ================== F14: сопоставление Typno ==================

        /// <summary>F14/F120: число привязок, чей Typno отсутствует в текущих правилах
        /// (эталон будет выбран по M_DataType с предупреждением). Правило с ПУСТЫМ
        /// «Эталоном» считается сопоставленным (тип берётся из M_DataType).</summary>
        private int CountUnmappedTypno(MbPlanResult result)
        {
            var mapped = new HashSet<string>(
                TypnoRules.Where(r => !string.IsNullOrWhiteSpace(r.Typno))
                    .Select(r => r.Typno.Trim()), StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var p in result.Packets)
            {
                if (p.IsReserve) continue; // F68: twin дублирует привязки main-пакета
                foreach (var b in p.Bindings)
                    if (b.Typno.Length > 0 && !mapped.Contains(b.Typno)) n++;
            }
            return n;
        }

        /// <summary>F98: Typno привязок превью (без reserve-дублей F68), по алфавиту;
        /// пустые Typno исключаются — именно они участвуют в генерации data-шаблонов.</summary>
        private static List<string> CollectPlanTypnos(MbPlanResult result)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var p in result.Packets)
            {
                if (p.IsReserve) continue;
                foreach (var b in p.Bindings)
                    if (b.Typno.Length > 0 && seen.Add(b.Typno)) list.Add(b.Typno);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>F98/F119.4: строка превью «data-шаблоны для генерации»: статус ворот основного
        /// шаблона (gateStatus) + по каждому Typno плана — правило SCADA_TYPNO_MAP → именованный
        /// шаблон, найденный в ЛЮБОМ хранилище: чтение — SCADA_DATAOUT_TEMPLATES, запись —
        /// SCADA_DATAIN_TEMPLATES, логика — SCADA_ALGO_TEMPLATES (версия и дата сохранения);
        /// проблемы помечаются ⚠ (шаблон не найден ни в одном хранилище, Typno без правила).
        /// Публичный чистый хелпер — покрывается смоук-проверками F98/F119.</summary>
        public static string BuildDataTemplatesText(
            IReadOnlyCollection<string> planTypnos,
            IEnumerable<MbTypnoMapRule> rules,
            IEnumerable<MbDataOutTemplate> templates,
            string gateStatus,
            IEnumerable<AlgoTemplate>? logicTemplates = null,
            IEnumerable<MbDataInTemplate>? writeTemplates = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("Data-шаблоны: ")
              .Append(string.IsNullOrWhiteSpace(gateStatus) ? "статус шаблона неизвестен" : gateStatus);
            var byTypno = new Dictionary<string, List<MbTypnoMapRule>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                string tn = (r.Typno ?? "").Trim();
                // F120: правило с пустым «Эталоном» действительно — тип берётся из M_DataType
                if (tn.Length == 0) continue;
                if (!byTypno.TryGetValue(tn, out var list)) byTypno[tn] = list = new List<MbTypnoMapRule>();
                list.Add(r);
            }
            var tplByName = new Dictionary<string, MbDataOutTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in templates)
                if (!string.IsNullOrWhiteSpace(t.Name)) tplByName[t.Name] = t;
            // F119: логика живёт в SCADA_ALGO_TEMPLATES — имена/версии берём оттуда
            var logicByName = new Dictionary<string, AlgoTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in logicTemplates ?? Enumerable.Empty<AlgoTemplate>())
                if (!string.IsNullOrWhiteSpace(t.Name)) logicByName[t.Name] = t;
            // F119.4: шаблоны ЗАПИСИ (DataIn: выходной сигнал пишет в мастер-блок Modbus)
            var writeByName = new Dictionary<string, MbDataInTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in writeTemplates ?? Enumerable.Empty<MbDataInTemplate>())
                if (!string.IsNullOrWhiteSpace(t.Name)) writeByName[t.Name] = t;
            // F119.6: строгая привязка — логические шаблоны без правила Typno не применяются
            var mappedTemplateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                string rt = (r.Template ?? "").Trim();
                if (rt.Length > 0) mappedTemplateNames.Add(rt);
            }
            var unmappedLogic = logicByName.Keys
                .Where(k => !mappedTemplateNames.Contains(k))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            var noRule = new List<string>();
            foreach (var tn in planTypnos)
            {
                if (!byTypno.TryGetValue(tn, out var rs))
                {
                    noRule.Add(tn);
                    continue;
                }
                foreach (var r in rs)
                {
                    string tplName = (r.Template ?? "").Trim();
                    // F120: пустой эталон — тип будет выбран по M_DataType привязки
                    string exNote = string.IsNullOrWhiteSpace(r.Exemplar) ? " (эталон по типу)" : "";
                    if (tplName.Length == 0)
                    {
                        // F135: шаблон задаётся ТОЛЬКО правилом — пустое имя = привязка без шаблона
                        sb.Append("; ⚠ ").Append(tn)
                          .Append(" → шаблон не задан: привязка без шаблона (F135)").Append(exNote);
                        continue;
                    }
                    if (tplByName.TryGetValue(tplName, out var t))
                    {
                        string ver = t.Version > 0 ? "v" + t.Version : "без версии";
                        string when = string.IsNullOrWhiteSpace(t.SavedAt) ? "" : " (" + t.SavedAt + ")";
                        sb.Append("; ").Append(tn).Append(" → ").Append(t.Name)
                          .Append(' ').Append(ver).Append(when).Append(exNote);
                    }
                    else if (writeByName.TryGetValue(tplName, out var wt))
                    {
                        string ver = wt.Version > 0 ? "v" + wt.Version : "без версии";
                        string when = string.IsNullOrWhiteSpace(wt.SavedAt) ? "" : " (" + wt.SavedAt + ")";
                        sb.Append("; ").Append(tn).Append(" → ").Append(wt.Name)
                          .Append(' ').Append(ver).Append(when)
                          .Append(" [запись, SCADA_DATAIN_TEMPLATES]").Append(exNote);
                    }
                    else if (logicByName.TryGetValue(tplName, out var lt))
                    {
                        string ver = lt.Version > 0 ? "v" + lt.Version : "без версии";
                        string when = string.IsNullOrWhiteSpace(lt.SavedAt) ? "" : " (" + lt.SavedAt + ")";
                        sb.Append("; ").Append(tn).Append(" → ").Append(lt.Name)
                          .Append(' ').Append(ver).Append(when)
                          .Append(" [логика, SCADA_ALGO_TEMPLATES]").Append(exNote);
                    }
                    else
                        sb.Append("; ⚠ ").Append(tn).Append(" → «").Append(tplName)
                          .Append("» не найден в SCADA_DATAIN_TEMPLATES/SCADA_DATAOUT_TEMPLATES/" +
                                  "SCADA_ALGO_TEMPLATES");
                }
            }
            if (noRule.Count > 0)
                sb.Append("; ⚠ без правила Typno: ").Append(string.Join(", ", noRule));
            if (unmappedLogic.Count > 0)
                sb.Append("; ⚠ логика без правила Typno (не применяется): ")
                  .Append(string.Join(", ", unmappedLogic));
            if (planTypnos.Count == 0)
                sb.Append("; привязок нет — нажмите «Построить превью»");
            return sb.ToString();
        }

        /// <summary>F33 (этап 6): размер переменной по телу data-шаблона — число источников
        /// первого эталона: 4→32bit, 2→16bit, 8→64bit, 1→bit (bool-like ключ)/8bit;
        /// "" — не определить (нет шаблона/источников).</summary>
        private string SizeFromDataTemplate(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string key = name.Trim();
            string? body =
                AlgoTemplates.FirstOrDefault(t => string.Equals(t.Name, key, StringComparison.OrdinalIgnoreCase))?.Body
                ?? DataOutTemplates.FirstOrDefault(t => string.Equals(t.Name, key, StringComparison.OrdinalIgnoreCase))?.Body
                ?? DataInTemplates.FirstOrDefault(t => string.Equals(t.Name, key, StringComparison.OrdinalIgnoreCase))?.Body;
            if (string.IsNullOrWhiteSpace(body)) return "";
            return _dataOut.DetectTemplateSize(body).Size;
        }

        /// <summary>F33: подписка на правило Typno — автозаполнение Size при смене шаблона.</summary>
        private void HookTypnoRule(MbTypnoMapRule r)
        {
            r.PropertyChanged -= OnTypnoRuleChanged;
            r.PropertyChanged += OnTypnoRuleChanged;
        }

        /// <summary>F33: выбор шаблона привязок в правиле Typno → Size заполняется из шаблона
        /// (число источников эталона); ручная правка Size живёт до смены шаблона.</summary>
        private void OnTypnoRuleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (sender is not MbTypnoMapRule r || e.PropertyName != nameof(MbTypnoMapRule.Template)) return;
            string sz = SizeFromDataTemplate(r.Template);
            if (sz.Length > 0) r.Size = sz;
        }

        /// <summary>F14: прочитать правила «Typno → эталон» из SCADA_TYPNO_MAP.</summary>
        private void LoadTypnoRules()
        {
            try
            {
                TypnoRules.Clear();
                foreach (var r in _s.ModbusBlocks.LoadTypnoMap())
                {
                    HookTypnoRule(r); // F33: автозаполнение Size при смене шаблона
                    TypnoRules.Add(r);
                }
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F14: ошибка чтения SCADA_TYPNO_MAP: {msg}");
                StatusText = $"Ошибка чтения сопоставления Typno: {msg}";
            }
        }

        private void AddTypnoRule()
        {
            var r = new MbTypnoMapRule();
            HookTypnoRule(r); // F33: автозаполнение Size при смене шаблона
            TypnoRules.Add(r);
            SelectedTypnoRule = r;
            StatusText = $"Правило Typno добавлено (не сохранено): {TypnoRules.Count}. " +
                         "Не забудьте «Сохранить настройки».";
        }

        private void DeleteTypnoRule()
        {
            if (SelectedTypnoRule == null) return;
            TypnoRules.Remove(SelectedTypnoRule);
            SelectedTypnoRule = null;
            StatusText = $"Правило Typno удалено (не сохранено): {TypnoRules.Count}.";
        }

        /// <summary>F14/F120: сохранить сопоставление «Typno → эталон» в SCADA_TYPNO_MAP
        /// (полная замена; строки без Typno отбрасываются; пустой «Эталон» допустим —
        /// тип эталона выбирается по M_DataType привязки).
        /// F150: возвращает число сохранённых строк (−1 — ошибка в error), warnCount —
        /// число предупреждений проверки направления (п.9); статус формирует вызывающий.</summary>
        private int SaveTypnoMapCore(out string? error, out int warnCount)
        {
            error = null;
            warnCount = 0;
            try
            {
                // п.9: direction validation — warn if Typno direction doesn't match template direction
                var warnings9 = ValidateTypnoDirections();
                int n = _s.ModbusBlocks.SaveTypnoMap(TypnoRules);
                _s.Log.Info($"F14: сопоставлений Typno сохранено: {n} (SCADA_TYPNO_MAP)");
                warnCount = warnings9.Count;
                if (warnings9.Count > 0)
                {
                    foreach (var w in warnings9) _s.Log.Warn(w);
                    System.Windows.MessageBox.Show(
                        string.Join("\n", warnings9.Take(15)),
                        "Направление Typno → шаблон (п.9)",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
                LoadTypnoRules(); // перечитать с ID
                return n;
            }
            catch (Exception ex)
            {
                error = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F14: ошибка сохранения SCADA_TYPNO_MAP: {error}");
                return -1;
            }
        }

        /// <summary>F14: команда сохранения только сопоставления Typno (в UI кнопки нет с F150 —
        /// используется «Сохранить настройки»; оставлена для программных вызовов).</summary>
        private void SaveTypnoMap()
        {
            int n = SaveTypnoMapCore(out string? error, out int warn);
            if (error != null)
            {
                StatusText = $"Ошибка сохранения сопоставления Typno: {error}";
                return;
            }
            string status = $"Сохранено сопоставлений Typno: {n}. (обычно достаточно «Сохранить настройки»)";
            if (warn > 0) status += $" Предупреждений (направление): {warn}.";
            StatusText = status;
        }

        /// <summary>п.9: направление Typno (по кодам функций сигналов из плана) ↔ направление
        /// шаблона (dataout=чтение / datain=запись). Несовпадение → предупреждение.</summary>
        private List<string> ValidateTypnoDirections()
        {
            var warnings = new List<string>();
            if (_built == null) return warnings;
            var typnoDir = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var packet in _built.Packets)
            {
                string dir = packet.IsWrite ? "запись" : "чтение";
                foreach (var b in packet.Bindings)
                {
                    string t = (b.Typno ?? "").Trim();
                    if (t.Length == 0) continue;
                    if (typnoDir.TryGetValue(t, out var existing))
                    {
                        if (existing != dir && existing != "смешанное") typnoDir[t] = "смешанное";
                    }
                    else typnoDir[t] = dir;
                }
            }
            var tmplDir = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in DataTemplates)
                if (!string.IsNullOrWhiteSpace(row.Name))
                    tmplDir[row.Name.Trim()] = row.IsLogic ? "логика"
                        : row.IsWrite ? "запись" : "чтение";
            foreach (var rule in TypnoRules)
            {
                string t = (rule.Typno ?? "").Trim();
                string tmpl = (rule.Template ?? "").Trim();
                if (t.Length == 0 || tmpl.Length == 0) continue;
                if (!typnoDir.TryGetValue(t, out var td)) continue;
                if (!tmplDir.TryGetValue(tmpl, out var md)) continue;
                if (md == "логика") continue;
                if (td != "смешанное" && md != td)
                    warnings.Add($"Typno «{t}» ({td}) → шаблон «{tmpl}» ({md}) — направление не совпадает");
            }
            return warnings;
        }

        /// <summary>F14/F120: заполнить грид уникальными Typno точек текущей таблицы
        /// с адресацией (M_PlcTag), ещё не добавленными; «Эталон» можно не задавать
        /// (пусто — тип эталона выбирается по M_DataType).</summary>
        private void FillTypnoRules()
        {
            try
            {
                var existing = new HashSet<string>(
                    TypnoRules.Select(r => r.Typno.Trim()), StringComparer.OrdinalIgnoreCase);
                int added = 0;
                foreach (var p in _s.Repo.GetAll())
                {
                    if (string.IsNullOrWhiteSpace(p.Modbus?.PlcTag)) continue;
                    string t = (p.Modbus?.MTypno ?? "").Trim(); // F124: Modbus — M_Typno
                    if (t.Length == 0 || !existing.Add(t)) continue;
                    var ruleNew = new MbTypnoMapRule { Typno = t };
                    HookTypnoRule(ruleNew); // F33: автозаполнение Size при выборе шаблона
                    TypnoRules.Add(ruleNew);
                    added++;
                }
                    StatusText = added > 0
                    ? $"Добавлено M_Typno из данных: {added} (всего {TypnoRules.Count}). " +
                      "Задайте шаблон привязок; «Эталон» можно оставить пустым — тип будет " +
                      "выбран по M_DataType. Затем «Сохранить настройки»."
                    : $"Новых Typno не найдено (всего {TypnoRules.Count}).";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F14: ошибка заполнения Typno из данных: {msg}");
                StatusText = $"Ошибка заполнения Typno: {msg}";
            }
        }

        /// <summary>F21: автосбор станций slave из IO_LIST (M_SlaveStation, M_SlaveIdMain,
        /// M_SlaveIdBackup, M_Speed, M_Timeout) с merge по Station: авто-поля (IP main/reserve,
        /// Speed, Timeout) обновляются, ручные (SlaveId, Protocol, Parity, StopBit, DataBit,
        /// Reverse, MaxLength) сохраняются, Protocol заполняется эвристикой для новых/пустых.
        /// Изменения применяются кнопкой «Сохранить настройки».</summary>
        private void FillSlaveRules()
        {
            try
            {
                var merged = ModbusBlockPlannerService.MergeSlaveRulesFromPoints(
                    SlaveRules.ToList(), _s.Repo.GetAll());
                SlaveRules.Clear();
                foreach (var r in merged)
                {
                    HookStationRule(r); // F53
                    SlaveRules.Add(r);
                }
                RenumberSlaveRules(); // F53: колонка «№»
                UpdateStationsHint(); // F53
                StatusText = $"Станций после автосбора: {merged.Count} (IP/скорость/таймаут — из IO_LIST, " +
                             "Protocol/UART — уточните вручную при необходимости) — сохраните кнопкой «Сохранить».";
                _s.Log.Info($"F21: автосбор станций из IO_LIST: {merged.Count} (SCADA_MB_SLAVE_RULES)");
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F21: ошибка автосбора станций из IO_LIST: {msg}");
                StatusText = $"Ошибка автосбора станций: {msg}";
            }
        }

        // F111: controlled write of station IP fields back to IO_LIST (only by button)
        private void WriteSlaveRulesToIoList()
        {
            try
            {
                var points = _s.Repo.GetAll();
                var byCs = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
                var bySt = new Dictionary<string, MbSlaveIdRule>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in SlaveRules)
                {
                    string st = (r.Station ?? "").Trim();
                    string ct = (r.Controller ?? "").Trim();
                    if (st.Length == 0) continue;
                    string key = ct + "|" + st;
                    if (!byCs.ContainsKey(key)) byCs[key] = r;
                    if (ct.Length == 0 && !bySt.ContainsKey(st)) bySt[st] = r;
                }
                int changedPoints = 0, changedFields = 0, skipped = 0;
                _s.Repo.BeginSession();
                try
                {
                    foreach (var point in points)
                    {
                        string st = (point.Modbus?.SlaveStation ?? "").Trim();
                        if (st.Length == 0) { skipped++; continue; }
                        string ct = (point.Identification.Controller ?? "").Trim();
                        MbSlaveIdRule? rule = null;
                        bool found = (ct.Length > 0 && byCs.TryGetValue(ct + "|" + st, out rule)) ||
                                     bySt.TryGetValue(st, out rule);
                        if (!found || rule == null) { skipped++; continue; }
                        var mb = point.Modbus ??= new Modbus();
                        int changed = ApplySlaveRuleToPoint(mb, rule);
                        if (changed == 0) continue;
                        _s.Repo.Update(point);
                        changedPoints++;
                        changedFields += changed;
                    }
                    _s.Repo.EndSession();
                }
                catch
                {
                    _s.Repo.AbortSession();
                    throw;
                }
                StatusText = $"Записано в IO_LIST: точек {changedPoints}, полей {changedFields}; без правила: {skipped}.";
                _s.Log.Info($"F111: write to IO_LIST: points={changedPoints}, fields={changedFields}, skipped={skipped}");
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F111: IO_LIST write error: {msg}");
                StatusText = "Ошибка записи в IO_LIST: " + msg;
            }
        }

        private static int ApplySlaveRuleToPoint(Modbus mb, MbSlaveIdRule r)
        {
            int n = 0;
            string ipMain = (r.IpMain ?? "").Trim();
            string ipReserve = (r.IpReserve ?? "").Trim();
            string maskMain = (r.IpMaskMain ?? "").Trim();
            string maskReserve = (r.IpMaskReserve ?? "").Trim();
            string portMain = (r.IpPortMain ?? "").Trim();
            string portReserve = (r.IpPortReserve ?? "").Trim();
            if (mb.IpMain != ipMain) { mb.IpMain = ipMain; n++; }
            if (mb.IpReserve != ipReserve) { mb.IpReserve = ipReserve; n++; }
            if (mb.IpMaskMain != maskMain) { mb.IpMaskMain = maskMain; n++; }
            if (mb.IpMaskReserve != maskReserve) { mb.IpMaskReserve = maskReserve; n++; }
            if (mb.IpPortMain != portMain) { mb.IpPortMain = portMain; n++; }
            if (mb.IpPortReserve != portReserve) { mb.IpPortReserve = portReserve; n++; }
            return n;
        }


        // ================== F22: залитые шаблоны (мастер / DataIn) ==================

        /// <summary>F22: перечитать список мастер-шаблонов блоков (SCADA_MASTER_TEMPLATES).</summary>
        private void LoadMasterTemplateList()
        {
            try
            {
                MasterTemplates.Clear();
                string tcpBefore = (Settings.MasterTcpTemplateName ?? "").Trim();
                string rtuBefore = (Settings.MasterRtuTemplateName ?? "").Trim();
                foreach (var t in _s.ModbusBlocks.LoadMasterTemplates()) MasterTemplates.Add(t);
                // F123: имена для колонки «Мастер-шаблон Modbus» правил Typno
                MasterTemplateNames.Clear();
                foreach (var t in MasterTemplates)
                    if (!string.IsNullOrWhiteSpace(t.Name) && !MasterTemplateNames.Contains(t.Name.Trim()))
                        MasterTemplateNames.Add(t.Name.Trim());
                ApplyDefaultMasterTemplateNames(MasterTemplates, Settings); // F125: TCP/RTU по протоколу
                // F134: явный выбор пользователя не должен «слетать» молча — сообщаем в журнал
                string tcpAfter = (Settings.MasterTcpTemplateName ?? "").Trim();
                string rtuAfter = (Settings.MasterRtuTemplateName ?? "").Trim();
                if (tcpBefore.Length > 0 && !string.Equals(tcpBefore, tcpAfter, StringComparison.OrdinalIgnoreCase))
                    _s.Log.Warn($"F134: основной TCP-шаблон «{tcpBefore}» больше не доступен — " +
                                $"назначен «{tcpAfter}» (F125)");
                if (rtuBefore.Length > 0 && !string.Equals(rtuBefore, rtuAfter, StringComparison.OrdinalIgnoreCase))
                    _s.Log.Warn($"F134: основной RTU-шаблон «{rtuBefore}» больше не доступен — " +
                                $"назначен «{rtuAfter}» (F125)");
                InvalidateTemplateCache(); // состав/имена шаблонов изменились — тело перечитается
                RefreshActiveTemplateText();
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F22: ошибка чтения SCADA_MASTER_TEMPLATES: {msg}");
                StatusText = $"Ошибка чтения списка мастер-шаблонов: {msg}";
            }
        }

        /// <summary>F22: перечитать список шаблонов привязок DataIn (SCADA_DATAIN_TEMPLATES).</summary>
        private void LoadDataInTemplateList()
        {
            try
            {
                DataInTemplates.Clear();
                foreach (var t in _s.ModbusBlocks.LoadDataInTemplates()) DataInTemplates.Add(t);
                RefreshDataTemplates(); // F31: обновить объединённый перечень
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F22: ошибка чтения SCADA_DATAIN_TEMPLATES: {msg}");
                StatusText = $"Ошибка чтения списка шаблонов DataIn: {msg}";
            }
        }

        // ================== F31: объединённый перечень data-шаблонов ==================

        /// <summary>F31: объединить dataout+datain в DataTemplates (поштучно — без Reset,
        /// чтобы не сбрасывать выбор/привязки) и дополнить DataOutTemplateNames именами
        /// DataIn: грид Typno «Шаблон привязок» ссылается на любой data-шаблон.</summary>
        private void RefreshDataTemplates()
        {
            string KindOf(string? body, string fallback)
            {
                var parsed = _dataOut.Parse(body ?? "");
                return ScadaDataOutXmlService.IsSimpleTemplate(parsed) ? "логика" : fallback;
            }
            var wanted = DataOutTemplates.Select(t =>
                    (KindOf(t.Body, "чтение"), t.Name, t.FilePath, t.Version, t.SavedAt,
                        TemplateModeOf(t.Mode, false)))
                .Concat(DataInTemplates.Select(t =>
                    (KindOf(t.Body, "запись"), t.Name, t.FilePath, t.Version, t.SavedAt,
                        TemplateModeOf(t.Mode, false))))
                // F119: логика — из SCADA_ALGO_TEMPLATES (единственное хранилище логики)
                .Concat(AlgoTemplates.Select(t =>
                    ("логика", t.Name, t.FilePath, t.Version, t.SavedAt,
                        TemplateModeOf(t.Mode, true)))).ToList();
            var seenKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            wanted = wanted.Where(w => seenKinds.Add(w.Item1 + "|" + w.Name)).ToList();
            foreach (var gone in DataTemplates
                .Where(r => !wanted.Any(w => string.Equals(w.Name, r.Name, StringComparison.OrdinalIgnoreCase)
                                          && w.Item1 == r.Kind)).ToList())
                DataTemplates.Remove(gone);
            foreach (var w in wanted)
            {
                var cur = DataTemplates.FirstOrDefault(r =>
                    string.Equals(r.Name, w.Name, StringComparison.OrdinalIgnoreCase) && r.Kind == w.Item1);
                if (cur == null)
                    DataTemplates.Add(new MbDataTemplateRow
                    {
                        Kind = w.Item1, Name = w.Name, FilePath = w.FilePath,
                        Version = w.Version, SavedAt = w.SavedAt, Mode = w.Item6
                    });
                else
                {
                    cur.FilePath = w.FilePath;
                    cur.Version = w.Version;
                    cur.SavedAt = w.SavedAt;
                    cur.Mode = w.Item6; // F119.8: режим шаблона
                }
            }
            foreach (var t in DataInTemplates)
                if (!DataOutTemplateNames.Any(n => string.Equals(n, t.Name, StringComparison.OrdinalIgnoreCase)))
                    DataOutTemplateNames.Add(t.Name);
            // F119: имена логических шаблонов тоже доступны правилу Typno «Шаблон привязок»
            foreach (var t in AlgoTemplates)
                if (!DataOutTemplateNames.Any(n => string.Equals(n, t.Name, StringComparison.OrdinalIgnoreCase)))
                    DataOutTemplateNames.Add(t.Name);
        }

        /// <summary>F31/F149: «Из файла…» — выбор XML-файла; импорт делает
        /// <see cref="ImportDataTemplateFile"/> (тестируемая часть без диалога).</summary>
        private void OpenDataTemplate()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "XML шаблон привязок (*.xml)|*.xml|Все файлы (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            ImportDataTemplateFile(dlg.FileName);
        }

        /// <summary>F149: подтверждение замены уже существующего шаблона (диалог Да/Нет).
        /// По умолчанию — MessageBox; смоук-тест подменяет обработчик, чтобы проверить отказ
        /// («Нет») и согласие («Да») без UI.</summary>
        public Func<string, bool> ConfirmTemplateReplace { get; set; } = DefaultConfirmReplace;

        private static bool DefaultConfirmReplace(string question) =>
            System.Windows.MessageBox.Show(question, "Замена шаблона",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question)
                == System.Windows.MessageBoxResult.Yes;

        /// <summary>F149: текст вопроса о замене: что уже есть, что станет и что будет
        /// с маппингом объектов (совпадение имён сохраняет колонку/литерал/режим).</summary>
        public static string ReplaceTemplateQuestion(string name, string oldKind, int oldVersion,
            string oldSavedAt, string newKind, int newVersion)
        {
            string was = $"{oldKind}, версия {oldVersion}" +
                         (string.IsNullOrWhiteSpace(oldSavedAt) ? "" : $", сохранён {oldSavedAt.Trim()}");
            return $"Шаблон «{name}» уже есть в перечне ({was}).\n\n" +
                   $"Заменить старый шаблон новым ({newKind}, версия {newVersion})?\n\n" +
                   "При замене: тело шаблона и файл-источник обновятся, версия и время импорта станут " +
                   "новыми; маппинг объектов сохранится только у объектов с такими же именами — " +
                   "строки объектов, которых нет в новом шаблоне, будут удалены.";
        }

        /// <summary>F149: максимальная версия шаблона по перечням (ALGO/DATAOUT/DATAIN) —
        /// база для «версия станет N» в вопросе о замене (ревизия сквозная).</summary>
        public int MaxTemplateVersionOf(string name)
        {
            string n = (name ?? "").Trim();
            int max = 0;
            foreach (var t in AlgoTemplates.Where(t => string.Equals((t.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase)))
                max = Math.Max(max, t.Version);
            foreach (var t in DataOutTemplates.Where(t => string.Equals((t.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase)))
                max = Math.Max(max, t.Version);
            foreach (var t in DataInTemplates.Where(t => string.Equals((t.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase)))
                max = Math.Max(max, t.Version);
            return max;
        }

        /// <summary>F149: объекты НОВОГО тела шаблона — имена, которые остаются в маппинге
        /// (объекты + текстовые «(Text)», F38/F44). Пустой набор — тело не разобрано:
        /// маппинг не чистим, причина в <paramref name="error"/>.</summary>
        public HashSet<string> VarsOfTemplateBody(string body, out string error)
        {
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in _dataOut.ParseTemplateObjects(body, out error))
            {
                string v = (o.Name ?? "").Trim();
                if (v.Length > 0) allowed.Add(v);
            }
            foreach (string t in _dataOut.ParseTextObjects(body))
            {
                string v = (t ?? "").Trim();
                if (v.Length > 0) allowed.Add(v);
            }
            return allowed;
        }

        /// <summary>F149: замена шаблона — из маппинга объектов удаляются строки объектов,
        /// которых нет в новом теле (скоуп по виду шаблона). Возвращает число удалённых строк;
        /// при неразобранном теле — 0 (маппинг не теряем) и причина в <paramref name="error"/>.</summary>
        public int PruneTemplateVarsForBody(string name, string body,
            ScadaDataOutXmlService.TemplateKind kind, out string error)
        {
            string scope = kind switch
            {
                ScadaDataOutXmlService.TemplateKind.Logic => ScadaTemplateStore.ScopeLogic,
                ScadaDataOutXmlService.TemplateKind.Write => ScadaTemplateStore.ScopeDataIn,
                _ => ScadaTemplateStore.ScopeDataOut
            };
            var allowed = VarsOfTemplateBody(body, out error);
            if (allowed.Count == 0) return 0;
            return _s.ModbusBlocks.PruneTemplateVars(scope, name, allowed);
        }


        /// <summary>F31: «В редактор» — тело строки перечня: чтение → редактор привязок
        /// Data_Out (режим «Код»); запись → сводка (генерация цепочек записи автоматическая).</summary>
        /// <summary>F31/F119/F149: импорт data-шаблона из XML-файла. Вид шаблона определяется
        /// по телу (логика → SCADA_ALGO_TEMPLATES, DataIn → запись, DataOut → чтение). Если
        /// шаблон с таким именем уже есть в перечне — спрашиваем о замене; при замене версия
        /// и время импорта обновляются, а из маппинга объектов удаляются строки объектов,
        /// которых нет в новом теле (совпавшие по имени сохраняют колонку/литерал/режим).
        /// false — импорт отменён (в БД ничего не записано).</summary>
        public bool ImportDataTemplateFile(string path)
        {
            try
            {
                // F129: декодирование файла (UTF-8/смешанная cp1251) + проверка недопустимых
                // для XML символов с окном-отчётом; импорт без решения пользователя не идёт
                string body = XmlTextGuard.ReadTextFile(path, out var textReport);
                string name = Path.GetFileNameWithoutExtension(path);
                if (textReport.Notes.Count > 0)
                    _s.Log.Info($"F129: «{name}»: {string.Join("; ", textReport.Notes)}");
                if (!TemplateXmlUi.ConfirmOrFix(name, ref body, out string fixNote))
                {
                    var rep = XmlTextGuard.Validate(body);
                    string why = rep.HasIssues ? rep.Message
                        : (textReport.Error.Length > 0 ? textReport.Error : "XML не разбирается");
                    _s.Log.Error($"F129: импорт data-шаблона «{name}» отменён — {why} ({path})");
                    StatusText = $"Импорт шаблона «{name}» отменён: {why}. " +
                                 "Шаблон в БД не записан (отчёт — в журнале).";
                    return false;
                }
                if (fixNote.Length > 0)
                {
                    _s.Log.Warn($"F129: «{name}»: {fixNote}");
                    StatusText = $"Импорт «{name}»: {fixNote}.";
                }
                var kind = ScadaDataOutXmlService.ClassifyTemplate(body);
                string newKind = kind switch
                {
                    ScadaDataOutXmlService.TemplateKind.Logic => "логика",
                    ScadaDataOutXmlService.TemplateKind.Write => "запись",
                    _ => "чтение"
                };
                // F149: шаблон с таким именем уже есть — спрашиваем о замене (раньше молча
                // перезаписывали тело: в перечне оставались старые версия/время и объекты)
                var existing = DataTemplates.FirstOrDefault(r =>
                    string.Equals((r.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    int newVersion = MaxTemplateVersionOf(name) + 1;
                    if (!ConfirmTemplateReplace(ReplaceTemplateQuestion(name, existing.Kind,
                            existing.Version, existing.SavedAt, newKind, newVersion)))
                    {
                        _s.Log.Info($"F149: импорт «{name}» отменён — шаблон уже есть " +
                                    $"({existing.Kind}, версия {existing.Version}); файл {path}");
                        StatusText = $"Импорт отменён: шаблон «{name}» уже есть в перечне " +
                                     $"({existing.Kind}, версия {existing.Version}); старое тело сохранено.";
                        return false;
                    }
                }
                int varsBefore = DataTemplateVars.Count(r =>
                    string.Equals((r.TemplateName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                var actualKind = kind == ScadaDataOutXmlService.TemplateKind.Write
                    ? _s.ModbusBlocks.SaveDataInTemplate(name, body, path)
                    : _s.ModbusBlocks.SaveDataOutTemplate(name, body, path); // логика уйдёт в ALGO
                // F149: замена — «старый шаблон удаляется полностью»: объекты, которых нет
                // в новом теле, из маппинга удаляются (совпавшие по имени остаются)
                int removedVars = PruneTemplateVarsForBody(name, body, actualKind, out string parseError);
                LoadAlgoTemplateList();
                LoadDataOutTemplateList();
                LoadDataInTemplateList();
                int varsKept = DataTemplateVars.Count(r =>
                    string.Equals((r.TemplateName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                FillDataTemplateVarsCore(true); // F33/F149: объекты нового тела — без модальных окон
                int addedVars = Math.Max(0, DataTemplateVars.Count(r =>
                    string.Equals((r.TemplateName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)) - varsKept);
                DataTemplateVarsView?.Refresh();
                string kindText = actualKind == ScadaDataOutXmlService.TemplateKind.Logic
                    ? "логика (SCADA_ALGO_TEMPLATES)"
                    : actualKind == ScadaDataOutXmlService.TemplateKind.Write
                        ? "запись DataIn"
                        : "чтение DataOut";
                SelectedDataTemplate = DataTemplates.FirstOrDefault(r =>
                    string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    ((r.IsLogic && actualKind == ScadaDataOutXmlService.TemplateKind.Logic) ||
                     r.IsWrite == (actualKind == ScadaDataOutXmlService.TemplateKind.Write) && !r.IsLogic));
                var row = DataTemplates.FirstOrDefault(r =>
                    string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
                string versionText = row != null ? $"версия {row.Version}, сохранён {row.SavedAt}" : "";
                // F149: что стало с маппингом объектов — видно в статусе окна
                string mapText = removedVars > 0 || addedVars > 0 || varsKept > 0
                    ? $" Маппинг объектов: оставлено {varsKept} (имена совпали), " +
                      $"удалено {Math.Max(0, varsBefore - varsKept)}, добавлено {addedVars} новых — " +
                      "проверьте и нажмите «Сохранить маппинг объектов»."
                    : "";
                if (parseError.Length > 0)
                    _s.Log.Warn($"F149: «{name}» — объекты нового тела не разобраны ({parseError}); " +
                                "маппинг объектов не чистился");
                StatusText = (existing != null ? "Шаблон заменён" : "Шаблон залит") +
                             $": «{name}» ({kindText}{(versionText.Length > 0 ? ", " + versionText : "")}; " +
                             $"{body.Length} симв.)" +
                             (existing != null
                                 ? $" — прежняя ревизия {existing.Version} заменена."
                                 : " — добавлен в перечень.") +
                             mapText + (fixNote.Length > 0 ? $" {fixNote}." : "");
                _s.Log.Info($"F149/F31: data-шаблон «{name}» сохранён из файла ({kindText}; {path}); " +
                            $"{(existing != null ? "замена" : "новый")}, {versionText}, " +
                            $"маппинг: удалено {removedVars}, добавлено {addedVars}");
                return true;
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F31: ошибка открытия data-шаблона: {msg}");
                StatusText = $"Ошибка открытия шаблона: {msg}";
                return false;
            }
        }

        /// <summary>F128: тело data-шаблона по строке перечня (ALGO → DATAOUT → DATAIN) —
        /// для окна предпросмотра POU.</summary>
        public string? TemplateBodyOf(MbDataTemplateRow? row)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Name)) return null;
            string n = row.Name.Trim();
            string? body = AlgoTemplates.FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))?.Body;
            if (string.IsNullOrWhiteSpace(body))
                body = DataOutTemplates.FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))?.Body;
            if (string.IsNullOrWhiteSpace(body))
                body = DataInTemplates.FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))?.Body;
            return body;
        }

        /// <summary>F31/F119/F134: «Удалить» — по виду строки: логика → SCADA_ALGO_TEMPLATES,
        /// запись → DATAIN, чтение → DATAOUT; имя основного шаблона очищается (F119.2).</summary>
        private void DeleteDataTemplate()
        {
            var r = SelectedDataTemplate;
            if (r == null) return;
            string where = r.IsLogic ? "SCADA_ALGO_TEMPLATES"
                : r.IsWrite ? "SCADA_DATAIN_TEMPLATES" : "SCADA_DATAOUT_TEMPLATES";
            string question = r.IsLogic
                ? $"Удалить логический шаблон «{r.Name}» из {where}?\n" +
                  "Привязки сигналов (SCADA_ALGO_BINDINGS) останутся; правила SCADA_TYPNO_MAP, " +
                  "ссылающиеся на шаблон, будут использовать основной шаблон."
                : $"Удалить шаблон «{r.Name}» ({r.Kind}) из {where}? Правила SCADA_TYPNO_MAP, " +
                  "ссылающиеся на него, будут использовать основной шаблон.";
            var ans = System.Windows.MessageBox.Show(question,
                r.IsLogic ? "Удаление логического шаблона" : "Удаление data-шаблона",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (ans != System.Windows.MessageBoxResult.Yes) return;
            try
            {
                int removed = _s.Templates.Delete(r.Name); // F119: чистит все три хранилища
                LoadAlgoTemplateList();
                LoadDataOutTemplateList();
                LoadDataInTemplateList();
                ForgetDeletedTemplate(r.Name); // F119.2: имя основного шаблона не воскрешаем
                SelectedDataTemplate = null;
                StatusText = removed > 0
                    ? $"Шаблон «{r.Name}» удалён ({where})."
                    : $"Шаблон «{r.Name}» не найден (возможно, уже удалён).";
                _s.Log.Info($"F31: data-шаблон «{r.Name}» удалён ({where}; найдено строк: {removed})");
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F31: ошибка удаления data-шаблона: {msg}");
                StatusText = $"Ошибка удаления шаблона: {msg}";
            }
        }

        /// <summary>F31: «Из файла…» — мастер-шаблон пакетов из XML-файла в SCADA_MASTER_TEMPLATES
        /// (Protocol — эвристика по имени: «RTU» → RTU, иначе TCP; шаблон становится выбранным).</summary>
        /// <summary>F31/F149: «Из файла…» — выбор XML-файла мастер-шаблона; импорт делает
        /// <see cref="ImportMasterTemplateFile"/> (тестируемая часть без диалога).</summary>
        private void OpenMasterTemplate()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "XML шаблон пакетов (*.xml)|*.xml|Все файлы (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            ImportMasterTemplateFile(dlg.FileName);
        }

        /// <summary>F31/F149: импорт мастер-шаблона пакетов из XML-файла в
        /// SCADA_MASTER_TEMPLATES (Protocol — эвристика по имени: «RTU» → RTU, иначе TCP;
        /// шаблон становится выбранным). Если мастер-шаблон с таким именем уже есть —
        /// спрашиваем о замене; при замене версия и время импорта обновляются.</summary>
        public bool ImportMasterTemplateFile(string path)
        {
            try
            {
                // F129: декодирование + проверка недопустимых символов XML (окно с отчётом)
                string body = XmlTextGuard.ReadTextFile(path, out var textReport);
                string name = Path.GetFileNameWithoutExtension(path);
                if (textReport.Notes.Count > 0)
                    _s.Log.Info($"F129: мастер-шаблон «{name}»: {string.Join("; ", textReport.Notes)}");
                if (!TemplateXmlUi.ConfirmOrFix(name, ref body, out string fixNote))
                {
                    var rep = XmlTextGuard.Validate(body);
                    string why = rep.HasIssues ? rep.Message
                        : (textReport.Error.Length > 0 ? textReport.Error : "XML не разбирается");
                    _s.Log.Error($"F129: импорт мастер-шаблона «{name}» отменён — {why} ({path})");
                    StatusText = $"Импорт мастер-шаблона «{name}» отменён: {why}. В БД не записан.";
                    return false;
                }
                if (fixNote.Length > 0) _s.Log.Warn($"F129: мастер-шаблон «{name}»: {fixNote}");
                // F149: мастер-шаблон с таким именем уже есть — спрашиваем о замене
                var existing = MasterTemplates.FirstOrDefault(t =>
                    string.Equals((t.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null &&
                    !ConfirmTemplateReplace(ReplaceTemplateQuestion(name,
                        $"мастер-шаблон {existing.Protocol}", existing.Version, existing.SavedAt,
                        $"мастер-шаблон {existing.Protocol}", existing.Version + 1)))
                {
                    _s.Log.Info($"F149: импорт мастер-шаблона «{name}» отменён — он уже есть " +
                                $"(версия {existing.Version}); файл {path}");
                    StatusText = $"Импорт отменён: мастер-шаблон «{name}» уже есть в перечне " +
                                 $"(версия {existing.Version}); старое тело сохранено.";
                    return false;
                }
                _s.ModbusBlocks.SaveMasterTemplate(name, body, "", path);
                LoadMasterTemplateList();
                SelectedMasterTemplate = MasterTemplates.FirstOrDefault(t =>
                    string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                bool rtu = name.Contains("RTU", StringComparison.OrdinalIgnoreCase);
                string protocol = rtu ? "RTU" : "TCP";
                // F134: если для протокола ещё нет активного шаблона — назначаем залитый,
                // иначе подсказываем кнопку «Сделать основным» (молчаливой тишины не остаётся)
                string activeForProtocol = rtu
                    ? (Settings.MasterRtuTemplateName ?? "").Trim()
                    : (Settings.MasterTcpTemplateName ?? "").Trim();
                bool assigned = false;
                if (activeForProtocol.Length == 0 || !MasterNameExists(activeForProtocol, protocol))
                {
                    if (rtu) Settings.MasterRtuTemplateName = name;
                    else Settings.MasterTcpTemplateName = name;
                    try { _s.ModbusBlocks.SaveSettings(Settings); } catch (Exception) { /* не блокируем импорт */ }
                    InvalidateTemplateCache();
                    CheckMasterTemplate();
                    RefreshActiveTemplateText();
                    assigned = true;
                }
                StatusText = (existing != null ? $"Мастер-шаблон «{name}» ({protocol}) заменён" 
                                               : $"Мастер-шаблон «{name}» ({protocol}) залит в БД") +
                             (assigned ? " и назначен основным для своего протокола."
                                       : " — чтобы использовать его по умолчанию, нажмите «Сделать основным».") +
                             (existing != null ? $" Прежняя ревизия {existing.Version} заменена." : "") +
                             (fixNote.Length > 0 ? $" {fixNote}." : "");
                _s.Log.Info($"F31/F149: мастер-шаблон из файла сохранён «{name}» ({path}); " +
                            $"{(existing != null ? "замена" : "новый")}; основной {(assigned ? "назначен" : "не менялся")}");
                return true;
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F31: ошибка открытия мастер-шаблона: {msg}");
                StatusText = $"Ошибка открытия мастер-шаблона: {msg}";
                return false;
            }
        }
        /// <summary>F22: «Удалить» мастер-шаблон (подтверждение; настройки TCP/RTU-выбора
        /// ссылающиеся на него — очищаются).</summary>
        private void DeleteMasterTemplate()
        {
            var t = SelectedMasterTemplate;
            if (t == null)
            {
                StatusText = "Выберите мастер-шаблон в списке «Мастер-блоки».";
                return;
            }
            var ans = System.Windows.MessageBox.Show(
                $"Удалить мастер-шаблон «{t.Name}» ({t.Protocol})? Настройки «TCP-шаблон»/" +
                "«RTU-шаблон», ссылающиеся на него, будут очищены.",
                "Удаление мастер-шаблона",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (ans != System.Windows.MessageBoxResult.Yes) return;
            try
            {
                bool removed = _s.ModbusBlocks.DeleteMasterTemplate(t.Name);
                bool wasActive = false;
                if (string.Equals(Settings.MasterTcpTemplateName, t.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Settings.MasterTcpTemplateName = "";
                    wasActive = true;
                }
                if (string.Equals(Settings.MasterRtuTemplateName, t.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Settings.MasterRtuTemplateName = "";
                    wasActive = true;
                }
                LoadMasterTemplateList(); // F134: перечитывает перечень + сбрасывает кэш/подписи
                if (wasActive)
                {
                    // F134: удалённый шаблон мог быть активным — очистку (или подстановку F125)
                    // сохраняем сразу, иначе в SCADA_MB_SETTINGS останется имя удалённого шаблона,
                    // а TemplateStatus описывал бы его до следующего «Построить превью».
                    try { _s.ModbusBlocks.SaveSettings(Settings); }
                    catch (Exception exSave)
                    {
                        _s.Log.Warn($"F134: выбор основного шаблона после удаления не сохранён: " +
                                    DbProbe.ClassifyMessage(exSave.Message));
                    }
                    CheckMasterTemplate();
                }
                string activeNote = "";
                if (wasActive)
                {
                    string tcpNow = (Settings.MasterTcpTemplateName ?? "").Trim();
                    string rtuNow = (Settings.MasterRtuTemplateName ?? "").Trim();
                    activeNote = " Основной: TCP — " + (tcpNow.Length > 0 ? $"«{tcpNow}»" : "нет") +
                                 "; RTU — " + (rtuNow.Length > 0 ? $"«{rtuNow}»" : "нет") + ".";
                }
                StatusText = (removed
                    ? $"Мастер-шаблон «{t.Name}» удалён."
                    : $"Шаблон «{t.Name}» не найден в SCADA_MASTER_TEMPLATES.") + activeNote;
                _s.Log.Info($"F22: мастер-шаблон удалён «{t.Name}» (найден: {removed})" +
                            (wasActive ? "; выбор основного пересчитан" : ""));
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F22: ошибка удаления мастер-шаблона: {msg}");
                StatusText = $"Ошибка удаления мастер-шаблона: {msg}";
            }
        }


        // ================== F34: маппинг входов мастер-шаблона (F23/F25) убран ==================
        // Входы SlaveId/Mode/Address/Count/TimeOut/IpOctet_1..4/Port заполняются автоматически
        // из плана пакета (ScadaTemplateXmlService.MasterInputValue); недостающие в шаблоне
        // связи синтезируются блоками-константами при экспорте.

        // ================== F33 (этап 7): маппинг объектов data-шаблонов ==================

        /// <summary>F135: ключ маппинга объектов — имя ВЫБРАННОЙ строки перечня «Data-шаблоны»
        /// («основного» data-шаблона нет; грид объектов фильтруется по той же строке).</summary>
        private string CurrentDataTemplateKey() => (_selectedDataTemplate?.Name ?? "").Trim();

        /// <summary>F115: имена объектов мастер-шаблонов (scope masterobj), чтобы не смешивать
        /// их с объектами логических data-шаблонов.</summary>
        private HashSet<string> LoadMasterObjectNames()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var byKey = _s.ModbusBlocks.LoadTemplateVarsAll("masterobj", out var legacy);
                foreach (var list in byKey.Values)
                    foreach (var v in list)
                        if (!string.IsNullOrWhiteSpace(v.Var)) set.Add(v.Var.Trim());
                foreach (var v in legacy)
                    if (!string.IsNullOrWhiteSpace(v.Var)) set.Add(v.Var.Trim());
            }
            catch (Exception ex)
            {
                _s.Log.Error("F115: ошибка чтения объектов мастер-шаблонов: " +
                    DbProbe.ClassifyMessage(ex.Message));
            }
            return set;
        }

        /// <summary>F115: собственные объекты XML логического шаблона (переменные + [TEXT]).</summary>
        private HashSet<string> OwnObjectNames(string? body)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in _dataOut.ParseTemplateObjects(body))
                if (!string.IsNullOrWhiteSpace(o.Name)) set.Add(o.Name.Trim());
            foreach (var o in _dataOut.ParseTextObjects(body))
                if (!string.IsNullOrWhiteSpace(o)) set.Add(o.Trim());
            return set;
        }

        private bool IsLogicDataTemplate(string name) =>
            DataTemplates.Any(r => r.IsLogic &&
                string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>F115: убрать из БД старые master-объекты, попавшие в dataout/datain
        /// логического шаблона (наследие F52), не входящие в его XML.</summary>
        private int CleanupMasterObjectRowsFromLogicTemplates(HashSet<string> masterNames)
        {
            if (masterNames.Count == 0) return 0;
            int removed = 0;
            // F119.1: у логики свой scope «logic»; строки прежних версий (dataout) тоже чистим
            foreach (var t in AlgoTemplates)
            {
                var own = OwnObjectNames(t.Body);
                removed += _s.ModbusBlocks.CleanupMasterObjectRows(
                    ScadaTemplateStore.ScopeLogic, t.Name, masterNames, own);
                removed += _s.ModbusBlocks.CleanupMasterObjectRows(
                    ScadaTemplateStore.ScopeDataOut, t.Name, masterNames, own); // легаси pre-1.15
            }
            foreach (var t in DataOutTemplates)
                if (IsLogicDataTemplate(t.Name))
                    removed += _s.ModbusBlocks.CleanupMasterObjectRows(
                        "dataout", t.Name, masterNames, OwnObjectNames(t.Body));
            foreach (var t in DataInTemplates)
                if (IsLogicDataTemplate(t.Name))
                    removed += _s.ModbusBlocks.CleanupMasterObjectRows(
                        "datain", t.Name, masterNames, OwnObjectNames(t.Body));
            return removed;
        }

        /// <summary>F33: перечитать строки маппинга объектов data-шаблонов (SCADA_TEMPLATE_VARS
        /// scope dataout/datain — по каждому сохранённому шаблону). F34: дополнительно строки
        /// ключа текущего шаблона редактора (шаблон мог не сохраняться в перечень).</summary>
        private void LoadDataTemplateVars()
        {
            var swPerf = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // F115: master-объекты (F101 scope masterobj) не должны показываться как
                // объекты логических data-шаблонов; старые строки F52 удаляем из БД.
                var masterNames = LoadMasterObjectNames();
                int cleaned = CleanupMasterObjectRowsFromLogicTemplates(masterNames);
                if (cleaned > 0)
                    _s.Log.Info($"F115: удалено мастер-объектов из логических data-шаблонов: {cleaned}");
                var logicNames = new HashSet<string>(
                    DataTemplates.Where(r => r.IsLogic).Select(r => r.Name)
                        .Concat(AlgoTemplates.Select(t => t.Name)),
                    StringComparer.OrdinalIgnoreCase);
                DataTemplateVars.Clear();
                // F38: текстовые объекты ([TEXT] примитивов основного шаблона) хранятся тем же
                // scope (dataout), но помечены суффиксом «(Text)» в Var — Direction «текст»
                static string DirectionOf(string scope, string varName) =>
                    varName.EndsWith("(Text)", StringComparison.OrdinalIgnoreCase)
                        ? "текст"
                        : scope == "datain" ? "запись" : "чтение";
                // F119: у логического шаблона направление — «логика» (не чтение/запись)
                string DirFor(string templateName, string scope, string varName) =>
                    logicNames.Contains(templateName) ? "логика" : DirectionOf(scope, varName);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                // F45: скоупы — отдельные запросы (раньше: запрос на каждый шаблон + EnsureTables
                // на каждый — N×~20 открытий соединений при открытии окна F13)
                var outByKey = _s.ModbusBlocks.LoadTemplateVarsAll(
                    ScadaTemplateStore.ScopeDataOut, out var outLegacy);
                var inByKey = _s.ModbusBlocks.LoadTemplateVarsAll(
                    ScadaTemplateStore.ScopeDataIn, out var inLegacy);
                // F119.1: маппинг объектов логики — собственный scope «logic»
                var logicByKey = _s.ModbusBlocks.LoadTemplateVarsAll(
                    ScadaTemplateStore.ScopeLogic, out var logicLegacy);
                // легаси pre-1.15: строки логики лежали в dataout — читаем как fallback
                var logicLegacyAll = logicLegacy.Concat(outLegacy).ToList();
                List<MbTemplateVar> LogicOwn(string name)
                {
                    var dict = new Dictionary<string, MbTemplateVar>(StringComparer.OrdinalIgnoreCase);
                    if (outByKey.TryGetValue(name, out var oldRows))
                        foreach (var v in oldRows)
                            if (!string.IsNullOrWhiteSpace(v.Var)) dict[v.Var] = v;
                    if (logicByKey.TryGetValue(name, out var newRows))
                        foreach (var v in newRows)
                            if (!string.IsNullOrWhiteSpace(v.Var)) dict[v.Var] = v;
                    return dict.Values.ToList();
                }
                foreach (var t in DataOutTemplates)
                    foreach (var v in ModbusBlockPlannerService.MergeTemplateVars(
                        outByKey.TryGetValue(t.Name, out var own) ? own : new(), outLegacy))
                        if (!(logicNames.Contains(t.Name) && masterNames.Contains((v.Var ?? "").Trim())) &&
                            seen.Add(t.Name + "|" + v.Var))
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            {
                                TemplateName = t.Name, Direction = DirFor(t.Name, "dataout", v.Var ?? ""), Var = v.Var ?? "",
                                IoColumn = v.IoColumn, Literal = v.Literal,
                                BitMode = IsTagnameTemplate(t.Name) ? "" : v.BitMode,
                                BitNo = IsTagnameTemplate(t.Name) ? "" : v.BitNo,
                                ModeEditable = !IsTagnameTemplate(t.Name) // F119.9
                            });
                // F119/F119.1: маппинг объектов ЛОГИЧЕСКИХ шаблонов (SCADA_ALGO_TEMPLATES) —
                // scope «logic» под именем шаблона (легаси dataout читается как fallback)
                foreach (var t in AlgoTemplates)
                    foreach (var v in ModbusBlockPlannerService.MergeTemplateVars(
                        LogicOwn(t.Name), logicLegacyAll))
                        if (!masterNames.Contains((v.Var ?? "").Trim()) &&
                            seen.Add(t.Name + "|" + v.Var))
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            {
                                TemplateName = t.Name, Direction = "логика", Var = v.Var ?? "",
                                IoColumn = v.IoColumn, Literal = v.Literal,
                                // F119.9: у Tagname-шаблона режим объекта не показывается
                                BitMode = IsTagnameTemplate(t.Name) ? "" : v.BitMode,
                                BitNo = IsTagnameTemplate(t.Name) ? "" : v.BitNo,
                                ModeEditable = !IsTagnameTemplate(t.Name)
                            });
                foreach (var t in DataInTemplates)
                    foreach (var v in ModbusBlockPlannerService.MergeTemplateVars(
                        inByKey.TryGetValue(t.Name, out var own) ? own : new(), inLegacy))
                        if (!(logicNames.Contains(t.Name) && masterNames.Contains((v.Var ?? "").Trim())) &&
                            seen.Add(t.Name + "|" + v.Var))
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            {
                                TemplateName = t.Name, Direction = DirFor(t.Name, "datain", v.Var ?? ""), Var = v.Var ?? "",
                                IoColumn = v.IoColumn, Literal = v.Literal,
                                BitMode = IsTagnameTemplate(t.Name) ? "" : v.BitMode,
                                BitNo = IsTagnameTemplate(t.Name) ? "" : v.BitNo,
                                ModeEditable = !IsTagnameTemplate(t.Name)
                            });
                // F34/F135: строки маппинга выбранного шаблона видны, даже если он ещё не попал
                // в перечни (например, только что сохранён из окна «Код»)
                string cur = CurrentDataTemplateKey();
                if (cur.Length > 0 &&
                    !DataOutTemplates.Any(t => string.Equals(t.Name, cur, StringComparison.OrdinalIgnoreCase)) &&
                    !DataInTemplates.Any(t => string.Equals(t.Name, cur, StringComparison.OrdinalIgnoreCase)) &&
                    !AlgoTemplates.Any(t => string.Equals(t.Name, cur, StringComparison.OrdinalIgnoreCase)))
                    foreach (var v in ModbusBlockPlannerService.MergeTemplateVars(
                        LogicOwn(cur), logicLegacyAll))
                        if (!(logicNames.Contains(cur) && masterNames.Contains((v.Var ?? "").Trim())) &&
                            seen.Add(cur + "|" + v.Var))
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            {
                                TemplateName = cur, Direction = DirFor(cur, "dataout", v.Var ?? ""), Var = v.Var ?? "",
                                IoColumn = v.IoColumn, Literal = v.Literal,
                                BitMode = IsTagnameTemplate(cur) ? "" : v.BitMode,
                                BitNo = IsTagnameTemplate(cur) ? "" : v.BitNo,
                                ModeEditable = !IsTagnameTemplate(cur)
                            });
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F33: ошибка чтения маппинга объектов data-шаблонов: {msg}");
            }
            ApplyBitModeDefaults(); // F80: дефолты режима «Адрес»/«Адрес/бит»
            _s.Log.Info($"F45 PERF: LoadDataTemplateVars ({DataTemplateVars.Count} строк) — " +
                        $"{swPerf.ElapsedMilliseconds} мс");
        }

        /// <summary>F33: дополнить перечень объектами-переменными всех data-шаблонов (блоки
        /// 31/34 вне цепочки источников; функции — вне таблицы); заведённые строки
        /// (шаблон + объект) не затираются. F34: объекты включают блок-приёмник (DCSTAG);
        /// текущий шаблон редактора обходится, даже если не сохранён в перечне.</summary>
        private void FillDataTemplateVars() => FillDataTemplateVarsCore(false);

        /// <summary>F149: ядро «Заполнить из шаблонов» с «тихим» режимом для импорта/замены
        /// шаблона (не перебивает статус замены и не показывает модальные окна).</summary>
        private int FillDataTemplateVarsCore(bool quiet)
        {
            try
            {
                var have = new HashSet<string>(
                    DataTemplateVars.Select(r => r.TemplateName + "|" + r.Var),
                    StringComparer.OrdinalIgnoreCase);
                int added = 0;
                var problems = new List<string>(); // F129: причины, по которым объектов нет
                foreach (var t in DataOutTemplates)
                    foreach (var o in TemplateObjectsOf(t.Name, t.Body, problems))
                        if (have.Add(t.Name + "|" + o.Name))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "чтение", Var = o.Name });
                            added++;
                        }
                foreach (var t in DataInTemplates)
                    foreach (var o in TemplateObjectsOf(t.Name, t.Body, problems))
                        if (have.Add(t.Name + "|" + o.Name))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "запись", Var = o.Name });
                            added++;
                        }
                // F119: объекты логических шаблонов (SCADA_ALGO_TEMPLATES)
                foreach (var t in AlgoTemplates)
                    foreach (var o in TemplateObjectsOf(t.Name, t.Body, problems))
                        if (have.Add(t.Name + "|" + o.Name))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "логика", Var = o.Name });
                            added++;
                        }
                // F44: текстовые объекты ([TEXT]=…) САМИХ data-шаблонов — примитивы их
                // OnePOU клонируются с каждой цепочкой в файл привязок (см. Write);
                // объект получает ключ ИМЕНИ своего шаблона (MB_AI_REAL32: Comment(Text)),
                // Direction «текст»; для основного шаблона (ключ cur) — ниже, F38
                foreach (var t in DataOutTemplates)
                    foreach (var o in _dataOut.ParseTextObjects(t.Body))
                        if (have.Add(t.Name + "|" + o))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "текст", Var = o });
                            added++;
                        }
                foreach (var t in DataInTemplates)
                    foreach (var o in _dataOut.ParseTextObjects(t.Body))
                        if (have.Add(t.Name + "|" + o))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "текст", Var = o });
                            added++;
                        }
                // F119: текстовые объекты [TEXT] логических шаблонов (SCADA_ALGO_TEMPLATES)
                foreach (var t in AlgoTemplates)
                    foreach (var o in _dataOut.ParseTextObjects(t.Body))
                        if (have.Add(t.Name + "|" + o))
                        {
                            DataTemplateVars.Add(new MbDataTemplateVarRow
                            { TemplateName = t.Name, Direction = "текст", Var = o });
                            added++;
                        }
                // F38/F135: текстовые объекты [TEXT] основного data-шаблона больше не собираются —
                // «основного» шаблона нет, тексты всех шаблонов добавляются выше (по перечням)
                // F52: объекты основного МАСТЕР-шаблона раньше добавлялись сюда под ключом
                // текущего data-шаблона. Начиная с F101 они ведутся отдельно в MasterObjectVars
                // (scope masterobj); старый блок удалён (F115) — иначе master-объекты
                // сохранялись как dataout-маппинг и попадали в логические шаблоны.
                // F119.9: у шаблонов с режимом Tagname режим объекта не показывается/не применяется
                foreach (var r in DataTemplateVars)
                {
                    bool tag = IsTagnameTemplate(r.TemplateName);
                    r.ModeEditable = !tag;
                    if (tag) { r.BitMode = ""; r.BitNo = ""; }
                }
                ApplyBitModeDefaults(); // F80: дефолты режима для новых строк
                // F129: ошибки разбора шаблонов больше не «глотаются» — причина в статус/журнал.
                // Раньше ParseTemplateObjects ловил исключение и возвращал пустой список,
                // и «Заполнить из шаблона» молча ничего не находил (например, на экспорте POU
                // SCADA с недопустимым символом 0x08 в атрибуте KLPath).
                string problemText = problems.Count > 0
                    ? string.Join("; ", problems.Distinct(StringComparer.OrdinalIgnoreCase))
                    : "";
                if (problemText.Length > 0)
                    _s.Log.Warn($"F129: «Заполнить из шаблонов» — {problemText}");
                if (quiet) return added; // F149: тихий режим — статус замены не перебиваем
                StatusText = added > 0
                    ? $"Объектов data-шаблонов добавлено: {added} (всего {DataTemplateVars.Count}). " +
                      "Задайте колонку/шаблон или литерал и «Сохранить маппинг объектов»." +
                      (problemText.Length > 0 ? $" Внимание: {problemText}." : "")
                    : $"Новых объектов data-шаблонов не найдено (всего {DataTemplateVars.Count})." +
                      (problemText.Length > 0 ? $" Причина: {problemText}." : "");
                if (added == 0 && problemText.Length > 0)
                    System.Windows.MessageBox.Show(
                        "Объекты из шаблонов не найдены:\r\n\r\n" +
                        string.Join("\r\n", problems.Distinct(StringComparer.OrdinalIgnoreCase).Take(10)) +
                        (problems.Count > 10 ? "\r\n…" : "") +
                        "\r\n\r\nШаблон с ошибкой в БД не сохраняется. Откройте его («Код») и проверьте " +
                        "недопустимые для XML символы (0x00–0x1F, кроме Tab/LF/CR) — при импорте " +
                        "предлагается замена на \\b.",
                        "Объекты data-шаблонов", System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                return added;
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F33: ошибка заполнения объектов data-шаблонов: {msg}");
                StatusText = $"Ошибка заполнения объектов data-шаблонов: {msg}";
                return 0;
            }
        }

        /// <summary>F129: объекты шаблона + причина, если разбор не дал ни одного объекта
        /// (недопустимые символы XML, структурная ошибка). Причина копится в problems
        /// и показывается в статусе/журнале — «молчаливого» пустого списка больше нет.</summary>
        private List<ScadaDataOutXmlService.TemplateObject> TemplateObjectsOf(
            string name, string? body, List<string> problems)
        {
            var objects = _dataOut.ParseTemplateObjects(body, out string error);
            if (error.Length > 0) problems.Add($"{name}: {error}");
            return objects;
        }

        /// <summary>F80: дефолты режима привязки для строк без режима — объект «Bit0..Bit15» →
        /// «Адрес/бит» + номер бита (значение M_Bit 0..15), остальные → «Адрес». Режим,
        /// заданный пользователем, не перезаписывается. Вызывается после загрузки и заполнения.</summary>
        private void ApplyBitModeDefaults()
        {
            foreach (var r in DataTemplateVars)
            {
                // F119.9: у шаблона в режиме Tagname режим объекта не применяется (пусто/disabled)
                if (!r.ModeEditable) { r.BitMode = ""; r.BitNo = ""; continue; }
                if (!string.IsNullOrWhiteSpace(r.BitMode)) continue;
                string vn = (r.Var ?? "").Trim();
                if (vn.Length > 3 && vn.StartsWith("Bit", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(vn.AsSpan(3), out int bi) && bi >= 0 && bi <= 16 &&
                    string.Equals(vn, "Bit" + bi, StringComparison.OrdinalIgnoreCase))
                {
                    r.BitMode = "Адрес/бит";
                    r.BitNo = bi.ToString();
                }
                else r.BitMode = "Адрес";
            }
        }

        /// <summary>F33/F119.1: сохранить маппинг объектов (SCADA_TEMPLATE_VARS; полная замена
        /// строк [scope][имя шаблона]). Скоуп определяется ВИДОМ шаблона: логика → «logic»,
        /// запись → «datain», чтение → «dataout» (строки [TEXT] наследуют скоуп шаблона).</summary>
        /// <summary>F127: настройки объекта (Колонка/шаблон, Начальное значение, Режим, Бит).
        /// Бит берётся только при режиме «Адрес/бит»; при «Адрес» он недоступен и не копируется.</summary>
        public static DataVarProps ObjectProps(MbDataTemplateVarRow r)
        {
            string mode = (r.BitMode ?? "").Trim();
            string bit = string.Equals(mode, "Адрес/бит", StringComparison.OrdinalIgnoreCase)
                ? (r.BitNo ?? "").Trim() : "";
            return new DataVarProps((r.IoColumn ?? "").Trim(), (r.Literal ?? "").Trim(), mode, bit);
        }

        /// <summary>F127: вставить настройки в строку. Колонка/литерал — всегда; режим и бит —
        /// только если приёмник не Tagname и режим в источнике был; бит — только для «Адрес/бит».
        /// true — режим/бит пропущены (недоступны для этого шаблона).</summary>
        public static bool ApplyObjectProps(MbDataTemplateVarRow target, DataVarProps p)
        {
            target.IoColumn = p.IoColumn;
            target.Literal = p.Literal;
            bool modeSkipped = false;
            if (p.BitMode.Length > 0 && target.ModeEditable)
            {
                target.BitMode = p.BitMode;
                target.BitNo = string.Equals(p.BitMode, "Адрес/бит", StringComparison.OrdinalIgnoreCase)
                    ? p.BitNo : "";
            }
            else modeSkipped = true;
            return modeSkipped;
        }

        /// <summary>F127: вставка свойств шаблона по совпадению имён объектов (IgnoreCase).</summary>
        public static (int Applied, int Skipped, int ModeSkipped) ApplyTemplateProps(
            IEnumerable<MbDataTemplateVarRow> rows, IReadOnlyDictionary<string, DataVarProps> byVar)
        {
            int applied = 0, skipped = 0, modeSkipped = 0;
            foreach (var r in rows)
            {
                if (!byVar.TryGetValue((r.Var ?? "").Trim(), out var p)) { skipped++; continue; }
                if (ApplyObjectProps(r, p)) modeSkipped++;
                applied++;
            }
            return (applied, skipped, modeSkipped);
        }

        /// <summary>F127: «Копировать свойство объекта» (правая кнопка на строке).</summary>
        private void CopyObjectProps(MbDataTemplateVarRow? row)
        {
            if (row == null) return;
            _copiedObjProps = ObjectProps(row);
            _copiedObjName = (row.Var ?? "").Trim();
            StatusText = $"Скопированы настройки объекта «{_copiedObjName}» (шаблон «{row.TemplateName}»).";
        }

        /// <summary>F127: «Вставить свойство объекта» (правая кнопка на строке приёмника).</summary>
        private void PasteObjectProps(MbDataTemplateVarRow? row)
        {
            if (row == null || _copiedObjProps == null) return;
            bool skipped = ApplyObjectProps(row, _copiedObjProps);
            DataTemplateVarsView?.Refresh(); // F127.1: сразу видно вставленные значения
            StatusText = $"Вставлены настройки «{_copiedObjName}» в объект «{row.Var}»" +
                (skipped ? " (режим/бит пропущены: недоступны для этого шаблона)." : ".") +
                " Не забудьте «Сохранить маппинг объектов».";
        }

        /// <summary>F127: «Копировать свойства шаблона» — снимок объектов выбранного шаблона.</summary>
        private void CopyTemplateProps(MbDataTemplateRow? tpl)
        {
            if (tpl == null) return;
            var map = new Dictionary<string, DataVarProps>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in DataTemplateVars)
                if (string.Equals((r.TemplateName ?? "").Trim(), tpl.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    map[(r.Var ?? "").Trim()] = ObjectProps(r);
            _copiedTplProps = map;
            _copiedTplName = tpl.Name;
            StatusText = $"Скопированы свойства шаблона «{tpl.Name}»: объектов {map.Count}.";
        }

        /// <summary>F127: «Вставить свойства шаблона» — только совпадающие имена объектов.</summary>
        private void PasteTemplateProps(MbDataTemplateRow? tpl)
        {
            if (tpl == null || _copiedTplProps == null) return;
            var rows = DataTemplateVars.Where(r => string.Equals((r.TemplateName ?? "").Trim(), tpl.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            var res = ApplyTemplateProps(rows, _copiedTplProps);
            StatusText = $"Свойства «{_copiedTplName}» → «{tpl.Name}»: вставлено {res.Applied}, " +
                $"пропущено по именам {res.Skipped}" +
                (res.ModeSkipped > 0 ? $", режим/бит пропущены у {res.ModeSkipped}" : "") +
                ". Не забудьте «Сохранить маппинг объектов».";
            DataTemplateVarsView?.Refresh();
        }

        private void SaveDataTemplateVars()
        {
            try
            {
                var logicNames = new HashSet<string>(
                    DataTemplates.Where(r => r.IsLogic).Select(r => r.Name)
                        .Concat(AlgoTemplates.Select(t => t.Name)),
                    StringComparer.OrdinalIgnoreCase);
                string ScopeOf(MbDataTemplateVarRow r)
                {
                    string name = r.TemplateName.Trim();
                    if (logicNames.Contains(name)) return ScadaTemplateStore.ScopeLogic;
                    bool write = r.Direction == "запись" || DataTemplateVars.Any(x =>
                        x.Direction == "запись" &&
                        string.Equals(x.TemplateName.Trim(), name, StringComparison.OrdinalIgnoreCase));
                    return write ? ScadaTemplateStore.ScopeDataIn : ScadaTemplateStore.ScopeDataOut;
                }
                int total = 0;
                foreach (var g in DataTemplateVars
                             .Where(r => r.TemplateName.Trim().Length > 0 && r.Var.Trim().Length > 0)
                             .GroupBy(r => (Scope: ScopeOf(r), Name: r.TemplateName.Trim())))
                {
                    var rows = g.Select(r => new MbTemplateVar
                    {
                        Var = r.Var.Trim(), IoColumn = r.IoColumn.Trim(), Literal = r.Literal.Trim(),
                        // F119.9: для Tagname-шаблонов режим объекта не хранится (пусто)
                        BitMode = IsTagnameTemplate(r.TemplateName) ? "" : r.BitMode.Trim(),
                        BitNo = IsTagnameTemplate(r.TemplateName) ? ""
                            : (r.BitMode.Trim().IndexOf('/') >= 0 ? r.BitNo.Trim() : "")
                    }).ToList();
                    total += _s.ModbusBlocks.SaveTemplateVars(g.Key.Scope, g.Key.Name, rows);
                }
                _s.Log.Info($"F33: маппинг объектов data-шаблонов сохранён: {total} строк");
                StatusText = $"Сохранено строк маппинга объектов: {total}.";
                LoadDataTemplateVars(); // перечитать
                LoadMasterObjectVars(); // F101
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error($"F33: ошибка сохранения маппинга объектов: {msg}");
                StatusText = $"Ошибка сохранения маппинга объектов: {msg}";
            }
        }

        /// <summary>F34: окончание редактирования ячейки превью пакета (CellEditEnding) —
        /// пересчёт зависимых полей: вход Address (формат «регистр + адрес») и привязки
        /// (смещение/путь DataOut/In от начального адреса). Экспорт использует те же
        /// экземпляры MbPacketPlan — правки применяются автоматически.</summary>
        public void NotifyPacketEdited(MbPacketPlan? packet)
        {
            if (packet == null || _built == null) return;
            packet.AddressInput = ScadaTemplateXmlService.FormatBlockAddress(
                packet.Address, packet.FuncCode, Settings.FormatAddress);
            foreach (var b in packet.Bindings)
            {
                b.Offset = b.Address - packet.Address;
                string exprField = packet.IsWrite ? "DataIn" : "DataOut";
                b.DataOutExpr = $"{packet.MasterName}.{exprField}[" +
                    $"{ModbusBlockPlannerService.DataOutByteIndex(b.Offset, packet.IsBit)}]";
            }
            // F61: привязки внизу — по выбору пакета превью (те же объекты MbBinding —
            // пересоздание строк синхронизирует смещения/пути после правки адреса)
            RefreshBindingsView();
        }

        /// <summary>F85: пометить M_GEN_STS по сформированным data-шаблонам: сигналы из
        /// привязок пакетов — «сгенерирован», остальные строки очищаются.</summary>
        private void MarkGenerated(IReadOnlyList<MbPacketPlan> packets)
        {
            try
            {
                var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in packets)
                    foreach (var b in p.Bindings)
                    {
                        if (!string.IsNullOrWhiteSpace(b.Tag)) tags.Add(b.Tag.Trim());
                        foreach (var sh in b.SharedTags)
                            if (!string.IsNullOrWhiteSpace(sh)) tags.Add(sh.Trim());
                    }
                int n = _s.ModbusBlocks.MarkGenerationStatus(_s.Repo.TableName, tags);
                if (n > 0) _s.Log.Info($"F85: M_GEN_STS проставлен: {n} строк");
            }
            catch (Exception ex)
            {
                _s.Log.Error($"F85: ошибка записи M_GEN_STS: {ex.Message}");
            }
        }

        /// <summary>F101: перечитать строки перечня «Объекты мастер-шаблона»
        /// (SCADA_TEMPLATE_VARS scope masterobj, по каждому мастер-шаблону).</summary>
        private void LoadMasterObjectVars()
        {
            try
            {
                MasterObjectVars.Clear();
                var byKey = _s.ModbusBlocks.LoadTemplateVarsAll("masterobj", out var legacy);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in MasterTemplates)
                    foreach (var v in ModbusBlockPlannerService.MergeTemplateVars(
                        byKey.TryGetValue(t.Name, out var own) ? own : new(), legacy))
                        if (seen.Add(t.Name + "|" + v.Var))
                            MasterObjectVars.Add(new MbDataTemplateVarRow
                            {
                                TemplateName = t.Name, Var = v.Var,
                                IoColumn = v.IoColumn, Literal = v.Literal,
                                NameSuffix = v.NameSuffix
                            });
                RefreshMasterObjEndings(); // F150: колонка «По шаблону»
                MasterObjectVarsView?.Refresh();
            }
            catch (Exception ex)
            {
                _s.Log.Error("F101: ошибка загрузки перечня объектов мастер-шаблона: " +
                    DbProbe.ClassifyMessage(ex.Message));
            }
        }

        /// <summary>F101: плоская карта перечня «Объекты мастер-шаблона» для экспорта:
        /// «шаблонное имя объекта → строка»; при совпадении имён приоритет — строки
        /// активных мастер-шаблонов (TCP/RTU из настроек).</summary>
        private System.Collections.Generic.Dictionary<string,
            (string NameSuffix, string IoColumn, string Literal)> BuildMasterObjMap()
        {
            var map = new System.Collections.Generic.Dictionary<string,
                (string NameSuffix, string IoColumn, string Literal)>(StringComparer.OrdinalIgnoreCase);
            void AddRow(MbDataTemplateVarRow r)
            {
                string k = r.Var.Trim();
                if (k.Length == 0 || map.ContainsKey(k)) return;
                map[k] = (r.NameSuffix?.Trim() ?? "", r.IoColumn?.Trim() ?? "", r.Literal?.Trim() ?? "");
            }
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string tk = (Settings.MasterTcpTemplateName ?? "").Trim();
            string rk = (Settings.MasterRtuTemplateName ?? "").Trim();
            if (tk.Length > 0) active.Add(tk);
            if (rk.Length > 0) active.Add(rk);
            foreach (var r in MasterObjectVars)
                if (active.Contains(r.TemplateName.Trim())) AddRow(r);
            foreach (var r in MasterObjectVars) AddRow(r);
            return map;
        }

        /// <summary>F150: окончания имён из шаблона для строк выбранного мастер-шаблона —
        /// хвост после имени блока мастера («.Busy», «.Error», «_LINK»), колонка «По шаблону».
        /// Показывает, что подставится при пустом «Окончании» (в БД не пишется).</summary>
        private void RefreshMasterObjEndings()
        {
            var t = SelectedMasterTemplate;
            if (t == null) return;
            try
            {
                var endings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in _s.ModbusBlocksXml.ParseMasterTemplateObjects(t.Body))
                    endings[o.Name] = o.DefaultEnding ?? "";
                foreach (var r in MasterObjectVars)
                    if (string.Equals(r.TemplateName, t.Name, StringComparison.OrdinalIgnoreCase))
                        r.DefaultEnding = endings.TryGetValue(r.Var.Trim(), out var e) ? e : "";
            }
            catch (Exception ex)
            {
                _s.Log.Warn("F150: не удалось определить окончания объектов мастер-шаблона: " +
                    DbProbe.ClassifyMessage(ex.Message));
            }
        }

        /// <summary>F101: «Заполнить из шаблонов» перечня объектов мастер-шаблона: все блоки
        /// 31/34 выбранного мастер-шаблона (юнит + дополнительная логика), кроме блоков
        /// мастера и блоков-источников; существующие строки сохраняются.
        /// F150: окончание имени из шаблона показывается колонкой «По шаблону».</summary>
        private void FillMasterObjectVars()
        {
            var t = SelectedMasterTemplate;
            if (t == null)
            {
                StatusText = "Выберите мастер-шаблон в перечне «Шаблоны пакетов (Master)».";
                return;
            }
            try
            {
                var objs = _s.ModbusBlocksXml.ParseMasterTemplateObjects(t.Body);
                var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in MasterObjectVars)
                    if (string.Equals(r.TemplateName, t.Name, StringComparison.OrdinalIgnoreCase))
                        have.Add(r.Var);
                int added = 0;
                foreach (var o in objs)
                    if (have.Add(o.Name))
                    {
                        MasterObjectVars.Add(new MbDataTemplateVarRow
                        {
                            TemplateName = t.Name, Var = o.Name, NameSuffix = "",
                            DefaultEnding = o.DefaultEnding ?? ""
                        });
                        added++;
                    }
                RefreshMasterObjEndings(); // F150: окончания по шаблону
                MasterObjectVarsView?.Refresh();
                // F150: подсказка — какие окончания подставятся при пустом «Окончании»
                var all = objs.Where(o => (o.DefaultEnding ?? "").Length > 0)
                              .Select(o => o.DefaultEnding.Trim()).ToList();
                var ends = all.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
                string hint = ends.Count > 0
                    ? $" Окончания из шаблона: {string.Join(", ", ends)}" +
                      (all.Count > ends.Count ? ", …" : "") +
                      " — при пустом «Окончании» имя = имя мастера пакета + окончание из шаблона."
                    : " Имён с именем мастера в шаблоне нет — имена объектов остаются как в шаблоне.";
                StatusText = added > 0
                    ? $"Объектов мастер-шаблона добавлено: {added} (всего {MasterObjectVars.Count})." + hint +
                      " Задайте «Окончание»/«Колонка / шаблон» и «Сохранить маппинг объектов»."
                    : "Новых объектов мастер-шаблона не найдено." + hint;
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error("F101: ошибка заполнения объектов мастер-шаблона: " + msg);
                StatusText = "Ошибка заполнения объектов мастер-шаблона: " + msg;
            }
        }

        /// <summary>F101: «Сохранить маппинг объектов» перечня мастер-шаблона: заменяются
        /// только строки выбранного мастер-шаблона (scope masterobj).</summary>
        private void SaveMasterObjectVars()
        {
            var t = SelectedMasterTemplate;
            if (t == null)
            {
                StatusText = "Выберите мастер-шаблон в перечне «Шаблоны пакетов (Master)».";
                return;
            }
            try
            {
                var rows = new List<MbTemplateVar>();
                foreach (var r in MasterObjectVars)
                    if (string.Equals(r.TemplateName, t.Name, StringComparison.OrdinalIgnoreCase))
                        rows.Add(new MbTemplateVar
                        {
                            Var = r.Var, IoColumn = r.IoColumn,
                            Literal = r.Literal, NameSuffix = r.NameSuffix
                        });
                int n = _s.ModbusBlocks.SaveTemplateVars("masterobj", t.Name, rows);
                StatusText = $"Маппинг объектов мастер-шаблона «{t.Name}» сохранён (строк: {n}).";
            }
            catch (Exception ex)
            {
                string msg = DbProbe.ClassifyMessage(ex.Message);
                _s.Log.Error("F101: ошибка сохранения перечня объектов мастер-шаблона: " + msg);
                StatusText = "Ошибка сохранения перечня объектов мастер-шаблона: " + msg;
            }
        }
    }
}
