using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>
/// Odtwarza klip (klatki) przez zdarzenie "show". Timer działa tylko podczas odtwarzania,
/// więc w bezruchu (statyczna klatka) nie zużywa CPU.
/// </summary>
public sealed class FramePlayer
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private readonly Action<Clip, BitmapSource> _show;
    private Clip? _clip;
    private TaskCompletionSource? _tcs;
    private int _index, _loopsLeft;
    private bool _loop;

    public FramePlayer(Action<Clip, BitmapSource> show)
    {
        _show = show;
        _timer.Tick += OnTick;
    }

    public bool IsPlaying => _clip is not null;
    public string? CurrentName => _clip?.Name;
    public Clip? Current => _clip;

    /// <summary>loop = w kółko do Stop(); inaczej "loops" razy. Zadanie kończy się po zakończeniu lub po Stop().</summary>
    public Task Play(Clip clip, bool loop, int loops = 1, double speed = 1.0)
    {
        Stop();
        if (clip.Frames.Length == 0) return Task.CompletedTask;

        _clip = clip;
        _index = 0;
        _loop = loop;
        _loopsLeft = Math.Max(1, loops);
        _tcs = new TaskCompletionSource();
        _show(clip, clip.Frames[0]);

        if (clip.Frames.Length == 1)
        {
            if (loop) return _tcs.Task;                                      // jedna klatka w pętli: nic nie ma się ruszać
            _timer.Interval = TimeSpan.FromMilliseconds(1500);               // pojedyncza klatka jako zdarzenie: pokaż na chwilę
        }
        else
        {
            _timer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Max(0.5, clip.Fps * Math.Clamp(speed, 0.1, 4.0)));   // speed < 1 = wolniej
        }
        _timer.Start();
        return _tcs.Task;
    }

    public void Stop()
    {
        _timer.Stop();
        _clip = null;
        var t = _tcs;
        _tcs = null;
        t?.TrySetResult();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_clip is null) { _timer.Stop(); return; }

        _index++;
        if (_index >= _clip.Frames.Length)
        {
            if (_loop) _index = 0;
            else
            {
                _loopsLeft--;
                if (_loopsLeft <= 0)
                {
                    Stop();                                                  // koniec animacji jednorazowej
                    return;
                }
                _index = 0;
            }
        }
        _show(_clip, _clip.Frames[_index]);
    }
}
