using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>The physical description of one Orbital Body's Atmosphere: its size, what scatters and absorbs light, and its air.</summary>
/// <remarks>
/// <para>
/// Lengths are metres and coefficients are per metre, at the ground. Colour coefficients are linear Rec.709 RGB,
/// one value per channel (<c>X</c> red, <c>Y</c> green, <c>Z</c> blue), as in Hillaire 2020. Rayleigh and Mie
/// densities fall as <c>exp(-altitude / scaleHeight)</c>; the absorber (Earth's ozone) follows
/// <see cref="AbsorberLayer"/>.
/// </para>
/// <para>
/// Rendering turns it into scattering tables (<c>docs/design/atmosphere-and-sky.md</c>), physics reads
/// <see cref="Density"/> for drag and lift, and audio reads <see cref="SpeedOfSound"/>. A Generator in
/// <c>CaelithasEngine.Procedural</c> derives it from a Recipe and keeps every value in range; a hand-made one is
/// used as it is.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var thinner = AtmosphereDesc.Earth with { RayleighScaleHeight = 6_000 };
/// double air = thinner.Density(altitude: 1_500);   // kg/m³
/// </code>
/// </example>
public sealed record AtmosphereDesc
{
    /// <summary>The radius of the ground, where altitude is 0, in metres.</summary>
    public required double GroundRadius { get; init; }

    /// <summary>The radius of the Atmosphere's top, in metres; nothing scatters above it.</summary>
    public required double TopRadius { get; init; }

    /// <summary>Rayleigh (molecule) scattering at the ground, per metre and channel.</summary>
    public required double3 RayleighScattering { get; init; }

    /// <summary>The height over which Rayleigh density falls by a factor of e, in metres.</summary>
    public required double RayleighScaleHeight { get; init; }

    /// <summary>Mie (aerosol, haze) scattering at the ground, per metre and channel.</summary>
    public required double3 MieScattering { get; init; }

    /// <summary>Mie absorption at the ground, per metre and channel.</summary>
    public required double3 MieAbsorption { get; init; }

    /// <summary>The height over which Mie density falls by a factor of e, in metres.</summary>
    public required double MieScaleHeight { get; init; }

    /// <summary>The Mie phase asymmetry g, from 0 (even) towards 1 (all forward): the glow around the sun.</summary>
    public required double MiePhaseG { get; init; }

    /// <summary>The absorber's (Earth: ozone) absorption at its peak density, per metre and channel.</summary>
    public required double3 AbsorberAbsorption { get; init; }

    /// <summary>Where the absorber sits.</summary>
    public required AbsorberLayer AbsorberLayer { get; init; }

    /// <summary>The ground's average diffuse reflectance per channel, 0 to 1; light it bounces back lights the sky.</summary>
    public required double3 GroundAlbedo { get; init; }

    /// <summary>Air density at the ground, in kg/m³.</summary>
    public required double SeaLevelDensity { get; init; }

    /// <summary>Air temperature at the ground, in kelvin.</summary>
    public required double SeaLevelTemperature { get; init; }

    /// <summary>The speed of sound at the ground, in m/s.</summary>
    public required double SpeedOfSound { get; init; }

    /// <summary>The Atmosphere's thickness, <see cref="TopRadius"/> minus <see cref="GroundRadius"/>, in metres.</summary>
    public double Thickness => TopRadius - GroundRadius;

    /// <summary>Earth as Hillaire 2020 gives it (Table 1 and the reference code), with US Standard Atmosphere air.</summary>
    /// <remarks>
    /// Ground radius 6360 km, top 6460 km; Rayleigh (5.802, 13.558, 33.1)e-6 /m over 8 km; Mie scattering 3.996e-6
    /// and absorption 0.444e-6 /m over 1.2 km (the reference code's; Table 1 misprints 4.40e-6), g 0.8; ozone
    /// (0.650, 1.881, 0.085)e-6 /m in a tent peaking at 25 km, 15 km half-width; ground albedo 0.3. Air 1.225 kg/m³ at
    /// 288.15 K, sound 340.29 m/s.
    /// </remarks>
    public static AtmosphereDesc Earth { get; } = new()
    {
        GroundRadius = 6_360_000,
        TopRadius = 6_460_000,
        RayleighScattering = new double3(5.802e-6, 13.558e-6, 33.1e-6),
        RayleighScaleHeight = 8_000,
        MieScattering = new double3(3.996e-6),
        MieAbsorption = new double3(0.444e-6),
        MieScaleHeight = 1_200,
        MiePhaseG = 0.8,
        AbsorberAbsorption = new double3(0.650e-6, 1.881e-6, 0.085e-6),
        AbsorberLayer = AbsorberLayer.EarthOzone,
        GroundAlbedo = new double3(0.3),
        SeaLevelDensity = 1.225,
        SeaLevelTemperature = 288.15,
        SpeedOfSound = 340.29,
    };

    /// <summary>An Atmosphere with nothing in it, for a body without air: a black sky, and light from the sun and the ground
    /// alone.</summary>
    /// <remarks>Its ground gives back 0.12 of the light, as the Moon's does [Moon's geometric albedo, 0.12]. Its top is as far up
    /// as Earth's, where nothing changes.</remarks>
    /// <param name="radius">The body's radius, in metres.</param>
    public static AtmosphereDesc Empty(double radius) => Earth with
    {
        GroundRadius = radius,
        TopRadius = radius + Earth.Thickness,
        RayleighScattering = default,
        MieScattering = default,
        MieAbsorption = default,
        AbsorberAbsorption = default,
        GroundAlbedo = new double3(0.12),
        SeaLevelDensity = 0,
    };

    /// <summary>Air density at <paramref name="altitude"/> metres above the ground, in kg/m³.</summary>
    /// <remarks>An isothermal column: <see cref="SeaLevelDensity"/> falling over <see cref="RayleighScaleHeight"/>. The same bits on every machine.</remarks>
    [Deterministic]
    public double Density(double altitude) => SeaLevelDensity * DetMath.Exp(-Math.Max(altitude, 0.0) / RayleighScaleHeight);
}

/// <summary>The shape of an absorbing layer such as Earth's ozone: a tent, 1 at its peak, falling to 0 a half-width above and below.</summary>
/// <param name="PeakAltitude">The altitude of the densest point, in metres.</param>
/// <param name="HalfWidth">The distance from the peak to where the density reaches 0, in metres.</param>
public readonly record struct AbsorberLayer(double PeakAltitude, double HalfWidth)
{
    /// <summary>Earth's ozone as Hillaire 2020 models it: peak at 25 km, gone below 10 km and above 40 km.</summary>
    public static AbsorberLayer EarthOzone => new(25_000, 15_000);

    /// <summary>The relative density at <paramref name="altitude"/> metres, 0 to 1.</summary>
    [Deterministic]
    public double Density(double altitude) => Math.Max(0.0, 1.0 - (Math.Abs(altitude - PeakAltitude) / HalfWidth));
}
