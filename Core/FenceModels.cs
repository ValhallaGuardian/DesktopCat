using System.Text.Json;

namespace DesktopCat;

/// <summary>Jeden fence. Przynależność ikon jest wirtualna: pliki zostają tam, gdzie są (na pulpicie).</summary>
public sealed class FenceModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Nowy fence";
    public bool IsDefault { get; set; }                 // "Kocia kuweta": tu trafia wszystko, co nie ma swojego fence'a
    public bool Collapsed { get; set; }
    public int X { get; set; } = int.MinValue;          // piksele ekranu (wirtualny pulpit); MinValue = nieustawione
    public int Y { get; set; } = int.MinValue;
    public double Width { get; set; } = 320;            // DIP
    public double Height { get; set; } = 240;           // DIP (wysokość rozwiniętego fence'a)
    public List<string> Items { get; set; } = new();    // pełne ścieżki
}

public sealed class FenceLayout
{
    public int Version { get; set; } = 1;
    public List<FenceModel> Fences { get; set; } = new();

    /// <summary>
    /// Ikony, których chwilowo nie ma na pulpicie. Zostają w swoim fence'u przez 14 dni, dzięki czemu
    /// instalator, który kasuje i odtwarza skrót, nie wyrzuca go z Twojego fence'a.
    /// </summary>
    public Dictionary<string, DateTime> Missing { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class FenceStore
{
    private static string FilePath => Path.Combine(AppSettings.Dir, "fences.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static FenceLayout Load() => Load(FilePath);

    internal static FenceLayout Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var layout = JsonSerializer.Deserialize<FenceLayout>(File.ReadAllText(path));
                if (layout is not null)
                {
                    layout.Missing = new Dictionary<string, DateTime>(layout.Missing, StringComparer.OrdinalIgnoreCase);
                    return layout;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            try { File.Copy(path, path + ".bad", overwrite: true); } catch { }   // uszkodzony plik zachowujemy
        }
        return new FenceLayout { Missing = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase) };
    }

    /// <summary>Zapis atomowy: najpierw plik tymczasowy, potem podmiana (brak uszkodzeń przy zaniku prądu).</summary>
    public static void Save(FenceLayout layout) => Save(layout, FilePath);

    internal static void Save(FenceLayout layout, string path)
    {
        if (App.IsUninstalling) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(layout, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}

public static class DesktopPaths
{
    public static string User => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string Common => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
}

public sealed record MovePair(string From, string To);

/// <summary>Cofnięcie sprzątania ze starej wersji (ta przenosiła pliki do folderów Dokumenty/Multimedia/Aplikacje).</summary>
public static class LegacyUndo
{
    private static string LogPath => Path.Combine(AppSettings.Dir, "last-clean.json");
    public static bool Exists => File.Exists(LogPath);

    public static int Run()
    {
        int restored = 0;
        try
        {
            if (!File.Exists(LogPath)) return 0;
            var moves = JsonSerializer.Deserialize<List<MovePair>>(File.ReadAllText(LogPath)) ?? new();

            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var m = moves[i];
                try
                {
                    if (File.Exists(m.To) && !File.Exists(m.From)) { File.Move(m.To, m.From); restored++; }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error(ex); }
            }
            File.Delete(LogPath);

            foreach (var name in new[] { "Dokumenty", "Multimedia", "Aplikacje" })
            {
                var dir = Path.Combine(DesktopPaths.User, name);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }
        catch (Exception ex) { Log.Error(ex); }
        return restored;
    }
}
