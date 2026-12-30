using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A box with rounded edges, as a part or a tool of a <see cref="ShapeDraft"/>.</summary>
[Deterministic]
public sealed class RoundedBox : IShapeField, IShapeClearance
{
    private readonly (double X, double Y, double Z) _centre;
    private readonly (double X, double Y, double Z) _core;
    private readonly double _radius;
    private readonly (double X, double Y, double Z) _right;
    private readonly (double X, double Y, double Z) _up;
    private readonly (double X, double Y, double Z) _back;

    /// <summary>This box.</summary>
    /// <param name="centre">Its middle.</param>
    /// <param name="halfExtents">Half its size along each of its own axes, in metres.</param>
    /// <param name="radius">How round its edges are, at most its smallest half extent.</param>
    /// <param name="turn">Its own turn; none by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not above zero, the radius is outside its range, the centre is not finite, or the turn not of unit length.</exception>
    public RoundedBox(Vector3 centre, Vector3 halfExtents, float radius = 0, Quaternion? turn = null)
    {
        var least = Math.Min(halfExtents.X, Math.Min(halfExtents.Y, halfExtents.Z));
        if (!(least > 0) || !float.IsFinite(halfExtents.X + halfExtents.Y + halfExtents.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(halfExtents), halfExtents, "Each half extent is above zero and finite, in metres.");
        }

        if (!float.IsFinite(centre.X + centre.Y + centre.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(centre), centre, "The middle is finite, in metres.");
        }

        if (!(radius >= 0 && radius <= least))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, $"The radius is 0 to the smallest half extent, {least}.");
        }

        _centre = (centre.X, centre.Y, centre.Z);
        _core = (halfExtents.X - (double)radius, halfExtents.Y - (double)radius, halfExtents.Z - (double)radius);
        _radius = radius;

        // The turn's axes, by exact arithmetic from a unit quaternion.
        var q = turn ?? Quaternion.Identity;
        var (x, y, z, w) = ((double)q.X, (double)q.Y, (double)q.Z, (double)q.W);
        if (!(Math.Abs((x * x) + (y * y) + (z * z) + (w * w) - 1) < 1e-3))
        {
            throw new ArgumentOutOfRangeException(nameof(turn), turn, "A turn is a quaternion of unit length: normalise it.");
        }

        _right = (1 - (2 * ((y * y) + (z * z))), 2 * ((x * y) + (w * z)), 2 * ((x * z) - (w * y)));
        _up = (2 * ((x * y) - (w * z)), 1 - (2 * ((x * x) + (z * z))), 2 * ((y * z) + (w * x)));
        _back = (2 * ((x * z) + (w * y)), 2 * ((y * z) - (w * x)), 1 - (2 * ((x * x) + (y * y))));
        var reach = new Vector3(
            (float)((Math.Abs(_right.X) * halfExtents.X) + (Math.Abs(_up.X) * halfExtents.Y) + (Math.Abs(_back.X) * halfExtents.Z)),
            (float)((Math.Abs(_right.Y) * halfExtents.X) + (Math.Abs(_up.Y) * halfExtents.Y) + (Math.Abs(_back.Y) * halfExtents.Z)),
            (float)((Math.Abs(_right.Z) * halfExtents.X) + (Math.Abs(_up.Z) * halfExtents.Y) + (Math.Abs(_back.Z) * halfExtents.Z)));
        Bounds = (centre - reach, centre + reach);
        Thinnest = 2 * least;
    }

    /// <inheritdoc/>
    public (Vector3 Min, Vector3 Max) Bounds { get; }

    /// <summary>Its middle.</summary>
    internal double3 Centre => new(_centre.X, _centre.Y, _centre.Z);

    /// <summary>Its smallest side, in metres.</summary>
    internal double Thinnest { get; }

    /// <inheritdoc/>
    double IShapeClearance.Clear(double x, double y, double z) => Distance(x, y, z);

    /// <inheritdoc/>
    public double Distance(double x, double y, double z)
    {
        (x, y, z) = (x - _centre.X, y - _centre.Y, z - _centre.Z);
        var qx = Math.Abs((x * _right.X) + (y * _right.Y) + (z * _right.Z)) - _core.X;
        var qy = Math.Abs((x * _up.X) + (y * _up.Y) + (z * _up.Z)) - _core.Y;
        var qz = Math.Abs((x * _back.X) + (y * _back.Y) + (z * _back.Z)) - _core.Z;
        var (ox, oy, oz) = (Math.Max(qx, 0), Math.Max(qy, 0), Math.Max(qz, 0));
        return Math.Sqrt((ox * ox) + (oy * oy) + (oz * oz)) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) - _radius;
    }
}
