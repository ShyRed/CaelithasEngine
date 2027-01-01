using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Helms;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Helms;

/// <summary>Helms: thin metal one looks out of, and nothing of who wears one comes through.</summary>
public sealed class HelmGeneratorTests
{
    private static readonly HelmGenerator Generator = new();

    // Unlike helms: a guard's, closed but for its slit; the same of bronze with an open face; an iron hat with a brim; a closed one with a brim and as many rivets and holes as there may be. Each is closed metal in every Detail Level, within its budget, as
    // heavy as real ones (the barbute it is after weighs 2.6 kg), and stands on its rim. Whoever wears it sees out with both eyes, straight ahead and to either side, and is covered at the
    // brow; only an open face shows a mouth. Collider and mass are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("guard", 2.3, 3.0, false, "18cd18c2642e36fd69453e677963e7ac")]
    [InlineData("open", 2.2, 3.0, true, "ef882714dc17c6ab5d362ad554123fa4")]
    [InlineData("hat", 1.8, 2.8, true, "b04e173dfc89e8daf4d8aeec0df9c3fd")]
    [InlineData("studded", 2.8, 4.5, false, "03be24f73bfb70394702dbb4fa018657")]
    public void Unlike_helms_are_metal_one_sees_out_of(string kind, double light, double heavy, bool showsMouth, string collider)
    {
        var recipe = Recipe(kind);
        var helm = Generator.Generate(recipe, new GenContext(new GenScratch(16 << 20)));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var what = $"{kind}, level {n}";
            Assert.InRange(helm.Levels[n].Triangles, HelmGenerator.Budgets.Of(n) / 2, HelmGenerator.Budgets.Of(n));
            ClosedMesh.Check(helm.Levels[n], what);
            foreach (var side in (int[])[-1, 1])
            {
                var eye = new Vector3(side * 0.031f, 0, recipe.Eyes);
                Assert.False(IsBlocked(helm.Levels[n], eye, Vector3.UnitZ), $"{what}: metal before an eye");
                Assert.False(IsBlocked(helm.Levels[n], eye, new Vector3(side * 0.35f, -0.09f, 1)), $"{what}: metal beside an eye");
                Assert.True(IsBlocked(helm.Levels[n], eye + new Vector3(0, 0.055f, 0), Vector3.UnitZ), $"{what}: the brow is bare");
            }

            Assert.Equal(!showsMouth, IsBlocked(helm.Levels[n], new Vector3(0.002f, -0.085f, recipe.Eyes), Vector3.UnitZ));
        }

        Assert.Equal(-helm.BoundsMin.Y, recipe.Foot, 0.003f);
        Assert.InRange(helm.Physics.Mass, light, heavy);
        using var hash = new GoldenHash();
        Assert.Equal(collider, hash.Add(helm.Physics.Mass).Add<Vector3>([helm.Physics.CentreOfMass]).Add(helm.Physics.Hulls[0].Points).ToString());
    }

    // Fitted to a slim small person and to a broad tall one, with a cap, a scarf and a cape under it: nothing of them comes through the metal in the two levels one sees near by, and under a
    // closed helm there is no head at all. A hat hides the crown and leaves the face with its eyes.
    [Theory]
    [InlineData(1.55f, 0f, 0.2f, "guard")]
    [InlineData(1.95f, 1f, 0.8f, "guard")]
    [InlineData(1.75f, 0.5f, 0.5f, "hat")]
    [Trait("Category", "Slow")]
    public void Nothing_of_who_wears_it_comes_through(float height, float male, float flesh, string kind)
    {
        var person = HumanRecipe.From(height, Seed.From(3)) with { Male = male, Muscle = flesh, Weight = flesh };
        var human = new HumanGenerator().Generate(person, new GenContext(new GenScratch(0)));
        var helm = Recipe(kind).Fitting(human.Skeleton, human.Names);
        var (bone, offset) = helm.On(human.Skeleton, human.Names);
        var at = human.Skeleton.Bones[bone].Position + offset;
        var mesh = new HumanMeshGenerator().Generate(new HumanMeshRecipe(person, HumanLook.InCape with { Helm = helm }), new GenContext(new GenScratch(64 << 20)));
        for (var n = 0; n < 2; n++)
        {
            var level = mesh.Levels[n];
            var eyes = 0;
            for (var i = 0; i < level.Indices.Length; i++)
            {
                var place = level.Vertices[(int)level.Indices[i]].Position - at;
                eyes += level.Weights[(int)level.Indices[i]][0].Bone == human.Names.IndexOf(HumanoidBones.LeftEye) ? 1 : 0;

                // Below its rim cloth may lie as wide as it likes, and one triangle of it reaches a little higher. The rim falls evenly from front to back.
                var rim = -helm.Below - (helm.Drop * Math.Clamp(0.5f - (place.Z / helm.Depth), 0, 1));
                if (place.Y > rim + 0.045f)
                {
                    Assert.True(helm.Hides(place), $"level {n}: {place} is outside the helm");
                    Assert.False(kind == "guard" && place.Y > rim + 0.06f, $"level {n}: {place} is built, and nobody sees it");
                }
            }

            Assert.Equal(kind == "hat", eyes > 0);
        }
    }

    [Theory]
    [InlineData("begun", "A helm's Width is from")]
    [InlineData("slit", "has no room for a Slit")]
    [InlineData("eyes", "this body has no \"leftEye\"")]
    public void What_is_no_helm_is_refused(string what, string message)
    {
        var guard = HelmRecipe.Guard(Seed.From(1));
        var walker = new StoneWalkerGenerator().Generate(StoneWalkerRecipe.From(2, Seed.From(1)), new GenContext(new GenScratch(16 << 20)));
        Assert.Contains(message, Assert.ThrowsAny<ArgumentException>(() => what switch
        {
            "begun" => Generator.Generate(new HelmRecipe(Seed.From(1)), new GenContext(new GenScratch(16 << 20))),
            "slit" => Generator.Generate(guard with { Below = 0 }, new GenContext(new GenScratch(16 << 20))),
            _ => (object)guard.Fitting(walker.Skeleton, walker.Names),
        }).Message, StringComparison.Ordinal);
    }

    private static HelmRecipe Recipe(string kind) => kind switch
    {
        "guard" => HelmRecipe.Guard(Seed.From(5)),
        "open" => HelmRecipe.Guard(Seed.From(5)) with { Closed = 0.75f, Metal = new(0.55f, 0.36f, 0.16f) },
        "studded" => HelmRecipe.Guard(Seed.From(7)) with { Brim = 0.05f, BrimFall = 0.3f, Rivets = 40, Breaths = 5 },
        _ => HelmRecipe.KettleHat(Seed.From(6)),
    };

    // Whether a triangle lies on the way.
    private static bool IsBlocked(DetailLevel level, Vector3 from, Vector3 way)
    {
        for (var i = 0; i < level.Indices.Length; i += 3)
        {
            var (a, b, c) = (level.Vertices[(int)level.Indices[i]].Position, level.Vertices[(int)level.Indices[i + 1]].Position, level.Vertices[(int)level.Indices[i + 2]].Position);
            var (ab, ac) = (b - a, c - a);
            var p = Vector3.Cross(way, ac);
            var det = Vector3.Dot(ab, p);
            if (MathF.Abs(det) < 1e-12f)
            {
                continue;
            }

            var u = Vector3.Dot(from - a, p) / det;
            var q = Vector3.Cross(from - a, ab);
            var v = Vector3.Dot(way, q) / det;
            if (u >= 0 && v >= 0 && u + v <= 1 && Vector3.Dot(ac, q) / det > 0)
            {
                return true;
            }
        }

        return false;
    }
}
