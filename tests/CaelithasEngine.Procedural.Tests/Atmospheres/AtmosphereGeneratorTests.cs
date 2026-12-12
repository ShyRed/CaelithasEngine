using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Universe.Atmospheres;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Atmospheres;

public sealed class AtmosphereGeneratorTests
{
    private const double EarthGravity = 9.80665;

    public static TheoryData<string, AtmosphereRecipe, Func<AtmosphereDesc, double>, double> Derivations => new()
    {
        // Earth's Recipe gives Hillaire 2020's Table 1 bit for bit: derivation is anchored there.
        { "Earth Rayleigh blue", AtmosphereRecipe.Earth, d => d.RayleighScattering.Z, 33.1e-6 },
        { "Earth top", AtmosphereRecipe.Earth, d => d.TopRadius, 6_460_000 },
        { "Earth Mie absorption", AtmosphereRecipe.Earth, d => d.MieAbsorption.Y, 0.444e-6 },
        { "Earth ozone green", AtmosphereRecipe.Earth, d => d.AbsorberAbsorption.Y, 1.881e-6 },
        // An ideal gas: half the gravity doubles every height, and the column's optical depth with it.
        { "half gravity, scale height", AtmosphereRecipe.Earth with { Gravity = EarthGravity / 2 }, d => d.RayleighScaleHeight, 16_000 },
        { "half gravity, ozone peak", AtmosphereRecipe.Earth with { Gravity = EarthGravity / 2 }, d => d.AbsorberLayer.PeakAltitude, 50_000 },
        { "half gravity, Rayleigh depth", AtmosphereRecipe.Earth with { Gravity = EarthGravity / 2 }, d => d.RayleighScattering.Y * d.RayleighScaleHeight, 2 * 13.558e-6 * 8_000 },
        { "hotter air, density", AtmosphereRecipe.Earth with { SeaLevelTemperature = 2 * 288.15 }, d => d.SeaLevelDensity, 1.225 / 2 },
        { "hotter air, sound", AtmosphereRecipe.Earth with { SeaLevelTemperature = 4 * 288.15 }, d => d.SpeedOfSound, 2 * 340.29 },
        { "twice the haze", AtmosphereRecipe.Earth with { Haze = 2 }, d => d.MieScattering.X * d.MieScaleHeight, 2 * 3.996e-6 * 1_200 },
        // Pins win (ADR 0023): the value comes out as stated, and nothing derived replaces it.
        { "pinned scale height", AtmosphereRecipe.Earth with { Gravity = 3, RayleighScaleHeight = 6_000 }, d => d.RayleighScaleHeight, 6_000 },
        { "pinned top", AtmosphereRecipe.Earth with { TopAltitude = 60_000 }, d => d.TopRadius, 6_420_000 },
        { "pinned Mie", AtmosphereRecipe.Earth with { MieScattering = new double3(1e-5, 2e-5, 3e-5) }, d => d.MieScattering.Z, 3e-5 },
        { "pinned absorber", AtmosphereRecipe.Earth with { AbsorberLayer = new AbsorberLayer(30_000, 5_000) }, d => d.AbsorberLayer.HalfWidth, 5_000 },
        // Clamps guard numbers, not realism: a top of 1 m and a g of 1 are pulled back into range.
        { "clamped top", AtmosphereRecipe.Earth with { TopAltitude = 1 }, d => d.Thickness, 500 },
        { "clamped g", AtmosphereRecipe.Earth with { MiePhaseG = 1 }, d => d.MiePhaseG, 0.95 },
    };

    [Theory]
    [MemberData(nameof(Derivations))]
    public void Generate_Recipe_DerivesEachValueLikeAnIdealGasUnlessPinned(string row, AtmosphereRecipe recipe, Func<AtmosphereDesc, double> select, double expected)
    {
        var atmosphere = Generate(recipe);

        Assert.True(Math.Abs(select(atmosphere.Desc) - expected) <= Math.Abs(expected) * 1e-12, $"{row}: expected {expected}, got {select(atmosphere.Desc)}");
        if (recipe == AtmosphereRecipe.Earth)
        {
            Assert.Equal(AtmosphereDesc.Earth, atmosphere.Desc);
            Assert.Equal(AtmosphereClamps.None, atmosphere.Clamped);
        }
    }

    [Fact]
    public void Generate_AnyRecipeWithAnyPins_KeepsEveryValueInRange()
    {
        // Any double, NaN and infinities included, for every physical value and every Pin.
        var anyDouble = Gen.OneOf(Gen.Double, Gen.Double[-1e7, 1e7], Gen.Double[0, 2], Gen.Const(double.NaN), Gen.Const(double.PositiveInfinity), Gen.Const(0.0));
        var anyColour = Gen.Select(anyDouble, anyDouble, anyDouble, (x, y, z) => new double3(x, y, z));
        var pinnedDouble = Gen.OneOf(Gen.Const((double?)null), anyDouble.Select(value => (double?)value));
        var pinnedColour = Gen.OneOf(Gen.Const((double3?)null), anyColour.Select(value => (double3?)value));
        var physics = Gen.Select(anyDouble, anyDouble, anyDouble, anyDouble, anyDouble, anyDouble, anyDouble, (radius, gravity, pressure, temperature, molar, adiabatic, scattering) =>
            AtmosphereRecipe.Earth with
            {
                GroundRadius = radius, Gravity = gravity, SeaLevelPressure = pressure, SeaLevelTemperature = temperature,
                MolarMass = molar, AdiabaticIndex = adiabatic, ScatteringFactor = scattering,
            });
        var looks = Gen.Select(physics, anyDouble, anyDouble, anyDouble, anyColour, (recipe, haze, absorber, g, albedo) =>
            recipe with { Haze = haze, Absorber = absorber, MiePhaseG = g, GroundAlbedo = albedo });
        var recipes = Gen.Select(looks, pinnedDouble, pinnedDouble, pinnedDouble, Gen.Select(pinnedColour, pinnedColour, pinnedColour, pinnedColour), Gen.Select(pinnedDouble, pinnedDouble), (recipe, top, rayleighH, mieH, colours, layer) =>
            recipe with
            {
                TopAltitude = top, RayleighScaleHeight = rayleighH, MieScaleHeight = mieH,
                RayleighScattering = colours.Item1, MieScattering = colours.Item2, MieAbsorption = colours.Item3, AbsorberAbsorption = colours.Item4,
                AbsorberLayer = layer.Item1 is { } peak && layer.Item2 is { } width ? new AbsorberLayer(peak, width) : null,
            });

        recipes.Sample(recipe =>
        {
            var atmosphere = Generate(recipe);
            var d = atmosphere.Desc;
            var thickness = d.Thickness;

            Assert.InRange(d.GroundRadius, AtmosphereGenerator.MinGroundRadius, AtmosphereGenerator.MaxGroundRadius);
            Assert.InRange(thickness, AtmosphereGenerator.MinThickness * (1 - 1e-12), d.GroundRadius * AtmosphereGenerator.MaxThicknessOfRadius * (1 + 1e-12));
            Assert.InRange(d.RayleighScaleHeight, AtmosphereGenerator.MinScaleHeight, thickness / 2);
            Assert.InRange(d.MieScaleHeight, AtmosphereGenerator.MinScaleHeight, thickness / 2);
            Assert.InRange(d.AbsorberLayer.PeakAltitude, 0, thickness);
            Assert.InRange(d.AbsorberLayer.HalfWidth, AtmosphereGenerator.MinScaleHeight, thickness);
            Assert.InRange(d.MiePhaseG, 0, AtmosphereGenerator.MaxMiePhaseG);
            for (var channel = 0; channel < 3; channel++)
            {
                var rayleigh = Channel(d.RayleighScattering, channel);
                var mie = Channel(d.MieScattering, channel) + Channel(d.MieAbsorption, channel);
                var absorber = Channel(d.AbsorberAbsorption, channel);
                Assert.True(rayleigh >= 0 && Channel(d.MieScattering, channel) >= 0 && Channel(d.MieAbsorption, channel) >= 0 && absorber >= 0, "no negative coefficient");
                var depth = (rayleigh * d.RayleighScaleHeight) + (mie * d.MieScaleHeight) + (absorber * d.AbsorberLayer.HalfWidth);
                Assert.InRange(depth, 0, AtmosphereGenerator.MaxVerticalOpticalDepth * (1 + 1e-12));
                Assert.InRange(Channel(d.GroundAlbedo, channel), 0, 1);
            }

            Assert.True(double.IsFinite(d.SeaLevelDensity) && d.SeaLevelDensity >= 0, "density");
            Assert.True(double.IsFinite(d.SeaLevelTemperature) && d.SeaLevelTemperature > 0, "temperature");
            Assert.True(double.IsFinite(d.SpeedOfSound) && d.SpeedOfSound > 0, "speed of sound");

            // Every value that differs from the Recipe, stated or pinned, is reported, and a Pin as a Pin.
            void Reported(bool differs, AtmosphereClamps flag, bool pinned)
            {
                if (differs)
                {
                    Assert.True(atmosphere.Clamped.HasFlag(flag), $"{flag} differs but is not in Clamped ({atmosphere.Clamped})");
                    Assert.True(!pinned || atmosphere.ClampedPins.HasFlag(flag), $"{flag} is a Pin but is not in ClampedPins ({atmosphere.ClampedPins})");
                }
            }

            Reported(d.GroundRadius != recipe.GroundRadius, AtmosphereClamps.GroundRadius, false);
            Reported(d.SeaLevelTemperature != recipe.SeaLevelTemperature, AtmosphereClamps.SeaLevelTemperature, false);
            Reported(d.MiePhaseG != recipe.MiePhaseG, AtmosphereClamps.MiePhaseG, false);
            Reported(Differs(d.GroundAlbedo, recipe.GroundAlbedo), AtmosphereClamps.GroundAlbedo, false);
            // The radii hold a pinned top to their own rounding: a few ulps of the top radius.
            Reported(recipe.TopAltitude is { } top && !(Math.Abs(thickness - top) <= d.TopRadius * 1e-15), AtmosphereClamps.Thickness, true);
            Reported(recipe.RayleighScaleHeight is { } rayleighH && d.RayleighScaleHeight != rayleighH, AtmosphereClamps.RayleighScaleHeight, true);
            Reported(recipe.MieScaleHeight is { } mieH && d.MieScaleHeight != mieH, AtmosphereClamps.MieScaleHeight, true);
            Reported(recipe.AbsorberLayer is { } layer && (d.AbsorberLayer.PeakAltitude != layer.PeakAltitude || d.AbsorberLayer.HalfWidth != layer.HalfWidth), AtmosphereClamps.AbsorberLayer, true);
            Reported(recipe.RayleighScattering is { } rayleighS && Differs(d.RayleighScattering, rayleighS), AtmosphereClamps.RayleighScattering, true);
            Reported(recipe.MieScattering is { } mieS && Differs(d.MieScattering, mieS), AtmosphereClamps.MieScattering, true);
            Reported(recipe.MieAbsorption is { } mieA && Differs(d.MieAbsorption, mieA), AtmosphereClamps.MieAbsorption, true);
            Reported(recipe.AbsorberAbsorption is { } absorption && Differs(d.AbsorberAbsorption, absorption), AtmosphereClamps.AbsorberAbsorption, true);
        });
    }

    public static TheoryData<AtmosphereRecipe, string> Goldens => new()
    {
        { AtmosphereRecipe.Earth, "b9d81e9644c3c5b3b57efdc3ecb39d00" },
        // The sample's kind of Recipe: a fantasy world with pinned values (ADR 0023).
        {
            AtmosphereRecipe.Earth with
            {
                Seed = Seed.From(7), Gravity = 7.1, SeaLevelPressure = 80_000, Haze = 1.6, MiePhaseG = 0.76,
                TopAltitude = 120_000, AbsorberAbsorption = new double3(0.9e-6, 2.2e-6, 0.1e-6), GroundAlbedo = new double3(0.25, 0.3, 0.2),
            },
            "a3cf7f8dcca75c05a0d054163cc404ae"
        },
    };

    [Theory]
    [MemberData(nameof(Goldens))]
    public void Generate_FixedRecipe_IsPinnedByAGoldenHash(AtmosphereRecipe recipe, string hash)
    {
        GoldenTest.Check(new AtmosphereGenerator(), recipe, version: 1, hash, (atmosphere, golden) =>
        {
            var d = atmosphere.Desc;
            golden.Add(d.GroundRadius).Add(d.TopRadius).Add(d.RayleighScaleHeight).Add(d.MieScaleHeight).Add(d.MiePhaseG)
                .Add(d.AbsorberLayer.PeakAltitude).Add(d.AbsorberLayer.HalfWidth)
                .Add(d.SeaLevelDensity).Add(d.SeaLevelTemperature).Add(d.SpeedOfSound).Add((long)atmosphere.Clamped);
            golden.Add<double3>([d.RayleighScattering, d.MieScattering, d.MieAbsorption, d.AbsorberAbsorption, d.GroundAlbedo]);
        });
    }

    private static GeneratedAtmosphere Generate(in AtmosphereRecipe recipe) =>
        new AtmosphereGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static bool Differs(double3 a, double3 b) => a.X != b.X || a.Y != b.Y || a.Z != b.Z;

    private static double Channel(double3 value, int channel) => channel switch { 0 => value.X, 1 => value.Y, _ => value.Z };
}
