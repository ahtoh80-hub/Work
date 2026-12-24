using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using IO_PJT.Models;
using IO_PJT.Services;
using IO_PJT.ViewModels;

namespace IO_PJT.Views
{
    /// <summary>Главное окно: связка VM и открытие дочерних окон.</summary>
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;

        public MainWindow()
        {
            InitializeComponent();

            var services = new AppServices(App.DbPath);
            _vm = new MainViewModel(services);
            DataContext = _vm;

            // F117: описания таблиц/полей Access при открытии БД (DAO Description)
            if (!SchemaDescriptions.Ensure(services.DbPath) &&
                !string.IsNullOrWhiteSpace(SchemaDescriptions.LastError))
                services.Log.Warn("F117: описания таблиц/полей не заполнены: " +
                    SchemaDescriptions.LastError);

            // Хуки дочерних окон (MVVM без ссылок на Views внутри VM)
            _vm.OpenImportWindow = ShowImport; // F100: с пресетом профиля (IO_LIST / MODBUS_MAP)
            _vm.OpenModbusAddressingWindow = ShowModbusAddressing;
            _vm.OpenScadaTechObjectsWindow = ShowScadaTechObjects;
            _vm.OpenScadaModbusBlocksWindow = ShowScadaModbusBlocks;
            _vm.OpenScadaAlgoInstancesWindow = ShowScadaAlgoInstances;
            _vm.OpenScadaPouGenerationWindow = ShowScadaPouGeneration; // F142: библиотека SCADA + TEHOBJ
            _vm.OpenScadaObjParamsWindow = ShowScadaObjParams; // F164: шкалы и уставки в XML
            _vm.OpenHistoryWindow = () => ShowHistory(false);
            _vm.OpenAuditExportWindow = () => ShowHistory(true); // F146.1: сразу диалог выгрузки по полям
            _vm.OpenDeletedArchiveWindow = ShowDeletedArchive; // F140: архив IO_LIST_DEL + восстановление
            _vm.OpenCardWindow = ShowCard;
            _vm.OpenCreateTableDialog = ShowCreateTable;
        }

        /// <summary>F113: DataGrid.SelectedItems не поддерживает Binding — передаём
        /// выбранные строки в VM для кнопки «Заполнить M_bit из M_Address».</summary>
        private void PointsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is MainViewModel vm && sender is DataGrid grid)
                vm.SetSelectedPoints(grid.SelectedItems.OfType<IoPoint>());
        }

        /// <summary>Единое окно импорта (F6.3). F100: target — DisplayName профиля-пресета
        /// («IO_LIST» / «MODBUS_MAP») — оба пункта меню открывают одно окно.</summary>
        private void ShowImport(string target)
        {
            var vm = new ImportViewModel(_vm.Services, target);
            var window = new ImportWindow { DataContext = vm, Owner = this };
            vm.Imported += _vm.Refresh;
            window.ShowDialog();
            _vm.ReloadTables();
            _vm.Refresh();
        }

        /// <summary>F99: окно «Обновление адресации Modbus согласно MODBUS_MAP» — три действия,
        /// правила связывания MODBUS_LINK_RULES и проверка маски на теге.</summary>
        private void ShowModbusAddressing()
        {
            var vm = new ModbusAddressingViewModel(_vm.Services) { RefreshMain = _vm.Refresh };
            var window = new ModbusAddressingWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
            _vm.Refresh(); // связи/M_-поля могли измениться
        }

        /// <summary>F12: окно «Генерация перечня Modbus (Тех.объекты)» (меню SCADA).</summary>
        private void ShowScadaTechObjects()
        {
            var vm = new ScadaTechObjectsViewModel(_vm.Services);
            var window = new ScadaTechObjectsWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
            _vm.Refresh(); // данные не меняются — только выгрузка
        }

        /// <summary>F13: окно «Генерация блоков Modbus (XML)» (меню SCADA).</summary>
        private void ShowScadaModbusBlocks()
        {
            var vm = new ScadaModbusBlocksViewModel(_vm.Services);
            var window = new ScadaModbusBlocksWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
            _vm.Refresh(); // данные не меняются — только планирование и выгрузка XML
        }

        /// <summary>F142: окно «Генерация технологических объектов на POU» — библиотека типов
        /// SCADA (.xml) и перечень тех.объектов (лист TEHOBJ); схема открывается в окне
        /// предпросмотра POU (F128). База данных не изменяется.</summary>
        private void ShowScadaPouGeneration()
        {
            // F144: модулю нужны база (привязки объектов scope pouobj и TYPNO → шаблон)
            var vm = new ScadaPouGenerationViewModel(_vm.Services);
            vm.ShowPreview = (title, body, summary, warnings) =>
            {
                var preview = new TemplatePouPreviewWindow(title, body, summary, warnings) { Owner = this };
                preview.ShowDialog();
            };
            var window = new ScadaPouGenerationWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
        }

        /// <summary>F164: окно «Обновление шкал и уставок (XML тех. объектов)» — файл выгрузки
        /// SCADA, правила по шаблонам, привязка к IO_LIST по Марке, превью и запись XML.
        /// База данных не изменяется (кроме настроек/правил профиля).</summary>
        private void ShowScadaObjParams()
        {
            var vm = new ScadaObjParamsViewModel(_vm.Services);
            var window = new ScadaObjParamsWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
        }

        /// <summary>F65: окно «Генерация экземпляров типовых алгоритмов» (меню SCADA).</summary>
        private void ShowScadaAlgoInstances()
        {
            var vm = new ScadaAlgoInstancesViewModel(_vm.Services);
            var window = new ScadaAlgoInstancesWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
            _vm.Refresh(); // данные не меняются — только генерация XML
        }

        /// <summary>Окно истории изменений (F7) + окно «Формирование отчёта» (F7.8).
        /// F146.1: при exportByFields окно открывается немодально и сразу запускает выгрузку
        /// «по полям» — диалог сохранения получает владельцем окно истории, а не главное окно.</summary>
        private void ShowHistory(bool exportByFields)
        {
            var vm = new HistoryViewModel(_vm.Services);
            vm.OpenReport = (rows, filterText) =>
            {
                var report = new ReportWindow(rows, filterText, _vm.Services) { Owner = this };
                report.ShowDialog();
            };
            var window = new HistoryWindow { DataContext = vm, Owner = this };
            if (!exportByFields)
            {
                window.ShowDialog();
                return;
            }
            window.Show();
            window.Dispatcher.BeginInvoke(new Action(() => vm.ExportByFieldsCommand.Execute(null)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>F140: окно «Архив удалённых сигналов (IO_LIST_DEL)» — просмотр архива перенесённых
        /// строк и обратный перенос в текущую таблицу. После восстановления главное окно обновляется.</summary>
        private void ShowDeletedArchive()
        {
            var vm = new DeletedArchiveViewModel(_vm.Services);
            vm.Restored += _vm.Refresh; // восстановленные строки сразу видны в таблице
            var window = new DeletedArchiveWindow { DataContext = vm, Owner = this };
            window.ShowDialog();
            _vm.Refresh();
        }

        /// <summary>Карточка сигнала — модальное окно (F6.2, стиль Screen forma.JPG).</summary>
        private void ShowCard(IoPoint point, bool isNew)
        {
            var vm = new CardViewModel(_vm.Services, point, isNew);
            var window = new CardWindow { DataContext = vm, Owner = this };
            vm.CloseRequested = window.Close;
            window.ShowDialog();
            _vm.Refresh();
        }

        /// <summary>Диалог имени таблицы (F1.3, стиль Screen forma1.JPG).</summary>
        private void ShowCreateTable(string suggestedName)
        {
            var dialog = new CreateTableDialog(suggestedName) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            try
            {
                _vm.Services.Creator.CreateDataTable(dialog.TableName);
                SchemaDescriptions.Invalidate(_vm.Services.DbPath);
                if (!SchemaDescriptions.Ensure(_vm.Services.DbPath) &&
                    !string.IsNullOrWhiteSpace(SchemaDescriptions.LastError))
                    _vm.Services.Log.Warn("F117: описания новой таблицы не заполнены: " +
                        SchemaDescriptions.LastError);
                _vm.Services.Log.Info(
                    $"Создана таблица [{dialog.TableName}]: {Data.Schema.DataColumns.Length + 1} колонок + индекс UX_{dialog.TableName}_Tag");
                _vm.ReloadTables();
                _vm.Refresh();
            }
            catch (Exception ex)
            {
                _vm.Services.Log.Error($"Ошибка создания таблицы: {ex.Message}");
                MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenDatabase_Click(object sender, RoutedEventArgs e) =>
            _vm.OpenDatabaseCommand.Execute(null);

        private void Exit_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>A3: окно «Руководство пользователя» (краткая справка внутри программы).</summary>
        private void Help_Click(object sender, RoutedEventArgs e)
        {
            var window = new HelpWindow { Owner = this };
            window.ShowDialog();
        }

        /// <summary>F153: полное руководство в HTML — кнопка «❓ Help» на панели инструментов и
        /// пункт меню «Справка → Руководство пользователя (HTML)…». Файл <c>Help\manual.html</c>
        /// лежит рядом с программой и открывается в браузере по умолчанию; база не меняется.</summary>
        private void HtmlHelp_Click(object sender, RoutedEventArgs e)
        {
            if (HelpService.Open(null, out string? error)) return;
            MessageBox.Show("Не удалось открыть руководство пользователя: " + error,
                "Help — руководство пользователя", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void About_Click(object sender, RoutedEventArgs e) =>
            MessageBox.Show(
                "IO_PJT — импорт IO List из Excel в Access.\n" +
                "Версия: " + AppInfo.Version + "\n" +
                "Модель данных: IOclass.md (127 колонок); ТЗ: IOLISTtoDB_v0.MD v2.0 (F9 — карта Modbus).\n" +
                "Стек: WPF / .NET 8, ClosedXML, OleDb (ACE OLE DB).\n" +
                "Разработчик: Решетов Антон",
                "О программе", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}