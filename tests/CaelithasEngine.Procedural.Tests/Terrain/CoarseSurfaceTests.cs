using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Terrain;

/// <summary>
/// The ground of a generated body before its fine ground exists: what a game asks for holds on it, the map hands over to the
/// noise without a smooth or a doubled band, and the same Recipe gives the same bits on every OS. Bounds, Level Error and
/// normals are <see cref="TerrainSurfaceTests"/>' rows.
/// </summary>
public sealed class CoarseSurfaceTests
{
    // A map of noise as fine as a map can hold, and the same noise with its finer octaves and no joint. The ground made from
    // the map must bend as much at every distance: less is a smooth band, more a doubled one.
    [Theory]
    [InlineData(64)]
    [InlineData(128)]
    public void Ground_OfAMapWithAKnownFalloff_BendsLikeGroundWithoutAJoint(int size)
    {
        const int Places = 6_000;
        const double Gain = 0.7;

        // Lattice cells of 16, 8, 4 and 2 map cells, then on down for the ground without a joint. All of it is land.
        Fbm Noise(int octaves) => new(Seed.From(8), octaves, size / Math.PI / 8, 600, 0, Gain, 0);
        var (held, whole) = (Noise(4), Noise(9));
        var surface = Of(size, held);
        var random = new Random(1);
        double[] lags = [0.25, 0.5, 1, 2, 4];
        var (made, wanted) = (new double[lags.Length], new double[lags.Length]);
        for (var n = 0; n < Places; n++)
        {
            var place = Direction(random);
            var other = Direction(random);
            var along = Unit(other - (place * Dot(other, place)));
            for (var k = 0; k < lags.Length; k++)
            {
                var step = along * (lags[k] * Math.PI / 2 / size);
                made[k] += Bend(at => surface.Sample(at).Height, place, step);
                wanted[k] += Bend(whole.Sample, place, step);
            }
        }

        for (var k = 0; k < lags.Length; k++)
        {
            var decibels = 10 * Math.Log10(made[k] / wanted[k]);
            TestContext.Current.TestOutputHelper?.WriteLine(FormattableString.Invariant($"{lags[k]} cells: {decibels:F1} dB"));
            Assert.InRange(decibels, -2, 2);
        }
    }

    // The same land on a small map and on one twice as fine: the hills finer than both maps' cells are the same hills, so
    // they stay where they are when the finer map takes over.
    [Fact]
    public void Ground_OfAFinerMapOfTheSameLand_KeepsItsSmallHills()
    {
        var land = new Fbm(Seed.From(8), 3, 2, 1_000);
        var (small, fine) = (Of(64, land), Of(128, land));
        var random = new Random(3);
        var (both, first, second) = (0.0, 0.0, 0.0);
        for (var n = 0; n < 2_000; n++)
        {
            var place = Direction(random);
            var step = Unit(new double3(-place.Y, place.X, 0)) * (0.05 * Math.PI / 2 / 64);
            var (a, b) = (Bent(small, place, step), Bent(fine, place, step));
            (both, first, second) = (both + (a * b), first + (a * a), second + (b * b));
        }

        Assert.InRange(both / Math.Sqrt(first * second), 0.9, 1);

        static double Bent(CoarseSurface surface, double3 place, double3 step) =>
            surface.Sample(Unit(place - step)).Height - (2 * surface.Sample(place).Height) + surface.Sample(Unit(place + step)).Height;
    }

    // Small bodies have cells of a few km, and Earth's falloff ends at about 5 km: past that the noise must not go on getting
    // steeper, or their ground turns into needles. A tenth of it was steeper than 218% and 67% then, and is steeper than 79%
    // and 23% now. The smaller one's map is steep by itself, as heights don't shrink with the radius yet (planet-plates.md).
    [Theory]
    [InlineData(200_000, 1.0)]
    [InlineData(1_737_000, 0.4)]
    public void Ground_OfASmallBody_HasNoNeedles(double radius, double steepest)
    {
        var surface = Make(new BodyRecipe { Seed = 3, Radius = radius });
        var random = new Random(4);
        var slopes = new double[4_000];
        for (var n = 0; n < slopes.Length; n++)
        {
            var place = Direction(random);
            var up = Dot(surface.Sample(place).Normal, place);
            slopes[n] = Math.Sqrt(Math.Max(0, 1 - (up * up))) / up;
        }

        Array.Sort(slopes);
        Assert.InRange(slopes[3_600], 0, steepest);
    }

    // A share of the sea at either end is a promise, and the noise must not break it; so is a sea that the body's orbit
    // boils away. Heights stay below half the radius, as
    // a Surface needs, also where mountains are as high as a Recipe allows on the smallest body.
    [Theory]
    [InlineData(1.0, 6_371_000)]
    [InlineData(1.0, BodyRecipe.MinRadius)]
    [InlineData(0.0, BodyRecipe.MinRadius)]
    [InlineData(0.0, BodyRecipe.MaxRadius)]
    [InlineData(null, 6_371_000)]
    public void Ground_AtTheEndsOfTheRecipe_IsAllSeaOrHasNone_AndStaysBelowHalfTheRadius(double? ocean, double radius)
    {
        var recipe = new BodyRecipe { Seed = 3, Radius = radius, OceanShare = ocean, Orbit = ocean is null ? new BodyOrbit { Light = 5_000 } : null, Tectonics = new() { Strength = 3 } };

        // The Bake leaves an all-ocean body deep water everywhere, which noise hardly ever fills. Later stages may not, so
        // this sea is shallow and rugged.
        var shallow = new Fbm(Seed.From(8), 4, 64 / Math.PI / 8, Math.Min(4_000, 0.1 * radius));
        var map = ocean == 1 ? Of(64, shallow, -0.3 * shallow.Amplitude, -0.01 * shallow.Amplitude) : SharedBodies.Ground(recipe);
        var surface = new CoarseSurface(recipe, map);
        var random = new Random(2);

        // Anywhere, and around the highest cells, which break the surface first.
        var height = map.Layer<float>("height");
        var highest = Enumerable.Range(0, map.Grid.Count).OrderByDescending(cell => height[cell]).Take(40).ToArray();
        for (var n = 0; n < 6_000; n++)
        {
            var place = n < 2_000 ? Direction(random) : Unit(map.Grid.Direction(highest[n % highest.Length]) + (Direction(random) * (random.NextDouble() * 0.03)));
            var liquid = surface.SampleLiquid(place);
            Assert.Equal((ocean > 0, ocean > 0), (liquid.Kind is not null, liquid.DepthAt(surface.Sample(place).Height) > 0));
        }

        Assert.InRange(surface.Relief.Min, -radius / 2, radius / 2);
        Assert.InRange(surface.Relief.Max, -radius / 2, radius / 2);
    }

    // All ground below the sea's level is drawn as sea, so noise must not push the floors of valleys there. Rivers wear them low,
    // beside high ground that makes the noise strong. Nor low land beside a hollow inland: that lies under the sea's level too, but isn't the sea.
    [Theory]
    [InlineData(false, 5_000, 0.005)]
    [InlineData(true, 1_000, 0.05)]
    public void Ground_InLowValleysAndBesideHollows_HasNoPonds(bool isBesideHollow, int least, double most)
    {
        var recipe = new BodyRecipe { Seed = 2 };
        var map = SharedBodies.Bake(recipe);
        var (surface, height, random) = (new CoarseSurface(recipe, map), map.Layer<float>("height"), new Random(5));
        var (smooth, downstream) = (new BodyField(map, "height"), map.Layer<byte>("downstream"));
        var (inland, wet) = (0, 0);
        for (var n = 0; n < 400_000 && inland < 20_000; n++)
        {
            var place = Direction(random);
            var cell = map.Grid.CellAt(place);
            var around = Enumerable.Range(0, BodyGrid.Slots).Select(slot => map.Grid.Neighbour(cell, slot)).Where(near => near >= 0).ToArray();
            if (height[cell] >= 0 && smooth.Sample(place) >= 0 && around.Any(near => height[near] < 0) == isBesideHollow && around.All(near => height[near] >= 0 || downstream[near] != DrainageStage.Ends))
            {
                (inland, wet) = (inland + 1, wet + (surface.Sample(place).Height < 0 ? 1 : 0));
            }
        }

        Assert.True(inland > least && wet < most * inland, $"{wet} of {inland} places inland lie below the sea.");
    }

    // It has no Generator, so no Version: the map's stages carry theirs, and the exact ground that will use this noise its own.
    [Fact]
    public void Build_AFixedBody_GivesPinnedSurfaceChunks()
    {
        var surface = Make(new BodyRecipe { Seed = 1 });
        var chunk = new SurfaceChunk();
        using var hash = new GoldenHash();
        NodeId[] nodes = [new(0, 0, 0, 0), new(3, 5, 31, 9), new(5, 18, 123_456, 65_432)];
        foreach (var node in nodes)
        {
            surface.Build(node, chunk);
            hash.Add<float>(chunk.Heights).Add<uint>(chunk.Normals).Add<double3>(chunk.Points);
            var (bounds, estimate) = (surface.Bounds(node), surface.Estimate(node));
            hash.Add(bounds.Min).Add(bounds.Max).Add(estimate.MeanHeight).Add(estimate.Albedo).Add(estimate.WaterFraction);
        }

        Assert.Equal("05c04f543078e4a51555f0693cc2efab", hash.ToString());
    }

    internal static CoarseSurface Make(in BodyRecipe recipe) => new(recipe, SharedBodies.Ground(recipe));

    // An Earth-size body whose map holds this noise, 3 km up so that all of it is land.
    private static CoarseSurface Of(int size, Fbm noise) => new(new BodyRecipe { Seed = 47 }, Of(size, noise, 3_000, double.MaxValue));

    private static BodyMap Of(int size, Fbm noise, double raised, double most)
    {
        var grid = BodyGrid.Whole(size);
        var heights = new float[grid.Count];
        for (var cell = 0; cell < heights.Length; cell++)
        {
            heights[cell] = (float)Math.Min(raised + noise.Sample(grid.Direction(cell)), most);
        }

        return new BodyMap(grid, new BodyLayer<float>("height", heights));
    }

    private static double Bend(Func<double3, double> height, double3 place, double3 step)
    {
        var bend = height(Unit(place - step)) - (2 * height(place)) + height(Unit(place + step));
        return bend * bend;
    }

    private static double3 Direction(Random random)
    {
        while (true)
        {
            var v = new double3((2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1);
            if (Dot(v, v) is > 0.01 and < 1)
            {
                return Unit(v);
            }
        }
    }

    private static double3 Unit(double3 v) => v / Math.Sqrt(Dot(v, v));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
