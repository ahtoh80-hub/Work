using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IO_PJT.Views
{
    /// <summary>F131: внешний ползунок горизонтальной прокрутки под таблицей.
    /// Поскольку с F130 колонки растягиваются по ширине, штатная полоса прокрутки
    /// DataGrid появляется только при нехватке места (колонки уже не сжать).
    /// Ползунок дублирует прокрутку: тянем ползунок — едет таблица; таблицу крутят
    /// колесом/тачем — ползунок повторяет позицию. Сделан отдельным классом, чтобы
    /// подключать одной строкой (BindingsGrid в окне генерации блоков Modbus).</summary>
    public sealed class GridScrollSync
    {
        private readonly DataGrid _grid;
        private readonly Slider _slider;
        private ScrollViewer? _scroll;
        private bool _syncing;

        public GridScrollSync(DataGrid grid, Slider slider)
        {
            _grid = grid;
            _slider = slider;
            _slider.Minimum = 0;
            _slider.Maximum = 0;
            _slider.IsEnabled = false;
            _grid.Loaded += (_, _) => Attach();
            // перестройка строк/колонок и ресайз меняют диапазон прокрутки
            _grid.LayoutUpdated += (_, _) => UpdateFromGrid();
            _slider.ValueChanged += Slider_ValueChanged;
        }

        /// <summary>Внутренний ScrollViewer DataGrid (несёт горизонтальную прокрутку колонок).</summary>
        private static ScrollViewer? FindScroll(DependencyObject root)
        {
            if (root is ScrollViewer sv) return sv;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var found = FindScroll(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        private void Attach()
        {
            _scroll ??= FindScroll(_grid);
            if (_scroll == null) return;
            _scroll.ScrollChanged -= Scroll_Changed;
            _scroll.ScrollChanged += Scroll_Changed;
            UpdateFromGrid();
        }

        private void Scroll_Changed(object sender, ScrollChangedEventArgs e) => UpdateFromGrid();

        /// <summary>Таблица прокручена → двигаем ползунок и задаём его диапазон.</summary>
        private void UpdateFromGrid()
        {
            if (_scroll == null) { Attach(); if (_scroll == null) return; }
            _syncing = true;
            try
            {
                double max = Math.Max(0, _scroll.ExtentWidth - _scroll.ViewportWidth);
                _slider.Maximum = max;
                _slider.IsEnabled = max > 0;
                if (Math.Abs(_slider.Value - _scroll.HorizontalOffset) > 0.5)
                    _slider.Value = _scroll.HorizontalOffset;
            }
            finally { _syncing = false; }
        }

        /// <summary>Ползунок двигают → прокручиваем таблицу.</summary>
        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncing || _scroll == null) return;
            _syncing = true;
            try { _scroll.ScrollToHorizontalOffset(e.NewValue); }
            finally { _syncing = false; }
        }
    }
}
