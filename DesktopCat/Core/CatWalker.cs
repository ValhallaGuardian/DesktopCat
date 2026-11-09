using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>
/// Planista zachowań kotka i spacery po wszystkich monitorach.
/// W bezruchu działa tylko jeden timer odpalany raz na 20–60 s (zero CPU).
/// Timer kroków (30 fps) chodzi wyłącznie podczas spaceru. Ruch liczony czasowo, w pikselach fizycznych.
/// Przy każdym "oczku" planista najpierw pyta, czy kotek ma zrobić coś szczególnego (drzemka, animacja zdarzenia),
/// a dopiero potem losuje spacer.
/// </summary>
public sealed class CatWalker
{
    private const int SampleStepPx = 24;       // gęstość próbkowania trasy

    private readonly Window _window;
    private readonly Func<bool> _canWalk;
    private readonly Action<bool> _onWalkStart;   // argument: czy kotek idzie w lewo
    private readonly Action<bool> _onWalkEnd;     // argument: czy doszedł do celu
    private readonly Func<bool>? _special;        // true = kotek zajął się czymś innym niż spacer
    private readonly DispatcherTimer _idle = new();
    private readonly DispatcherTimer _step = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _clock = new();
    private readonly Random _rng = new();

    private bool _enabled;
    private double _fx, _fy, _tx, _ty;          // środek kotka (bieżący i docelowy)
    private int _lastLeft, _lastTop;
    private Action<bool>? _finish;              // wywoływane po spacerze do wskazanego celu (np. do łóżeczka)

    public CatWalker(Window window, Func<bool> canWalk, Action<bool> onWalkStart, Action<bool> onWalkEnd, Func<bool>? special = null)
    {
        _window = window; _canWalk = canWalk; _onWalkStart = onWalkStart; _onWalkEnd = onWalkEnd; _special = special;
        _idle.Tick += (_, _) => OnIdleTick();
        _step.Tick += (_, _) => OnStep();
    }

    public bool Walking => _step.IsEnabled;

    /// <summary>Ostatnia pozycja środka ustawiona przez spacer (sprzed ewentualnej zmiany monitorów).</summary>
    public (int X, int Y) LastCenter => ((int)_fx, (int)_fy);

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; if (value) ScheduleNext(); else Interrupt(); }
    }

    /// <summary>Planuje kolejne "oczko" za 20–60 s. Bezpieczne do wielokrotnego wywołania.</summary>
    public void ScheduleNext()
    {
        if (_step.IsEnabled) return;     // w trakcie spaceru zaplanuje się samo po dojściu
        _idle.Stop();
        if (!_enabled) return;
        double average = Math.Clamp(App.Settings.ActionIntervalSeconds, 5, 600);
        _idle.Interval = TimeSpan.FromSeconds(average * (0.5 + _rng.NextDouble()));   // 0,5x .. 1,5x średniej z ustawień
        _idle.Start();
    }

    /// <summary>Zatrzymuje spacer i plan. Zwraca true, jeśli kotek właśnie szedł.</summary>
    public bool Interrupt()
    {
        _idle.Stop();
        bool wasWalking = _step.IsEnabled;
        if (wasWalking)
        {
            _step.Stop();
            _onWalkEnd(false);
            var cb = _finish;
            _finish = null;
            cb?.Invoke(false);
        }
        _finish = null;

        // Siatka bezpieczeństwa: gdyby ktoś zapomniał wywołać ScheduleNext, planista i tak wróci po 90 s
        if (_enabled)
        {
            _idle.Interval = TimeSpan.FromSeconds(90);
            _idle.Start();
        }
        return wasWalking;
    }

    /// <summary>
    /// Spacer do konkretnego punktu (środek kotka, piksele ekranu), np. do łóżeczka.
    /// Zwraca false, gdy nie da się tam dojść (trasa poza monitorami). Gdy kotek już tam jest, callback wywoła się od razu.
    /// </summary>
    public bool WalkTo(double tx, double ty, Action<bool> finished)
    {
        var h = new WindowInteropHelper(_window).Handle;
        if (h == IntPtr.Zero) return false;

        var r = DesktopLayer.GetRect(h);
        double cx = (r.Left + r.Right) / 2.0, cy = (r.Top + r.Bottom) / 2.0;

        if (Math.Abs(tx - cx) + Math.Abs(ty - cy) < 8) { finished(true); return true; }
        if (!DesktopLayer.PointOnAnyMonitor((int)tx, (int)ty) || !PathWalkable(cx, cy, tx, ty)) return false;

        _idle.Stop();
        _tx = tx; _ty = ty; _fx = cx; _fy = cy;
        _lastLeft = r.Left; _lastTop = r.Top;
        _finish = finished;
        _clock.Restart();
        _onWalkStart(tx < cx);
        _step.Start();
        return true;
    }

    private void OnIdleTick()
    {
        _idle.Stop();
        if (_enabled && _canWalk() && !DesktopLayer.IsFullscreenAppRunning())
        {
            if (_special?.Invoke() == true) return;      // drzemka albo animacja zdarzenia (sama zaplanuje następne oczko)
            if (TryBeginWalk()) return;
        }
        ScheduleNext();
    }

    private bool TryBeginWalk()
    {
        var h = new WindowInteropHelper(_window).Handle;
        if (h == IntPtr.Zero) return false;

        var r = DesktopLayer.GetRect(h);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        double cx = (r.Left + r.Right) / 2.0, cy = (r.Top + r.Bottom) / 2.0;

        var areas = DesktopLayer.WorkAreas();
        if (areas.Count == 0) return false;

        for (int attempt = 0; attempt < 8; attempt++)
        {
            // losowy monitor, losowy punkt w jego obszarze roboczym (kotek w całości nad paskiem zadań)
            var a = areas[_rng.Next(areas.Count)];
            double tx = a.Left + w / 2.0 + _rng.NextDouble() * Math.Max(0, a.Right - a.Left - w);
            double ty = a.Top + ht / 2.0 + _rng.NextDouble() * Math.Max(0, a.Bottom - a.Top - ht);

            if (Math.Abs(tx - cx) + Math.Abs(ty - cy) < 4 * w) continue;   // za blisko, szkoda spaceru
            if (!PathWalkable(cx, cy, tx, ty)) continue;                    // trasa przez "pustkę" między monitorami

            _tx = tx; _ty = ty; _fx = cx; _fy = cy;
            _lastLeft = r.Left; _lastTop = r.Top;
            _finish = null;
            _clock.Restart();
            _onWalkStart(tx < cx);
            _step.Start();
            return true;
        }
        return false;   // nie znaleziono przejezdnej trasy – spróbujemy za jakiś czas
    }

    /// <summary>Trasa musi w całości prowadzić po monitorach (środek kotka zawsze na jakimś ekranie).</summary>
    private static bool PathWalkable(double x0, double y0, double x1, double y1)
    {
        double dist = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int n = Math.Max(1, (int)Math.Ceiling(dist / SampleStepPx));
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n;
            if (!DesktopLayer.PointOnAnyMonitor((int)(x0 + (x1 - x0) * t), (int)(y0 + (y1 - y0) * t))) return false;
        }
        return true;
    }

    private void OnStep()
    {
        var h = new WindowInteropHelper(_window).Handle;
        if (h == IntPtr.Zero) { Interrupt(); return; }

        var r = DesktopLayer.GetRect(h);
        double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.1);   // po uśpieniu nie "teleportuj"
        _clock.Restart();

        // Okno zmieniło miejsce/rozmiar bez naszej wiedzy (np. zmiana DPI na granicy monitorów) – synchronizacja
        if (Math.Abs(r.Left - _lastLeft) > 2 || Math.Abs(r.Top - _lastTop) > 2)
        {
            _fx = (r.Left + r.Right) / 2.0;
            _fy = (r.Top + r.Bottom) / 2.0;
        }

        double scale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        double stepPx = Math.Clamp(App.Settings.WalkSpeed, 10, 400) * scale * dt;
        double dx = _tx - _fx, dy = _ty - _fy;
        double dist = Math.Sqrt(dx * dx + dy * dy);

        bool arrived = dist <= stepPx;
        if (arrived) { _fx = _tx; _fy = _ty; }
        else { _fx += dx / dist * stepPx; _fy += dy / dist * stepPx; }

        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        _lastLeft = (int)Math.Round(_fx - w / 2.0);
        _lastTop = (int)Math.Round(_fy - ht / 2.0);
        DesktopLayer.MoveTo(h, _lastLeft, _lastTop);

        if (arrived)
        {
            _step.Stop();
            _onWalkEnd(true);
            var cb = _finish;
            _finish = null;
            cb?.Invoke(true);          // np. kotek kładzie się spać w łóżeczku
            ScheduleNext();
        }
    }
}
