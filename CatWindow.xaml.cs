using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>
/// Kotek. Stany: stoi (animacja idle), spaceruje, śpi w łóżeczku, jest niesiony (przeciąganie), animacja zdarzenia.
/// Animacje pochodzą z folderów (AnimationLibrary); gdy folder jest pusty, kotek używa ruchu awaryjnego albo nic nie robi.
/// </summary>
public partial class CatWindow : Window
{
    private readonly FramePlayer _player;
    private readonly CatWalker _walker;
    private readonly DispatcherTimer _raiseTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly Random _rng = new();
    private static SoundPlayer? _meow;
    private static bool _meowMissing;

    private bool _busy, _placed, _carried, _sleeping, _behaviorActive;
    private int _activity;                                  // numer bieżącej aktywności; zmiana unieważnia czekające kontynuacje
    private DateTime _quietUntil = DateTime.MinValue;       // do tego czasu kotek nie rusza się sam (menu)
    private DateTime _nextSleepAt;
    private (int X, int Y)? _anchor;                        // środek kotka w ostatniej znanej pozycji (piksele wirtualnego pulpitu)

    public bool Paused { get; private set; }

    private IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    public CatWindow()
    {
        InitializeComponent();

        // Kotek leży na dole kolejności okien (pod aplikacjami i pełnym ekranem), nad łóżeczkiem i fence'ami;
        // po Win+D wychodzi nad pulpit
        DesktopLayer.PinToBottom(this, noActivate: true, tier: 2);
        DesktopLayer.WatchDisplayChanges(this, EnsureOnScreen);

        ApplySize(App.Settings.CatSize);
        _player = new FramePlayer(ShowFrame);
        _nextSleepAt = DateTime.UtcNow + SleepDelay(0.5);
        ShowRest();

        _walker = new CatWalker(this,
            () => IsVisible && !Paused && !_busy && !_carried && !_behaviorActive && DateTime.UtcNow > _quietUntil,
            OnWalkStart, OnWalkEnd, TrySpecialBehavior)
        {
            Enabled = App.Settings.Walk
        };

        // Przywołanie kotka do kursora: Ctrl+Alt+K (działa także, gdy kotek jest ukryty pod oknami)
        _raiseTimer.Tick += (_, _) => { _raiseTimer.Stop(); DesktopLayer.Raise(this, false); };
        DesktopLayer.AddHotkey(this, DesktopLayer.ModControl | DesktopLayer.ModAlt, 0x4B /* K */, () =>
        {
            var p = DesktopLayer.CursorPos();
            SummonTo(p.X, p.Y);
        });

        // Po zamknięciu menu kotek znów jest nie-aktywowalny i wraca do swoich zajęć
        Surface.ContextMenu.Closed += (_, _) =>
        {
            DesktopLayer.SetNoActivate(this, true);
            _quietUntil = DateTime.MinValue;
            _walker.ScheduleNext();
        };

        InitOverlays();

        Loaded += (_, _) => { RestorePosition(); Settle(); };
        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) { EnsureOnScreen(); Settle(); }          // także planuje kolejny spacer
            else { StopActivity(); HideOverlays(); }
        };
    }

    public void SetWalking(bool enabled) => _walker.Enabled = enabled;

    /// <summary>Odświeża wygląd po zmianie ustawień animacji (np. wyłączenie animacji z folderów).</summary>
    public void RefreshAnimations() => Settle();

    // ---------- wygląd: klatki, spoczynek ----------

    private void ShowFrame(Clip clip, BitmapSource frame)
    {
        RenderOptions.SetBitmapScalingMode(CatImage, clip.Pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        _topFraction = clip.TopFraction;
        CatImage.Source = frame;
        CatImage.Visibility = Visibility.Visible;
        CatEmoji.Visibility = Visibility.Collapsed;
    }

    /// <summary>Klatka spoczynku: z arkusza Assets, a gdy go nie ma pierwsza klatka animacji idle; w ostateczności kotek awaryjny (emoji).</summary>
    private void ShowRest()
    {
        var idle = AnimationLibrary.Resolve("idle");
        var rest = AnimationLibrary.Rest ?? idle?.Frames[0];
        _topFraction = idle?.TopFraction ?? 0.2;
        if (rest is not null)
        {
            bool pixelated = AnimationLibrary.Rest is not null || idle?.Pixelated == true;
            RenderOptions.SetBitmapScalingMode(CatImage, pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            CatImage.Source = rest;
            CatImage.Visibility = Visibility.Visible;
            CatEmoji.Visibility = Visibility.Collapsed;
        }
        else
        {
            CatImage.Source = null;
            CatImage.Visibility = Visibility.Collapsed;
            CatEmoji.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Rozmiar kotka na ekranie (ustawienie). Pixel art 64x64 wygląda najostrzej w wielokrotnościach 64 (np. 128).</summary>
    public void ApplySize(int size)
    {
        size = Math.Clamp(size, 64, 320);
        CatRoot.Width = size;
        CatRoot.Height = size;
        CatEmoji.FontSize = size * 0.66;
        Width = size + 24;                                   // zapas wokół kotka = większy obszar do klikania
        Height = size + 24;
    }

    /// <summary>Kotek nie robi nic szczególnego: pokazujemy animację idle (jeśli jest) albo spoczynek.</summary>
    private void Settle()
    {
        if (_carried || _sleeping || _behaviorActive || _walker.Walking) return;

        StopWaddle();
        if (!IsVisible) { _player.Stop(); return; }

        if (AnimationLibrary.Resolve("idle") is { } idle) _ = _player.Play(idle, loop: true);
        else { _player.Stop(); ShowRest(); }
    }

    /// <summary>
    /// Przerywa spacer, sen i animacje zdarzeń (np. po kliknięciu kotka). Zwraca true, jeśli kotek szedł.
    /// Planowanie następnych zajęć należy do wywołującego (ScheduleNext).
    /// </summary>
    private bool StopActivity()
    {
        _activity++;                                  // unieważnia: koniec snu, koniec zdarzenia, dojście do łóżeczka
        bool wasWalking = _walker.Interrupt();
        _behaviorActive = false;
        if (_sleeping) { _sleeping = false; StopSleepFallback(); }
        _player.Stop();
        if (wasWalking) SavePosition();
        Settle();
        return wasWalking;
    }

    // ---------- zachowania: zdarzenia i sen ----------

    /// <summary>Wywoływane przez planistę zamiast spaceru: drzemka albo losowa animacja zdarzenia.</summary>
    private bool TrySpecialBehavior()
    {
        if (App.Settings.SleepEnabled && DateTime.UtcNow >= _nextSleepAt)
        {
            StartSleepRoutine();
            return true;
        }
        return _rng.NextDouble() * 100 < Math.Clamp(App.Settings.EventChancePercent, 0, 100) && TryStartEvent();
    }

    private bool TryStartEvent()
    {
        var available = AnimationLibrary.EventNames.Where(AnimationLibrary.HasFrames).ToList();
        if (available.Count == 0) return false;                       // puste foldery zdarzeń nie są używane

        var clip = AnimationLibrary.LoadEvent(available[_rng.Next(available.Count)]);
        if (clip is null) return false;

        int id = ++_activity;
        _behaviorActive = true;
        _ = RunEventAsync(clip, id);
        return true;
    }

    private async Task RunEventAsync(Clip clip, int id)
    {
        try { await _player.Play(clip, loop: false, loops: clip.Loops ?? _rng.Next(5, 8)); }   // krótkie zdarzenia powtarzamy 5-7 razy
        catch (Exception ex) { Log.Error(ex); }
        EndBehavior(id);
    }

    private void EndBehavior(int id)
    {
        if (id != _activity) return;                                  // przerwane przez użytkownika
        _behaviorActive = false;
        _sleeping = false;
        StopSleepFallback();
        _player.Stop();
        Settle();
        SavePosition();
        _walker.ScheduleNext();
    }

    /// <summary>Odstęp do następnej drzemki: średnia z ustawień (minuty) z losowym rozrzutem 0,65x..1,35x.</summary>
    private TimeSpan SleepDelay(double factor)
        => TimeSpan.FromMinutes(Math.Clamp(App.Settings.SleepEveryMinutes, 1, 180) * (0.65 + _rng.NextDouble() * 0.7) * factor);

    /// <summary>Po zmianie ustawień (suwaki w Personalizacji) planujemy zachowania od nowa.</summary>
    public void RescheduleBehaviors()
    {
        _nextSleepAt = DateTime.UtcNow + SleepDelay(1.0);
        _walker.ScheduleNext();
    }

    /// <summary>Ręczne "Idź spać" (menu kotka, menu łóżeczka).</summary>
    public void GoSleepNow()
    {
        if (!IsVisible || Paused || _busy) return;
        StopActivity();
        StartSleepRoutine();
    }

    private void StartSleepRoutine()
    {
        int id = ++_activity;
        _behaviorActive = true;
        _nextSleepAt = DateTime.UtcNow + SleepDelay(1.0);               // następna drzemka

        if (App.Bed is { IsVisible: true } bed)
        {
            var (bx, by) = bed.CatSpotPx;
            bool started = _walker.WalkTo(bx, by, completed =>
            {
                if (id != _activity) return;
                if (completed) BeginSleep(id); else EndBehavior(id);
            });
            if (started) return;                                      // idzie do łóżeczka
        }
        BeginSleep(id);                                               // brak łóżeczka albo nie da się dojść: śpi w miejscu
    }

    private void BeginSleep(int id)
    {
        _sleeping = true;
        if (AnimationLibrary.Resolve("sleep") is { } clip) _ = _player.Play(clip, loop: true, speed: Math.Clamp(App.Settings.SleepAnimSpeedPercent, 10, 100) / 100.0);   // sen jest wolniejszy
        else { _player.Stop(); ShowRest(); StartSleepFallback(); }

        _ = WakeAfterAsync(id, TimeSpan.FromSeconds(Math.Max(5, App.Settings.SleepSeconds * (0.5 + _rng.NextDouble()))));
    }

    private async Task WakeAfterAsync(int id, TimeSpan delay)
    {
        await Task.Delay(delay);                                      // jeden zwykły timer na czas drzemki
        EndBehavior(id);
    }

    private void StartSleepFallback()
    {
        Zzz.Visibility = Visibility.Visible;
        Zzz.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(1.2))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        ZzzShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -12, TimeSpan.FromSeconds(2.4))
        { RepeatBehavior = RepeatBehavior.Forever });
        Breathe.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.93, TimeSpan.FromSeconds(1.6))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
    }

    private void StopSleepFallback()
    {
        Zzz.BeginAnimation(OpacityProperty, null);
        ZzzShift.BeginAnimation(TranslateTransform.YProperty, null);
        Breathe.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Zzz.Visibility = Visibility.Collapsed;
        Breathe.ScaleY = 1;
    }

    // ---------- przywołanie, reakcje ----------

    /// <summary>Teleportuje kotka na podany punkt ekranu (piksele) i na kilka sekund wynosi go nad okna.</summary>
    public void SummonTo(int px, int py)
    {
        _placed = true;
        if (!IsVisible)
        {
            Show();
            App.Settings.CatVisible = true;
            App.Settings.Save();
        }

        StopActivity();
        var h = Hwnd;
        var r = DesktopLayer.GetRect(h);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        var wa = DesktopLayer.WorkAreaAt(px, py);
        int x = Math.Clamp(px - w / 2, wa.Left, Math.Max(wa.Left, wa.Right - w));
        int y = Math.Clamp(py - ht / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - ht));
        DesktopLayer.MoveTo(h, x, y);
        SavePosition();

        DesktopLayer.Raise(this, true);                              // widoczny nawet pod oknami...
        _raiseTimer.Stop();
        _raiseTimer.Start();                                         // ...ale tylko przez 6 s

        if (!_busy)
        {
            PlayMeow();
            _ = ReactAsync();
        }
        _walker.ScheduleNext();
    }

    public void SummonToCenter()
    {
        var wa = DesktopLayer.PrimaryWorkArea();
        SummonTo((wa.Left + wa.Right) / 2, (wa.Top + wa.Bottom) / 2);
    }

    /// <summary>Kotek zauważył nowe ikony na pulpicie (trafiły do Kociej kuwety). Cicha reakcja: ruch ogonem.</summary>
    public void ReactToNewIcons(int count)
    {
        if (!IsVisible || Paused || _busy || _walker.Walking || _sleeping || _behaviorActive || _carried) return;
        _ = ReactAsync();
    }

    private async Task ReactAsync()
    {
        int id = _activity;
        await PlayTailWagAsync();
        if (id == _activity) Settle();
    }

    // ---------- pozycja, wiele monitorów ----------

    private void RestorePosition()
    {
        if (_placed) { UpdateAnchor(); return; }                     // użytkownik już go przywołał / przesunął

        if (App.Settings.CatX is int x && App.Settings.CatY is int y) DesktopLayer.MoveTo(Hwnd, x, y);
        else MoveToDefault();

        UpdateAnchor();
        EnsureOnScreen();
    }

    /// <summary>
    /// Kotek wraca na główny monitor, gdy monitor, na którym stał, zniknął.
    /// Sprawdzamy ostatnią znaną pozycję (sprzed zmiany), bo system sam potrafi przesunąć okno na inny ekran.
    /// </summary>
    private void EnsureOnScreen()
    {
        var h = Hwnd;
        if (h == IntPtr.Zero) return;

        if (_walker.Walking) _anchor = _walker.LastCenter;           // pozycja sprzed zmiany konfiguracji

        bool anchorOk = _anchor is not { } a || DesktopLayer.PointOnAnyMonitor(a.X, a.Y);
        bool ok = anchorOk && DesktopLayer.CenterOnAnyMonitor(h);

        bool wasWalking = StopActivity();
        if (!ok) { MoveToDefault(); SavePosition(); }
        else if (wasWalking) SavePosition();

        _walker.ScheduleNext();
    }

    private void MoveToDefault()
    {
        var h = Hwnd;
        var wa = DesktopLayer.PrimaryWorkArea();
        var r = DesktopLayer.GetRect(h);
        int margin = (int)(24 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        DesktopLayer.MoveTo(h, wa.Right - (r.Right - r.Left) - margin, wa.Bottom - (r.Bottom - r.Top) - margin);
        UpdateAnchor();
    }

    private void UpdateAnchor()
    {
        var r = DesktopLayer.GetRect(Hwnd);
        _anchor = ((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    private void SavePosition()
    {
        var r = DesktopLayer.GetRect(Hwnd);
        App.Settings.CatX = r.Left;
        App.Settings.CatY = r.Top;
        App.Settings.Save();
        UpdateAnchor();
    }

    // ---------- mysz: przenoszenie ----------

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        _placed = true;
        HideTag();
        if (e.ClickCount == 2)
        {
            StopActivity();
            CleanNow();
            _walker.ScheduleNext();
            return;
        }

        // Kotek jest niesiony: osobna animacja "carried" (folder) albo kołysanie awaryjne
        _carried = true;
        StopActivity();
        BeginCarried();
        try { DragMove(); }                                          // przeciąganie systemowe: działa też między monitorami
        catch (InvalidOperationException) { }
        finally
        {
            _carried = false;
            EndCarried();
        }
        SavePosition();
        _walker.ScheduleNext();
    }

    private void BeginCarried()
    {
        if (AnimationLibrary.Resolve("carried") is { } clip) { _ = _player.Play(clip, loop: true); return; }

        // awaryjnie: kotek zwisa trzymany za kark i kołysze się jak wahadło
        _player.Stop();
        ShowRest();
        CatRoot.RenderTransformOrigin = new Point(0.5, 0.05);
        Tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-14, 14, TimeSpan.FromMilliseconds(450))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
    }

    private void EndCarried()
    {
        Tilt.BeginAnimation(RotateTransform.AngleProperty, null);
        Tilt.Angle = 0;
        CatRoot.RenderTransformOrigin = new Point(0.5, 0.9);
        _player.Stop();
        Settle();
    }

    // ---------- spacer ----------

    private void OnWalkStart(bool facingLeft)
    {
        // odbicie lustrzane, gdy kierunek marszu jest inny niż kierunek, w który patrzy postać na klatkach
        var walk = AnimationLibrary.Resolve("walk");
        bool nativeLeft = (walk ?? AnimationLibrary.Resolve("idle"))?.FacesLeft ?? false;
        Flip.ScaleX = facingLeft != nativeLeft ? -1 : 1;

        if (walk is not null) _ = _player.Play(walk, loop: true);
        else { _player.Stop(); ShowRest(); StartWaddle(); }          // bez klatek chodu: kołysanie
    }

    private void OnWalkEnd(bool completed)
    {
        StopWaddle();
        _player.Stop();
        Settle();
        if (completed) SavePosition();
    }

    private void StartWaddle()
    {
        var anim = new DoubleAnimation(-7, 7, TimeSpan.FromMilliseconds(180))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Tilt.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private void StopWaddle()
    {
        if (_carried) return;                                        // wahadło noszenia używa tej samej transformacji
        Tilt.BeginAnimation(RotateTransform.AngleProperty, null);
        Tilt.Angle = 0;
    }

    // ---------- menu kontekstowe ----------

    /// <summary>
    /// Menu otwieramy jawnie: okno kotka jest nie-aktywowalne (kliknięcie nie wyciąga go nad inne okna),
    /// a menu WPF potrzebuje aktywnego okna-właściciela. Na czas menu okno staje się aktywowalne.
    /// </summary>
    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        _quietUntil = DateTime.UtcNow.AddMinutes(2);                 // przy otwartym menu kotek stoi
        HideTag();
        try
        {
            StopActivity();
            if (UndoItem is not null)
                UndoItem.Visibility = LegacyUndo.Exists ? Visibility.Visible : Visibility.Collapsed;

            DesktopLayer.SetNoActivate(this, false);
            DesktopLayer.ActivateWindow(this);

            var menu = Surface.ContextMenu;
            menu.PlacementTarget = Surface;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
            e.Handled = true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            DesktopLayer.SetNoActivate(this, true);
            _quietUntil = DateTime.MinValue;
            _walker.ScheduleNext();
        }
    }

    public void CleanNow() => OnClean(null, null);

    /// <summary>
    /// Sprzątanie = ponowne przeszukanie pulpitu: każda ikona, która nie leży w żadnym fence'u,
    /// trafia do "Kociej kuwety". Nic nie jest przenoszone ani usuwane na dysku.
    /// </summary>
    private async void OnClean(object? sender, RoutedEventArgs? e)
    {
        if (_busy || Paused) return;
        _busy = true;
        StopActivity();
        try
        {
            PlayMeow();
            var animation = PlayTailWagAsync();                       // reakcja natychmiast (<500 ms)
            int added = App.Fences is { } fences ? await fences.ReconcileAsync(announce: false) : 0;
            await animation;

            App.Notify("Posprzątane! 🐾",
                added == 0 ? "Wszystko leży już na swoim miejscu." : $"Do Kociej kuwety trafiło nowych ikon: {added}.");
        }
        catch (Exception ex) { Log.Error(ex); }
        finally
        {
            _busy = false;
            Settle();
            _walker.ScheduleNext();
            Memory.Trim();
        }
    }

    private void OnSleepNow(object sender, RoutedEventArgs e) => App.Guard("Idź spać", GoSleepNow);

    private void OnPause(object sender, RoutedEventArgs e)
    {
        // Pauza usypia kotka (spacery, drzemki, reakcje, sprzątanie na żądanie). Fence'e działają dalej,
        // bo inaczej nowe ikony znikałyby w ukrytym pulpicie.
        Paused = !Paused;
        PauseItem.Header = Paused ? "▶ Wznów" : "⏸ Pauza";
        CatRoot.Opacity = Paused ? 0.5 : 1.0;

        if (Paused) StopActivity();
        else _walker.ScheduleNext();
    }

    private void OnFenceList(object sender, RoutedEventArgs e) => App.Guard("Spis fence'ów", () => App.Fences?.OpenList());

    private void OnNewFence(object sender, RoutedEventArgs e)
    {
        var r = DesktopLayer.GetRect(Hwnd);
        App.Guard("Nowy fence", () => App.Fences?.RequestNewFence((r.Left, r.Top)));
    }

    private void OnToggleBed(object sender, RoutedEventArgs e) => App.Guard("Łóżeczko", App.ToggleBed);
    private void OnOpenAnimations(object sender, RoutedEventArgs e) => AnimationLibrary.OpenFolder();

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        int n = LegacyUndo.Run();
        App.Notify("Cofnięto", n == 0 ? "Nie ma czego cofać." : $"Przywrócono plików: {n}.");
    }

    private void OnSettings(object sender, RoutedEventArgs e) => SettingsWindow.ShowOrActivate();
    private void OnPersonalization(object sender, RoutedEventArgs e) => App.Guard("Personalizacja", PersonalizationWindow.ShowOrActivate);
    private void OnHide(object sender, RoutedEventArgs e) => App.ToggleCat();
    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // ---------- animacja ogona i dźwięk ----------

    private async Task PlayTailWagAsync()
    {
        if (AnimationLibrary.Resolve("tail") is { } tail)
        {
            await _player.Play(tail, loop: false, loops: 3);
            return;
        }

        // Fallback bez grafiki: kotek "merda" pochyleniem
        var tcs = new TaskCompletionSource();
        var anim = new DoubleAnimation(-12, 12, TimeSpan.FromMilliseconds(140))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(3)
        };
        anim.Completed += (_, _) =>
        {
            Tilt.BeginAnimation(RotateTransform.AngleProperty, null);
            Tilt.Angle = 0;
            tcs.TrySetResult();
        };
        Tilt.BeginAnimation(RotateTransform.AngleProperty, anim);
        await tcs.Task;
    }

    private static void PlayMeow()
    {
        if (!App.Settings.Sound) return;
        if (_meowMissing) { SystemSounds.Asterisk.Play(); return; }
        try
        {
            _meow ??= new SoundPlayer(Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/meow.wav")).Stream);
            _meow.Play(); // asynchroniczne, nie blokuje UI
        }
        catch
        {
            _meowMissing = true;
            SystemSounds.Asterisk.Play();   // brak pliku -> dźwięk systemowy
        }
    }
}
