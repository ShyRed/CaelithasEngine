using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Staffs;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Staffs;

/// <summary>Staffs: a shaft that stands on its foot, and what sits on it.</summary>
public sealed class StaffGeneratorTests
{
    // Unlike ones from the same numbers: a foot soldier's spear, a winged one, a glaive with a single edge, a paddle all of wood, a crooked stick with nothing on it. Each is closed in every Detail Level and within its
    // budget, as long as asked, stands on its foot, and is as wide as its blade or lugs, further to one side where it has one edge. Real ones weigh as much: the spear it is after 2.6 kg, the winged one 1.8 kg (Metropolitan
    // Museum of Art, 14.25.394 and 14.25.12). Collider and mass are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("spear", 2.0, 3.0, 0.0475, 0.0475, 2, "9818f134d2a668f52233b4b0885b17e5")]
    [InlineData("winged", 1.5, 2.3, 0.0855, 0.0855, 2, "b17006a2b7f30ec5f455b9a075a85766")]
    [InlineData("glaive", 1.6, 2.8, 0.055, 0.0178, 2, "9bdccdd868bf128dd937e9208c37e8bd")]
    [InlineData("paddle", 0.6, 1.6, 0.08, 0.08, 1, "5cad5ee2cfc347d49d12044e4b06474f")]
    [InlineData("stick", 0.3, 0.8, 0.014, 0.014, 1, "46a1d5ee7cdb30e7e67962e05fb2c421")]
    public void Unlike_staffs_stand_on_their_foot_as_long_and_heavy_as_real_ones(string kind, double light, double heavy, double left, double right, int materials, string collider)
    {
        var recipe = Recipe(kind);
        var staff = new StaffGenerator().Generate(recipe, new GenContext(new GenScratch(16 << 20)));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var (what, level) = ($"{kind}, level {n}", staff.Levels[n]);
            Assert.InRange(level.Triangles, 1, StaffGenerator.Budgets.Of(n));
            ClosedMesh.Check(level, what);
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var vertex in level.Vertices)
            {
                (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
            }

            Assert.Equal(0, min.Y, 0.001f);
            Assert.Equal(recipe.Length, max.Y, 0.001f);
            Assert.InRange(max.X, left - 0.004, left + recipe.Crook + 0.004);
            Assert.InRange(-min.X, right - 0.004, right + recipe.Crook + 0.004);
            Assert.Equal(materials, level.Submeshes.Length);
            Assert.Equal(materials, level.Submeshes.ToArray().Select(static part => part.Material).Distinct().Count());
        }

        Assert.InRange(staff.Physics.Mass, light, heavy);
        using var hash = new GoldenHash();
        Assert.Equal(collider, hash.Add(staff.Physics.Mass).Add<Vector3>([staff.Physics.CentreOfMass]).Add(staff.Physics.Hulls[0].Points).ToString());
    }

    [Theory]
    [InlineData("falls", "Point 2 of the Blade is")]
    [InlineData("tip", "has two points at least")]
    [InlineData("long", "A staff's Head.Length is from")]
    public void A_staff_that_cannot_be_says_why(string kind, string says)
    {
        var spear = StaffRecipe.Spear(Seed.From(1));
        var head = spear.Head!.Value;
        var recipe = kind switch
        {
            "falls" => spear with { Head = head with { Blade = [new(0.1f, 0.01f), new(0.3f, 0.02f), new(0.2f, 0)] } },
            "tip" => spear with { Head = head with { Blade = [new(0.1f, 0.01f)] } },
            _ => spear with { Length = 0.5f, Wrap = null },
        };
        Assert.Contains(says, Assert.Throws<ArgumentException>(() => new StaffGenerator().Generate(recipe, new GenContext(new GenScratch(16 << 20)))).Message, StringComparison.Ordinal);
    }

    private static StaffRecipe Recipe(string kind) => kind switch
    {
        "spear" => StaffRecipe.Spear(Seed.From(2)),

        // A long straight blade with square shoulders, and wings that rise.
        "winged" => new StaffRecipe(Seed.From(3))
        {
            Length = 2.267f, Radius = 0.0145f, TopRadius = 0.0135f,
            Head = new StaffHead([new(0.19f, 0.029f), new(0.35f, 0.023f), new(0.52f, 0.011f), new(0.595f, 0.005f), new(0.61f, 0)], 0.011f) { Socket = 0.22f, Lugs = new StaffLugs(0.13f, 0.0855f, 0.06f, 0.004f, 0.03f) },
        },

        // One edge that curves back to the tip, and a thick back.
        "glaive" => new StaffRecipe(Seed.From(4))
        {
            Length = 2.1f, Radius = 0.016f, TopRadius = 0.0155f, Shoe = 0.07f,
            Head = new StaffHead([new(0.1f, 0.012f, 0.01f), new(0.2f, 0.04f, 0.012f), new(0.38f, 0.055f, 0.012f), new(0.5f, 0.035f, 0.01f), new(0.56f, 0, 0.008f)], 0.007f) { Socket = 0.12f, Ridge = 0.6f },
        },
        "paddle" => new StaffRecipe(Seed.From(5))
        {
            Length = 1.6f, Radius = 0.015f, TopRadius = 0.015f,
            Head = new StaffHead([new(0, 0.015f), new(0.12f, 0.05f), new(0.3f, 0.08f), new(0.45f, 0.076f), new(0.52f, 0.04f), new(0.535f, 0)], 0.02f) { IsWood = true, Ridge = 0.7f },
        },
        _ => new StaffRecipe(Seed.From(6)) { Length = 1.35f, Radius = 0.014f, TopRadius = 0.0125f, Crook = 0.02f },
    };
}
