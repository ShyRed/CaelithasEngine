namespace CaelithasEngine.Core.Hosting;

// The game's clock (GameContext.Time): the app's TimeProvider passed through, or, while the client sets a fixed Frame
// step, a clock that moves exactly that step at the start of each Frame and reads nothing real. Leaving the step sets
// an offset so the clock goes on from where the steps left it, never jumping or running back. Written on the Frame
// thread only; any thread reads it. Timers and wall-clock dates come from the app's provider unchanged.
internal sealed class FrameClock(TimeProvider inner) : TimeProvider
{
    private long _offset;
    private long _now;
    private long _step;
    private long _frameStart;
    private volatile bool _stepping;

    // The app's time source, which a fixed step never stops: what a watchdog such as --timeout reads.
    public TimeProvider Inner => inner;

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

    // The fixed step; zero while the clock is real.
    public TimeSpan Step { get; private set; }

    public override long GetTimestamp() => _stepping ? Volatile.Read(ref _now) : inner.GetTimestamp() - Volatile.Read(ref _offset);

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        inner.CreateTimer(callback, state, dueTime, period);

    // Starts, changes or (with zero) ends the fixed step. On the Frame thread or between Frames.
    public void SetStep(TimeSpan step)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(step, TimeSpan.Zero);
        if (step == Step)
        {
            return;
        }

        if (step == TimeSpan.Zero)
        {
            // The offset first: a reader that sees the real clock must see the new offset.
            Volatile.Write(ref _offset, inner.GetTimestamp() - _now);
            _stepping = false;
        }
        else if (!_stepping)
        {
            // From the current Frame's own time, so the first stepped Frame is exactly one step later and no reader on
            // another thread sees the clock go back from a later real reading.
            Volatile.Write(ref _now, _frameStart);
            _stepping = true;
        }

        _step = (long)Math.Round(step.Ticks * (double)inner.TimestampFrequency / TimeSpan.TicksPerSecond);
        Step = step;
    }

    // At the start of each Frame, before the Frame reads the time.
    public void BeginFrame()
    {
        if (_stepping)
        {
            Volatile.Write(ref _now, _now + _step);
        }

        _frameStart = GetTimestamp();
    }

    // The game's clock as the current Frame started: what the Frame reads as its time.
    public long FrameStart => _frameStart;
}
