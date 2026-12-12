using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Atmospheres;

/// <summary>Derives an Atmosphere from a Recipe: physics gives every value a Recipe does not pin, and clamps keep the numbers sound.</summary>
/// <remarks>
/// <para>
/// Derivation is anchored at Earth: each value is Hillaire 2020's Earth value times physical ratios, so Earth's
/// Recipe gives <see cref="AtmosphereDesc.Earth"/> bit for bit. An isothermal ideal gas sets the heights
/// (<c>H ∝ T / (M g)</c>), the number density sets Rayleigh scattering (<c>n ∝ p / T</c>), and <c>Haze</c> and
/// <c>Absorber</c> keep their vertical optical depth relative to Earth's when heights change. The Mie scale height,
/// the absorber layer and the top follow the Rayleigh scale height, pinned or derived. Air density is
/// <c>p M / (R T)</c> and the speed of sound <c>√(γ R T / M)</c>.
/// </para>
/// <para>
/// Clamps (docs/research/atmosphere.md, section 2) guard the scattering tables against numbers they cannot
/// represent; they apply to pinned values too (ADR 0023) and are reported in <see cref="GeneratedAtmosphere.Clamped"/>.
/// The output allocates one <see cref="AtmosphereDesc"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var generator = new AtmosphereGenerator();
/// var atmosphere = generator.Generate(AtmosphereRecipe.Earth with { Gravity = 3.7 }, context);
/// double air = atmosphere.Density(altitude: 2_000);
/// </code>
/// </example>
[Deterministic]
public sealed class AtmosphereGenerator : Generator<AtmosphereRecipe, GeneratedAtmosphere>
{
    /// <summary>The smallest ground radius, in metres: 100 km.</summary>
    public const double MinGroundRadius = 100_000;

    /// <summary>The largest ground radius, in metres: a million km, past any gas giant.</summary>
    public const double MaxGroundRadius = 1e9;

    /// <summary>The thinnest Atmosphere, in metres.</summary>
    public const double MinThickness = 500;

    /// <summary>The thickest Atmosphere as a fraction of the ground radius.</summary>
    public const double MaxThicknessOfRadius = 0.1;

    /// <summary>The smallest scale height and absorber half-width, in metres.</summary>
    public const double MinScaleHeight = 100;

    /// <summary>The largest Mie phase g; nearer 1 the phase function is too sharp for the tables.</summary>
    public const double MaxMiePhaseG = 0.95;

    /// <summary>The largest vertical optical depth per channel, all species together (Earth's blue: 0.28).</summary>
    /// <remarks>Above it the multi-scattering approximation drifts in hue and the limb turns opaque (Hillaire 2020, figure 12).</remarks>
    public const double MaxVerticalOpticalDepth = 2;

    // Earth's air, the anchor of every ratio (US Standard Atmosphere 1976, sea level).
    private const double EarthPressure = 101_325;
    private const double EarthTemperature = 288.15;
    private const double EarthMolarMass = 0.0289644;
    private const double EarthGravity = 9.80665;
    private const double EarthAdiabaticIndex = 1.4;

    // The largest coefficient per metre and the largest relative amount before the optical-depth clamp.
    private const double MaxCoefficient = 1;
    private const double MaxAmount = 1e6;

    /// <inheritdoc/>
    public override string Id => "atmosphere";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override GeneratedAtmosphere Generate(in AtmosphereRecipe recipe, in GenContext context)
    {
        var earth = AtmosphereDesc.Earth;
        var clamped = AtmosphereClamps.None;

        // The Recipe's physics, made safe to divide by: NaN falls back to Earth.
        var groundRadius = Limit(recipe.GroundRadius, MinGroundRadius, MaxGroundRadius, earth.GroundRadius, AtmosphereClamps.GroundRadius, ref clamped);
        var gravity = Limit(recipe.Gravity, 1e-3, 1e4, EarthGravity, AtmosphereClamps.Physics, ref clamped);
        var pressure = Limit(recipe.SeaLevelPressure, 0, 1e9, EarthPressure, AtmosphereClamps.Physics, ref clamped);
        var temperature = Limit(recipe.SeaLevelTemperature, 1, 1e5, EarthTemperature, AtmosphereClamps.Physics, ref clamped);
        var molarMass = Limit(recipe.MolarMass, 1e-3, 1, EarthMolarMass, AtmosphereClamps.Physics, ref clamped);
        var adiabatic = Limit(recipe.AdiabaticIndex, 1, 2, EarthAdiabaticIndex, AtmosphereClamps.Physics, ref clamped);
        var scattering = Limit(recipe.ScatteringFactor, 0, MaxAmount, 1, AtmosphereClamps.Physics, ref clamped);
        var haze = Limit(recipe.Haze, 0, MaxAmount, 1, AtmosphereClamps.Physics, ref clamped);
        var absorber = Limit(recipe.Absorber, 0, MaxAmount, 1, AtmosphereClamps.Physics, ref clamped);

        // Ratios to Earth: exactly 1 for Earth's Recipe, so Earth's values come out unchanged.
        var heightRatio = temperature / EarthTemperature * (EarthMolarMass / molarMass) * (EarthGravity / gravity);
        var densityRatio = pressure / EarthPressure * (EarthTemperature / temperature);

        // Heights: pinned or derived, then clamped. The top follows the Rayleigh height; the rest fit under the top.
        var rayleighHeight = Pinned(recipe.RayleighScaleHeight, earth.RayleighScaleHeight * heightRatio, ref clamped);
        var thickness = Pinned(recipe.TopAltitude, rayleighHeight * (earth.Thickness / earth.RayleighScaleHeight), ref clamped);
        thickness = Limit(thickness, MinThickness, groundRadius * MaxThicknessOfRadius, MinThickness, AtmosphereClamps.Thickness, ref clamped);
        var topRadius = groundRadius + thickness;
        thickness = topRadius - groundRadius; // the thickness the radii hold, so every height below fits it exactly
        var maxHeight = thickness / 2;
        rayleighHeight = Limit(rayleighHeight, MinScaleHeight, maxHeight, MinScaleHeight, AtmosphereClamps.ScaleHeight, ref clamped);
        var mieHeight = Pinned(recipe.MieScaleHeight, rayleighHeight * earth.MieScaleHeight / earth.RayleighScaleHeight, ref clamped);
        mieHeight = Limit(mieHeight, MinScaleHeight, maxHeight, MinScaleHeight, AtmosphereClamps.ScaleHeight, ref clamped);
        var ozone = earth.AbsorberLayer;
        var layer = recipe.AbsorberLayer ?? new AbsorberLayer(
            rayleighHeight * ozone.PeakAltitude / earth.RayleighScaleHeight, rayleighHeight * ozone.HalfWidth / earth.RayleighScaleHeight);
        layer = new AbsorberLayer(
            Limit(layer.PeakAltitude, 0, thickness, 0, AtmosphereClamps.AbsorberLayer, ref clamped),
            Limit(layer.HalfWidth, MinScaleHeight, thickness, MinScaleHeight, AtmosphereClamps.AbsorberLayer, ref clamped));

        // Coefficients: pinned or derived, never negative or infinite.
        var rayleigh = Coefficients(recipe.RayleighScattering, Scale(earth.RayleighScattering, densityRatio * scattering), ref clamped);
        var mieAmount = haze * (earth.MieScaleHeight / mieHeight);
        var mieScattering = Coefficients(recipe.MieScattering, Scale(earth.MieScattering, mieAmount), ref clamped);
        var mieAbsorption = Coefficients(recipe.MieAbsorption, Scale(earth.MieAbsorption, mieAmount), ref clamped);
        var absorption = Coefficients(recipe.AbsorberAbsorption, Scale(earth.AbsorberAbsorption, absorber * (ozone.HalfWidth / layer.HalfWidth)), ref clamped);

        // Optical depth: at most MaxVerticalOpticalDepth per channel, every species scaled down together.
        var x = DepthScale(rayleigh.X * rayleighHeight, (mieScattering.X + mieAbsorption.X) * mieHeight, absorption.X * layer.HalfWidth, ref clamped);
        var y = DepthScale(rayleigh.Y * rayleighHeight, (mieScattering.Y + mieAbsorption.Y) * mieHeight, absorption.Y * layer.HalfWidth, ref clamped);
        var z = DepthScale(rayleigh.Z * rayleighHeight, (mieScattering.Z + mieAbsorption.Z) * mieHeight, absorption.Z * layer.HalfWidth, ref clamped);
        if (x != 1 || y != 1 || z != 1)
        {
            rayleigh = new double3(rayleigh.X * x, rayleigh.Y * y, rayleigh.Z * z);
            mieScattering = new double3(mieScattering.X * x, mieScattering.Y * y, mieScattering.Z * z);
            mieAbsorption = new double3(mieAbsorption.X * x, mieAbsorption.Y * y, mieAbsorption.Z * z);
            absorption = new double3(absorption.X * x, absorption.Y * y, absorption.Z * z);
        }

        var albedo = new double3(
            Limit(recipe.GroundAlbedo.X, 0, 1, earth.GroundAlbedo.X, AtmosphereClamps.GroundAlbedo, ref clamped),
            Limit(recipe.GroundAlbedo.Y, 0, 1, earth.GroundAlbedo.Y, AtmosphereClamps.GroundAlbedo, ref clamped),
            Limit(recipe.GroundAlbedo.Z, 0, 1, earth.GroundAlbedo.Z, AtmosphereClamps.GroundAlbedo, ref clamped));

        var desc = new AtmosphereDesc
        {
            GroundRadius = groundRadius,
            TopRadius = topRadius,
            RayleighScattering = rayleigh,
            RayleighScaleHeight = rayleighHeight,
            MieScattering = mieScattering,
            MieAbsorption = mieAbsorption,
            MieScaleHeight = mieHeight,
            MiePhaseG = Limit(recipe.MiePhaseG, 0, MaxMiePhaseG, earth.MiePhaseG, AtmosphereClamps.MiePhaseG, ref clamped),
            AbsorberAbsorption = absorption,
            AbsorberLayer = layer,
            GroundAlbedo = albedo,
            SeaLevelDensity = earth.SeaLevelDensity * densityRatio * (molarMass / EarthMolarMass),
            SeaLevelTemperature = temperature,
            SpeedOfSound = earth.SpeedOfSound * Math.Sqrt(adiabatic / EarthAdiabaticIndex * (temperature / EarthTemperature) * (EarthMolarMass / molarMass)),
        };

        return new GeneratedAtmosphere(desc, clamped);
    }

    // value within [min, max]; NaN becomes fallback. Each change is reported as flag.
    private static double Limit(double value, double min, double max, double fallback, AtmosphereClamps flag, ref AtmosphereClamps clamped)
    {
        if (double.IsNaN(value))
        {
            clamped |= flag | AtmosphereClamps.NotANumber;
            return Math.Clamp(fallback, min, max);
        }

        if (value < min || value > max)
        {
            clamped |= flag;
            return Math.Clamp(value, min, max);
        }

        return value;
    }

    // A pinned value wins; a NaN Pin falls back to the derived value.
    private static double Pinned(double? pin, double derived, ref AtmosphereClamps clamped)
    {
        if (pin is not { } value)
        {
            return derived;
        }

        if (double.IsNaN(value))
        {
            clamped |= AtmosphereClamps.NotANumber;
            return derived;
        }

        return value;
    }

    private static double3 Scale(double3 value, double factor) => new(value.X * factor, value.Y * factor, value.Z * factor);

    private static double3 Coefficients(double3? pin, double3 derived, ref AtmosphereClamps clamped)
    {
        var value = pin ?? derived;
        return new double3(
            Limit(value.X, 0, MaxCoefficient, 0, AtmosphereClamps.Coefficients, ref clamped),
            Limit(value.Y, 0, MaxCoefficient, 0, AtmosphereClamps.Coefficients, ref clamped),
            Limit(value.Z, 0, MaxCoefficient, 0, AtmosphereClamps.Coefficients, ref clamped));
    }

    // The factor that brings one channel's vertical optical depth down to MaxVerticalOpticalDepth, or 1.
    private static double DepthScale(double rayleigh, double mie, double absorber, ref AtmosphereClamps clamped)
    {
        var depth = rayleigh + mie + absorber;
        if (depth <= MaxVerticalOpticalDepth)
        {
            return 1;
        }

        clamped |= AtmosphereClamps.OpticalDepth;
        return MaxVerticalOpticalDepth / depth;
    }
}

/// <summary>Which values the Atmosphere Generator pulled back into range; <see cref="None"/> when the Recipe was used as stated.</summary>
[Flags]
public enum AtmosphereClamps
{
    /// <summary>Every value was used as stated.</summary>
    None = 0,

    /// <summary>The ground radius was outside 100 km to 10⁶ km.</summary>
    GroundRadius = 1 << 0,

    /// <summary>Gravity, pressure, temperature, molar mass, adiabatic index or a relative amount was out of range.</summary>
    Physics = 1 << 1,

    /// <summary>The thickness was outside 500 m to a tenth of the ground radius.</summary>
    Thickness = 1 << 2,

    /// <summary>A scale height was below 100 m or above half the thickness.</summary>
    ScaleHeight = 1 << 3,

    /// <summary>The absorber layer's peak was outside the Atmosphere or its half-width out of range.</summary>
    AbsorberLayer = 1 << 4,

    /// <summary>A scattering or absorption coefficient was negative or above 1 per metre.</summary>
    Coefficients = 1 << 5,

    /// <summary>A channel's vertical optical depth was above 2, so its coefficients were scaled down.</summary>
    OpticalDepth = 1 << 6,

    /// <summary>The Mie phase g was outside 0 to 0.95.</summary>
    MiePhaseG = 1 << 7,

    /// <summary>A ground albedo channel was outside 0 to 1.</summary>
    GroundAlbedo = 1 << 8,

    /// <summary>A value was NaN and fell back to Earth's or to the derived one.</summary>
    NotANumber = 1 << 9,
}

/// <summary>An Atmosphere the Atmosphere Generator derived: its description and which values were clamped.</summary>
public sealed class GeneratedAtmosphere : IAtmosphere
{
    internal GeneratedAtmosphere(AtmosphereDesc desc, AtmosphereClamps clamped)
    {
        Desc = desc;
        Clamped = clamped;
    }

    /// <inheritdoc/>
    public AtmosphereDesc Desc { get; }

    /// <summary>The values pulled back into range, for a Debug View or a strict Recipe check.</summary>
    public AtmosphereClamps Clamped { get; }

    /// <inheritdoc/>
    public double Density(double altitude) => Desc.Density(altitude);
}
