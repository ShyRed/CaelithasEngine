using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Air whose gusts can be asked for as patterns that drift: for whoever needs them all over a place at once, such as a map for the
/// grass, and wouldn't ask for the air at thousands of spots.</summary>
public interface IGustSource
{
    /// <summary>The gusts round a place at a time, and the mean wind there.</summary>
    /// <param name="direction">The unit direction, in the body-fixed frame.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    GustPatterns GustsAt(double3 direction, double altitude, WindTime time);
}

/// <summary>One pattern of gusts: numbers that lie still in space, and drift as a whole with one wind for as long as they last.</summary>
/// <param name="Seed">Which: another one's never comes again.</param>
/// <param name="Carries">The wind that carries it, in m/s in the body-fixed frame.</param>
/// <param name="Drift">How far it has come by now, in metres.</param>
[Deterministic]
[GameplayOutput]
public readonly record struct GustPattern(Seed Seed, double3 Carries, double3 Drift)
{
    /// <summary>The pattern where it lay before it drifted: gusts along the wind, across it and upwards, each with a mean of 0 and a standard
    /// deviation of 1. The same for ever, so it needs to be worked out only once.</summary>
    /// <param name="metres">A place less <see cref="Drift"/>, from the body's centre.</param>
    [HotPath]
    public double3 Undrifted(double3 metres) => WindGusts.Pattern(Seed, metres);
}

/// <summary>The gusts round a place: two patterns, of which one fades as the other grows.</summary>
/// <param name="Old">The one that fades.</param>
/// <param name="New">The one that grows.</param>
/// <param name="OldShare">Times the old one's numbers.</param>
/// <param name="NewShare">Times the new one's. The squares of both add up to 1.</param>
/// <param name="Mean">The mean wind, m/s.</param>
/// <param name="Spread">What gusts are shares of: along it their standard deviation is its length. 0 where there are none.</param>
/// <param name="Upward">The same for up and down, m/s.</param>
[Deterministic]
[GameplayOutput]
public readonly record struct GustPatterns(GustPattern Old, GustPattern New, double OldShare, double NewShare, double3 Mean, double3 Spread, double Upward)
{
    /// <summary>How strong gusts across the wind are against those along it.</summary>
    public const double Aside = WindGusts.Aside;

    /// <summary>The gust at a place, in m/s.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="metres">The place, from the body's centre.</param>
    [HotPath]
    public double3 At(double3 direction, double3 metres) =>
        Of(direction, (Old.Undrifted(metres - Old.Drift) * OldShare) + (New.Undrifted(metres - New.Drift) * NewShare));

    /// <summary>The gust that the two patterns' numbers make, each times its share and added up.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="sum">Along the wind, across it and upwards.</param>
    [HotPath]
    public double3 Of(double3 direction, double3 sum) =>
        (Spread * sum.X) + (double3.Cross(direction, Spread) * (Aside * sum.Y)) + (direction * (Upward * sum.Z));
}
