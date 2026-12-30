using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>Metres east and north of a place on a round body. Good for some kilometres around it; not at the poles.</summary>
/// <example>
/// <code>
/// var map = new FlatMap(start, body.Radius);
/// Course hind = map.Standing(at: new double2(12, 30), facing: new double2(0, 1));
/// </code>
/// </example>
[Deterministic]
public sealed class FlatMap
{
    private readonly double3 _middle;
    private readonly double3 _east;
    private readonly double3 _north;

    /// <summary>A map around a direction.</summary>
    /// <param name="middle">Which way its middle lies from the body's centre. Of any length but 0.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    public FlatMap(double3 middle, double radius)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        Radius = radius;
        _middle = Flat.Unit(middle);
        _east = Flat.Unit(new double3(-_middle.Y, _middle.X, 0));
        _north = Flat.Cross(_middle, _east);
    }

    /// <summary>The body's radius, in metres.</summary>
    public double Radius { get; }

    /// <summary>The unit direction of a place, from the body's centre.</summary>
    public double3 DirectionAt(double2 place) => Flat.Unit(_middle + (((_east * place.X) + (_north * place.Y)) * (1 / Radius)));

    /// <summary>The place of a direction from the body's centre, of any length.</summary>
    public double2 PlaceAt(double3 direction)
    {
        var way = direction * (Radius / Flat.Dot(direction, _middle));
        return new double2(Flat.Dot(way, _east), Flat.Dot(way, _north));
    }

    /// <summary>A way on the map as a direction along the body.</summary>
    public double3 Along(double2 way) => (_east * way.X) + (_north * way.Y);

    /// <summary>The part of a direction along the ground, east and north.</summary>
    public double2 WayOf(double3 along) => new(Flat.Dot(along, _east), Flat.Dot(along, _north));

    /// <summary>Somebody who stands at a place.</summary>
    /// <param name="at">Where.</param>
    /// <param name="facing">Which way they face, of any length but 0.</param>
    public Course Standing(double2 at, double2 facing)
    {
        var direction = DirectionAt(at);
        var heading = Along(facing);
        return new Course(direction, Flat.Unit(heading - (direction * Flat.Dot(heading, direction))), 0, 0);
    }
}

// The few sums of exact arithmetic (ADR 0029) that steering is made of.
[Deterministic]
internal static class Flat
{
    public static double2 Unit(double2 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    public static double3 Unit(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    public static double Dot(double2 a, double2 b) => (a.X * b.X) + (a.Y * b.Y);

    public static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // A way turned to the left by a turn, given as the way it makes of east.
    public static double2 Turned(double2 way, double2 turn) => new((way.X * turn.X) - (way.Y * turn.Y), (way.X * turn.Y) + (way.Y * turn.X));
}
