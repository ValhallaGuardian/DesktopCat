using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopCat;

/// <summary>
/// Ukrywa prawdziwe ikony pulpitu (kontrolkę SysListView32 Eksploratora) na czas działania fence'ów.
/// To tylko ukrycie okna: nic nie zmienia w ustawieniach Windows ani w plikach.
/// Po restarcie Eksploratora / wylogowaniu ikony wracają same; przy normalnym zamknięciu kotka przywracamy je od razu.
/// </summary>
public static class DesktopIcons
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string s);

    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    /// <summary>Czy mamy trzymać ikony ukryte.</summary>
    public static bool Enabled { get; private set; }

    private static bool _watchdogStarted;

    public static void SetHidden(bool hidden)
    {
        Enabled = hidden;
        var lv = FindListView();
        if (lv == IntPtr.Zero) return;

        if (hidden)
        {
            ShowWindow(lv, 0);          // SW_HIDE
            StartWatchdog();
        }
        else
        {
            // SW_SHOW + SWP_SHOWWINDOW (NOMOVE|NOSIZE|NOZORDER|NOACTIVATE): dwa sposoby, żeby lista na pewno wróciła
            ShowWindow(lv, 5);
            SetWindowPos(lv, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0040);
        }
    }

    /// <summary>
    /// Uruchamia lekki proces pomocniczy, który przywróci ikony, gdy kotek zniknie z jakiegokolwiek powodu
    /// (zabicie w Menedżerze zadań, awaria, zatrzymanie z Visual Studio).
    /// </summary>
    private static void StartWatchdog()
    {
        if (_watchdogStarted) return;
        _watchdogStarted = true;
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;

            Process.Start(new ProcessStartInfo(exe, $"--watch {Environment.ProcessId}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    public static void EnsureHidden()
    {
        if (!Enabled) return;
        var lv = FindListView();
        if (lv != IntPtr.Zero && IsWindowVisible(lv)) ShowWindow(lv, 0);
    }

    public static void Restore() => SetHidden(false);

    /// <summary>Po restarcie Eksploratora lista ikon powstaje od nowa: chowamy ją ponownie.</summary>
    public static void WatchExplorerRestart(Window w)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if ((uint)msg == TaskbarCreated)
                _ = Task.Delay(1500).ContinueWith(_ => w.Dispatcher.BeginInvoke(EnsureHidden), TaskScheduler.Default);
            return IntPtr.Zero;
        });
    }

    /// <summary>Lista ikon leży w Progman albo (po zmianie tapety / na nowszych Windowsach) w jednym z WorkerW.</summary>
    private static IntPtr FindListView()
    {
        var defView = IntPtr.Zero;

        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);

        if (defView == IntPtr.Zero)
        {
            var worker = IntPtr.Zero;
            while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            {
                defView = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) break;
            }
        }

        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }
}
