using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Tests.Bark;

public sealed class BarkGeneratorTests
{
    private static readonly GenContext Context = new(new GenScratch(0));

    public static TheoryData<string> Species => new(["broadleaf", "birch", "birch-base", "conifer", "furrowed"]);

    // Every map continues across the tile's edges. Row by row, the step from the last texel to the first ranks among
    // that row's steps between neighbours like any other: averaged over the rows, its rank stays near the middle (a
    // seam would put it near the top, as every row would jump there). The same down the columns, for each species and
    // two Seeds.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_EveryMapTilesAcrossItsEdges(string species)
    {
        for (var seed = 0UL; seed < 2; seed++)
        {
            var bark = new BarkGenerator().Generate(Recipe(species, seed) with { Size = 128 }, Context);
            foreach (var (name, map, channels) in (ReadOnlySpan<(string, float[], int)>)[
                ("albedo", bark.Albedo, 3), ("normal", bark.Normal, 2), ("height", bark.Height, 1), ("roughness", bark.Roughness, 1),
                ("moss", bark.Moss, 1), ("lichen", bark.Lichen, 1)])
            {
                Assert.True(SeamRank(map, bark.Size, channels, across: true) < 0.75, $"{species} Seed {seed} {name}: the seam across ranks {SeamRank(map, bark.Size, channels, across: true):F2}");
                Assert.True(SeamRank(map, bark.Size, channels, across: false) < 0.75, $"{species} Seed {seed} {name}: the seam down ranks {SeamRank(map, bark.Size, channels, across: false):F2}");
            }
        }
    }

    // Each species' measured furrow spacing, plate length, furrow depth, lenticel length and luma fall within its
    // Reference Set targets for every Seed, at the sample's density (512 texels on 0.8 m: about 1.6 mm a texel).
    [Theory]
    [MemberData(nameof(Species))]
    [Trait("Category", "Slow")]
    public void Species_AnySeed_StatisticsMeetTheReferenceTargets(string species)
    {
        for (var seed = 0UL; seed < 4; seed++)
        {
            var recipe = Recipe(species, seed) with { Size = 512 };
            var s = new BarkGenerator().Generate(recipe, Context).Statistics;
            var t = recipe.Targets;
            Within(s.FurrowSpacing * 100, t.FurrowSpacingCm, $"{species} Seed {seed} furrow spacing, cm");
            Within(s.PlateLength * 100, t.PlateLengthCm, $"{species} Seed {seed} plate length, cm");
            Within(s.FurrowDepth * 1000, t.FurrowDepthMm, $"{species} Seed {seed} furrow depth, mm");
            if (t.LenticelLengthMm.Max > 0 && s.Lenticels > 0)
            {
                Within(s.LenticelLength * 1000, t.LenticelLengthMm, $"{species} Seed {seed} lenticel length, mm");
            }

            var m = s.MeanAlbedo;
            var luma = (0.2126 * Srgb.FromLinear((float)m.X)) + (0.7152 * Srgb.FromLinear((float)m.Y)) + (0.0722 * Srgb.FromLinear((float)m.Z));
            Within(luma, t.Luma, $"{species} Seed {seed} sRGB luma");
        }
    }

    // The maps stay in range: albedo under the Recipe's lightest colour with its mottle, plate tone and grain,
    // unit normals, height and roughness 0 to 1 with much of the relief's span used (two fifths where the bark fractures,
    // a fifth on smooth bark, whose relief is under a millimetre: 50 of a byte's 255 steps), and the moss
    // and lichen masks covering the Recipe's shares.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_MapsStayInTheirRanges(string species)
    {
        for (var seed = 0UL; seed < 2; seed++)
        {
            var recipe = Recipe(species, seed) with { Size = 128 };
            var bark = new BarkGenerator().Generate(recipe, Context);
            var texels = bark.Size * bark.Size;
            var lightest = 0.0;
            foreach (var c in (ReadOnlySpan<Brutal.Numerics.double3>)[recipe.Outer, recipe.Aged, recipe.Stain, recipe.Under, recipe.Furrow, recipe.Lenticel, recipe.Lichen, recipe.LichenTint, recipe.Moss])
            {
                lightest = Math.Max(lightest, Math.Max(c.X, Math.Max(c.Y, c.Z)));
            }

            double moss = 0, lichen = 0, low = 1, high = 0;
            for (var t = 0; t < texels; t++)
            {
                for (var c = 0; c < 3; c++)
                {
                    Assert.InRange(bark.Albedo[(t * 3) + c], 0f, (float)(lightest * (1 + recipe.Mottle) * (1 + recipe.PlateVariation) * 1.2));
                }

                var nx = bark.Normal[t * 2];
                var ny = bark.Normal[(t * 2) + 1];
                Assert.True((nx * nx) + (ny * ny) <= 1.0001f, $"{species} Seed {seed}: normal ({nx}, {ny}) at {t}");
                Assert.InRange(bark.Height[t], 0f, 1f);
                Assert.InRange(bark.Roughness[t], 0f, 1f);
                Assert.InRange(bark.Moss[t], 0f, 1f);
                Assert.InRange(bark.Lichen[t], 0f, 1f);
                moss += bark.Moss[t];
                lichen += bark.Lichen[t];
                low = Math.Min(low, bark.Height[t]);
                high = Math.Max(high, bark.Height[t]);
            }

            Assert.InRange(moss / texels, recipe.MossCover - 0.03, recipe.MossCover + 0.03);
            Assert.InRange(lichen / texels, recipe.LichenCover - 0.03, recipe.LichenCover + 0.03);
            Assert.True(high - low > (recipe.CrackOnset < recipe.Age ? 0.4 : 0.2), $"{species} Seed {seed}: heights span only {low:F3} to {high:F3}");
            Assert.True(bark.DepthMetres > 0);
        }
    }

    // A young limb's bark is smooth and an old trunk's fractured: furrows appear past the crack onset, and space out and
    // deepen as the bark ages. The pattern is the bark's, not the map's: the spacing at 256² is within 15% of 512²'s.
    [Fact]
    [Trait("Category", "Slow")]
    public void Furrowed_Ageing_FurrowsOpenThenSpaceOutAndDeepen()
    {
        var oak = BarkSpecies.Furrowed(Seed.From(3)) with { Size = 256 };
        Assert.Equal(0, new BarkGenerator().Generate(oak with { Age = 0.1 }, Context).Statistics.FurrowShare);
        var middle = new BarkGenerator().Generate(oak with { Age = 0.5 }, Context).Statistics;
        var old = new BarkGenerator().Generate(oak, Context).Statistics;
        Assert.True(middle.FurrowSpacing > 0, "a half-grown trunk has furrows");
        Assert.True(old.FurrowSpacing > 1.2 * middle.FurrowSpacing, $"spacing {middle.FurrowSpacing:F4} m at age 0.5, {old.FurrowSpacing:F4} m at 1");
        Assert.True(old.FurrowDepth > 1.5 * middle.FurrowDepth, $"depth {middle.FurrowDepth:F4} m at age 0.5, {old.FurrowDepth:F4} m at 1");

        var fine = new BarkGenerator().Generate(oak with { Size = 512 }, Context).Statistics;
        Assert.InRange(old.FurrowSpacing, 0.85 * fine.FurrowSpacing, 1.15 * fine.FurrowSpacing);
    }

    // A bark material is the generator's own tile: its albedo, height and roughness equal the BarkBundle's, and its
    // normal matches, for fractured bark.
    [Fact]
    public void Material_FixedSeed_IsTheGeneratorsTile()
    {
        var recipe = BarkSpecies.Furrowed(Seed.From(5)) with { Size = 64 };
        var bark = new BarkGenerator().Generate(recipe, Context);
        var maps = new MaterialGenerator().Generate(BarkMaterials.Tile(recipe), Context);
        for (var t = 0; t < 64 * 64; t++)
        {
            for (var c = 0; c < 3; c++)
            {
                Assert.Equal(bark.Albedo[(t * 3) + c], maps.Albedo[(t * 4) + c]);
            }

            Assert.Equal(bark.Height[t], maps.Height[t]);
            Assert.Equal(bark.Roughness[t], maps.OcclusionRoughnessMetallic[(t * 3) + 1]);
            Assert.InRange(maps.Normal[t * 2] - bark.Normal[t * 2], -1e-5f, 1e-5f);
            Assert.InRange(maps.Normal[(t * 2) + 1] - bark.Normal[(t * 2) + 1], -1e-5f, 1e-5f);
        }
    }

    // A Recipe out of range is refused, naming what to fix.
    [Theory]
    [InlineData("size")]
    [InlineData("age")]
    [InlineData("spacing")]
    [InlineData("colour")]
    [InlineData("fibres")]
    public void Recipe_OutOfRange_IsRefused(string field)
    {
        var good = BarkSpecies.Furrowed(Seed.From(1)) with { Size = 16 };
        var bad = field switch
        {
            "size" => good with { Size = 100 },
            "age" => good with { Age = 1.5 },
            "spacing" => good with { TileMetres = 4, FurrowSpacing = (0.01, 0.02) },
            "colour" => good with { Outer = new Brutal.Numerics.double3(0.2, 1.2, 0.1) },
            _ => good with { Fibres = (BarkFibres)7 },
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => new BarkGenerator().Generate(bad, Context));
    }

    private static BarkRecipe Recipe(string species, ulong seed) => species switch
    {
        "birch" => BarkSpecies.Birch(Seed.From(seed)),
        "birch-base" => BarkSpecies.BirchBase(Seed.From(seed)),
        "conifer" => BarkSpecies.Conifer(Seed.From(seed)),
        "furrowed" => BarkSpecies.Furrowed(Seed.From(seed)),
        _ => BarkSpecies.Broadleaf(Seed.From(seed)),
    };

    private static void Within(double value, (double Min, double Max) range, string what) =>
        Assert.True(value >= range.Min && value <= range.Max, $"{what}: {value:F2}, target {range.Min} to {range.Max}");

    // The seam step's rank among each row's (or column's) neighbour steps, 0 the smallest to 1 the largest, ties half,
    // averaged over the rows (or columns).
    private static double SeamRank(float[] map, int size, int channels, bool across)
    {
        Span<double> steps = stackalloc double[size];
        var total = 0.0;
        for (var a = 0; a < size; a++)
        {
            for (var b = 0; b < size; b++)
            {
                var next = (b + 1) % size;
                var p = across ? (a * size) + b : (b * size) + a;
                var q = across ? (a * size) + next : (next * size) + a;
                var step = 0.0;
                for (var c = 0; c < channels; c++)
                {
                    step += Math.Abs(map[(p * channels) + c] - map[(q * channels) + c]);
                }

                steps[b] = step;
            }

            var seam = steps[size - 1];
            var below = 0.0;
            for (var b = 0; b < size - 1; b++)
            {
                below += steps[b] < seam ? 1 : steps[b] == seam ? 0.5 : 0;
            }

            total += below / (size - 1);
        }

        return total / size;
    }
}
