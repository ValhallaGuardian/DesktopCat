using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopCat;

/// <summary>Tryb jasny/ciemny zgodny z ustawieniem aplikacji w Windows.</summary>
public static class Theme
{
    public static bool IsLight
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return (k?.GetValue("AppsUseLightTheme") as int?) != 0;
            }
            catch { return true; }
        }
    }

    public static Color BackgroundColor => IsLight ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x2B, 0x2B, 0x2B);
    public static Color HeaderColor => IsLight ? Color.FromRgb(0xDE, 0xDE, 0xDE) : Color.FromRgb(0x1F, 0x1F, 0x1F);

    /// <summary>Pole tekstowe w oknach z własnymi kolorami (jasny tekst na jasnym polu byłby niewidoczny).</summary>
    public static Brush Field => Make(IsLight ? "#FFFFFF" : "#3A3A3A");

    public static Color FieldColor => IsLight ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0x3A, 0x3A, 0x3A);

    /// <summary>Pionowy gradient nieprzezroczystości: od góry (topOpacity) do dołu (bottomOpacity).</summary>
    public static Brush VerticalFade(Color color, double topOpacity, double bottomOpacity)
    {
        Color At(double opacity) => Color.FromArgb(
            (byte)Math.Max(1, Math.Round(255 * Math.Clamp(opacity, 0, 1))), color.R, color.G, color.B);

        var brush = new LinearGradientBrush(At(topOpacity), At(bottomOpacity), new Point(0.5, 0), new Point(0.5, 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Kolor z daną nieprzezroczystością (0..1). Minimum alfa=1, żeby okno nadal łapało kliknięcia.</summary>
    public static Brush Translucent(Color color, double opacity)
    {
        byte alpha = (byte)Math.Max(1, Math.Round(255 * Math.Clamp(opacity, 0, 1)));
        var b = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        b.Freeze();
        return b;
    }

    public static Brush Background => Make(IsLight ? "#F3F3F3" : "#2B2B2B");
    public static Brush Header => Make(IsLight ? "#DEDEDE" : "#1F1F1F");
    public static Brush Foreground => Make(IsLight ? "#1B1B1B" : "#F0F0F0");

    private static SolidColorBrush Make(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
