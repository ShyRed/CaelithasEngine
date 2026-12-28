using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;

namespace CaelithasEngine.Procedural.Tests.Grass;

/// <summary>The flower head atlas: heads composed from Leaf Generator petals, and fallen leaves, one per cell.</summary>
public sealed class FlowerHeadTests
{
    // Across Seeds, every head lies within its kind's diameter and fills it to within two texels; around a ring near
    // its rim, inside any notch, its petals show as that many separate runs of coverage, and notched, twice as many at the
    // tips; overlapping petals close the ring halfway out, and a buttercup's few part again at the rim; every
    // fallen leaf covers a share of its cell and stays inside it; and every head has a smaller half-open head and a bud, the
    // bud green.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Generate_AnySeed_ComposesHeadsAndLeaves(int seed)
    {
        // 64 px cells keep a Seed under a second; the shapes hold at any cell size.
        var recipe = new FlowerHeadRecipe { Seed = Seed.From((ulong)seed), CellSize = 64 };
        var atlas = new FlowerHeadGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

        var closed = recipe.Heads.Length + recipe.Litter.Length;
        Assert.Equal(closed + (2 * recipe.Heads.Length), atlas.Cells.Count);
        for (var c = 0; c < recipe.Heads.Length; c++)
        {
            var head = recipe.Heads[c];
            var cell = atlas.Cells[c];
            var radius = head.Diameter / 2 / cell.MetresPerTexel;
            var size = atlas.CellSize;
            var centre = (size - 1) / 2.0;

            // The farthest covered texel from the cell's centre: the head's radius, to within two texels.
            var farthest = 0.0;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    if (Coverage(atlas, cell, x, y) > 0.5)
                    {
                        farthest = Math.Max(farthest, Math.Sqrt(((x - centre) * (x - centre)) + ((y - centre) * (y - centre))));
                    }
                }
            }

            Assert.True(Math.Abs(farthest - radius) <= 2, $"Head {c} reaches {farthest:0.0} texels from its centre; its diameter asks {radius:0.0}.");

            if (head.Overlap)
            {
                var ring = Runs(atlas, cell, centre, radius * 0.5);
                Assert.True(ring == 1, $"Head {c}'s overlapping petals leave {ring} runs halfway out, not a closed ring.");
                if (head.Petals < 10)
                {
                    var rim = Runs(atlas, cell, centre, radius * 0.9, least: 12);
                    Assert.True(rim == head.Petals, $"Head {c} shows {rim} petals at its rim, not {head.Petals}: it reads as a disc.");
                }
            }
            else
            {
                // Near the rim, where strap petals taper apart, or inside a notch where the petals have one.
                var runs = Runs(atlas, cell, centre, radius * (0.25 + (0.6 * (1 - head.Notch))));
                Assert.True(runs == head.Petals, $"Head {c} shows {runs} petals below its rim, not {head.Petals}.");
            }

            if (head.Notch > 0)
            {
                var tips = Runs(atlas, cell, centre, radius * (1 - (head.Notch / 2)));
                Assert.True(tips == 2 * head.Petals, $"Head {c} shows {tips} tips at its rim, not two per notched petal ({2 * head.Petals}).");
            }
        }

        for (var c = 0; c < recipe.Heads.Length; c++)
        {
            var (open, half, bud) = (atlas.Cells[c], atlas.Cells[closed + (2 * c)], atlas.Cells[closed + (2 * c) + 1]);
            Assert.Equal((FlowerHeadState.Open, FlowerHeadState.HalfOpen, FlowerHeadState.Bud), (open.State, half.State, bud.State));
            Assert.True(open.MetresPerTexel > half.MetresPerTexel && half.MetresPerTexel > bud.MetresPerTexel, $"Head {c}'s states do not shrink as they close.");
            var middle = atlas.CellSize / 2;
            Assert.True(Coverage(atlas, half, middle, middle) > 0.5 && Coverage(atlas, bud, middle, middle) > 0.5, $"Head {c} lacks a drawn half-open head or bud.");
            var side = Texel(bud, middle + (atlas.CellSize / 4), middle);
            Assert.True(atlas.Albedo[side + 1] > atlas.Albedo[side], $"Head {c}'s bud is not green.");
        }

        for (var c = recipe.Heads.Length; c < closed; c++)
        {
            var cell = atlas.Cells[c];
            var covered = 0;
            var edge = 0;
            for (var y = 0; y < atlas.CellSize; y++)
            {
                for (var x = 0; x < atlas.CellSize; x++)
                {
                    if (Coverage(atlas, cell, x, y) > 0.5)
                    {
                        covered++;
                        edge += x == 0 || y == 0 || x == atlas.CellSize - 1 || y == atlas.CellSize - 1 ? 1 : 0;
                    }
                }
            }

            Assert.True(covered > atlas.CellSize * atlas.CellSize / 10, $"Fallen leaf {c} covers only {covered} texels.");
            Assert.Equal(0, edge);
        }

        int Texel(FlowerHeadCell cell, int x, int y) =>
            ((((cell.Row * atlas.CellSize) + y) * atlas.Columns * atlas.CellSize) + (cell.Column * atlas.CellSize) + x) * 4;
    }

    // The coverage of texel (x, y) of a cell, 0 to 1.
    private static float Coverage(FlowerHeadAtlas atlas, FlowerHeadCell cell, int x, int y) =>
        atlas.Albedo[((((cell.Row * atlas.CellSize) + y) * atlas.Columns * atlas.CellSize) + (cell.Column * atlas.CellSize) + x) * 4 + 3];

    // How many separate runs of coverage a ring of this radius crosses, sampled at 720 points; runs shorter than `least`
    // samples are texels of a rim that grazes the ring, not petals: a broad petal takes up to 144.
    private static int Runs(FlowerHeadAtlas atlas, FlowerHeadCell cell, double centre, double radius, int least = 3)
    {
        const int Steps = 720;
        var inside = new bool[Steps];
        for (var s = 0; s < Steps; s++)
        {
            var angle = s * 2 * Math.PI / Steps;
            var x = (int)Math.Round(centre + (radius * Math.Cos(angle)));
            var y = (int)Math.Round(centre + (radius * Math.Sin(angle)));
            inside[s] = Coverage(atlas, cell, x, y) > 0.5;
        }

        if (inside.All(i => i))
        {
            return 1;
        }

        // Runs of at least three samples: a single texel's speck at a 64 px cell's rim is not a petal.
        var runs = 0;
        for (var s = 0; s < Steps; s++)
        {
            if (inside[s] && !inside[(s + Steps - 1) % Steps])
            {
                var length = 0;
                while (length < Steps && inside[(s + length) % Steps])
                {
                    length++;
                }

                runs += length >= least ? 1 : 0;
            }
        }

        return runs;
    }
}
