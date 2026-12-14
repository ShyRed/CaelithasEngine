using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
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

    // Every level keeps its budget to within 30%, costs less than the one before, and casts Level 0's silhouette to
    // within 15% seen along each axis (opposite axes see the same silhouette), for 1,000 Seeds of each species.
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Species))]
    [InlineData("broadleaf-low-poly")]
    public void Species_AnySeed_LevelsKeepTheirBudgetsAndSilhouette(string species)
    {
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (seed, _, scratch) =>
        {
            scratch.Reset();
            var recipe = Recipe(species, (ulong)seed);
            var tree = new TreeGenerator().Generate(recipe, new GenContext(scratch));
            var levels = tree.Mesh.Levels;
            var first = levels[0];
            for (var l = 0; l < levels.Length; l++)
            {
                var budget = recipe.Details.Of(l);
                Assert.InRange(levels[l].Triangles, (int)(0.7 * budget) + 1, budget);
                Assert.True(l == 0 || levels[l].Triangles < levels[l - 1].Triangles, $"{species} Seed {seed}: Level {l} is not cheaper than Level {l - 1}.");
                for (var axis = 0; axis < 3; axis++)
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
    public void Species_AnySeed_WindWeightsRiseFromTheTrunk(string species)
    {
        Gen.ULong.Sample(seed =>
        {
            var tree = new TreeGenerator().Generate(Recipe(species, seed), new GenContext(new GenScratch(Scratch)));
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

                // The trunk's foot does not sway.
                var foot = level.Vertices.ToArray().Where(v => v.Position.Y < 0.01f).ToArray();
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
    [Fact]
    public void Generate_WarmScratch_AllocatesOnlyItsOutput()
    {
        var context = new GenContext(new GenScratch(Scratch));
        var recipe = TreeSpecies.Broadleaf(Seed.From(3));
        var generator = new TreeGenerator();
        _ = generator.Generate(recipe, context);
        var (least, payload) = (long.MaxValue, 0L);
        for (var run = 0; run < 3; run++)
        {
            context.Scratch.Reset();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var tree = generator.Generate(recipe, context);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            payload = Payload(tree);
        }

        Assert.InRange(least, payload, payload + 4096);
    }

    private static long Payload(TreeBundle tree)
    {
        var payload = (tree.Skeleton.Nodes.Length * 24L) + (tree.Skeleton.Limbs.Length * 24L) + (tree.Mesh.Physics.Capsules.Length * 28L);
        foreach (var level in tree.Mesh.Levels)
        {
            payload += (level.Vertices.Length * 64L) + (level.Indices.Length * 4L) + (level.Submeshes.Length * 32L) + (level.Meshlets.Length * 64L)
                + (level.MeshletVertices.Length * 4L) + level.MeshletTriangles.Length;
        }

        return payload;
    }
}
