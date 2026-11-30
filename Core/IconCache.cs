using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCat;

/// <summary>Ikony plików i folderów przez SHGetFileInfo (działa też dla folderów i skrótów).</summary>
public static class IconCache
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    private const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0, SHGFI_LINKOVERLAY = 0x8000;

    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string path)
    {
        bool isDir = Directory.Exists(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();

        // programy, skróty i foldery mają własne ikony; reszta współdzieli ikonę po rozszerzeniu
        bool perItem = isDir || ext is "" or ".exe" or ".lnk" or ".ico" or ".url" or ".msi" or ".appref-ms";
        var key = perItem ? path : "ext:" + ext;

        if (Cache.TryGetValue(key, out var cached)) return cached;

        ImageSource? result = null;
        try
        {
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            if (ext == ".lnk") flags |= SHGFI_LINKOVERLAY;

            var info = new SHFILEINFO();
            var ok = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
            if (ok != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            {
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(
                        info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    result = src;
                }
                finally { DestroyIcon(info.hIcon); }   // bez tego wyciekają uchwyty GDI
            }
        }
        catch { /* brak ikony – pokażemy pusty obrazek */ }

        Cache[key] = result;
        return result;
    }

    /// <summary>Bezpiecznik na tygodnie pracy: cache nie rośnie bez końca.</summary>
    public static void TrimIfLarge()
    {
        if (Cache.Count > 500) Cache.Clear();
    }
}
