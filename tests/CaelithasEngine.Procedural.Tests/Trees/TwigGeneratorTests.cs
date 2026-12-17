using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Tests.Trees;

public sealed class TwigGeneratorTests
{
    private static readonly GenContext Context = new(new GenScratch(0));

    public static TheoryData<string> Species => new(["broadleaf", "birch", "conifer"]);

    // What Preview measures for each species falls within its Reference Set targets, for eight Seeds: the leaves or
    // needles on a twig, the share of a one-twig cell and of the dense cell they cover after the hidden ones are
    // dropped, and no twig shrunk by more than a fifth to fit its cell.
    [Theory]
    [MemberData(nameof(Species))]
    [Trait("Category", "Slow")]
    public void Species_AnySeed_StatisticsMeetTheirTargets(string species)
    {
        var misses = new List<string>();
        for (var seed = 0UL; seed < 8; seed++)
        {
            var recipe = Recipe(species, seed) with { Size = 256 };
            var targets = recipe.Targets;
            var twigs = new TwigGenerator().Generate(recipe, Context).Twigs;
            for (var cell = 0; cell < 4; cell++)
            {
                var twig = twigs[cell];
                var coverage = cell == 3 ? targets.DenseCoverage : targets.Coverage;
                if (twig.Coverage < coverage.Min || twig.Coverage > coverage.Max || twig.Scale < 0.8
                    || (cell < 3 && (twig.Leaves < targets.Leaves.Min || twig.Leaves > targets.Leaves.Max)))
                {
                    misses.Add($"Seed {seed} cell {cell}: coverage {twig.Coverage:F3}, {twig.Leaves} leaves, {twig.Dropped} dropped, shrunk to {twig.Scale:F2}, {twig.Layers:F2} layers");
                }
            }
        }

        Assert.True(misses.Count == 0, $"{species}:\n{string.Join('\n', misses)}");
    }

    // Each twig stays inside its cell's gutter of 1/64, so box mips never mix cells while the gutter is a texel or more
    // (mips 0 to 3 at 1,024²), and its shoot leaves the cell's bottom edge in the middle, where the tree mesher's cards
    // meet their limb.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_TwigsStayInTheirCellsAndRiseFromTheBottomMiddle(string species)
    {
        for (var seed = 0UL; seed < 2; seed++)
        {
            var atlas = new TwigGenerator().Generate(Recipe(species, seed) with { Size = 256 }, Context);
            var (size, cellPx) = (atlas.Size, atlas.Size / 2);
            var gutter = cellPx / 64;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var (cx, cy) = (x % cellPx, y % cellPx);
                    if (cx < gutter || cy < gutter || cx >= cellPx - gutter || cy >= cellPx - gutter)
                    {
                        Assert.True(atlas.Albedo[(((y * size) + x) * 4) + 3] == 0, $"{species} Seed {seed}: coverage in the gutter at ({x}, {y})");
                    }
                }
            }

            for (var cell = 0; cell < 4; cell++)
            {
                var (ox, oy) = ((cell % 2) * cellPx, (cell / 2) * cellPx);
                var row = oy + cellPx - gutter - 1;
                var stem = Math.Max(atlas.Albedo[(((row * size) + ox + (cellPx / 2) - 1) * 4) + 3], atlas.Albedo[(((row * size) + ox + (cellPx / 2)) * 4) + 3]);
                Assert.True(stem > 0.25f, $"{species} Seed {seed} cell {cell}: the shoot does not reach the bottom middle ({stem:F2})");
            }
        }
    }

    // The bake shades where leaves overlap: in the dense cell leaves lie over leaves, hidden ones are dropped, the
    // occlusion falls well below open, and less light passes through its leaves than through a one-twig cell's.
    // Normals dome outwards: they lean further right on a cell's right half than on its left, and further up on its
    // upper half. The maps stay in range.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_OverlapsAreShadedAndNormalsDomeOutwards(string species)
    {
        Span<double> through = stackalloc double[4];
        Span<int> count = stackalloc int[4];
        Span<double> lean = stackalloc double[4];
        Span<int> halves = stackalloc int[4];
        for (var seed = 0UL; seed < 2; seed++)
        {
            var atlas = new TwigGenerator().Generate(Recipe(species, seed) with { Size = 128 }, Context);
            var name = $"{species} Seed {seed}";
            Assert.True(atlas.Twigs[3].Layers > 1.15, $"{name}: {atlas.Twigs[3].Layers:F2} leaves over a covered texel of the dense cell");
            Assert.True(atlas.Twigs[3].Dropped > 0, $"{name}: no hidden leaf dropped from the dense cell");
            var (size, cellPx) = (atlas.Size, atlas.Size / 2);
            through.Clear();
            count.Clear();
            lean.Clear();
            halves.Clear();
            var (occlusion, least) = (0.0, 1.0);
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var t = (y * size) + x;
                    var alpha = atlas.Albedo[(t * 4) + 3];
                    Assert.InRange(alpha, 0f, 1f);
                    Assert.InRange(atlas.Occlusion[t], 0f, 1f);
                    var (nx, ny) = (atlas.Normal[t * 2], atlas.Normal[(t * 2) + 1]);
                    Assert.True((nx * nx) + (ny * ny) <= 1.0001f, $"{name}: normal ({nx}, {ny}) at texel {t}");
                    if (alpha < 1)
                    {
                        continue;
                    }

                    var cell = ((y / cellPx) * 2) + (x / cellPx);
                    through[cell] += atlas.Transmittance[(t * 3) + 1];
                    count[cell]++;
                    occlusion += atlas.Occlusion[t];
                    least = Math.Min(least, atlas.Occlusion[t]);
                    var (right, up) = ((x % cellPx) >= cellPx / 2, (y % cellPx) < cellPx / 2);
                    lean[right ? 0 : 1] += nx;
                    halves[right ? 0 : 1]++;
                    lean[up ? 2 : 3] += ny;
                    halves[up ? 2 : 3]++;
                }
            }

            var covered = count[0] + count[1] + count[2] + count[3];
            Assert.True(occlusion / covered < 0.97, $"{name}: mean occlusion {occlusion / covered:F3} over the leaves");
            Assert.True(least < 0.75, $"{name}: the most occluded leaf texel is at {least:F3}");
            // A needle passes about 1% of the light, so through spruce the difference is noise.
            Assert.True(species == "conifer" || through[3] / count[3] < through[0] / count[0], $"{name}: light through the dense cell {through[3] / count[3]:F4}, a twig {through[0] / count[0]:F4}");
            for (var h = 0; h < 4; h++)
            {
                lean[h] /= Math.Max(halves[h], 1);
            }

            Assert.True(lean[0] > lean[1] + 0.05, $"{name}: normals lean {lean[0]:F3} right on the right halves, {lean[1]:F3} on the left");
            Assert.True(lean[2] > lean[3] + 0.05, $"{name}: normals lean {lean[2]:F3} up on the upper halves, {lean[3]:F3} on the lower");
        }
    }

    // A Recipe out of range is refused, naming the field.
    [Theory]
    [InlineData("size", "Size")]
    [InlineData("side", "Side")]
    [InlineData("internode", "Internode")]
    [InlineData("fan", "Fan")]
    [InlineData("leaves", "Aspect")]
    [InlineData("colour", "Shoot")]
    public void Recipe_OutOfRange_IsRefusedNamingTheField(string change, string field)
    {
        var recipe = TwigSpecies.Broadleaf(Seed.From(1));
        recipe = change switch
        {
            "size" => recipe with { Size = 4096 },
            "side" => recipe with { Side = 5 },
            "internode" => recipe with { Internode = (0.03, 0.01) },
            "fan" => recipe with { Fan = 1 },
            "leaves" => recipe with { Leaves = recipe.Leaves with { Aspect = (0.5, 2) } },
            _ => recipe with { Shoot = new double3(1.5, 0.1, 0.1) },
        };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new TwigGenerator().Generate(recipe, Context));
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
    }

    internal static TwigRecipe Recipe(string species, ulong seed) => species switch
    {
        "birch" => TwigSpecies.Birch(Seed.From(seed)),
        "conifer" => TwigSpecies.Conifer(Seed.From(seed)),
        _ => TwigSpecies.Broadleaf(Seed.From(seed)),
    };
}
