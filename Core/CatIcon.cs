using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCat;

/// <summary>Ikona kotka rysowana w kodzie (używana w zasobniku, gdy nie ma pliku Assets/cat.ico).</summary>
public static class CatIcon
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public static System.Drawing.Icon Create()
    {
        const int size = 32;
        var fur = new SolidColorBrush(Color.FromRgb(0xF2, 0x9B, 0x38));
        var dark = new SolidColorBrush(Color.FromRgb(0x33, 0x2A, 0x24));
        var nose = new SolidColorBrush(Color.FromRgb(0xE8, 0x7A, 0x90));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawGeometry(fur, null, Geometry.Parse("M4,15 L6,2 L14,8 Z"));       // lewe ucho
            dc.DrawGeometry(fur, null, Geometry.Parse("M28,15 L26,2 L18,8 Z"));     // prawe ucho
            dc.DrawEllipse(fur, null, new Point(16, 19), 13, 11);                   // głowa
            dc.DrawEllipse(dark, null, new Point(11, 18), 1.8, 2.6);                // oczy
            dc.DrawEllipse(dark, null, new Point(21, 18), 1.8, 2.6);
            dc.DrawGeometry(nose, null, Geometry.Parse("M14.5,22 L17.5,22 L16,24 Z"));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        ms.Position = 0;

        using var bmp = new System.Drawing.Bitmap(ms);
        var hIcon = bmp.GetHicon();
        try
        {
            using var tmp = System.Drawing.Icon.FromHandle(hIcon);
            return (System.Drawing.Icon)tmp.Clone();
        }
        finally { DestroyIcon(hIcon); }
    }
}
