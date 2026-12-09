using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IO_PJT.Services;

namespace IO_PJT.Views
{
    /// <summary>F13/F18: окно «Генерация блоков Modbus (XML)» — планирование пакетов,
    /// превью, экспорт BufScadaPOUS XML. F18.1: прокрутка левой колонки настроек —
    /// ① окно при открытии вписывается в рабочую область экрана (на невысоких мониторах
    /// низ окна и ползунок уходили за край — нижние группы, напр. «Typno», были недостижимы);
    /// ② колёсико мыши не «залипает» во внутренних таблицах фиксированной высоты
    /// («станция → SlaveId», «Сопоставление Typno») — когда такая таблица дошла до своего
    /// конца, прокрутка продолжается во внешнем ScrollViewer левой колонки.</summary>
    public partial class ScadaModbusBlocksWindow : Window
    {
        public ScadaModbusBlocksWindow()
        {
            InitializeComponent();
            // F133: внешний ползунок под таблицей привязок убран (был добавлен в F131) —
            // прокрутка выполняется штатной горизонтальной полосой самой таблицы.
            Loaded += OnLoadedFirst;
            // PreviewMouseWheel подписан в XAML окна (Window_PreviewMouseWheel)
        }

        /// <summary>F18.1: вписать окно в рабочую область экрана и заново отцентрировать,
        /// чтобы ползунок левой колонки всегда докручивался до низа.</summary>
        private void OnLoadedFirst(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoadedFirst;
            var wa = SystemParameters.WorkArea;
            double h = Math.Min(ActualHeight, wa.Height - 30); // минус высота заголовка окна
            double w = Math.Min(ActualWidth, wa.Width);
            if (h >= ActualHeight && w >= ActualWidth) return; // окно и так помещается
            Height = Math.Max(h, 560);
            Width = Math.Max(w, 900);
            Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        }

        /// <summary>F34/F58/F61: окончание редактирования ячейки превью — пересчёт
        /// зависимых полей (AddressInput/привязки) в VM (данные уже записаны
        /// TwoWay-привязкой). F61: строка превью — MbPacketPlan (пакет станций
        /// «Генерировать»); правки применяются к тому же экземпляру плана.</summary>
        private void PreviewGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            if (e.Row?.Item is Models.MbPacketPlan p) vm.NotifyPacketEdited(p);
        }

        /// <summary>F61: повторный клик по уже выбранной строке превью (по read-only
        /// ячейке) снимает выбор — «Таблица data привязок из IO List» внизу показывают все привязки
        /// пакетов превью. Клики по редактируемым ячейкам (IP:порт/SlaveId/…) не
        /// трогаются — они начинают правку значения пакета (F34).</summary>
        private void PreviewGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not DataGrid grid || e.OriginalSource is not DependencyObject src) return;
            var cell = FindAncestor<DataGridCell>(src);
            if (cell?.Column != null && !cell.Column.IsReadOnly) return; // правка ячейки — не снимаем выбор
            if (FindAncestor<DataGridRow>(src) is { IsSelected: true })
            {
                grid.SelectedItem = null;
                e.Handled = true;
            }
        }

        /// <summary>F61: ближайший предок указанного типа в визуальном дереве ячейки
        /// (учитывает и текстовые FrameworkContentElement — Run в ячейке).</summary>
        private static T? FindAncestor<T>(DependencyObject? from) where T : DependencyObject
        {
            for (DependencyObject? d = from; d != null;)
            {
                if (d is T t) return t;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : d is FrameworkContentElement fce ? LogicalTreeHelper.GetParent(fce) : null;
            }
            return null;
        }

        /// <summary>F77: красный список сообщений «ИМЯ:» — каждая новая порция сообщений
        /// докручивает список до конца (иначе при большом числе сообщений конец уходит за
        /// край панели и его нельзя прочитать). Проверка выполняется после layout
        /// (DispatcherPriority.Loaded), когда ScrollViewer уже измерил новый текст.</summary>
        private void NameWarningsBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox tb) return;
            tb.Dispatcher.BeginInvoke(new Action(() => tb.ScrollToEnd()),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>F77: «✕» — закрыть (очистить) список сообщений; панель скрывается по
        /// пустому тексту (DataTrigger), при следующей операции сообщения появятся заново.</summary>
        private void NameWarningsClear_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.ScadaModbusBlocksViewModel vm)
                vm.NameWarningsText = "";
        }

        /// <summary>F119.8: изменение режима шаблона («Адрес»/«Адрес/бит»/«Tagname») в перечне
        /// «Data-шаблоны» — сохранить в БД (логика → ALGO, чтение → DATAOUT, запись → DATAIN).</summary>
        private void DataTemplatesGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            if (e.Row.Item is not Models.MbDataTemplateRow row) return;
            Dispatcher.BeginInvoke(new Action(() => vm.SaveTemplateMode(row)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>F128: предпросмотр POU выбранного data-шаблона (блоки/связи/имена).</summary>
        private void PreviewDataTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            var row = vm.SelectedDataTemplate;
            string? body = vm.TemplateBodyOf(row);
            if (row == null || string.IsNullOrWhiteSpace(body))
            {
                MessageBox.Show("Выберите data-шаблон с загруженным телом.", "Предпросмотр POU",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new TemplatePouPreviewWindow(row.Name, body!) { Owner = this }.ShowDialog();
        }

        /// <summary>F128: предпросмотр POU выбранного мастер-шаблона пакетов.</summary>
        private void PreviewMasterTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            var t = vm.SelectedMasterTemplate;
            if (t == null || string.IsNullOrWhiteSpace(t.Body))
            {
                MessageBox.Show("Выберите мастер-шаблон пакетов.", "Предпросмотр POU",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new TemplatePouPreviewWindow(t.Name, t.Body!) { Owner = this }.ShowDialog();
        }

        /// <summary>F137: предпросмотр POU сгенерированного МАСТЕР-БЛОКА выбранного пакета —
        /// ровно то, что уходит в файл BufScadaPOUS (входы из строки плана, Typno-шаблон F123).</summary>
        private void PreviewPacketMaster_Click(object sender, RoutedEventArgs e) =>
            ShowPacketPreview(Models.MbPreviewKind.Master);

        /// <summary>F137: предпросмотр data-цепочек выбранного пакета (как сводный файл привязок).</summary>
        private void PreviewPacketData_Click(object sender, RoutedEventArgs e) =>
            ShowPacketPreview(Models.MbPreviewKind.Data);

        /// <summary>F137: мастер-блок + data-цепочки одним документом.</summary>
        private void PreviewPacketBoth_Click(object sender, RoutedEventArgs e) =>
            ShowPacketPreview(Models.MbPreviewKind.Both);

        /// <summary>F137: предпросмотр цепочки выбранного поля data (пакет заужается до привязки).</summary>
        private void PreviewBindingData_Click(object sender, RoutedEventArgs e) =>
            ShowBindingPreview(Models.MbPreviewKind.Data);

        /// <summary>F137: из таблицы привязок — мастер-блок пакета выбранного сигнала.</summary>
        private void PreviewBindingMaster_Click(object sender, RoutedEventArgs e) =>
            ShowBindingPreview(Models.MbPreviewKind.Master);

        /// <summary>F137: генерация предпросмотра по выбранному пакету (read-only: ни БД,
        /// ни файлы не меняются) — open окна с тем же отрисовщиком, что F128/F136.</summary>
        private void ShowPacketPreview(Models.MbPreviewKind kind)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            if (PreviewGrid.SelectedItem is not Models.MbPacketPlan packet)
            {
                MessageBox.Show("Выберите пакет в таблице превью (правая кнопка выделяет строку).",
                    "Предпросмотр POU", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ShowPreview(vm.BuildPreview(kind, packet));
        }

        /// <summary>F137: генерация предпросмотра по выбранной data-привязке.</summary>
        private void ShowBindingPreview(Models.MbPreviewKind kind)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            if (BindingsGrid.SelectedItem is not Models.MbBinding binding)
            {
                MessageBox.Show("Выберите строку в таблице data привязок (правая кнопка выделяет строку).",
                    "Предпросмотр POU", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ShowPreview(vm.BuildPreview(kind, binding.Packet, binding));
        }

        /// <summary>F137: показать результат (XML + «что показано» + предупреждения) либо
        /// причину отказа в MessageBox (нет плана/шаблона, ошибка генерации).</summary>
        private void ShowPreview(Models.MbPreviewResult result)
        {
            if (!result.Ok)
            {
                MessageBox.Show(result.Error, "Предпросмотр POU — " + result.Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            new TemplatePouPreviewWindow($"Предпросмотр POU — {result.Title}",
                result.Xml, result.Summary, result.Warnings) { Owner = this }.ShowDialog();
        }

        /// <summary>F127: правая кнопка выделяет строку грида — команды контекстного меню
        /// «Копировать/Вставить свойства» работают с объектом/шаблоном под курсором.</summary>
        private void SelectRowOnRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not System.Windows.Controls.DataGrid grid) return;
            System.Windows.DependencyObject? dep = e.OriginalSource as System.Windows.DependencyObject;
            while (dep != null && dep is not System.Windows.Controls.DataGridRow)
                dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
            if (dep is System.Windows.Controls.DataGridRow row)
            {
                row.IsSelected = true;
                grid.SelectedItem = row.Item;
                grid.CurrentItem = row.Item;
            }
        }

        /// <summary>F81: «Код» в перечне data-шаблонов — большое окно редактора тела
        /// выбранного шаблона; «Сохранить» → тело в БД (Version +1, SavedAt).
        /// F134: «Проверить» в окне — разбор тела тем же парсером, что и генерация.</summary>
        private void OpenDataTemplateCode_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            var row = vm.SelectedDataTemplate;
            string? body = vm.GetDataTemplateCode(row);
            if (body == null || row == null) return;
            var w = new TemplateCodeWindow($"Код data-шаблона «{row.Name}»", row.Name, row.Version, body,
                text => vm.ValidateDataTemplateText(text)) { Owner = this };
            if (w.ShowDialog() == true) vm.SaveTemplateCode(row, w.ResultText, w.TemplateName, w.TemplateVersion);
        }

        /// <summary>F81: «Код» в перечне мастер-шаблонов — большое окно редактора тела
        /// выбранного шаблона; «Сохранить» → тело в БД (Version +1, SavedAt).
        /// F134: «Проверить» в окне — разбор тела (BufScadaPOUS, мастер-блок, юнит).</summary>
        private void OpenMasterTemplateCode_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.ScadaModbusBlocksViewModel vm) return;
            string? body = vm.GetMasterTemplateCode();
            if (body == null) return;
            string name = vm.SelectedMasterTemplate?.Name ?? "";
            var w = new TemplateCodeWindow($"Код мастер-шаблона «{name}»", name,
                vm.SelectedMasterTemplate?.Version, body,
                text => vm.ValidateMasterTemplateText(text)) { Owner = this };
            if (w.ShowDialog() == true) vm.SaveMasterTemplateCode(w.ResultText, w.TemplateName, w.TemplateVersion);
        }


        /// <summary>F18.1: «залипшее» колёсико внутренней таблицы левой колонки →
        /// продолжить прокрутку внешнего ScrollViewer (до нижних групп настроек).</summary>
        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            if (e.OriginalSource is not DependencyObject src) return;
            var left = LeftScroller;
            if (left == null) return;
            var first = FindAncestorScrollViewer(src);
            // обычная область (сам внешний скролл) или правая колонка — штатное поведение
            if (first == null || ReferenceEquals(first, left)) return;
            if (!left.IsAncestorOf(first)) return;
            bool innerCanUp = first.VerticalOffset > 0.5;
            bool innerCanDown = first.VerticalOffset < first.ScrollableHeight - 0.5;
            // внутренняя таблица ещё может крутиться в эту сторону — отдать ей
            if ((e.Delta > 0 && innerCanUp) || (e.Delta < 0 && innerCanDown)) return;
            double step = e.Delta / 120.0 * 48.0; // ~3 строки на щелчок колеса
            left.ScrollToVerticalOffset(left.VerticalOffset - step);
            e.Handled = true;
        }

        /// <summary>F18.1: ближайший ScrollViewer-предок (учитывает и текстовые
        /// FrameworkContentElement — например Run в ячейке DataGrid).</summary>
        private static ScrollViewer? FindAncestorScrollViewer(DependencyObject? from)
        {
            for (DependencyObject? d = from; d != null;)
            {
                if (d is ScrollViewer sv) return sv;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : d is FrameworkContentElement fce ? LogicalTreeHelper.GetParent(fce) : null;
            }
            return null;
        }
    }
}
