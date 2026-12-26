using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GpuKontrol.Core;

namespace GpuKontrol.Ui;

/// <summary>Uygulama temasına uygun koyu ileti penceresi. Windows'un beyaz MessageBox penceresi yerine kullanılır.</summary>
internal static class Dialog
{
    public static MessageBoxResult Show(string message, string? title = null, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
    {
        bool tr = Loc.Lang == "tr";
        var owner = Application.Current?.MainWindow;
        var win = new Window
        {
            Title = title ?? Loc.T("app.title"),
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.Height,
            Width = 470, FontFamily = new FontFamily("Segoe UI"), Foreground = Ui.B("Fg"), UseLayoutRounding = true,
            SnapsToDevicePixels = true,
        };
        if (owner is { IsVisible: true }) { win.Owner = owner; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else { win.WindowStartupLocation = WindowStartupLocation.CenterScreen; win.Topmost = true; }

        // Pencere kapatma veya Esc sonucu: yalnızca Tamam varsa Tamam, Evet/Hayır'da Hayır, diğerlerinde İptal.
        MessageBoxResult chosen = buttons == MessageBoxButton.OK ? MessageBoxResult.OK : buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.Cancel;

        // ---- Başlık ----
        var titleText = new TextBlock { Text = win.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.B("FgDim"), VerticalAlignment = VerticalAlignment.Center };
        var closeGlyph = new TextBlock { Text = "\uE711", FontFamily = new FontFamily(Ui.IconFont), FontSize = 11, Foreground = Ui.B("FgDim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var close = new Border { Child = closeGlyph, Width = 30, Height = 28, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        close.SetResourceReference(Border.CornerRadiusProperty, "RadiusSm");
        close.MouseEnter += (_, _) => close.Background = Ui.B("PanelHi");
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.MouseLeftButtonUp += (_, _) => win.Close();
        var header = new Grid { Margin = new Thickness(22, 14, 12, 4), Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(titleText); Grid.SetColumn(close, 1); header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { win.DragMove(); } catch { } } };

        // ---- Simge + mesaj ----
        string? glyph = icon switch
        {
            MessageBoxImage.Error => "\uE783",
            MessageBoxImage.Warning => "\uE7BA",
            MessageBoxImage.Information => "\uE946",
            MessageBoxImage.Question => "\uE897",
            _ => null,
        };
        string colorKey = icon switch { MessageBoxImage.Warning => "Warn", MessageBoxImage.Error => "Danger", _ => "Accent" };
        var text = new TextBlock { Text = message, FontSize = 14, LineHeight = 20, Foreground = Ui.B("Fg"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
        var body = new Grid { Margin = new Thickness(22, 8, 22, 20) };
        if (glyph != null)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            var ic = new TextBlock { Text = glyph, FontFamily = new FontFamily(Ui.IconFont), FontSize = 22, Foreground = Ui.B(colorKey), Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            body.Children.Add(ic); Grid.SetColumn(text, 1); body.Children.Add(text);
        }
        else body.Children.Add(text);

        // ---- Düğmeler ----
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(22, 0, 16, 16) };
        Button? defaultBtn = null;
        void Add(string label, MessageBoxResult value, bool primary, bool cancel = false)
        {
            var b = Ui.Btn(label, () => { chosen = value; win.Close(); });
            if (primary) { b.Style = (Style)Application.Current.FindResource("Primary"); defaultBtn = b; }
            b.MinWidth = 92; b.HorizontalContentAlignment = HorizontalAlignment.Center; b.Padding = new Thickness(18, 7, 18, 7);
            b.Margin = new Thickness(8, 0, 0, 0); b.IsDefault = primary; b.IsCancel = cancel;
            row.Children.Add(b);
        }
        string ok = tr ? "Tamam" : "OK", yes = tr ? "Evet" : "Yes", no = tr ? "Hayır" : "No", cancelT = tr ? "İptal" : "Cancel";
        switch (buttons)
        {
            case MessageBoxButton.OK: Add(ok, MessageBoxResult.OK, true, true); break;
            case MessageBoxButton.OKCancel: Add(ok, MessageBoxResult.OK, true); Add(cancelT, MessageBoxResult.Cancel, false, true); break;
            case MessageBoxButton.YesNo: Add(yes, MessageBoxResult.Yes, true); Add(no, MessageBoxResult.No, false, true); break;
            case MessageBoxButton.YesNoCancel: Add(yes, MessageBoxResult.Yes, true); Add(no, MessageBoxResult.No, false); Add(cancelT, MessageBoxResult.Cancel, false, true); break;
        }

        var content = new StackPanel();
        content.Children.Add(header); content.Children.Add(body); content.Children.Add(row);
        var card = new Border
        {
            Child = content, Background = Ui.B("Panel"), BorderBrush = Ui.B("Border2"), BorderThickness = new Thickness(1),
            Margin = new Thickness(18),
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        Ui.Round(card, "RadiusLg");
        win.Content = card;
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && buttons == MessageBoxButton.OK) { chosen = MessageBoxResult.OK; win.Close(); }
        };
        win.Loaded += (_, _) => defaultBtn?.Focus();
        win.ShowDialog();
        return chosen;
    }
}
