namespace SlideShow.Core;

/// <summary>Stopwatch for a single slide that can be paused.</summary>
public sealed class SlideClock(TimeProvider time)
{
    long _started;
    TimeSpan _accumulated;
    bool _running;

    public TimeSpan Elapsed => _accumulated + (_running ? time.GetElapsedTime(_started) : TimeSpan.Zero);

    public void Restart()
    {
        _accumulated = TimeSpan.Zero;
        _started = time.GetTimestamp();
        _running = true;
    }

    public void Pause()
    {
        _accumulated = Elapsed;
        _running = false;
    }

    public void Resume()
    {
        if (_running) return;
        _started = time.GetTimestamp();
        _running = true;
    }
}
