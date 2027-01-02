using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Atmospheres;

/// <summary>The input of the Atmosphere Generator: a body's air in physical terms, plus optional Pins for values physics would derive.</summary>
/// <remarks>
/// <para>
/// Every value defaults to Earth, so <see cref="Earth"/> is <c>new AtmosphereRecipe()</c> and gives Hillaire 2020's
/// Earth. Physical values are SI: metres, m/s², pascals, kelvin, kg/mol. <see cref="ScatteringFactor"/>,
/// <see cref="Haze"/> and <see cref="Absorber"/> are relative to Earth's air, aerosols and ozone.
/// </para>
/// <para>
/// A Pin (ADR 0023) states a value the Generator would otherwise derive: <c>null</c> derives it, any value wins over
/// physics. Clamps still apply to pinned values: they guard the numbers, not realism.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var thin = AtmosphereRecipe.Earth with { SeaLevelPressure = 60_000, Haze = 0.5, TopAltitude = 80_000 };
/// IAtmosphere atmosphere = new AtmosphereGenerator().Generate(thin, context);
/// </code>
/// </example>
public readonly record struct AtmosphereRecipe : IRecipe
{
    /// <summary>Creates Earth's Recipe; change it with <c>with</c>.</summary>
    public AtmosphereRecipe()
    {
    }

    /// <summary>Earth: US Standard Atmosphere air, Hillaire 2020's aerosols and ozone, ground albedo 0.3.</summary>
    public static AtmosphereRecipe Earth => new();

    /// <summary>The Seed, for parts later Versions derive at random, such as weather.</summary>
    public Seed Seed { get; init; }

    /// <summary>The radius altitudes start from, in metres: the Surface's own, wherever its sea stands.</summary>
    public double GroundRadius { get; init; } = 6_360_000;

    /// <summary>Gravity at sea level, in m/s².</summary>
    public double Gravity { get; init; } = 9.80665;

    /// <summary>Air pressure at sea level, in pascals.</summary>
    public double SeaLevelPressure { get; init; } = 101_325;

    /// <summary>Air temperature at sea level, in kelvin; the column is isothermal.</summary>
    public double SeaLevelTemperature { get; init; } = 288.15;

    /// <summary>The air's mean molar mass, in kg/mol (Earth 0.0289644, CO₂ 0.044).</summary>
    public double MolarMass { get; init; } = 0.0289644;

    /// <summary>The air's ratio of specific heats, for the speed of sound (diatomic 1.4, monatomic 5/3).</summary>
    public double AdiabaticIndex { get; init; } = 1.4;

    /// <summary>The Rayleigh cross-section per molecule relative to Earth's air (CO₂ about 2.5), same colour.</summary>
    public double ScatteringFactor { get; init; } = 1;

    /// <summary>The aerosols' vertical optical depth relative to Earth's: 0 clear, 1 Earth, more for haze.</summary>
    public double Haze { get; init; } = 1;

    /// <summary>The absorber's vertical optical depth relative to Earth's ozone.</summary>
    public double Absorber { get; init; } = 1;

    /// <summary>The Mie phase asymmetry g: 0 even, 0.8 Earth's haze, towards 1 a tight glow around the sun.</summary>
    public double MiePhaseG { get; init; } = 0.8;

    /// <summary>The ground's average diffuse reflectance per channel, 0 to 1.</summary>
    public double3 GroundAlbedo { get; init; } = new(0.3);

    /// <summary>Pin: the Atmosphere's thickness above the ground, in metres. Derived: 12.5 Rayleigh scale heights.</summary>
    public double? TopAltitude { get; init; }

    /// <summary>Pin: the Rayleigh scale height, in metres. Derived from gravity, temperature and molar mass.</summary>
    public double? RayleighScaleHeight { get; init; }

    /// <summary>Pin: the Mie scale height, in metres. Derived: 0.15 Rayleigh scale heights, as on Earth.</summary>
    public double? MieScaleHeight { get; init; }

    /// <summary>Pin: Rayleigh scattering at the ground, per metre and channel.</summary>
    public double3? RayleighScattering { get; init; }

    /// <summary>Pin: Mie scattering at the ground, per metre and channel.</summary>
    public double3? MieScattering { get; init; }

    /// <summary>Pin: Mie absorption at the ground, per metre and channel.</summary>
    public double3? MieAbsorption { get; init; }

    /// <summary>Pin: the absorber's absorption at its peak, per metre and channel.</summary>
    public double3? AbsorberAbsorption { get; init; }

    /// <summary>Pin: the absorber layer's shape. Derived: Earth's ozone, scaled with the Rayleigh scale height.</summary>
    public AbsorberLayer? AbsorberLayer { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(GroundRadius);
        writer.Write(Gravity);
        writer.Write(SeaLevelPressure);
        writer.Write(SeaLevelTemperature);
        writer.Write(MolarMass);
        writer.Write(AdiabaticIndex);
        writer.Write(ScatteringFactor);
        writer.Write(Haze);
        writer.Write(Absorber);
        writer.Write(MiePhaseG);
        RecipeValues.Write(ref writer, GroundAlbedo);
        writer.Write(TopAltitude);
        writer.Write(RayleighScaleHeight);
        writer.Write(MieScaleHeight);
        RecipeValues.Write(ref writer, RayleighScattering);
        RecipeValues.Write(ref writer, MieScattering);
        RecipeValues.Write(ref writer, MieAbsorption);
        RecipeValues.Write(ref writer, AbsorberAbsorption);
        writer.Write(AbsorberLayer.HasValue);
        if (AbsorberLayer is { } layer)
        {
            RecipeValues.Write(ref writer, layer);
        }
    }
}

/// <summary>Writes the Universe's Atmosphere and liquid values into a Recipe's canonical bytes.</summary>
internal static class RecipeValues
{
    // Holds the back-scatter a kind has unless it sets its own.
    private static readonly LiquidKind Clear = new() { Density = 1, Viscosity = 1, RefractiveIndex = 1, Absorption = default, FreezingPoint = 1 };

    public static void Write(ref RecipeWriter writer, double3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    public static void Write(ref RecipeWriter writer, double3? value)
    {
        writer.Write(value.HasValue);
        if (value is { } present)
        {
            Write(ref writer, present);
        }
    }

    public static void Write(ref RecipeWriter writer, LiquidKind? value)
    {
        writer.Write(value is not null);
        if (value is not null)
        {
            writer.Write(value.Density);
            writer.Write(value.Viscosity);
            writer.Write(value.RefractiveIndex);
            Write(ref writer, value.Absorption);
            writer.Write(value.FreezingPoint);

            // Named and only where set, so kinds made before it existed keep their keys.
            if (value.Backscatter != Clear.Backscatter)
            {
                writer.Write("backscatter");
                Write(ref writer, value.Backscatter);
            }

            if (value.BackscatterShare != Clear.BackscatterShare)
            {
                writer.Write("backscatter share");
                writer.Write(value.BackscatterShare);
            }
        }
    }

    public static void Write(ref RecipeWriter writer, AbsorberLayer value)
    {
        writer.Write(value.PeakAltitude);
        writer.Write(value.HalfWidth);
    }

    public static void Write(ref RecipeWriter writer, AtmosphereDesc value)
    {
        writer.Write(value.GroundRadius);
        writer.Write(value.TopRadius);
        Write(ref writer, value.RayleighScattering);
        writer.Write(value.RayleighScaleHeight);
        Write(ref writer, value.MieScattering);
        Write(ref writer, value.MieAbsorption);
        writer.Write(value.MieScaleHeight);
        writer.Write(value.MiePhaseG);
        Write(ref writer, value.AbsorberAbsorption);
        Write(ref writer, value.AbsorberLayer);
        Write(ref writer, value.GroundAlbedo);
        writer.Write(value.SeaLevelDensity);
        writer.Write(value.SeaLevelTemperature);
        writer.Write(value.SpeedOfSound);
    }
}
