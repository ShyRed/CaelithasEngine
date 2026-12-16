using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Terrain;

/// <summary>
/// The terrain Surface: heights and normals are pure functions of direction, so a built Surface Chunk agrees with
/// <see cref="ISurface.Sample"/> to the bit at every lattice vertex (and so with every neighbour on shared edges), its
/// heights stay inside the Node's bounds, its drawn triangles stay within its level's error of the ground, its normals
/// are the ground's slope, and its output is pinned on every OS. Flat ground selects coarser Nodes than rough ground.
/// </summary>
public sealed class TerrainSurfaceTests
{
    private static readonly TerrainSurface Default = Generate(new TerrainRecipe { Seed = Seed.From(7) });

    private static readonly TerrainSurface Rugged = Generate(
        new TerrainRecipe { Seed = Seed.From(11), Radius = 600_000, ContinentOctaves = 2, DetailHeight = 6_000, DetailOctaves = 20, BaseHeight = -500 });

    public static TheoryData<string> GoldenRecipes => ["default", "small rugged"];

    [Fact]
    public void Build_AnyNode_AgreesWithSampleStaysInsideTheNodesBoundsAndItsLevelsError()
    {
        var chunk = new ThreadLocal<SurfaceChunk>(() => new SurfaceChunk()); // CsCheck samples on many threads
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 24], Gen.Double[0, 1], Gen.Double[0, 1], Gen.Bool, Gen.Int).Sample((face, level, x, y, rugged, seed) =>
        {
            var size = 1L << level;
            var node = new NodeId(face, level, (int)Math.Min(x * size, size - 1), (int)Math.Min(y * size, size - 1));
            var built = chunk.Value!;
            var surface = rugged ? Rugged : Default;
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
        }, iter: 40);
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
        Gen.Select(component, component, component).Where((a, b, c) => (a * a) + (b * b) + (c * c) > 1e-3).Sample((a, b, c) =>
        {
            var direction = Normalise(new double3(a, b, c));
            var sample = Default.Sample(direction);

            // The ground's points a millimetre away, in two tangent directions: their cross product is the normal.
            var east = Normalise(Cross(Math.Abs(direction.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0), direction));
            var north = Cross(direction, east);
            const double Step = 1e-3;
            var angle = Step / Default.Radius;
            var dEast = Ground(Normalise(direction + (east * angle))) - Ground(Normalise(direction - (east * angle)));
            var dNorth = Ground(Normalise(direction + (north * angle))) - Ground(Normalise(direction - (north * angle)));
            var numeric = Normalise(Cross(dEast, dNorth));

            Assert.True(Angle(numeric, sample.Normal) < 1e-3, $"normal off by {Angle(numeric, sample.Normal)} rad at slope {Angle(direction, sample.Normal)}");
        });
    }

    [Theory]
    [MemberData(nameof(GoldenRecipes))]
    public void Generate_FixedRecipe_BuildsPinnedSurfaceChunks(string row)
    {
        var (recipe, hash) = row switch
        {
            "default" => (new TerrainRecipe { Seed = Seed.From(7) }, "555a4846686fefcb6430ea12a17eb92e"),
            _ => (new TerrainRecipe { Seed = Seed.From(11), Radius = 600_000, ContinentOctaves = 2, DetailHeight = 6_000, DetailOctaves = 20, BaseHeight = -500 },
                "bd48a31a3a99ee94224cf2a55a06ea40"),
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
    }

    private static TerrainSurface Generate(in TerrainRecipe recipe) => new TerrainGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static double3 Ground(double3 direction) => direction * (Default.Radius + Default.Sample(direction).Height);

    private static double Angle(double3 a, double3 b) => Math.Acos(Math.Clamp(Dot(a, b) / Math.Sqrt(Dot(a, a) * Dot(b, b)), -1, 1));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Normalise(double3 a) => a / Math.Sqrt(Dot(a, a));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
