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
    [InlineData(RockShape.Boulder, "0133c62e39c0a1b2d416a8736af7c459")]
    [InlineData(RockShape.Slab, "9b0a4f07fd830d9734cd921b23e82a07")]
    [InlineData(RockShape.Pebble, "18189e4087dc743d3edaa4f9208cc04e")]
    [InlineData(RockShape.CliffChunk, "159464108cdbc57f2e62e4f15234fbe7")]
    public void Shape_FixedSeed_PhysicsIsPinnedAndEveryLevelIsPure(RockShape shape, string hash)
    {
        // Both rocks that the check makes, level by level.
        var levels = new List<(int Level, string Hash)>();
        GoldenTest.Check(new RockGenerator(), RockRecipe.From(shape, Seed.From(7)), version: 2, hash, (bundle, golden) =>
        {
            golden.Add(bundle.Physics.Mass).Add<Vector3>([bundle.Physics.CentreOfMass]).Add(bundle.Physics.Hulls[0].Points);

            // Made without a mesh it is the same rock, to the bit: who only collides agrees with who draws.
            var alone = new RockColliderGenerator().Generate(RockRecipe.From(shape, Seed.From(7)), new GenContext(new GenScratch(Scratch)));
            Assert.Equal((bundle.Physics.Mass, bundle.Physics.CentreOfMass), (alone.Mass, alone.CentreOfMass));
            Assert.Equal(bundle.Physics.Hulls[0].Points, alone.Hulls[0].Points);
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                var level = bundle.Levels[n];
                using var one = new GoldenHash();
                levels.Add((n, one.Add(level.Vertices).Add(level.Indices).Add(level.Error).Add(level.SwitchScreenHeight).ToString()));
            }
        }, Scratch);

        Assert.Equal(2 * MeshBundle.LevelCount, levels.Count);
        Assert.Equal(levels.Take(MeshBundle.LevelCount), levels.Skip(MeshBundle.LevelCount));
    }

    // A rock takes a tiling texture on every side without smearing: no triangle shows it at under half its size, tangents lie
    // along the surface, and its shape, budgets and bounds are the old ones.
    [Theory]
    [InlineData(RockShape.Boulder)]
    [InlineData(RockShape.Slab)]
    public void WithBoxUvs_FitsATilingTextureToEveryTriangle(RockShape shape)
    {
        var rock = new RockGenerator().Generate(RockRecipe.From(shape, Seed.From(7)), new GenContext(new GenScratch(Scratch)));

        var mapped = rock.WithBoxUvs(metresPerTile: 1.5f);

        Assert.Equal((rock.BoundsMin, rock.BoundsMax, rock.Sphere, rock.Physics), (mapped.BoundsMin, mapped.BoundsMax, mapped.Sphere, mapped.Physics));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var (old, level) = (rock.Levels[n], mapped.Levels[n]);
            Assert.Equal((old.Triangles, old.Error, old.SwitchScreenHeight), (level.Triangles, level.Error, level.SwitchScreenHeight));
            Assert.True(n > 1 || level.Vertices.Length < 1.5 * old.Vertices.Length, $"level {n} grew from {old.Vertices.Length} to {level.Vertices.Length} vertices");
            var (area, shown) = (0.0, 0.0);
            for (var i = 0; i < level.Indices.Length; i += 3)
            {
                var (a, b, c) = (level.Vertices[(int)level.Indices[i]], level.Vertices[(int)level.Indices[i + 1]], level.Vertices[(int)level.Indices[i + 2]]);
                var real = Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length();
                var (u, v) = (b.TexCoord0 - a.TexCoord0, c.TexCoord0 - a.TexCoord0);
                var flat = Math.Abs((u.X * v.Y) - (u.Y * v.X)) * 1.5 * 1.5;
                Assert.True(real < 1e-6 || flat > 0.56 * real, $"level {n}, triangle {i / 3}: the texture is stretched {real / flat:F1} times");
                (area, shown) = (area + real, shown + flat);

                // The way u grows is the tangent's, and the bitangent runs against v, as normal maps have it. The side of the box
                // comes from the triangle, so where a corner's normal leans far from it only the triangle's own can tell.
                var (across, along) = ((((b.Position - a.Position) * v.Y) - ((c.Position - a.Position) * u.Y)) * Winding(u, v), (((c.Position - a.Position) * u.X) - ((b.Position - a.Position) * v.X)) * Winding(u, v));
                var normal = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
                if (real > 1e-6 && Vector3.Dot(a.Normal, normal) > 0.8f)
                {
                    var t = new Vector3(a.Tangent.X, a.Tangent.Y, a.Tangent.Z);
                    Assert.True(Vector3.Dot(t, across) > 0, $"level {n}, triangle {i / 3}: the tangent runs against u");
                    Assert.True(Vector3.Dot(Vector3.Cross(a.Normal, t) * a.Tangent.W, along) < 0, $"level {n}, triangle {i / 3}: the bitangent runs along v");
                }
            }

            Assert.InRange(shown / area, 0.75, 1);
            foreach (ref readonly var vertex in level.Vertices)
            {
                var tangent = new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z);
                Assert.Equal(1, tangent.Length(), 1e-3);
                Assert.Equal(0, Vector3.Dot(tangent, vertex.Normal), 1e-3);
            }
        }
    }

    private static float Winding(Vector2 u, Vector2 v) => Math.Sign((u.X * v.Y) - (u.Y * v.X));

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
                        if (!(outside <= size * 1e-6f))
                        {
                            // Not Assert.True, which writes its text for every vertex and plane, a third of this class's time.
                            Assert.Fail($"{recipe.Shape} seed {recipe.Seed}: a vertex lies {outside} m outside the hull");
                        }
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
