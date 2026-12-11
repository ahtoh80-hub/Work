using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>
    /// F147: модель окна анализа переименованных тегов. Пары «удалённый → добавленный» уже
    /// отсортированы по убыванию процента совпадения; пользователь отмечает нужные и применяет —
    /// склейка сохраняет ID старой строки (новая строка удаляется, старая получает новый тег и
    /// поля новой). Порог/фильтр только сужает список, решение остаётся за человеком.
    /// </summary>
    public sealed class TagRenameViewModel : ViewModelBase
    {
        private readonly AppServices _services;
        private readonly HashSet<string> _mappedColumns;
        private readonly List<TagRenameItem> _all;
        private string _minimumPercentText = "";
        private TagRenameItem? _selectedItem;

        /// <summary>Строки окна (все пары отчёта).</summary>
        public ObservableCollection<TagRenameItem> Pairs { get; } = new();

        /// <summary>Отличия выбранной пары по полям («Поле | Было | Стало | Совпало»).</summary>
        public ObservableCollection<TagRenameFieldDiff> Diffs { get; } = new();

        /// <summary>Представление с фильтром «минимум %».</summary>
        public ICollectionView PairsView { get; }

        /// <summary>Склеено пар (после Apply).</summary>
        public int AppliedCount { get; private set; }

        /// <summary>Не применено пар (для журнала импорта).</summary>
        public int RejectedCount { get; private set; }

        /// <summary>Результат последнего применения (для отчёта импорта/журнала).</summary>
        public TagRenameApplyResult? LastResult { get; private set; }

        public TagRenameViewModel(AppServices services, IEnumerable<TagRenameCandidate> candidates,
            IReadOnlySet<string> mappedColumns)
        {
            _services = services;
            _mappedColumns = new HashSet<string>(
                mappedColumns ?? (IEnumerable<string>)Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            _all = (candidates ?? Enumerable.Empty<TagRenameCandidate>())
                .Where(c => c != null)
                .OrderByDescending(c => c.Percent)
                .ThenByDescending(c => c.TagSimilarity)
                .Select(c => new TagRenameItem(c))
                .ToList();
            foreach (var item in _all)
            {
                item.PropertyChanged += OnItemChanged;
                Pairs.Add(item);
            }
            PairsView = CollectionViewSource.GetDefaultView(Pairs);
            PairsView.Filter = FilterItem;
            SelectedItem = Pairs.FirstOrDefault();
        }

        /// <summary>Минимум процента для показа пар (пусто — показать все).</summary>
        public string MinimumPercentText
        {
            get => _minimumPercentText;
            set
            {
                if (!Set(ref _minimumPercentText, value, nameof(MinimumPercentText))) return;
                PairsView?.Refresh();
                Raise(nameof(StatusText));
            }
        }

        /// <summary>Выбранная пара — её отличия показываются ниже таблицы.</summary>
        public TagRenameItem? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (!Set(ref _selectedItem, value, nameof(SelectedItem))) return;
                Diffs.Clear();
                if (value != null)
                    foreach (var diff in value.Candidate.Diffs)
                        Diffs.Add(diff);
                Raise(nameof(DiffHeaderText));
            }
        }

        /// <summary>Заголовок панели отличий: «2202-EZY-10002 → 2202-EZY-10003 · 9/10 · 90 %».</summary>
        public string DiffHeaderText => SelectedItem == null
            ? "Выберите пару — ниже появятся отличия по полям"
            : $"{SelectedItem.OldTag} → {SelectedItem.NewTag} · совпало {SelectedItem.FieldsText} · " +
              $"{SelectedItem.PercentText}" +
              (string.IsNullOrEmpty(SelectedItem.FlagText) ? "" : $" · {SelectedItem.FlagText}");

        /// <summary>Найдено пар и сколько отмечено.</summary>
        public string StatusText
        {
            get
            {
                int visible = _all.Count(PassesFilter);
                int selected = Pairs.Count(p => p.IsSelected);
                int average = _all.Count == 0 ? 0 : (int)Math.Round(_all.Average(p => p.Percent));
                return $"пар: {_all.Count} · показано: {visible} · отмечено: {selected} · " +
                       $"среднее совпадение: {average} %";
            }
        }

        /// <summary>Отметить все пары не ниже указанного процента (без конфликтов).</summary>
        public void SelectAllAbove(int percent)
        {
            foreach (var item in Pairs)
                item.IsSelected = item.CanApply && item.Percent >= percent;
            Raise(nameof(StatusText));
        }

        /// <summary>Снять все галочки.</summary>
        public void SelectNone()
        {
            foreach (var item in Pairs) item.IsSelected = false;
            Raise(nameof(StatusText));
        }

        /// <summary>Отметить все пригодные пары.</summary>
        public void SelectAll()
        {
            foreach (var item in Pairs) item.IsSelected = item.CanApply;
            Raise(nameof(StatusText));
        }


        /// <summary>Применить отмеченные пары (склейка с сохранением ID старой строки).</summary>
        public TagRenameApplyResult? ApplySelected()
        {
            var selected = Pairs.Where(p => p.IsSelected && p.CanApply).Select(p => p.Candidate).ToList();
            if (selected.Count == 0)
            {
                RejectedCount = Pairs.Count;
                return null;
            }
            var result = _services.TagRename.Apply(selected, _mappedColumns);
            LastResult = result;
            AppliedCount = result.Applied;
            RejectedCount = Pairs.Count - result.Applied;
            Raise(nameof(StatusText));
            return result;
        }

        /// <summary>Окно закрыто без применения — счётчик неприменённых пар (для журнала).</summary>
        public void MarkRejected()
        {
            if (AppliedCount > 0) return;
            RejectedCount = Pairs.Count(p => !p.IsSelected);
        }

        private bool PassesFilter(TagRenameItem item)
        {
            int? min = TagRenameSettings.ParsePercent(_minimumPercentText);
            return !min.HasValue || item.Percent >= min.Value;
        }

        private bool FilterItem(object obj) => obj is TagRenameItem item && PassesFilter(item);

        private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TagRenameItem.IsSelected)) Raise(nameof(StatusText));
        }
    }
}

