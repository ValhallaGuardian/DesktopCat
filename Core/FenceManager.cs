using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace DesktopCat;

/// <summary>
/// Zarządza fence'ami: model (zapisywany w fences.json), okna, śledzenie nowych ikon na pulpicie.
/// Narzut: 2 FileSystemWatchery (bez podfolderów) + debounce 400 ms. Bez odpytywania.
/// </summary>
public sealed class FenceManager : IDisposable
{
    private readonly Dictionary<string, FenceWindow> _windows = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentQueue<(string Old, string New)> _renames = new();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _keeper = new() { Interval = TimeSpan.FromSeconds(20) };

    private FenceLayout _layout = new();
    private HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);
    private bool _enabled = true, _scanning, _again;

    /// <summary>Zmienił się układ fence'ów (spis fence'ów odświeża się na tej podstawie).</summary>
    public event Action? LayoutChanged;

    public IReadOnlyList<FenceModel> Fences => _layout.Fences;
    public FenceModel DefaultFence => _layout.Fences.First(f => f.IsDefault);

    // ---------- start / stop ----------

    public void Start()
    {
        _layout = FenceStore.Load();
        EnsureDefaultFence();

        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = ReconcileAsync(announce: true); };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); FenceStore.Save(_layout); };
        _keeper.Tick += (_, _) => DesktopIcons.EnsureHidden();   // jedno tanie sprawdzenie co 20 s
        _keeper.Start();

        // pierwsze skanowanie synchronicznie: okna mają od razu poprawną zawartość
        var scan = ScanDesktop();
        if (scan is not null) ApplyScan(scan);

        foreach (var dir in new[] { DesktopPaths.User, DesktopPaths.Common })
            if (MakeWatcher(dir) is { } w) _watchers.Add(w);

        SystemEvents.UserPreferenceChanged += OnPrefs;   // zmiana motywu jasny/ciemny
        SetEnabled(App.Settings.FencesEnabled);
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnPrefs;   // statyczny event – inaczej wyciek
        _debounce.Stop(); _keeper.Stop();
        if (!App.IsUninstalling && _saveTimer.IsEnabled) { _saveTimer.Stop(); FenceStore.Save(_layout); }   // dopisz niezapisane zmiany
        foreach (var w in _watchers) w.Dispose();
        foreach (var w in _windows.Values) w.Close();
    }

    /// <summary>Wyłączone fence'e = okna schowane i prawdziwe ikony pulpitu znów widoczne.</summary>
    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        DesktopIcons.SetHidden(enabled);
        RefreshWindows();
    }

    // ---------- skanowanie pulpitu ----------

    private FileSystemWatcher? MakeWatcher(string dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        try
        {
            var w = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 16384
            };
            w.Created += (_, _) => Schedule();
            w.Deleted += (_, _) => Schedule();
            w.Renamed += (_, e) => { _renames.Enqueue((e.OldFullPath, e.FullPath)); Schedule(); };
            w.Error += (_, _) => Schedule();
            w.EnableRaisingEvents = true;
            return w;
        }
        catch (Exception ex) { Log.Error(ex); return null; }
    }

    private void Schedule()
        => Application.Current?.Dispatcher.BeginInvoke(new Action(() => { _debounce.Stop(); _debounce.Start(); }));

    /// <summary>Pliki i foldery z pulpitu użytkownika i publicznego (bez ukrytych/systemowych). null = pulpit niedostępny.</summary>
    private static HashSet<string>? ScanDesktop()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(DesktopPaths.User)) return null;

        foreach (var dir in new[] { DesktopPaths.User, DesktopPaths.Common })
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) set.Add(e.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error(ex); }
        }
        return set;
    }

    /// <summary>
    /// Skanuje pulpit w tle, a zmiany nanosi na UI. Zwraca liczbę NOWYCH ikon, które trafiły do domyślnego fence'a.
    /// Tego używa też ręczne "Posprzątaj".
    /// </summary>
    public async Task<int> ReconcileAsync(bool announce)
    {
        if (_scanning) { _again = true; return 0; }
        _scanning = true;
        int total = 0;
        try
        {
            do
            {
                _again = false;
                var scan = await Task.Run(ScanDesktop);
                int added = scan is null ? 0 : ApplyScan(scan);
                total += added;
                if (added > 0 && announce) App.Cat?.ReactToNewIcons(added);
            } while (_again);
        }
        catch (Exception ex) { Log.Error(ex); }
        finally { _scanning = false; }
        return total;
    }

    private int ApplyScan(HashSet<string> scan)
    {
        _present = scan;
        var renames = new List<(string Old, string New)>();
        while (_renames.TryDequeue(out var rename))
            renames.Add(rename);

        bool changed = ReconcileLayout(_layout, scan, renames, DateTime.UtcNow, out int added);
        if (changed) { SaveSoon(); RefreshWindows(); }
        return added;
    }

    internal static bool ReconcileLayout(
        FenceLayout layout,
        HashSet<string> scan,
        IEnumerable<(string Old, string New)> renames,
        DateTime now,
        out int addedCount)
    {
        bool changed = false;
        addedCount = 0;

        foreach (var (oldPath, newPath) in renames)
        {
            foreach (var fence in layout.Fences)
            {
                for (int i = 0; i < fence.Items.Count; i++)
                {
                    if (Eq(fence.Items[i], oldPath))
                    {
                        fence.Items[i] = newPath;
                        changed = true;
                    }
                }
            }
        }

        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fence in layout.Fences)
        {
            for (int i = fence.Items.Count - 1; i >= 0; i--)
            {
                var key = fence.Items[i];
                if (!assigned.Add(key)) { fence.Items.RemoveAt(i); changed = true; continue; }

                if (scan.Contains(key)) { if (layout.Missing.Remove(key)) changed = true; }
                else if (!layout.Missing.TryGetValue(key, out var since)) { layout.Missing[key] = now; changed = true; }
                else if (now - since > TimeSpan.FromDays(14)) { fence.Items.RemoveAt(i); layout.Missing.Remove(key); changed = true; }
            }
        }

        var defaultFence = layout.Fences.First(fence => fence.IsDefault);
        foreach (var key in scan.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (!assigned.Contains(key))
            {
                defaultFence.Items.Add(key);
                addedCount++;
                changed = true;
            }
        }

        return changed;
    }

    // ---------- okna ----------

    private void EnsureDefaultFence()
    {
        var defaults = _layout.Fences.Where(f => f.IsDefault).ToList();
        for (int i = 1; i < defaults.Count; i++) defaults[i].IsDefault = false;   // uszkodzony plik: zostaje jeden

        if (defaults.Count == 0)
            _layout.Fences.Insert(0, new FenceModel { Name = "Kocia kuweta", IsDefault = true, Width = 360, Height = 300 });
    }

    private void RefreshWindows()
    {
        foreach (var id in _windows.Keys.Where(id => _layout.Fences.All(f => f.Id != id)).ToList())
        {
            _windows[id].Close();
            _windows.Remove(id);
        }

        foreach (var m in _layout.Fences)
        {
            if (!_windows.TryGetValue(m.Id, out var w))
            {
                PlaceIfNeeded(m);
                w = new FenceWindow(this, m);
                _windows[m.Id] = w;
            }

            w.ApplyTheme();
            w.Update(m.Items.Where(k => _present.Contains(k)).ToList());

            if (_enabled && !w.IsVisible) w.Show();
            else if (!_enabled && w.IsVisible) w.Hide();
        }

        LayoutChanged?.Invoke();
    }

    private void OnPrefs(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        Application.Current?.Dispatcher.BeginInvoke(new Action(() => { foreach (var w in _windows.Values) w.ApplyTheme(); }));
    }

    // ---------- pozycje ----------

    public (int X, int Y) DefaultPositionFor(FenceModel m)
    {
        int idx = Math.Max(0, _layout.Fences.IndexOf(m));
        var wa = DesktopLayer.PrimaryWorkArea();
        double s = DesktopLayer.SystemScale();
        return (wa.Left + (int)((40 + 28 * idx) * s), wa.Top + (int)((40 + 28 * idx) * s));
    }

    private void PlaceIfNeeded(FenceModel m)
    {
        // brak zapisanej pozycji albo monitor, na którym fence stał, zniknął
        if (m.X != int.MinValue && DesktopLayer.PointOnAnyMonitor(m.X + 24, m.Y + 12)) return;
        (m.X, m.Y) = DefaultPositionFor(m);
    }

    // ---------- operacje użytkownika ----------

    public FenceModel? RequestNewFence((int X, int Y)? at = null)
    {
        var name = PromptWindow.Ask("Nowy fence", "Nazwa fence'a:", "Nowy fence");
        return string.IsNullOrWhiteSpace(name) ? null : CreateFence(name.Trim(), at);
    }

    public FenceModel CreateFence(string name, (int X, int Y)? at = null)
    {
        var m = new FenceModel { Name = name };
        var pos = at ?? DesktopLayer.CursorPos();
        var wa = DesktopLayer.WorkAreaAt(pos.X, pos.Y);
        double s = DesktopLayer.SystemScale();
        int w = (int)(m.Width * s), h = (int)(m.Height * s);
        m.X = Math.Clamp(pos.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
        m.Y = Math.Clamp(pos.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));

        _layout.Fences.Add(m);
        SaveSoon();
        RefreshWindows();
        return m;
    }

    public void RenameFence(FenceModel m)
    {
        var name = PromptWindow.Ask("Zmień nazwę", "Nowa nazwa fence'a:", m.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        m.Name = name.Trim();
        SaveSoon();
        RefreshWindows();
    }

    public void DeleteFence(FenceModel m, Window? owner = null)
    {
        if (m.IsDefault) return;

        var text = $"Czy na pewno chcesz usunąć fence „{m.Name}”?\n\n" +
                   $"Jego ikony trafią do „{DefaultFence.Name}”. Żadne pliki nie zostaną usunięte.";
        var answer = owner is null
            ? MessageBox.Show(text, "Usuń fence", MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(owner, text, "Usuń fence", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var def = DefaultFence;
        foreach (var k in m.Items) if (!def.Items.Any(i => Eq(i, k))) def.Items.Add(k);
        _layout.Fences.Remove(m);
        SaveSoon();
        RefreshWindows();
    }

    public void MoveItems(IEnumerable<string> keys, string targetId)
    {
        var target = _layout.Fences.FirstOrDefault(f => f.Id == targetId);
        if (target is null) return;

        bool changed = false;
        foreach (var k in keys)
        {
            foreach (var f in _layout.Fences)
                if (f != target) changed |= f.Items.RemoveAll(i => Eq(i, k)) > 0;

            if (!target.Items.Any(i => Eq(i, k))) { target.Items.Add(k); changed = true; }
        }
        if (changed) { SaveSoon(); RefreshWindows(); }
    }

    public void MoveToNewFence(IEnumerable<string> keys)
    {
        var m = RequestNewFence(DesktopLayer.CursorPos());
        if (m is not null) MoveItems(keys, m.Id);
    }

    public void SortFence(FenceModel m)
    {
        m.Items.Sort((a, b) => string.Compare(DisplayName(a), DisplayName(b), StringComparison.OrdinalIgnoreCase));
        SaveSoon();
        RefreshWindows();
    }

    /// <summary>Usunięcie ikony = kosz Windows (można przywrócić; przywrócona wraca do swojego fence'a).</summary>
    public void RecycleItems(IEnumerable<string> keys)
    {
        foreach (var k in keys)
        {
            try
            {
                if (Directory.Exists(k)) FileSystem.DeleteDirectory(k, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else if (File.Exists(k)) FileSystem.DeleteFile(k, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex) { Log.Error(ex); }
        }
        // resztą zajmie się watcher
    }

    // ---------- spis, podświetlanie, zmiana nazwy ikony ----------

    /// <summary>Zmiana wyglądu (np. suwak przezroczystości w ustawieniach) na żywo dla wszystkich fence'ów.</summary>
    public void ApplyAppearance()
    {
        foreach (var w in _windows.Values) w.ApplyTheme();
    }

    public int CountFor(FenceModel m) => m.Items.Count(k => _present.Contains(k));

    public void OpenList() => FenceListWindow.ShowOrActivate(this);

    /// <summary>Wyciąga fence na wierzch na 5 sekund (także, gdy jest pod oknami lub wyłączony).</summary>
    public void ShowFence(FenceModel m)
    {
        if (!_enabled) App.SetFencesEnabled(true);
        if (_windows.TryGetValue(m.Id, out var w)) w.Spotlight();
    }

    public void RenameItem(string path)
    {
        bool isDir = Directory.Exists(path);
        var ext = isDir ? "" : Path.GetExtension(path);
        var current = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);

        var name = PromptWindow.Ask("Zmień nazwę", "Nowa nazwa:", current);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show("Nazwa zawiera niedozwolone znaki.", "Zmień nazwę", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var target = Path.Combine(Path.GetDirectoryName(path)!, name + ext);
        try
        {
            if (isDir) Directory.Move(path, target); else File.Move(path, target);
            // przynależność do fence'a zachowa się sama (zdarzenie Renamed z obserwatora folderu)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "Nie udało się zmienić nazwy", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- zapis ----------

    /// <summary>Zapis z opóźnieniem 800 ms: seria zmian (np. rozciąganie okna) to jeden zapis.</summary>
    public void SaveSoon()
    {
        if (App.IsUninstalling) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void NotifyChanged() => SaveSoon();

    private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static string DisplayName(string path)
        => Directory.Exists(path) ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
}
