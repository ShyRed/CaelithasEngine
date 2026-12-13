using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Galaxy;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The Galaxy, Sector by Sector and as a night sky: the Generator's stars are pinned, the sky shows those same stars with
/// their light, the physical sky holds about as many stars as the naked eye sees, and stars take their blackbody colour.
/// </summary>
public sealed class GalaxyTests
{
    private const double Edge = UniversePosition.SectorEdge;

    // The Sun's place: 8.2 kpc from the centre (3,343 Sectors) and 25 pc above the plane (10 Sectors).
    private static readonly long3 SunSector = new(3_343, 0, 10);

    // Golden Sectors near the Sun, in the bulge and above the disc, where Blocks of every size cross. Pinned on Windows;
    // CI's Linux run must agree to the bit.
    [Theory]
    [InlineData(3_343, 0, 10, "50a0162d93e6d33aefc361f630125176")]
    [InlineData(40, -25, 3, "9c8c8b416d79f15a02a6e6b89a0239b5")]
    [InlineData(-2_000, 1_500, 40, "73056ca6b80a6823ba0dccd683d4f7d3")]
    public void Generate_FixedSectors_ArePinnedByGoldenHash(long x, long y, long z, string hash)
    {
        var recipe = new SectorRecipe(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay), new long3(x, y, z));

        GoldenTest.Check(new GalaxyGenerator(), recipe, version: 1, hash, (sector, golden) =>
        {
            foreach (var galaxyStar in sector.Stars)
            {
                var star = galaxyStar.Star;
                golden.Add(galaxyStar.Id.Index).Add(galaxyStar.Offset.X).Add(galaxyStar.Offset.Y).Add(galaxyStar.Offset.Z);
                golden.Add(star.Mass).Add(star.Luminosity).Add(star.Radius).Add(star.Temperature).Add((long)star.Stage).Add(star.Age);
            }
        });
    }

    // Every star the Generator puts within two Sectors that beats magnitude 6.5 by a margin is in the sky, in its
    // direction, with its light to within 0.01 dex: the sky's star light is interpolated within its Tier to 0.002 dex
    // and stored as a half float, to 0.004. Dust takes up to 0.07 magnitudes more over 20 light-years in the inner disc.
    // Each star is found by its Star Id, too.
    [Theory]
    [InlineData(1UL, 3_343, 0, 10)]
    [InlineData(2UL, 1_000, -2_000, 0)]
    [InlineData(3UL, -2_500, 1_500, 40)]
    public void Sky_ShowsTheGeneratorsStars_WithTheirLight(ulong seed, long x, long y, long z)
    {
        var galaxy = new GalaxyRecipe(Seed.From(seed), GalaxyShape.MilkyWay);
        var at = new long3(x, y, z);
        var output = new SkyObject[GalaxySky.GlowTileCount + 40_000];
        var counts = new GalaxySky(galaxy).Query(new UniversePosition(default, at, default), output);
        Assert.False(counts.Truncated);
        var shown = output.AsSpan(GalaxySky.GlowTileCount, counts.Stars);
        var limit = Photometry.Illuminance(6.5);
        var generator = new GalaxyGenerator();
        var context = new GenContext(new GenScratch(0));
        var checkedStars = 0;
        for (var dx = -2; dx <= 2; dx++)
        {
            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dz = -2; dz <= 2; dz++)
                {
                    foreach (var star in generator.Generate(new SectorRecipe(galaxy, at + new long3(dx, dy, dz)), context).Stars)
                    {
                        Assert.True(GalaxyGenerator.TryGetStar(galaxy, star.Id, out var found));
                        Assert.Equal(star, found);

                        var to = new double3(dx * Edge, dy * Edge, dz * Edge) + star.Offset;
                        var distance = Math.Sqrt((to.X * to.X) + (to.Y * to.Y) + (to.Z * to.Z));
                        var magnitude = Photometry.AbsoluteVisualMagnitude(star.Star.Luminosity, star.Star.Temperature) + (5 * Math.Log10(distance / (10 * GalaxyShape.Parsec)));
                        var expected = Math.Log10(Photometry.Illuminance(magnitude));
                        if (expected < Math.Log10(limit) + 0.05)
                        {
                            continue;
                        }

                        var best = -1;
                        var closest = 0.0;
                        for (var i = 0; i < shown.Length; i++)
                        {
                            var d = shown[i].Direction;
                            var dot = ((d.X * to.X) + (d.Y * to.Y) + (d.Z * to.Z)) / distance;
                            if (dot > closest)
                            {
                                (best, closest) = (i, dot);
                            }
                        }

                        Assert.True(closest > 0.999_99, $"Star {star.Id} at magnitude {magnitude:F2} is not in the sky.");
                        Assert.InRange((double)shown[best].LogFlux - expected, -0.04, 0.01);
                        checkedStars++;
                    }
                }
            }
        }

        Assert.True(checkedStars >= 3, $"Only {checkedStars} stars were bright enough to check.");
    }

    // The M2 measurement: the Bright Star Catalogue lists 9,096 stars to about magnitude 6.5, so the physical Milky Way
    // from the Sun's place must show 9,100 within 20%; the giants' share was tuned to it. The Milky Way's band is
    // brightest toward the centre, in the plane. An output too small for them all holds the brightest Star Tiers whole:
    // the same first stars, in the same order.
    [Fact]
    public void PhysicalSky_FromTheSunsPlace_ShowsAboutAsManyStarsAsTheNakedEye()
    {
        var sky = new GalaxySky(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay));
        var sun = new UniversePosition(default, SunSector, default);
        var output = new SkyObject[GalaxySky.GlowTileCount + 16_000];

        var counts = sky.Query(sun, output);

        Assert.Equal(16, Unsafe.SizeOf<SkyObject>());
        Assert.Equal(GalaxySky.GlowTileCount, counts.Glow);
        Assert.False(counts.Truncated);
        Assert.InRange(counts.Stars, 9_100 * 0.8, 9_100 * 1.2);
        var brightest = 0;
        for (var i = 1; i < GalaxySky.GlowTileCount; i++)
        {
            if ((double)output[i].LogFlux - Math.Log10(GalaxySky.GlowTileSolidAngle(i)) > (double)output[brightest].LogFlux - Math.Log10(GalaxySky.GlowTileSolidAngle(brightest)))
            {
                brightest = i;
            }
        }

        Assert.True(output[brightest].Direction.X < -0.9, $"The glow peaks toward {output[brightest].Direction}, not the centre.");

        var small = new SkyObject[GalaxySky.GlowTileCount + 6_000];
        var truncated = sky.Query(sun, small);
        Assert.True(truncated.Truncated);
        Assert.InRange(truncated.Stars, 1, 6_000);
        Assert.True(small.AsSpan(0, GalaxySky.GlowTileCount + truncated.Stars).SequenceEqual(output.AsSpan(0, GalaxySky.GlowTileCount + truncated.Stars)));
    }

    // A sky keeps each Star Tier's stars, culled by the least dust any observer near where they were drawn could see,
    // and redraws a Tier when the observer leaves. So after any move its stars are exactly a fresh sky's there, in the
    // same order: across the plane and up out of it, inside a Tier's sphere, past it, and past the glow's refresh.
    [Theory]
    [InlineData(0.05, 3_343, 0, 10)]
    [InlineData(3.0, 3_343, 0, 10)]
    [InlineData(30.0, 3_343, 0, 10)]
    [InlineData(100.0, 3_343, 0, 10)]
    [InlineData(20.0, 40, -25, 3)]
    public void Sky_AfterAMove_ShowsTheStarsOfAFreshSky(double sectors, long x, long y, long z)
    {
        var galaxy = new GalaxyRecipe(Seed.From(7), GalaxyShape.MilkyWay);
        var sky = new GalaxySky(galaxy);
        var output = new SkyObject[GalaxySky.GlowTileCount + 16_000];
        var fresh = new SkyObject[output.Length];
        sky.Query(new UniversePosition(default, new long3(x, y, z), default), output);
        var step = sectors * Edge / Math.Sqrt(3);
        var there = new UniversePosition(default, new long3(x, y, z), new double3(step, -step, step));

        var moved = sky.Query(there, output);
        var expected = new GalaxySky(galaxy).Query(there, fresh);

        Assert.Equal(expected.Stars, moved.Stars);
        Assert.Equal(expected.Truncated, moved.Truncated);
        Assert.True(output.AsSpan(GalaxySky.GlowTileCount, moved.Stars).SequenceEqual(fresh.AsSpan(GalaxySky.GlowTileCount, expected.Stars)));
    }

    // A position that is not finite, or a limit past the deepest, is refused, and leaves the sky as it was.
    [Theory]
    [InlineData(double.NaN, 6.5)]
    [InlineData(double.PositiveInfinity, 6.5)]
    [InlineData(double.NegativeInfinity, 6.5)]
    [InlineData(0, GalaxySky.MaxMagnitudeLimit + 0.5)]
    public void Query_NotFiniteOrTooDeep_IsRefused(double offset, double magnitudeLimit)
    {
        var sky = new GalaxySky(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay));
        var sun = new UniversePosition(default, SunSector, default);
        var output = new SkyObject[GalaxySky.GlowTileCount + 16_000];
        var before = sky.Query(sun, output);

        Assert.Throws<ArgumentOutOfRangeException>(() => sky.Query(new UniversePosition(default, SunSector, new double3(offset, 0, 0)), magnitudeLimit, new SkyObject[GalaxySky.GlowTileCount]));

        Assert.Equal(before, sky.Query(sun, output));
    }

    // The colour table regenerated: Planck's law against Wyman, Sloan and Shirley's fit of the CIE 1931 2° observer,
    // 360 to 830 nm in 1 nm steps, to linear sRGB of unit luminance. The fit puts Illuminant A (2,856 K) within 2e-3 of
    // the CIE's chromaticity (0.44757, 0.40745). The Sun comes out near white, and a 3,000 K star red.
    [Fact]
    public void BlackbodyColour_RegeneratesFromPlanckAndTheCieFit()
    {
        for (var i = 0; i < BlackbodyColour.Count; i++)
        {
            var (r, g, b) = Srgb(BlackbodyColour.TemperatureOf(i));
            var entry = BlackbodyColour.Colour(i);
            Assert.InRange(entry.X - r, -1e-4, 1e-4);
            Assert.InRange(entry.Y - g, -1e-4, 1e-4);
            Assert.InRange(entry.Z - b, -1e-4, 1e-4);
        }

        var (ax, ay, az) = Xyz(2_856);
        Assert.InRange((ax / (ax + ay + az)) - 0.44757, -2e-3, 2e-3);
        Assert.InRange((ay / (ax + ay + az)) - 0.40745, -2e-3, 2e-3);

        var sun = BlackbodyColour.Colour(BlackbodyColour.IndexOf(5_772));
        Assert.InRange(Math.Max(sun.X, Math.Max(sun.Y, sun.Z)) / Math.Min(sun.X, Math.Min(sun.Y, sun.Z)), 1, 1.25);
        var red = BlackbodyColour.Colour(BlackbodyColour.IndexOf(3_000));
        Assert.True(red.X > 1.5 * red.Y && red.Y > red.Z, $"3,000 K is {red}.");
    }

    private static (double R, double G, double B) Srgb(double temperature)
    {
        var (x, y, z) = Xyz(temperature);
        var r = Math.Max((3.2406255 * x) - (1.537208 * y) - (0.4986286 * z), 0);
        var g = Math.Max((-0.9689307 * x) + (1.8757561 * y) + (0.0415175 * z), 0);
        var b = Math.Max((0.0557101 * x) - (0.2040211 * y) + (1.0569959 * z), 0);
        var luminance = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
        return (r / luminance, g / luminance, b / luminance);
    }

    // CIE XYZ of a blackbody, scaled to Y = 1: Wyman, Sloan and Shirley 2013, equation 2 (the multi-lobe fit).
    private static (double X, double Y, double Z) Xyz(double temperature)
    {
        double x = 0, y = 0, z = 0;
        for (var nm = 360; nm <= 830; nm++)
        {
            var w = nm * 1e-9;
            var planck = 1 / (w * w * w * w * w * (DetMath.Exp(1.4388e-2 / (w * temperature)) - 1));
            x += planck * ((0.362 * Lobe(nm, 442.0, 0.0624, 0.0374)) + (1.056 * Lobe(nm, 599.8, 0.0264, 0.0323)) - (0.065 * Lobe(nm, 501.1, 0.0490, 0.0382)));
            y += planck * ((0.821 * Lobe(nm, 568.8, 0.0213, 0.0247)) + (0.286 * Lobe(nm, 530.9, 0.0613, 0.0322)));
            z += planck * ((1.217 * Lobe(nm, 437.0, 0.0845, 0.0278)) + (0.681 * Lobe(nm, 459.0, 0.0385, 0.0725)));
        }

        return (x / y, 1, z / y);
    }

    // A piecewise Gaussian: one width below its peak, another above.
    private static double Lobe(double nm, double peak, double below, double above)
    {
        var t = (nm - peak) * (nm < peak ? below : above);
        return DetMath.Exp(-0.5 * t * t);
    }
}
