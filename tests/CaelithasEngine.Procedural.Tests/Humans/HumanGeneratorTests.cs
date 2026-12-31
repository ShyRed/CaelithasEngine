using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Humans;

public sealed class HumanGeneratorTests
{
    // Skin that nothing worn looks like, so that a test sees where it is bare.
    private static readonly Vector3 Red = new(1, 0, 0);
    private static readonly Vector3 Blue = new(0, 0, 1);
    private static readonly Vector3 Yellow = new(1, 1, 0);

    // A person's bones and gait are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("slim", "0e2fcb86147fdcaca503f96d199705f1")]
    [InlineData("broad", "7d8273826d32f6ebc64d1e8f671063af")]
    public void Bones_and_gait_are_pinned(string who, string hash) =>
        GoldenTest.Check(new HumanGenerator(), Person(who) with { Variety = 0.05f }, version: 2, hash, static (human, golden) =>
        {
            foreach (var bone in human.Skeleton.Bones)
            {
                golden.Add(bone.Parent).Add<Vector3>([bone.Position]);
            }

            foreach (var leg in human.Skeleton.Legs)
            {
                golden.Add(leg.Upper).Add(leg.Lower).Add(leg.Foot).Add<Vector3>([leg.Sole, leg.Pole]).Add<float>([leg.Toe, leg.Heel]);
            }

            golden.Add(human.Skeleton.Head).Add<float>([human.Height, human.EyeHeight]).Add(human.Faster.Length);
            foreach (var gait in (Gait[])[human.Gait, .. human.Faster])
            {
                golden.Add<float>(gait.Phases.AsSpan())
                    .Add<float>([gait.Duty, gait.Stride, gait.Speed, gait.Lift, gait.Kick, gait.Late, gait.Trail, gait.Leans, gait.Upright, gait.Bob, gait.Sway, gait.Roll, gait.Strike, gait.Until, gait.Least]).Add<double>([gait.Longest]);
                foreach (var swing in gait.Swings)
                {
                    golden.Add(swing.Bone).Add<float>([swing.Phase, swing.Angle, swing.Held]);
                }
            }
        });

    // Two unlike people are built as people are, by the shares of the height that Drillis and Contini measured
    // (docs/research/human-movement-and-dress.md), and a number of the Recipe moves what it names.
    [Theory]
    [InlineData("slim", 1.55f)]
    [InlineData("broad", 1.85f)]
    public void Joints_lie_where_people_have_them_and_follow_the_recipe(string who, float height)
    {
        var recipe = Person(who) with { Shoulders = 1 };
        var human = Make(recipe);
        Assert.Equal(height, human.Height);
        Assert.InRange(human.EyeHeight / height, 0.91f, 0.95f);
        Assert.InRange(At(human, HumanoidBones.LeftUpperLeg).Y / height, 0.49f, 0.55f);
        Assert.InRange(At(human, HumanoidBones.LeftLowerLeg).Y / height, 0.25f, 0.31f);
        Assert.InRange(At(human, HumanoidBones.LeftUpperArm).Y / height, 0.78f, 0.84f);
        Assert.InRange(Length(human, HumanoidBones.LeftUpperArm, HumanoidBones.LeftLowerArm) / height, 0.14f, 0.2f);
        Assert.All(human.Names.All.Where(static name => name.StartsWith("left", StringComparison.Ordinal)), name =>
        {
            var (left, right) = (At(human, name), At(human, "right" + name[4..]));
            Assert.True(left.X > 0 && Vector3.Distance(left, right with { X = -right.X }) < 0.004f * height, $"{name} is at {left}, and the right one at {right}");
        });

        var changed = Make(recipe with { Legs = 1.1f, Shoulders = 1.1f });
        Assert.Equal(height, changed.Height);
        Assert.True(At(changed, HumanoidBones.LeftUpperLeg).Y > At(human, HumanoidBones.LeftUpperLeg).Y + (0.015f * height));
        Assert.InRange(At(changed, HumanoidBones.LeftUpperArm).X / At(human, HumanoidBones.LeftUpperArm).X, 1.02f, 1.12f);
        Assert.Throws<ArgumentOutOfRangeException>(() => Make(recipe with { Height = 1.1f }));
    }

    // Whoever it is and whatever they wear, the mesh is within its budget in every Detail Level and closed where no loose cloth hides a part of it, no
    // place on the left hangs on a bone of the right, the eyes keep their iris down to what Low draws from 3 m on, and hips and chest are covered
    // (ADR 0027), under nothing but a tunic too. A bandage of a game's own, on nobody's list, lies where it says and nowhere else.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("slim", "a traveller's clothes")]
    [InlineData("broad", "a traveller's clothes")]
    [InlineData("broad", "a bandage")]
    [InlineData("slim", "a tunic")]
    [InlineData("broad", "a tunic and all else")]
    [InlineData("slim", "a tunic, a hood and all else")]
    public void A_person_is_one_closed_body_that_is_always_dressed(string who, string wears)
    {
        var (isTraveller, isBandaged, isLoose) = (wears == "a traveller's clothes", wears == "a bandage", wears.StartsWith("a tunic", StringComparison.Ordinal));
        var recipe = Person(who);
        var human = Make(recipe);
        var bandage = new TightGarment { Name = "bandage", Colour = Blue, Mottle = 0, Covers = [new(HumanoidBones.LeftLowerArm, 0.3f, 0.6f)] };
        var look = HumanLook.Traveller with { Skin = Red, Eyes = new(0, 1, 0), Brows = Yellow, Wears = isTraveller ? [.. HumanLook.Traveller.Wears.Where(static garment => garment is TightGarment)] : wears == "a tunic" ? [Garment.Tunic] : isLoose ? wears.Contains("hood", StringComparison.Ordinal) ? HumanLook.InHood.Wears : HumanLook.InTunic.Wears : [bandage] };
        var bundle = new HumanMeshGenerator().Generate(new HumanMeshRecipe(recipe, look), new GenContext(new GenScratch(64 << 20)));
        Assert.Equal(human.Skeleton.Joints, bundle.Joints);
        var (elbow, wrist) = (At(human, HumanoidBones.LeftLowerArm), At(human, HumanoidBones.LeftHand));
        var (hips, chest) = (At(human, HumanoidBones.LeftUpperLeg).Y, At(human, HumanoidBones.UpperChest).Y);
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var mesh = bundle.Levels[level];

            // Between the toes in a boot and the lips under a scarf, cloth was drawn together and may touch itself.
            if (isTraveller || (isBandaged && level > 1))
            {
                ClosedMesh.CheckSeams(mesh, $"{who}, level {level}", patches: level == 2 ? 0xFF00FFFF : 0);
            }
            else if (isBandaged)
            {
                ClosedMesh.Check(mesh, $"{who}, level {level}");
            }

            Assert.InRange(mesh.Triangles, 1, HumanMeshGenerator.Budgets.Of(level));
            var (irises, bandaged) = (0, 0);
            for (var v = 0; v < mesh.Vertices.Length; v++)
            {
                var (at, colour) = (mesh.Vertices[v].Position, mesh.Vertices[v].Color);
                var (red, green, blue) = (colour & 255, (colour >> 8) & 255, (colour >> 16) & 255);
                irises += green > 200 && red < 60 ? at.X > 0 ? 1 : 1_000 : 0;
                Assert.True(Math.Abs(at.X) > 0.08f * human.Height || at.Y < hips - (0.027f * human.Height) || at.Y > chest || red < 200 || green > 60, $"{who}, level {level}: bare skin at {at}");
                if (blue > 100 && red < 60)
                {
                    var along = Vector3.Dot(at - elbow, wrist - elbow) / Vector3.DistanceSquared(wrist, elbow);
                    Assert.True(at.X > 0 && along is > 0.2f and < 0.7f, $"level {level}: the bandage is at {at}, {along} along the arm");
                    bandaged++;
                }

                for (var i = 0; i < BoneWeights.MaxBones; i++)
                {
                    // A skirt hangs on both thighs.
                    var (bone, share) = mesh.Weights[v][i];
                    var isSkirt = isLoose && human.Names.All[bone].EndsWith("UpperLeg", StringComparison.Ordinal);
                    Assert.False(share > 12 && !isSkirt && Math.Abs(at.X) > 0.05f && human.Names.All[bone].StartsWith(at.X > 0 ? "right" : "left", StringComparison.Ordinal), $"{at} moves with {human.Names.All[bone]} by {share} of 255");
                }
            }

            Assert.True(level > 2 || irises is > 1_000 && irises % 1_000 > 0, $"{who}, level {level}: an iris is gone");
            Assert.Equal(isBandaged, bandaged > 0);
        }

        // As tall as asked, but for what is worn on the head, most of all a hood's peak, and standing on the ground.
        Assert.InRange(bundle.BoundsMin.Y, -0.002f, 0.004f);
        Assert.InRange(bundle.BoundsMax.Y, recipe.Height - 0.002f, recipe.Height + (wears.Contains("hood", StringComparison.Ordinal) ? 0.1f : 0.04f));
    }

    private static HumanRecipe Person(string who) => who == "slim"
        ? HumanRecipe.From(1.55f, Seed.From(3)) with { Male = 0, Muscle = 0.35f, Weight = 0.2f, Variety = 0 }
        : HumanRecipe.From(1.85f, Seed.From(4)) with { Male = 1, Muscle = 0.85f, Weight = 0.65f, Shoulders = 1.06f, Variety = 0 };

    private static Human Make(HumanRecipe recipe) => new HumanGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static Vector3 At(Human human, string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;

    private static float Length(Human human, string from, string to) => Vector3.Distance(At(human, from), At(human, to));
}
