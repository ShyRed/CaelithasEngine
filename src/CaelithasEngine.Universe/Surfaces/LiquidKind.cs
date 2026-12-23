using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>What a liquid is made of: the values buoyancy, waves, ice and drawing read. A game may make its own.</summary>
/// <remarks>
/// SI units. A Generator that takes a Liquid Kind checks its values; a hand-made one in a <see cref="LiquidSample"/> is
/// used as it is. Two kinds with equal values are equal.
/// </remarks>
/// <example>
/// <code>
/// var brine = LiquidKind.Water with { Density = 1_025, FreezingPoint = 271.35 };
/// var ground = new TerrainRecipe { Seed = Seed.From(9), Liquid = brine, SeaLevel = 250 };
/// </code>
/// </example>
public sealed record LiquidKind
{
    /// <summary>Mass per volume, in kg/m³: what buoyancy pushes with.</summary>
    public required double Density { get; init; }

    /// <summary>Dynamic viscosity, in Pa·s: how much the liquid resists being stirred.</summary>
    public required double Viscosity { get; init; }

    /// <summary>The refractive index for visible light, 1 or more.</summary>
    public required double RefractiveIndex { get; init; }

    /// <summary>How much light the liquid absorbs, per metre and linear Rec.709 channel (<c>X</c> red, <c>Y</c> green,
    /// <c>Z</c> blue).</summary>
    /// <remarks>Light left after <c>d</c> metres is <c>exp(-Absorption · d)</c>.</remarks>
    public required double3 Absorption { get; init; }

    /// <summary>How much light the liquid scatters back, per metre and linear Rec.709 channel: with
    /// <see cref="Absorption"/> it decides the colour of deep liquid.</summary>
    /// <remarks>
    /// The default gives <see cref="Water"/> the colour of an open sea with a little algae in it, about 0.3 mg of
    /// chlorophyll per cubic metre: a deep blue with some green. It is a fit to the colour, so the blue the algae take is
    /// in it too. Pure water, which is almost violet, has 0.00066, 0.00095 and 0.00225: half its scattering at 610, 550 and
    /// 450 nm (Smith and Baker 1981). Silt and milk scatter far more and look brighter.
    /// </remarks>
    public double3 Backscatter { get; init; } = new(0.0015, 0.0022, 0.0011);

    /// <summary>The temperature it freezes at, in kelvin.</summary>
    public required double FreezingPoint { get; init; }

    /// <summary>Pure water at 15 °C and one standard atmosphere.</summary>
    /// <remarks>
    /// Density 999.10 kg/m³ and viscosity 1.1376 mPa·s (NIST WebBook); refractive index 1.333 at 589 nm (Daimon and
    /// Masumura 2007); absorption 0.2644, 0.0565 and 0.00922 per metre at 610, 550 and 450 nm, near the channels'
    /// primaries (Pope and Fry 1997). It is the terrain's default liquid and left out of Recipe keys, so changing a value
    /// here bumps the terrain Generator's Version.
    /// </remarks>
    public static LiquidKind Water { get; } = new()
    {
        Density = 999.10,
        Viscosity = 1.1376e-3,
        RefractiveIndex = 1.333,
        Absorption = new double3(0.2644, 0.0565, 0.00922),
        FreezingPoint = 273.15,
    };
}
