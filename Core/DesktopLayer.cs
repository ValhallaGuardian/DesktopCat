using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>
/// Warstwa "pulpitu". Tryb normalny: okna leżą na samym dole (pod aplikacjami i pełnym ekranem, nad tapetą).
/// Tryb "pulpit pokazany" (Win+D, wszystkie okna zminimalizowane): okna wychodzą na wierzch,
/// żeby nie znikać pod pulpitem. Gdy tylko pojawi się zwykłe okno aplikacji, wracają na dół.
/// Plus pomocnicze funkcje do wielu monitorów (piksele fizyczne) i globalny skrót.
/// </summary>
public static class DesktopLayer
{
    public const uint ModAlt = 0x0001, ModControl = 0x0002;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_APPWINDOW = 0x00040000;
    private const int WM_WINDOWPOSCHANGING = 0x0046, WM_DISPLAYCHANGE = 0x007E, WM_HOTKEY = 0x0312;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;
    private const uint EVENT_SYSTEM_MENUSTART = 0x0004, EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int HotkeyId = 0x4341;   // "CA"
    private static readonly IntPtr HWND_BOTTOM = (IntPtr)1, HWND_TOPMOST = (IntPtr)(-1);

    // ---------- struktury i importy ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS { public IntPtr hwnd; public IntPtr hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    // ---------- stan warstwy ----------

    private static readonly HashSet<IntPtr> Pinned = new();
    private static readonly HashSet<IntPtr> Raised = new();   // okna tymczasowo na wierzchu (np. przywołany kotek)
    private static bool _above;                                // true = "pulpit pokazany" (Win+D)
    private static readonly Dictionary<IntPtr, int> Tiers = new();   // 0 = fence'e, 1 = łóżeczko, 2 = kotek (wyżej = ponad niższymi)
    private static DispatcherTimer? _tierTimer;
    private static bool _reapplying;                          // ochrona przed pętlą: ułożenie warstw samo zmienia kolejność okien

    private static IntPtr Desired(IntPtr h) => (_above || Raised.Contains(h)) ? HWND_TOPMOST : HWND_BOTTOM;

    /// <summary>
    /// Okno podlega warstwie pulpitu. Hak WM_WINDOWPOSCHANGING wymusza docelową pozycję w kolejności okien.
    /// noActivate = kliknięcie nie aktywuje okna (kotek).
    /// </summary>
    public static void PinToBottom(Window w, bool noActivate, int tier = 0)
    {
        void Attach()
        {
            var h = new WindowInteropHelper(w).Handle;
            if (noActivate)
                SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

            HwndSource.FromHwnd(h)?.AddHook(ZOrderHook);
            Pinned.Add(h);
            Tiers[h] = tier;
            w.Closed += (_, _) => { Pinned.Remove(h); Raised.Remove(h); Tiers.Remove(h); };
            SetWindowPos(h, Desired(h), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            ScheduleTiers();
        }

        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Attach();
        else w.SourceInitialized += (_, _) => Attach();
    }

    /// <summary>Układa okna pulpitu warstwami: fence'e najniżej, nad nimi łóżeczko, na wierzchu kotek.</summary>
    public static void ReapplyTiers()
    {
        _reapplying = true;
        try
        {
            foreach (var h in Pinned.Where(h => Desired(h) == HWND_BOTTOM && IsWindowVisible(h))
                                    .OrderByDescending(h => Tiers.GetValueOrDefault(h)).ToList())
                SetWindowPos(h, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // najwyższa warstwa pierwsza, niższe pod nią

            foreach (var h in Pinned.Where(h => Desired(h) == HWND_TOPMOST && IsWindowVisible(h))
                                    .OrderBy(h => Tiers.GetValueOrDefault(h)).ToList())
                SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        finally { _reapplying = false; }
    }

    private static void ScheduleTiers()
    {
        if (_tierTimer is null)
        {
            _tierTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _tierTimer.Tick += (_, _) => { _tierTimer.Stop(); ReapplyTiers(); };
        }
        _tierTimer.Stop();
        _tierTimer.Start();
    }

    /// <summary>Ustawia położenie i rozmiar okna w pikselach (zmiana rozmiaru fence'a).</summary>
    public static void SetBounds(IntPtr hwnd, int x, int y, int width, int height)
        => SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);

    private static IntPtr ZOrderHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0006 /*WM_ACTIVATE*/ && (wParam.ToInt64() & 0xFFFF) != 0) ScheduleTiers();   // kliknięty fence nie może wejść nad kotka

        if (msg == WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                if (!_reapplying) ScheduleTiers();             // np. kotek wracający z wierzchu nie może wylądować pod łóżeczkiem
                var want = Desired(hwnd);
                if (pos.hwndInsertAfter != want)
                {
                    pos.hwndInsertAfter = want;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Tymczasowe wyniesienie jednego okna na wierzch (przywołanie kotka) albo powrót na dół.</summary>
    public static void Raise(Window w, bool on)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        if (on) Raised.Add(h); else Raised.Remove(h);
        SetWindowPos(h, Desired(h), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // ---------- Win+D: pulpit pokazany ----------

    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "ForegroundStaging", "MultitaskingViewFrame", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow"
    };

    private static DispatcherTimer? _evalTimer;
    private static WinEventProc? _menuProc;
    private static (int X, int Y) _lastMenu;
    private static long _lastMenuTick;
    private static WinEventProc? _winEventProc;   // pole statyczne: delegat nie może zostać zebrany przez GC
    private static readonly List<IntPtr> Hooks = new();

    /// <summary>Nasłuchuje zmian okna pierwszoplanowego i minimalizacji (zdarzenia systemowe, zero odpytywania).</summary>
    public static void StartDesktopWatcher()
    {
        _evalTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _evalTimer.Tick += (_, _) => { _evalTimer.Stop(); Evaluate(); };
        _winEventProc = (hook, evt, hwnd, o, c, t, ts) => { _evalTimer.Stop(); _evalTimer.Start(); };

        Hooks.Add(SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));
        Hooks.Add(SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));

        // Zapamiętaj, gdzie użytkownik kliknął prawym na pulpicie (start klasycznego menu kontekstowego)
        _menuProc = (hook, evt, hwnd, o, c, t, ts) => { _lastMenu = CursorPos(); _lastMenuTick = Environment.TickCount64; };
        Hooks.Add(SetWinEventHook(EVENT_SYSTEM_MENUSTART, EVENT_SYSTEM_MENUSTART, IntPtr.Zero, _menuProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));

        Evaluate();
    }

    /// <summary>Punkt ostatniego menu kontekstowego w systemie, jeśli było niedawno; inaczej null.</summary>
    public static (int X, int Y)? RecentMenuPoint(TimeSpan maxAge)
    {
        if (_lastMenuTick == 0 || Environment.TickCount64 - _lastMenuTick > maxAge.TotalMilliseconds) return null;
        return _lastMenu;
    }

    /// <summary>Okno przepuszcza kliknięcia i najechanie myszą do okien pod spodem (napisy przy kotku).</summary>
    public static void SetClickThrough(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | 0x20 /*WS_EX_TRANSPARENT*/);
    }

    /// <summary>Okno nie-aktywowalne (kotek) na chwilę staje się aktywowalne: bez tego menu WPF może się nie pokazać.</summary>
    public static void SetNoActivate(Window w, bool on)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        int ex = GetWindowLong(h, GWL_EXSTYLE);
        SetWindowLong(h, GWL_EXSTYLE, on ? ex | WS_EX_NOACTIVATE : ex & ~WS_EX_NOACTIVATE);
    }

    public static void ActivateWindow(Window w) => ForceForeground(w);

    /// <summary>
    /// Wysuwa okno na pierwszy plan i daje mu fokus klawiatury. Windows potrafi to zablokować procesowi w tle;
    /// wtedy krótkie "stuknięcie" klawisza Alt odblokowuje przełączenie okna.
    /// </summary>
    public static void ForceForeground(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;

        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;

        SetForegroundWindow(h);
        if (GetForegroundWindow() != h)
        {
            keybd_event(0x12, 0, 0, UIntPtr.Zero);        // Alt w dół
            keybd_event(0x12, 0, 0x2, UIntPtr.Zero);      // Alt w górę
            SetForegroundWindow(h);
        }
        w.Activate();
    }

    public static void StopDesktopWatcher()
    {
        foreach (var h in Hooks) if (h != IntPtr.Zero) UnhookWinEvent(h);
        Hooks.Clear();
        _evalTimer?.Stop();
    }

    private static void Evaluate()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out uint pid);
                var cls = ClassName(fg);
                bool? want;

                if (pid == (uint)Environment.ProcessId) want = null;                     // klikamy nasze okno: bez zmian
                else if (cls is "Progman" or "WorkerW") want = !AnyAppWindowOnScreen();  // pulpit aktywny
                else if (ShellClasses.Contains(cls)) want = null;                        // pasek zadań, Start itp.: bez zmian
                else want = false;                                                       // zwykła aplikacja

                if (want is bool b) SetAbove(b);
            }
            DesktopIcons.EnsureHidden();   // Eksplorer lubi sam pokazać ikony po zmianach
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static void SetAbove(bool above)
    {
        if (_above == above) return;
        _above = above;
        foreach (var h in Pinned.ToArray())
        {
            if (above && IsIconic(h)) ShowWindow(h, 4 /*SW_SHOWNOACTIVATE*/);
            if (IsWindowVisible(h)) SetWindowPos(h, Desired(h), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        ReapplyTiers();
    }

    /// <summary>Czy na ekranie jest jakiekolwiek zwykłe okno aplikacji (reguła jak w Alt+Tab)?</summary>
    private static bool AnyAppWindowOnScreen()
    {
        bool found = false;
        uint ourPid = (uint)Environment.ProcessId;

        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;

            int ex = GetWindowLong(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
            if (GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return true;
            if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) return true;

            GetWindowThreadProcessId(h, out uint pid);
            if (pid == ourPid) return true;

            var cls = ClassName(h);
            if (cls is "Progman" or "WorkerW" || ShellClasses.Contains(cls)) return true;

            GetWindowRect(h, out var r);
            if (r.Right - r.Left < 50 || r.Bottom - r.Top < 50) return true;

            found = true;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(256);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    // ---------- monitory ----------

    public static void WatchDisplayChanges(Window w, Action onChange)
    {
        void Attach()
        {
            HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook(
                (IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == WM_DISPLAYCHANGE)
                        _ = Task.Delay(700).ContinueWith(_ => w.Dispatcher.BeginInvoke(onChange), TaskScheduler.Default);
                    return IntPtr.Zero;
                });
        }

        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Attach();
        else w.SourceInitialized += (_, _) => Attach();
    }

    /// <summary>Globalny skrót (działa też, gdy okno jest ukryte).</summary>
    public static void AddHotkey(Window w, uint modifiers, uint vk, Action action)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        if (!RegisterHotKey(h, HotkeyId, modifiers | 0x4000 /*MOD_NOREPEAT*/, vk)) return;   // zajęty przez inną aplikację

        HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && wp.ToInt32() == HotkeyId)
            {
                handled = true;
                w.Dispatcher.BeginInvoke(action);
            }
            return IntPtr.Zero;
        });
        w.Closed += (_, _) => UnregisterHotKey(h, HotkeyId);
    }

    public static RECT GetRect(IntPtr hwnd) { GetWindowRect(hwnd, out var r); return r; }

    public static void MoveTo(IntPtr hwnd, int x, int y)
        => SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    public static bool PointOnAnyMonitor(int x, int y)
        => MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONULL) != IntPtr.Zero;

    public static bool CenterOnAnyMonitor(IntPtr hwnd)
    {
        var r = GetRect(hwnd);
        return PointOnAnyMonitor((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    public static (int X, int Y) CursorPos()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    /// <summary>Skala systemowa (do domyślnych pozycji, zanim okno istnieje).</summary>
    public static double SystemScale() => GetDpiForSystem() / 96.0;

    public static RECT PrimaryWorkArea() => WorkAreaOf(MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY));

    public static RECT WorkAreaAt(int x, int y)
        => WorkAreaOf(MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST));

    private static RECT WorkAreaOf(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    public static List<RECT> WorkAreas()
    {
        var list = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT r, IntPtr d) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(m, ref info)) list.Add(info.rcWork);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// Czy okno pierwszoplanowe zajmuje cały monitor (gra, film, prezentacja)? Zmaksymalizowane okno
    /// zostawia pasek zadań, więc nie liczy się jako pełny ekran. Wtedy kotek nie spaceruje.
    /// </summary>
    public static bool IsFullscreenAppRunning()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)Environment.ProcessId) return false;

            var cls = ClassName(fg);
            if (cls is "Progman" or "WorkerW" || ShellClasses.Contains(cls)) return false;

            if (!GetWindowRect(fg, out var r)) return false;
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST), ref info)) return false;

            var m = info.rcMonitor;
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }
        catch { return false; }
    }
}
