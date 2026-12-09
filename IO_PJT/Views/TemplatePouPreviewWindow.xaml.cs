using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IO_PJT.Services;

namespace IO_PJT.Views
{
    /// <summary>F128: окно предпросмотра шаблона — блоки, связи и имена объектов POU.
    /// Только чтение: база данных не изменяется.</summary>
    public partial class TemplatePouPreviewWindow : Window
    {
        private readonly PouPreviewDocument _doc;

        /// <summary>F128: предпросмотр ТЕЛА шаблона (без подстановок значений).</summary>
        public TemplatePouPreviewWindow(string templateName, string body)
            : this(string.IsNullOrWhiteSpace(templateName)
                       ? "Предпросмотр POU"
                       : "Предпросмотр POU — " + templateName,
                   body, null, null)
        {
        }

        /// <summary>F137: предпросмотр СГЕНЕРИРОВАННОГО кода по строке превью — полный
        /// заголовок, строка «что показано» (summary) и предупреждения генерации
        /// (F33/F84/F135/…) красной панелью. Окно только читает: БД не изменяется.</summary>
        public TemplatePouPreviewWindow(string title, string body, string? summary,
            IEnumerable<string>? warnings)
        {
            InitializeComponent();
            Title = string.IsNullOrWhiteSpace(title) ? "Предпросмотр POU" : title;
            _doc = TemplatePouLayout.BuildPages(body);
            SetSummary(summary);
            SetWarnings(warnings);
            if (_doc.Error.Length > 0)
            {
                StatusText.Text = "Ошибка: " + _doc.Error;
                ZoomCombo.IsEnabled = false;
                return;
            }
            foreach (var p in _doc.Pages)
                PageCombo.Items.Add(string.IsNullOrWhiteSpace(p.TypeKey) ? p.Name : p.TypeKey + " — " + p.Name);
            if (PageCombo.Items.Count > 0) PageCombo.SelectedIndex = 0;
            Loaded += (_, _) => RenderPage();
            SizeChanged += (_, _) => { if (ZoomCombo.SelectedIndex == 0) ApplyZoom(); };
            Scroller.PreviewMouseWheel += (_, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                e.Handled = true;
                int i = ZoomCombo.SelectedIndex + (e.Delta > 0 ? 1 : -1);
                if (i < 0) i = 0;
                if (i > 5) i = 5;
                ZoomCombo.SelectedIndex = i;
            };
        }

        /// <summary>F137: строка «что показано» (пакет/привязка, шаблон, адресация, оговорка
        /// об условных ID). Пусто — панель скрыта (F128-вызовы выглядят как раньше).</summary>
        private void SetSummary(string? summary)
        {
            if (string.IsNullOrWhiteSpace(summary))
            {
                SummaryPanel.Visibility = Visibility.Collapsed;
                return;
            }
            SummaryText.Text = summary!;
            SummaryPanel.Visibility = Visibility.Visible;
        }

        /// <summary>F137: предупреждения генерации (F33 «Typno не сопоставлен», F84/F135 «правило
        /// без шаблона», F18/F105 «источник/карточка»): без них непонятно, почему цепочка
        /// отличается от шаблона. Пусто — панель скрыта и не отнимает место у холста.</summary>
        private void SetWarnings(IEnumerable<string>? warnings)
        {
            var list = warnings == null
                ? new List<string>()
                : warnings.Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
            if (list.Count == 0)
            {
                WarningsPanel.Visibility = Visibility.Collapsed;
                return;
            }
            WarningsText.Text = $"Предупреждения генерации ({list.Count}):\n" +
                                string.Join("\n", list.Select(w => "• " + w.Trim()));
            WarningsPanel.Visibility = Visibility.Visible;
        }

        private PouPreviewPage? Current =>
            PageCombo.SelectedIndex >= 0 && PageCombo.SelectedIndex < _doc.Pages.Count
                ? _doc.Pages[PageCombo.SelectedIndex] : null;

        private void PageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RenderPage();
        private void RenderOption_Click(object sender, RoutedEventArgs e) => RenderPage();
        private void Refresh_Click(object sender, RoutedEventArgs e) => RenderPage();

        private void ZoomCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyZoom();
        }

        private void RenderPage()
        {
            Surface.Children.Clear();
            var p = Current;
            if (p == null)
            {
                Surface.Width = 0; Surface.Height = 0;
                StatusText.Text = "Нет страниц для отображения";
                return;
            }
            int ox = p.MinX - 20, oy = p.MinY - 20;
            Surface.Width = p.Width + 40;
            Surface.Height = p.Height + 40;
            bool showLinks = LinksCheck.IsChecked == true;
            bool showPrims = PrimsCheck.IsChecked == true;
            bool showParams = ParamsCheck.IsChecked == true;
            bool showPorts = PortsCheck.IsChecked == true;
            if (showLinks)
                foreach (var l in p.Links) AddLink(l, ox, oy);
            foreach (var b in p.Blocks) AddBlock(b, ox, oy, showParams);
            // F136: порты подписываются ПОВЕРХ блоков — имена входов/выходов из FP/LP шаблона
            if (showPorts)
            {
                foreach (var b in p.Blocks)
                {
                    foreach (var port in b.Outputs) AddPort(port, true, ox, oy);
                    foreach (var port in b.Inputs) AddPort(port, false, ox, oy);
                }
            }
            if (showPrims)
                foreach (var pr in p.Prims) AddPrim(pr, ox, oy);
            StatusText.Text = $"Блоков: {p.Blocks.Count}; связей: {p.Links.Count}; подписей: {p.Prims.Count}; " +
                $"портов: {p.PortCount}" + (p.NumericPortCount > 0 ? $" (числовых скрыто: {p.NumericPortCount})" : "") +
                $"; область: {p.Width}×{p.Height}" +
                (_doc.Warning.Length > 0 ? $" | F129: {_doc.Warning}" : "");
            ApplyZoom();
        }

        private void AddBlock(PouPreviewBlock b, int ox, int oy, bool showParams)
        {
            var brd = new Border
            {
                Width = Math.Max(20, b.W), Height = Math.Max(12, b.H),
                BorderThickness = new Thickness(1), Background = FillFor(b), BorderBrush = StrokeFor(b),
                CornerRadius = new CornerRadius(2), ToolTip = TooltipFor(b)
            };
            string label = b.Info;
            if (showParams && b.T11Text.Length > 0) label += " " + b.T11Text;
            if (showParams && b.Iv.Length > 0) label += " = " + b.Iv;
            brd.Child = new TextBlock
            {
                Text = label, FontSize = 9, Margin = new Thickness(2, 1, 2, 1),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Canvas.SetLeft(brd, b.X - ox);
            Canvas.SetTop(brd, b.Y - oy);
            Surface.Children.Add(brd);
        }

        private void AddLink(PouPreviewLink l, int ox, int oy)
        {
            if (l.Points.Count < 2) return;
            var pl = new Polyline { Stroke = MakeBrush("#8A8A8A"), StrokeThickness = 1, ToolTip = l.FromId + " -> " + l.ToId };
            foreach (var pt in l.Points) pl.Points.Add(new Point(pt.X - ox, pt.Y - oy));
            Surface.Children.Add(pl);
        }

        /// <summary>F136: подпись пина у ребра блока — выход справа (якорь FP), вход слева (якорь LP).</summary>
        private void AddPort(PouPreviewPort port, bool isOutput, int ox, int oy)
        {
            var tb = new TextBlock
            {
                Text = port.Name,
                FontFamily = new FontFamily(PouTextStyle.DefaultFontFamily),
                FontSize = TemplatePouLayout.PortLabelFontSize,
                Foreground = MakeBrush(isOutput ? "#1F6B33" : "#1F4E79"),
                ToolTip = (isOutput ? "Выход (FP): " : "Вход (LP): ") + port.Name
            };
            if (port.IsNumeric)
            {
                tb.FontStyle = FontStyles.Italic;
                tb.Foreground = MakeBrush("#8A8A8A");
            }
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = tb.DesiredSize.Width;
            Canvas.SetLeft(tb, isOutput
                ? port.X - ox + TemplatePouLayout.PortLabelGap
                : port.X - ox - TemplatePouLayout.PortLabelGap - w);
            // F136: подпись ставится НАД линией связи (низ текста выше пина), иначе линия
            // проходит через середину имени входа/выхода
            Canvas.SetTop(tb, port.Y - oy - tb.DesiredSize.Height - TemplatePouLayout.PortLabelLineGap);
            Surface.Children.Add(tb);
        }

        /// <summary>F136: подпись POU рисуется с настройками из PARAMS шаблона — размер/гарнитура/
        /// начертание/цвет из <c>[USERFONT]</c>, высота строки из <c>[LINEHEIGHT]</c>
        /// (пункты → пиксели: ×96/72).</summary>
        private void AddPrim(PouPreviewPrim p, int ox, int oy)
        {
            var tb = new TextBlock
            {
                Text = p.Text,
                FontFamily = MakeFontFamily(p.FontFamily),
                FontSize = Math.Max(6.0, p.FontSize),
                Foreground = MakeBrush(p.ColorHex),
                TextWrapping = TextWrapping.NoWrap,
                ToolTip = PrimTooltip(p)
            };
            if (p.Bold) tb.FontWeight = FontWeights.Bold;
            if (p.Italic) tb.FontStyle = FontStyles.Italic;
            if (p.LineHeight > 0)
            {
                tb.LineHeight = p.LineHeight;
                tb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            Canvas.SetLeft(tb, p.X - ox);
            Canvas.SetTop(tb, p.Y - oy);
            Surface.Children.Add(tb);
        }

        /// <summary>F136: гарнитура из шаблона; неизвестная/пустая — гарнитура по умолчанию.</summary>
        private static FontFamily MakeFontFamily(string? name)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(name)) return new FontFamily(name!.Trim());
            }
            catch (ArgumentException) { /* некорректное имя гарнитуры в шаблоне */ }
            return new FontFamily(PouTextStyle.DefaultFontFamily);
        }

        /// <summary>F136: подсказка подписи — HINT шаблона + фактически применённые настройки текста.</summary>
        private static string PrimTooltip(PouPreviewPrim p)
        {
            var sb = new System.Text.StringBuilder(p.Hint.Length > 0 ? p.Hint : p.Text);
            sb.Append($"\nШрифт: {p.FontFamily} {p.FontSizePt:0.#}pt");
            if (p.Bold) sb.Append(" жирный");
            if (p.Italic) sb.Append(" курсив");
            if (p.LineHeight > 0) sb.Append($", высота строки {p.LineHeight:0.#}");
            if (p.CharSpacing > 0)
                sb.Append($"\n[DELTAST]={p.CharSpacing}: межсимвольный интервал ISaGRAF (в WPF не применяется)");
            return sb.ToString();
        }

        private static Brush FillFor(PouPreviewBlock b) =>
            MakeBrush(b.IsMaster ? "#FFF2CC" : b.IsSource ? "#D5E8D4" : "#DAE8FC");

        private static Brush StrokeFor(PouPreviewBlock b) =>
            MakeBrush(b.IsMaster ? "#D6B656" : b.IsSource ? "#82B366" : "#6C8EBF");

        private static Brush MakeBrush(string hex) =>
            (Brush)new BrushConverter().ConvertFromString(hex)!;

        private static string TooltipFor(PouPreviewBlock b)
        {
            var sb = new System.Text.StringBuilder(
                $"T11ID: {b.T11Id}\nInfo: {b.Info}\nT11Text: {b.T11Text}\nGROBJTYPE: {b.GroBjType}\ncardId: {b.CardId}\nIV: {b.Iv}");
            if (b.Ci > 0 || b.Co > 0) sb.Append($"\nПинов: входов {b.Ci}, выходов {b.Co}");
            // F136: имена пинов, собранные из связей шаблона
            if (b.Inputs.Count > 0) sb.Append("\nВходы: " + PortNames(b.Inputs));
            if (b.Outputs.Count > 0) sb.Append("\nВыходы: " + PortNames(b.Outputs));
            return sb.ToString();
        }

        private static string PortNames(System.Collections.Generic.List<PouPreviewPort> ports)
        {
            var names = new System.Text.StringBuilder();
            foreach (var p in ports)
            {
                if (names.Length > 0) names.Append(", ");
                names.Append(p.Name);
            }
            return names.ToString();
        }

        private void ApplyZoom()
        {
            int idx = ZoomCombo.SelectedIndex;
            double scale;
            if (idx <= 0)
            {
                double vw = Math.Max(120, Scroller.ActualWidth - 30);
                double vh = Math.Max(120, Scroller.ActualHeight - 30);
                double sw = Math.Max(1, Surface.Width);
                double sh = Math.Max(1, Surface.Height);
                scale = Math.Min(1.0, Math.Min(vw / sw, vh / sh));
                if (scale < 0.15) scale = 0.15;
            }
            else scale = idx == 1 ? 0.5 : idx == 2 ? 0.75 : idx == 3 ? 1.0 : idx == 4 ? 1.5 : 2.0;
            ZoomTransform.ScaleX = scale;
            ZoomTransform.ScaleY = scale;
        }
    }
}