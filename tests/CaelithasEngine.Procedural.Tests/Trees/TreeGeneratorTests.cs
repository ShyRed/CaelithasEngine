using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Trees;

public sealed class TreeGeneratorTests
{
    private const int Scratch = 16 << 20;

    private static readonly string[] Names = ["broadleaf", "conifer", "birch"];

    public static TheoryData<string> Species => new(Names);

    // The skeleton with its colliders is Gameplay Output, pinned on every OS (ADR 0029). Every level's mesh and the wind
    // words are Visual Output: each must come out the same twice, and the budget, silhouette, wind and root properties
    // below hold them, with the Preview drift bound on the flora sheets; no hash pins them.
    [Theory]
    [InlineData("broadleaf", "skeleton", "00486eb31d7536928f6c3f351e16123d")]
    [InlineData("broadleaf", "level0", null)]
    [InlineData("broadleaf", "level1", null)]
    [InlineData("broadleaf", "level2", null)]
    [InlineData("broadleaf", "level3", null)]
    [InlineData("broadleaf", "wind", null)]
    [InlineData("conifer", "skeleton", "61fb48e4e4de6193f00805dc4558686b")]
    [InlineData("conifer", "level0", null)]
    [InlineData("conifer", "level1", null)]
    [InlineData("conifer", "level2", null)]
    [InlineData("conifer", "level3", null)]
    [InlineData("conifer", "wind", null)]
    [InlineData("birch", "skeleton", "69f45c2d023196e94858b91699dcfaec")]
    [InlineData("birch", "level0", null)]
    [InlineData("birch", "level1", null)]
    [InlineData("birch", "level2", null)]
    [InlineData("birch", "level3", null)]
    [InlineData("birch", "wind", null)]
    [InlineData("broadleaf-low-poly", "level1", null)]
    public void Species_FixedSeed_SkeletonIsPinnedAndEveryStageIsPure(string species, string stage, string? hash)
    {
        Action<TreeBundle, GoldenHash> write = (tree, golden) =>
        {
            switch (stage)
            {
                case "skeleton":
                    golden.Add<TreeNode>(tree.Skeleton.Nodes).Add<TreeLimb>(tree.Skeleton.Limbs);
                    golden.Add(tree.Mesh.Physics.Mass).Add<CapsuleCollider>(tree.Mesh.Physics.Capsules);
                    break;
                case "wind":
                    foreach (var level in tree.Mesh.Levels)
                    {
                        golden.Add<uint>(level.Vertices.ToArray().Select(v => v.Color).ToArray());
                    }

                    break;
                default:
                    var detail = tree.Mesh.Levels[stage[^1] - '0'];
                    golden.Add<MeshFileVertex>(detail.Vertices).Add<uint>(detail.Indices).Add<MeshFileSubmesh>(detail.Submeshes);
                    break;
            }
        };

        if (hash is null)
        {
            GoldenTest.CheckPure(new TreeGenerator(), Recipe(species, 7), write, Scratch);
        }
        else
        {
            GoldenTest.Check(new TreeGenerator(), Recipe(species, 7), version: 3, hash, write, Scratch);
        }
    }

    // A bush grows on the tree code and splits like a tree: its skeleton with its colliders is pinned, and its near and
    // far levels and wind words are pure and held by the properties below.
    [Theory]
    [InlineData("skeleton", "ff10027187196020706951d2e8798e60")]
    [InlineData("level0", null)]
    [InlineData("level1", null)]
    [InlineData("wind", null)]
    public void Bush_FixedSeed_SkeletonIsPinnedAndEveryStageIsPure(string stage, string? hash)
    {
        Action<TreeBundle, GoldenHash> write = (bush, golden) =>
        {
            switch (stage)
            {
                case "skeleton":
                    golden.Add<TreeNode>(bush.Skeleton.Nodes).Add<TreeLimb>(bush.Skeleton.Limbs);
                    golden.Add(bush.Mesh.Physics.Mass).Add<CapsuleCollider>(bush.Mesh.Physics.Capsules);
                    break;
                case "wind":
                    golden.Add<uint>(bush.Mesh.Levels[0].Vertices.ToArray().Select(v => v.Color).ToArray());
                    golden.Add<uint>(bush.Mesh.Levels[1].Vertices.ToArray().Select(v => v.Color).ToArray());
                    break;
                default:
                    var detail = bush.Mesh.Levels[stage[^1] - '0'];
                    golden.Add<MeshFileVertex>(detail.Vertices).Add<uint>(detail.Indices).Add<MeshFileSubmesh>(detail.Submeshes);
                    break;
            }
        };

        if (hash is null)
        {
            GoldenTest.CheckPure(new BushGenerator(), BushSpecies.Shrub(Seed.From(7)), write, Scratch);
        }
        else
        {
            GoldenTest.Check(new BushGenerator(), BushSpecies.Shrub(Seed.From(7)), version: 1, hash, write, Scratch);
        }
    }

    // Every level keeps its budget to within 30%, costs less than the one before, and casts Level 0's silhouette to
    // within 15% seen along each axis (opposite axes see the same silhouette), for 1,000 Seeds of each species. A
    // tree's silhouette is what shows: each leaf card is cut out by its leaf-cluster atlas's alpha. Its cards follow its leaf
    // area, not its budget: Level 0 holds exactly the cards that area needs at the atlas's 40% coverage, unless they
    // would overrun its budget and it fills that instead, and only a level that draws every one of those cards may land
    // lower. A bush's single-leaf
    // cards are held as squares, as its mesher matches them. Its one far mesh is Levels 1 to 3 and keeps Level 3's
    // budget. A low-poly bush's far mesh, at 175 triangles, covers 85 to 88% of its Level 0, so its silhouette is not
    // held to this (docs/design/flora-generators.md, "Bushes").
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Species))]
    [InlineData("broadleaf-low-poly")]
    [InlineData("bush")]
    [InlineData("bush-low-poly")]
    public void Species_AnySeed_LevelsKeepTheirBudgetsAndSilhouette(string species)
    {
        var bush = species.StartsWith("bush", StringComparison.Ordinal);
        var leaves = bush ? null : Silhouette.LeafMask(Recipe(species, 0).Leaves);
        const float leafClusterCoverage = 0.4f;
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (seed, _, scratch) =>
        {
            scratch.Reset();
            var (tree, details) = Grow(species, (ulong)seed, scratch);
            var levels = tree.Mesh.Levels;
            var first = levels[0];
            var needed = 0;
            if (!bush)
            {
                var recipe = Recipe(species, (ulong)seed);
                var crown = recipe.CrownRadius * recipe.Height;
                var leafArea = recipe.LeafAreaIndex * MathF.PI * crown * crown;
                needed = (int)MathF.Ceiling(leafArea / (leafClusterCoverage * recipe.LeafCluster * recipe.LeafCluster));
            }

            for (var l = 0; l < levels.Length; l++)
            {
                var budget = details.Of(bush && l > 0 ? 3 : l);
                var leafTriangles = LeafTriangles(levels[l]);
                var everyCard = !bush && leafTriangles == (l == 0 ? 2 * needed : LeafTriangles(first));
                Assert.InRange(levels[l].Triangles, everyCard ? 1 : (int)(0.7 * budget) + 1, budget);
                var shared = bush && l > 1 && ReferenceEquals(levels[l], levels[1]);
                Assert.True(l == 0 || shared || levels[l].Triangles < levels[l - 1].Triangles, $"{species} Seed {seed}: Level {l} is not cheaper than Level {l - 1}.");
                for (var axis = 0; axis < 3 && species != "bush-low-poly"; axis++)
                {
                    var ratio = Silhouette.Coverage(levels[l], axis, first.BoundsMin, first.BoundsMax, leaves) / Silhouette.Coverage(first, axis, first.BoundsMin, first.BoundsMax, leaves);
                    Assert.True(Math.Abs(ratio - 1) <= 0.15, $"{species} Seed {seed}: Level {l} covers {ratio:P0} of Level 0 along axis {axis}.");
                }
            }

            return scratch;
        }, _ => { });
    }

    // The branch weight is 0 on the trunk and its roots and rises along every limb from its parent's weight where it grows
    // to 1 at its tip, so a twig moves with its limb; bark never flutters and every leaf card's tip does.
    [Theory]
    [MemberData(nameof(Species))]
    [InlineData("bush")]
    [InlineData("bush-low-poly")]
    public void Species_AnySeed_WindWeightsRiseFromTheTrunk(string species)
    {
        Gen.ULong.Sample(seed =>
        {
            var (tree, _) = Grow(species, seed, new GenScratch(Scratch));
            var nodes = tree.Skeleton.Nodes;
            foreach (var limb in tree.Skeleton.Limbs)
            {
                var root = limb.Parent < 0 ? 0 : LeverAt(nodes, tree.Skeleton.Limbs[limb.Parent], nodes[limb.FirstNode].Position);
                Assert.Equal(root, nodes[limb.FirstNode].Lever, 1e-6f);
                for (var k = 1; k < limb.NodeCount; k++)
                {
                    Assert.True(nodes[limb.FirstNode + k].Lever >= nodes[limb.FirstNode + k - 1].Lever);
                }

                Assert.Equal(limb.Order == 0 ? 0 : 1, nodes[limb.FirstNode + limb.NodeCount - 1].Lever, 1e-5f);
            }

            foreach (var level in tree.Mesh.Levels)
            {
                foreach (var submesh in level.Submeshes)
                {
                    var flutter = level.Indices.Slice((int)submesh.FirstIndex, (int)submesh.IndexCount).ToArray().Select(i => (level.Vertices[(int)i].Color >> 16) & 0xFF).ToArray();
                    if (submesh.Material == TreeGenerator.BarkSlot)
                    {
                        Assert.All(flutter, f => Assert.Equal(0u, f));
                    }
                    else
                    {
                        Assert.Equal(255u, flutter.Max());
                    }
                }

                // The trunk's foot does not sway; a bush's lowest leaves may reach the ground, so a bush checks its bark only.
                var ground = species.StartsWith("bush", StringComparison.Ordinal)
                    ? level.Indices.Slice((int)level.Submeshes[0].FirstIndex, (int)level.Submeshes[0].IndexCount).ToArray().Select(i => level.Vertices[(int)i]).ToArray()
                    : level.Vertices.ToArray();
                var foot = ground.Where(v => v.Position.Y < 0.01f).ToArray();
                Assert.NotEmpty(foot);
                Assert.All(foot, v => Assert.Equal(0u, v.Color & 0xFF));
            }
        }, iter: 4);
    }

    // Roots start inside the trunk, end at least the Recipe's depth below the ground, and no root's bark (a buttress's
    // tall rings included) rises above the flare's top. Every level's foot reaches that deep too, so a slope meets bark,
    // while its bounds and sphere hold just what is above the ground, which sets its switch distance and the Impostor's
    // framing. Turned off, the trunk stands on the ground with no roots.
    [Theory]
    [MemberData(nameof(Species))]
    [InlineData("none")]
    public void Roots_AnySeed_StartInTheTrunkAndSinkBelowTheGround(string species)
    {
        Gen.ULong.Sample(seed =>
        {
            var recipe = species == "none"
                ? Recipe("broadleaf", seed) with { FlareStrength = 0, Roots = 0, RootDepth = 0 }
                : Recipe(species, seed) with { ButtressChance = 0.5f };
            var tree = new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));
            var nodes = tree.Skeleton.Nodes;
            var limbs = tree.Skeleton.Limbs;
            var (r, depth, top) = (recipe.TrunkRadius, recipe.RootDepth * recipe.TrunkRadius, recipe.FlareHeight * recipe.TrunkRadius);
            var trunk = nodes.Slice(limbs[0].FirstNode, limbs[0].NodeCount).ToArray();
            var axisNode = (float y) => trunk.MinBy(n => Math.Abs(n.Position.Y - y));
            var axis = (float y) => axisNode(y).Position;
            var roots = limbs.ToArray().Where(l => l.Order == 0 && l.Parent == 0).ToArray();
            Assert.Equal(recipe.Roots, roots.Length);
            foreach (var root in roots)
            {
                var start = nodes[root.FirstNode].Position;
                Assert.True(Across(start, axis(start.Y)) < r, $"Seed {seed}: a root starts outside the trunk.");
                var tip = nodes[root.FirstNode + root.NodeCount - 1];
                Assert.True(tip.Position.Y + tip.Radius <= -depth + 1e-5f, $"Seed {seed}: a root's tip is {tip.Position.Y + tip.Radius} m high.");
            }

            // Below the crown, still bark beyond the flare's widest ring is a root's: limbs grow from the crown and sway.
            var level0 = tree.Mesh.Levels[0];
            foreach (var vertex in level0.Vertices)
            {
                var p = vertex.Position;
                if ((vertex.Color & 0xFF) == 0 && p.Y > 0 && p.Y < 0.5f * recipe.CrownBase * recipe.Height && Across(p, axis(p.Y)) > (1 + recipe.FlareStrength) * r * 1.01f)
                {
                    Assert.True(p.Y <= top + 1e-4f, $"Seed {seed}: a root's bark is {p.Y} m high, over the flare's top at {top} m.");
                }
            }

            // A root's open first ring stays inside the trunk, tall rings included, on both levels that draw roots: every
            // open edge of still bark between the ground and the flare's top lies inside the trunk's inscribed polygon
            // (6 sides on Level 1), so no root shows a lip where it leaves the bark, from any side.
            for (var l = 0; l < 2 && species != "none"; l++)
            {
                foreach (var p in OpenStillBark(tree.Mesh.Levels[l]).Where(p => p.Y > 0.01f && p.Y < top))
                {
                    var trunkRadius = axisNode(p.Y).Radius;
                    var flare = p.Y < top ? 1 + (recipe.FlareStrength * (1 - (p.Y / top)) * (1 - (p.Y / top))) : 1;
                    var inside = 0.86f * trunkRadius * flare;
                    Assert.True(Across(p, axis(p.Y)) <= inside, $"Seed {seed}: Level {l} has an open edge of a root {Across(p, axis(p.Y)) / inside:P0} of the way out to the trunk's surface, {p.Y} m up.");
                }
            }

            var (box, sphere) = ((level0.BoundsMin, level0.BoundsMax), level0.Sphere);
            foreach (var vertex in level0.Vertices.ToArray().Where(v => v.Position.Y >= 0))
            {
                var p = vertex.Position;
                Assert.True(p.X >= box.BoundsMin.X && p.Y >= box.BoundsMin.Y && p.Z >= box.BoundsMin.Z && p.X <= box.BoundsMax.X && p.Y <= box.BoundsMax.Y && p.Z <= box.BoundsMax.Z);
                Assert.True(System.Numerics.Vector3.Distance(p, new(sphere.X, sphere.Y, sphere.Z)) <= sphere.W * 1.000001f, $"Seed {seed}: Level 0's sphere misses bark above the ground.");
            }

            foreach (var level in tree.Mesh.Levels)
            {
                var lowest = level.Vertices.ToArray().Min(v => v.Position.Y);
                Assert.InRange(lowest, species == "none" ? -0.1f * r : float.MinValue, species == "none" ? 0 : -depth + 1e-4f);
                Assert.True(level.BoundsMin.Y >= 0, $"Seed {seed}: a level is bounded {-level.BoundsMin.Y} m below the ground.");
            }
        }, iter: 6);

        static float Across(System.Numerics.Vector3 a, System.Numerics.Vector3 b) => System.Numerics.Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
    }

    // The ends of every edge of a level's still bark (Wind lever 0) that only one triangle uses, counting vertices at
    // the same place as one, so a tube's seam is not an edge.
    private static IEnumerable<System.Numerics.Vector3> OpenStillBark(DetailLevel level)
    {
        var vertices = level.Vertices.ToArray();
        var key = (int v) => (MathF.Round(vertices[v].Position.X, 4), MathF.Round(vertices[v].Position.Y, 4), MathF.Round(vertices[v].Position.Z, 4));
        var edges = new Dictionary<((float, float, float), (float, float, float)), (int Count, int A, int B)>();
        foreach (var submesh in level.Submeshes.ToArray().Where(s => s.Material == TreeGenerator.BarkSlot))
        {
            var indices = level.Indices.Slice((int)submesh.FirstIndex, (int)submesh.IndexCount).ToArray();
            for (var t = 0; t < indices.Length; t += 3)
            {
                for (var e = 0; e < 3; e++)
                {
                    var (a, b) = ((int)indices[t + e], (int)indices[t + ((e + 1) % 3)]);
                    var (ka, kb) = (key(a), key(b));
                    var edge = ka.CompareTo(kb) < 0 ? (ka, kb) : (kb, ka);
                    edges[edge] = edges.TryGetValue(edge, out var seen) ? (seen.Count + 1, a, b) : (1, a, b);
                }
            }
        }

        foreach (var (count, a, b) in edges.Values)
        {
            if (count == 1 && (vertices[a].Color & 0xFF) == 0 && (vertices[b].Color & 0xFF) == 0)
            {
                yield return vertices[a].Position;
                yield return vertices[b].Position;
            }
        }
    }

    // Colliders are capsules fitted to the skeleton: four to six up the trunk, then up to eight on limbs, none wider
    // than the trunk's foot and none outside the tree's bounds.
    [Theory]
    [InlineData(TreeColliders.None, 0, 0)]
    [InlineData(TreeColliders.Trunk, 4, 6)]
    [InlineData(TreeColliders.Limbs, 4, 14)]
    public void Colliders_AnySeed_AreCapsulesOnTheSkeleton(TreeColliders mode, int least, int most)
    {
        Gen.Select(Gen.ULong, Gen.Int[0, 2]).Sample((seed, species) =>
        {
            var recipe = Recipe(Names[species], seed) with { Colliders = mode };
            var tree = new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));
            var physics = tree.Mesh.Physics;
            Assert.InRange(physics.Capsules.Length, least, most);
            Assert.True(physics.Mass > 0);
            var (min, max) = (tree.Mesh.BoundsMin, tree.Mesh.BoundsMax);
            foreach (var capsule in physics.Capsules)
            {
                Assert.InRange(capsule.Radius, 1e-4f, recipe.TrunkRadius * 1.3f);
                foreach (var end in (ReadOnlySpan<System.Numerics.Vector3>)[capsule.A, capsule.B])
                {
                    Assert.True(end.X >= min.X && end.Y >= min.Y && end.Z >= min.Z && end.X <= max.X && end.Y <= max.Y && end.Z <= max.Z);
                }
            }
        }, iter: 6);
    }

    // Every Recipe the Generator accepts grows a tree within its budgets, down to the extremes it allows.
    [Theory]
    [InlineData("conifer", "no-twigs")]
    [InlineData("broadleaf", "smallest-budgets")]
    [InlineData("conifer", "smallest-low-poly")]
    public void Recipe_ExtremeButValid_GrowsWithinItsBudgets(string species, string edit)
    {
        var least = TreeGenerator.MinLevelBudget;
        var basis = Recipe(species, 11);
        var recipe = basis with
        {
            Twigs = edit == "no-twigs" ? 0 : basis.Twigs,
            Details = edit switch
            {
                "smallest-budgets" => new DetailBudgets(least, least, least, least),
                "smallest-low-poly" => DetailBudgets.Tree with { Level3 = 4 * least, LowPoly = true },
                _ => DetailBudgets.Tree,
            },
        };

        var levels = new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))).Mesh.Levels;

        for (var l = 0; l < levels.Length; l++)
        {
            Assert.InRange(levels[l].Triangles, 1, recipe.Details.Of(l));
        }
    }

    // Budgets the mesher cannot meet are refused up front, naming the rule, rather than failing part way.
    [Theory]
    [InlineData(20_000, 6_000, 1_500, 31, false)]
    [InlineData(20_000, 6_000, 1_500, 127, true)]
    [InlineData(6_000, 20_000, 1_500, 300, false)]
    public void Recipe_BudgetsTheMesherCannotMeet_AreRefused(int level0, int level1, int level2, int level3, bool lowPoly)
    {
        var recipe = Recipe("broadleaf", 11) with { Details = new DetailBudgets(level0, level1, level2, level3) { LowPoly = lowPoly } };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))));

        Assert.Contains("none over the level before it", error.Message, StringComparison.Ordinal);
    }

    // Leaf cards sized for Leaf Clusters need an atlas that draws them, and single-leaf cards one that does not, so a
    // tree never shows one leaf on a half-metre card or a whole twig on a leaf-sized one.
    [Theory]
    [InlineData(0.5f, "Leaf", "leaf-cluster atlas")]
    [InlineData(0f, "Twig", "single-leaf atlas")]
    [InlineData(0f, "baked", "single-leaf atlas")]
    public void Recipe_LeafCardsUnlikeTheirAtlas_AreRefused(float leafCluster, string leaves, string rule)
    {
        var atlas = leaves == "baked" ? TwigMaterials.Atlas(TwigSpecies.Broadleaf(Seed.From(22)) with { Size = 64 })
            : MaterialRecipe.From(Enum.Parse<MaterialTemplate>(leaves), Seed.From(22), 256);
        var recipe = Recipe("broadleaf", 11) with { LeafCluster = leafCluster, Leaves = atlas };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))));

        Assert.Contains(rule, error.Message, StringComparison.Ordinal);
    }

    private static int LeafTriangles(DetailLevel level)
    {
        var triangles = 0;
        foreach (var submesh in level.Submeshes)
        {
            triangles += submesh.Material == TreeGenerator.LeafSlot ? (int)submesh.IndexCount / 3 : 0;
        }

        return triangles;
    }

    // A tree or a bush, and its budgets.
    internal static (TreeBundle Tree, DetailBudgets Details) Grow(string species, ulong seed, GenScratch scratch)
    {
        var context = new GenContext(scratch);
        if (species.StartsWith("bush", StringComparison.Ordinal))
        {
            var bush = BushSpecies.Shrub(Seed.From(seed));
            bush = species == "bush-low-poly" ? bush with { Details = DetailBudgets.Bush with { LowPoly = true } } : bush;
            return (new BushGenerator().Generate(bush, context), bush.Details);
        }

        var recipe = Recipe(species, seed);
        return (new TreeGenerator().Generate(recipe, context), recipe.Details);
    }

    internal static TreeRecipe Recipe(string species, ulong seed) => species switch
    {
        "broadleaf" => TreeSpecies.Broadleaf(Seed.From(seed)),
        "conifer" => TreeSpecies.Conifer(Seed.From(seed)),
        "birch" => TreeSpecies.Birch(Seed.From(seed)),
        "broadleaf-low-poly" => TreeSpecies.Broadleaf(Seed.From(seed)) with { Details = DetailBudgets.Tree with { LowPoly = true } },
        _ => throw new ArgumentOutOfRangeException(nameof(species), species, "Pick broadleaf, conifer, birch or broadleaf-low-poly."),
    };

    // The branch weight on a limb's axis at the node nearest to a point on it.
    private static float LeverAt(ReadOnlySpan<TreeNode> nodes, TreeLimb limb, System.Numerics.Vector3 point)
    {
        var (best, lever) = (float.MaxValue, 0f);
        for (var k = 0; k < limb.NodeCount; k++)
        {
            var d = System.Numerics.Vector3.DistanceSquared(nodes[limb.FirstNode + k].Position, point);
            if (d < best)
            {
                (best, lever) = (d, nodes[limb.FirstNode + k].Lever);
            }
        }

        return lever;
    }
}

/// <summary>A tree allocates nothing but its output, measured alone so other tests' allocations do not count.</summary>
[Collection(SerialTests.Name)]
public sealed class TreeAllocationTests
{
    private const int Scratch = 16 << 20;

    // With its scratch memory warm, a tree allocates only its output: the levels' arrays, the skeleton and the colliders,
    // plus their object headers and the bundle objects (about 1.5 KB). The least of a few runs is taken, because a GC
    // or tiered JIT can land in any one run and count several KB against this thread (once 9.5 KB on Linux CI); an
    // allocation the Generator makes recurs in every run.
    // Bushes and grass clumps are held to the same rule.
    [Theory]
    [InlineData("tree")]
    [InlineData("bush")]
    [InlineData("grass")]
    public void Generate_WarmScratch_AllocatesOnlyItsOutput(string kind)
    {
        var context = new GenContext(new GenScratch(Scratch));
        Func<long> generate = kind switch
        {
            "bush" => Measure(new BushGenerator(), BushSpecies.Shrub(Seed.From(3)), context, bush => Payload(bush.Skeleton, bush.Mesh)),
            "grass" => Measure(new GrassGenerator(), GrassSpecies.Flowers(Seed.From(3)), context, clump => Payload(null, clump)),
            _ => Measure(new TreeGenerator(), TreeSpecies.Broadleaf(Seed.From(3)), context, tree => Payload(tree.Skeleton, tree.Mesh)),
        };
        _ = generate();
        var (least, payload) = (long.MaxValue, 0L);
        for (var run = 0; run < 3; run++)
        {
            context.Scratch.Reset();
            var before = GC.GetAllocatedBytesForCurrentThread();
            payload = generate();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.InRange(least, payload, payload + 4096);
    }

    // Runs the Generator and returns its output's payload. Counting the payload runs inside the measured window, so it
    // only reads array lengths and allocates nothing.
    private static Func<long> Measure<TRecipe, TOutput>(Generator<TRecipe, TOutput> generator, TRecipe recipe, GenContext context, Func<TOutput, long> payload)
        where TRecipe : IRecipe
    {
        TOutput? last = default;
        return () =>
        {
            last = generator.Generate(recipe, context);
            return payload(last);
        };
    }

    private static long Payload(TreeSkeleton? skeleton, MeshBundle mesh)
    {
        var payload = ((skeleton?.Nodes.Length ?? 0) * 24L) + ((skeleton?.Limbs.Length ?? 0) * 24L) + (mesh.Physics.Capsules.Length * 28L);
        DetailLevel? previous = null;
        foreach (var level in mesh.Levels)
        {
            if (ReferenceEquals(level, previous))
            {
                continue;
            }

            previous = level;
            payload += (level.Vertices.Length * 64L) + (level.Indices.Length * 4L) + (level.Submeshes.Length * 32L) + (level.Meshlets.Length * 64L)
                + (level.MeshletVertices.Length * 4L) + level.MeshletTriangles.Length;
        }

        return payload;
    }
}
