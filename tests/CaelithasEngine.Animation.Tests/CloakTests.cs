using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Cloaks on people: the real cloth against the real clothes beneath.</summary>
public sealed class CloakTests
{
    // The traveller's cloak on a broad man, and unlike it a short cape, open alike on both sides, on a slim woman. As they walk and run no sleeve comes
    // through the cloth. An arm swings back at every step, so a cloak that lets it through shows it at once.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("cloak", 1.4)]
    [InlineData("cloak", 3.5)]
    [InlineData("cape", 1.4)]
    public void Of_OnSomebodyWhoWalks_KeepsSleevesBeneath(string what, double speed)
    {
        var who = what == "cloak" ? HumanRecipe.From(1.85f, Seed.From(4)) with { Male = 1, Muscle = 0.85f, Weight = 0.65f } : HumanRecipe.From(1.6f, Seed.From(3)) with { Male = 0, Muscle = 0.35f, Weight = 0.25f };
        var dressed = new HumanMeshRecipe(who, HumanLook.InTunic);
        var human = new HumanGenerator().Generate(who, Fresh());
        var body = new HumanMeshGenerator().Generate(dressed, Fresh()).Levels[0];
        var worn = what == "cloak" ? Cloak.Traveller : Cloak.Traveller with { Reach = 0.3f, Strips = [-2.2f, -1.62f, -1.12f, -0.42f, 0.42f, 1.12f, 1.62f, 2.2f] };
        var cloak = new CloakGenerator().Generate(new CloakRecipe(dressed, worn), Fresh());
        Assert.Equal(human.Skeleton.Bones, cloak.Skeleton.Bones[..human.Skeleton.Bones.Length]);

        var chains = new SwingingChains(cloak.Skeleton, cloak.Names, ChainPlan.Of(cloak));
        var driver = new GaitDriver(cloak.Skeleton, human.Gait);
        var ground = new HillySurface(6_371_000, height: 0.02, length: 22);
        var (cloth, joints) = (cloak.Mesh.Levels[1], cloak.Skeleton.Joints);
        int[] arms = [human.Names.IndexOf(HumanoidBones.LeftUpperArm), human.Names.IndexOf(HumanoidBones.LeftLowerArm), human.Names.IndexOf(HumanoidBones.RightUpperArm), human.Names.IndexOf(HumanoidBones.RightLowerArm)];
        var sleeves = Enumerable.Range(0, body.Vertices.Length).Where(vertex => vertex % 3 == 0 && arms.Contains(body.Weights[vertex][0].Bone)).ToArray();
        double3 up = new(0, 1, 0), heading = new(0, 0, 1);
        var (through, looked) = (0, 0);
        for (var frame = 0; frame < 270; frame++)
        {
            up += heading * (speed / 60 / 6_371_000);
            up *= 1 / up.Length();
            heading -= up * double3.Dot(heading, up);
            heading *= 1 / heading.Length();
            driver.Advance(ground, new CreatureMotion(up, heading, speed, 0), 1.0 / 60);
            chains.Apply(driver.Pose, up * -9.81, default, 1.0 / 60);
            if (frame < 120 || frame % 7 != 0)
            {
                continue;
            }

            var bones = driver.Pose.Bones.ToArray();
            var places = cloth.Vertices.ToArray().Select((vertex, i) => Moved(vertex.Position, cloth.Weights[i], bones, joints)).ToArray();
            var indices = cloth.Indices.ToArray();
            foreach (var vertex in sleeves)
            {
                // From the middle of the arm to its sleeve: cloth on that way means that the sleeve is outside.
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

        TestContext.Current.TestOutputHelper?.WriteLine($"{what} at {speed} m/s: {through} of {looked} places on the sleeves are outside");
        Assert.True(looked > 5_000 && through < looked / 1000, $"{through} of {looked} places on the sleeves are outside the {what}.");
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
