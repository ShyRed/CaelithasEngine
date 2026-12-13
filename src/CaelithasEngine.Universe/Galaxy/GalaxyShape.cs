using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>
/// The shape of a spiral Galaxy: how densely its stars are packed where, and how its dust dims them. SI units; the
/// Galaxy's centre is Sector (0, 0, 0)'s centre, its disc the xy plane and +z its north pole.
/// </summary>
/// <remarks>
/// <para>
/// Stars per volume are <see cref="LocalDensity"/> times a thin and a thick exponential disc, each
/// <c>exp(−(R − R0)/scale length − |z|/scale height)</c> and together 1 at <see cref="SunRadius"/> in the plane, times
/// the spiral arms' <c>1 + contrast · cos(n φ − (n / tan pitch) ln(R/R0) − phase)</c>, plus an exponential bulge
/// <c>exp(−√((R/a)² + (z/c)²))</c> holding <see cref="BulgeShare"/> stars per disc star. Nothing lies beyond
/// <see cref="Radius"/> from the axis or the plane. Dust dims a star by <see cref="Extinction"/> visual magnitudes per
/// metre in the plane at the Sun's radius, falling off exponentially in height and radius.
/// </para>
/// <para>
/// <see cref="MilkyWay"/> holds the physical values (<c>docs/research/galaxy-and-sky.md</c>). Every value is a Recipe
/// parameter (ADR 0023): a game wanting a richer sky raises <see cref="LocalDensity"/>, and every extra star is still
/// a real one that can be visited.
/// </para>
/// </remarks>
[Deterministic]
public readonly record struct GalaxyShape
{
    /// <summary>A parsec in metres (IAU 2015 B2).</summary>
    public const double Parsec = 3.085_677_581_491_367e16;

    /// <summary>A light-year in metres (IAU).</summary>
    public const double LightYear = 9_460_730_472_580_800;

    /// <summary>
    /// The Milky Way. Bland-Hawthorn and Gerhard 2016: the Sun at 8.2 kpc; thin disc 2.6 kpc by 300 pc; thick disc 2.0 kpc by
    /// 900 pc, 4% of the stars at the Sun; bulge about a third of the disc's stars, 0.57 kpc by 0.18 kpc. Reid et al. 2019:
    /// four arms of pitch 10°; Drimmel and Spergel 2001: an old-star arm contrast of 0.14. Gaia's 0.081 main-sequence stars
    /// per cubic parsec (Smart et al. 2021), which are 94% of the Stellar Population. Gontcharov 2016: 1.5 magnitudes per
    /// kpc in a dust layer 100 pc high; Drimmel and Spergel: dust scale length 2.2 kpc.
    /// </summary>
    public static GalaxyShape MilkyWay => new()
    {
        LocalDensity = 0.086 / (Parsec * Parsec * Parsec),
        SunRadius = 8_200 * Parsec,
        ThinDiscScaleLength = 2_600 * Parsec,
        ThinDiscScaleHeight = 300 * Parsec,
        ThickDiscScaleLength = 2_000 * Parsec,
        ThickDiscScaleHeight = 900 * Parsec,
        ThickDiscShare = 0.04,
        BulgeScaleRadius = 570 * Parsec,
        BulgeScaleHeight = 180 * Parsec,
        BulgeShare = 0.35,
        ArmCount = 4,
        ArmPitch = 10 * Math.PI / 180,
        ArmContrast = 0.14,
        ArmPhase = 0,
        Radius = 20_000 * Parsec,
        Extinction = 1.5 / (1_000 * Parsec),
        DustScaleHeight = 100 * Parsec,
        DustScaleLength = 2_200 * Parsec,
    };

    /// <summary>Stars of the Stellar Population per cubic metre in the plane at <see cref="SunRadius"/>, averaged over the arms.</summary>
    public double LocalDensity { get; init; }

    /// <summary>The distance from the centre at which <see cref="LocalDensity"/> and <see cref="Extinction"/> hold, in metres.</summary>
    public double SunRadius { get; init; }

    /// <summary>The thin disc's exponential scale length, in metres.</summary>
    public double ThinDiscScaleLength { get; init; }

    /// <summary>The thin disc's exponential scale height, in metres.</summary>
    public double ThinDiscScaleHeight { get; init; }

    /// <summary>The thick disc's exponential scale length, in metres.</summary>
    public double ThickDiscScaleLength { get; init; }

    /// <summary>The thick disc's exponential scale height, in metres.</summary>
    public double ThickDiscScaleHeight { get; init; }

    /// <summary>The thick disc's share of the stars in the plane at <see cref="SunRadius"/>, from 0 to 1.</summary>
    public double ThickDiscShare { get; init; }

    /// <summary>The bulge's exponential scale in the plane, in metres.</summary>
    public double BulgeScaleRadius { get; init; }

    /// <summary>The bulge's exponential scale across the plane, in metres.</summary>
    public double BulgeScaleHeight { get; init; }

    /// <summary>The bulge's stars per star of the discs, over the whole Galaxy; 0 for none.</summary>
    public double BulgeShare { get; init; }

    /// <summary>The number of spiral arms; 0 for none.</summary>
    public int ArmCount { get; init; }

    /// <summary>The arms' pitch angle, in radians, from 0 (a ring) to π/2 (straight spokes), exclusive.</summary>
    public double ArmPitch { get; init; }

    /// <summary>How much the arms modulate the disc, from 0 (none) to 1 (empty between them).</summary>
    public double ArmContrast { get; init; }

    /// <summary>The arms' angle at <see cref="SunRadius"/>, in radians from +x.</summary>
    public double ArmPhase { get; init; }

    /// <summary>The Galaxy's edge, in metres: no stars or dust farther than this from its axis or its plane.</summary>
    public double Radius { get; init; }

    /// <summary>Visual magnitudes of extinction per metre in the plane at <see cref="SunRadius"/>; 0 for clear space.</summary>
    public double Extinction { get; init; }

    /// <summary>The dust layer's exponential scale height, in metres.</summary>
    public double DustScaleHeight { get; init; }

    /// <summary>The dust's exponential scale length, in metres.</summary>
    public double DustScaleLength { get; init; }

    /// <summary>Checks every value is in range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range or not finite.</exception>
    public void Validate()
    {
        Positive(LocalDensity, nameof(LocalDensity));
        Positive(SunRadius, nameof(SunRadius));
        Positive(ThinDiscScaleLength, nameof(ThinDiscScaleLength));
        Positive(ThinDiscScaleHeight, nameof(ThinDiscScaleHeight));
        Positive(ThickDiscScaleLength, nameof(ThickDiscScaleLength));
        Positive(ThickDiscScaleHeight, nameof(ThickDiscScaleHeight));
        Positive(BulgeScaleRadius, nameof(BulgeScaleRadius));
        Positive(BulgeScaleHeight, nameof(BulgeScaleHeight));
        Positive(Radius, nameof(Radius));
        Positive(DustScaleHeight, nameof(DustScaleHeight));
        Positive(DustScaleLength, nameof(DustScaleLength));
        Within(ThickDiscShare, 0, 1, nameof(ThickDiscShare));
        Within(ArmContrast, 0, 1, nameof(ArmContrast));
        Within(BulgeShare, 0, 1e3, nameof(BulgeShare));
        Within(Extinction, 0, 1, nameof(Extinction));
        Within(ArmPhase, -1e3, 1e3, nameof(ArmPhase));
        ArgumentOutOfRangeException.ThrowIfNegative(ArmCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ArmCount, 16);
        if (ArmCount > 0 && !(ArmPitch > 0 && ArmPitch < Math.PI / 2))
        {
            throw new ArgumentOutOfRangeException(nameof(ArmPitch), ArmPitch, "A spiral's pitch is between 0 and π/2 radians.");
        }
    }

    /// <summary>Writes every value, in declaration order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(LocalDensity);
        writer.Write(SunRadius);
        writer.Write(ThinDiscScaleLength);
        writer.Write(ThinDiscScaleHeight);
        writer.Write(ThickDiscScaleLength);
        writer.Write(ThickDiscScaleHeight);
        writer.Write(ThickDiscShare);
        writer.Write(BulgeScaleRadius);
        writer.Write(BulgeScaleHeight);
        writer.Write(BulgeShare);
        writer.Write(ArmCount);
        writer.Write(ArmPitch);
        writer.Write(ArmContrast);
        writer.Write(ArmPhase);
        writer.Write(Radius);
        writer.Write(Extinction);
        writer.Write(DustScaleHeight);
        writer.Write(DustScaleLength);
    }

    private static void Positive(double value, string name)
    {
        if (!(value > 0) || !double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "Must be positive and finite.");
        }
    }

    private static void Within(double value, double low, double high, string name)
    {
        if (!(value >= low && value <= high))
        {
            throw new ArgumentOutOfRangeException(name, value, $"Must be from {low} to {high}.");
        }
    }
}

/// <summary>The input of a Galaxy: its Seed and its shape. Every star in it follows from these two.</summary>
/// <param name="Seed">The Galaxy's Seed; Star Systems take the same one (<see cref="Systems.StarSystemRecipe.Galaxy"/>).</param>
/// <param name="Shape">Its density and dust; <see cref="GalaxyShape.MilkyWay"/> for a physical one.</param>
[Deterministic]
public readonly record struct GalaxyRecipe(Seed Seed, GalaxyShape Shape) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        Shape.Write(ref writer);
    }
}
