using System;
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

        public TemplatePouPreviewWindow(string templateName, string body)
        {
            InitializeComponent();
            Title = string.IsNullOrWhiteSpace(templateName)
                ? "Предпросмотр POU"
                : "Предпросмотр POU — " + templateName;
            _doc = TemplatePouLayout.BuildPages(body);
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
            if (showLinks)
                foreach (var l in p.Links) AddLink(l, ox, oy);
            foreach (var b in p.Blocks) AddBlock(b, ox, oy, showParams);
            if (showPrims)
                foreach (var pr in p.Prims) AddPrim(pr, ox, oy);
            StatusText.Text = $"Блоков: {p.Blocks.Count}; связей: {p.Links.Count}; подписей: {p.Prims.Count}; " +
                $"область: {p.Width}×{p.Height}" +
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

        private void AddPrim(PouPreviewPrim p, int ox, int oy)
        {
            var tb = new TextBlock
            {
                Text = p.Text, FontSize = 9, Foreground = MakeBrush("#333333"), ToolTip = p.Text
            };
            Canvas.SetLeft(tb, p.X - ox);
            Canvas.SetTop(tb, p.Y - oy);
            Surface.Children.Add(tb);
        }

        private static Brush FillFor(PouPreviewBlock b) =>
            MakeBrush(b.IsMaster ? "#FFF2CC" : b.IsSource ? "#D5E8D4" : "#DAE8FC");

        private static Brush StrokeFor(PouPreviewBlock b) =>
            MakeBrush(b.IsMaster ? "#D6B656" : b.IsSource ? "#82B366" : "#6C8EBF");

        private static Brush MakeBrush(string hex) =>
            (Brush)new BrushConverter().ConvertFromString(hex)!;

        private static string TooltipFor(PouPreviewBlock b) =>
            $"T11ID: {b.T11Id}\nInfo: {b.Info}\nT11Text: {b.T11Text}\nGROBJTYPE: {b.GroBjType}\ncardId: {b.CardId}\nIV: {b.Iv}";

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