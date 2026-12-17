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
/// represent, not against looking unreal; they apply to Pins too (ADR 0023) and are reported in
/// <see cref="GeneratedAtmosphere.Clamped"/> and <see cref="GeneratedAtmosphere.ClampedPins"/>. The output allocates one
/// <see cref="AtmosphereDesc"/> and one <see cref="GeneratedAtmosphere"/>.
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
    /// <remarks>
    /// Above it the multi-scattering approximation breaks down: orders 2 and up assume an isotropic phase and sum as a
    /// geometric series, and dense media drift in hue (Hillaire 2020, figure 12). The clamp scales pinned coefficients
    /// as well as derived ones.
    /// </remarks>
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
        var report = default(Report);

        // The Recipe's physics, made safe to divide by: NaN falls back to Earth.
        var groundRadius = report.Limit(recipe.GroundRadius, MinGroundRadius, MaxGroundRadius, earth.GroundRadius, AtmosphereClamps.GroundRadius);
        var gravity = report.Limit(recipe.Gravity, 1e-3, 1e4, EarthGravity, AtmosphereClamps.Gravity);
        var pressure = report.Limit(recipe.SeaLevelPressure, 0, 1e9, EarthPressure, AtmosphereClamps.SeaLevelPressure);
        var temperature = report.Limit(recipe.SeaLevelTemperature, 1, 1e5, EarthTemperature, AtmosphereClamps.SeaLevelTemperature);
        var molarMass = report.Limit(recipe.MolarMass, 1e-3, 1, EarthMolarMass, AtmosphereClamps.MolarMass);
        var adiabatic = report.Limit(recipe.AdiabaticIndex, 1, 2, EarthAdiabaticIndex, AtmosphereClamps.AdiabaticIndex);
        var scattering = report.Limit(recipe.ScatteringFactor, 0, MaxAmount, 1, AtmosphereClamps.ScatteringFactor);
        var haze = report.Limit(recipe.Haze, 0, MaxAmount, 1, AtmosphereClamps.Haze);
        var absorber = report.Limit(recipe.Absorber, 0, MaxAmount, 1, AtmosphereClamps.Absorber);

        // Ratios to Earth: exactly 1 for Earth's Recipe, so Earth's values come out unchanged.
        var heightRatio = temperature / EarthTemperature * (EarthMolarMass / molarMass) * (EarthGravity / gravity);
        var densityRatio = pressure / EarthPressure * (EarthTemperature / temperature);

        // Heights: pinned or derived, then clamped. The top follows the Rayleigh height; the rest fit under the top.
        var rayleighPinned = recipe.RayleighScaleHeight.HasValue;
        var rayleighHeight = report.Pinned(recipe.RayleighScaleHeight, earth.RayleighScaleHeight * heightRatio, AtmosphereClamps.RayleighScaleHeight);
        var thickness = report.Pinned(recipe.TopAltitude, rayleighHeight * (earth.Thickness / earth.RayleighScaleHeight), AtmosphereClamps.Thickness);
        thickness = report.Limit(thickness, MinThickness, groundRadius * MaxThicknessOfRadius, MinThickness, AtmosphereClamps.Thickness, recipe.TopAltitude.HasValue);
        var topRadius = groundRadius + thickness;
        thickness = topRadius - groundRadius; // the thickness the radii hold, so every height below fits it exactly
        var maxHeight = thickness / 2;
        rayleighHeight = report.Limit(rayleighHeight, MinScaleHeight, maxHeight, MinScaleHeight, AtmosphereClamps.RayleighScaleHeight, rayleighPinned);
        var mieHeight = report.Pinned(recipe.MieScaleHeight, rayleighHeight * earth.MieScaleHeight / earth.RayleighScaleHeight, AtmosphereClamps.MieScaleHeight);
        mieHeight = report.Limit(mieHeight, MinScaleHeight, maxHeight, MinScaleHeight, AtmosphereClamps.MieScaleHeight, recipe.MieScaleHeight.HasValue);
        var ozone = earth.AbsorberLayer;
        var layerPinned = recipe.AbsorberLayer.HasValue;
        var layer = recipe.AbsorberLayer ?? new AbsorberLayer(
            rayleighHeight * ozone.PeakAltitude / earth.RayleighScaleHeight, rayleighHeight * ozone.HalfWidth / earth.RayleighScaleHeight);
        layer = new AbsorberLayer(
            report.Limit(layer.PeakAltitude, 0, thickness, 0, AtmosphereClamps.AbsorberLayer, layerPinned),
            report.Limit(layer.HalfWidth, MinScaleHeight, thickness, MinScaleHeight, AtmosphereClamps.AbsorberLayer, layerPinned));

        // Coefficients: pinned or derived, never negative or infinite.
        var rayleigh = report.Coefficients(recipe.RayleighScattering, Scale(earth.RayleighScattering, densityRatio * scattering), AtmosphereClamps.RayleighScattering);
        var mieAmount = haze * (earth.MieScaleHeight / mieHeight);
        var mieScattering = report.Coefficients(recipe.MieScattering, Scale(earth.MieScattering, mieAmount), AtmosphereClamps.MieScattering);
        var mieAbsorption = report.Coefficients(recipe.MieAbsorption, Scale(earth.MieAbsorption, mieAmount), AtmosphereClamps.MieAbsorption);
        var absorption = report.Coefficients(
            recipe.AbsorberAbsorption, Scale(earth.AbsorberAbsorption, absorber * (ozone.HalfWidth / layer.HalfWidth)), AtmosphereClamps.AbsorberAbsorption);

        // Optical depth: at most MaxVerticalOpticalDepth per channel, every species, pinned or derived, scaled down together.
        var x = DepthScale(rayleigh.X * rayleighHeight, (mieScattering.X + mieAbsorption.X) * mieHeight, absorption.X * layer.HalfWidth);
        var y = DepthScale(rayleigh.Y * rayleighHeight, (mieScattering.Y + mieAbsorption.Y) * mieHeight, absorption.Y * layer.HalfWidth);
        var z = DepthScale(rayleigh.Z * rayleighHeight, (mieScattering.Z + mieAbsorption.Z) * mieHeight, absorption.Z * layer.HalfWidth);
        if (x != 1 || y != 1 || z != 1)
        {
            report.Add(AtmosphereClamps.OpticalDepth, pinned: false);
            rayleigh = report.ScaleDepth(rayleigh, x, y, z, AtmosphereClamps.RayleighScattering, recipe.RayleighScattering.HasValue);
            mieScattering = report.ScaleDepth(mieScattering, x, y, z, AtmosphereClamps.MieScattering, recipe.MieScattering.HasValue);
            mieAbsorption = report.ScaleDepth(mieAbsorption, x, y, z, AtmosphereClamps.MieAbsorption, recipe.MieAbsorption.HasValue);
            absorption = report.ScaleDepth(absorption, x, y, z, AtmosphereClamps.AbsorberAbsorption, recipe.AbsorberAbsorption.HasValue);
        }

        var albedo = new double3(
            report.Limit(recipe.GroundAlbedo.X, 0, 1, earth.GroundAlbedo.X, AtmosphereClamps.GroundAlbedo),
            report.Limit(recipe.GroundAlbedo.Y, 0, 1, earth.GroundAlbedo.Y, AtmosphereClamps.GroundAlbedo),
            report.Limit(recipe.GroundAlbedo.Z, 0, 1, earth.GroundAlbedo.Z, AtmosphereClamps.GroundAlbedo));

        var desc = new AtmosphereDesc
        {
            GroundRadius = groundRadius,
            TopRadius = topRadius,
            RayleighScattering = rayleigh,
            RayleighScaleHeight = rayleighHeight,
            MieScattering = mieScattering,
            MieAbsorption = mieAbsorption,
            MieScaleHeight = mieHeight,
            MiePhaseG = report.Limit(recipe.MiePhaseG, 0, MaxMiePhaseG, earth.MiePhaseG, AtmosphereClamps.MiePhaseG),
            AbsorberAbsorption = absorption,
            AbsorberLayer = layer,
            GroundAlbedo = albedo,
            SeaLevelDensity = earth.SeaLevelDensity * densityRatio * (molarMass / EarthMolarMass),
            SeaLevelTemperature = temperature,
            SpeedOfSound = earth.SpeedOfSound * Math.Sqrt(adiabatic / EarthAdiabaticIndex * (temperature / EarthTemperature) * (EarthMolarMass / molarMass)),
        };

        return new GeneratedAtmosphere(desc, report.Clamped, report.ClampedPins);
    }

    private static double3 Scale(double3 value, double factor) => new(value.X * factor, value.Y * factor, value.Z * factor);

    // The factor that brings one channel's vertical optical depth down to MaxVerticalOpticalDepth, or 1.
    private static double DepthScale(double rayleigh, double mie, double absorber)
    {
        var depth = rayleigh + mie + absorber;
        return depth <= MaxVerticalOpticalDepth ? 1 : MaxVerticalOpticalDepth / depth;
    }

    // Collects which values were clamped, and which of those were Pins.
    private struct Report
    {
        public AtmosphereClamps Clamped;
        public AtmosphereClamps ClampedPins;

        public void Add(AtmosphereClamps flag, bool pinned)
        {
            Clamped |= flag;
            if (pinned)
            {
                ClampedPins |= flag;
            }
        }

        // value within [min, max]; NaN becomes fallback.
        public double Limit(double value, double min, double max, double fallback, AtmosphereClamps flag, bool pinned = false)
        {
            if (double.IsNaN(value))
            {
                Add(flag | AtmosphereClamps.NotANumber, pinned);
                return Math.Clamp(fallback, min, max);
            }

            if (value < min || value > max)
            {
                Add(flag, pinned);
                return Math.Clamp(value, min, max);
            }

            return value;
        }

        // A pinned value wins; a NaN Pin falls back to the derived value.
        public double Pinned(double? pin, double derived, AtmosphereClamps flag)
        {
            if (pin is not { } value)
            {
                return derived;
            }

            if (double.IsNaN(value))
            {
                Add(flag | AtmosphereClamps.NotANumber, pinned: true);
                return derived;
            }

            return value;
        }

        public double3 Coefficients(double3? pin, double3 derived, AtmosphereClamps flag)
        {
            var value = pin ?? derived;
            var pinned = pin.HasValue;
            return new double3(
                Limit(value.X, 0, MaxCoefficient, 0, flag, pinned),
                Limit(value.Y, 0, MaxCoefficient, 0, flag, pinned),
                Limit(value.Z, 0, MaxCoefficient, 0, flag, pinned));
        }

        public double3 ScaleDepth(double3 value, double x, double y, double z, AtmosphereClamps flag, bool pinned)
        {
            var scaled = new double3(value.X * x, value.Y * y, value.Z * z);
            if (scaled != value)
            {
                Add(flag, pinned);
            }

            return scaled;
        }
    }
}

/// <summary>Which values the Atmosphere Generator pulled back into range; <see cref="None"/> when the Recipe was used as stated.</summary>
/// <remarks>
/// A flag names one value of the Recipe or of the <see cref="AtmosphereDesc"/>. <see cref="GeneratedAtmosphere.ClampedPins"/>
/// holds the same flags for the values that were Pins, so a Debug View can say whether physics or a Pin went out of range.
/// </remarks>
[Flags]
public enum AtmosphereClamps
{
    /// <summary>Every value was used as stated.</summary>
    None = 0,

    /// <summary>The ground radius was outside 100 km to 10⁶ km.</summary>
    GroundRadius = 1 << 0,

    /// <summary>Gravity was outside 0.001 to 10⁴ m/s².</summary>
    Gravity = 1 << 1,

    /// <summary>The sea-level pressure was outside 0 to 10⁹ Pa.</summary>
    SeaLevelPressure = 1 << 2,

    /// <summary>The sea-level temperature was outside 1 to 10⁵ K.</summary>
    SeaLevelTemperature = 1 << 3,

    /// <summary>The molar mass was outside 0.001 to 1 kg/mol.</summary>
    MolarMass = 1 << 4,

    /// <summary>The adiabatic index was outside 1 to 2.</summary>
    AdiabaticIndex = 1 << 5,

    /// <summary>The scattering factor was outside 0 to 10⁶.</summary>
    ScatteringFactor = 1 << 6,

    /// <summary>The haze was outside 0 to 10⁶.</summary>
    Haze = 1 << 7,

    /// <summary>The absorber amount was outside 0 to 10⁶.</summary>
    Absorber = 1 << 8,

    /// <summary>The thickness was outside 500 m to a tenth of the ground radius.</summary>
    Thickness = 1 << 9,

    /// <summary>The Rayleigh scale height was below 100 m or above half the thickness.</summary>
    RayleighScaleHeight = 1 << 10,

    /// <summary>The Mie scale height was below 100 m or above half the thickness.</summary>
    MieScaleHeight = 1 << 11,

    /// <summary>The absorber layer's peak was outside the Atmosphere or its half-width out of range.</summary>
    AbsorberLayer = 1 << 12,

    /// <summary>Rayleigh scattering was negative, above 1 per metre, or scaled for <see cref="OpticalDepth"/>.</summary>
    RayleighScattering = 1 << 13,

    /// <summary>Mie scattering was negative, above 1 per metre, or scaled for <see cref="OpticalDepth"/>.</summary>
    MieScattering = 1 << 14,

    /// <summary>Mie absorption was negative, above 1 per metre, or scaled for <see cref="OpticalDepth"/>.</summary>
    MieAbsorption = 1 << 15,

    /// <summary>The absorber's absorption was negative, above 1 per metre, or scaled for <see cref="OpticalDepth"/>.</summary>
    AbsorberAbsorption = 1 << 16,

    /// <summary>A channel's vertical optical depth was above 2, so its coefficients, pinned or not, were scaled down.</summary>
    OpticalDepth = 1 << 17,

    /// <summary>The Mie phase g was outside 0 to 0.95.</summary>
    MiePhaseG = 1 << 18,

    /// <summary>A ground albedo channel was outside 0 to 1.</summary>
    GroundAlbedo = 1 << 19,

    /// <summary>A value was NaN and fell back to Earth's or to the derived one.</summary>
    NotANumber = 1 << 20,
}

/// <summary>An Atmosphere the Atmosphere Generator derived: its description and which values were clamped.</summary>
[GameplayOutput]
public sealed class GeneratedAtmosphere : IAtmosphere
{
    internal GeneratedAtmosphere(AtmosphereDesc desc, AtmosphereClamps clamped, AtmosphereClamps clampedPins)
    {
        Desc = desc;
        Clamped = clamped;
        ClampedPins = clampedPins;
    }

    /// <inheritdoc/>
    public AtmosphereDesc Desc { get; }

    /// <summary>The values pulled back into range, for a Debug View or a strict Recipe check.</summary>
    public AtmosphereClamps Clamped { get; }

    /// <summary>The flags of <see cref="Clamped"/> whose value was a Pin rather than derived.</summary>
    public AtmosphereClamps ClampedPins { get; }

    /// <inheritdoc/>
    public double Density(double altitude) => Desc.Density(altitude);
}
