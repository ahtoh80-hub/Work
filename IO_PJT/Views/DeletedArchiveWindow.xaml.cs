using System.Linq;
using System.Windows;
using System.Windows.Controls;
using IO_PJT.Models;
using IO_PJT.ViewModels;

namespace IO_PJT.Views
{
    /// <summary>F140: окно «Архив удалённых сигналов (IO_LIST_DEL)». Code-behind передаёт
    /// выбранные строки в VM (DataGrid.SelectedItems не поддерживает Binding — как в главном окне).</summary>
    public partial class DeletedArchiveWindow : Window
    {
        public DeletedArchiveWindow() => InitializeComponent();

        private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is DeletedArchiveViewModel vm && sender is DataGrid grid)
                vm.SetSelectedRows(grid.SelectedItems.OfType<DeletedPointRow>());
        }
    }
}
