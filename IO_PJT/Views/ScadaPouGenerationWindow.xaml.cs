using System.Windows;
using IO_PJT.Models;
using IO_PJT.ViewModels;

namespace IO_PJT.Views
{
    /// <summary>F142: окно «Генерация технологических объектов на POU» — структура схем
    /// библиотеки типов SCADA и перечень тех.объектов (<c>TEHOBJ</c>). Только чтение.</summary>
    public partial class ScadaPouGenerationWindow : Window
    {
        public ScadaPouGenerationWindow()
        {
            InitializeComponent();
        }

        /// <summary>F142: TreeView не умеет двустороннюю привязку SelectedItem — выбор типа
        /// передаётся во view model вручную (шаблоны/состав/каналы пересобираются в VM).</summary>
        private void LibraryTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (DataContext is ScadaPouGenerationViewModel vm && e.NewValue is ScadaLibraryType type)
                vm.SelectedType = type;
        }
    }
}
