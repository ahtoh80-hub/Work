using System;
using System.Windows;

namespace IO_PJT.Views
{
    /// <summary>Template code editor window. Provides optional name and version inputs;
    /// on save the caller writes body/name/version to DB (version can be edited manually).
    /// F134: «Проверить» — разбор текущего текста тем же парсером, что и генерация
    /// (валидатор передаёт вызывающее окно: мастер — ScadaTemplateXmlService, data — Parse).</summary>
    public partial class TemplateCodeWindow : Window
    {
        private readonly Func<string, string>? _validator;

        public string ResultText => CodeBox.Text;

        public string? TemplateName => string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim();

        public int? TemplateVersion
        {
            get
            {
                if (string.IsNullOrWhiteSpace(VersionBox.Text)) return null;
                return int.TryParse(VersionBox.Text.Trim(), out var v) && v >= 0 ? v : (int?)null;
            }
        }

        public TemplateCodeWindow(string title, string text) : this(title, null, null, text) { }

        public TemplateCodeWindow(string title, string? name, int? version, string text,
            Func<string, string>? validator = null)
        {
            InitializeComponent();
            Title = title;
            CodeBox.Text = text ?? "";
            if (!string.IsNullOrWhiteSpace(name)) NameBox.Text = name;
            if (version.HasValue) VersionBox.Text = version.Value.ToString();
            _validator = validator;
            if (_validator == null)
            {
                CheckButton.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>F134: разобрать текущий текст (результат — в строке состояния окна).</summary>
        private void Check_Click(object sender, RoutedEventArgs e)
        {
            if (_validator == null) return;
            string result;
            try { result = _validator(CodeBox.Text ?? ""); }
            catch (Exception ex) { result = $"ОШИБКА — {ex.Message}"; }
            StatusText.Foreground = result.Contains("ОШИБКА", StringComparison.Ordinal)
                ? System.Windows.Media.Brushes.Firebrick
                : System.Windows.Media.Brushes.DarkGreen;
            StatusText.Text = result;
        }

        private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;

        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
