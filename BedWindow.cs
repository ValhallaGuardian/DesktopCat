using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCat;

/// <summary>
/// Łóżeczko dla kota: mały obiekt na pulpicie, który można przeciągać. Kotek co jakiś czas idzie do niego spać.
/// Własna grafika: plik bed.png w %LOCALAPPDATA%\DesktopCat\ albo Assets\bed.png. Bez nich rysujemy łóżeczko w kodzie.
/// </summary>
public sealed class BedWindow : Window
{
    private readonly Grid _surface;
    private readonly Image _art = new() { Stretch = Stretch.Uniform, Margin = new Thickness(4), IsHitTestVisible = false };
    private readonly ContextMenu _menu = new();
    private bool _placed;

    private IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    /// <summary>Punkt, w którym ma stanąć środek kotka (nieco nad środkiem łóżeczka), w pikselach ekranu.</summary>
    public (int X, int Y) CatSpotPx
    {
        get
        {
            var r = DesktopLayer.GetRect(Hwnd);
            var dpi = VisualTreeHelper.GetDpi(this);
            // środek łóżeczka + przesunięcia z Personalizacji: poziome (dodatnie = w prawo) i pionowe (dodatnie = niżej, -10 = lekko w górę)
            return ((r.Left + r.Right) / 2 + (int)(App.Settings.BedCatOffsetX * dpi.DpiScaleX),
                    (r.Top + r.Bottom) / 2 + (int)((App.Settings.BedCatOffset - 10) * dpi.DpiScaleY));
        }
    }

    public BedWindow()
    {
        Title = "Łóżeczko dla kota";
        Width = 150;
        Height = 110;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        // tło o alfa=1: niewidoczne, ale cały obszar łapie mysz (piksele o alfa=0 przepuszczają kliknięcia)
        _surface = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        _surface.Children.Add(_art);
        Content = _surface;
        Reload();

        ContextMenuService.SetIsEnabled(_surface, false);     // menu otwieramy jawnie (jak u kotka)
        BuildMenu();
        _surface.MouseLeftButtonDown += OnDown;
        _surface.MouseRightButtonUp += OnRightUp;
        _menu.Closed += (_, _) => DesktopLayer.SetNoActivate(this, true);

        DesktopLayer.PinToBottom(this, noActivate: true, tier: 1);
        DesktopLayer.WatchDisplayChanges(this, EnsureOnScreen);

        Loaded += (_, _) => RestorePosition();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) EnsureOnScreen(); };
    }

    private void BuildMenu()
    {
        _menu.Items.Add(Item("😴 Wyślij kotka spać", () => App.Cat?.GoSleepNow()));
        _menu.Items.Add(Item("↩ Przywróć domyślne miejsce", () => { MoveToDefault(); SavePosition(); }));
        _menu.Items.Add(new Separator());
        _menu.Items.Add(Item("🙈 Ukryj łóżeczko", () => App.SetBedVisible(false)));

        static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => App.Guard(header, action);
            return mi;
        }
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DesktopLayer.SetNoActivate(this, false);
            DesktopLayer.ActivateWindow(this);
            _menu.PlacementTarget = _surface;
            _menu.Placement = PlacementMode.MousePoint;
            _menu.IsOpen = true;
            e.Handled = true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            DesktopLayer.SetNoActivate(this, true);
        }
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _placed = true;
        try { DragMove(); } catch (InvalidOperationException) { return; }
        SavePosition();
        DesktopLayer.ReapplyTiers();
    }

    // ---------- pozycja ----------

    private void RestorePosition()
    {
        if (_placed) return;
        if (App.Settings.BedX is int x && App.Settings.BedY is int y) DesktopLayer.MoveTo(Hwnd, x, y);
        else MoveToDefault();
        EnsureOnScreen();
    }

    private void MoveToDefault()
    {
        var h = Hwnd;
        if (h == IntPtr.Zero) return;
        var wa = DesktopLayer.PrimaryWorkArea();
        var r = DesktopLayer.GetRect(h);
        double s = DesktopLayer.SystemScale();
        DesktopLayer.MoveTo(h, wa.Left + (int)(220 * s), wa.Bottom - (r.Bottom - r.Top) - (int)(24 * s));
    }

    /// <summary>Po odłączeniu monitora łóżeczko wraca na główny ekran.</summary>
    private void EnsureOnScreen()
    {
        var h = Hwnd;
        if (h == IntPtr.Zero || DesktopLayer.CenterOnAnyMonitor(h)) return;
        MoveToDefault();
        SavePosition();
    }

    private void SavePosition()
    {
        var r = DesktopLayer.GetRect(Hwnd);
        App.Settings.BedX = r.Left;
        App.Settings.BedY = r.Top;
        App.Settings.Save();
    }

    // ---------- grafika ----------

    /// <summary>
    /// Wczytuje grafikę łóżeczka ponownie (zmiana wyboru w Personalizacji albo rozmiaru kotka).
    /// Własne obrazki (np. 64x64) są skalowane tak samo jak kotek, czyli piksel łóżeczka = piksel kotka, bez wygładzania.
    /// </summary>
    public void Reload()
    {
        var (source, custom) = LoadArt();
        _art.Source = source;

        if (custom && source is BitmapSource bitmap)
        {
            // piksel łóżeczka = piksel kotka (CatSize/64), pomnożony przez osobną skalę łóżeczka z Personalizacji
            double scale = Math.Max(1, App.Settings.CatSize / 64.0) * Math.Clamp(App.Settings.BedScalePercent, 25, 400) / 100.0;
            Width = bitmap.PixelWidth * scale + 8;
            Height = bitmap.PixelHeight * scale + 8;
            RenderOptions.SetBitmapScalingMode(_art, bitmap.PixelHeight <= 128 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        }
        else
        {
            Width = 150;
            Height = 110;
            RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
        }
    }

    private static (ImageSource Source, bool Custom) LoadArt()
    {
        try
        {
            var file = Path.Combine(AppSettings.Dir, "bed.png");
            if (File.Exists(file))
            {
                int width;
                using (var stream = File.OpenRead(file))
                    width = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].PixelWidth;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (width > 512) bmp.DecodePixelWidth = 512;
                bmp.UriSource = new Uri(file);
                bmp.EndInit();
                bmp.Freeze();
                return (bmp, true);
            }
        }
        catch (Exception ex) { Log.Error(ex); }

        try
        {
            var res = new BitmapImage(new Uri("pack://application:,,,/Assets/bed.png", UriKind.Absolute));
            res.Freeze();
            return (res, true);
        }
        catch { /* brak pliku: rysujemy własne */ }

        return (DrawBed(), false);
    }

    private static ImageSource DrawBed()
    {
        var shadow = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0));
        var rim = new SolidColorBrush(Color.FromRgb(0x9A, 0x62, 0x34));
        var rimLight = new SolidColorBrush(Color.FromRgb(0xB8, 0x7C, 0x48));
        var cushion = new SolidColorBrush(Color.FromRgb(0xF1, 0xC7, 0x8A));
        var cushionLight = new SolidColorBrush(Color.FromRgb(0xF9, 0xDF, 0xB4));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawEllipse(shadow, null, new Point(150, 188), 124, 20);       // cień pod spodem
            dc.DrawEllipse(rim, null, new Point(150, 126), 132, 60);          // zewnętrzny wałek
            dc.DrawEllipse(rimLight, null, new Point(150, 118), 132, 54);     // jaśniejsza górna część wałka
            dc.DrawEllipse(cushion, null, new Point(150, 120), 108, 42);      // poduszka
            dc.DrawEllipse(cushionLight, null, new Point(150, 114), 80, 28);  // blask na poduszce
        }

        var bitmap = new RenderTargetBitmap(300, 220, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
