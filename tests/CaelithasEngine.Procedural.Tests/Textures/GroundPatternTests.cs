using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Tests.Textures;

public sealed class GroundPatternTests
{
    // As much of the ground lies under a share of growth as the share says, so a terrain covers what it is asked to; and the tile goes on over its edges, in each
    // of its channels as smoothly as within it. The same Recipe gives the same blocks.
    [Fact]
    public void Growth_covers_the_share_asked_for_and_the_tile_goes_on_over_its_edges()
    {
        const int Size = 256;
        var recipe = new GroundPatternRecipe(Seed.From(7), Size, Metres: 48);
        GoldenTest.CheckPure(new GroundPatternGenerator(), recipe, (patterns, golden) =>
        {
            foreach (var level in patterns.Texture.Levels)
            {
                golden.Add<byte>(level);
            }
        });

        var texture = new GroundPatternGenerator().Generate(recipe, new GenContext(new GenScratch(0))).Texture;
        var texels = BlockEncoder.Decode(texture.Format, Size, Size, texture.Levels[0]);
        foreach (var share in (double[])[0.1, 0.3, 0.5, 0.9])
        {
            var covered = Enumerable.Range(0, Size * Size).Count(t => texels[t * 4] < share * 255) / (double)(Size * Size);
            Assert.InRange(covered, share - 0.02, share + 0.02);
        }

        for (var channel = 0; channel < 4; channel++)
        {
            var (seam, within) = (0.0, 0.0);
            for (var k = 0; k < Size; k++)
            {
                seam += Step(k, Size - 1, k, 0) + Step(Size - 1, k, 0, k);
                within += Step(k, (Size / 2) - 1, k, Size / 2) + Step((Size / 2) - 1, k, Size / 2, k);
            }

            Assert.True(seam < (1.6 * within) + (2 * Size), $"Channel {channel} jumps by {seam / (2 * Size):F1} over the edges and {within / (2 * Size):F1} within.");

            double Step(int x, int y, int toX, int toY) => Math.Abs(texels[(((y * Size) + x) * 4) + channel] - texels[(((toY * Size) + toX) * 4) + channel]);
        }
    }
}
