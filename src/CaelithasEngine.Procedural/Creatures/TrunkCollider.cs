using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The collider of a <see cref="StoneWalker"/>'s trunk: the outline of its stones from above, drawn up from knee height.</summary>
[Deterministic]
internal static class TrunkCollider
{
    // Ways the outline is looked at from. Each gives a point below and one above, and a hull takes 64.
    private const int Ways = 16;

    // Where the sides begin, in shares of the hips' height: over what somebody steps on.
    private const double Knee = 0.3;

    public static PhysicsDescription Of(StoneWalker walker)
    {
        var bones = walker.Skeleton.Bones;
        Span<double> far = stackalloc double[Ways];
        Span<(double X, double Z)> outline = stackalloc (double X, double Z)[Ways];
        far.Fill(double.NegativeInfinity);
        var (low, high) = (Knee * bones[0].Position.Y, double.NegativeInfinity);
        foreach (var stone in walker.Stones)
        {
            if (IsLimb(walker, stone.Bone))
            {
                continue;
            }

            // As an ellipsoid: how far it reaches along a way, and where.
            var (size, at) = (walker.Rocks[stone.Rock].Size, bones[stone.Bone].Position + stone.Offset);
            var half = (X: 0.5 * size.X * stone.Scale, Y: 0.5 * size.Y * stone.Scale, Z: 0.5 * size.Z * stone.Scale);
            for (var i = 0; i < Ways; i++)
            {
                var angle = i * (2 * Math.PI / Ways);
                var (x, z) = (DetMath.Cos(angle), DetMath.Sin(angle));
                var (_, there) = Reach(stone.Turn, half, x, 0, z);
                var (px, pz) = (at.X + there.X, at.Z + there.Z);
                if ((px * x) + (pz * z) is var reach && reach > far[i])
                {
                    (far[i], outline[i]) = (reach, (px, pz));
                }
            }

            var (up, _) = Reach(stone.Turn, half, 0, 1, 0);
            (low, high) = (Math.Min(low, at.Y - up), Math.Max(high, at.Y + up));
        }

        if (double.IsNegativeInfinity(high))
        {
            return PhysicsDescription.None;
        }

        Span<Vector3> points = stackalloc Vector3[2 * Ways];
        for (var i = 0; i < Ways; i++)
        {
            var (x, z) = ((float)outline[i].X, (float)outline[i].Z);
            (points[2 * i], points[(2 * i) + 1]) = (new Vector3(x, (float)low, z), new Vector3(x, (float)high, z));
        }

        return new PhysicsDescription(walker.Mass, new Vector3(0, bones[0].Position.Y, 0), hulls: [new HullCollider(points)]);
    }

    private static bool IsLimb(StoneWalker walker, int bone)
    {
        foreach (var leg in walker.Skeleton.Legs)
        {
            if (bone == leg.Upper || bone == leg.Lower || bone == leg.Foot || bone == leg.Cannon)
            {
                return true;
            }
        }

        foreach (var swing in walker.Gait.Swings)
        {
            if (bone == swing.Bone)
            {
                return true;
            }
        }

        return false;
    }

    // How far a turned ellipsoid reaches from its middle along a unit way, and the point that does.
    private static (double Far, (double X, double Y, double Z) There) Reach(Quaternion turn, (double X, double Y, double Z) half, double x, double y, double z)
    {
        var (ox, oy, oz) = Turned(-turn.X, -turn.Y, -turn.Z, turn.W, x, y, z);
        var (sx, sy, sz) = (ox * half.X, oy * half.Y, oz * half.Z);
        var far = Math.Sqrt((sx * sx) + (sy * sy) + (sz * sz));
        return (far, Turned(turn.X, turn.Y, turn.Z, turn.W, sx * half.X / far, sy * half.Y / far, sz * half.Z / far));
    }

    private static (double X, double Y, double Z) Turned(double qx, double qy, double qz, double qw, double x, double y, double z)
    {
        var (tx, ty, tz) = (2 * ((qy * z) - (qz * y)), 2 * ((qz * x) - (qx * z)), 2 * ((qx * y) - (qy * x)));
        return (x + (qw * tx) + (qy * tz) - (qz * ty), y + (qw * ty) + (qz * tx) - (qx * tz), z + (qw * tz) + (qx * ty) - (qy * tx));
    }
}
