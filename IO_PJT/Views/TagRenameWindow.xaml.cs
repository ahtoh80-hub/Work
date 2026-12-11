using System;
using System.Linq;
using System.Windows;
using IO_PJT.ViewModels;

namespace IO_PJT.Views
{
    /// <summary>
    /// F147: окно анализа переименованных тегов — пары «удалённый → добавленный» с процентом
    /// совпадения, отличиями по полям и выбором, какие пары применить. Применение — склейка
    /// с сохранением ID старой строки (TagRenameService → IOListRepository.MergeRenamedTags).
    /// </summary>
    public partial class TagRenameWindow : Window
    {
        public TagRenameWindow()
        {
            InitializeComponent();
        }

        private TagRenameViewModel? Vm => DataContext as TagRenameViewModel;

        /// <summary>Отметить пары с совпадением не ниже значения в поле «Минимум, %».</summary>
        private void SelectAbove_Click(object sender, RoutedEventArgs e)
        {
            var vm = Vm;
            if (vm == null) return;
            int percent = IO_PJT.Models.TagRenameSettings.ParsePercent(vm.MinimumPercentText) ?? 0;
            if (percent <= 0)
            {
                MessageBox.Show("Укажите минимум процента (1…100) — иначе будут отмечены все пары.",
                    "Переименование тегов (F147)", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            vm.SelectAllAbove(percent);
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e) => Vm?.SelectAll();

        private void SelectNone_Click(object sender, RoutedEventArgs e) => Vm?.SelectNone();

        /// <summary>Применить отмеченные пары: склейка строк (новая удаляется, старая получает
        /// новый тег и поля новой, ID сохраняется).</summary>
        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            var vm = Vm;
            if (vm == null) return;
            int selected = vm.Pairs.Count(p => p.IsSelected);
            if (selected == 0)
            {
                MessageBox.Show("Не отмечено ни одной пары — применять нечего.",
                    "Переименование тегов (F147)", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var answer = MessageBox.Show(
                $"Применить выбранные пары: {selected}?\n\n" +
                "Старая строка вернётся из архива с новым тегом и полями новой строки (ID и внешние " +
                "привязки сохраняются), новая строка будет удалена. Действие записывается в историю (TagRenamed).",
                "Переименование тегов (F147)", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            try
            {
                var result = vm.ApplySelected();
                if (result == null) return;
                MessageBox.Show(
                    $"{result.Summary}.\n" +
                    (result.Details.Count > 0
                        ? "\nПропущенные пары:\n" + string.Join("\n", result.Details.ConvertAll(d => $"  {d.Tag}: {d.Reason}"))
                        : ""),
                    "Переименование тегов (F147)", MessageBoxButton.OK,
                    result.Failed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                if (result.Applied > 0) DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Применение переименований прервано:\n" + ex.Message,
                    "Переименование тегов (F147)", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Отклонить все пары: строки остаются как удаление (архив) + вставка.</summary>
        private void Reject_Click(object sender, RoutedEventArgs e)
        {
            Vm?.MarkRejected();
            DialogResult = false;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Vm?.MarkRejected();
            DialogResult = false;
        }
    }
}
