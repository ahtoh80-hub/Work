using System.Windows;
using IO_PJT.Services;

namespace IO_PJT.Views
{
    /// <summary>A3: окно «Руководство пользователя» (справка, меню «Справка»).</summary>
    public partial class HelpWindow : System.Windows.Window
    {
        public HelpWindow() => InitializeComponent();

        /// <summary>F153: полное руководство в HTML (кнопка в окне краткой справки) — тот же
        /// файл <c>Help\manual.html</c>, что открывает кнопка «❓ Help» главного окна.</summary>
        private void OpenHtmlHelp_Click(object sender, RoutedEventArgs e)
        {
            if (HelpService.Open(null, out string? error)) return;
            MessageBox.Show("Не удалось открыть руководство: " + error, "Руководство пользователя",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}