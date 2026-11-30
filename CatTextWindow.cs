using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopCat;

/// <summary>
/// Mały napis przy kotku: albo etykieta z imieniem (ciemne, lekko przezroczyste tło), albo dymek z "meoow".
/// Okno jest "przezroczyste dla myszy" i nie aktywuje się, więc nie przeszkadza w klikaniu kotka.
/// Leży w tej samej warstwie pulpitu co kotek (pod oknami aplikacji, nad kotkiem).
/// </summary>
public sealed class CatTextWindow : Window
{
    private readonly TextBlock _text;
    private readonly FrameworkElement _root;
    private int _hideVersion;

    public CatTextWindow(bool bubble)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        _text = new TextBlock
        {
            FontSize = bubble ? 14 : 13,
            FontWeight = bubble ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = bubble ? new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)) : Brushes.White,
            TextAlignment = TextAlignment.Center
        };
        _root = bubble ? BuildBubble() : BuildTag();
        Content = _root;
        Opacity = 0;

        DesktopLayer.PinToBottom(this, noActivate: true, tier: 3);
        SourceInitialized += (_, _) => DesktopLayer.SetClickThrough(this);
    }

    /// <summary>Etykieta z imieniem: ciemne, lekko przezroczyste tło i biały napis.</summary>
    private FrameworkElement BuildTag() => new Border
    {
        Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x18, 0x18, 0x18)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(11, 4, 11, 5),
        Margin = new Thickness(2),
        Child = _text
    };

    /// <summary>Dymek: jasne pole z ogonkiem w lewym dolnym rogu (wskazuje kotka).</summary>
    private FrameworkElement BuildBubble()
    {
        var fill = new SolidColorBrush(Color.FromArgb(0xF4, 0xFF, 0xFF, 0xFF));
        var body = new Border
        {
            Background = fill,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0x20, 0x20, 0x20)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 6, 12, 7),
            Child = _text
        };
        var tail = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L16,0 L0,13 Z"),
            Fill = fill,
            Margin = new Thickness(10, -1, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var grid = new Grid { Margin = new Thickness(2) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(tail, 1);
        grid.Children.Add(body);
        grid.Children.Add(tail);
        return grid;
    }

    /// <summary>Pokazuje napis (płynne pojawienie się).</summary>
    public void ShowText(string text)
    {
        _hideVersion++;                                   // unieważnia ewentualne trwające znikanie
        _text.Text = text;
        if (!IsVisible) Show();
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(150)));
    }

    /// <summary>Płynne zniknięcie, potem ukrycie okna.</summary>
    public void HideSoft()
    {
        if (!IsVisible) return;
        int version = ++_hideVersion;
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) =>
        {
            if (version == _hideVersion) Hide();          // jeśli w międzyczasie pokazano nowy napis, nie chowamy
        };
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Rozmiar napisu w pikselach ekranu (do ustawienia pozycji względem kotka).</summary>
    public (int Width, int Height) SizePx()
    {
        _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((int)(_root.DesiredSize.Width * dpi.DpiScaleX), (int)(_root.DesiredSize.Height * dpi.DpiScaleY));
    }

    public void MoveToPx(int x, int y)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) DesktopLayer.MoveTo(h, x, y);
    }
}
