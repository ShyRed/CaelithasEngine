using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Meshes;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Grass;

public sealed class GrassGeneratorTests
{
    private const int Scratch = 1 << 16;

    public static TheoryData<string> Species => new(["meadow", "flowers", "ground-cover"]);

    // Every level of each kind is pinned: blades of 7, 5 and 4 vertices, the card, the heads and their wind words.
    [Theory]
    [InlineData("meadow", "1436614f326e22ab9f9da9c1c5b29f11")]
    [InlineData("flowers", "fa9ac14bed6cb4627436383400d36a13")]
    [InlineData("ground-cover", "123cc5eb8a4792c29ebb1c4523c781c1")]
    public void Species_FixedSeed_EveryLevelIsPinned(string species, string hash)
    {
        GoldenTest.Check(new GrassGenerator(), Recipe(species, 7), version: 1, hash, (clump, golden) =>
        {
            foreach (var level in clump.Levels)
            {
                golden.Add<MeshFileVertex>(level.Vertices).Add<uint>(level.Indices).Add<MeshFileSubmesh>(level.Submeshes);
            }
        }, Scratch);
    }

    // Each level has exactly the blades, card and heads it is meant to, within its budget and cheaper than the last,
    // for 1,000 Seeds of each kind.
    [Theory]
    [Trait("Category", "Slow")]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_LevelsKeepTheirBudgets(string species)
    {
        Parallel.For(0, 1_000, () => new GenScratch(Scratch), (seed, _, scratch) =>
        {
            scratch.Reset();
            var recipe = Recipe(species, (ulong)seed);
            var levels = new GrassGenerator().Generate(recipe, new GenContext(scratch)).Levels;
            for (var l = 0; l < levels.Length; l++)
            {
                Assert.Equal(GrassGenerator.Triangles(l, recipe.Blades, recipe.Flowers), levels[l].Triangles);
                Assert.InRange(levels[l].Triangles, 1, recipe.Details.Of(l));
                Assert.True(l == 0 || levels[l].Triangles < levels[l - 1].Triangles, $"{species} Seed {seed}: Level {l} is not cheaper than Level {l - 1}.");
            }

            return scratch;
        }, _ => { });
    }

    // Blades and the card sway from still roots to tips that move fully, and never flutter; heads ride their stems'
    // tips and flutter at their rims.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_BladesSwayFromTheirRoots(string species)
    {
        Gen.ULong.Sample(seed =>
        {
            var clump = new GrassGenerator().Generate(Recipe(species, seed), new GenContext(new GenScratch(Scratch)));
            foreach (var level in clump.Levels)
            {
                var roots = level.Vertices.ToArray().Where(v => v.Position.Y < 1e-4f).ToArray();
                Assert.NotEmpty(roots);
                Assert.All(roots, v => Assert.Equal(0u, v.Color & 0xFF));
                foreach (var submesh in level.Submeshes)
                {
                    var words = level.Indices.Slice((int)submesh.FirstIndex, (int)submesh.IndexCount).ToArray().Select(i => level.Vertices[(int)i].Color).ToArray();
                    if (submesh.Material == GrassGenerator.BladeSlot)
                    {
                        Assert.Equal(255u, words.Max(w => w & 0xFF));
                        Assert.All(words, w => Assert.Equal(0u, (w >> 16) & 0xFF));
                    }
                    else
                    {
                        Assert.All(words, w => Assert.Equal(255u, w & 0xFF));
                        Assert.Equal(255u, words.Max(w => (w >> 16) & 0xFF));
                    }
                }
            }
        }, iter: 8);
    }

    // A clump that cannot fit its budgets, whose budgets or costs would rise with distance, or that asks for a low-poly
    // variant grass does not have, is refused up front.
    [Theory]
    [InlineData("too-many-blades", "over its budget")]
    [InlineData("rising-budgets", "must not rise")]
    [InlineData("too-few-blades", "costs no less at Level 3")]
    [InlineData("low-poly", "no low-poly variant")]
    public void Recipe_TheGeneratorCannotMeet_IsRefused(string edit, string message)
    {
        var meadow = Recipe("meadow", 1);
        var recipe = edit switch
        {
            "low-poly" => meadow with { Details = DetailBudgets.Grass with { LowPoly = true } },
            "rising-budgets" => meadow with { Details = DetailBudgets.Grass with { Level2 = 80 } },
            "too-few-blades" => meadow with { Blades = 3 },
            _ => meadow with { Blades = 20 },
        };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new GrassGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    private static GrassRecipe Recipe(string species, ulong seed) => species switch
    {
        "meadow" => GrassSpecies.Meadow(Seed.From(seed)),
        "flowers" => GrassSpecies.Flowers(Seed.From(seed)),
        "ground-cover" => GrassSpecies.GroundCover(Seed.From(seed)),
        _ => throw new ArgumentOutOfRangeException(nameof(species), species, "Pick meadow, flowers or ground-cover."),
    };
}
