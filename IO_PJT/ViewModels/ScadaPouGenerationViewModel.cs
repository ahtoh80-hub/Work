using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>F142: окно «Генерация технологических объектов на POU» — открывает библиотеку
    /// типов SCADA (<c>.xml</c>) и перечень технологических объектов (<c>.xlsx</c>, лист <c>TEHOBJ</c>)
    /// и показывает СТРУКТУРУ схемы: типы → шаблоны (TEMPLATES) → примитивы (CONTENTS/grprim),
    /// связи с концами FP/LP/PL, состав типа (ISA) и каналы. Схема открывается в окне предпросмотра
    /// POU (F128/F136) — тот же рендерер, что у шаблонов из БД.
    /// Только чтение: база данных не изменяется.</summary>
    public sealed class ScadaPouGenerationViewModel : ViewModelBase
    {
        private readonly ScadaLibraryService _library = new();
        private readonly ScadaTechObjectReader _reader = new();

        public ScadaPouGenerationViewModel()
        {
            OpenLibraryCommand = new RelayCommand(OpenLibrary);
            OpenTechObjectsCommand = new RelayCommand(OpenTechObjects);
            ShowSchemeCommand = new RelayCommand(ShowScheme, () => SelectedTemplate != null);
            ShowSchemeForRowCommand = new RelayCommand(ShowSchemeForRow, () => SelectedTechObject != null);
            ClearLibraryCommand = new RelayCommand(ClearLibrary, () => Catalog != null);
        }

        /// <summary>Открыть схему в окне предпросмотра POU: (заголовок, XML, «что показано», предупреждения).</summary>
        public Action<string, string, string?, IEnumerable<string>?>? ShowPreview { get; set; }

        public RelayCommand OpenLibraryCommand { get; }
        public RelayCommand OpenTechObjectsCommand { get; }
        public RelayCommand ShowSchemeCommand { get; }
        public RelayCommand ShowSchemeForRowCommand { get; }
        public RelayCommand ClearLibraryCommand { get; }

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
            set => Set(ref _selectedTechObject, value, nameof(SelectedTechObject));
        }

        // ================== статус ==================

        private string _statusText = "Откройте библиотеку типов SCADA (.xml) и/или перечень технологических объектов (.xlsx, лист TEHOBJ)";
        public string StatusText { get => _statusText; private set => Set(ref _statusText, value, nameof(StatusText)); }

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
                Filter = "Перечень тех.объектов (*.xlsx)|*.xlsx|Все файлы (*.*)|*.*",
                Title = "Перечень технологических объектов (лист TEHOBJ)"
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
                : $"перечень открыт: строк {file.Count} (с Маркой: {file.WithMarka})";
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

        /// <summary>F142: схема по строке технологического объекта — тип ищется по «Тип объекта»
        /// (или по «Шаблон»); для найденного типа берётся шаблон по умолчанию.</summary>
        private void ShowSchemeForRow()
        {
            var row = SelectedTechObject;
            if (row == null) return;
            if (_catalog == null)
            {
                StatusText = "сначала откройте библиотеку типов SCADA";
                return;
            }
            var type = _catalog.FindTypeByName(row.ObjType) ?? _catalog.FindTypeByName(row.Template);
            if (type == null)
            {
                StatusText = $"тип «{row.ObjType}» не найден в библиотеке — схему показать нечем " +
                             "(в перечне колонка «Тип объекта» содержит тип данных SCADA, а не библиотечный тип)";
                return;
            }
            var template = type.DefaultTemplate;
            if (template == null)
            {
                StatusText = $"у типа {type.Name} нет шаблонов схемы";
                return;
            }
            SelectedType = type;
            SelectedTemplate = template;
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


