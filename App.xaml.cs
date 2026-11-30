using System.Drawing;
using System.Windows;
using System.Windows.Controls;

namespace DesktopCat;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsInstance;
    private bool _deleteAppDataOnExit;
    private TrayIcon? _tray;
    private int _consecutiveUiErrors;
    private DateTime _lastUiErrorUtc = DateTime.MinValue;
    private readonly List<string> _startupErrors = new();
    private readonly List<RegisteredWaitHandle> _waits = new();
    private readonly List<EventWaitHandle> _events = new();

    /// <summary>Polecenie z menu pulpitu, z którym uruchomiono kotka (gdy jeszcze nie działał).</summary>
    public static string? StartupCommand { get; set; }


    public static AppSettings Settings { get; private set; } = new();
    public static FenceManager? Fences { get; private set; }
    public static CatWindow Cat { get; private set; } = null!;
    public static BedWindow? Bed { get; private set; }
    public static bool IsUninstalling { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Tylko jedna instancja kotka naraz
        _mutex = new Mutex(true, @"Local\DesktopCat.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show(
                "Kotek już działa. Poszukaj ikony przy zegarze (strzałka ^ w zasobniku) albo kotka na pulpicie.\n\n" +
                "Jeśli go nie widać, zakończ DesktopCat.exe w Menedżerze zadań i uruchom ponownie.",
                "Kotek", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        _ownsInstance = true;

        // Ikony pulpitu MUSZĄ wrócić, cokolwiek się stanie z programem
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DesktopIcons.Restore();

        // Stabilność 7+ dni: żaden wyjątek w trakcie pracy nie może zabić procesu
        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error(a.Exception);
            var now = DateTime.UtcNow;
            _consecutiveUiErrors = (now - _lastUiErrorUtc).TotalSeconds < 2 ? _consecutiveUiErrors + 1 : 1;
            _lastUiErrorUtc = now;

            if (_consecutiveUiErrors <= 10)
            {
                a.Handled = true;
            }
            else
            {
                DesktopIcons.Restore();
                a.Handled = false;
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { DesktopIcons.Restore(); Log.Error(a.ExceptionObject as Exception); };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error(a.Exception); a.SetObserved(); };

        Step("polecenia z menu pulpitu", StartCommandListener);
        Settings = AppSettings.Load();
        Log.Info($"Start: wersja {typeof(App).Assembly.GetName().Version}, plik {Environment.ProcessPath}");
        Step("autostart", () => Autostart.Set(Settings.Autostart));
        Step("foldery animacji", AnimationLibrary.EnsureFolders);
        Step("biblioteka animacji", LibraryCatalog.SyncAtStartup);
        Step("menu pulpitu", () => ShellVerbs.Register(Settings.DesktopMenu));

        // Kotek najpierw: ma się pojawić nawet wtedy, gdy zawiedzie reszta
        try
        {
            Cat = new CatWindow();
            if (Settings.CatVisible) Cat.Show();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MessageBox.Show(
                $"Nie udało się utworzyć kotka:\n\n{ex.Message}\n\nSzczegóły: {Path.Combine(AppSettings.Dir, "log.txt")}",
                "Kotek – błąd", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        Step("łóżeczko", () =>
        {
            Bed = new BedWindow();
            if (Settings.BedVisible) Bed.Show();
        });
        Step("warstwa pulpitu (Win+D)", DesktopLayer.StartDesktopWatcher);
        Step("fence'e", () => { Fences = new FenceManager(); Fences.Start(); });
        Step("restart Eksploratora", () => DesktopIcons.WatchExplorerRestart(Cat));
        Step("ikona w zasobniku", CreateTray);

        // pierwsze uruchomienie: prośba o nadanie kotkowi imienia (raz)
        if (Settings.CatName is null && !Settings.CatNameAsked)
        {
            Settings.CatNameAsked = true;
            Settings.Save();
            Dispatcher.BeginInvoke(new Action(() => Guard("Imię kotka", () => Cat.AskForName(firstRun: true))),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        if (_startupErrors.Count > 0)
        {
            MessageBox.Show(
                "Kotek działa, ale część funkcji nie wystartowała:\n\n" + string.Join("\n", _startupErrors) +
                $"\n\nSzczegóły: {Path.Combine(AppSettings.Dir, "log.txt")}",
                "Kotek – ostrzeżenie", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (StartupCommand is not null)
            Dispatcher.BeginInvoke(new Action(() => RunCommand(StartupCommand)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        Dispatcher.BeginInvoke(Memory.Trim, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Drugi proces (wpis w menu pulpitu) sygnalizuje zdarzenie; reagujemy bez dedykowanego wątku.</summary>
    private void StartCommandListener()
    {
        foreach (var command in new[] { "--summon", "--newfence", "--fences" })
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Program.EventName(command));
            _events.Add(ev);
            var cmd = command;
            _waits.Add(ThreadPool.RegisterWaitForSingleObject(ev,
                (_, _) => Dispatcher.BeginInvoke(
                    new Action(() => RunCommand(cmd)),
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle),
                null, Timeout.Infinite, executeOnlyOnce: false));
        }
    }

    private static void RunCommand(string command) => Guard(command, () =>
    {
        // punkt, w którym kliknięto prawym na pulpicie (jeśli system go zgłosił), inaczej bieżący kursor
        var p = DesktopLayer.RecentMenuPoint(TimeSpan.FromSeconds(30)) ?? DesktopLayer.CursorPos();
        Log.Info($"Polecenie z menu pulpitu: {command} w punkcie {p.X},{p.Y}");

        if (command == "--summon") Cat?.SummonTo(p.X, p.Y);
        else if (command == "--newfence") Fences?.RequestNewFence(p);
        else if (command == "--fences") Fences?.OpenList();
    });

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_ownsInstance)
        {
            _mutex?.Dispose();
            base.OnExit(e);
            return;
        }

        // Ikony pulpitu wracają jako pierwsze; błąd w kolejnych krokach nie może tego pominąć
        try { DesktopIcons.Restore(); } catch (Exception ex) { Log.Error(ex); }
        try { Fences?.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        try { foreach (var w in _waits) w.Unregister(null); foreach (var ev in _events) ev.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        try { DesktopLayer.StopDesktopWatcher(); } catch (Exception ex) { Log.Error(ex); }
        try { _tray?.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        try { DesktopIcons.Restore(); } catch (Exception ex) { Log.Error(ex); }
        if (_deleteAppDataOnExit)
        {
            try { if (Directory.Exists(AppSettings.Dir)) Directory.Delete(AppSettings.Dir, recursive: true); }
            catch (Exception ex) { Log.Error(ex); }
        }
        try { _mutex?.ReleaseMutex(); } catch (Exception ex) { Log.Error(ex); }
        _ownsInstance = false;
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private void Step(string name, Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Log.Error(new Exception($"Błąd w kroku: {name}", ex));
            _startupErrors.Add($"• {name}: {ex.Message}");
        }
    }

    public static void ToggleCat()
    {
        if (Cat.IsVisible) Cat.Hide(); else Cat.Show();
        Settings.CatVisible = Cat.IsVisible;
        Settings.Save();
    }

    public static void ToggleBed() => SetBedVisible(!Settings.BedVisible);

    public static void SetBedVisible(bool visible)
    {
        Settings.BedVisible = visible;
        Settings.Save();
        if (Bed is null) return;
        if (visible) Bed.Show(); else Bed.Hide();
    }

    /// <summary>Włącza/wyłącza fence'e. Wyłączone = okna schowane, prawdziwe ikony pulpitu znów widoczne.</summary>
    public static void SetFencesEnabled(bool enabled)
    {
        Settings.FencesEnabled = enabled;
        Settings.Save();
        Fences?.SetEnabled(enabled);
    }

    /// <summary>Nieinwazyjne powiadomienie (balon przy zasobniku).</summary>
    public static void Notify(string title, string message)
        => (Current as App)?._tray?.ShowBalloon(title, message);

    public static void UninstallAndExit(Window owner)
    {
        var confirm = MessageBox.Show(owner,
            "Czy usunąć wpisy DesktopCat z autostartu i menu prawego przycisku na pulpicie oraz zamknąć program?\n\n" +
            "Ikony pulpitu zostaną przywrócone. Pliki na pulpicie pozostaną nietknięte.",
            "Wyczyść wpisy systemowe", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var clearData = MessageBox.Show(owner,
            $"Czy usunąć także folder z ustawieniami, układem fence'ów i logami?\n({AppSettings.Dir})",
            "Usunąć dane aplikacji?", MessageBoxButton.YesNo, MessageBoxImage.Question);

        IsUninstalling = true;
        (Current as App)!._deleteAppDataOnExit = clearData == MessageBoxResult.Yes;

        Autostart.Set(false);
        ShellVerbs.Register(false);
        DesktopIcons.Restore();
        Current.Shutdown();
    }

    /// <summary>Uruchamia akcję tak, żeby błąd był widoczny (okno + log), a nie połknięty po cichu.</summary>
    public static void Guard(string what, Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Log.Error(new Exception($"Błąd: {what}", ex));
            MessageBox.Show(
                $"Nie udało się wykonać: {what}\n\n{ex.Message}\n\nSzczegóły: {Path.Combine(AppSettings.Dir, "log.txt")}",
                "Kotek – błąd", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CreateTray()
    {
        _tray = new TrayIcon(LoadTrayIcon(), "Desktop Cat", BuildTrayItems, ToggleCat);
        _tray.PromoteSoon();
    }

    private IReadOnlyList<TrayIcon.Item> BuildTrayItems() => new TrayIcon.Item[]
    {
        new("Pokaż / ukryj kotka", ToggleCat),
        new("Przywołaj kotka", () => Cat.SummonToCenter()),
        new("Posprzątaj", () => Cat.CleanNow()),
        new("Wyślij kotka spać", () => Cat.GoSleepNow()),
        new("Pokaż / ukryj łóżeczko", ToggleBed, Checked: Settings.BedVisible),
        new("Imię kotka…", () => Cat.AskForName()),
        new("Personalizacja…", PersonalizationWindow.ShowOrActivate),
        new("Folder animacji", AnimationLibrary.OpenFolder),
        new("", Separator: true),
        new("Spis fence'ów…", () => Fences?.OpenList()),
        new("Nowy fence…", () =>
        {
            var wa = DesktopLayer.PrimaryWorkArea();
            Fences?.RequestNewFence(((wa.Left + wa.Right) / 2 - 160, (wa.Top + wa.Bottom) / 2 - 120));
        }),
        new("Fence'e włączone", () => SetFencesEnabled(!Settings.FencesEnabled), Checked: Settings.FencesEnabled),
        new("", Separator: true),
        new("Ustawienia…", SettingsWindow.ShowOrActivate),
        new("Informacje…", AboutWindow.ShowOrActivate),
        new("", Separator: true),
        new("Zamknij", () => Shutdown()),
    };

    private static Icon LoadTrayIcon()
    {
        try
        {
            var res = GetResourceStream(new Uri("pack://application:,,,/Assets/cat.ico"));
            return new Icon(res.Stream);
        }
        catch { /* brak pliku: rysujemy własną ikonę kotka */ }

        try { return CatIcon.Create(); }
        catch (Exception ex) { Log.Error(ex); return (Icon)SystemIcons.Application.Clone(); }
    }
}
