using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Trees;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Trees;

public sealed class TreeGeneratorTests
{
    private const int Scratch = 16 << 20;

    private static readonly string[] Names = ["broadleaf", "conifer", "birch"];

    public static TheoryData<string> Species => new(Names);

    // Each stage of each species is pinned: the skeleton with its colliders, every level's mesh, and the wind words.
    [Theory]
    [InlineData("broadleaf", "skeleton", "7d09d03304dc9e192a3ebc7f1b6a6425")]
    [InlineData("broadleaf", "level0", "5e095af48a20ae32c713caacec0f1869")]
    [InlineData("broadleaf", "level1", "17f0a5f0c6c7b156cf401d130ebdc54d")]
    [InlineData("broadleaf", "level2", "a3a411b06828455607ca2d82a0f1ae8b")]
    [InlineData("broadleaf", "level3", "c04b9711aace70c595e626698dc6eab4")]
    [InlineData("broadleaf", "wind", "621150a4af40650272039a6778bf9a14")]
    [InlineData("conifer", "skeleton", "5ad671bb2ee9f8ca50c49b9b61c1f4d7")]
    [InlineData("conifer", "level0", "18bb3bdbff1cbd7901ce9235c467196e")]
    [InlineData("conifer", "level1", "915be04dbe1ef7fcbacf10e087a851eb")]
    [InlineData("conifer", "level2", "cefabb5be0a19e027720625072d2f8d7")]
    [InlineData("conifer", "level3", "cd561071b04d29f06b4af79d57125ece")]
    [InlineData("conifer", "wind", "6511a5baf9b59e2c01461fe0bf9330ec")]
    [InlineData("birch", "skeleton", "8edd15c599bee3fa20acab52e9daa847")]
    [InlineData("birch", "level0", "208fea1cba27172c6056c0a776b7c3c4")]
    [InlineData("birch", "level1", "284099db355e3d07933812238cfa7465")]
    [InlineData("birch", "level2", "3c111a54bbe4ac9b24caf483c7951c47")]
    [InlineData("birch", "level3", "a90368e9634ac76af367380cd1cf694e")]
    [InlineData("birch", "wind", "31abf18d1b0a9e6a5f74c3ac71d6921c")]
    [InlineData("broadleaf-low-poly", "level1", "bf5d5d190593e3c79e84d4bd176649a2")]
    public void Species_FixedSeed_EachStageIsPinned(string species, string stage, string hash)
    {
        GoldenTest.Check(new TreeGenerator(), Recipe(species, 7), version: 1, hash, (tree, golden) =>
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
        }, Scratch);
    }

    // A bush grows on the tree code: its skeleton, near and far levels and wind words are pinned like a tree's.
    [Theory]
    [InlineData("skeleton", "ff10027187196020706951d2e8798e60")]
    [InlineData("level0", "6284019d8614dca73d4a51eb47fec6f1")]
    [InlineData("level1", "16a81c69103eeedb2f69a3f1e87988ff")]
    [InlineData("wind", "6d987eae6aef7ed513d0f13c57c919c4")]
    public void Bush_FixedSeed_EachStageIsPinned(string stage, string hash)
    {
        GoldenTest.Check(new BushGenerator(), BushSpecies.Shrub(Seed.From(7)), version: 1, hash, (bush, golden) =>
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
        }, Scratch);
    }

    // Every level keeps its budget to within 30%, costs less than the one before, and casts Level 0's silhouette to
    // within 15% seen along each axis (opposite axes see the same silhouette), for 1,000 Seeds of each species. A bush's
    // one far mesh is Levels 1 to 3 and keeps Level 3's budget. A low-poly bush's far mesh, at 175 triangles, covers
    // 85 to 88% of its Level 0, so its silhouette is not held to this (docs/design/procedural-content.md, "Bushes").
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Species))]
    [InlineData("broadleaf-low-poly")]
    [InlineData("bush")]
    [InlineData("bush-low-poly")]
    public void Species_AnySeed_LevelsKeepTheirBudgetsAndSilhouette(string species)
    {
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (seed, _, scratch) =>
        {
            scratch.Reset();
            var (tree, details) = Grow(species, (ulong)seed, scratch);
            var levels = tree.Mesh.Levels;
            var first = levels[0];
            var bush = species.StartsWith("bush", StringComparison.Ordinal);
            for (var l = 0; l < levels.Length; l++)
            {
                var budget = details.Of(bush && l > 0 ? 3 : l);
                Assert.InRange(levels[l].Triangles, (int)(0.7 * budget) + 1, budget);
                var shared = bush && l > 1 && ReferenceEquals(levels[l], levels[1]);
                Assert.True(l == 0 || shared || levels[l].Triangles < levels[l - 1].Triangles, $"{species} Seed {seed}: Level {l} is not cheaper than Level {l - 1}.");
                for (var axis = 0; axis < 3 && species != "bush-low-poly"; axis++)
                {
                    var ratio = Silhouette.Coverage(levels[l], axis, first.BoundsMin, first.BoundsMax) / Silhouette.Coverage(first, axis, first.BoundsMin, first.BoundsMax);
                    Assert.True(Math.Abs(ratio - 1) <= 0.15, $"{species} Seed {seed}: Level {l} covers {ratio:P0} of Level 0 along axis {axis}.");
                }
            }

            return scratch;
        }, _ => { });
    }

    // The branch weight is 0 on the trunk and rises along every limb from its parent's weight where it grows to 1 at its
    // tip, so a twig moves with its limb; bark never flutters and every leaf card's tip does.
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

                Assert.Equal(limb.Parent < 0 ? 0 : 1, nodes[limb.FirstNode + limb.NodeCount - 1].Lever, 1e-5f);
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
