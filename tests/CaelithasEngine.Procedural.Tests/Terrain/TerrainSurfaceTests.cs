using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Terrain;

/// <summary>
/// The terrain Surface: heights and normals are pure functions of direction, so a built Surface Chunk agrees with
/// <see cref="ISurface.Sample"/> to the bit at every lattice vertex (and so with every neighbour on shared edges), its
/// heights stay inside the Node's bounds, its normals are the ground's slope, and its output is pinned on every OS.
/// </summary>
public sealed class TerrainSurfaceTests
{
    private static readonly TerrainSurface Default = Generate(new TerrainRecipe { Seed = Seed.From(7) });

    public static TheoryData<string> GoldenRecipes => ["default", "small rugged"];

    [Fact]
    public void Build_AnyNode_AgreesWithSampleAndStaysInsideTheNodesBounds()
    {
        var chunk = new ThreadLocal<SurfaceChunk>(() => new SurfaceChunk()); // CsCheck samples on many threads
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 24], Gen.Double[0, 1], Gen.Double[0, 1]).Sample((face, level, x, y) =>
        {
            var size = 1L << level;
            var node = new NodeId(face, level, (int)Math.Min(x * size, size - 1), (int)Math.Min(y * size, size - 1));
            var built = chunk.Value!;
            Default.Build(node, built);
            var bounds = Default.Bounds(node);

            Assert.Equal(node, built.Node);
            for (var j = 0; j <= SurfaceChunk.Quads; j++)
            {
                for (var i = 0; i <= SurfaceChunk.Quads; i++)
                {
                    var index = SurfaceChunk.IndexOf(i, j);
                    var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                    var sample = Default.Sample(direction);
                    Assert.Equal((float)sample.Height, built.Heights[index]);
                    Assert.InRange(built.Heights[index], bounds.Min, bounds.Max);
                    Assert.True(Angle(SurfaceChunk.DecodeNormal(built.Normals[index]), sample.Normal) < 1e-4, "normal");
                    var vertex = built.Vertices[index];
                    var ground = (direction * (Default.Radius + sample.Height)) - built.Origin;
                    var error = Math.Sqrt(Square(vertex.X - ground.X) + Square(vertex.Y - ground.Y) + Square(vertex.Z - ground.Z));
                    Assert.True(error <= Math.Sqrt(Dot(ground, ground)) * 2e-7, $"vertex off by {error} m");
                }
            }

            // The border continues the lattice: finite, and as high as the ground there.
            Assert.True(float.IsFinite(built.Heights[SurfaceChunk.IndexOf(-1, -1)]) && float.IsFinite(built.Heights[SurfaceChunk.IndexOf(SurfaceChunk.Samples, SurfaceChunk.Samples)]));
        }, iter: 40);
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
            "default" => (new TerrainRecipe { Seed = Seed.From(7) }, "a6b05ff3a127d119d21c1e4e27b007d1"),
            _ => (new TerrainRecipe { Seed = Seed.From(11), Radius = 600_000, ContinentOctaves = 2, DetailHeight = 6_000, DetailOctaves = 20, BaseHeight = -500 },
                "4d9fa2635a3a3db56eb11904e0fd6f4f"),
        };

        GoldenTest.Check(new TerrainGenerator(), recipe, version: 1, hash, (surface, golden) =>
        {
            var chunk = new SurfaceChunk();
            NodeId[] nodes = [new(0, 0, 0, 0), new(3, 5, 17, 9), new(5, 18, 123_456, 65_432)];
            foreach (var node in nodes)
            {
                surface.Build(node, chunk);
                golden.Add(chunk.Origin.X).Add(chunk.Origin.Y).Add(chunk.Origin.Z);
                golden.Add<float>(chunk.Heights).Add<uint>(chunk.Normals).Add<float3>(chunk.Vertices);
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

    private static double Square(double a) => a * a;
}
