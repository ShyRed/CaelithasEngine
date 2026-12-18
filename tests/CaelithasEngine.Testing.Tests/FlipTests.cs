namespace CaelithasEngine.Testing.Tests;

public sealed class FlipTests
{
    // Known pairs and their mean and largest error. Black against white is FLIP's closed form: no features differ, so
    // the error is the redistributed HyAB colour distance, 0.9674. The square, moved a pixel and made greener over a
    // gradient, was measured by a separate two-dimensional (non-separable) implementation of the paper's reference
    // pipeline in NumPy and SciPy at the default viewing condition, written for this test: it is not NVIDIA's flip tool,
    // so it checks the separable filters and the port against the paper, not against the reference's own numbers. Only
    // the identical pair is within the Drift Bound.
    [Theory]
    [InlineData("identical", 0.0, 0.0, true)]
    [InlineData("black and white", 0.967380, 0.967380, false)]
    [InlineData("square moved and greener", 0.057231, 0.471466, false)]
    public void Compare_KnownPair_GivesTheReferenceErrorAndDriftBoundVerdict(string pair, double mean, double max, bool withinDrift)
    {
        const int size = 24;
        var (reference, test) = pair switch
        {
            "identical" => (Square(size, 0, 40), Square(size, 0, 40)),
            "black and white" => (Uniform(size, 0), Uniform(size, 255)),
            "square moved and greener" => (Square(size, 0, 40), Square(size, 1, 60)),
            _ => throw new ArgumentException(pair, nameof(pair)),
        };

        var map = Flip.Compare(reference, test, size, size);

        Assert.InRange(map.Mean, mean - 2e-4, mean + 2e-4);
        Assert.InRange(map.Max, max - 2e-4, max + 2e-4);
        Assert.InRange(map.Percentile(1.0), max - 2e-4, max + 2e-4);
        Assert.Equal(withinDrift, FlipBound.Drift.Holds(map));
    }

    private static byte[] Uniform(int size, byte value)
    {
        var pixels = new byte[size * size * 4];
        pixels.AsSpan().Fill(value);
        return pixels;
    }

    // A gradient (red across, green down, blue 128) with an 8-pixel red square whose left edge is at 8 + shift.
    private static byte[] Square(int size, int shift, byte green)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var p = ((y * size) + x) * 4;
                var inside = x >= 8 + shift && x < 16 + shift && y is >= 8 and < 16;
                pixels[p] = inside ? (byte)200 : (byte)(x * 10 % 256);
                pixels[p + 1] = inside ? green : (byte)(y * 10 % 256);
                pixels[p + 2] = inside ? (byte)40 : (byte)128;
                pixels[p + 3] = 255;
            }
        }

        return pixels;
    }
}
