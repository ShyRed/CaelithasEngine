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
    [InlineData("slim", "e90b28306e6d854b31759aa2f5325600")]
    [InlineData("broad", "1681db208a6c82e2aaabcd60881c2f89")]
    public void Bones_and_gait_are_pinned(string who, string hash) =>
        GoldenTest.Check(new HumanGenerator(), Person(who) with { Variety = 0.05f }, version: 3, hash, static (human, golden) =>
        {
            foreach (var bone in human.Skeleton.Bones)
            {
                golden.Add(bone.Parent).Add<Vector3>([bone.Position]);
            }

            foreach (var leg in human.Skeleton.Legs)
            {
                golden.Add(leg.Upper).Add(leg.Lower).Add(leg.Foot).Add<Vector3>([leg.Sole, leg.Pole]).Add<float>([leg.Toe, leg.Heel]);
            }

            golden.Add(human.Skeleton.Head).Add<float>([human.Height, human.EyeHeight]);
            var gait = human.Gait;
            golden.Add<float>(gait.Phases.AsSpan())
                .Add<float>([gait.Duty, gait.Stride, gait.Speed, gait.Lift, gait.Trail, gait.Leans, gait.Upright, gait.Bob, gait.Sway, gait.Roll, gait.Strike, gait.Until, gait.Least]).Add<double>([gait.Longest]);
            foreach (var swing in gait.Swings)
            {
                golden.Add(swing.Bone).Add<float>([swing.Phase, swing.Angle]);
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

    // A hood stays whole however coarse it is: from above and ahead one meets nothing but its cloth, never the cap beneath, and seen from behind it is lit as what faces the eye.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("slim")]
    [InlineData("broad")]
    [InlineData("traveller")]
    public void A_hood_has_no_hole_and_no_dark_back_in_any_level(string who)
    {
        var recipe = who == "traveller" ? HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f } : Person(who);
        var head = At(Make(recipe), HumanoidBones.Head) + new Vector3(0, 0.05f * recipe.Height, 0);
        var bundle = new HumanMeshGenerator().Generate(new HumanMeshRecipe(recipe, HumanLook.InHood), new GenContext(new GenScratch(64 << 20)));
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var (vertices, indices) = (bundle.Levels[level].Vertices.ToArray(), bundle.Levels[level].Indices.ToArray());
            for (var turn = -60; turn <= 60; turn += 6)
            {
                for (var rise = 35; rise <= 80; rise += 3)
                {
                    var colour = First(Out(turn, rise)).Color;
                    var (red, green) = (colour & 255, (colour >> 8) & 255);
                    Assert.True(green > red, $"{who}, level {level}: what is under the hood shows at {turn} degrees round and {rise} up");
                }

                for (var rise = -10; rise <= 30; rise += 5)
                {
                    var way = Out(180 + turn, rise);
                    var facing = Vector3.Dot(Vector3.Normalize(First(way).Normal), way);
                    Assert.True(level == 0 || facing > 0.35f, $"{who}, level {level}: the hood's back at {turn} degrees round and {rise} up is lit as if it faced away ({facing:F2})");
                }
            }

            // From far off towards the head's middle: the corner values of the first triangle that faces that way, mixed where it is met.
            (Vector3 Normal, uint Color) First(Vector3 way)
            {
                var (from, nearest, found) = (head + way, float.MaxValue, (Normal: Vector3.Zero, Color: 0u));
                for (var i = 0; i < indices.Length; i += 3)
                {
                    var (a, b, c) = (vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
                    var (first, second) = (b.Position - a.Position, c.Position - a.Position);
                    var h = Vector3.Cross(-way, second);
                    var size = Vector3.Dot(first, h);
                    var w = Vector3.Cross(from - a.Position, first);
                    var (u, v, far) = (Vector3.Dot(from - a.Position, h) / size, Vector3.Dot(-way, w) / size, Vector3.Dot(second, w) / size);
                    if (size > 1e-12f && u >= 0 && v >= 0 && u + v <= 1 && far > 0 && far < nearest)
                    {
                        (nearest, found) = (far, ((a.Normal * (1 - u - v)) + (b.Normal * u) + (c.Normal * v), a.Color));
                    }
                }

                return found;
            }
        }

        static Vector3 Out(float turn, float rise)
        {
            var ((sin, cos), (up, level)) = (MathF.SinCos(turn * MathF.PI / 180), MathF.SinCos(rise * MathF.PI / 180));
            return new Vector3(sin * level, up, cos * level);
        }
    }

    private static HumanRecipe Person(string who) => who == "slim"
        ? HumanRecipe.From(1.55f, Seed.From(3)) with { Male = 0, Muscle = 0.35f, Weight = 0.2f, Variety = 0 }
        : HumanRecipe.From(1.85f, Seed.From(4)) with { Male = 1, Muscle = 0.85f, Weight = 0.65f, Shoulders = 1.06f, Variety = 0 };

    private static Human Make(HumanRecipe recipe) => new HumanGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

    private static Vector3 At(Human human, string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;

    private static float Length(Human human, string from, string to) => Vector3.Distance(At(human, from), At(human, to));
}
