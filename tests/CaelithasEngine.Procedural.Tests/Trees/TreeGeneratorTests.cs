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
    [InlineData("broadleaf", "3e4f6c3c8e2b12d9b0e57f8df840990a")]
    [InlineData("conifer", "72637e26a5a3134534fe4c82bf533c27")]
    [InlineData("birch", "41c19e26f3f180f5798ec9db9e111d29")]
    [InlineData("broadleaf-low-poly", null)]
    [InlineData("broadleaf-interior", "d0f9c6e8629934c44b40299af79da6f4")]
    [InlineData("conifer-edge", "a0a1bc460fbfaa39eae398bbe204d2d8")]
    [InlineData("conifer-interior", "d0a10646b396c7c144bf7ec1d5bbd2ce")]
    public void Species_FixedSeed_SkeletonIsPinnedAndEveryStageIsPure(string species, string? hash)
    {
        // Both trees that the check grows, stage by stage.
        var stages = new List<(string Stage, string Hash)>();
        Action<TreeBundle, GoldenHash> write = (tree, golden) =>
        {
            golden.Add<TreeNode>(tree.Skeleton.Nodes).Add<TreeLimb>(tree.Skeleton.Limbs).Add<float>(tree.Skeleton.Light);
            golden.Add(tree.Mesh.Physics.Mass).Add<CapsuleCollider>(tree.Mesh.Physics.Capsules);
            AssertSame(tree.Mesh.Physics, new TreeColliderGenerator().Generate(Recipe(species, 7), new GenContext(new GenScratch(Scratch))));
            for (var level = 0; level <= MeshBundle.LevelCount; level++)
            {
                var detail = level < MeshBundle.LevelCount ? tree.Mesh.Levels[level] : tree.Mesh.Caster!;
                Note(level < MeshBundle.LevelCount ? $"level {level}" : "caster", one => one.Add<MeshFileVertex>(detail.Vertices).Add<uint>(detail.Indices).Add<MeshFileSubmesh>(detail.Submeshes));
            }

            Note("wind", one =>
            {
                foreach (var level in tree.Mesh.Levels)
                {
                    one.Add<uint>(level.Vertices.ToArray().Select(v => v.Color).ToArray());
                }
            });
        };

        if (hash is null)
        {
            GoldenTest.CheckPure(new TreeGenerator(), Recipe(species, 7), write, Scratch);
        }
        else
        {
            GoldenTest.Check(new TreeGenerator(), Recipe(species, 7), version: 8, hash, write, Scratch);
        }

        Assert.Equal(2 * (MeshBundle.LevelCount + 2), stages.Count);
        Assert.Equal(stages.Take(stages.Count / 2), stages.Skip(stages.Count / 2));

        void Note(string stage, Action<GoldenHash> add)
        {
            using var one = new GoldenHash();
            add(one);
            stages.Add((stage, one.ToString()));
        }
    }

    // Self-organising growth, every species open and in a stand, for 1,000 Seeds: the tree reaches its height within
    // its node budget, so its top is at the Recipe's height and no internode is stretched past the two steps a shoot's
    // internode may take (a step is SegmentLength, or a fiftieth of the height); every node keeps the pipe rule, a
    // limb's radius to the pipe exponent being the sum of its next node's and its laterals'; and every limb but the
    // trunk gathers at least the shedding threshold's light per internode, the rest having been shed, except the
    // trunk's own limbs in the kept top, which stay however dark (#275).
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("broadleaf")]
    [InlineData("broadleaf-interior")]
    [InlineData("birch")]
    [InlineData("birch-interior")]
    [InlineData("conifer")]
    [InlineData("conifer-edge")]
    public void SelfOrganised_AnySeed_KeepsItsBudgetAndPipeRuleAndShedsShadedLimbs(string species)
    {
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (seed, _, scratch) =>
        {
            scratch.Reset();
            var recipe = Recipe(species, (ulong)seed);
            var tree = new TreeGenerator().Generate(recipe, new GenContext(scratch));
            var (nodes, limbs, light) = (tree.Skeleton.Nodes.ToArray(), tree.Skeleton.Limbs.ToArray(), tree.Skeleton.Light.ToArray());
            var children = new List<(int Limb, int At)>();
            var top = 0f;
            for (var l = 0; l < limbs.Length; l++)
            {
                var limb = limbs[l];
                if (l > 0 && limb.Order == 0)
                {
                    continue; // a root
                }

                var kept = limb.Parent == 0 && nodes[limb.FirstNode].Position.Y > recipe.Height * (1 - recipe.KeptTop) * (1 - 1e-4f);
                Assert.True(l == 0 || kept || light[l] >= recipe.ShedThreshold * (1 - 1e-6f), $"{species} Seed {seed}: limb {l} gathers {light[l]} light per internode, under the threshold {recipe.ShedThreshold}.");
                Assert.True(float.IsFinite(light[l]) && light[l] <= 1 / Math.Min(Math.Min(recipe.LimbAxis.Internode, recipe.TwigAxis.Internode), recipe.TrunkAxis.Internode) * 8, $"{species} Seed {seed}: limb {l} gathers {light[l]} light per internode.");
                for (var k = 1; k < limb.NodeCount; k++)
                {
                    var internode = System.Numerics.Vector3.Distance(nodes[limb.FirstNode + k].Position, nodes[limb.FirstNode + k - 1].Position);
                    Assert.True(internode <= (2 * Math.Max(recipe.SegmentLength, recipe.Height / 50)) + 1e-4f, $"{species} Seed {seed}: an internode is {internode} m, stretched past two steps.");
                    top = Math.Max(top, nodes[limb.FirstNode + k].Position.Y);
                }

                // The laterals growing from each node: their first node sits on it.
                children.Clear();
                for (var c = l + 1; c < limbs.Length; c++)
                {
                    if (limbs[c].Parent == l && limbs[c].Order > 0)
                    {
                        var start = nodes[limbs[c].FirstNode].Position;
                        var at = Enumerable.Range(0, limb.NodeCount).First(k => nodes[limb.FirstNode + k].Position == start);
                        children.Add((c, at));
                    }
                }

                for (var k = 0; k < limb.NodeCount - 1; k++)
                {
                    var sum = MathF.Pow(nodes[limb.FirstNode + k + 1].Radius, recipe.PipeExponent);
                    foreach (var (c, at) in children)
                    {
                        sum += at == k ? MathF.Pow(nodes[limbs[c].FirstNode].Radius, recipe.PipeExponent) : 0;
                    }

                    var own = MathF.Pow(nodes[limb.FirstNode + k].Radius, recipe.PipeExponent);
                    Assert.True(MathF.Abs(own - sum) <= 1e-4f * own, $"{species} Seed {seed}: limb {l} node {k} breaks the pipe rule, {own} against {sum}.");
                }
            }

            Assert.Equal(recipe.Height, top, 1e-4f * recipe.Height);

            return scratch;
        }, _ => { });
    }

    // Crowns thin inside, and the light context shapes them (N7a and N7b, docs/research/nature-growth-reference.md and
    // nature-species-reference.md): over 32 Seeds, an open-grown tree's leaves in the inner half of its crown's
    // ellipsoid are under the row's share as dense as in the outer half (space colonisation filled a broadleaf's at
    // about 0.5; a spruce's cone is not hollow, so it has no bound); an open-grown crown ratio is within the row's
    // range and an interior tree's within its stand range, its lowest leaves higher by at least the row's share of the
    // height, and its crown at its widest at least the row's share of the height from the trunk; and an edge tree's
    // leaves lean towards the open side, +X, by over 4% of its height. A stand-grown spruce's live crown is 0.62 to 0.75
    // of its height, and its crown at least 0.08 of it wide in radius (N7c, docs/research/nature-forest-context.md),
    // not the narrow tuft N7b grew (#177). Whatever its light, each twentieth of a spruce's height from 10% to 30%
    // below the tip has leaves spanning at least the row's share of the height: a spire, not a tuft on a bare pole
    // (#275, docs/research/nature-spruce-tops.md).
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("broadleaf", 0.35, 0.75, 1.0, 0.4, 0.55, 0.15, 0.15, 0)]
    [InlineData("birch", 0.45, 0.7, 1.0, 0.45, 0.65, 0.08, 0.15, 0)]
    [InlineData("conifer", double.PositiveInfinity, 0.85, 1.0, 0.62, 0.75, 0.15, 0.08, 0.09)]
    public void SelfOrganised_FixedSeeds_CrownThinsInsideAndLightShapesIt(string species, double thinned, double openLeast, double openMost, double interiorLeast, double interiorMost, double raise, double interiorWidest, double spire)
    {
        var (thinning, openBase, interiorBase, lean, widest) = (0.0, 0.0, 0.0, 0.0, 0.0);
        const int seeds = 32;
        var spans = new double[3, 4];
        for (var seed = 0UL; seed < seeds; seed++)
        {
            var open = Leaves(Recipe(species, seed));
            thinning += InnerOverOuterDensity(open) / seeds;
            openBase += CrownBase(open) / seeds;
            var interior = Leaves(Recipe(species + "-interior", seed));
            interiorBase += CrownBase(interior) / seeds;
            widest += interior.Max(c => MathF.Sqrt((c.X * c.X) + (c.Z * c.Z))) / interior.Max(c => c.Y) / seeds;
            var edge = Leaves(Recipe(species + "-edge", seed));
            lean += edge.Average(c => c.X) / edge.Max(c => c.Y) / seeds;
            for (var band = 0; band < spans.GetLength(1); band++)
            {
                spans[0, band] += Span(open, band) / seeds;
                spans[1, band] += Span(interior, band) / seeds;
                spans[2, band] += Span(edge, band) / seeds;
            }
        }

        Assert.True(thinning < thinned, $"{species}: leaves inside the crown are {thinning:F2} times as dense as outside.");
        Assert.InRange(1 - openBase, openLeast, openMost);
        Assert.InRange(1 - interiorBase, interiorLeast, interiorMost);
        Assert.True(interiorBase >= openBase + raise, $"{species}: the crown starts at {openBase:P0} of the height in the open and {interiorBase:P0} inside a stand.");
        Assert.True(widest >= interiorWidest, $"{species}: a stand-grown crown reaches {widest:P1} of the height from the trunk.");
        Assert.True(lean > 0.04, $"{species}: an edge tree's leaves lean {lean:P1} of its height towards the open side.");
        var narrowest = spans.Cast<double>().Min();
        Assert.True(narrowest >= spire, $"{species}: 10% to 30% below the tip the leaves span only {narrowest:P1} of the height: {string.Join(", ", spans.Cast<double>().Select(s => $"{s:P1}"))} (open, interior, edge).");

        // How far the leaves in a twentieth of the height spread across, over the height; the first starts 10% down.
        static double Span(System.Numerics.Vector3[] leaves, int band)
        {
            var height = leaves.Max(c => c.Y);
            var across = leaves.Where(c => (int)MathF.Floor((height - c.Y) / height * 20) == band + 2).Select(c => c.Z).ToArray();
            return across.Length == 0 ? 0 : (across.Max() - across.Min()) / height;
        }

        static System.Numerics.Vector3[] Leaves(TreeRecipe recipe)
        {
            var level = new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))).Mesh.Levels[0];
            var leaves = level.Submeshes.ToArray().First(m => m.Material == TreeGenerator.LeafSlot);
            var indices = level.Indices.Slice((int)leaves.FirstIndex, (int)leaves.IndexCount).ToArray();
            var centres = new System.Numerics.Vector3[indices.Length / 6];
            for (var c = 0; c < centres.Length; c++)
            {
                centres[c] = 0.5f * (level.Vertices[(int)indices[6 * c]].Position + level.Vertices[(int)indices[(6 * c) + 2]].Position);
            }

            return centres;
        }

        // The crown's ellipsoid spans the 2nd to 98th percentile of the leaves on each axis; the inner half of its
        // radius holds an eighth of its volume, and the outer half the rest, with the few leaves beyond it.
        static double InnerOverOuterDensity(System.Numerics.Vector3[] leaves)
        {
            var (low, high) = (Percentile(leaves, 0.02f), Percentile(leaves, 0.98f));
            var (middle, half) = (0.5f * (low + high), 0.5f * (high - low));
            var inner = leaves.Count(c => ((c - middle) / half).Length() < 0.5f);
            var outer = leaves.Length - inner;
            return inner / (1.0 / 8) / (outer / (7.0 / 8));
        }

        static double CrownBase(System.Numerics.Vector3[] leaves) => Percentile(leaves, 0.02f).Y / leaves.Max(c => c.Y);

        static System.Numerics.Vector3 Percentile(System.Numerics.Vector3[] leaves, float q)
        {
            var at = (int)(q * (leaves.Length - 1));
            return new(leaves.Select(c => c.X).Order().ElementAt(at), leaves.Select(c => c.Y).Order().ElementAt(at), leaves.Select(c => c.Z).Order().ElementAt(at));
        }
    }

    // Each species' branches meet its targets by order (N7b, docs/research/nature-species-reference.md): over 16
    // open-grown Seeds, the mean insertion angle, length over the parent's and radius over the parent's, of the limbs
    // on the trunk and of their laterals, are each within the species' TreeTargets.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("broadleaf")]
    [InlineData("birch")]
    [InlineData("conifer")]
    public void Species_FixedSeeds_BranchesMeetTheirTargets(string species)
    {
        const int seeds = 16;
        var (angle, length, width) = (new double[2], new double[2], new double[2]);
        for (var seed = 0UL; seed < seeds; seed++)
        {
            var skeleton = new TreeGenerator().Generate(Recipe(species, seed), new GenContext(new GenScratch(Scratch))).Skeleton;
            for (var order = 1; order <= 2; order++)
            {
                var b = skeleton.Branching(order);
                (angle[order - 1], length[order - 1], width[order - 1]) = (angle[order - 1] + (b.Angle / seeds), length[order - 1] + (b.LengthRatio / seeds), width[order - 1] + (b.WidthRatio / seeds));
            }
        }

        var t = Recipe(species, 0).Targets;
        Within(angle[0], t.Angle.Order1, "order 1 angle");
        Within(angle[1], t.Angle.Order2, "order 2 angle");
        Within(length[0], t.LengthRatio.Order1, "order 1 length ratio");
        Within(length[1], t.LengthRatio.Order2, "order 2 length ratio");
        Within(width[0], t.WidthRatio.Order1, "order 1 width ratio");
        Within(width[1], t.WidthRatio.Order2, "order 2 width ratio");

        void Within(double value, (double Min, double Max) target, string what) =>
            Assert.True(value >= target.Min && value <= target.Max, $"{species}: {what} {value:F3} is outside {target.Min} to {target.Max}.");
    }

    // Colliders made without a mesh are the whole tree's, to the bit: who only collides agrees with who draws.
    private static void AssertSame(PhysicsDescription whole, PhysicsDescription alone)
    {
        Assert.Equal((whole.Mass, whole.CentreOfMass), (alone.Mass, alone.CentreOfMass));
        Assert.Equal(whole.Capsules, alone.Capsules);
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
                    AssertSame(bush.Mesh.Physics, new BushColliderGenerator().Generate(BushSpecies.Shrub(Seed.From(7)), new GenContext(new GenScratch(Scratch))));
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
    // area, not its budget: Level 0 holds exactly the cards that area needs at its footprint's coverage, unless they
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
                needed = (int)MathF.Ceiling(leafArea / (recipe.LeafClusterFootprint.Coverage * recipe.LeafCluster * recipe.LeafCluster));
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

            // A tree's Caster Level is opaque and still: everything in the bark slot, which no alpha test cuts, no wind
            // word, at most Level 3's budget, and Level 0's silhouette as the other levels keep it. A bush has none.
            var caster = tree.Mesh.Caster;
            Assert.Equal(bush, caster is null);
            if (caster is not null)
            {
                Assert.InRange(caster.Triangles, 1, details.Of(3));
                foreach (var submesh in caster.Submeshes)
                {
                    Assert.True(submesh.IndexCount == 0 || submesh.Material == TreeGenerator.BarkSlot, $"{species} Seed {seed}: the Caster Level draws slot {submesh.Material}.");
                }

                foreach (var vertex in caster.Vertices)
                {
                    Assert.Equal(0u, vertex.Color);
                }

                for (var axis = 0; axis < 3; axis++)
                {
                    var ratio = Silhouette.Coverage(caster, axis, first.BoundsMin, first.BoundsMax, leaves) / Silhouette.Coverage(first, axis, first.BoundsMin, first.BoundsMax, leaves);
                    Assert.True(Math.Abs(ratio - 1) <= 0.15, $"{species} Seed {seed}: the Caster Level covers {ratio:P0} of Level 0 along axis {axis}.");
                }
            }

            return scratch;
        }, _ => { });
    }

    // In every Detail Level and the Caster Level a limb's tube starts inside another tube, though a coarser level's tubes cut
    // across the bends of the skeleton: no piece of branch hangs loose (#415). Inside means within the inscribed circle of
    // the coarsest tube, a triangle, or 5 mm.
    [Theory]
    [MemberData(nameof(Species))]
    [InlineData("bush")]
    public void Species_FixedSeeds_LimbsStartInsideAnotherTube(string species)
    {
        var scratch = new GenScratch(Scratch);
        for (var seed = 1ul; seed <= 8; seed++)
        {
            scratch.Reset();
            var mesh = Grow(species, seed, scratch).Tree.Mesh;
            for (var l = 0; l <= mesh.Levels.Length; l++)
            {
                if ((l < mesh.Levels.Length ? mesh.Levels[l] : mesh.Caster) is not { } level)
                {
                    continue;
                }

                var tubes = Tubes(level);
                Assert.NotEmpty(tubes);
                var trunk = tubes.MaxBy(tube => tube.Max(ring => ring.Radius));
                foreach (var tube in tubes.Where(tube => tube != trunk))
                {
                    var clear = tubes.Where(other => other != tube).Min(other => Clear(tube[0].Centre, other));
                    Assert.True(clear <= 0.005f, $"{species} Seed {seed}: in Level {l} (4: the Caster Level) one of {tubes.Count} tubes starts {clear} m clear of every other.");
                }
            }
        }

        // How far a point lies outside a tube's inscribed circle.
        static float Clear(System.Numerics.Vector3 p, List<(System.Numerics.Vector3 Centre, float Radius)> tube)
        {
            var least = float.MaxValue;
            for (var r = 1; r < tube.Count; r++)
            {
                var axis = tube[r].Centre - tube[r - 1].Centre;
                var t = Math.Clamp(System.Numerics.Vector3.Dot(p - tube[r - 1].Centre, axis) / Math.Max(axis.LengthSquared(), 1e-12f), 0, 1);
                var radius = tube[r - 1].Radius + ((tube[r].Radius - tube[r - 1].Radius) * t);
                least = Math.Min(least, System.Numerics.Vector3.Distance(p, tube[r - 1].Centre + (t * axis)) - (0.5f * radius));
            }

            return least;
        }
    }

    // No leaf card is rooted in the trunk or flat against its bark, below the trunk's top, which carries leaves of its own: a
    // spruce's needle spray there read as one huge leaf. Every card is rooted outside the bark, and all but the few on twigs
    // that pass a trunk closely stand out by half their side, or by the trunk's radius where that is less.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_FixedSeeds_LeavesStandClearOfTheTrunk(string species)
    {
        var scratch = new GenScratch(Scratch);
        for (var seed = 1ul; seed <= 8; seed++)
        {
            scratch.Reset();
            var tree = Grow(species, seed, scratch).Tree;
            var recipe = Recipe(species, seed);
            var level = tree.Mesh.Levels[0];
            var trunk = tree.Skeleton.Nodes[..tree.Skeleton.Limbs[0].NodeCount].ToArray();
            var leaves = level.Submeshes.ToArray().First(s => s.Material == TreeGenerator.LeafSlot);
            var indices = level.Indices.Slice((int)leaves.FirstIndex, (int)leaves.IndexCount).ToArray();
            var (cards, close) = (0, 0);
            foreach (var corners in indices.Chunk(3).Select(t => t.Select(v => level.Vertices[(int)v]).ToArray()))
            {
                // Of a card's two triangles, the one that holds both corners at its stem.
                var stem = corners.Where(v => v.TexCoord0.Y > corners.Average(c => c.TexCoord0.Y)).ToArray();
                if (stem.Length != 2)
                {
                    continue;
                }

                cards++;
                var root = (stem[0].Position + stem[1].Position) / 2;
                if (root.Y > 0.75f * trunk[^1].Position.Y)
                {
                    continue;
                }

                var above = Math.Clamp(Array.FindIndex(trunk, n => n.Position.Y > root.Y), 1, trunk.Length - 1);
                var (from, to) = (trunk[above - 1], trunk[above]);
                var t = Math.Clamp((root.Y - from.Position.Y) / (to.Position.Y - from.Position.Y), 0, 1);
                var axis = System.Numerics.Vector3.Lerp(from.Position, to.Position, t);
                var radius = from.Radius + ((to.Radius - from.Radius) * t);
                var away = System.Numerics.Vector3.Distance(root, axis);
                Assert.True(away >= radius, $"{species} Seed {seed}: a leaf card at {root} is rooted {away} m from the axis of a trunk {radius} m in radius.");
                close += away < radius + Math.Min(0.5f * recipe.LeafCluster, radius) - 0.02f ? 1 : 0;
            }

            Assert.True(cards > 100, $"{species} Seed {seed}: only {cards} cards were found.");
            Assert.True(close <= cards / 200, $"{species} Seed {seed}: {close} of {cards} cards lie close to the bark.");
        }
    }

    // A welded level's bark tubes as rings, base to tip. A tube is the bark its triangles join; its rings' vertices share
    // their v, which rises along it. The Caster Level's leaf cards lie in the same slot, with two vertices to a v.
    private static List<List<(System.Numerics.Vector3 Centre, float Radius)>> Tubes(DetailLevel level)
    {
        var bark = level.Submeshes.ToArray().First(s => s.Material == TreeGenerator.BarkSlot);
        var indices = level.Indices.Slice((int)bark.FirstIndex, (int)bark.IndexCount);
        var joined = Enumerable.Range(0, level.Vertices.Length).ToArray();
        for (var i = 0; i < indices.Length; i += 3)
        {
            var root = Root((int)indices[i]);
            (joined[Root((int)indices[i + 1])], joined[Root((int)indices[i + 2])]) = (root, root);
        }

        var vertices = level.Vertices.ToArray();
        return
        [
            .. indices.ToArray().Distinct().GroupBy(v => Root((int)v))
                .Select(tube => tube.GroupBy(v => vertices[v].TexCoord0.Y).OrderBy(ring => ring.Key).Select(ring => ring.Select(v => vertices[v].Position).Distinct().ToArray()).ToArray())
                .Where(tube => tube[0].Length > 2)
                .Select(tube => tube.Select(ring =>
                {
                    var centre = ring.Aggregate((a, b) => a + b) / ring.Length;
                    return (centre, ring.Min(p => System.Numerics.Vector3.Distance(p, centre)));
                }).ToList()),
        ];

        int Root(int v)
        {
            while (joined[v] != v)
            {
                v = joined[v] = joined[joined[v]];
            }

            return v;
        }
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

    // Every Recipe the Generator accepts grows a tree within its budgets, down to the extremes it allows, and a
    // self-organised tree's top is at its height even when it grows tall or apical control lets laterals overtop it.
    [Theory]
    [InlineData("conifer", "no-twigs")]
    [InlineData("broadleaf", "smallest-budgets")]
    [InlineData("conifer", "smallest-low-poly")]
    [InlineData("broadleaf", "tall")]
    [InlineData("broadleaf", "decurrent")]
    [InlineData("broadleaf", "excurrent")]
    public void Recipe_ExtremeButValid_GrowsWithinItsBudgets(string species, string edit)
    {
        var least = TreeGenerator.MinLevelBudget;
        var basis = Recipe(species, 11);
        var recipe = basis with
        {
            Twigs = edit == "no-twigs" ? 0 : basis.Twigs,
            Height = edit == "tall" ? 30 : basis.Height,
            ApicalControl = edit switch { "decurrent" => 0.3f, "excurrent" => 0.7f, _ => basis.ApicalControl },
            Details = edit switch
            {
                "smallest-budgets" => new DetailBudgets(least, least, least, least),
                "smallest-low-poly" => DetailBudgets.Tree with { Level3 = 4 * least, LowPoly = true },
                _ => DetailBudgets.Tree,
            },
        };

        var tree = new TreeGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));
        var levels = tree.Mesh.Levels;

        for (var l = 0; l < levels.Length; l++)
        {
            Assert.InRange(levels[l].Triangles, 1, recipe.Details.Of(l));
        }

        if (recipe.Growth == TreeGrowth.SelfOrganising)
        {
            Assert.Equal(recipe.Height, tree.Skeleton.Nodes.ToArray().Max(n => n.Position.Y), 1e-4f * recipe.Height);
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

    // Each species' cards count from its baked atlas's footprint and its coarser levels hold their silhouette by it, so
    // the footprint its Recipe carries is the one measured on that atlas at the size the sample bakes.
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Species))]
    public void Species_Footprint_IsItsAtlasMeasured(string species)
    {
        var (twigs, footprint) = species switch
        {
            "broadleaf" => (TreeSpecies.BeechTwigs, TreeSpecies.BeechFootprint),
            "conifer" => (TreeSpecies.SpruceTwigs, TreeSpecies.SpruceFootprint),
            _ => (TreeSpecies.BirchTwigs, TreeSpecies.BirchFootprint),
        };
        var recipe = Recipe(species, 0);

        var measured = LeafClusterFootprint.Measure(new TwigGenerator().Generate(twigs, new GenContext(new GenScratch(0))));

        Assert.Equal(new MaterialTextureGenerator().Key(TwigMaterials.Atlas(twigs)), new MaterialTextureGenerator().Key(recipe.Leaves));
        Assert.Equal(footprint, recipe.LeafClusterFootprint);
        Assert.Equal(measured.Twig.ToArray(), footprint.Twig.ToArray());
        Assert.Equal(measured.Dense.ToArray(), footprint.Dense.ToArray());
    }

    // The footprints above were measured on Twig Generator Version 1, Look Revision 0. The measuring test is Slow, so
    // this one stops a change in the twigs' output on the PR tier until the footprints are measured again.
    [Fact]
    public void Species_Footprints_WereMeasuredOnTheCurrentTwigs()
    {
        var twigs = new TwigGenerator();

        Assert.True((twigs.Version, twigs.LookRevision) == (1, 0), "The Twig Generator's output changed: measure TreeSpecies' footprints again (Species_Footprint_IsItsAtlasMeasured prints them), then update this pair.");
    }

    // Leaf cards sized for Leaf Clusters need an atlas that draws them, and single-leaf cards one that does not, so a
    // tree never shows one leaf on a half-metre card or a whole twig on a leaf-sized one; and Leaf Cluster cards count
    // from a footprint that covers something, as any atlas's does.
    [Theory]
    [InlineData(0.5f, "Leaf", "leaf-cluster atlas")]
    [InlineData(0f, "Twig", "single-leaf atlas")]
    [InlineData(0f, "baked", "single-leaf atlas")]
    [InlineData(0.5f, "bare", "LeafClusterFootprint")]
    [InlineData(0.5f, "short", "LeafClusterFootprint")]
    public void Recipe_LeafCardsUnlikeTheirAtlas_AreRefused(float leafCluster, string leaves, string rule)
    {
        var atlas = leaves switch
        {
            "baked" => TwigMaterials.Atlas(TwigSpecies.Broadleaf(Seed.From(22)) with { Size = 64 }),
            "bare" or "short" => MaterialRecipe.From(MaterialTemplate.Twig, Seed.From(22), 256),
            _ => MaterialRecipe.From(Enum.Parse<MaterialTemplate>(leaves), Seed.From(22), 256),
        };
        var footprint = leaves switch
        {
            "bare" => LeafClusterFootprint.Splatted with { Twig = [.. new byte[16]] },
            "short" => LeafClusterFootprint.Splatted with { Dense = [20, 20, 20, 20] },
            _ => LeafClusterFootprint.Splatted,
        };
        var recipe = Recipe("broadleaf", 11) with { LeafCluster = leafCluster, Leaves = atlas, LeafClusterFootprint = footprint };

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

    // A species, optionally low-poly or in another light: "broadleaf", "conifer-interior", "birch-edge", ...
    internal static TreeRecipe Recipe(string species, ulong seed)
    {
        var dash = species.IndexOf('-', StringComparison.Ordinal);
        var recipe = (dash < 0 ? species : species[..dash]) switch
        {
            "broadleaf" => TreeSpecies.Broadleaf(Seed.From(seed)),
            "conifer" => TreeSpecies.Conifer(Seed.From(seed)),
            "birch" => TreeSpecies.Birch(Seed.From(seed)),
            _ => throw new ArgumentOutOfRangeException(nameof(species), species, "Pick broadleaf, conifer or birch, then -low-poly, -edge or -interior."),
        };

        return (dash < 0 ? "" : species[(dash + 1)..]) switch
        {
            "" => recipe,
            "low-poly" => recipe with { Details = DetailBudgets.Tree with { LowPoly = true } },
            "edge" => recipe with { Light = TreeLight.Edge },
            "interior" => recipe with { Light = TreeLight.Interior },
            _ => throw new ArgumentOutOfRangeException(nameof(species), species, "Pick broadleaf, conifer or birch, then -low-poly, -edge or -interior."),
        };
    }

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

    // With its scratch memory warm, a tree allocates only its output: the levels' and Caster Level's arrays, the skeleton with its limbs' light and the colliders,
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
        var payload = ((skeleton?.Nodes.Length ?? 0) * 24L) + ((skeleton?.Limbs.Length ?? 0) * (24L + 4L)) + (mesh.Physics.Capsules.Length * 28L);
        DetailLevel? previous = null;
        foreach (var level in mesh.Levels)
        {
            if (ReferenceEquals(level, previous))
            {
                continue;
            }

            previous = level;
            payload += Bytes(level);
        }

        // A tree's Caster Level is output too.
        return payload + (mesh.Caster is { } caster ? Bytes(caster) : 0);

        static long Bytes(DetailLevel level) => (level.Vertices.Length * 64L) + (level.Indices.Length * 4L) + (level.Submeshes.Length * 32L) + (level.Meshlets.Length * 64L)
            + (level.MeshletVertices.Length * 4L) + level.MeshletTriangles.Length;
    }
}
