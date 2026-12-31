using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Creatures;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Long hair on animals: the real strips against the real skin.</summary>
public sealed class HairTests
{
    // A horse's mane falls beside her neck and her forelock over her brow, and stay outside both as she stands in the wind, walks, trots and canters: a chain as short as the thinned out mane at the withers, a forelock
    // that hung on the neck, or bones too long for the curve of a brow each let a tenth of it through. The tail flies: with a tail's usual air it hung still in any wind.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData(0, 0)]
    [InlineData(0, 7)]
    [InlineData(0, -7)]
    [InlineData(1.3, 0)]
    [InlineData(3.3, 0)]
    [InlineData(4.28, 0)]
    public void Of_AHorsesHair_StaysOutsideHerAndTakesTheWind(double speed, double wind)
    {
        var recipe = AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var horse = new AnimalGenerator().Generate(recipe, Fresh());
        var hair = new HairGenerator().Generate(new HairRecipe(recipe, HairPlan.BlackForestHorse), Fresh());
        var body = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe) { Hair = HairPlan.BlackForestHorse }, Fresh()).Levels[0];
        Assert.Equal(horse.Skeleton.Bones, hair.Skeleton.Bones[..horse.Skeleton.Bones.Length]);

        var strides = new StrideClips(hair.Skeleton, hair.Names);
        foreach (var name in (string[])["horse-walk", "horse-trot", "horse-canter"])
        {
            var clip = Clip(name);
            strides.Add(clip.Speed * MathF.Sqrt(hair.Skeleton.Legs.Average(leg => hair.Skeleton.Bones[leg.Upper].Position.Y) / clip.HipHeight), clip);
        }

        var driver = new GaitDriver(hair.Skeleton, strides);
        var swings = new SwingingChains(hair.Skeleton, hair.Names, ChainPlan.Of(horse, hair)!, Seed.From(3));
        var ground = new HillySurface(6_371_000, height: 0, length: 22);
        var walk = new GaitDriverTests.Walk(6_371_000, speed);
        var (strips, names) = (hair.Mesh.Levels[1], hair.Names);
        var ears = Enumerable.Range(0, names.All.Length).Where(bone => names.All[bone].Contains("ear", StringComparison.Ordinal)).ToArray();
        var tail = names.IndexOf("tail 4");
        var (inside, all, deepest, aside) = (0, 0, 0f, 0f);
        for (var frame = 0; frame < 420; frame++)
        {
            var motion = walk.Next(frame, 1 / 60.0);
            driver.Advance(ground, motion, 1 / 60.0);
            swings.Apply(driver.Pose, motion.Direction * -9.81, double3.Cross(motion.Direction, motion.Heading) * wind, 1 / 60.0);
            if (frame < 240 || frame % 30 != 0)
            {
                continue;
            }

            aside += Math.Abs(driver.Pose.Bones[tail].Position.X) / 6;
            var (skin, outwards) = (Bent(body, hair.Skeleton, driver.Pose), Bent(body, hair.Skeleton, driver.Pose, isNormal: true));
            var ends = Bent(strips, hair.Skeleton, driver.Pose);
            for (var v = 0; v < ends.Length; v++)
            {
                // Neck and head, and not the roots, which are in the skin.
                if (strips.Vertices[v].Position.Z < 0.3f || strips.Vertices[v].Position.Y < 0.8f || strips.Vertices[v].TexCoord0.Y < 0.12f)
                {
                    continue;
                }

                var (best, far) = (0, float.MaxValue);
                for (var s = 0; s < skin.Length; s++)
                {
                    var d = Vector3.DistanceSquared(ends[v], skin[s]);
                    (best, far) = d < far ? (s, d) : (best, far);
                }

                var depth = far > 0.0144f || ears.Contains(body.Weights[best][0].Bone) ? 0 : -Vector3.Dot(ends[v] - skin[best], outwards[best]);
                (inside, all, deepest) = (inside + (depth > 0.01f ? 1 : 0), all + 1, Math.Max(deepest, depth));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{speed} m/s, wind {wind}: {(double)inside / all:P1} of mane and forelock is over 1 cm inside, {deepest * 100:F1} cm at the most; the tail is {aside * 100:F0} cm aside");
        Assert.InRange((double)inside / all, 0, 0.06);
        Assert.InRange(deepest, 0, 0.05f);
        Assert.True(wind == 0 || aside > 0.1f, $"In a wind of {wind} m/s the tail hangs {aside * 100:F1} cm aside.");
    }

    // A donkey's mane stands on end, by the same Generator and other numbers: its tips are above its roots, it has no bones of its own, and nothing of it but the tail that the plan lets hang loose swings.
    [Fact]
    [Trait("Category", "Slow")]
    public void Of_ADonkeysMane_StandsOnEnd()
    {
        var recipe = AnimalRecipe.From(TestAnimals.Donkey, 1.1f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var donkey = new AnimalGenerator().Generate(recipe, Fresh());
        var hair = new HairGenerator().Generate(new HairRecipe(recipe, TestAnimals.DonkeyHair), Fresh());
        Assert.Equal(donkey.Skeleton.Bones, hair.Skeleton.Bones);
        Assert.Equal(ChainPlan.Of(donkey)!.Chains.Length, ChainPlan.Of(donkey, hair)!.Chains.Length);
        var mane = hair.Mesh.Levels[0].Vertices.ToArray().Where(static vertex => vertex.Position.Z > 0).ToArray();
        var (roots, tips) = (mane.Where(static vertex => vertex.TexCoord0.Y < 0.01f).Average(static vertex => vertex.Position.Y), mane.Where(static vertex => vertex.TexCoord0.Y > 0.48f).Average(static vertex => vertex.Position.Y));
        Assert.InRange(tips - roots, 0.04f, 0.09f);
    }

    private static Vector3[] Bent(DetailLevel level, Skeleton skeleton, Pose pose, bool isNormal = false)
    {
        var bent = new Vector3[level.Vertices.Length];
        for (var v = 0; v < bent.Length; v++)
        {
            for (var i = 0; i < BoneWeights.MaxBones; i++)
            {
                var (bone, share) = level.Weights[v][i];
                var now = pose.Bones[bone];
                var place = isNormal ? Vector3.Transform(level.Vertices[v].Normal, now.Rotation) : now.Position + Vector3.Transform(level.Vertices[v].Position - skeleton.Bones[bone].Position, now.Rotation);
                bent[v] += share / (float)BoneWeights.Whole * place;
            }
        }

        return bent;
    }

    private static ClipFile Clip(string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "strides", name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);

    private static GenContext Fresh() => new(new GenScratch(64 << 20));
}
