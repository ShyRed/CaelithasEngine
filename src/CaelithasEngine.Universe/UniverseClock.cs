using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Universe;

/// <summary>The one clock of Universe Time: the Authority advances it once per Tick, at the time-warp rate.</summary>
/// <remarks>
/// <para>
/// Time is kept exact: since the last warp change it is the start of that segment plus
/// <c>ticks × 1,000,000 × warp / tickRate</c> microseconds, rounded down once, so a Tick rate that does not divide a
/// second (30 Hz is 33,333.3 µs) never drifts.
/// </para>
/// <para>
/// Owned by the Authority thread; clients mirror <see cref="Now"/>. Allocates nothing. Whether warp is allowed while a
/// Zone simulates bodies that need real time is the game's rule, not the clock's.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var clock = new UniverseClock(UniverseTime.Epoch, ticksPerSecond: 30);
/// clock.WarpRate = 1_000;   // time warp
/// clock.Tick();             // once per Tick, before Rails and frames update
/// frames.Update(clock.Now);
/// var push = atmosphere.Wind(direction, altitude: 8, clock.WindNow);
/// </code>
/// </example>
[Deterministic]
public sealed class UniverseClock
{
    private UniverseTime _segmentStart;
    private long _segmentTicks;
    private int _warpRate = 1;
    private long _ticks;

    /// <summary>Starts the clock at <paramref name="start"/>, at real time (warp 1).</summary>
    /// <param name="start">Universe Time now, such as the time a save was made.</param>
    /// <param name="ticksPerSecond">The Authority's Tick rate.</param>
    public UniverseClock(UniverseTime start, int ticksPerSecond = 30)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        _segmentStart = start;
        Now = start;
        TicksPerSecond = ticksPerSecond;
    }

    /// <summary>The Tick rate the clock was made for.</summary>
    public int TicksPerSecond { get; }

    /// <summary>Universe Time now.</summary>
    public UniverseTime Now { get; private set; }

    /// <summary>Now, for whoever asks for the wind: the weather's instant with the seconds that gusts pass in, which are the Ticks', however fast
    /// Universe Time runs.</summary>
    /// <remarks>Those seconds count from when this clock was made, so they begin anew with a loaded save, and gusts are others then. All peers of a
    /// Session need the same: an Authority sends this with its <see cref="Now"/>, also to one who joins later.</remarks>
    public WindTime WindNow => new(Now, new UniverseTime((long)((Int128)_ticks * UniverseTime.MicrosecondsPerSecond / TicksPerSecond)), _warpRate);

    /// <summary>How many seconds of Universe Time pass per real second: 0 pauses, 1 is real time.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The rate is negative.</exception>
    public int WarpRate
    {
        get => _warpRate;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _segmentStart = Now;
            _segmentTicks = 0;
            _warpRate = value;
        }
    }

    /// <summary>Advances Universe Time by <paramref name="ticks"/> Ticks at the current warp rate.</summary>
    [HotPath]
    public void Tick(long ticks = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        _segmentTicks += ticks;
        _ticks += ticks;
        var elapsed = (Int128)_segmentTicks * UniverseTime.MicrosecondsPerSecond * _warpRate / TicksPerSecond;
        Now = _segmentStart + checked((long)elapsed);
    }
}
