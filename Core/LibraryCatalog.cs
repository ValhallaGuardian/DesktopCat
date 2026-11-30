using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace DesktopCat;

/// <summary>Jedna pozycja biblioteki wbudowanej w program (folder Library\ w projekcie).</summary>
public sealed record LibraryItem(string Category, string Name, string FileName, string ResourceName, string? SidecarResource);

/// <summary>
/// Biblioteka animacji i łóżeczek wbudowana w program. Przed zbudowaniem wrzucasz pliki do folderów projektu
/// Library\idle, walk, sleep, carried, events, beds (opcjonalnie obok pliku Nazwa.png plik Nazwa.json z ustawieniami animacji).
/// W Personalizacji użytkownik wybiera pozycje; wybrany plik jest kopiowany do folderu animacji w %LOCALAPPDATA%\DesktopCat\.
/// </summary>
public static class LibraryCatalog
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };
    private static List<LibraryItem>? _items;

    public static string BedFile => Path.Combine(AppSettings.Dir, "bed.png");

    public static IReadOnlyList<LibraryItem> Items
    {
        get { EnsureLoaded(); return _items!; }
    }

    public static IReadOnlyList<LibraryItem> In(string category)
        => Items.Where(i => string.Equals(i.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();

    private static void EnsureLoaded()
    {
        if (_items is not null) return;

        var names = typeof(LibraryCatalog).Assembly.GetManifestResourceNames();
        var byPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names) byPath.TryAdd(n.Replace('\\', '/'), n);       // MSBuild zapisuje RecursiveDir z ukośnikiem odwrotnym

        var list = new List<LibraryItem>();
        foreach (var (path, original) in byPath)
        {
            if (!path.StartsWith("Library/", StringComparison.OrdinalIgnoreCase)) continue;
            var rest = path["Library/".Length..];
            int slash = rest.IndexOf('/');
            if (slash <= 0) continue;

            var category = rest[..slash].ToLowerInvariant();
            var file = Path.GetFileName(rest);
            if (!ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;

            var sidecarKey = $"Library/{category}/{Path.GetFileNameWithoutExtension(file)}.json";
            list.Add(new LibraryItem(category, Pretty(file), file, original,
                byPath.TryGetValue(sidecarKey, out var sidecar) ? sidecar : null));
        }

        _items = list.OrderBy(i => i.Category, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(i => Regex.Replace(i.Name, @"\d+", m => m.Value.PadLeft(10, '0')), StringComparer.OrdinalIgnoreCase)
                     .ToList();
    }

    private static string Pretty(string file)
        => Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Trim();

    private static Stream? Open(string resource) => typeof(LibraryCatalog).Assembly.GetManifestResourceStream(resource);

    // ---------- podgląd ----------

    /// <summary>Obraz z biblioteki (miniatura łóżeczka).</summary>
    public static BitmapSource? LoadBitmap(LibraryItem item)
    {
        try
        {
            using var stream = Open(item.ResourceName);
            if (stream is null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;              // po wczytaniu strumień można zamknąć
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    /// <summary>Animacja z biblioteki do podglądu: rozpakowanie do folderu tymczasowego i wczytanie tym samym kodem co zwykłe animacje.</summary>
    public static Clip? PreviewClip(LibraryItem item)
    {
        var dir = Path.Combine(AppSettings.Dir, "_preview", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            Extract(item, dir);
            return AnimationLibrary.LoadDirectory(dir, "podgląd " + item.Name, cache: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* klatki są już w pamięci; resztki sprzątamy przy starcie */ }
        }
    }

    public static void CleanPreviewFolder()
    {
        try { Directory.Delete(Path.Combine(AppSettings.Dir, "_preview"), recursive: true); } catch { }
    }

    // ---------- wybór animacji dla miejsca ----------

    public static string? ChoiceOf(string slot)
        => App.Settings.AnimationChoices.TryGetValue(slot, out var choice) ? choice : null;

    /// <summary>Kopiuje wybraną animację do folderu miejsca (poprzednia zostaje zastąpiona).</summary>
    public static void Apply(string slot, LibraryItem item)
    {
        var dir = AnimationLibrary.FolderOf(slot);
        Directory.CreateDirectory(dir);
        ClearFolder(dir);
        Extract(item, dir);
        App.Settings.AnimationChoices[slot] = item.FileName;
        App.Settings.ClearedSlots.Remove(slot);
        App.Settings.Save();
    }

    /// <summary>Własny plik użytkownika (spoza biblioteki).</summary>
    public static void ApplyFile(string slot, string path)
    {
        var dir = AnimationLibrary.FolderOf(slot);
        Directory.CreateDirectory(dir);
        ClearFolder(dir);
        File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), overwrite: true);
        App.Settings.AnimationChoices[slot] = "plik:" + Path.GetFileName(path);
        App.Settings.ClearedSlots.Remove(slot);
        App.Settings.Save();
    }

    public static void Clear(string slot)
    {
        var dir = AnimationLibrary.FolderOf(slot);
        if (Directory.Exists(dir)) ClearFolder(dir);
        App.Settings.AnimationChoices.Remove(slot);
        if (!App.Settings.ClearedSlots.Contains(slot)) App.Settings.ClearedSlots.Add(slot);   // świadomie puste: nie ustawiamy domyślnej
        App.Settings.Save();
    }

    private static void Extract(LibraryItem item, string dir)
    {
        using (var source = Open(item.ResourceName) ?? throw new FileNotFoundException(item.ResourceName))
        using (var target = File.Create(Path.Combine(dir, item.FileName)))
            source.CopyTo(target);

        if (item.SidecarResource is not null)
        {
            using var source = Open(item.SidecarResource);
            if (source is not null)
            {
                using var target = File.Create(Path.Combine(dir, "animation.json"));   // ustawienia animacji (fps, facing...)
                source.CopyTo(target);
            }
        }
    }

    /// <summary>Usuwa z folderu miejsca tylko obrazy i animation.json (pozostałe pliki użytkownika zostają).</summary>
    private static void ClearFolder(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            bool isImage = ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant());
            bool isConfig = string.Equals(Path.GetFileName(file), "animation.json", StringComparison.OrdinalIgnoreCase);
            if (!isImage && !isConfig) continue;
            try { File.Delete(file); }
            catch (IOException ex) { Log.Error(ex); }
        }
    }

    // ---------- łóżeczko ----------

    public static void ApplyBed(LibraryItem item)
    {
        Directory.CreateDirectory(AppSettings.Dir);
        using (var source = Open(item.ResourceName) ?? throw new FileNotFoundException(item.ResourceName))
        using (var target = File.Create(BedFile))
            source.CopyTo(target);
        App.Settings.BedChoice = item.FileName;
        App.Settings.BedCleared = false;
        App.Settings.Save();
    }

    public static void ApplyBedFile(string path)
    {
        Directory.CreateDirectory(AppSettings.Dir);
        File.Copy(path, BedFile, overwrite: true);
        App.Settings.BedChoice = "plik:" + Path.GetFileName(path);
        App.Settings.BedCleared = false;
        App.Settings.Save();
    }

    /// <summary>Powrót do łóżeczka rysowanego w kodzie.</summary>
    public static void ClearBed()
    {
        try { if (File.Exists(BedFile)) File.Delete(BedFile); } catch (IOException ex) { Log.Error(ex); }
        App.Settings.BedChoice = null;
        App.Settings.BedCleared = true;
        App.Settings.Save();
    }

    // ---------- start programu ----------

    /// <summary>
    /// Odtwarza wybory z ustawień, gdy folder miejsca został opróżniony, a przy pierwszym uruchomieniu
    /// ustawia sensowne domyślne animacje (po jednej na idle, chód, sen i noszenie) oraz pierwsze łóżeczko.
    /// Zdarzenia użytkownik wybiera sam.
    /// </summary>
    public static void SyncAtStartup()
    {
        try
        {
            CleanPreviewFolder();

            foreach (var slot in AnimationLibrary.Slots)
            {
                if (!App.Settings.AnimationChoices.TryGetValue(slot, out var choice) || choice.StartsWith("plik:", StringComparison.Ordinal)) continue;
                if (AnimationLibrary.HasFrames(slot)) continue;

                var item = In(AnimationLibrary.CategoryOf(slot)).FirstOrDefault(i => string.Equals(i.FileName, choice, StringComparison.OrdinalIgnoreCase));
                if (item is not null) Apply(slot, item);
            }

            // Domyślne animacje: przy KAŻDYM starcie dla miejsc, które są puste i nie zostały świadomie wyczyszczone.
            // Dzięki temu po zbudowaniu programu z nową biblioteką idle/chód/sen/noszenie ustawiają się same,
            // a wybory użytkownika nigdy nie są nadpisywane.
            foreach (var slot in new[] { "idle", "walk", "sleep", "carried" })
            {
                if (App.Settings.ClearedSlots.Contains(slot)) continue;
                if (AnimationLibrary.HasFrames(slot)) continue;
                var pick = PickDefault(slot);
                if (pick is not null) Apply(slot, pick);
            }

            if (!App.Settings.BedCleared && App.Settings.BedChoice is null && !File.Exists(BedFile))
            {
                var beds = In("beds");
                if (beds.Count > 0) ApplyBed(beds[0]);
            }

            LibraryItem? PickDefault(string slot)
            {
                // najpierw pozycja, której nazwa pasuje do miejsca (Idle, Walk/Run, Sleep, Carry...), inaczej pierwsza z puli
                string[] keywords = slot switch
                {
                    "idle" => new[] { "idle" },
                    "walk" => new[] { "walk", "run" },
                    "sleep" => new[] { "sleep", "slumber", "lay", "rest" },
                    _ => new[] { "carr", "held", "hold", "pick", "lift", "grab" }
                };
                var pool = In(slot);
                foreach (var keyword in keywords)
                {
                    var hit = pool.FirstOrDefault(i => i.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
                    if (hit is not null) return hit;
                }
                return pool.FirstOrDefault();
            }
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}
