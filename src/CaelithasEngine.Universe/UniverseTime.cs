using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe;

/// <summary>An instant of Universe Time: whole microseconds since the Universe epoch.</summary>
/// <remarks>
/// <para>
/// A <c>long</c> spans about 292,000 years either side of the epoch at one-microsecond steps, at any age. A <c>double</c>
/// of seconds would step 3.8 µs after 1,000 years, which is 3 cm for a body moving at 8 km/s. Store periods as whole
/// microseconds too, and reduce with <see cref="PhaseOf"/> before turning time into an angle, so precision never decays.
/// </para>
/// <para>The Authority owns the one clock that advances it (<see cref="UniverseClock"/>); clients receive it.</para>
/// </remarks>
/// <param name="Microseconds">Microseconds since the Universe epoch; negative before it.</param>
[Deterministic]
public readonly record struct UniverseTime(long Microseconds) : IComparable<UniverseTime>
{
    /// <summary>Microseconds in one second.</summary>
    public const long MicrosecondsPerSecond = 1_000_000;

    /// <summary>The Universe epoch, time zero.</summary>
    public static UniverseTime Epoch => default;

    /// <summary>Seconds since the epoch, for display and coarse maths. It rounds once past 285 years; use <see cref="PhaseOf"/> for angles.</summary>
    public double TotalSeconds => Microseconds / (double)MicrosecondsPerSecond;

    /// <summary>The instant a whole number of seconds after the epoch.</summary>
    public static UniverseTime FromSeconds(long seconds) => new(checked(seconds * MicrosecondsPerSecond));

    /// <summary>How far into its current period a cycle that started at <paramref name="epoch"/> is, from 0 to <paramref name="periodMicroseconds"/> − 1.</summary>
    /// <remarks>Exact at any age: the remainder is taken in integers. Divide by the period for a fraction of a turn.</remarks>
    /// <param name="periodMicroseconds">The cycle's period; must be positive.</param>
    /// <param name="epoch">An instant at which the cycle was at phase zero.</param>
    public long PhaseOf(long periodMicroseconds, UniverseTime epoch)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(periodMicroseconds);
        var phase = (Microseconds - epoch.Microseconds) % periodMicroseconds;
        return phase < 0 ? phase + periodMicroseconds : phase;
    }

    /// <inheritdoc/>
    public int CompareTo(UniverseTime other) => Microseconds.CompareTo(other.Microseconds);

    /// <summary>The instant <paramref name="microseconds"/> after <paramref name="time"/>.</summary>
    /// <exception cref="OverflowException">The sum is past the range of a <see cref="long"/>.</exception>
    public static UniverseTime operator +(UniverseTime time, long microseconds) => new(checked(time.Microseconds + microseconds));

    /// <summary>The microseconds from <paramref name="earlier"/> to <paramref name="later"/>.</summary>
    public static long operator -(UniverseTime later, UniverseTime earlier) => later.Microseconds - earlier.Microseconds;

    /// <summary>Whether <paramref name="left"/> is before <paramref name="right"/>.</summary>
    public static bool operator <(UniverseTime left, UniverseTime right) => left.Microseconds < right.Microseconds;

    /// <summary>Whether <paramref name="left"/> is after <paramref name="right"/>.</summary>
    public static bool operator >(UniverseTime left, UniverseTime right) => left.Microseconds > right.Microseconds;

    /// <summary>Whether <paramref name="left"/> is not after <paramref name="right"/>.</summary>
    public static bool operator <=(UniverseTime left, UniverseTime right) => left.Microseconds <= right.Microseconds;

    /// <summary>Whether <paramref name="left"/> is not before <paramref name="right"/>.</summary>
    public static bool operator >=(UniverseTime left, UniverseTime right) => left.Microseconds >= right.Microseconds;
}
