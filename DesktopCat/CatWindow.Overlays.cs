using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>Imię kotka (etykieta po najechaniu myszką) i dymki z miauczeniem.</summary>
public partial class CatWindow
{
    private static readonly string[] Meows =
        { "meoow", "miau!", "mrrr…", "prrr", "mrau?", "miaaau~", "meow meow!", "nya~", "mrrr mrr", "miau miau!", "mrrrau" };
    private static readonly string[] SleepSounds = { "zzz…", "mrrr…", "prrr…", "…miau…", "zzz zzz" };
    private static readonly string[] WalkSounds = { "miau!", "mrau!", "meow!", "mrrr?", "miau miau" };

    private CatTextWindow? _tag, _bubble;
    private readonly DispatcherTimer _bubbleTimer = new();
    private readonly DispatcherTimer _bubbleHideTimer = new();
    private readonly DispatcherTimer _overlayTimer = new() { Interval = TimeSpan.FromMilliseconds(50 ) };
    private double _topFraction = 0.15;           // jaka część wysokości klatki to pustka nad kotkiem (napisy są nad samym kotkiem)

    private void InitOverlays()
    {
        _bubbleTimer.Tick += (_, _) => { _bubbleTimer.Stop(); ShowBubble(); ScheduleBubble(); };
        _bubbleHideTimer.Tick += (_, _) => { _bubbleHideTimer.Stop(); _bubble?.HideSoft(); };
        _overlayTimer.Tick += (_, _) =>
        {
            if (!OverlaysVisible()) _overlayTimer.Stop();          // timer działa tylko, gdy jakiś napis jest widoczny
            else PositionOverlays();
        };
        ScheduleBubble();
    }

    private bool OverlaysVisible() => (_tag?.IsVisible ?? false) || (_bubble?.IsVisible ?? false);

    // ---------- imię ----------

    private void OnCatMouseEnter(object sender, MouseEventArgs e) => ShowTag();
    private void OnCatMouseLeave(object sender, MouseEventArgs e) => HideTag();

    private void ShowTag()
    {
        var name = App.Settings.CatName;
        if (string.IsNullOrWhiteSpace(name) || _carried || !IsVisible) return;

        _tag ??= new CatTextWindow(bubble: false);
        _tag.ShowText(name);
        PositionOverlays();
        _overlayTimer.Start();
    }

    private void HideTag() => _tag?.HideSoft();

    private void HideOverlays()
    {
        _tag?.HideSoft();
        _bubble?.HideSoft();
        _bubbleHideTimer.Stop();
    }

    /// <summary>Pytanie o imię: przy pierwszym uruchomieniu i z menu ("Imię kotka…").</summary>
    public void AskForName(bool firstRun = false)
    {
        var name = PromptWindow.Ask(
            firstRun ? "Witaj! Nadaj kotkowi imię" : "Imię kotka",
            firstRun ? "Jak ma na imię Twój kotek? (Imię pojawi się nad nim, gdy najedziesz kursorem.)" : "Imię kotka:",
            App.Settings.CatName ?? "");
        if (name is null) return;

        App.Settings.CatName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        App.Settings.Save();
    }

    private void OnRename(object sender, RoutedEventArgs e) => App.Guard("Imię kotka", () => AskForName());

    // ---------- dymki ----------

    public void RescheduleBubbles() => ScheduleBubble();

    private void ScheduleBubble()
    {
        _bubbleTimer.Stop();
        int average = App.Settings.BubbleEverySeconds;
        if (average <= 0) return;                                   // 0 = dymki wyłączone
        _bubbleTimer.Interval = TimeSpan.FromSeconds(average * (0.6 + _rng.NextDouble() * 0.8));
        _bubbleTimer.Start();
    }

    private void ShowBubble()
    {
        if (!IsVisible || Paused || _carried || DesktopLayer.IsFullscreenAppRunning()) return;

        var pool = _sleeping ? SleepSounds : _walker.Walking ? WalkSounds : Meows;
        _bubble ??= new CatTextWindow(bubble: true);
        _bubble.ShowText(pool[_rng.Next(pool.Length)]);
        PositionOverlays();
        _overlayTimer.Start();

        _bubbleHideTimer.Stop();
        _bubbleHideTimer.Interval = TimeSpan.FromSeconds(2.6 + _rng.NextDouble() * 1.6);   // widoczny kilka sekund
        _bubbleHideTimer.Start();
    }

    // ---------- położenie napisów ----------

    /// <summary>Etykieta z imieniem leży nad głową kotka, dymek na północny wschód od niego (obok głowy).</summary>
    private void PositionOverlays()
    {
        var h = Hwnd;
        if (h == IntPtr.Zero) return;

        var r = DesktopLayer.GetRect(h);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int size = (int)(CatRoot.Width * dpi);
        int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        int visualTop = cy - size / 2 + (int)(_topFraction * size);   // góra widocznego kotka (bez pustego miejsca na klatce)
        var area = DesktopLayer.WorkAreaAt(cx, cy);

        int tagHeight = 0;
        if (_tag is { IsVisible: true } tag)
        {
            var (w, hh) = tag.SizePx();
            tagHeight = hh;
            tag.MoveToPx(Math.Clamp(cx - w / 2, area.Left, Math.Max(area.Left, area.Right - w)),
                         Math.Max(area.Top, visualTop - hh - (int)(4 * dpi)));
        }

        if (_bubble is { IsVisible: true } bubble)
        {
            var (w, hb) = bubble.SizePx();
            int x = cx + (int)(0.10 * size);
            int y = visualTop + (int)(0.12 * size) - hb - (tagHeight > 0 ? tagHeight + (int)(4 * dpi) : 0);   // nad etykietą, gdy obie widoczne
            bubble.MoveToPx(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w)),
                            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - hb)));
        }
    }
}
