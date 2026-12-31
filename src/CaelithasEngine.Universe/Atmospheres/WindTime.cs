namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>When a wind is asked for: the weather's instant, and the seconds in which its gusts pass.</summary>
/// <remarks>
/// <para>
/// Weather runs on Universe Time, which a game may let run faster for shorter days. A gust doesn't: it crosses a meadow as fast as the wind blows
/// for the bodies that stand in it, whatever the day does. So both are asked for together. <see cref="UniverseClock.WindNow"/> has them right;
/// nothing turns a <see cref="UniverseTime"/> into this by itself, or gusts would race in every game with faster days.
/// </para>
/// <para>Above 30 times the gusts fade, and from 60 times on there are none: the wind itself then turns within seconds.</para>
/// </remarks>
/// <example>
/// <code>
/// var push = atmosphere.Wind(direction, altitude: 8, clock.WindNow);
/// var tomorrow = clock.WindNow with { Time = clock.Now + 86_400_000_000 };    // a forecast of the wind
/// </code>
/// </example>
/// <param name="Time">The instant of the weather.</param>
/// <param name="Gusts">The time that gusts pass in, from any beginning.</param>
/// <param name="Rate">Seconds of <paramref name="Time"/> for each of <paramref name="Gusts"/>.</param>
public readonly record struct WindTime(UniverseTime Time, UniverseTime Gusts, double Rate)
{
    /// <summary>One time for both, for tests, tools and a game whose days are as long as they say. Where Universe Time runs faster, gusts race with
    /// it.</summary>
    /// <param name="time">The instant.</param>
    public static WindTime AtRealPace(UniverseTime time) => new(time, time, 1);
}
