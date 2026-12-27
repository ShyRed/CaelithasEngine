using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Places on the unit sphere and ways over it, for Landforms.</summary>
[Deterministic]
internal static class SphereWays
{
    /// <summary>One of Earth's kilometres as a chord: lengths grow and shrink with the body.</summary>
    public const double Km = 1 / 6_371.0;

    public static double Square(double3 v) => (v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z);

    public static double3 Unit(double3 v) => v * (1 / Math.Sqrt(Square(v)));

    /// <summary>A place anywhere, each as likely, from a Seed's numbers 0 and 1.</summary>
    public static double3 Anywhere(Seed seed)
    {
        var z = (2 * seed.At(0).ToUnitDouble()) - 1;
        var angle = 2 * Math.PI * seed.At(1).ToUnitDouble();
        var across = Math.Sqrt(Math.Max(0, 1 - (z * z)));
        return new double3(across * DetMath.Cos(angle), across * DetMath.Sin(angle), z);
    }

    public static double3 PlaceAt(double latitudeDegrees, double longitudeDegrees)
    {
        var (latitude, longitude) = (latitudeDegrees * Math.PI / 180, longitudeDegrees * Math.PI / 180);
        var across = DetMath.Cos(latitude);
        return new double3(across * DetMath.Cos(longitude), across * DetMath.Sin(longitude), DetMath.Sin(latitude));
    }

    /// <summary>The axis about which a place turns towards a heading, in radians from north over east.</summary>
    public static double3 AxisTowards(double3 place, double heading)
    {
        var east = new double3(-place.Y, place.X, 0);
        var length = Math.Sqrt(Square(east));
        east = length > 1e-9 ? east * (1 / length) : new double3(0, 1, 0);
        var north = double3.Cross(place, east);
        return double3.Cross(place, (north * DetMath.Cos(heading)) + (east * DetMath.Sin(heading)));
    }

    /// <summary>A place turned about an axis of length 1.</summary>
    public static double3 Turned(double3 axis, double angle, double3 place)
    {
        var (sine, cosine) = (DetMath.Sin(angle), DetMath.Cos(angle));
        return (place * cosine) + (double3.Cross(axis, place) * sine) + (axis * (double3.Dot(axis, place) * (1 - cosine)));
    }
}
