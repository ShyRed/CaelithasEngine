using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>
/// The axes of something built near the home's start: a point on the ground, named by the way there from the start, and
/// two directions along the ground.
/// </summary>
/// <param name="Origin">The ground there, in metres from the body's centre.</param>
/// <param name="X">The local x axis.</param>
/// <param name="Y">The local y axis: up.</param>
/// <param name="Z">The local z axis: to the right for who looks along x.</param>
[Deterministic]
public readonly record struct HomeSite(double3 Origin, double3 X, double3 Y, double3 Z)
{
    /// <summary>A place seen from the start.</summary>
    /// <param name="ground">The home's exact ground.</param>
    /// <param name="start">The start's direction from the body's centre.</param>
    /// <param name="ahead">Metres from the start.</param>
    /// <param name="azimuth">Where it lies from there, in degrees clockwise from north.</param>
    /// <param name="turn">The x axis, in degrees clockwise from the line of sight.</param>
    /// <returns>Its axes.</returns>
    public static HomeSite On(ISurface ground, double3 start, double ahead, double azimuth, double turn)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var east = Unit(new double3(-start.Y, start.X, 0));
        var (sight, _) = Turned(start, Cross(start, east), azimuth);
        var up = Unit(start + (sight * (ahead / ground.Radius)));
        var away = Unit(sight - (up * double3.Dot(sight, up)));
        var (along, across) = Turned(up, away, turn);
        return new HomeSite(up * (ground.Radius + ground.Sample(up).Height), along, up, across);
    }

    /// <summary>The ground at a place of the site.</summary>
    /// <param name="ground">The same ground.</param>
    /// <param name="x">Metres along x.</param>
    /// <param name="z">Metres along z.</param>
    /// <returns>The point in metres from the body's centre.</returns>
    public double3 Ground(ISurface ground, double x, double z)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var direction = Unit(Origin + (X * x) + (Z * z));
        return direction * (ground.Radius + ground.Sample(direction).Height);
    }

    // A heading turned clockwise seen from above, and the one square to it on its right.
    private static (double3 Way, double3 Right) Turned(double3 up, double3 heading, double degrees)
    {
        var right = Cross(heading, up);
        var (sin, cos) = (DetMath.Sin(degrees * Math.PI / 180), DetMath.Cos(degrees * Math.PI / 180));
        return ((heading * cos) + (right * sin), (right * cos) - (heading * sin));
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(double3.Dot(v, v)));
}
