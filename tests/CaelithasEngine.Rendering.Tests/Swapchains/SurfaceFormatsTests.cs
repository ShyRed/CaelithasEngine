using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Tests.Swapchains;

public sealed class SurfaceFormatsTests
{
    // Surface format lists as drivers report them (docs/research/hdr-output.md): short names keep the rows readable.
    private const string WindowsSdr = "BGRA8|BGRA8_SRGB|RGBA8|RGBA8_SRGB|A2B10";
    private const string WindowsHdr = "BGRA8|BGRA8_SRGB|FP16_SCRGB|A2B10_PQ|A2B10";
    private const string KWin = "BGRA8|A2B10|A2B10_PQ|FP16_SCRGB|FP16_PQ";
    private const string Mutter = "BGRA8|A2B10|A2B10_PQ|FP16_PQ";
    private const string Xvfb = "BGRA8_SRGB|BGRA8|RGBA8_SRGB|RGBA8";

    [Theory]
    [InlineData(WindowsHdr, HdrMode.Auto, HdrPreference.ScRgbFirst, "FP16_SCRGB", OutputEncoding.ScRgb)]
    [InlineData(WindowsHdr, HdrMode.Hdr10, HdrPreference.ScRgbFirst, "A2B10_PQ", OutputEncoding.Pq)]
    [InlineData(WindowsHdr, HdrMode.Sdr, HdrPreference.ScRgbFirst, "BGRA8", OutputEncoding.Srgb)]
    [InlineData(WindowsSdr, HdrMode.Auto, HdrPreference.ScRgbFirst, "BGRA8", OutputEncoding.Srgb)]
    [InlineData(KWin, HdrMode.Auto, HdrPreference.Hdr10First, "A2B10_PQ", OutputEncoding.Pq)]
    [InlineData(KWin, HdrMode.ScRgb, HdrPreference.Hdr10First, "FP16_SCRGB", OutputEncoding.ScRgb)]
    [InlineData(Mutter, HdrMode.ScRgb, HdrPreference.Hdr10First, "BGRA8", OutputEncoding.Srgb)]
    [InlineData(Mutter, HdrMode.ScRgb, HdrPreference.ScRgbFirst, "A2B10_PQ", OutputEncoding.Pq)]
    [InlineData(Xvfb, HdrMode.Hdr10, HdrPreference.Hdr10First, "BGRA8", OutputEncoding.Srgb)]
    [InlineData("RGBA8_SRGB|A2B10|RGBA8", HdrMode.Auto, HdrPreference.ScRgbFirst, "RGBA8", OutputEncoding.Srgb)]
    [InlineData("A2B10|BGRA8_SRGB", HdrMode.Auto, HdrPreference.ScRgbFirst, "A2B10", OutputEncoding.Srgb)]
    [InlineData("RGBA8_SRGB|BGRA8_SRGB", HdrMode.Auto, HdrPreference.ScRgbFirst, "BGRA8_SRGB", OutputEncoding.SrgbByFormat)]
    [InlineData("UNDEFINED", HdrMode.Auto, HdrPreference.ScRgbFirst, "BGRA8", OutputEncoding.Srgb)]
    [InlineData("RGB565", HdrMode.Hdr10, HdrPreference.ScRgbFirst, "RGB565", OutputEncoding.Srgb)]
    public void The_best_offered_format_for_the_mode_is_chosen_and_never_fails(
        string offered, HdrMode mode, HdrPreference preference, string expected, OutputEncoding encoding)
    {
        var formats = Array.ConvertAll(offered.Split('|'), Format);

        var choice = SurfaceFormats.Choose(formats, mode, preference);

        Assert.Equal(Format(expected), new VkSurfaceFormatKHR { Format = choice.Format, ColorSpace = choice.ColorSpace });
        Assert.Equal(encoding, choice.Encoding);
    }

    private static VkSurfaceFormatKHR Format(string name) => name switch
    {
        "BGRA8" => new() { Format = VkFormat.B8G8R8A8UNorm, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "BGRA8_SRGB" => new() { Format = VkFormat.B8G8R8A8SRGB, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "RGBA8" => new() { Format = VkFormat.R8G8B8A8UNorm, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "RGBA8_SRGB" => new() { Format = VkFormat.R8G8B8A8SRGB, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "A2B10" => new() { Format = VkFormat.A2B10G10R10UNormPack32, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "A2B10_PQ" => new() { Format = VkFormat.A2B10G10R10UNormPack32, ColorSpace = VkColorSpaceKHR.Hdr10St2084EXT },
        "FP16_SCRGB" => new() { Format = VkFormat.R16G16B16A16SFloat, ColorSpace = VkColorSpaceKHR.ExtendedSRGBLinearEXT },
        "FP16_PQ" => new() { Format = VkFormat.R16G16B16A16SFloat, ColorSpace = VkColorSpaceKHR.Hdr10St2084EXT },
        "RGB565" => new() { Format = VkFormat.R5G6B5UNormPack16, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        "UNDEFINED" => new() { Format = VkFormat.Undefined, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        _ => throw new ArgumentException(name),
    };
}
