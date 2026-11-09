using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopCat;

/// <summary>
/// Własna ikona w zasobniku (Shell_NotifyIcon) z natywnym menu. Bez zewnętrznych bibliotek,
/// więc nie ma pytań o zgodność pakietu ani ukrytych błędów tworzenia ikony.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public sealed record Item(string Text, Action? Click = null, bool Checked = false, bool Separator = false);

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10;
    private const int WM_APP_TRAY = 0x8001;                         // WM_APP + 1
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    private const uint MF_STRING = 0x0, MF_CHECKED = 0x8, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 0x2, TPM_BOTTOMALIGN = 0x20, TPM_RETURNCMD = 0x100;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string text);

    private readonly System.Drawing.Icon _icon;
    private readonly string _tip;
    private readonly Func<IReadOnlyList<Item>> _items;
    private readonly Action _leftClick;
    private readonly HwndSource _source;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public TrayIcon(System.Drawing.Icon icon, string tooltip, Func<IReadOnlyList<Item>> items, Action leftClick)
    {
        _icon = icon;
        _tip = tooltip;
        _items = items;
        _leftClick = leftClick;

        // ukryte okno odbierające komunikaty ikony (zwykłe okno najwyższego poziomu: dostaje też "TaskbarCreated")
        _source = new HwndSource(new HwndSourceParameters("DesktopCatTray")
        {
            WindowStyle = unchecked((int)0x80000000),   // WS_POPUP, niewidoczne
            ExtendedWindowStyle = 0x80                  // WS_EX_TOOLWINDOW
        });
        _source.AddHook(WndProc);
        Add();
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _source.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon.Handle,
        szTip = Trunc(_tip, 127),
        szInfo = "",
        szInfoTitle = ""
    };

    private void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        bool ok = Shell_NotifyIcon(NIM_ADD, ref d);
        Log.Info($"Zasobnik: dodanie ikony => {(ok ? "OK" : "BŁĄD")}");
    }

    public void ShowBalloon(string title, string message)
    {
        var d = Data(NIF_INFO);
        d.szInfoTitle = Trunc(title, 63);
        d.szInfo = Trunc(message, 255);
        d.dwInfoFlags = 0x1 | 0x10;                     // NIIF_INFO | NIIF_NOSOUND
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APP_TRAY)
        {
            int ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONUP) { handled = true; App.Guard("ikona w zasobniku", _leftClick); }
            else if (ev == WM_RBUTTONUP) { handled = true; ShowMenu(); }
        }
        else if ((uint)msg == _taskbarCreated)          // Eksplorer wystartował od nowa
        {
            handled = true;
            Add();
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var items = _items();
        var menu = CreatePopupMenu();
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Separator) AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                else AppendMenu(menu, MF_STRING | (items[i].Checked ? MF_CHECKED : 0), new UIntPtr((uint)(i + 1)), items[i].Text);
            }

            GetCursorPos(out var pt);
            SetForegroundWindow(_source.Handle);        // bez tego menu nie zamyka się po kliknięciu obok
            uint cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, _source.Handle, IntPtr.Zero);
            PostMessage(_source.Handle, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);

            if (cmd > 0 && items[(int)cmd - 1].Click is { } click)
            {
                var text = items[(int)cmd - 1].Text;
                Application.Current.Dispatcher.BeginInvoke(new Action(() => App.Guard(text, click)));   // po zamknięciu menu
            }
        }
        finally { DestroyMenu(menu); }
    }

    /// <summary>
    /// Windows 11 domyślnie chowa nowe ikony w zasobniku w ukrytych ("^"). Raz, po pierwszym uruchomieniu,
    /// oznaczamy ikonę kotka jako przypiętą do paska (wpis w HKCU, tylko dla tej aplikacji).
    /// Jeśli później ją schowasz, nie przypinamy jej ponownie.
    /// </summary>
    public void PromoteSoon()
    {
        if (App.Settings.TrayPromoted) return;

        int attempts = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };   // Eksplorer tworzy wpis z opóźnieniem
        timer.Tick += (_, _) =>
        {
            attempts++;
            if (TryPromote() || attempts >= 6)
            {
                timer.Stop();
                App.Settings.TrayPromoted = true;
                App.Settings.Save();
            }
        };
        timer.Start();
    }

    private static bool TryPromote()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return false;
            var name = Path.GetFileName(exe);

            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: true);
            if (root is null) return false;                                        // starszy Windows: nie ma takiego ustawienia

            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub, writable: true);
                if (k?.GetValue("ExecutablePath") is string path && path.EndsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    Log.Info("Zasobnik: ikona oznaczona jako przypięta do paska");
                    return true;
                }
            }
        }
        catch (Exception ex) { Log.Error(ex); }
        return false;
    }

    public void Dispose()
    {
        try
        {
            var d = Data(0);
            Shell_NotifyIcon(NIM_DELETE, ref d);
        }
        catch { }
        _source.Dispose();
        _icon.Dispose();
    }

    private static string Trunc(string s, int max) => s.Length > max ? s[..max] : s;
}
