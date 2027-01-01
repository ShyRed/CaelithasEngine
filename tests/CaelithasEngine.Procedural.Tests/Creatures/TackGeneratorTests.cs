using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Tests.Creatures;

public sealed class TackGeneratorTests
{
    // The same Recipe gives the same tack, lighter from level to level, and only what its plan has: a bridle alone is for nobody to sit on, a pack saddle has no stirrups, and a halter's rope hangs free in the middle.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("riding", 4, 1)]
    [InlineData("bareback", 2, 0)]
    [InlineData("pack", 1, 0)]
    [InlineData("dragon", 6, 2)]
    public void Tack_is_pure_and_has_what_its_plan_has(string kind, int lines, int seats)
    {
        var tack = kind switch { "riding" => TackPlan.Riding, "dragon" => TestTack.DragonForTwo, "bareback" => TackPlan.Riding with { Saddles = [], Lines = [TackPlan.Riding.Lines[0] with { HeldBy = null }] }, _ => TestTack.DonkeyPack };
        var (animal, height) = kind switch { "pack" => (TestAnimals.Donkey, 1.1f), "dragon" => (TestAnimals.Dragon, 3.5f), _ => (AnimalPlan.BlackForestHorse, 1.5f) };
        GoldenTest.CheckPure(new TackGenerator(), new TackRecipe(AnimalRecipe.From(animal, height, Seed.From(7)), tack), (bundle, golden) =>
        {
            Assert.Equal(lines, bundle.Lines.Length);
            Assert.Equal(seats, bundle.Seats.Length);
            Assert.All(bundle.Seats, static seat => Assert.Equal(2, seat.Feet.Length));
            Assert.Equal(kind != "pack", bundle.Lines[0].HeldOn is not null);
            var before = int.MaxValue;
            for (var level = 0; level < MeshBundle.LevelCount; level++)
            {
                var mesh = bundle.Mesh.Levels[level];
                Assert.InRange(mesh.Triangles, 1, before);
                before = mesh.Triangles * 3 / 4;
                foreach (var vertex in mesh.Vertices)
                {
                    golden.Add<Vector3>([vertex.Position, vertex.Normal]).Add<float>([vertex.TexCoord0.X, vertex.TexCoord0.Y]);
                }

                // The same on both sides.
                var (left, right) = (mesh.Vertices.ToArray().Max(static vertex => vertex.Position.X), mesh.Vertices.ToArray().Min(static vertex => vertex.Position.X));
                Assert.Equal(left, -right, 1e-4f);
            }
        });
    }

    // Tack for another kind of animal is refused, and the message says what this one has. So are two of one name, whose bones nobody could tell apart.
    [Theory]
    [InlineData("collar", "hind leg")]
    [InlineData("rein", "name of its own")]
    [InlineData("stirrup", "the saddle's own")]
    public void Tack_that_cannot_be_is_refused(string name, string says)
    {
        var tack = name == "collar" ? TackPlan.Riding with { Straps = [new TackStrap(name, [new("hump", 0.5f), new("trunk", 0.5f, 1)])] } : TackPlan.Riding with { Lines = [.. TackPlan.Riding.Lines, TackPlan.Riding.Lines[0] with { Name = name }] };
        var fault = Assert.Throws<ArgumentException>(() => new TackGenerator().Generate(new TackRecipe(AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)), tack), new GenContext(new GenScratch(0))));
        Assert.Contains(name, fault.Message, StringComparison.Ordinal);
        Assert.Contains(says, fault.Message, StringComparison.Ordinal);
    }

    // A girth where a leg grows can't be laid, and says so, and what to do. Beneath a folded wing one fits.
    [Fact]
    public void Tack_that_runs_out_along_a_leg_is_refused()
    {
        static TackBundle Girth(float along) => new TackGenerator().Generate(
            new TackRecipe(AnimalRecipe.From(TestAnimals.Dragon, 3.5f, Seed.From(1)), new TackPlan { Straps = [new TackStrap("girth", [new("trunk", along), new("trunk", along, 1)])] }), new GenContext(new GenScratch(0)));
        Assert.NotEqual(0, Girth(0.55f).Mesh.Levels[0].Triangles);
        var fault = Assert.Throws<ArgumentException>(() => Girth(0.85f));
        Assert.Contains("before or behind", fault.Message, StringComparison.Ordinal);
    }
}
