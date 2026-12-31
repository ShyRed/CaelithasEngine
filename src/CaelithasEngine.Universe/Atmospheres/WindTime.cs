namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>When a wind is asked for: the weather's instant, and the seconds in which its gusts pass.</summary>
/// <remarks>
/// <para>
/// Weather runs on Universe Time, which a game may let run faster for shorter days. A gust doesn't: it crosses a meadow as fast as the wind blows
/// for the bodies that stand in it, whatever the day does. So a game with faster days gives the time its bodies move in too, such as its Ticks
/// times their length, the same on every peer. A <see cref="UniverseTime"/> alone converts by itself, for a game whose day is as long as it says.
/// </para>
/// <para>Above 30 times the gusts fade, and from 60 times on there are none: the wind itself then turns within seconds.</para>
/// </remarks>
/// <example>
/// <code>
/// var now = new WindTime(clock.Now, new UniverseTime(ticks * 1_000_000 / clock.TicksPerSecond), clock.WarpRate);
/// var push = atmosphere.Wind(direction, altitude: 8, now);
/// </code>
/// </example>
/// <param name="Time">The instant of the weather.</param>
/// <param name="Gusts">The time that gusts pass in, from any beginning.</param>
/// <param name="Rate">Seconds of <paramref name="Time"/> for each of <paramref name="Gusts"/>.</param>
public readonly record struct WindTime(UniverseTime Time, UniverseTime Gusts, double Rate)
{
    /// <summary>One time for both.</summary>
    public static WindTime From(UniverseTime time) => new(time, time, 1);

    /// <summary>One time for both.</summary>
    public static implicit operator WindTime(UniverseTime time) => From(time);
}
