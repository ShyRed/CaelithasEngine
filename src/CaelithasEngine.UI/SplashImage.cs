using Brutal.StbApi;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.UI;

// The BRUTAL logo as straight-alpha RGBA8 pixels, scaled down for the splash. Runs on a worker: it reads the embedded
// Asset, decodes the PNG and halves it with a box filter until one more halving would make it narrower than the width
// it shows at, so the GPU's bilinear filter never minifies by more than 2.
internal sealed class SplashImage
{
    // Both variants come unaltered from ahwoo.com/brutal-branding; assets/provenance.json records where and which.
    public const string WhiteLogo = "engine/brutal/brutal-logo-white.png";
    public const string BlackLogo = "engine/brutal/brutal-logo-black.png";

    // The logos are 4096 x 896 pixels.
    public const int SourceWidth = 4096;
    public const float Aspect = SourceWidth / 896f;

    private SplashImage(byte[] pixels, int width, int height)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
    }

    public byte[] Pixels { get; }

    public int Width { get; }

    public int Height { get; }

    public static unsafe SplashImage Decode(string asset, int width)
    {
        if (!new EmbeddedAssetSource(typeof(SplashImage).Assembly).TryRead(AssetName.Parse(asset), out var png))
        {
            throw new InvalidOperationException($"The UI package lost its embedded Asset '{asset}'. Rebuild CaelithasEngine.UI.");
        }

        var image = Stb.LoadFromMemory(png, 4);
        try
        {
            if (image.IsNull())
            {
                throw new InvalidOperationException(Stb.TryGetFailureReason(out var reason) ? $"'{asset}' is no image stb can read: {reason}" : $"'{asset}' is no image stb can read.");
            }

            var pixels = new ReadOnlySpan<byte>(image.Data, image.Width * image.Height * 4);
            var (w, h) = (image.Width, image.Height);
            byte[]? scaled = null;
            while (w / 2 >= width && h >= 2)
            {
                scaled = Halve(scaled is null ? pixels : scaled, w, h);
                (w, h) = (w / 2, h / 2);
            }

            return new SplashImage(scaled ?? pixels.ToArray(), w, h);
        }
        finally
        {
            image.Dispose();
        }
    }

    // Averages each 2 x 2 block weighted by alpha, so transparent pixels lend no colour to the edges.
    private static byte[] Halve(ReadOnlySpan<byte> source, int width, int height)
    {
        var (w, h) = (width / 2, height / 2);
        var result = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var a = (2 * y * width) + (2 * x);
                var b = a + 1;
                var c = a + width;
                var d = c + 1;
                var alpha = source[(a * 4) + 3] + source[(b * 4) + 3] + source[(c * 4) + 3] + source[(d * 4) + 3];
                var o = ((y * w) + x) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var sum = (source[(a * 4) + channel] * source[(a * 4) + 3]) + (source[(b * 4) + channel] * source[(b * 4) + 3])
                        + (source[(c * 4) + channel] * source[(c * 4) + 3]) + (source[(d * 4) + channel] * source[(d * 4) + 3]);
                    result[o + channel] = alpha == 0 ? (byte)0 : (byte)((sum + (alpha / 2)) / alpha);
                }

                result[o + 3] = (byte)((alpha + 2) / 4);
            }
        }

        return result;
    }
}
