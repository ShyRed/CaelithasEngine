using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Cook.Clips;

/// <summary>A turn in space, as a unit quaternion in doubles, by exact operations alone: a cooked clip has the same bytes on every machine.</summary>
[Deterministic]
internal readonly record struct Turn(double X, double Y, double Z, double W)
{
    public static Turn None => new(0, 0, 0, 1);

    // The second first, then the first, as with System.Numerics.
    public static Turn operator *(Turn a, Turn b) => new(
        (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
        (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
        (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));

    public Turn Back => new(-X, -Y, -Z, W);

    public static Turn About(double3 axis, double angle)
    {
        var sin = DetMath.Sin(angle / 2);
        return new Turn(axis.X * sin, axis.Y * sin, axis.Z * sin, DetMath.Cos(angle / 2));
    }

    // The shortest turn from one direction of length 1 to another; half round about whatever lies across.
    public static Turn Between(double3 from, double3 to)
    {
        var dot = double3.Dot(from, to);
        var across = double3.Cross(from, to);
        if (dot < -0.9999)
        {
            across = double3.Cross(from, Math.Abs(from.X) < 0.7 ? new double3(1, 0, 0) : new double3(0, 0, 1));
            dot = -1;
        }

        return new Turn(across.X, across.Y, across.Z, 1 + dot).Unit();
    }

    // Straight between two turns, the shorter way round: they are a key or a small share of a turn apart.
    public static Turn Mix(Turn from, Turn to, double part)
    {
        var sign = (from.X * to.X) + (from.Y * to.Y) + (from.Z * to.Z) + (from.W * to.W) < 0 ? -part : part;
        var rest = 1 - part;
        return new Turn((from.X * rest) + (to.X * sign), (from.Y * rest) + (to.Y * sign), (from.Z * rest) + (to.Z * sign), (from.W * rest) + (to.W * sign)).Unit();
    }

    public Turn Unit()
    {
        var length = Math.Sqrt((X * X) + (Y * Y) + (Z * Z) + (W * W));
        return length > 1e-9 ? new Turn(X / length, Y / length, Z / length, W / length) : None;
    }

    public double3 Apply(double3 v)
    {
        var axis = new double3(X, Y, Z);
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * W) + double3.Cross(axis, twice);
    }

    // How far apart two turns are: 0 for the same, 1 for half round.
    public static double Apart(Turn a, Turn b)
    {
        var dot = Math.Abs((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W));
        return Math.Sqrt(Math.Max(0, 1 - (dot * dot)));
    }
}
