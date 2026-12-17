using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Rocks;

public sealed class RockGeneratorTests
{
    private const int Scratch = 16 << 20; // the Generation Scheduler's default

    // Each Shape Class's physics is Gameplay Output, pinned on every OS (ADR 0029): its mass, centre of mass and hull,
    // which is built from Level 0's exact draft, so a change in the field, the mesher or the hull is versioned. The
    // drawn levels are Visual Output: each comes out the same twice, and the closed-surface, hull and budget properties
    // below hold them, with the Preview drift bound on the rock sheets; no hash pins them.
    [Theory]
    [InlineData(RockShape.Boulder, "level0", null)]
    [InlineData(RockShape.Boulder, "level1", null)]
    [InlineData(RockShape.Boulder, "level2", null)]
    [InlineData(RockShape.Boulder, "level3", null)]
    [InlineData(RockShape.Boulder, "physics", "0133c62e39c0a1b2d416a8736af7c459")]
    [InlineData(RockShape.Slab, "level0", null)]
    [InlineData(RockShape.Slab, "level1", null)]
    [InlineData(RockShape.Slab, "level2", null)]
    [InlineData(RockShape.Slab, "level3", null)]
    [InlineData(RockShape.Slab, "physics", "9b0a4f07fd830d9734cd921b23e82a07")]
    [InlineData(RockShape.Pebble, "level0", null)]
    [InlineData(RockShape.Pebble, "level1", null)]
    [InlineData(RockShape.Pebble, "level2", null)]
    [InlineData(RockShape.Pebble, "level3", null)]
    [InlineData(RockShape.Pebble, "physics", "18189e4087dc743d3edaa4f9208cc04e")]
    [InlineData(RockShape.CliffChunk, "level0", null)]
    [InlineData(RockShape.CliffChunk, "level1", null)]
    [InlineData(RockShape.CliffChunk, "level2", null)]
    [InlineData(RockShape.CliffChunk, "level3", null)]
    [InlineData(RockShape.CliffChunk, "physics", "159464108cdbc57f2e62e4f15234fbe7")]
    public void Shape_FixedSeed_PhysicsIsPinnedAndEveryLevelIsPure(RockShape shape, string part, string? hash)
    {
        Action<MeshBundle, GoldenHash> write = (bundle, golden) =>
        {
            if (part == "physics")
            {
                golden.Add(bundle.Physics.Mass).Add<Vector3>([bundle.Physics.CentreOfMass]).Add(bundle.Physics.Hulls[0].Points);
            }
            else
            {
                var level = bundle.Levels[part[^1] - '0'];
                golden.Add(level.Vertices).Add(level.Indices).Add(level.Error).Add(level.SwitchScreenHeight);
            }
        };

        if (hash is null)
        {
            GoldenTest.CheckPure(new RockGenerator(), RockRecipe.From(shape, Seed.From(7)), write, Scratch);
        }
        else
        {
            GoldenTest.Check(new RockGenerator(), RockRecipe.From(shape, Seed.From(7)), version: 2, hash, write, Scratch);
        }
    }

    // Every level of any rock is one closed, oriented, manifold surface: each edge has exactly two triangles, in opposite
    // directions, the triangles around each vertex form one fan, and the enclosed volume is positive. The first recipe
    // is a low-poly Pebble whose 4-triangle Level 3 the simplifier turned inside out.
    [Fact]
    public void AnyRecipe_EveryLevelIsClosedAndManifold()
    {
        var pebble = RockRecipe.From(RockShape.Pebble, Seed.From(0x1a825ba)) with { Strata = 5, Roughness = 0 };
        Closed(pebble with { Details = pebble.Details with { LowPoly = true } });
        Recipes.Sample(Closed, iter: 24);

        static void Closed(RockRecipe recipe)
        {
            var bundle = new RockGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                AssertClosedManifold(bundle.Levels[n], $"{recipe.Shape} seed {recipe.Seed} level {n}");
            }
        }
    }

    // The collider holds the rock: every vertex of every level lies inside the convex hull of its points. The first
    // recipe is a low-poly Pebble whose 4-triangle Level 3 falls back to a hull of Level 0's points.
    [Fact]
    public void AnyRecipe_HullHoldsEveryLevel()
    {
        var pebble = RockRecipe.From(RockShape.Pebble, Seed.From(0x32fbdd)) with { Roughness = 0, Strata = 11, StrataSeed = Seed.From(0xf27b278d901af2e3) };
        Holds(pebble with { Details = pebble.Details with { LowPoly = true } });
        Recipes.Sample(Holds, iter: 12);

        static void Holds(RockRecipe recipe)
        {
            var bundle = new RockGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));
            var hull = bundle.Physics.Hulls[0].Points;
            var size = Vector3.Distance(bundle.BoundsMin, bundle.BoundsMax);
            foreach (var (normal, offset) in HullPlanes(hull, size))
            {
                foreach (var level in bundle.Levels)
                {
                    foreach (var vertex in level.Vertices)
                    {
                        var outside = Vector3.Dot(normal, vertex.Position) - offset;
                        Assert.True(outside <= size * 1e-6f, $"{recipe.Shape} seed {recipe.Seed}: a vertex lies {outside} m outside the hull");
                    }
                }
            }

            // The mass is that of rock filling between a fifth and one and a half times its box.
            Assert.InRange(bundle.Physics.Mass, 0.2f * Box(recipe) * recipe.Density, 1.5f * Box(recipe) * recipe.Density);
        }
    }

    // 1,000 Seeds over the four Shape Classes: every level within its budget, closed and manifold, each smaller than the
    // last, and Level 0 using most of its budget.
    [Fact]
    [Trait("Category", "Slow")]
    public void ThousandSeeds_EveryLevelKeepsItsBudgetAndStaysClosed()
    {
        var shapes = Enum.GetValues<RockShape>();
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (i, _, scratch) =>
        {
            scratch.Reset();
            var recipe = RockRecipe.From(shapes[i % shapes.Length], Seed.From((ulong)i));
            var bundle = new RockGenerator().Generate(recipe, new GenContext(scratch));
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                var level = bundle.Levels[n];
                Assert.InRange(level.Triangles, n == 0 ? recipe.Details.Of(0) / 2 : 4, recipe.Details.Of(n));
                Assert.True(n == 0 || level.Triangles < bundle.Levels[n - 1].Triangles, $"{recipe.Shape} seed {i}: level {n} is not smaller than level {n - 1}");
                AssertClosedManifold(level, $"{recipe.Shape} seed {i} level {n}");
            }

            return scratch;
        }, _ => { });
    }

    // Generators share nothing: eight rocks made on eight threads at once are the rocks made one by one.
    [Fact]
    public void Generate_OnEightThreads_GivesTheBytesOfOneThread()
    {
        var recipes = new RockRecipe[8];
        for (var i = 0; i < recipes.Length; i++)
        {
            // Low-poly, so the test stays small: the stages run all the same.
            var recipe = RockRecipe.From((RockShape)(i % 4), Seed.From((ulong)(100 + i)));
            recipes[i] = recipe with { Details = recipe.Details with { LowPoly = true } };
        }

        var scratch = new GenScratch(Scratch);
        var alone = new string[recipes.Length];
        for (var i = 0; i < recipes.Length; i++)
        {
            scratch.Reset();
            alone[i] = Hash(new RockGenerator().Generate(recipes[i], new GenContext(scratch)));
        }

        var together = new string[recipes.Length];
        var generator = new RockGenerator();
        Parallel.For(0, recipes.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            together[i] = Hash(generator.Generate(recipes[i], new GenContext(new GenScratch(Scratch)))));

        Assert.Equal(alone, together);
    }

    private static Gen<RockRecipe> Recipes => Gen.Select(Gen.Enum<RockShape>(), Gen.ULong, Gen.Bool, Gen.Int[0, 12], Gen.Float[0, 1], (shape, seed, lowPoly, strata, roughness) =>
        {
            var recipe = RockRecipe.From(shape, Seed.From(seed));
            return recipe with { Strata = strata, Roughness = roughness, Details = recipe.Details with { LowPoly = lowPoly } };
        });

    private static float Box(in RockRecipe recipe) => recipe.Size.X * recipe.Size.Y * recipe.Size.Z;

    private static string Hash(MeshBundle bundle)
    {
        using var golden = new GoldenHash();
        foreach (var level in bundle.Levels)
        {
            golden.Add(level.Vertices).Add(level.Indices);
        }

        golden.Add(bundle.Physics.Hulls[0].Points).Add(bundle.Physics.Mass);
        return golden.ToString();
    }

    // Welds by position, as flat-shaded levels split vertices, then checks every directed edge has exactly one twin and
    // every vertex's triangles form one fan.
    private static void AssertClosedManifold(DetailLevel level, string what)
    {
        var ids = new Dictionary<Vector3, int>();
        var indices = level.Indices;
        var corners = new int[indices.Length];
        for (var k = 0; k < indices.Length; k++)
        {
            var position = level.Vertices[(int)indices[k]].Position;
            if (!ids.TryGetValue(position, out var id))
            {
                id = ids.Count;
                ids.Add(position, id);
            }

            corners[k] = id;
        }

        var edges = new Dictionary<(int, int), int>();
        var fans = new Dictionary<int, Dictionary<int, int>>();
        var volume = 0.0;
        for (var t = 0; t < corners.Length; t += 3)
        {
            var (a, b, c) = (corners[t], corners[t + 1], corners[t + 2]);
            Assert.True(a != b && b != c && a != c, $"{what}: triangle {t / 3} repeats a vertex");
            foreach (var (from, to, other) in (ReadOnlySpan<(int, int, int)>)[(a, b, c), (b, c, a), (c, a, b)])
            {
                Assert.True(edges.TryAdd((from, to), t), $"{what}: edge {from}-{to} is used twice in one direction");

                // Around vertex `from`, this triangle leads from `to` to `other`.
                if (!fans.TryGetValue(from, out var fan))
                {
                    fans[from] = fan = [];
                }

                Assert.True(fan.TryAdd(to, other), $"{what}: vertex {from} has a non-manifold fan");
            }

            var (pa, pb, pc) = (level.Vertices[(int)indices[t]].Position, level.Vertices[(int)indices[t + 1]].Position, level.Vertices[(int)indices[t + 2]].Position);
            volume += Vector3.Dot(pa, Vector3.Cross(pb, pc));
        }

        foreach (var (from, to) in edges.Keys)
        {
            Assert.True(edges.ContainsKey((to, from)), $"{what}: edge {from}-{to} has no twin, so the surface is open");
        }

        foreach (var (vertex, fan) in fans)
        {
            var start = fan.Keys.First();
            var next = start;
            var steps = 0;
            do
            {
                next = fan[next];
                steps++;
            }
            while (next != start && steps <= fan.Count);
            Assert.True(steps == fan.Count, $"{what}: the triangles around vertex {vertex} form more than one fan");
        }

        Assert.True(volume > 0, $"{what}: the surface faces inwards");
    }

    // The supporting planes of the hull of some points, outward normals unit: by brute force over triples, an oracle
    // independent of the Generator's hull.
    private static List<(Vector3 Normal, float Offset)> HullPlanes(ReadOnlySpan<Vector3> points, float size)
    {
        var planes = new List<(Vector3, float)>();
        for (var i = 0; i < points.Length; i++)
        {
            for (var j = i + 1; j < points.Length; j++)
            {
                for (var k = j + 1; k < points.Length; k++)
                {
                    var normal = Vector3.Cross(points[j] - points[i], points[k] - points[i]);
                    if (normal.Length() < size * size * 1e-8f)
                    {
                        continue;
                    }

                    normal = Vector3.Normalize(normal);
                    var (above, below) = (false, false);
                    foreach (var p in points)
                    {
                        var side = Vector3.Dot(normal, p - points[i]);
                        above |= side > size * 1e-7f;
                        below |= side < -size * 1e-7f;
                    }

                    if (!(above && below))
                    {
                        var outward = above ? -normal : normal;
                        planes.Add((outward, Vector3.Dot(outward, points[i])));
                    }
                }
            }
        }

        Assert.True(planes.Count >= 4, "the hull's points span no volume");
        return planes;
    }
}
