using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Terrain;

/// <summary>
/// The terrain Surfaces, from noise and from a body's map: heights and normals are pure functions of direction, so a built Surface Chunk agrees with
/// <see cref="ISurface.Sample"/> to the bit at every lattice vertex (and so with every neighbour on shared edges), its
/// heights stay inside the Node's bounds, its drawn triangles stay within its level's error of the ground, its normals
/// are the ground's slope, and its output is pinned on every OS. Its liquid shows exactly where the sea level is above
/// the ground, by Node as by point, on a body with a sea, without one, or with nothing else. Flat ground selects coarser Nodes than rough ground.
/// </summary>
public sealed class TerrainSurfaceTests
{
    private static readonly TerrainSurface Default = Generate(new TerrainRecipe { Seed = Seed.From(7) });

    private static readonly TerrainSurface Rugged = Generate(
        new TerrainRecipe { Seed = Seed.From(11), Radius = 600_000, ContinentOctaves = 2, DetailHeight = 6_000, DetailOctaves = 20, BaseHeight = -500 });

    // Generated bodies, whose ground comes from a map and noise: one of Earth's size and one with cells of 5 km, both of
    // which BodyRegionsTests read too.
    private static readonly ISurface[] Surfaces =
    [
        Default, Rugged, CoarseSurfaceTests.Make(new BodyRecipe { Seed = 47 }), CoarseSurfaceTests.Make(new BodyRecipe { Seed = 47, Radius = 200_000 }),
    ];

    private static readonly LiquidKind Methane = new()
    {
        Density = 450, Viscosity = 1.8e-4, RefractiveIndex = 1.27, Absorption = new double3(0.1, 0.02, 0.01), FreezingPoint = 90.7,
    };

    private static readonly TerrainRecipe RaisedSea = new() { Seed = Seed.From(7), SeaLevel = 812.3, Liquid = Methane };

    public static TheoryData<string> GoldenRecipes => ["default", "small rugged", "raised sea", "dry"];

    public static TheoryData<string> Seas => ["at zero", "raised", "all ocean", "dry"];

    [Fact]
    public void Build_AnyNode_AgreesWithSampleStaysInsideTheNodesBoundsAndItsLevelsError()
    {
        var chunk = new ThreadLocal<SurfaceChunk>(() => new SurfaceChunk()); // CsCheck samples on many threads

        // A third of the Nodes lie at a face's edge and a ninth at a cube corner, where a map is read in another way.
        var along = Gen.OneOf(Gen.Double[0, 1], Gen.Double[0, 1], Gen.Double[0, 1], Gen.Double[0, 1], Gen.Const(0.0), Gen.Const(1.0));
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 24], along, along, Gen.Int[0, Surfaces.Length - 1], Gen.Int).Sample((face, level, x, y, which, seed) =>
        {
            var size = 1L << level;
            var node = new NodeId(face, level, (int)Math.Min(x * size, size - 1), (int)Math.Min(y * size, size - 1));
            var built = chunk.Value!;
            var surface = Surfaces[which];
            surface.Build(node, built);
            var bounds = surface.Bounds(node);

            Assert.Equal(node, built.Node);
            for (var j = 0; j <= SurfaceChunk.Quads; j++)
            {
                for (var i = 0; i <= SurfaceChunk.Quads; i++)
                {
                    var index = SurfaceChunk.IndexOf(i, j);
                    var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                    var sample = surface.Sample(direction);
                    Assert.Equal((float)sample.Height, built.Heights[index]);
                    Assert.InRange(built.Heights[index], bounds.Min, bounds.Max);
                    Assert.True(Angle(SurfaceChunk.DecodeNormal(built.Normals[index]), sample.Normal) < 1e-4, "normal");
                    Assert.Equal(direction * (surface.Radius + sample.Height), built.Points[index]);
                }
            }

            // A point of a drawn triangle, the quad split along (i, j) to (i + 1, j + 1), lies within the level's error of
            // the ground at the same face coordinates.
            var random = new Random(seed);
            var points = built.Points;
            var scale = 1.0 / ((long)SurfaceChunk.Quads << level);
            for (var n = 0; n < 64; n++)
            {
                var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                var (u, v) = (random.NextDouble(), random.NextDouble());
                var corner = u >= v ? points[SurfaceChunk.IndexOf(i + 1, j)] : points[SurfaceChunk.IndexOf(i, j + 1)];
                var drawn = (points[SurfaceChunk.IndexOf(i, j)] * (1 - Math.Max(u, v))) + (corner * Math.Abs(u - v))
                    + (points[SurfaceChunk.IndexOf(i + 1, j + 1)] * Math.Min(u, v));
                var direction = CubeSphere.Direction(face, ((((long)node.X * SurfaceChunk.Quads) + i + u) * scale), ((((long)node.Y * SurfaceChunk.Quads) + j + v) * scale));
                var ground = direction * (surface.Radius + surface.Sample(direction).Height);
                var off = double3.Distance(drawn, ground);
                Assert.True(off <= surface.LevelError(level), $"{node}: a drawn point lies {off:G4} m off the ground, over the level's error of {surface.LevelError(level):G4} m.");
            }

            // The border continues the lattice: finite, and as high as the ground there.
            Assert.True(float.IsFinite(built.Heights[SurfaceChunk.IndexOf(-1, -1)]) && float.IsFinite(built.Heights[SurfaceChunk.IndexOf(SurfaceChunk.Samples, SurfaceChunk.Samples)]));
        }, iter: 100);
    }

    [Theory]
    [MemberData(nameof(Seas))]
    public void Liquid_AnyNode_ShowsWhereTheLevelIsAboveTheGround_ByNodeAsByPoint(string row)
    {
        var (recipe, wetNodes) = row switch
        {
            "at zero" => (new TerrainRecipe { Seed = Seed.From(7) }, (bool?)null),
            "raised" => (RaisedSea, null),
            "all ocean" => (new TerrainRecipe { Seed = Seed.From(7), SeaLevel = Default.Relief.Max + 1 }, true),
            _ => (new TerrainRecipe { Seed = Seed.From(7), Liquid = null }, false),
        };
        var surface = Generate(recipe);
        var level = recipe.Liquid is null ? double.NegativeInfinity : recipe.SeaLevel;
        var buffer = new ThreadLocal<LiquidSample[]>(() => new LiquidSample[SurfaceChunk.TileLength]); // CsCheck samples on many threads
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 12], Gen.Double[0, 1], Gen.Double[0, 1]).Sample((face, nodeLevel, x, y) =>
        {
            var size = 1 << nodeLevel;
            var node = new NodeId(face, nodeLevel, (int)Math.Min(x * size, size - 1), (int)Math.Min(y * size, size - 1));
            var samples = buffer.Value!;
            surface.BuildLiquid(node, samples);

            var wetOfGrid = 0;
            for (var j = 0; j <= SurfaceChunk.Quads; j += 8)
            {
                for (var i = 0; i <= SurfaceChunk.Quads; i += 8)
                {
                    var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                    var height = surface.Sample(direction).Height;
                    var liquid = samples[SurfaceChunk.IndexOf(i, j)];
                    Assert.Equal(surface.SampleLiquid(direction), liquid);
                    Assert.Equal(recipe.Liquid, liquid.Kind);
                    Assert.Equal(height < level, liquid.DepthAt(height) > 0);
                    Assert.Equal(wetNodes ?? liquid.DepthAt(height) > 0, liquid.DepthAt(height) > 0);
                    wetOfGrid += i % 32 == 0 && j % 32 == 0 && liquid.DepthAt(height) > 0 ? 1 : 0;
                }
            }

            Assert.Equal(samples[0], samples[^1]); // the border too
            Assert.Equal(new HeightRange(level, level), surface.LiquidBounds(node));
            Assert.Equal(wetOfGrid / 9f, surface.Estimate(node).WaterFraction);
        }, iter: 100);
    }

    [Fact]
    public void Key_OnlyChangesWithTheSea_WhenTheRecipeSetsIt()
    {
        var generator = new TerrainGenerator();
        var recipe = new TerrainRecipe { Seed = Seed.From(7) };

        // The key this Recipe had before it knew a sea.
        Assert.Equal("19880988450ec7303138307f3fdba714", generator.Key(recipe).ToString("x32", CultureInfo.InvariantCulture));

        // And the key a hand-made liquid had before kinds knew how much light they scatter back.
        Assert.Equal("3e98f293c08319711ef57831039a5068", generator.Key(recipe with { Liquid = Methane }).ToString("x32", CultureInfo.InvariantCulture));
        TerrainRecipe[] seas = [recipe, recipe with { SeaLevel = 1 }, recipe with { Liquid = null }, recipe with { Liquid = Methane }, recipe with { SeaLevel = 1, Liquid = Methane }, recipe with { Liquid = Methane with { Backscatter = default } }, recipe with { Liquid = Methane with { BackscatterShare = 0.5 } }];
        Assert.Equal(seas.Length, seas.Select(sea => generator.Key(sea)).Distinct().Count());

        // Equal keys, equal bits.
        var negative = recipe with { SeaLevel = -0.0 };
        Assert.Equal(generator.Key(recipe), generator.Key(negative));
        Assert.False(double.IsNegative(Generate(negative).SampleLiquid(new double3(0, 0, 1)).Level));
    }

    [Fact]
    public void Generate_ASeaThatCannotBe_IsRefusedByName()
    {
        (TerrainRecipe Recipe, string Names)[] refused =
        [
            (new() { SeaLevel = double.NaN }, "sea level"),
            (new() { SeaLevel = 4_000_000 }, "sea level"),
            (new() { Liquid = Methane with { Density = 0 } }, "positive density"),
            (new() { Liquid = Methane with { Absorption = new double3(0, -1, 0) } }, "no negative absorption"),
            (new() { Liquid = Methane with { Backscatter = new double3(0, 0, double.NaN) } }, "back-scatter"),
            (new() { Liquid = Methane with { BackscatterShare = 0 } }, "back-scatter share"),
        ];

        Assert.All(refused, row => Assert.Contains(row.Names, Assert.Throws<ArgumentOutOfRangeException>(() => Generate(row.Recipe)).Message, StringComparison.Ordinal));
    }

    [Fact]
    public void Select_FlatGround_SelectsCoarserNodesThanRoughGround()
    {
        // The same place, camera 2 m above each ground, 1080p at 60 degrees and 8 px.
        var direction = Normalise(new double3(0.3, 0.8, 0.5));
        var flat = Generate(new TerrainRecipe { Seed = Seed.From(7), DetailHeight = 20, ContinentHeight = 100 });
        var counts = new int[2];
        var finest = new int[2];
        foreach (var (surface, k) in (ReadOnlySpan<(TerrainSurface, int)>)[(flat, 0), (Default, 1)])
        {
            var camera = direction * (surface.Radius + surface.Sample(direction).Height + 2);
            var view = DetailView.Perspective(camera, 1080, Math.PI / 3, pixelError: 8, maxLevel: 22);
            var selected = new DetailSelector(8192).Select(surface, view);
            counts[k] = selected.Length;
            foreach (var node in selected)
            {
                finest[k] = Math.Max(finest[k], node.Node.Level);
            }
        }

        Assert.True(finest[0] < finest[1], $"Flat ground refined to level {finest[0]}, rough ground to {finest[1]}.");
        Assert.True(counts[0] < counts[1], $"Flat ground selected {counts[0]} Nodes, rough ground {counts[1]}.");
    }

    [Fact]
    public void Sample_AnyDirection_NormalIsTheGroundsSlope()
    {
        var component = Gen.Double[-1, 1];
        Gen.Select(component, component, component, Gen.Int[0, Surfaces.Length - 1]).Where((a, b, c, _) => (a * a) + (b * b) + (c * c) > 1e-3).Sample((a, b, c, which) =>
        {
            var surface = Surfaces[which];
            var direction = Normalise(new double3(a, b, c));
            var sample = surface.Sample(direction);

            // The ground's points a millimetre away, in two tangent directions: their cross product is the normal.
            var east = Normalise(Cross(Math.Abs(direction.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0), direction));
            var north = Cross(direction, east);
            const double Step = 1e-3;
            var angle = Step / surface.Radius;
            var dEast = Ground(Normalise(direction + (east * angle))) - Ground(Normalise(direction - (east * angle)));
            var dNorth = Ground(Normalise(direction + (north * angle))) - Ground(Normalise(direction - (north * angle)));
            var numeric = Normalise(Cross(dEast, dNorth));

            double3 Ground(double3 at) => at * (surface.Radius + surface.Sample(at).Height);

            Assert.True(Angle(numeric, sample.Normal) < 1e-3, $"normal off by {Angle(numeric, sample.Normal)} rad at slope {Angle(direction, sample.Normal)}");
        });
    }

    [Theory]
    [MemberData(nameof(GoldenRecipes))]
    public void Generate_FixedRecipe_BuildsPinnedSurfaceChunks(string row)
    {
        var (recipe, hash, liquidHash) = row switch
        {
            "default" => (new TerrainRecipe { Seed = Seed.From(7) }, "555a4846686fefcb6430ea12a17eb92e", "9c975c87bd01e3e756a18555b6f2cce1"),
            "raised sea" => (RaisedSea, "77096fe5a2927f368e0eed8da00ef8e4", "94a0da4a68a94033f6a0f6270042de59"),
            "dry" => (new TerrainRecipe { Seed = Seed.From(7), Liquid = null }, "22893461e9811b1d61ba94e1cd5a9b7b", "295687a91e8ad26a7122e6e03b17a4a8"),
            _ => (new TerrainRecipe { Seed = Seed.From(11), Radius = 600_000, ContinentOctaves = 2, DetailHeight = 6_000, DetailOctaves = 20, BaseHeight = -500 },
                "bd48a31a3a99ee94224cf2a55a06ea40", "9c975c87bd01e3e756a18555b6f2cce1"),
        };

        GoldenTest.Check(new TerrainGenerator(), recipe, version: 2, hash, (surface, golden) =>
        {
            var chunk = new SurfaceChunk();
            NodeId[] nodes = [new(0, 0, 0, 0), new(3, 5, 17, 9), new(5, 18, 123_456, 65_432)];
            foreach (var node in nodes)
            {
                surface.Build(node, chunk);
                golden.Add<float>(chunk.Heights).Add<uint>(chunk.Normals).Add<double3>(chunk.Points);
                var bounds = surface.Bounds(node);
                var estimate = surface.Estimate(node);
                golden.Add(bounds.Min).Add(bounds.Max).Add(estimate.MeanHeight).Add(estimate.Albedo).Add(estimate.WaterFraction);
            }
        });

        // The liquid has a hash of its own, so the ground's, older than the sea, stay as they were.
        GoldenTest.Check(new TerrainGenerator(), recipe, version: 2, liquidHash, (surface, golden) =>
        {
            var samples = new LiquidSample[SurfaceChunk.TileLength];
            surface.BuildLiquid(new NodeId(3, 5, 17, 9), samples);
            foreach (var sample in samples)
            {
                golden.Add(sample.Level).Add(sample.Flow.X).Add(sample.Flow.Y).Add(sample.Flow.Z);
                if (sample.Kind is { } kind)
                {
                    golden.Add(kind.Density).Add(kind.Viscosity).Add(kind.RefractiveIndex)
                        .Add(kind.Absorption.X).Add(kind.Absorption.Y).Add(kind.Absorption.Z).Add(kind.FreezingPoint);
                }
            }
        });
    }

    private static TerrainSurface Generate(in TerrainRecipe recipe) => new TerrainGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static double Angle(double3 a, double3 b) => Math.Acos(Math.Clamp(Dot(a, b) / Math.Sqrt(Dot(a, a) * Dot(b, b)), -1, 1));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Normalise(double3 a) => a / Math.Sqrt(Dot(a, a));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
