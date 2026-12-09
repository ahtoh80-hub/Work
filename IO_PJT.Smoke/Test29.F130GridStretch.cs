using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using IO_PJT.Views;

namespace IO_PJT.Smoke
{
    public static partial class Program
    {
        // ============ 29. F130: пропорциональное растягивание колонок таблиц ============

        private static void Test29_F130GridStretch()
        {
            Log("=== Тест 29: F130 — пропорциональное растягивание колонок DataGrid ===");

            var widths = new List<string>();
            var stretch = new List<double>();
            var narrow = new List<double>();
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var grid = new DataGrid();
                    var c1 = new DataGridTextColumn { Width = new DataGridLength(100) };
                    var c2 = new DataGridTextColumn { Width = new DataGridLength(200) };
                    var c3 = new DataGridTextColumn { Width = new DataGridLength(50) };
                    grid.Columns.Add(c1);
                    grid.Columns.Add(c2);
                    grid.Columns.Add(c3);

                    GridColumnStretch.ApplyNow(grid);
                    widths.Add($"{c1.Width.UnitType}:{c1.Width.Value}");
                    widths.Add($"{c2.Width.UnitType}:{c2.Width.Value}");
                    widths.Add($"{c3.Width.UnitType}:{c3.Width.Value}");

                    // повторный вызов не сбрасывает ручную правку ширины (поведение одноразовое)
                    c1.Width = new DataGridLength(999);
                    GridColumnStretch.ApplyNow(grid);
                    widths.Add($"{c1.Width.UnitType}:{c1.Width.Value}");
                    // реальная раскладка в окне (offscreen): колонки должны расти пропорционально
                    var window = new Window
                    {
                        Width = 420, Height = 300, Left = -2000, Top = -2000,
                        WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false
                    };
                    var g2 = new DataGrid { AutoGenerateColumns = false };
                    var a1 = new DataGridTextColumn { Header = "A", Width = new DataGridLength(100) };
                    var a2 = new DataGridTextColumn { Header = "B", Width = new DataGridLength(200) };
                    var a3 = new DataGridTextColumn { Header = "C", Width = new DataGridLength(50) };
                    g2.Columns.Add(a1);
                    g2.Columns.Add(a2);
                    g2.Columns.Add(a3);
                    GridColumnStretch.SetProportional(g2, true);
                    window.Content = g2;
                    window.Show();
                    Pump(window);
                    double w1 = a1.ActualWidth, w2 = a2.ActualWidth, w3 = a3.ActualWidth;
                    window.Width = 720;
                    Pump(window);
                    stretch.Add(w1); stretch.Add(w2); stretch.Add(w3);
                    stretch.Add(a1.ActualWidth); stretch.Add(a2.ActualWidth); stretch.Add(a3.ActualWidth);
                    // сильное сужение: колонки не «схлопываются» ниже 65 % исходной ширины
                    window.Width = 160;
                    Pump(window);
                    narrow.Add(a1.ActualWidth); narrow.Add(a2.ActualWidth); narrow.Add(a3.ActualWidth);
                    window.Close();
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            Check(error == null,
                $"F130: колонки переведены в «звёздные» единицы без исключения ({error?.Message})");
            Check(widths.Count >= 3 && widths[0] == "Star:100" && widths[1] == "Star:200" &&
                  widths[2] == "Star:50",
                $"F130: вес колонки = её текущая ширина 100/200/50 (факт {string.Join(", ", widths)})");
            Check(widths.Count == 4 && widths[3] == "Pixel:999",
                $"F130: ручная правка ширины не сбрасывается повторным вызовом (факт {widths.ElementAtOrDefault(3)})");
            Check(GridColumnStretch.GetProportional(new DependencyObject()) == false,
                "F130: поведение по умолчанию выключено (без стиля/атрибута)");

            if (error == null && stretch.Count == 6)
            {
                Check(stretch[3] > stretch[0] && stretch[4] > stretch[1] && stretch[5] > stretch[2],
                    "F130: при расширении таблицы растут ВСЕ колонки (факт " +
                    string.Join(" → ", stretch.Select(v => v.ToString("0"))) + ")");
                double r1 = stretch[1] / Math.Max(1, stretch[0]);
                double r2 = stretch[4] / Math.Max(1, stretch[3]);
                Check(Math.Abs(r1 - 2) < 0.15 && Math.Abs(r2 - 2) < 0.15,
                    $"F130: пропорция 100:200 сохраняется (было {stretch[1]:0.#}/{stretch[0]:0.#}, " +
                    $"стало {stretch[4]:0.#}/{stretch[3]:0.#})");
                double q1 = stretch[2] / Math.Max(1, stretch[0]);
                double q2 = stretch[5] / Math.Max(1, stretch[3]);
                Check(Math.Abs(q1 - 0.5) < 0.1 && Math.Abs(q2 - 0.5) < 0.1,
                    $"F130: пропорция 100:50 сохраняется (было {stretch[2]:0.#}/{stretch[0]:0.#}, " +
                    $"стало {stretch[5]:0.#}/{stretch[3]:0.#})");
                Check(narrow.Count == 3 && narrow[0] >= 64 && narrow[1] >= 129 && narrow[2] >= 32,
                    "F130: при сильном сужении колонки не схлопываются (MinWidth = 65 %): " +
                    string.Join("/", narrow.Select(v => v.ToString("0"))));
            }
            else
            {
                Check(false, "F130: раскладка таблицы для проверки растягивания (stretch=" +
                             stretch.Count + ", error=" + error?.Message + ")");
            }

            // общий стиль DataGrid включает поведение для всех таблиц приложения
            string styles = @"IO_PJT\Resources\Styles.xaml";
            if (!File.Exists(styles)) styles = @"..\IO_PJT\Resources\Styles.xaml";
            if (File.Exists(styles))
            {
                Check(File.ReadAllText(styles).Contains("GridColumnStretch.Proportional"),
                    "F130: поведение включено в общий стиль DataGrid (Resources/Styles.xaml)");
            }
            else
            {
                Check(false, "F130: Resources/Styles.xaml найден (запуск из корня репозитория)");
            }
        }

        /// <summary>Выполнить отложенные операции раскладки окна (без Application.Run).</summary>
        private static void Pump(Window window)
        {
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }
    }
}
