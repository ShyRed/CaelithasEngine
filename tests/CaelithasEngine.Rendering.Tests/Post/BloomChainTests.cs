using Brutal.Numerics;
using CaelithasEngine.Rendering.Post;

namespace CaelithasEngine.Rendering.Tests.Post;

// The CPU twin of the bloom pass (engine/shaders/bloom.slang and the final pass's mix): energy kept, flat stays flat.
public sealed class BloomChainTests
{
    // An impulse in the middle of a 512 x 512 image: every level of the chain keeps its energy, so the bloom it spreads
    // sums to the impulse's 1, however many levels add up. Karis averaging is off: it is meant to lose a lone hot pixel.
    // A flat image, odd-sized so the edges clamp and the mips round up, stays flat with Karis on and a soft threshold off.
    // So does a sky at the Scene Target's 32,768 cap stored in FP16 as the pass stores it: an undivided sum of levels
    // would overflow 65,504 to infinity, and the final pass would then turn it into NaN.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    public void Bloom_AnyLevelCount_KeepsAnImpulsesEnergyAndAFlatImageFlat(int levels)
    {
        const int Size = 512;
        var impulse = new float3[Size * Size];
        impulse[((Size / 2) * Size) + (Size / 2)] = new float3(1f, 1f, 1f);

        var spread = BloomChain.Bloom(impulse, new int2(Size, Size), levels, BloomChain.Prefilter.None, karis: false);

        var sum = 0.0;
        foreach (var pixel in spread)
        {
            sum += pixel.Y;
        }

        Assert.Equal(1.0, sum, 1e-4);

        var flat = new float3[37 * 23];
        Array.Fill(flat, new float3(0.5f, 2f, 7f));
        var bloom = BloomChain.Bloom(flat, new int2(37, 23), levels, BloomChain.Prefilter.None, karis: true);
        Assert.All(bloom, pixel =>
        {
            Assert.Equal(0.5f, pixel.X, 1e-5f);
            Assert.Equal(2f, pixel.Y, 1e-5f);
            Assert.Equal(7f, pixel.Z, 2e-5f);
        });

        Array.Fill(flat, new float3(32768f, 32768f, 32768f));
        var sky = BloomChain.Bloom(flat, new int2(37, 23), levels, BloomChain.Prefilter.None, karis: true, halfStorage: true);
        Assert.All(sky, pixel => Assert.Equal(32768f, pixel.Y, 32768f / 256f));
    }
}
