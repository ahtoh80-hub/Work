using System;
using System.IO;
using System.Linq;
using System.Windows;
using IO_PJT.Services;

namespace IO_PJT.Views
{
    /// <summary>F129: окно отчёта о недопустимых для XML символах в теле шаблона.
    /// Показывает код символа, строку/позицию, атрибут и пример («KLPath="ПАЗ⟨0x08⟩EBSM"»),
    /// примечания по кодировке; кнопки: «Отменить импорт» (ничего не пишется в БД) и
    /// «Заменить на \b и продолжить» (недопустимые символы заменяются текстовыми escape).</summary>
    public partial class TemplateXmlIssueWindow : Window
    {
        private readonly string _subject;
        private readonly XmlTextReport _report;

        /// <summary>true — пользователь выбрал замену недопустимых символов на escape.</summary>
        public bool ReplaceRequested { get; private set; }

        /// <summary>Строка таблицы находок (привязки WPF — только свойства).</summary>
        public sealed class IssueRow
        {
            public int No { get; init; }
            public string Symbol { get; init; } = "";
            public string Code { get; init; } = "";
            public string Position { get; init; } = "";
            public string Attribute { get; init; } = "";
            public string Context { get; init; } = "";
        }

        public TemplateXmlIssueWindow(string subject, string body, XmlTextReport report, bool allowReplace)
        {
            InitializeComponent();
            _subject = subject ?? "";
            _report = report ?? new XmlTextReport();

            int count = _report.Issues.Count;
            Title = count > 0 ? "Ошибки в тексте XML шаблона" : "Шаблон не сохранён — ошибка XML";
            string head = _subject.Length > 0 ? $"«{_subject}»: " : "";
            HeaderText.Text = count > 0
                ? $"{head}найдено недопустимых для XML символов: {count}. " +
                  "Пока они не исправлены, шаблон в базу данных НЕ записывается."
                : $"{head}тело шаблона не разбирается как XML — в базу данных НЕ записывается.";
            if (_report.Error.Length > 0)
                HeaderText.Text += "\r\nОшибка разбора: " + _report.Error;

            NotesText.Text = _report.Notes.Count > 0
                ? string.Join("\r\n", _report.Notes)
                : "";
            NotesText.Visibility = NotesText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            int no = 0;
            IssueList.ItemsSource = _report.Issues.Select(i => new IssueRow
            {
                No = ++no,
                Symbol = i.SymbolName,
                Code = i.CodeText,
                Position = $"{i.Line}:{i.Column}",
                Attribute = i.Attribute,
                Context = i.Context
            }).ToList();

            var first = _report.Issues.FirstOrDefault();
            if (first != null)
            {
                string marker = $"⟨{first.CodeText}⟩";
                string after = first.Context.Replace(marker, first.Suggested);
                ExampleText.Text = $"Пример (строка {first.Line}):     {first.Context}\r\n" +
                                   $"После замены:              {after}";
                ExampleText.Visibility = Visibility.Visible;
            }
            else
            {
                ExampleText.Visibility = Visibility.Collapsed;
            }

            bool canReplace = allowReplace && count > 0 && _report.Error.Length == 0;
            ReplaceButton.Visibility = canReplace ? Visibility.Visible : Visibility.Collapsed;
            if (!canReplace)
            {
                CancelButton.Content = "Закрыть";
                CancelButton.IsDefault = true;
            }
            else
            {
                CancelButton.Content = "Отменить импорт";
                CancelButton.IsDefault = false;
            }
        }

        /// <summary>Показать отчёт и спросить решение. true — заменить символы и продолжить.</summary>
        public static bool Ask(string subject, string body, XmlTextReport report, bool allowReplace = true)
        {
            var w = new TemplateXmlIssueWindow(subject, body, report, allowReplace)
            {
                Owner = OwnerWindow()
            };
            return w.ShowDialog() == true && w.ReplaceRequested;
        }

        /// <summary>Показать отчёт только для чтения (ошибка разбора при записи в БД).</summary>
        public static void ShowReport(string subject, XmlTextReport report)
        {
            var w = new TemplateXmlIssueWindow(subject, "", report, allowReplace: false)
            {
                Owner = OwnerWindow()
            };
            w.ShowDialog();
        }

        private static Window? OwnerWindow() =>
            Application.Current?.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive)
            ?? Application.Current?.MainWindow;

        private void Replace_Click(object sender, RoutedEventArgs e)
        {
            ReplaceRequested = true;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            ReplaceRequested = false;
            DialogResult = false;
        }

        private void CopyReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(_report.Describe(_subject));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось скопировать отчёт: " + ex.Message, "Копирование",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveReport_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Текстовый отчёт (*.txt)|*.txt|Все файлы (*.*)|*.*",
                FileName = "IO_PJT_xml_errors_" +
                           (string.IsNullOrWhiteSpace(_subject) ? "template" : _subject) + ".txt"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, _report.Describe(_subject),
                    new System.Text.UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось сохранить отчёт: " + ex.Message, "Сохранение отчёта",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
