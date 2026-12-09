using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using IO_PJT.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>
    /// F140: окно «Архив удалённых сигналов (IO_LIST_DEL)» — поиск по архиву перенесённых строк
    /// (F138: замена документа, режим «Заменить») и обратный перенос выбранных строк в текущую
    /// таблицу. Строки с тегом, который уже есть в таблице, остаются в архиве (уникальный Tag);
    /// строки другой таблицы (SRC_Table) не восстанавливаются.
    /// </summary>
    public sealed class DeletedArchiveViewModel : ViewModelBase
    {
        private readonly AppServices _s;
        private readonly List<DeletedPointRow> _selected = new();

        public ObservableCollection<DeletedPointRow> Rows { get; } = new();

        /// <summary>Текущая таблица (куда выполняется восстановление) — для заголовка и статуса.</summary>
        public string TableName => _s.CurrentTable;

        private string _filterTag = "";
        public string FilterTag { get => _filterTag; set => Set(ref _filterTag, value, nameof(FilterTag)); }

        private string _filterFileName = "";
        public string FilterFileName { get => _filterFileName; set => Set(ref _filterFileName, value, nameof(FilterFileName)); }

        private string _filterSheet = "";
        public string FilterSheet { get => _filterSheet; set => Set(ref _filterSheet, value, nameof(FilterSheet)); }

        private string _filterSystem = "";
        public string FilterSystem { get => _filterSystem; set => Set(ref _filterSystem, value, nameof(FilterSystem)); }

        private DateTime? _from;
        public DateTime? From { get => _from; set => Set(ref _from, value, nameof(From)); }

        private DateTime? _to;
        public DateTime? To { get => _to; set => Set(ref _to, value, nameof(To)); }

        private string _statusText = "";
        public string StatusText { get => _statusText; set => Set(ref _statusText, value, nameof(StatusText)); }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand RestoreSelectedCommand { get; }
        public RelayCommand RestoreAllCommand { get; }
        public RelayCommand ExportCommand { get; }

        /// <summary>Обновить главное окно после восстановления (хук code-behind; VM не ссылается на Views).</summary>
        public Action? Restored { get; set; }

        public DeletedArchiveViewModel(AppServices services)
        {
            _s = services;
            RefreshCommand = new RelayCommand(Refresh);
            RestoreSelectedCommand = new RelayCommand(RestoreSelected, () => _selected.Count > 0);
            RestoreAllCommand = new RelayCommand(RestoreAll);
            ExportCommand = new RelayCommand(Export, () => Rows.Count > 0);
            Refresh();
        }

        /// <summary>Выбранные строки грида (DataGrid.SelectedItems не поддерживает Binding —
        /// code-behind передаёт список, как PointsGrid_SelectionChanged в главном окне).</summary>
        public void SetSelectedRows(IEnumerable<DeletedPointRow>? rows)
        {
            _selected.Clear();
            if (rows != null) _selected.AddRange(rows);
        }

        private DeletedFilter BuildFilter() => new()
        {
            Tag = FilterTag,
            FileName = FilterFileName,
            Sheet = FilterSheet,
            System = FilterSystem,
            From = From,
            To = To
        };

        /// <summary>Прочитать архив по фильтрам (первые 500 строк — как в окне истории).</summary>
        private void Refresh()
        {
            try
            {
                Rows.Clear();
                _selected.Clear();
                foreach (var r in _s.Repo.GetDeleted(BuildFilter())) Rows.Add(r);
                int total = _s.Repo.CountDeleted(new DeletedFilter());
                int filtered = _s.Repo.CountDeleted(BuildFilter());
                StatusText = $"Архив [{Schema.DeletedTable}] → таблица [{TableName}]: всего строк {total}, " +
                             $"по фильтру {filtered}, показано {Rows.Count}" +
                             (filtered > Rows.Count ? " — уточните фильтр (показаны первые 500)" : "");
            }
            catch (Exception ex)
            {
                _s.Log.Error($"Ошибка чтения архива [{Schema.DeletedTable}]: {ex.Message}");
                StatusText = "Ошибка: " + ex.Message;
            }
        }
        private void RestoreSelected()
        {
            if (_selected.Count == 0) return;
            Restore(_selected.Select(r => r.Id).ToList(), _selected.Count);
        }

        private void RestoreAll()
        {
            try
            {
                var filter = BuildFilter();
                filter.Limit = 0; // все строки по фильтру
                var rows = _s.Repo.GetDeleted(filter);
                if (rows.Count == 0)
                {
                    StatusText = "По текущему фильтру в архиве нет строк — восстанавливать нечего";
                    return;
                }
                Restore(rows.Select(r => r.Id).ToList(), rows.Count);
            }
            catch (Exception ex)
            {
                _s.Log.Error($"Ошибка чтения архива [{Schema.DeletedTable}]: {ex.Message}");
                StatusText = "Ошибка: " + ex.Message;
            }
        }

        /// <summary>Обратный перенос строк архива в текущую таблицу с подтверждением.</summary>
        private void Restore(List<long> ids, int count)
        {
            var answer = MessageBox.Show(
                $"Восстановить строк из архива [{Schema.DeletedTable}]: {count}?\n\n" +
                $"Строки будут перенесены в таблицу [{TableName}] с полной копией данных (исходный ID " +
                "сохраняется, если он свободен). Строки, чей тег уже есть в таблице, останутся в архиве.",
                "Архив удалённых сигналов", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;

            try
            {
                var res = _s.Repo.RestoreIdsFromDeleted(ids);
                string text = "Восстановление: " + res.Summary;
                if (res.Skipped > 0)
                    text += ". Пропуски: " + res.DetailsText(5).Replace("\n", "; ");
                _s.Log.Info($"F140: восстановление из [{Schema.DeletedTable}] — {res.Summary}");
                Restored?.Invoke(); // главное окно: обновить список сигналов
                Refresh();          // архив: восстановленные строки ушли
                StatusText = text;
            }
            catch (Exception ex)
            {
                _s.Log.Error($"Ошибка восстановления из [{Schema.DeletedTable}]: {ex.Message}");
                StatusText = "Ошибка восстановления: " + ex.Message;
                MessageBox.Show("Не удалось восстановить строки:\n" + ex.Message, "Архив удалённых сигналов",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Выгрузка показанных строк архива в Excel (F140).</summary>
        private void Export()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = $"IO_LIST_DEL_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _s.Exporter.ExportDeleted(Rows, TableName, dlg.FileName);
                _s.Log.Info($"Архив [{Schema.DeletedTable}] выгружен в Excel: {dlg.FileName}");
                StatusText = "Выгружено: " + dlg.FileName;
            }
            catch (Exception ex)
            {
                _s.Log.Error($"Ошибка выгрузки архива: {ex.Message}");
                StatusText = "Ошибка выгрузки: " + ex.Message;
            }
        }
    }
}
