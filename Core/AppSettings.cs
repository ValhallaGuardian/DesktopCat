using System.Text.Json;

namespace DesktopCat;

public sealed class AppSettings
{
    // Piksele fizyczne we współrzędnych wirtualnego pulpitu (wszystkie monitory)
    public int? CatX { get; set; }
    public int? CatY { get; set; }
    public bool Autostart { get; set; } = true;     // domyślnie włączony: zero konfiguracji
    public bool Sound { get; set; } = true;
    public bool Walk { get; set; } = true;
    public bool NativeItemMenu { get; set; } = true;   // menu ikon w fence'ach jak w Eksploratorze (systemowe)
    public bool DesktopMenu { get; set; } = true;
    public int FenceTransparency { get; set; } = 12;    // 0 = nieprzezroczyste, max 85 (procent)
    public bool BedVisible { get; set; } = true;        // łóżeczko dla kota
    public int? BedX { get; set; }
    public int? BedY { get; set; }
    public bool SleepEnabled { get; set; } = true;      // kotek chodzi spać
    public int ActionIntervalSeconds { get; set; } = 40;   // średni odstęp między aktywnościami kotka (spacer / zdarzenie / drzemka)
    public int WalkSpeed { get; set; } = 70;               // prędkość chodu (DIP na sekundę)
    public int EventChancePercent { get; set; } = 35;      // szansa na animację zdarzenia zamiast spaceru
    public int SleepEveryMinutes { get; set; } = 18;       // średnio co ile minut kotek idzie spać
    public int SleepSeconds { get; set; } = 80;            // średnia długość snu
    public int BedCatOffset { get; set; }                  // przesunięcie kotka na łóżeczku (DIP, dodatnie = niżej)
    public string? BedChoice { get; set; }                 // nazwa wybranego łóżeczka z biblioteki
    public Dictionary<string, string> AnimationChoices { get; set; } = new();   // miejsce animacji -> wybrany plik z biblioteki
    public bool LibraryDefaultsApplied { get; set; }       // (nieużywane od wersji z wyborem per miejsce; zostawione dla zgodności plików)
    public List<string> ClearedSlots { get; set; } = new(); // miejsca, które użytkownik świadomie wyczyścił (nie ustawiamy im domyślnej animacji)
    public bool BedCleared { get; set; }                   // użytkownik wybrał domyślne, rysowane łóżeczko
    public string? CatName { get; set; }                   // imię kotka (etykieta po najechaniu kursorem)
    public bool CatNameAsked { get; set; }                 // o imię pytamy raz przy pierwszym uruchomieniu
    public int BubbleEverySeconds { get; set; } = 45;      // średni odstęp między dymkami "meoow" (0 = wyłączone)
    public int SleepAnimSpeedPercent { get; set; } = 50;   // tempo animacji snu (50 = o połowę wolniej)
    public int BedScalePercent { get; set; } = 100;        // rozmiar samego łóżeczka względem skali kotka
    public int BedCatOffsetX { get; set; }                 // przesunięcie kotka na łóżeczku w poziomie (DIP, dodatnie = w prawo)       // domyślne wybory z biblioteki ustawione raz przy pierwszym uruchomieniu
    public int CatSize { get; set; } = 128;             // rozmiar kotka na ekranie (DIP); pixel art 64x64 wygląda najlepiej w 128
    public bool FolderAnimations { get; set; } = true;  // animacje z folderów Animations\
    public bool TrayPromoted { get; set; }              // ikona została już raz przypięta do paska (Win11)   // wpisy w menu prawego przycisku na pulpicie
    public bool FencesEnabled { get; set; } = true;   // fence'e włączone = ikony pulpitu ukryte          // spacerki po monitorach
    public bool CatVisible { get; set; } = true;

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopCat");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}
