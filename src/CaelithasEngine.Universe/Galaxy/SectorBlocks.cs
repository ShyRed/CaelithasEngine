using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>How one Star Tier's stars are scattered over one Sector Block: shared by the Galaxy's Sectors and its sky.</summary>
/// <remarks>
/// <para>
/// A Sector Block of level <c>k</c> is the cube of <c>2^k</c> Sectors on an edge whose lowest Sector is
/// <c>block · 2^k</c>. Its candidate count is Poisson with mean <c>ρ_max · 2^3k · share</c>, from the highest density
/// anywhere in the Block; candidate <c>j</c> lies uniformly in the Block and is kept with probability <c>ρ(x)/ρ_max</c>.
/// That thinning makes the stars an exact inhomogeneous Poisson process whatever the Block's size, so the count in any
/// Sector is Poisson too. Positions are in Sector units, the Galaxy's centre at Sector (0, 0, 0)'s centre, so Sector
/// <c>s</c> spans <c>s − ½</c> to <c>s + ½</c>.
/// </para>
/// <para>Counts use inversion below a mean of 30 and Hörmann 1993's PTRS above, both from the restricted arithmetic.</para>
/// </remarks>
[Deterministic]
internal static class SectorBlocks
{
    // ln k! for k < 10; above, Stirling's series.
    private static readonly double[] LogFactorials = Factorials();

    /// <summary>The Galaxy's root for Sector Block Seeds.</summary>
    public static Seed Root(Seed galaxy) => galaxy.Derive("sector-block");

    /// <summary>The Seed of Tier <paramref name="tier"/>'s Block at block coordinates <c>(x, y, z)</c>.</summary>
    public static Seed Of(Seed root, int tier, long x, long y, long z) =>
        root.At((ulong)tier).At(unchecked((ulong)x)).At(unchecked((ulong)y)).At(unchecked((ulong)z));

    /// <summary>The Poisson count of candidates for a Block with mean <paramref name="mean"/>, at most <see cref="StarTiers.MaxStarsPerBlock"/>.</summary>
    public static int Count(Seed block, double mean)
    {
        if (!(mean > 0))
        {
            return 0;
        }

        var stream = new Seed(block.Value ^ 0xC0_07_5EED_0000_0001);
        var u = stream.At(0).ToUnitDouble();

        // P(0) = e^−λ ≥ 1 − λ, so most empty Blocks need no exponential.
        if (u <= 1 - mean)
        {
            return 0;
        }

        var count = mean < 30 ? Inversion(u, mean) : Ptrs(stream, mean);
        return (int)Math.Min(count, StarTiers.MaxStarsPerBlock);
    }

    /// <summary>Candidate <paramref name="j"/>'s Seed: its 63 high bits place it, and its <c>At(0)</c> is its thinning draw.</summary>
    public static Seed Candidate(Seed block, int j) => block.At((ulong)j);

    /// <summary>
    /// Where a candidate of a Block at <paramref name="origin"/>, <paramref name="size"/> Sectors on an edge, lies: its
    /// Sector, and its offset from that Sector's centre in Sectors, within ±½. Each axis takes 21 bits of the Seed, at the
    /// middle of its step: steps of a 2-millionth of the Block's edge, 0.24 AU in a one-Sector Block.
    /// </summary>
    public static void Place(Seed candidate, long3 origin, int size, out long3 sector, out double3 offset)
    {
        const double Step = 1.0 / (1 << 21);
        var v = candidate.Value;
        var px = (((v >> 43) & 0x1F_FFFF) + 0.5) * Step * size;
        var py = (((v >> 22) & 0x1F_FFFF) + 0.5) * Step * size;
        var pz = (((v >> 1) & 0x1F_FFFF) + 0.5) * Step * size;
        var cx = Math.Floor(px);
        var cy = Math.Floor(py);
        var cz = Math.Floor(pz);
        sector = new long3(origin.X + (long)cx, origin.Y + (long)cy, origin.Z + (long)cz);
        offset = new double3(px - cx - 0.5, py - cy - 0.5, pz - cz - 0.5);
    }

    /// <summary>Whether a placed candidate survives thinning: its draw against the density there over the Block's highest.</summary>
    public static bool Keep(GalaxyModel model, Seed candidate, long3 sector, double3 offset, double upper, double lower)
    {
        var draw = candidate.At(0).ToUnitDouble() * upper;
        return draw < lower || draw < model.Density(sector.X + offset.X, sector.Y + offset.Y, sector.Z + offset.Z);
    }

    private static long Inversion(double u, double mean)
    {
        var p = DetMath.Exp(-mean);
        var cumulative = p;
        long k = 0;
        while (u > cumulative && k < 1_000)
        {
            k++;
            p *= mean / k;
            cumulative += p;
        }

        return k;
    }

    // Hörmann 1993, "The transformed rejection method for generating Poisson random variables", algorithm PTRS.
    private static long Ptrs(Seed stream, double mean)
    {
        var root = Math.Sqrt(mean);
        var logMean = DetMath.Log(mean);
        var b = 0.931 + (2.53 * root);
        var a = -0.059 + (0.02483 * b);
        var logAlpha = DetMath.Log(1.1239 + (1.1328 / (b - 3.4)));
        var vr = 0.9277 - (3.6224 / (b - 2));
        for (ulong i = 1; ; i += 2)
        {
            var u = stream.At(i).ToUnitDouble() - 0.5;
            var v = stream.At(i + 1).ToUnitDouble();
            var us = 0.5 - Math.Abs(u);
            var k = Math.Floor((((2 * a / us) + b) * u) + mean + 0.43);
            if (us >= 0.07 && v <= vr)
            {
                return (long)k;
            }

            if (k < 0 || (us < 0.013 && v > us))
            {
                continue;
            }

            if (v > 0 && DetMath.Log(v) + logAlpha - DetMath.Log((a / (us * us)) + b) <= -mean + (k * logMean) - LogFactorial(k))
            {
                return (long)k;
            }
        }
    }

    private static double LogFactorial(double k)
    {
        if (k < LogFactorials.Length)
        {
            return LogFactorials[(int)k];
        }

        var inverse = 1 / k;
        var inverse2 = inverse * inverse;
        return (k * DetMath.Log(k)) - k + (0.5 * DetMath.Log(2 * Math.PI * k))
            + (inverse * ((1.0 / 12) - (inverse2 * ((1.0 / 360) - (inverse2 / 1260)))));
    }

    private static double[] Factorials()
    {
        var table = new double[10];
        for (var k = 2; k < table.Length; k++)
        {
            table[k] = table[k - 1] + DetMath.Log(k);
        }

        return table;
    }
}
