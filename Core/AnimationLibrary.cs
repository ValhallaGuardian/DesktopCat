using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCat;

/// <summary>Jedna animacja: ciąg klatek, tempo i liczba powtórzeń (dla animacji jednorazowych).</summary>
public sealed class Clip
{
    public string Name { get; init; } = "";
    public BitmapSource[] Frames { get; init; } = Array.Empty<BitmapSource>();
    public double Fps { get; init; } = 10;
    public int? Loops { get; init; }           // null = domyślnie (zdarzenia: losowo 5-7 powtórzeń)
    public double TopFraction { get; init; } = 0.15;   // jaka część wysokości klatki to pustka nad postacią
    public bool Pixelated { get; init; }       // pixel art: skalowanie bez wygładzania (ostre piksele)
    public bool FacesLeft { get; init; }       // czy postać na klatkach patrzy w LEWO (domyślnie w prawo)
}

/// <summary>
/// Biblioteka animacji kotka. Animacje to foldery z klatkami (PNG/JPG/BMP) w
/// %LOCALAPPDATA%\DesktopCat\Animations\ : idle, walk, sleep, carried oraz events\event1..event5.
/// Pusty folder = animacja nieużywana. Zmiany w folderach są wykrywane bez restartu.
/// Opcjonalny plik animation.json w folderze: { "fps": 12, "loops": 2 }.
/// Bez folderów kotek używa arkusza Assets\cat_sprite.png (jeśli jest) albo animacji awaryjnych.
/// </summary>
public static class AnimationLibrary
{
    public static readonly string[] EventNames = { "event1", "event2", "event3", "event4", "event5" };

    /// <summary>Miejsca animacji (sloty), do których wybiera się animacje w Personalizacji.</summary>
    public static readonly string[] Slots = { "idle", "walk", "sleep", "carried", "event1", "event2", "event3", "event4", "event5" };

    /// <summary>Kategoria biblioteki, z której wybiera się animację dla miejsca (wszystkie zdarzenia dzielą pulę "events").</summary>
    public static string CategoryOf(string slot) => slot.StartsWith("event", StringComparison.Ordinal) ? "events" : slot;

    public static string SlotLabel(string slot) => slot switch
    {
        "idle" => "Stanie w miejscu (idle)",
        "walk" => "Chód / bieg",
        "sleep" => "Sen",
        "carried" => "Noszenie (przeciąganie myszką)",
        _ => "Zdarzenie " + slot[^1]
    };
    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp" };
    private const int MaxDecodeWidth = 192;                      // ogranicza pamięć na klatkę

    private static readonly Dictionary<string, (string Signature, Clip Clip)> Cache = new();

    private static bool _sheetLoaded;
    private static Clip? _sheetTail, _sheetWalk;
    private static BitmapSource? _sheetRest;

    public static string Root => Path.Combine(AppSettings.Dir, "Animations");

    public static string FolderOf(string name)
        => name.StartsWith("event", StringComparison.Ordinal) ? Path.Combine(Root, "events", name) : Path.Combine(Root, name);

    // ---------- foldery ----------

    public static void EnsureFolders()
    {
        try
        {
            foreach (var name in new[] { "idle", "walk", "sleep", "carried" }.Concat(EventNames))
                Directory.CreateDirectory(FolderOf(name));

            File.WriteAllText(Path.Combine(Root, "README.txt"), ReadmeText);   // zawsze aktualny opis
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    public static void OpenFolder()
    {
        try
        {
            EnsureFolders();
            Process.Start("explorer.exe", $"\"{Root}\"");
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    public static bool HasFrames(string name)
    {
        try
        {
            var dir = FolderOf(name);
            return Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(IsImage);
        }
        catch { return false; }
    }

    // ---------- pobieranie animacji ----------

    /// <summary>
    /// "idle", "sleep", "carried": tylko folder. "walk": folder, a gdy pusty arkusz sprite'ów.
    /// "tail": wiersz 0 arkusza (ruch ogonem). null = brak animacji, kotek użyje animacji awaryjnej.
    /// </summary>
    public static Clip? Resolve(string name)
    {
        switch (name)
        {
            case "tail":
                LoadSheet();
                return _sheetTail;
            case "walk":
                if (FromFolder("walk") is { } folderWalk) return folderWalk;
                LoadSheet();
                return _sheetWalk;
            default:
                return FromFolder(name);
        }
    }

    /// <summary>Klatka spoczynku z arkusza (null = pokazujemy kotka awaryjnego).</summary>
    public static BitmapSource? Rest
    {
        get { LoadSheet(); return _sheetRest; }
    }

    private static Clip? FromFolder(string name)
        => App.Settings.FolderAnimations ? Load(name, cache: true) : null;

    /// <summary>Animacja zdarzenia z folderu (bez trzymania w pamięci po odtworzeniu).</summary>
    public static Clip? LoadEvent(string name)
        => App.Settings.FolderAnimations ? Load(name, cache: false) : null;

    private sealed record AnimationConfig(
        double Fps, int? Loops, bool? Sheet, string? File, int? FrameWidth, int? FrameHeight,
        int? Columns, int? Rows, int Row, int? Frames, bool? Pixelated, bool FacesLeft);

    private static AnimationConfig ReadConfig(string path)
    {
        double fps = 10;
        int? loops = null;
        bool? sheet = null, pixelated = null;
        string? file = null, facing = null;
        int? frameWidth = null, frameHeight = null, columns = null, rows = null, frames = null;
        int row = 0;

        if (System.IO.File.Exists(path))
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var r = doc.RootElement;

            int? Int(string key) => r.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v) ? v : (int?)null;
            bool? Bool(string key) => r.TryGetProperty(key, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False) ? p.GetBoolean() : (bool?)null;
            string? Str(string key) => r.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

            if (r.TryGetProperty("fps", out var f) && f.ValueKind == JsonValueKind.Number && f.TryGetDouble(out var fv)) fps = Math.Clamp(fv, 1, 60);
            loops = Int("loops") is int explicitLoops ? Math.Clamp(explicitLoops, 1, 20) : null;
            sheet = Bool("sheet");
            pixelated = Bool("pixelated");
            file = Str("file");
            facing = Str("facing");
            frameWidth = Int("frameWidth");
            frameHeight = Int("frameHeight");
            columns = Int("columns");
            rows = Int("rows");
            row = Math.Max(0, Int("row") ?? 0);
            frames = Int("frames");
        }

        return new AnimationConfig(fps, loops, sheet, file, frameWidth, frameHeight, columns, rows, row, frames, pixelated,
            string.Equals(facing, "left", StringComparison.OrdinalIgnoreCase));
    }

    private static Clip? Load(string name, bool cache) => LoadDirectory(FolderOf(name), name, cache);

    /// <summary>Wczytuje animację z dowolnego folderu (klatki albo arkusz). Używane też do podglądu w Personalizacji.</summary>
    public static Clip? LoadDirectory(string dir, string name, bool cache)
    {
        try
        {
            if (!Directory.Exists(dir)) { Cache.Remove(name); return null; }

            var files = Directory.EnumerateFiles(dir).Where(IsImage)
                .OrderBy(f => Regex.Replace(Path.GetFileName(f), @"\d+", m => m.Value.PadLeft(10, '0')), StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (files.Length == 0) { Cache.Remove(name); return null; }

            var configPath = Path.Combine(dir, "animation.json");
            var signature = string.Join('|', files.Select(f => f + File.GetLastWriteTimeUtc(f).Ticks))
                            + (File.Exists(configPath) ? File.GetLastWriteTimeUtc(configPath).Ticks : 0);

            if (cache && Cache.TryGetValue(name, out var cached) && cached.Signature == signature) return cached.Clip;

            var cfg = ReadConfig(configPath);

            // arkusz sprite'ów (jeden plik z wieloma klatkami) albo osobne pliki klatek
            string? sheetFile = null;
            if (cfg.Sheet == true || cfg.FrameWidth is not null || cfg.FrameHeight is not null || cfg.Columns is not null || cfg.Rows is not null)
                sheetFile = files.FirstOrDefault(f => cfg.File is not null && string.Equals(Path.GetFileName(f), cfg.File, StringComparison.OrdinalIgnoreCase)) ?? files[0];
            else if (cfg.Sheet != false && files.Length == 1 && LooksLikeSheet(files[0]))
                sheetFile = files[0];

            var frames = sheetFile is not null
                ? LoadSheetFrames(sheetFile, cfg)
                : files.Select(LoadFrame).Where(b => b is not null).Cast<BitmapSource>().ToArray();
            if (frames.Length == 0) return null;
            if (cfg.Frames is int cap && cap > 0 && cap < frames.Length) frames = frames.Take(cap).ToArray();

            var clip = new Clip
            {
                Name = name,
                Frames = frames,
                Fps = cfg.Fps,
                Loops = cfg.Loops,
                Pixelated = cfg.Pixelated ?? frames[0].PixelHeight <= 128,   // małe klatki = pixel art
                FacesLeft = cfg.FacesLeft,
                TopFraction = ContentTop(frames)
            };
            if (cache) Cache[name] = (signature, clip); else Cache.Remove(name);
            return clip;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    // ---------- arkusze sprite'ów ----------

    /// <summary>Jeden plik, dwa razy szerszy od wysokości i podzielny na kwadraty = poziomy pasek klatek.</summary>
    private static bool LooksLikeSheet(string file)
    {
        using var stream = File.OpenRead(file);      // strumień zamykany od razu: plik nie zostaje zablokowany
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        return h > 0 && w >= h * 2 && w % h == 0;
    }

    /// <summary>
    /// Wycina klatki z arkusza. Bez ustawień: jeden wiersz kwadratowych klatek (szerokość klatki = wysokość pliku),
    /// np. 384x64 = 6 klatek 64x64. Wielowierszowe lub nietypowe arkusze: animation.json (frameWidth, frameHeight,
    /// columns, rows, row). Puste klatki na końcu są pomijane.
    /// </summary>
    private static BitmapSource[] LoadSheetFrames(string file, AnimationConfig cfg)
    {
        var sheet = new BitmapImage();
        sheet.BeginInit();
        sheet.CacheOption = BitmapCacheOption.OnLoad;
        sheet.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        sheet.UriSource = new Uri(file);
        sheet.EndInit();
        sheet.Freeze();

        int w = sheet.PixelWidth, h = sheet.PixelHeight;
        int rows = cfg.Rows is int r && r > 0 ? r : cfg.FrameHeight is int fhc && fhc > 0 ? Math.Max(1, h / fhc) : 1;
        int fh = cfg.FrameHeight is int fhh && fhh > 0 ? fhh : h / rows;
        if (fh <= 0) return Array.Empty<BitmapSource>();

        int fw;
        if (cfg.FrameWidth is int fwc && fwc > 0) fw = fwc;
        else if (cfg.Columns is int c && c > 0) fw = w / c;
        else if (w % fh == 0) fw = fh;                         // kwadratowe klatki
        else fw = GuessFrameWidth(sheet, fh);                  // po przerwach między klatkami
        fw = Math.Clamp(fw, 1, w);

        int cols = Math.Max(1, w / fw);
        int row = Math.Clamp(cfg.Row, 0, Math.Max(0, h / fh - 1));

        var frames = new List<BitmapSource>();
        for (int col = 0; col < cols; col++)
        {
            var cell = new CroppedBitmap(sheet, new Int32Rect(col * fw, row * fh, fw, fh));
            cell.Freeze();
            frames.Add(cell);
        }

        while (frames.Count > 1 && IsBlank(frames[^1])) frames.RemoveAt(frames.Count - 1);   // puste komórki na końcu
        return frames.ToArray();
    }

    /// <summary>Wysokość pustki nad postacią (ułamek klatki): napisy przy kotku mają leżeć nad samą głową, a nie nad pustym tłem.</summary>
    private static double ContentTop(BitmapSource[] frames)
    {
        try
        {
            double best = 1;
            foreach (var frame in frames)
            {
                var rgba = frame.Format == PixelFormats.Bgra32
                    ? frame
                    : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int w = rgba.PixelWidth, h = rgba.PixelHeight, stride = w * 4;
                int size = stride * h;
                var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    rgba.CopyPixels(buffer, stride, 0);
                    for (int y = 0; y < h; y++)
                    {
                        bool any = false;
                        int rowOffset = y * stride;
                        for (int x = 0; x < w && !any; x++)
                            any = buffer[rowOffset + x * 4 + 3] > 16;
                        if (any) { best = Math.Min(best, (double)y / h); break; }
                    }
                }
                finally
                {
                    System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            return best >= 1 ? 0.15 : Math.Clamp(best, 0, 0.9);
        }
        catch { return 0.15; }
    }

    /// <summary>Szerokość klatki, gdy plik nie dzieli się na kwadraty: liczymy grupy niepustych kolumn.</summary>
    private static int GuessFrameWidth(BitmapSource sheet, int fh)
    {
        var rgba = new FormatConvertedBitmap(sheet, PixelFormats.Bgra32, null, 0);
        int w = rgba.PixelWidth, h = rgba.PixelHeight, stride = w * 4;
        var buffer = new byte[stride * h];
        rgba.CopyPixels(buffer, stride, 0);

        int groups = 0;
        bool inside = false;
        for (int x = 0; x < w; x++)
        {
            bool filled = false;
            for (int y = 0; y < h && !filled; y++) filled = buffer[y * stride + x * 4 + 3] != 0;
            if (filled && !inside) groups++;
            inside = filled;
        }
        return groups >= 2 && w % groups == 0 ? w / groups : fh;
    }

    private static bool IsBlank(BitmapSource cell)
    {
        var rgba = new FormatConvertedBitmap(cell, PixelFormats.Bgra32, null, 0);
        int stride = rgba.PixelWidth * 4;
        var buffer = new byte[stride * rgba.PixelHeight];
        rgba.CopyPixels(buffer, stride, 0);
        for (int i = 3; i < buffer.Length; i += 4)
            if (buffer[i] != 0) return false;
        return true;
    }

    private static BitmapSource? LoadFrame(string file)
    {
        try
        {
            // szerokość sprawdzamy bez dekodowania całości; duże obrazy zmniejszamy już przy wczytywaniu
            int width;
            using (var stream = File.OpenRead(file))
                width = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].PixelWidth;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;            // plik zwolniony od razu
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > MaxDecodeWidth) bmp.DecodePixelWidth = MaxDecodeWidth;
            bmp.UriSource = new Uri(file);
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

    private static bool IsImage(string file)
        => Extensions.Contains(Path.GetExtension(file).ToLowerInvariant());

    // ---------- arkusz sprite'ów (opcjonalny) ----------

    /// <summary>Assets\cat_sprite.png: poziomy pasek klatek 96x96. Wiersz 0 = spoczynek + ogon, wiersz 1 = chód.</summary>
    private static void LoadSheet()
    {
        if (_sheetLoaded) return;
        _sheetLoaded = true;
        try
        {
            const int fw = 96, fh = 96;
            var sheet = new BitmapImage(new Uri("pack://application:,,,/Assets/cat_sprite.png", UriKind.Absolute));
            int cols = sheet.PixelWidth / fw;
            int rows = Math.Min(2, sheet.PixelHeight / fh);
            if (cols < 2 || rows < 1) return;

            Clip Row(int r, string name)
            {
                var frames = new BitmapSource[cols];
                for (int c = 0; c < cols; c++)
                {
                    var f = new CroppedBitmap(sheet, new Int32Rect(c * fw, r * fh, fw, fh));
                    f.Freeze();
                    frames[c] = f;
                }
                return new Clip { Name = name, Frames = frames, Fps = 10, Loops = 3, Pixelated = fh <= 128 };
            }

            _sheetTail = Row(0, "tail");
            _sheetRest = _sheetTail.Frames[0];
            if (rows > 1) _sheetWalk = Row(1, "walk");
        }
        catch { /* brak arkusza: kotek awaryjny */ }
    }

    private const string ReadmeText = @"ANIMACJE KOTKA
==============

Kazda animacja ma swoj folder. Wrzuc do niego JEDNO Z DWOCH:

  A) ARKUSZ SPRITE'OW: jeden plik PNG z wieloma klatkami obok siebie (np. Idle.png 384x64 = 6 klatek 64x64).
     Program sam rozpozna klatki, gdy plik jest poziomym paskiem kwadratowych klatek (szerokosc klatki = wysokosc pliku).
     Puste klatki na koncu sa pomijane. Wystarczy skopiowac plik do folderu, bez zadnych ustawien.
  B) OSOBNE KLATKI: wiele plikow PNG/JPG/BMP odtwarzanych w kolejnosci nazw (1.png, 2.png, ... 10.png).

Pusty folder = ta animacja nie jest uzywana. Zmiany w folderach dzialaja od razu, bez restartu programu.

  idle\       animacja w petli, gdy kotek stoi w miejscu
  walk\       animacja w petli podczas spaceru
  sleep\      animacja w petli, gdy kotek spi w lozeczku
  carried\    animacja w petli, gdy chwycisz kotka myszka i go przenosisz
  events\event1 ... event5
              animacje zdarzen: co jakis czas, gdy kotek stoi w miejscu, program losuje jedna z NIEPUSTYCH
              animacji i odtwarza ja raz (np. zabawa klebkiem welny)

USTAWIENIA animacji (opcjonalnie): plik animation.json w folderze animacji, np.
  { ""fps"": 12, ""loops"": 2, ""facing"": ""left"" }

  fps          klatek na sekunde (1-60, domyslnie 10)
  loops        ile razy odtworzyc animacje zdarzenia (domyslnie losowo 5-7 razy, zeby krotkie animacje trwaly dluzej)
  facing       ""left"", jesli postac na klatkach patrzy w LEWO (domyslnie w prawo); wplywa na odbicie podczas spaceru
  pixelated    true/false: ostre piksele (pixel art). Domyslnie wlaczone dla klatek do 128 px wysokosci
  frames       ile klatek uzyc (domyslnie wszystkie)

Dla arkuszy o innym ukladzie niz pojedynczy wiersz kwadratowych klatek:
  frameWidth, frameHeight    rozmiar jednej klatki w pikselach (np. 64 i 64)
  columns, rows              liczba kolumn / wierszy w arkuszu (zamiast rozmiaru klatki)
  row                        ktory wiersz arkusza odtwarzac (liczac od 0)
  file                       nazwa pliku, gdy w folderze jest kilka arkuszy
  sheet                      true/false: wymus albo wylacz tryb arkusza

Przyklad: jeden arkusz z 3 wierszami animacji po 8 klatek 64x64; w folderze walk\ wiersz 1:
  { ""frameWidth"": 64, ""frameHeight"": 64, ""row"": 1 }

Pamiec: animacje idle, walk, sleep i carried sa trzymane w pamieci (zdarzenia tylko na czas odtwarzania).
Zwykle klatki szersze niz 192 px sa zmniejszane przy wczytywaniu; arkusze sa wczytywane w pelnej rozdzielczosci.

Wlasna grafika lozeczka: wrzuc plik bed.png do folderu nadrzednego (%LOCALAPPDATA%\DesktopCat\).
";
}
