using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Creatures;

public sealed class AnimalGeneratorTests
{
    // An animal's bones, its gait and what others run into are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("hind", 1.05f, "00000000000000000000000000000000")]
    [InlineData("barrel", 0.7f, "00000000000000000000000000000000")]
    public void Bones_and_gait_are_pinned(string kind, float height, string hash) =>
        GoldenTest.Check(new AnimalGenerator(), AnimalRecipe.From(Plan(kind), height, Seed.From(7)), version: 1, hash, static (animal, golden) =>
        {
            foreach (var bone in animal.Skeleton.Bones)
            {
                golden.Add(bone.Parent).Add<Vector3>([bone.Position]);
            }

            foreach (var leg in animal.Skeleton.Legs)
            {
                golden.Add(leg.Upper).Add(leg.Lower).Add(leg.Cannon).Add(leg.Foot).Add<Vector3>([leg.Sole, leg.Pole]).Add<float>([leg.Toe, leg.Blade, leg.Heel]);
            }

            var gait = animal.Gait;
            golden.Add(animal.Skeleton.Head).Add<float>(gait.Phases.AsSpan())
                .Add<float>([gait.Duty, gait.Stride, gait.Speed, gait.Lift, gait.Bob, gait.Sway, gait.Roll, gait.Strike, animal.Physics.Mass, animal.Height]);
            foreach (var capsule in animal.Physics.Capsules)
            {
                golden.Add<Vector3>([capsule.A, capsule.B]).Add<float>([capsule.Radius]);
            }
        });

    // Two animals from numbers alone, one lean on long legs and one a barrel on short ones. The skin is one closed body in every Detail
    // Level, as high and as heavy as the plan says: a side view that fits can still hold twice the flesh. And each place on it moves with
    // the bones that lie there: a hoof with its own foot alone, nothing on the left with a bone on the right, and no edge of it is torn
    // between two bones.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("hind", 1.05f)]
    [InlineData("barrel", 0.7f)]
    public void An_animal_is_one_closed_body_that_moves_with_its_own_bones(string kind, float height)
    {
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0 };
        var context = new GenContext(new GenScratch(16 << 20));
        var animal = new AnimalGenerator().Generate(recipe, context);
        var skin = new AnimalMeshGenerator().Generate(recipe, context);
        var (names, feet) = (animal.Names.All, animal.Skeleton.Legs.Select(static leg => leg.Foot).ToArray());
        Assert.Equal(animal.Skeleton.Joints, skin.Joints);
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var mesh = skin.Levels[level];

            // At the coarsest, both faces of a thin ear may meet in an edge.
            ClosedMesh.Check(mesh, $"{kind}, level {level}", mayTouch: level == MeshBundle.LevelCount - 1);
            Assert.InRange(mesh.Triangles, 1, AnimalMeshGenerator.Budgets.Of(level));
        }

        var fine = skin.Levels[0];
        var (volume, area) = (0.0, 0.0);
        for (var i = 0; i < fine.Indices.Length; i += 3)
        {
            var (a, b, c) = (fine.Vertices[(int)fine.Indices[i]].Position, fine.Vertices[(int)fine.Indices[i + 1]].Position, fine.Vertices[(int)fine.Indices[i + 2]].Position);
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6;
            area += Vector3.Cross(b - a, c - a).Length() / 2;
        }

        // Flesh and bone are as heavy as water; the coat, 2 cm of air, weighs nothing.
        var flesh = (volume - (area * 0.02)) * 1000;
        Assert.InRange(flesh, animal.Physics.Mass * 0.85, animal.Physics.Mass * 1.1);
        Assert.InRange(fine.BoundsMin.Y, -0.01f * height, 0.01f * height);
        var jump = (Share: 0, At: Vector3.Zero);
        for (var i = 0; i < fine.Indices.Length; i++)
        {
            var (from, to) = ((int)fine.Indices[i], (int)fine.Indices[(i % 3) == 2 ? i - 2 : i + 1]);
            var held = Shared(fine.Weights[from], fine.Weights[to]);
            var far = Vector3.Distance(fine.Vertices[from].Position, fine.Vertices[to].Position);
            jump = far < 0.02f * height && BoneWeights.Whole - held > jump.Share ? (BoneWeights.Whole - held, fine.Vertices[from].Position) : jump;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{kind}: {flesh:F0} litres for {animal.Physics.Mass:F0} kg, at most {jump.Share} of 255 change hands along a short edge, at {jump.At}");
        Assert.InRange(jump.Share, 0, BoneWeights.Whole / 2);
        for (var v = 0; v < fine.Vertices.Length; v++)
        {
            var (at, weights) = (fine.Vertices[v].Position, fine.Weights[v]);
            for (var i = 0; i < BoneWeights.MaxBones; i++)
            {
                var (bone, share) = weights[i];
                Assert.False(share > 12 && Math.Abs(at.X) > 0.03f * height && names[bone].StartsWith(at.X > 0 ? "right" : "left", StringComparison.Ordinal), $"{at} moves with {names[bone]} by {share} of 255");
            }

            Assert.True(at.Y > 0.03f * height || (weights[0].Share == BoneWeights.Whole && feet.Contains(weights[0].Bone)), $"The hoof at {at} moves with {names[weights[0].Bone]} by {weights[0].Share} of 255 only");
        }
    }

    private static AnimalPlan Plan(string kind) => kind == "hind" ? AnimalPlan.RedDeerHind : TestAnimals.Barrel;

    // How much of two places the same bones hold.
    private static int Shared(BoneWeights a, BoneWeights b)
    {
        var held = 0;
        for (var i = 0; i < BoneWeights.MaxBones; i++)
        {
            for (var k = 0; k < BoneWeights.MaxBones; k++)
            {
                held += a[i].Share > 0 && a[i].Bone == b[k].Bone ? Math.Min(a[i].Share, b[k].Share) : 0;
            }
        }

        return held;
    }
}
