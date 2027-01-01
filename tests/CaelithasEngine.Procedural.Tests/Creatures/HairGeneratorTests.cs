using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Tests.Creatures;

public sealed class HairGeneratorTests
{
    // The same Recipe gives the same hair, on a horse with chains and on a donkey without; and each Detail Level has far fewer triangles than the one before it, down to a few hundred.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("horse", 1.5f, 8_000)]
    [InlineData("donkey", 1.1f, 3_000)]
    public void Hair_is_pure_and_gets_lighter_with_distance(string kind, float height, int most)
    {
        var (plan, hair) = kind == "horse" ? (AnimalPlan.BlackForestHorse, HairPlan.BlackForestHorse) : (TestAnimals.Donkey, TestAnimals.DonkeyHair);
        GoldenTest.CheckPure(new HairGenerator(), new HairRecipe(AnimalRecipe.From(plan, height, Seed.From(7)), hair, AnimalCoat.ChestnutPaleLegs with { Zones = [] }), (bundle, golden) =>
        {
            var before = most;
            for (var level = 0; level < MeshBundle.LevelCount; level++)
            {
                var mesh = bundle.Mesh.Levels[level];
                Assert.InRange(mesh.Triangles, 1, before);
                before = mesh.Triangles / 2;
                foreach (var vertex in mesh.Vertices)
                {
                    golden.Add<System.Numerics.Vector3>([vertex.Position, vertex.Normal]).Add<float>([vertex.TexCoord0.X, vertex.TexCoord0.Y]);
                }
            }
        });
    }

    // Hair on a part the animal hasn't is refused, and the message says which it has.
    [Fact]
    public void Hair_on_a_part_that_is_missing_is_refused()
    {
        var recipe = new HairRecipe(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1, Seed.From(1)), HairPlan.BlackForestHorse);
        var fault = Assert.Throws<ArgumentException>(() => new HairGenerator().Generate(recipe, new GenContext(new GenScratch(0))));
        Assert.Contains("\"mane\"", fault.Message, StringComparison.Ordinal);
        Assert.Contains("hind leg", fault.Message, StringComparison.Ordinal);
    }
}
