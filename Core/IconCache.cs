using System.Collections.Concurrent;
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

    private static readonly object Gate = new();
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<Action<ImageSource?>>> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<(string Key, string Path, string Ext)> Queue = new();

    static IconCache()
    {
        var worker = new Thread(WorkerLoop) { IsBackground = true, Name = "DesktopCat.IconLoader" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static ImageSource? GetOrLoad(string path, Action<ImageSource?> onLoaded)
    {
        var (key, ext) = KeyFor(path);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;

            if (InFlight.TryGetValue(key, out var callbacks))
            {
                callbacks.Add(onLoaded);
            }
            else
            {
                InFlight.Add(key, new List<Action<ImageSource?>> { onLoaded });
                Queue.Add((key, path, ext));
            }
        }

        return null;
    }

    private static (string Key, string Ext) KeyFor(string path)
    {
        var isDir = Directory.Exists(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var perItem = isDir || ext is "" or ".exe" or ".lnk" or ".ico" or ".url" or ".msi" or ".appref-ms";
        return (perItem ? path : "ext:" + ext, ext);
    }

    private static void WorkerLoop()
    {
        foreach (var (key, path, ext) in Queue.GetConsumingEnumerable())
        {
            ImageSource? icon = null;
            try { icon = LoadNative(path, ext); }
            catch (Exception ex) { Log.Error(ex); }

            List<Action<ImageSource?>>? callbacks;
            lock (Gate)
            {
                if (icon is not null) Cache[key] = icon;
                if (!InFlight.Remove(key, out callbacks)) continue;
            }

            foreach (var callback in callbacks)
            {
                try { callback(icon); }
                catch (Exception ex) { Log.Error(ex); }
            }
        }
    }

    private static ImageSource? LoadNative(string path, string ext)
    {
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
                    return src;
                }
                finally { DestroyIcon(info.hIcon); }
            }
        }
        catch (Exception ex) { Log.Error(ex); }
        return null;
    }

    /// <summary>Bezpiecznik na tygodnie pracy: cache nie rośnie bez końca.</summary>
    public static void TrimIfLarge()
    {
        lock (Gate)
        {
            if (Cache.Count > 500) Cache.Clear();
        }
    }
}
