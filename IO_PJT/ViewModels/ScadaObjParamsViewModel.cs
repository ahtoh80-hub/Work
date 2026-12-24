using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>F164: окно «SCADA → Обновление шкал и уставок (XML тех. объектов)»: чтение
    /// выгрузки тех. объектов, правила «параметр → поле IO LIST» по шаблонам (галочка «менять»),
    /// привязка объекта к точке IO_LIST по Марке, превью «было → стало», запись XML без
    /// изменения структуры и отчёт Excel.</summary>
    public sealed class ScadaObjParamsViewModel : ViewModelBase
    {
        private readonly AppServices _s;

        /// <summary>Текущие настройки профиля (персистятся «Сохранить настройки»).</summary>
        public ScadaObjParamSettings Settings { get; }

        /// <summary>Все правила профиля (грид показывает правила выбранного шаблона).</summary>
        private readonly List<ScadaObjParamRule> _allRules = new();

        /// <summary>Правила выбранного шаблона (редактируются в гриде, чекбокс «Вкл»).</summary>
        public ObservableCollection<ScadaObjParamRule> Rules { get; } = new();

        /// <summary>Шаблоны из прочитанного XML + «*» (все шаблоны).</summary>
        public ObservableCollection<string> Templates { get; } = new();

        /// <summary>Превью «объект × параметр» (только изменения при OnlyChanged).</summary>
        public ObservableCollection<ScadaObjParamRow> Preview { get; } = new();

        public ObservableCollection<string> Profiles { get; } = new();

        /// <summary>Колонки IO LIST для выбора поля-источника.</summary>
        public IReadOnlyList<string> FieldNames { get; } =
            FieldRegistry.Fields.Select(f => f.Column).ToArray();

        /// <summary>Варианты целей правила (подсказка ComboBox — можно ввести своё).</summary>
        public IReadOnlyList<string> TargetSuggestions { get; } = new[]
        {
            "Isa:IN0", "Isa:IN100", "Isa:An", "Isa:PAn", "Isa:PAv", "Isa:Av",
            "Isa:Valid_down", "Isa:Valid_up", "Isa:Gis", "Isa:Wsig",
            "PARAM:S0", "PARAM:S100", "PARAM:M", "PARAM:KA", "PARAM:KB", "PARAM:ED_IZM",
            "Calc:Gis", "Calc:Wsig"
        };

        public IReadOnlyList<string> Sources => ScadaObjParamSources.All;
        public IReadOnlyList<string> MatchModes => ScadaObjParamSettings.MatchModes;

        private string _filePath = "";
        public string FilePath { get => _filePath; set => Set(ref _filePath, value ?? "", nameof(FilePath)); }

        private string _outputPath = "";
        public string OutputPath { get => _outputPath; set => Set(ref _outputPath, value ?? "", nameof(OutputPath)); }

        private string _statsText = "Файл не прочитан";
        public string StatsText { get => _statsText; set => Set(ref _statsText, value ?? "", nameof(StatsText)); }

        private string _statusText = "Выберите XML выгрузки тех. объектов и нажмите «Прочитать»";
        public string StatusText { get => _statusText; set => Set(ref _statusText, value ?? "", nameof(StatusText)); }

        private string _warningsText = "";
        public string WarningsText { get => _warningsText; set => Set(ref _warningsText, value ?? "", nameof(WarningsText)); }

        private string? _selectedTemplate;
        /// <summary>Шаблон, чьи правила показывает грид (при смене — перечитка из _allRules).</summary>
        public string? SelectedTemplate
        {
            get => _selectedTemplate;
            set
            {
                if (!Set(ref _selectedTemplate, value, nameof(SelectedTemplate))) return;
                RefreshVisibleRules();
            }
        }

        private string? _selectedProfile;
        public string? SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (!Set(ref _selectedProfile, value, nameof(SelectedProfile))) return;
                if (string.IsNullOrWhiteSpace(value)) return;
                try
                {
                    var loaded = _s.ScadaObjParams.LoadSettings(value);
                    CopySettings(loaded, Settings);
                    _allRules.Clear();
                    _allRules.AddRange(_s.ScadaObjParams.LoadRules(value));
                    if (_allRules.Count == 0) SeedForTemplates(onlyIfEmpty: true);
                    RefreshVisibleRules();
                    StatusText = $"профиль «{value}» загружен (правил: {_allRules.Count})";
                }
                catch (Exception ex)
                {
                    StatusText = $"сбой загрузки профиля: {ex.Message}";
                }
            }
        }

        private ScadaTechObjectXmlSnapshot? _snapshot;
        private ScadaIsaTypeCatalog? _catalog;
        private ScadaObjParamResult? _result;

        public RelayCommand BrowseFileCommand { get; }
        public RelayCommand ReadFileCommand { get; }
        public RelayCommand BrowseOutputCommand { get; }
        public RelayCommand BrowseCatalogCommand { get; }
        public RelayCommand LoadCatalogCommand { get; }
        public RelayCommand PreviewCommand { get; }
        public RelayCommand WriteCommand { get; }
        public RelayCommand ReportCommand { get; }
        public RelayCommand SaveSettingsCommand { get; }
        public RelayCommand SaveRulesCommand { get; }
        public RelayCommand SeedRulesCommand { get; }
        public RelayCommand AddRuleCommand { get; }
        public RelayCommand<ScadaObjParamRule> RemoveRuleCommand { get; }
        public RelayCommand EnableAllCommand { get; }
        public RelayCommand DisableAllCommand { get; }
        public RelayCommand SaveAsProfileCommand { get; }
        public RelayCommand DeleteProfileCommand { get; }

        public ScadaObjParamsViewModel(AppServices services)
        {
            _s = services;
            Settings = _s.ScadaObjParams.LoadSettings();
            foreach (var p in _s.ScadaObjParams.LoadProfiles()) Profiles.Add(p);
            _selectedProfile = ScadaTechObjectService.DefaultProfile;
            _allRules.AddRange(_s.ScadaObjParams.LoadRules());
            Templates.Add("*");

            BrowseFileCommand = new RelayCommand(BrowseFile);
            ReadFileCommand = new RelayCommand(ReadFile);
            BrowseOutputCommand = new RelayCommand(BrowseOutput);
            BrowseCatalogCommand = new RelayCommand(BrowseCatalog);
            LoadCatalogCommand = new RelayCommand(LoadCatalog);
            PreviewCommand = new RelayCommand(RunPreview);
            WriteCommand = new RelayCommand(WriteXml, () => _snapshot != null);
            ReportCommand = new RelayCommand(ExportReport, () => _result != null);
            SaveSettingsCommand = new RelayCommand(SaveSettings);
            SaveRulesCommand = new RelayCommand(SaveRules);
            SeedRulesCommand = new RelayCommand(SeedRulesForTemplate);
            AddRuleCommand = new RelayCommand(AddRule);
            RemoveRuleCommand = new RelayCommand<ScadaObjParamRule>(RemoveRule);
            EnableAllCommand = new RelayCommand(() => SetAllEnabled(true));
            DisableAllCommand = new RelayCommand(() => SetAllEnabled(false));
            SaveAsProfileCommand = new RelayCommand(SaveAsProfile);
            DeleteProfileCommand = new RelayCommand(DeleteProfile);

            SelectedTemplate = "*";
            StatusText = $"Настройки загружены. Правил в профиле: {_allRules.Count}. " +
                         "Прочитайте XML выгрузки тех. объектов SCADA.";
        }

        // ==================== файл ====================

        private void BrowseFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "XML тех. объектов SCADA",
                Filter = "XML-файл (*.xml)|*.xml|Все файлы|*.*"
            };
            if (dlg.ShowDialog() == true) FilePath = dlg.FileName;
        }

        private void BrowseOutput()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Куда записать обновлённый XML",
                Filter = "XML-файл (*.xml)|*.xml",
                FileName = DefaultOutputPath()
            };
            if (dlg.ShowDialog() == true) OutputPath = dlg.FileName;
        }

        private void ReadFile()
        {
            try
            {
                string path = (FilePath ?? "").Trim();
                if (path.Length == 0)
                {
                    BrowseFile();
                    path = (FilePath ?? "").Trim();
                    if (path.Length == 0) return;
                }
                _snapshot = ScadaTechObjectXmlSnapshot.Load(path);
                _result = null;
                Preview.Clear();
                Templates.Clear();
                Templates.Add("*");
                foreach (var t in _snapshot.Templates.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                    Templates.Add(t);
                SelectedTemplate = "*";
                if (_allRules.Count == 0) SeedForTemplates(onlyIfEmpty: true);
                OutputPath = DefaultOutputPath();
                var types = string.Join(", ", _snapshot.Types.Select(kv => $"{kv.Key}: {kv.Value}"));
                StatsText = $"Объектов: {_snapshot.Objects.Count}; шаблонов: {_snapshot.Templates.Count}; " +
                            $"параметров: {_snapshot.ParamCount}; ISA-карт со значением: {_snapshot.CardsWithValue}. " +
                            $"Типы: {types}";
                StatusText = "Файл прочитан. Проверьте правила и нажмите «Проверить».";
                WarningsText = "";
                _s.Log.Info($"F164: прочитан XML тех. объектов «{Path.GetFileName(path)}» " +
                            $"({_snapshot.Objects.Count} объектов)");
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка чтения XML: {ex.Message}";
                _s.Log.Error($"F164: ошибка чтения XML: {ex.Message}");
            }
        }

        private string DefaultOutputPath()
        {
            string src = (FilePath ?? "").Trim();
            if (src.Length == 0) return "";
            string dir = Path.GetDirectoryName(src) ?? "";
            string name = Path.GetFileNameWithoutExtension(src);
            string suffix = (Settings.OutputSuffix ?? "").Trim();
            return Path.Combine(dir, name + suffix + ".xml");
        }

        // ==================== каталог типов ====================

        private void BrowseCatalog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Файл каталога типов TACSfbl (*_all_*.txt)",
                Filter = "Описание библиотеки (*.txt)|*.txt|Все файлы|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                Settings.TypeCatalogPath = dlg.FileName;
                LoadCatalog();
            }
        }

        private void LoadCatalog()
        {
            try
            {
                var warnings = new List<string>();
                _catalog = _s.ScadaObjParams.LoadCatalog(Settings, warnings);
                _s.ScadaObjParams.SaveCatalog(_catalog);
                string ad3 = _catalog.TryGet("AD3_v2", out var a) ? a.SlotCount.ToString() : "?";
                string adr = _catalog.TryGet("ADR_v3", out var r) ? r.SlotCount.ToString() : "?";
                StatusText = $"Каталог типов: {_catalog.Count} типов (AD3_v2 — {ad3} позиций, ADR_v3 — {adr})";
                if (warnings.Count > 0) WarningsText = string.Join(Environment.NewLine, warnings);
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка чтения каталога: {ex.Message}";
            }
        }

        // ==================== правила ====================

        /// <summary>Грид показывает правила выбранного шаблона (правки — в тех же объектах).</summary>
        private void RefreshVisibleRules()
        {
            string tpl = (SelectedTemplate ?? "*").Trim();
            Rules.Clear();
            foreach (var rule in _allRules
                         .Where(r => string.Equals((r.Template ?? "").Trim(), tpl,
                             StringComparison.OrdinalIgnoreCase))
                         .OrderBy(r => r.Priority))
                Rules.Add(rule);
        }

        /// <summary>Сид правил по шаблонам XML (только если набор пуст).</summary>
        private void SeedForTemplates(bool onlyIfEmpty)
        {
            if (onlyIfEmpty && _allRules.Count > 0) return;
            var templates = _snapshot == null
                ? Templates.Where(t => t != "*").ToList()
                : _snapshot.Templates.Keys.ToList();
            foreach (var tpl in templates)
            {
                if (!tpl.Contains("AD3", StringComparison.OrdinalIgnoreCase)) continue;
                if (_allRules.Any(r => string.Equals(r.Template, tpl, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _allRules.AddRange(ScadaTechObjectParamService.SeedRules(tpl));
            }
            RefreshVisibleRules();
        }

        /// <summary>«Заполнить по образцу» — заменить правила выбранного шаблона сидом AD3.</summary>
        private void SeedRulesForTemplate()
        {
            string tpl = (SelectedTemplate ?? "*").Trim();
            _allRules.RemoveAll(r => string.Equals((r.Template ?? "").Trim(), tpl,
                StringComparison.OrdinalIgnoreCase));
            _allRules.AddRange(ScadaTechObjectParamService.SeedRules(tpl));
            RefreshVisibleRules();
            StatusText = $"Правила шаблона «{tpl}» заполнены по образцу AD3 (шкала + уставки). " +
                         "Проверьте галочки «Вкл» и сохраните правила.";
        }

        private void AddRule()
        {
            string tpl = (SelectedTemplate ?? "*").Trim();
            var rule = new ScadaObjParamRule
            {
                Template = tpl,
                Param = "[]AD_",
                Target = ScadaObjParamTargets.Isa("An"),
                Source = ScadaObjParamSources.IoList,
                Field = "LL",
                Enabled = true,
                Priority = _allRules.Count == 0 ? 10 : _allRules.Max(r => r.Priority) + 10
            };
            _allRules.Add(rule);
            Rules.Add(rule);
            StatusText = "Добавлено правило — задайте параметр, цель и поле IO LIST.";
        }

        private void RemoveRule(ScadaObjParamRule? rule)
        {
            if (rule == null) return;
            _allRules.Remove(rule);
            Rules.Remove(rule);
        }

        private void SetAllEnabled(bool enabled)
        {
            foreach (var rule in Rules) rule.Enabled = enabled;
            StatusText = enabled ? "Все параметры шаблона отмечены для изменения."
                                 : "Все параметры шаблона сняты (ничего не меняем).";
        }

        // ==================== проверка и запись ====================

        private void RunPreview()
        {
            try
            {
                if (_snapshot == null)
                {
                    ReadFile();
                    if (_snapshot == null) return;
                }
                _catalog ??= _s.ScadaObjParams.LoadCatalog(Settings);
                var points = _s.Repo.GetAll();
                _result = _s.ScadaObjParams.Build(_snapshot, points, Settings, _allRules, _catalog);
                Preview.Clear();
                foreach (var row in _result.Rows)
                {
                    if (Settings.OnlyChanged && !row.Changed) continue;
                    Preview.Add(row);
                }
                StatsText =
                    $"Объектов: {_result.Objects} (точек найдено: {_result.ObjectsMatched}, " +
                    $"без точки: {_result.ObjectsNoPoint}, без правил: {_result.ObjectsSkippedRules}); " +
                    $"изменено значений: {_result.Changed} (по умолчанию: {_result.DefaultsUsed}), " +
                    $"без изменений: {_result.Unchanged}, нет поля: {_result.NoField}, " +
                    $"нет точки: {_result.NoPoint}, нет параметра: {_result.NoParam}, " +
                    $"вычисление не задано: {_result.CalcPending}, ошибок: {_result.Errors}; " +
                    $"объектов к записи: {_result.PlannableObjects}";
                StatusText = _result.Changed > 0
                    ? "Проверка выполнена. Нажмите «Сформировать XML…» для записи изменённых значений."
                    : "Проверка выполнена: изменений нет (проверьте привязку по Марке и поля IO LIST).";
                WarningsText = string.Join(Environment.NewLine, _result.Warnings.Take(200));
                _s.Log.Info($"F164: проверка — {StatsText}");
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка проверки: {ex.Message}";
                _s.Log.Error($"F164: ошибка проверки: {ex.Message}");
            }
        }

        private void WriteXml()
        {
            try
            {
                if (_snapshot == null) { ReadFile(); if (_snapshot == null) return; }
                if (_result == null) RunPreview();
                if (_result == null) return;
                if (_result.PlannableObjects == 0)
                {
                    MessageBox.Show("Изменений нет — записывать нечего.", "F164",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                string target = (OutputPath ?? "").Trim();
                if (Settings.OverwriteOutput) target = FilePath;
                if (target.Length == 0) target = DefaultOutputPath();
                if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(FilePath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    var answer = MessageBox.Show(
                        $"Перезаписать исходный файл?\r\n{FilePath}\r\n\r\nРекомендуется сохранить копию.",
                        "F164", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (answer != MessageBoxResult.Yes) return;
                }
                var write = _s.ScadaObjParams.WriteXml(FilePath, target, _result);
                OutputPath = target;
                StatusText = $"Записано: объектов — {write.ObjectsTouched}, значений — {write.ValuesChanged}. " +
                             $"Файл: {target}";
                if (write.Warnings.Count > 0)
                    WarningsText = string.Join(Environment.NewLine, write.Warnings.Take(200));
                _s.Log.Info($"F164: XML записан «{Path.GetFileName(target)}» " +
                            $"(объектов {write.ObjectsTouched}, значений {write.ValuesChanged})");
                MessageBox.Show($"Готово.\r\nОбъектов изменено: {write.ObjectsTouched}\r\n" +
                                $"Значений изменено: {write.ValuesChanged}\r\nФайл: {target}",
                    "F164", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка записи XML: {ex.Message}";
                _s.Log.Error($"F164: ошибка записи XML: {ex.Message}");
            }
        }

        private void ExportReport()
        {
            if (_result == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Отчёт проверки (Excel)",
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = "ObjParams_report.xlsx"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _s.ScadaObjParams.ExportReport(_result, dlg.FileName);
                StatusText = $"Отчёт сохранён: {dlg.FileName}";
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка отчёта: {ex.Message}";
                _s.Log.Error($"F164: ошибка отчёта: {ex.Message}");
            }
        }

        // ==================== профили и сохранение ====================

        private void SaveSettings()
        {
            try
            {
                _s.ScadaObjParams.SaveSettings(Settings, SelectedProfile);
                StatusText = $"Настройки сохранены в профиль «{SelectedProfile}».";
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка сохранения настроек: {ex.Message}";
                _s.Log.Error($"F164: ошибка сохранения настроек: {ex.Message}");
            }
        }

        private void SaveRules()
        {
            try
            {
                var rows = _allRules.Where(r => !string.IsNullOrWhiteSpace(r.Target)).ToList();
                _s.ScadaObjParams.SaveRules(rows, SelectedProfile);
                int enabled = rows.Count(r => r.Enabled);
                StatusText = $"Правила сохранены: профиль «{SelectedProfile}», строк — {rows.Count} " +
                             $"(отмечено «Вкл»: {enabled}).";
                _s.Log.Info($"F164: правила сохранены ({rows.Count} строк, профиль «{SelectedProfile}»)");
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка сохранения правил: {ex.Message}";
                _s.Log.Error($"F164: ошибка сохранения правил: {ex.Message}");
            }
        }

        private void SaveAsProfile()
        {
            string? name = IO_PJT.Views.NamePromptWindow.Ask("Имя профиля настроек:", "",
                Application.Current?.MainWindow, "Сохранить как…");
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                _s.ScadaObjParams.SaveSettings(Settings, name);
                _s.ScadaObjParams.SaveRules(_allRules, name);
                if (!Profiles.Contains(name, StringComparer.OrdinalIgnoreCase)) Profiles.Add(name);
                SelectedProfile = name;
                StatusText = $"Создан профиль «{name}» (настройки и правила).";
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка создания профиля: {ex.Message}";
            }
        }

        private void DeleteProfile()
        {
            string? name = SelectedProfile;
            if (string.IsNullOrWhiteSpace(name)) return;
            if (MessageBox.Show($"Удалить профиль «{name}» (настройки и правила)?", "F164",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                if (!_s.ScadaTechObjects.DeleteProfile(name))
                {
                    StatusText = "Профиль по умолчанию удалить нельзя.";
                    return;
                }
                _s.ScadaObjParams.SaveRules(Array.Empty<ScadaObjParamRule>(), name);
                _s.ScadaObjParams.SaveSettings(new ScadaObjParamSettings(), name);
                Profiles.Remove(name);
                SelectedProfile = ScadaTechObjectService.DefaultProfile;
                StatusText = $"Профиль «{name}» удалён.";
            }
            catch (Exception ex)
            {
                StatusText = $"Ошибка удаления профиля: {ex.Message}";
            }
        }

        private static void CopySettings(ScadaObjParamSettings from, ScadaObjParamSettings to)
        {
            to.MarkaField = from.MarkaField;
            to.MatchMode = from.MatchMode;
            to.MarkaMask = from.MarkaMask;
            to.TypeCatalogPath = from.TypeCatalogPath;
            to.OnlyChanged = from.OnlyChanged;
            to.OverwriteOutput = from.OverwriteOutput;
            to.OutputSuffix = from.OutputSuffix;
            to.DefaultScaleMin = from.DefaultScaleMin;
            to.DefaultScaleMax = from.DefaultScaleMax;
            to.DefaultAlarms = from.DefaultAlarms;
            to.GisPercent = from.GisPercent;
            to.WsigMask = from.WsigMask;
            to.MarkaFilter = from.MarkaFilter;
            to.TemplateFilter = from.TemplateFilter;
        }
    }
}
