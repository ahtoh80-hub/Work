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
            FillTypnoCommand = new RelayCommand(FillTypnoFromTypnoTable, () => _services != null);
            SaveTypnoCommand = new RelayCommand(SaveTypnoMap, () => _pouObjects != null);
            if (_pouObjects != null) LoadTypnoMap();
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
        public RelayCommand FillTypnoCommand { get; }
        public RelayCommand SaveTypnoCommand { get; }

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

        private bool _includeLabels;

        /// <summary>Включать подписи схемы (GROBJTYPE 1) в генерируемый POU.</summary>
        public bool IncludeLabels
        {
            get => _includeLabels;
            set => Set(ref _includeLabels, value, nameof(IncludeLabels));
        }

        private string _pouPerFileText = "0";

        /// <summary>POU в одном файле (0 — без ограничения: все POU пары контроллер×шаблон).</summary>
        public string PouPerFileText
        {
            get => _pouPerFileText;
            set => Set(ref _pouPerFileText, value ?? "", nameof(PouPerFileText));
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
            PouPerFile = ParsePouPerFile()
        };

        private int ParsePouPerFile() =>
            int.TryParse((PouPerFileText ?? "").Trim(), out int n) && n > 0 ? n : 0;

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
            string xml = ScadaPouObjectService.BuildPouXml(template, marka, settings);
            if (xml.Length == 0)
            {
                StatusText = "шаблон пуст — POU построить нечем";
                return;
            }
            var warnings = new List<string>();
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
                             $"авто-префикс каналов: {(settings.AutoPrefixChannels ? "вкл" : "выкл")}";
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
                var plan = ScadaPouObjectService.BuildPlan(_catalog, TechObjectRows, settings);
                var files = plan.BuildFiles(settings);
                string dir = dlg.FolderName;
                Directory.CreateDirectory(dir);
                foreach (var (fileName, xml) in files)
                    File.WriteAllText(Path.Combine(dir, fileName), xml, new System.Text.UTF8Encoding(true));

                var report = new List<string> { plan.Summary, $"файлов: {files.Count}", $"папка: {dir}" };
                if (plan.Warnings.Count > 0)
                    report.Add("предупреждения: " + string.Join("; ", plan.Warnings.Take(10)) +
                               (plan.Warnings.Count > 10 ? $" … всего {plan.Warnings.Count}" : ""));
                GenerationReport = string.Join("; ", report);
                StatusText = files.Count > 0
                    ? $"записано файлов: {files.Count} ({plan.Summary})"
                    : $"файлы не сформированы: {plan.Summary}";
            }
            catch (Exception ex)
            {
                StatusText = "сбой генерации POU: " + ex.Message;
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


