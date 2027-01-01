using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Time;

/// <summary>Paces fixed-rate Ticks against a <see cref="TimeProvider"/>, with capped catch-up after a hitch.</summary>
/// <remarks>
/// Elapsed time accumulates as exact integers (timestamp units × Ticks per second), so no rate drifts over a long
/// session. After a hitch at most <see cref="MaxCatchUp"/> Ticks run at once and the rest are dropped, so a slow
/// Tick never becomes a spiral. A pause longer than an hour counts as one hour. Owned by one thread; allocates nothing.
/// </remarks>
[HotPath]
public sealed class TickClock
{
    private readonly TimeProvider _time;
    private readonly long _frequency;
    private readonly long _maxElapsed;
    private long _lastTimestamp;
    private long _accumulated;

    /// <summary>Starts pacing from the provider's current time.</summary>
    /// <param name="time">The time source: <see cref="TimeProvider.System"/> in a game, a fake in tests.</param>
    /// <param name="ticksPerSecond">The Tick rate; the Authority's default is 30.</param>
    /// <param name="maxCatchUp">The most Ticks <see cref="TakeDueTicks"/> returns at once.</param>
    public TickClock(TimeProvider time, int ticksPerSecond = 30, int maxCatchUp = 5)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCatchUp);

        _time = time;
        _frequency = time.TimestampFrequency;
        _maxElapsed = _frequency * 3600;
        _lastTimestamp = time.GetTimestamp();
        TicksPerSecond = ticksPerSecond;
        MaxCatchUp = maxCatchUp;
    }

    /// <summary>The Tick rate.</summary>
    public int TicksPerSecond { get; }

    /// <summary>The most Ticks one call to <see cref="TakeDueTicks"/> returns.</summary>
    public int MaxCatchUp { get; }

    /// <summary>Ticks skipped so far because catch-up was capped.</summary>
    public long TicksDropped { get; private set; }

    /// <summary>Returns how many Ticks to run now, from 0 to <see cref="MaxCatchUp"/>, and counts them as run.</summary>
    public int TakeDueTicks() => TakeTicksDueAt(_time.GetTimestamp());

    // The same at a time that the caller has just read from the provider.
    internal int TakeTicksDueAt(long now)
    {
        Accumulate(now);
        var due = _accumulated / _frequency;
        if (due > MaxCatchUp)
        {
            TicksDropped += due - MaxCatchUp;
            due = MaxCatchUp;
            _accumulated %= _frequency;
        }
        else
        {
            _accumulated -= due * _frequency;
        }

        return (int)due;
    }

    // The provider's time at the last look, and when the last Tick that was taken fell due.
    internal long LastTimestamp => _lastTimestamp;

    internal long DueTimestamp => _lastTimestamp - (_accumulated / TicksPerSecond);

    // Paces from a time on as if it began there: the first Tick is due one Tick later.
    internal void Restart(long timestamp) => (_lastTimestamp, _accumulated) = (timestamp, 0);

    /// <summary>How long until the next Tick is due, rounded up; zero when one is due now.</summary>
    public TimeSpan UntilNextTick()
    {
        Accumulate(_time.GetTimestamp());
        if (_accumulated >= _frequency)
        {
            return TimeSpan.Zero;
        }

        var timestamps = CeilingDivide(_frequency - _accumulated, TicksPerSecond);
        return TimeSpan.FromTicks(CeilingDivide(timestamps * TimeSpan.TicksPerSecond, _frequency));
    }

    private void Accumulate(long now)
    {
        var elapsed = Math.Clamp(now - _lastTimestamp, 0, _maxElapsed);
        _lastTimestamp = now;
        _accumulated += elapsed * TicksPerSecond;
    }

    private static long CeilingDivide(long dividend, long divisor) => (dividend + divisor - 1) / divisor;
}
