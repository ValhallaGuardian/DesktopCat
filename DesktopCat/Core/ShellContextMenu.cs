using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopCat;

/// <summary>
/// Prawdziwe menu kontekstowe powłoki Windows (IContextMenu): to samo, co po kliknięciu prawym na ikonę na pulpicie
/// (Otwórz, Otwórz za pomocą, Wytnij, Kopiuj, Utwórz skrót, Usuń, Właściwości i wpisy programów, np. 7-Zip).
/// Do menu dopisujemy własne pozycje (przenoszenie między fence'ami itd.).
/// </summary>
public static class ShellContextMenu
{
    /// <summary>Własna pozycja menu. Submenu != null grupuje pozycje w podmenu o tej nazwie.</summary>
    public sealed record CustomEntry(int Id, string Text, string? Submenu = null);

    private const uint CustomBase = 0x8000;                 // id powłoki: 1..0x7FFF, nasze: 0x8000+
    private const uint CMF_NORMAL = 0x0;
    private const uint MF_STRING = 0x0, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 0x2, TPM_RETURNCMD = 0x100;
    private const int WM_NULL = 0x0, WM_INITMENUPOPUP = 0x117, WM_DRAWITEM = 0x2B, WM_MEASUREITEM = 0x2C, WM_MENUCHAR = 0x120;

    private static Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");

    private static IContextMenu2? _cm2;
    private static IContextMenu3? _cm3;

    // ---------- COM ----------

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out IntPtr pidl, ref uint attrs);
        void EnumObjects(IntPtr hwnd, int flags, out IntPtr enumIdList);
        void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        void GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] apidl, ref uint attrs);
        void GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] apidl,
                           ref Guid riid, IntPtr reserved, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        void GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
        void SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        void InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
    }

    // Interfejsy COM w .NET nie dziedziczą po sobie na poziomie tablicy metod: każdy deklarujemy osobno, z pełną listą metod
    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        void InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        void InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    // ---------- P/Invoke ----------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);
    [DllImport("shell32.dll")] private static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    // ---------- API ----------

    /// <summary>
    /// Pokazuje menu. Zwraca: null = nie udało się (użyj menu zapasowego), 0 = nic nie wybrano albo polecenie
    /// powłoki zostało wykonane, &gt;0 = Id wybranej pozycji własnej.
    /// </summary>
    public static int? Show(Window owner, IReadOnlyList<string> paths, IReadOnlyList<CustomEntry> custom, (int X, int Y) at)
    {
        var hwnd = new WindowInteropHelper(owner).Handle;
        if (hwnd == IntPtr.Zero) return null;

        var pidls = new List<IntPtr>();
        IntPtr menu = IntPtr.Zero;
        IContextMenu? cm = null;
        HwndSource? source = null;

        try
        {
            // wiele zaznaczonych ikon: powłoka wymaga wspólnego folderu nadrzędnego (pulpit użytkownika / publiczny)
            var children = new List<IntPtr>();
            IShellFolder? parent = null;
            string? parentDir = null;

            foreach (var path in paths)
            {
                var dir = Path.GetDirectoryName(path);
                if (parentDir is not null && !string.Equals(dir, parentDir, StringComparison.OrdinalIgnoreCase)) continue;
                if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) continue;
                pidls.Add(pidl);

                if (parent is null)
                {
                    var iid = IID_IShellFolder;
                    if (SHBindToParent(pidl, ref iid, out var ppv, out _) != 0) return null;
                    parent = (IShellFolder)Marshal.GetObjectForIUnknown(ppv);
                    Marshal.Release(ppv);
                    parentDir = dir;
                }
                children.Add(ILFindLastID(pidl));
            }
            if (parent is null || children.Count == 0) return null;

            var iidCm = IID_IContextMenu;
            parent.GetUIObjectOf(hwnd, (uint)children.Count, children.ToArray(), ref iidCm, IntPtr.Zero, out var obj);
            cm = (IContextMenu)obj;

            menu = CreatePopupMenu();
            if (cm.QueryContextMenu(menu, 0, 1, 0x7FFF, CMF_NORMAL) < 0) return null;

            AppendCustom(menu, custom);

            _cm2 = cm as IContextMenu2;
            _cm3 = cm as IContextMenu3;
            source = HwndSource.FromHwnd(hwnd);
            source?.AddHook(MenuHook);                 // podmenu "Wyślij do" / "Otwórz za pomocą" są rysowane przez powłokę

            DesktopLayer.ForceForeground(owner);
            uint cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, at.X, at.Y, hwnd, IntPtr.Zero);
            PostMessage(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);   // standardowy zabieg po menu podręcznym

            if (cmd == 0) return 0;
            if (cmd >= CustomBase) return (int)(cmd - CustomBase);

            var info = new CMINVOKECOMMANDINFO
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(),
                hwnd = hwnd,
                lpVerb = (IntPtr)(int)(cmd - 1),       // polecenie wskazane indeksem (id - idCmdFirst)
                nShow = 1                              // SW_SHOWNORMAL
            };
            cm.InvokeCommand(ref info);
            return 0;
        }
        finally
        {
            source?.RemoveHook(MenuHook);
            _cm2 = null;
            _cm3 = null;
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
            if (cm is not null) Marshal.ReleaseComObject(cm);
        }
    }

    private static void AppendCustom(IntPtr menu, IReadOnlyList<CustomEntry> custom)
    {
        if (custom.Count == 0) return;
        AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);

        foreach (var group in custom.Where(c => c.Submenu is not null).GroupBy(c => c.Submenu!))
        {
            var sub = CreatePopupMenu();
            foreach (var e in group) AppendMenu(sub, MF_STRING, new UIntPtr(CustomBase + (uint)e.Id), e.Text);
            AppendMenu(menu, MF_POPUP, new UIntPtr((ulong)sub.ToInt64()), group.Key);   // podmenu niszczy DestroyMenu rodzica
        }
        foreach (var e in custom.Where(c => c.Submenu is null))
            AppendMenu(menu, MF_STRING, new UIntPtr(CustomBase + (uint)e.Id), e.Text);
    }

    private static IntPtr MenuHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (_cm3 is not null && msg is WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR)
            {
                _cm3.HandleMenuMsg2((uint)msg, wParam, lParam, out var result);
                handled = true;
                return result;
            }
            if (_cm2 is not null && msg is WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM)
            {
                _cm2.HandleMenuMsg((uint)msg, wParam, lParam);
                handled = true;
                return msg == WM_INITMENUPOPUP ? IntPtr.Zero : (IntPtr)1;
            }
        }
        catch { /* rozszerzenie powłoki zawiodło: ignorujemy, menu działa dalej */ }
        return IntPtr.Zero;
    }
}
