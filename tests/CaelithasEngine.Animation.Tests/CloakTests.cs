using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Cloaks on people: the real cloth against the real clothes beneath.</summary>
public sealed class CloakTests
{
    // The traveller's cloak on a broad man, and unlike it a short cape, open alike on both sides, on a slim woman. As they walk and run no sleeve comes
    // through the cloth: an arm swings back at every step, so a cloak that lets it through shows it at once. Nor does one of arms held as a clip may hold
    // them. Nor does the edge of a hood's cape behind the shoulder of a runner in a headwind. And the cloak stays on: a sleeve that nothing covers would pass too, so the back of shoulders and upper arms has to be under cloth.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("cloak", 1.4, "swing")]
    [InlineData("cloak", 2.2, "swing")]
    [InlineData("cloak", 3.0, "swing")]
    [InlineData("cloak", 3.5, "swing")]
    [InlineData("cape", 1.4, "swing")]
    [InlineData("cloak", 1.4, "elbows back")]
    [InlineData("cloak", 1.4, "ahead")]
    [InlineData("cloak", 1.4, "torch")]
    [InlineData("cloak over a hood", 1.4, "swing")]
    [InlineData("traveller's cloak over a hood", 3.5, "swing", -3)]
    public void Of_OnSomebodyWhoWalks_KeepsSleevesBeneath(string what, double speed, string arms, double wind = 0)
    {
        var who = what == "traveller's cloak over a hood" ? HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f } : what == "cape" ? HumanRecipe.From(1.6f, Seed.From(3)) with { Male = 0, Muscle = 0.35f, Weight = 0.25f } : HumanRecipe.From(1.85f, Seed.From(4)) with { Male = 1, Muscle = 0.85f, Weight = 0.65f };
        var dressed = new HumanMeshRecipe(who, what.EndsWith("over a hood", StringComparison.Ordinal) ? HumanLook.InHood : HumanLook.InTunic);
        var human = new HumanGenerator().Generate(who, Fresh());
        var body = new HumanMeshGenerator().Generate(dressed, Fresh()).Levels[0];
        var worn = what == "cape" ? Cloak.Traveller with { Reach = 0.3f, Strips = [-2.2f, -1.62f, -1.12f, -0.42f, 0.42f, 1.12f, 1.62f, 2.2f] } : Cloak.Traveller;
        var cloak = new CloakGenerator().Generate(new CloakRecipe(dressed, worn), Fresh());
        Assert.Equal(human.Skeleton.Bones, cloak.Skeleton.Bones[..human.Skeleton.Bones.Length]);

        // Its threads are about as thick as those of the clothes: a tile of its texture is as large on it. Folds take more cloth than it is cut from, on a short cape a quarter more.
        var tile = Tile(cloak.Mesh.Levels[0]);
        Assert.True(MathF.Abs(tile - HumanMeshGenerator.TileMetres) < HumanMeshGenerator.TileMetres / 3, $"A tile is {tile:F2} m large on the {what}.");

        // However coarse, its normals belong to what is drawn: one from inside a fold that a level cuts across looks away from who sees it, and mirrors the sky as a pale line.
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var share = TurnedAway(cloak.Mesh.Levels[level]);
            Assert.True(share < 0.035f, $"Level {level} of the {what}: {share:P1} of it has a normal that is over 45 degrees off.");
        }

        var chains = new SwingingChains(cloak.Skeleton, cloak.Names, ChainPlan.Of(cloak));
        var driver = new GaitDriver(cloak.Skeleton, Recorded(cloak.Skeleton, cloak.Names));
        var layers = new PoseLayers(cloak.Skeleton, cloak.Names);
        if (arms != "swing")
        {
            layers.Add(HumanoidBones.LeftUpperArm, HumanoidBones.LeftLowerArm, HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm).Play(Held(arms));
        }

        var ground = new HillySurface(6_371_000, height: 0.02, length: 22);
        var (cloth, joints) = (cloak.Mesh.Levels[1], cloak.Skeleton.Joints);
        int[] parts = [human.Names.IndexOf(HumanoidBones.LeftUpperArm), human.Names.IndexOf(HumanoidBones.LeftLowerArm), human.Names.IndexOf(HumanoidBones.RightUpperArm), human.Names.IndexOf(HumanoidBones.RightLowerArm)];
        int[] trunk = [human.Names.IndexOf(HumanoidBones.UpperChest), human.Names.IndexOf(HumanoidBones.LeftShoulder), human.Names.IndexOf(HumanoidBones.RightShoulder)];
        var sleeves = Enumerable.Range(0, body.Vertices.Length).Where(vertex => vertex % 3 == 0 && (parts.Contains(body.Weights[vertex][0].Bone) || (trunk.Contains(body.Weights[vertex][0].Bone) && body.Vertices[vertex].Normal.Z < 0))).ToArray();
        double3 up = new(0, 1, 0), heading = new(0, 0, 1);
        var shoulders = Enumerable.Range(0, body.Vertices.Length).Where(vertex => trunk.Contains(body.Weights[vertex][0].Bone) && body.Vertices[vertex].Normal is { Z: < -0.6f } && MathF.Abs(body.Vertices[vertex].Position.X) > 0.06f).ToArray();
        int[] uppers = [parts[0], parts[2]];
        var backs = Enumerable.Range(0, body.Vertices.Length).Where(vertex => uppers.Contains(body.Weights[vertex][0].Bone) && body.Vertices[vertex].Normal is { Z: < -0.6f }).ToArray();
        var (through, looked, bare, seen, bareArms, seenArms) = (0, 0, 0, 0, 0, 0);
        for (var frame = 0; frame < 270; frame++)
        {
            up += heading * (speed / 60 / 6_371_000);
            up *= 1 / up.Length();
            heading -= up * double3.Dot(heading, up);
            heading *= 1 / heading.Length();
            driver.Advance(ground, new CreatureMotion(up, heading, speed, 0), 1.0 / 60);
            layers.Apply(driver.Pose, 1.0 / 60);
            chains.Apply(driver.Pose, up * -9.81, heading * wind, 1.0 / 60);
            if (frame < 120 || frame % 2 != 0)
            {
                continue;
            }

            var bones = driver.Pose.Bones.ToArray();
            var places = cloth.Vertices.ToArray().Select((vertex, i) => Moved(vertex.Position, cloth.Weights[i], bones, joints)).ToArray();
            var indices = cloth.Indices.ToArray();
            (bare, seen) = (bare + shoulders.Count(vertex => !IsCovered(vertex)), seen + shoulders.Length);
            (bareArms, seenArms) = (bareArms + backs.Count(vertex => !IsCovered(vertex)), seenArms + backs.Length);

            // Straight out from the back: cloth within a forearm's length.
            bool IsCovered(int vertex)
            {
                var at = Moved(body.Vertices[vertex].Position, body.Weights[vertex], bones, joints);
                for (var i = 0; i < indices.Length; i += 3)
                {
                    if (Meets(at, at - new Vector3(0, 0, 0.25f), places[indices[i]], places[indices[i + 1]], places[indices[i + 2]]))
                    {
                        return true;
                    }
                }

                return false;
            }

            foreach (var vertex in sleeves)
            {
                // From the middle of the bone to what is worn on it: cloth on that way means that this is outside.
                var bone = body.Weights[vertex][0].Bone;
                var (from, to, at) = (bones[bone].Position, bones[bone + 1].Position, Moved(body.Vertices[vertex].Position, body.Weights[vertex], bones, joints));
                var middle = from + ((to - from) * Math.Clamp(Vector3.Dot(at - from, to - from) / (to - from).LengthSquared(), 0, 1));
                var isOutside = false;
                for (var i = 0; i < indices.Length && !isOutside; i += 3)
                {
                    isOutside = Meets(middle, at, places[indices[i]], places[indices[i + 1]], places[indices[i + 2]]);
                }

                (through, looked) = (through + (isOutside ? 1 : 0), looked + 1);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{what} at {speed} m/s, arms {arms}, wind {wind}: {through} of {looked} places on sleeves and back are outside, {bare} of {seen} on the shoulders and {bareArms} of {seenArms} on the upper arms bare; a tile is {tile:F2} m large");
        Assert.True(looked > 5_000 && through < looked / 1000, $"{through} of {looked} places on sleeves and back are outside the {what}.");

        // Arms that are held ahead or raised come out in front, and leave their backs bare. A headwind lifts the cloth off them by more than is looked at.
        Assert.True(arms is "ahead" or "torch" || (seen > 500 && bare < seen / 20 && (wind != 0 || bareArms < seenArms / 5)), $"{bare} of {seen} places on the back of the shoulders are bare, and {bareArms} of {seenArms} on the upper arms.");
    }

    // A walk and a run as somebody was recorded (Assets/strides).
    internal static StrideClips Recorded(Skeleton skeleton, BoneNames names) => new StrideClips(skeleton, names).Add(1.4f, Stride("walk")).Add(3, Stride("run"));

    private static ClipFile Stride(string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "strides", name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);

    // Arms as a clip may hold them: elbows bent to a right angle and swung far back, both stretched ahead, and the right one raised with a torch.
    private static Clip Held(string arms)
    {
        var draft = new ClipDraft(arms, seconds: 1);
        foreach (var side in (ReadOnlySpan<string>)["left", "right"])
        {
            var (upper, lower) = arms switch
            {
                "elbows back" => (0.9f, -1.57f),
                "ahead" => (-1.3f, -0.2f),
                _ => side == "right" ? (-0.9f, -1.5f) : (0, 0),
            };
            draft.Turn(side + "UpperArm", 0, Quaternion.CreateFromAxisAngle(Vector3.UnitX, upper)).Turn(side + "LowerArm", 0, Quaternion.CreateFromAxisAngle(Vector3.UnitX, lower));
        }

        return draft.Build();
    }

    // The share of a mesh's area whose triangles have a corner with a normal over 45 degrees off their own.
    private static float TurnedAway(DetailLevel level)
    {
        var (vertices, indices, all, away) = (level.Vertices.ToArray(), level.Indices.ToArray(), 0f, 0f);
        foreach (var corner in indices.Chunk(3))
        {
            var (a, b, c) = (vertices[corner[0]], vertices[corner[1]], vertices[corner[2]]);
            var across = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            var size = across.Length();
            all += 3 * size;
            foreach (var vertex in (ReadOnlySpan<MeshFileVertex>)[a, b, c])
            {
                away += Vector3.Dot(vertex.Normal, across) < 0.707f * size ? size : 0;
            }
        }

        return away / all;
    }

    // How large one tile of the texture is on a mesh, in metres: on the middle one of its triangles.
    private static float Tile(DetailLevel level)
    {
        var (vertices, indices) = (level.Vertices.ToArray(), level.Indices.ToArray());
        var sizes = indices.Chunk(3).Select(corner => (A: vertices[corner[0]], B: vertices[corner[1]], C: vertices[corner[2]])).Select(static t =>
        {
            var (first, second) = (t.B.TexCoord0 - t.A.TexCoord0, t.C.TexCoord0 - t.A.TexCoord0);
            return MathF.Sqrt(Vector3.Cross(t.B.Position - t.A.Position, t.C.Position - t.A.Position).Length() / MathF.Abs((first.X * second.Y) - (first.Y * second.X)));
        }).Order().ToArray();
        return sizes[sizes.Length / 2];
    }

    // As much as the sample gives a Generator.
    private static GenContext Fresh() => new(new GenScratch(64 << 20));

    private static Vector3 Moved(Vector3 at, BoneWeights weights, BoneTransform[] bones, IReadOnlyList<Vector3> joints)
    {
        var sum = Vector3.Zero;
        for (var k = 0; k < BoneWeights.MaxBones; k++)
        {
            var (bone, share) = weights[k];
            sum += share == 0 ? default : (bones[bone].Position + Vector3.Transform(at - joints[bone], bones[bone].Rotation)) * (share / 255f);
        }

        return sum;
    }

    private static bool Meets(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c)
    {
        var (first, second, way) = (b - a, c - a, to - from);
        var h = Vector3.Cross(way, second);
        var size = Vector3.Dot(first, h);
        if (MathF.Abs(size) < 1e-12f)
        {
            return false;
        }

        var w = Vector3.Cross(from - a, first);
        var (u, v, along) = (Vector3.Dot(from - a, h) / size, Vector3.Dot(way, w) / size, Vector3.Dot(second, w) / size);
        return u >= 0 && v >= 0 && u + v <= 1 && along is >= 0 and <= 1;
    }
}
