using System.Collections.Generic;
using System.Windows;
using IO_PJT.Models;
using IO_PJT.ViewModels;

namespace IO_PJT.Views
{
    /// <summary>F141: окно «Поля аудита…» — галочки полей, изменения которых пишутся в историю
    /// при импорте. Данные записываются полностью всегда; набор ограничивает только IO_LIST_Audit.</summary>
    public partial class AuditFieldsWindow : Window
    {
        private readonly AuditFieldsViewModel _vm;

        /// <summary>Выбранный набор полей (после OK) — сохраняется в APP_SETTINGS и передаётся импорту.</summary>
        public AuditFieldSet SelectedSet => _vm.ToFieldSet();

        /// <param name="profileName">Профиль импорта (IO_LIST / MODBUS_MAP) — заголовок окна.</param>
        /// <param name="known">Все колонки профиля (порядок — как в таблице).</param>
        /// <param name="current">Действующий набор (null — не настроено, все поля включены).</param>
        /// <param name="boundColumns">Колонки, привязанные в текущем маппинге (кнопка «Только привязанные»).</param>
        public AuditFieldsWindow(string profileName, IEnumerable<string> known,
            AuditFieldSet? current, IEnumerable<string>? boundColumns = null)
        {
            InitializeComponent();
            _vm = new AuditFieldsViewModel(profileName, known, current, boundColumns);
            DataContext = _vm;
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e) => _vm.SelectAll();

        private void SelectNone_Click(object sender, RoutedEventArgs e) => _vm.SelectNone();

        private void SelectBound_Click(object sender, RoutedEventArgs e) => _vm.SelectBoundOnly();

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            // Сняты все галочки — это осознанное решение: данные пишутся, история — только служебные события
            if (_vm.SelectedCount == 0)
            {
                var answer = MessageBox.Show(
                    "Не отмечено ни одного поля: история будет содержать только служебные события " +
                    "(критичные ошибки, пометка удаления, восстановление, задвоение).\n\n" +
                    "Значения в таблицу всё равно записываются полностью.\n\nСохранить так?",
                    "Поля аудита (F141)", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
            }
            DialogResult = true;
        }
    }
}
