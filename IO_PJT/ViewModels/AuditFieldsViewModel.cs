using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using IO_PJT.Data;
using IO_PJT.Models;

namespace IO_PJT.ViewModels
{
    /// <summary>F141: строка списка «Поля аудита…» — колонка профиля, её назначение и галочка
    /// «участвует в аудите». IsBound — колонка привязана в текущем маппинге (кнопка
    /// «Только привязанные»).</summary>
    public sealed class AuditFieldRow : ViewModelBase
    {
        private bool _isSelected;

        public string Column { get; init; } = string.Empty;

        /// <summary>Назначение поля (Data/FieldDescriptions) — подсказка, что за поле.</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>Колонка привязана в текущем маппинге окна импорта.</summary>
        public bool IsBound { get; init; }

        /// <summary>Метка привязки в списке («●» — привязана к колонке Excel).</summary>
        public string BoundMark => IsBound ? "●" : "";

        /// <summary>Участвует ли поле в аудите (галочка).</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => Set(ref _isSelected, value, nameof(IsSelected));
        }
    }

    /// <summary>
    /// F141: модель окна «Поля аудита…» — выбор полей, изменения которых попадают в историю
    /// IO_LIST_Audit при импорте. Данные в таблицу пишутся полностью всегда: набор ограничивает
    /// только записи истории. Служебные события аудита (критичные ошибки, пометки удаления,
    /// восстановление, задвоения) фильтром не отключаются (см. AuditFieldSet.IsAudited).
    /// </summary>
    public sealed class AuditFieldsViewModel : ViewModelBase
    {
        private readonly IReadOnlyList<string> _known;
        private string _searchText = string.Empty;

        /// <summary>Профиль импорта (IO_LIST / MODBUS_MAP) — заголовок окна.</summary>
        public string ProfileName { get; }

        /// <summary>Строки списка (все колонки профиля; поиск — через RowsView).</summary>
        public ObservableCollection<AuditFieldRow> Rows { get; } = new();

        /// <summary>Представление списка с фильтром поиска (по имени колонки и назначению).</summary>
        public ICollectionView RowsView { get; }

        public AuditFieldsViewModel(string profileName, IEnumerable<string> known,
            AuditFieldSet? current, IEnumerable<string>? boundColumns = null)
        {
            ProfileName = profileName;
            _known = (known ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var bound = new HashSet<string>(boundColumns ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var selected = new HashSet<string>(current?.Selected ?? _known, StringComparer.OrdinalIgnoreCase);
            if (current == null) selected.UnionWith(_known); // не настроено — все поля (прежнее поведение)

            foreach (var column in _known)
            {
                var row = new AuditFieldRow
                {
                    Column = column,
                    Description = FieldDescriptions.Get(column),
                    IsBound = bound.Contains(column),
                    IsSelected = selected.Contains(column)
                };
                row.PropertyChanged += OnRowChanged;
                Rows.Add(row);
            }

            RowsView = CollectionViewSource.GetDefaultView(Rows);
            RowsView.Filter = FilterRow;
        }

        /// <summary>Строка поиска по имени колонки/назначению.</summary>
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (Set(ref _searchText, value, nameof(SearchText)))
                    RowsView?.Refresh();
            }
        }

        /// <summary>Сколько полей участвует в аудите.</summary>
        public int SelectedCount => Rows.Count(r => r.IsSelected);

        /// <summary>Подпись «в аудите: N из M».</summary>
        public string CountText => SelectedCount == Rows.Count
            ? $"в аудите: все {Rows.Count} полей"
            : $"в аудите: {SelectedCount} из {Rows.Count}";

        /// <summary>Кнопки массового выбора: все поля профиля.</summary>
        public void SelectAll() => SetAll(_ => true);

        /// <summary>Снять все галочки (история — только служебные события).</summary>
        public void SelectNone() => SetAll(_ => false);

        /// <summary>Отметить только колонки, привязанные в текущем маппинге (обычно — меняющиеся поля).</summary>
        public void SelectBoundOnly()
        {
            if (!Rows.Any(r => r.IsBound)) return;
            SetAll(r => r.IsBound);
        }

        private void SetAll(Func<AuditFieldRow, bool> predicate)
        {
            foreach (var row in Rows) row.IsSelected = predicate(row);
            Raise(nameof(SelectedCount));
            Raise(nameof(CountText));
        }

        private bool FilterRow(object item)
        {
            if (string.IsNullOrWhiteSpace(_searchText)) return true;
            if (item is not AuditFieldRow row) return false;
            string q = _searchText.Trim();
            return row.Column.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   row.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(AuditFieldRow.IsSelected)) return;
            Raise(nameof(SelectedCount));
            Raise(nameof(CountText));
        }

        /// <summary>Итоговый набор для сохранения/импорта.</summary>
        public AuditFieldSet ToFieldSet() =>
            new(_known, Rows.Where(r => r.IsSelected).Select(r => r.Column));
    }
}
