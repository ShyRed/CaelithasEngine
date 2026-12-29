using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>
/// Deterministic 3D Worley (cellular) noise: the squared distances from a point to the nearest and second-nearest
/// feature points, one feature point per lattice cell.
/// </summary>
/// <remarks>
/// <para>
/// Each cell's feature point sits at the cell's corner plus a jitter in [0, 1)³ from <see cref="NoiseHash.Pcg3d"/> of
/// the cell XOR the key, each word's top 24 bits times 2^-24. A sample scans the 3 × 3 × 3 cells around the point's own,
/// in the order z, y, x from −1 to +1, and keeps the two smallest squared distances. That scan defines the function:
/// with full jitter a nearer point can lie two cells away, rarely, and F2 then reads a little high, the same on every
/// copy. Distances stay squared because a GPU's square root is not correctly rounded; take the root where needed.
/// </para>
/// <para>
/// Distances are taken in the cell's local coordinates (the point minus its cell's floor, which is exact), so far
/// coordinates keep their precision. F1² and F2² lie in [0, 12].
/// </para>
/// </remarks>
[Deterministic]
public static class WorleyNoise
{
    /// <summary>The squared distances to the nearest feature point (X) and the second nearest (Y).</summary>
    public static double2 Sample(in NoiseKey key, double3 point) => Scan(key, point, default, periodic: false, out _);

    /// <summary>
    /// Periodic Worley noise: the feature points repeat every <paramref name="period"/> cells along each axis, each at
    /// least 1, so a tile of that many cells continues across its opposite edges.
    /// </summary>
    public static double2 Sample(in NoiseKey key, double3 point, uint3 period) => Scan(key, point, period, periodic: true, out _);

    /// <summary>A number in [0, 1) of the nearest feature point's own, for periodic noise: the same all over its Worley cell.</summary>
    public static double Cell(in NoiseKey key, double3 point, uint3 period)
    {
        Scan(key, point, period, periodic: true, out var nearest);
        return NoiseHash.ToUnit(NoiseHash.Pcg3d(nearest).X);
    }

    // nearest: the hash of the nearest point's lattice cell.
    private static double2 Scan(in NoiseKey key, double3 point, uint3 period, bool periodic, out uint3 nearest)
    {
        nearest = default;
        var cx = Math.Floor(point.X);
        var cy = Math.Floor(point.Y);
        var cz = Math.Floor(point.Z);
        var fx = point.X - cx;
        var fy = point.Y - cy;
        var fz = point.Z - cz;
        var ix = (int)(long)cx;
        var iy = (int)(long)cy;
        var iz = (int)(long)cz;
        var f1 = (double)NoiseConstants.WorleyFar;
        var f2 = f1;
        for (var oz = -1; oz <= 1; oz++)
        {
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    var cell = periodic
                        ? new uint3(NoiseHash.Wrap(ix + ox, period.X), NoiseHash.Wrap(iy + oy, period.Y), NoiseHash.Wrap(iz + oz, period.Z))
                        : new uint3((uint)(ix + ox), (uint)(iy + oy), (uint)(iz + oz));
                    var jitter = NoiseHash.Pcg3d(new uint3(cell.X ^ key.X, cell.Y ^ key.Y, cell.Z ^ key.Z));
                    var dx = (ox + (double)NoiseHash.ToUnit(jitter.X)) - fx;
                    var dy = (oy + (double)NoiseHash.ToUnit(jitter.Y)) - fy;
                    var dz = (oz + (double)NoiseHash.ToUnit(jitter.Z)) - fz;
                    var d = (dx * dx) + (dy * dy) + (dz * dz);
                    if (d < f1)
                    {
                        f2 = f1;
                        f1 = d;
                        nearest = jitter;
                    }
                    else if (d < f2)
                    {
                        f2 = d;
                    }
                }
            }
        }

        return new double2(f1, f2);
    }
}
