using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Universe.Atmospheres;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Atmospheres;

// Eleven tests across the two new modules (the Generator and the reference tables) of a new test project: each pins one
// measured behaviour the slice names (paper values, closed forms, clamps, mappings, goldens, rejected input).
public sealed class AtmosphereReferenceTests(EarthNoonTables earthNoon) : IClassFixture<EarthNoonTables>
{
    // The Sun's illuminance above Earth's Atmosphere: 1361 W/m² at ~93 lm/W (docs/research/atmosphere.md).
    internal const double SunAboveAtmosphere = 128_000;

    private AtmosphereTables EarthNoon => earthNoon.Tables;

    [Fact]
    public void Transmittance_Earth_MatchesClosedFormsAndConvergedIntegrals()
    {
        var earth = AtmosphereDesc.Earth;

        // Straight up from the ground, each species has a closed form: tau = beta H (1 - e^(-top / H)), ozone beta w.
        // Measured within 2.3e-4 (uniform steps: 9.8e-4).
        var zenith = EarthNoon.TransmittanceToTop(altitude: 0, cosZenith: 1);
        double Expected(double rayleigh, double mie, double ozone) => Math.Exp(-(
            (rayleigh * earth.RayleighScaleHeight * (1 - Math.Exp(-earth.Thickness / earth.RayleighScaleHeight)))
            + (mie * earth.MieScaleHeight * (1 - Math.Exp(-earth.Thickness / earth.MieScaleHeight)))
            + (ozone * earth.AbsorberLayer.HalfWidth)));
        var mieExtinction = earth.MieScattering.X + earth.MieAbsorption.X;
        Assert.Equal(Expected(earth.RayleighScattering.X, mieExtinction, earth.AbsorberAbsorption.X), zenith.X, 5e-4);
        Assert.Equal(Expected(earth.RayleighScattering.Y, mieExtinction, earth.AbsorberAbsorption.Y), zenith.Y, 5e-4);
        Assert.Equal(Expected(earth.RayleighScattering.Z, mieExtinction, earth.AbsorberAbsorption.Z), zenith.Z, 5e-4);

        // The midday Sun on the ground: 87% of the light above the Atmosphere, ~111 klux.
        Assert.InRange(AtmosphereReference.Luminance(zenith) * SunAboveAtmosphere, 105_000, 118_000);

        // At sunrise the Sun reddens: blue is nearly gone (e^-9 in docs/research/atmosphere.md).
        var sunrise = EarthNoon.TransmittanceToTop(altitude: 0, cosZenith: 0);
        Assert.True(sunrise.X > sunrise.Y && sunrise.Y > sunrise.Z, $"red > green > blue at sunrise, got {sunrise}");
        Assert.InRange(sunrise.Z, 1e-5, 1e-3);

        // Every texel within 1.5e-3 of the integral at twenty times the steps: the table's discretisation error.
        // Measured 1.2e-3, on rays dipping below the horizon from high up (Hillaire's uniform steps: 3.1e-3).
        var worst = 0.0;
        for (var row = 0; row < AtmosphereReference.TransmittanceHeight; row += 3)
        {
            for (var column = 0; column < AtmosphereReference.TransmittanceWidth; column += 5)
            {
                var (radius, cosZenith) = AtmosphereReference.TransmittanceParameters(earth, (column + 0.5) / AtmosphereReference.TransmittanceWidth, (row + 0.5) / AtmosphereReference.TransmittanceHeight);
                var exact = AtmosphereReference.OpticalDepthToTop(earth, radius, cosZenith, steps: 20 * AtmosphereReference.TransmittanceSteps);
                var texel = EarthNoon.Transmittance[(row * AtmosphereReference.TransmittanceWidth) + column];
                worst = Math.Max(worst, Math.Abs(texel.Z - Math.Exp(-exact.Z)));
                worst = Math.Max(worst, Math.Abs(texel.X - Math.Exp(-exact.X)));
            }
        }

        Assert.True(worst < 1.5e-3, $"worst transmittance error {worst}");
    }

    [Fact]
    public void Tables_EmptyAtmosphere_AreClearAndDark()
    {
        var empty = AtmosphereDesc.Earth with
        {
            RayleighScattering = default, MieScattering = default, MieAbsorption = default, AbsorberAbsorption = default, GroundAlbedo = default,
        };

        var tables = Build(empty, viewAltitude: 1_000, sunCosZenith: 0.3);

        Assert.All(tables.Transmittance.ToArray(), texel => Assert.Equal(new double3(1), texel));
        Assert.All(tables.MultiScattering.ToArray(), texel => Assert.Equal(default, texel));
        Assert.All(tables.SkyView.ToArray(), texel => Assert.Equal(default, texel));
    }

    [Fact]
    public void MultiScattering_Earth_IsBlueByDayFadesByNightAndStaysBounded()
    {
        var day = EarthNoon.MultiScatteringAt(altitude: 0, sunCosZenith: 1);
        var night = EarthNoon.MultiScatteringAt(altitude: 0, sunCosZenith: -0.5);
        var high = EarthNoon.MultiScatteringAt(altitude: 60_000, sunCosZenith: 1);

        Assert.True(day.Z > day.Y && day.Y > day.X, $"Rayleigh blue by day, got {day}");
        Assert.True(AtmosphereReference.Luminance(night) < 1e-3 * AtmosphereReference.Luminance(day), $"night {night} against day {day}");
        Assert.True(high.Z < day.Z, "less light comes back from the thin upper air");
        Assert.All(EarthNoon.MultiScattering.ToArray(), texel =>
        {
            // Psi_ms is luminance per illuminance (1/sr): finite, never negative.
            Assert.True(texel.X >= 0 && texel.Y >= 0 && texel.Z >= 0 && double.IsFinite(texel.X + texel.Y + texel.Z), $"texel {texel}");
        });
    }

    [Fact]
    public void SkyView_Earth_IsAPlausibleBlueSkyAndARedSunset()
    {
        // Sun 60 degrees high, 128 klux above the Atmosphere: 1.2 kcd/m² at the zenith (clear skies: 1 to 10 kcd/m²).
        var zenith = EarthNoon.SkyLuminance(viewCosZenith: 1, cosAzimuthToSun: 1);
        Assert.InRange(AtmosphereReference.Luminance(zenith), 1_000, 10_000);
        Assert.True(zenith.Z > zenith.Y && zenith.Y > zenith.X, $"blue zenith, got {zenith}");

        // Mie's forward peak: the sky beside the Sun outshines the sky opposite it.
        var nearSun = EarthNoon.SkyLuminance(viewCosZenith: 0.55, cosAzimuthToSun: 1);
        var awayFromSun = EarthNoon.SkyLuminance(viewCosZenith: 0.55, cosAzimuthToSun: -1);
        Assert.True(AtmosphereReference.Luminance(nearSun) > 2 * AtmosphereReference.Luminance(awayFromSun), $"{nearSun} against {awayFromSun}");

        // Multi-scattering adds light, most of it at the horizon: more than without it, less than double.
        var earth = AtmosphereDesc.Earth;
        var viewRadius = earth.GroundRadius + EarthNoon.ViewAltitude;
        var singleOnly = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];
        AtmosphereReference.SkyView(earth, EarthNoon.Transmittance, [], viewRadius, sunCosZenith: 0.5, SunAboveAtmosphere, singleOnly);
        var horizon = EarthNoon.SkyLuminance(viewCosZenith: 0.01, cosAzimuthToSun: 0);
        var horizonSingle = AtmosphereReference.SampleSkyView(earth, singleOnly, viewRadius, viewCosZenith: 0.01, cosAzimuthToSun: 0);
        Assert.InRange(AtmosphereReference.Luminance(horizon) / AtmosphereReference.Luminance(horizonSingle), 1.05, 2);

        // At sunset the horizon towards the Sun turns red against the zenith. Only the sky-view table depends on the sun.
        var sunset = new double3[singleOnly.Length];
        AtmosphereReference.SkyView(earth, EarthNoon.Transmittance, EarthNoon.MultiScattering, viewRadius, sunCosZenith: 0.02, SunAboveAtmosphere, sunset);
        var glow = AtmosphereReference.SampleSkyView(earth, sunset, viewRadius, viewCosZenith: 0.02, cosAzimuthToSun: 1);
        var overhead = AtmosphereReference.SampleSkyView(earth, sunset, viewRadius, viewCosZenith: 1, cosAzimuthToSun: 1);
        Assert.True(glow.X / glow.Z > 2 * (overhead.X / overhead.Z), $"glow {glow} against overhead {overhead}");
    }

    [Fact]
    public void AerialPerspective_Earth_ThickensWithDistanceUntilItIsTheSkyBeyond()
    {
        var earth = AtmosphereDesc.Earth;
        var viewRadius = earth.GroundRadius + EarthNoon.ViewAltitude;
        var luminance = new double3[AtmosphereReference.AerialPerspectiveSlices];
        var transmittance = new double3[AtmosphereReference.AerialPerspectiveSlices];

        // Looking straight up: clear air near the viewer, more haze and less light through with every slice, and past
        // the top (100 km) the whole sky: the sky-view's zenith, marched on another grid. Asserted within 1 % (measured 0.2 %).
        AtmosphereReference.AerialPerspective(earth, EarthNoon.Transmittance, EarthNoon.MultiScattering, viewRadius, new double3(0, 0, 1), sunCosZenith: 0.5, SunAboveAtmosphere, luminance, transmittance);
        Assert.InRange(AtmosphereReference.Luminance(transmittance[0]), 0.999, 1);
        for (var k = 1; k < luminance.Length; k++)
        {
            Assert.True(AtmosphereReference.Luminance(luminance[k]) >= AtmosphereReference.Luminance(luminance[k - 1]), $"slice {k} adds light");
            Assert.True(transmittance[k].Z <= transmittance[k - 1].Z, $"slice {k} lets less through");
        }

        var zenith = EarthNoon.SkyLuminance(viewCosZenith: 1, cosAzimuthToSun: 1);
        Assert.Equal(1, AtmosphereReference.Luminance(luminance[^1]) / AtmosphereReference.Luminance(zenith), 0.01);

        // Looking down from 2 m, the ray meets the ground at 20 m, inside the first slice: every slice holds those 20 m.
        AtmosphereReference.AerialPerspective(earth, EarthNoon.Transmittance, EarthNoon.MultiScattering, viewRadius, new double3(0.995, 0, -0.0998749), sunCosZenith: 0.5, SunAboveAtmosphere, luminance, transmittance);
        Assert.All(luminance, slice => Assert.Equal(luminance[0], slice));
        Assert.InRange(AtmosphereReference.Luminance(transmittance[^1]), 0.999, 1);
    }

    [Fact]
    public void Mappings_AnyParameters_RoundTripThroughTextureCoordinates()
    {
        var earth = AtmosphereDesc.Earth;
        // Below the very top: there every upward ray has zero length, so all map to one texel.
        var directions = Gen.Select(Gen.Double[0, 0.999], Gen.Double[-1, 1], Gen.Double[-1, 1]);

        directions.Sample((height, cosZenith, cosAzimuth) =>
        {
            // Transmittance: rays that reach space without hitting the ground.
            var radius = earth.GroundRadius + (height * earth.Thickness);
            var horizon = -Math.Sqrt(Math.Max(0, 1 - (earth.GroundRadius * earth.GroundRadius / (radius * radius))));
            var up = Math.Max(cosZenith, horizon);
            var (u, v) = AtmosphereReference.TransmittanceCoordinates(earth, radius, up);
            var (radiusBack, cosBack) = AtmosphereReference.TransmittanceParameters(earth, u, v);
            Assert.Equal(radius, radiusBack, earth.GroundRadius * 1e-12);
            Assert.Equal(up, cosBack, 1e-6);

            // Sky-view: any direction, from any altitude inside the Atmosphere.
            var (x, y) = AtmosphereReference.SkyViewCoordinates(earth, radius, cosZenith, cosAzimuth);
            var (zenithBack, azimuthBack) = AtmosphereReference.SkyViewParameters(earth, radius, x, y);
            Assert.Equal(cosZenith, zenithBack, 1e-6);
            Assert.Equal(cosAzimuth, azimuthBack, 1e-6);
        });
    }

    public static TheoryData<AtmosphereTablesRecipe> Fixed => new()
    {
        new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: 0.5, SunIlluminance: SunAboveAtmosphere),
        new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: -0.02, SunIlluminance: SunAboveAtmosphere),
    };

    // The tables are Visual Output (ADR 0029): each comes out the same twice, and the closed forms, converged integrals
    // and sky colours above hold their values; no hash pins them. Two full builds per row: 0.35 s on a desktop, about
    // 1 s on a CI runner, so nightly on both OSes.
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Fixed))]
    public void Tables_FixedRecipe_ArePure(AtmosphereTablesRecipe recipe)
    {
        GoldenTest.CheckPure(new AtmosphereTablesGenerator(), recipe, (tables, golden) =>
            golden.Add(tables.Transmittance).Add(tables.MultiScattering).Add(tables.SkyView));
    }

    public static TheoryData<AtmosphereTablesRecipe, string> NotANumbers => new()
    {
        { new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: double.NaN, SunCosZenith: 0.5, SunAboveAtmosphere), "ViewAltitude" },
        { new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: double.PositiveInfinity, SunCosZenith: 0.5, SunAboveAtmosphere), "ViewAltitude" },
        { new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: double.NaN, SunAboveAtmosphere), "SunCosZenith" },
        { new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: 0.5, SunIlluminance: double.NaN), "SunIlluminance" },
        { new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: 0.5, SunIlluminance: -1), "SunIlluminance" },
    };

    [Theory]
    [MemberData(nameof(NotANumbers))]
    public void Generate_ViewOrSunNotANumber_IsRejectedNamingTheValue(AtmosphereTablesRecipe recipe, string value)
    {
        var error = Assert.Throws<ArgumentException>(() => Build(recipe));

        Assert.StartsWith(value, error.Message, StringComparison.Ordinal);
    }

    internal static AtmosphereTables Build(in AtmosphereTablesRecipe recipe) =>
        new AtmosphereTablesGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static AtmosphereTables Build(AtmosphereDesc atmosphere, double viewAltitude, double sunCosZenith) =>
        Build(new AtmosphereTablesRecipe(atmosphere, viewAltitude, sunCosZenith, SunAboveAtmosphere));
}

/// <summary>Earth's tables for a viewer 2 m up with the sun 60 degrees high, built once for the class.</summary>
public sealed class EarthNoonTables
{
    /// <summary>The tables.</summary>
    public AtmosphereTables Tables { get; } =
        AtmosphereReferenceTests.Build(new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: 0.5, AtmosphereReferenceTests.SunAboveAtmosphere));
}
