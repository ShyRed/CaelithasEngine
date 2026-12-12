using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Swapchains;

/// <summary>Whether a window shows HDR, and which kind: the player's setting.</summary>
/// <remarks>A mode the window's surface does not offer falls to the next one down its ranking, never to an error.</remarks>
public enum HdrMode
{
    /// <summary>HDR when the surface offers it: scRGB first on Windows, HDR10 first on Linux. The default.</summary>
    Auto,

    /// <summary>Always SDR.</summary>
    Sdr,

    /// <summary>HDR10: Rec. 2020 primaries with the PQ curve, in 10-bit.</summary>
    Hdr10,

    /// <summary>scRGB: linear FP16 where 1.0 is 80 nits.</summary>
    ScRgb,
}

/// <summary>What the final pass writes into the swapchain image.</summary>
public enum OutputEncoding
{
    /// <summary>SDR: the final pass applies the sRGB curve into a UNORM image.</summary>
    Srgb,

    /// <summary>SDR into an <c>_SRGB</c> format, which applies the curve itself: the final pass writes linear values.</summary>
    SrgbByFormat,

    /// <summary>HDR10: the final pass writes absolute nits through the PQ curve, in Rec. 2020.</summary>
    Pq,

    /// <summary>scRGB: the final pass writes linear nits / 80, in Rec. 709 primaries.</summary>
    ScRgb,
}

/// <summary>Which HDR kind ranks first: scRGB on Windows, HDR10 on Linux.</summary>
public enum HdrPreference
{
    /// <summary>scRGB, then HDR10: Microsoft's advice for windowed apps.</summary>
    ScRgbFirst,

    /// <summary>HDR10, then scRGB: every colour-managed Wayland compositor offers PQ.</summary>
    Hdr10First,
}

/// <summary>The format and colour space a swapchain uses, and how the final pass must encode into it.</summary>
/// <param name="Format">The swapchain images' format.</param>
/// <param name="ColorSpace">The colour space the presentation engine reads them in.</param>
/// <param name="Encoding">What the final pass writes.</param>
public readonly record struct SurfaceFormatChoice(VkFormat Format, VkColorSpaceKHR ColorSpace, OutputEncoding Encoding)
{
    /// <summary>Whether the window shows HDR.</summary>
    public bool IsHdr => Encoding is OutputEncoding.Pq or OutputEncoding.ScRgb;
}

/// <summary>Chooses a swapchain's format and colour space from those its surface offers, per <c>docs/design/hdr-output.md</c>.</summary>
/// <remarks>
/// A pure function. HDR is chosen only from colour spaces the surface lists, never from the OS or desktop name. SDR
/// prefers 8-bit UNORM, then 10-bit UNORM, and takes an <c>_SRGB</c> format last. It never fails: a surface with no format
/// it knows gets its first format, encoded as sRGB.
/// </remarks>
public static class SurfaceFormats
{
    /// <summary>The ranking for this operating system: scRGB first on Windows, HDR10 first elsewhere.</summary>
    public static HdrPreference ThisSystem => OperatingSystem.IsWindows() ? HdrPreference.ScRgbFirst : HdrPreference.Hdr10First;

    /// <summary>The best of <paramref name="offered"/> for <paramref name="mode"/>.</summary>
    /// <param name="offered">What <c>vkGetPhysicalDeviceSurfaceFormatsKHR</c> listed; at least one.</param>
    /// <param name="mode">The player's setting.</param>
    /// <param name="preference">Which HDR kind ranks first; <see cref="ThisSystem"/> in a game.</param>
    /// <exception cref="ArgumentException"><paramref name="offered"/> is empty.</exception>
    public static SurfaceFormatChoice Choose(ReadOnlySpan<VkSurfaceFormatKHR> offered, HdrMode mode, HdrPreference preference)
    {
        if (offered.IsEmpty)
        {
            throw new ArgumentException("A surface lists at least one format; this list is empty.", nameof(offered));
        }

        // Ranks: 0 and 1 are the two HDR kinds in preference order, 2 to 4 are SDR. A forced mode starts at its own rank.
        var hdr10 = preference == HdrPreference.Hdr10First ? 0 : 1;
        var scRgb = 1 - hdr10;
        var lowest = mode switch
        {
            HdrMode.Sdr => 2,
            HdrMode.Hdr10 => hdr10,
            HdrMode.ScRgb => scRgb,
            _ => 0,
        };

        var best = -1;
        var bestScore = int.MaxValue;
        for (var i = 0; i < offered.Length; i++)
        {
            var (rank, tie) = Rank(offered[i], hdr10, scRgb);
            var score = (rank * 4) + tie;
            if (rank >= lowest && score < bestScore)
            {
                best = i;
                bestScore = score;
            }
        }

        if (best >= 0)
        {
            var format = offered[best];
            return new SurfaceFormatChoice(format.Format, format.ColorSpace, Encoding(bestScore / 4, hdr10, scRgb));
        }

        // VK_FORMAT_UNDEFINED once meant "anything"; otherwise take what the surface offers first.
        return offered[0].Format == VkFormat.Undefined
            ? new SurfaceFormatChoice(VkFormat.B8G8R8A8UNorm, VkColorSpaceKHR.SRGBNonlinearKHR, OutputEncoding.Srgb)
            : new SurfaceFormatChoice(offered[0].Format, offered[0].ColorSpace, OutputEncoding.Srgb);
    }

    // The format's rank (-1 when we never choose it) and a tie-break within the rank.
    private static (int Rank, int Tie) Rank(in VkSurfaceFormatKHR f, int hdr10, int scRgb) => (f.Format, f.ColorSpace) switch
    {
        (VkFormat.R16G16B16A16SFloat, VkColorSpaceKHR.ExtendedSRGBLinearEXT) => (scRgb, 0),
        (VkFormat.A2B10G10R10UNormPack32, VkColorSpaceKHR.Hdr10St2084EXT) => (hdr10, 0),
        (VkFormat.A2R10G10B10UNormPack32, VkColorSpaceKHR.Hdr10St2084EXT) => (hdr10, 1),
        (VkFormat.B8G8R8A8UNorm, VkColorSpaceKHR.SRGBNonlinearKHR) => (2, 0),
        (VkFormat.R8G8B8A8UNorm, VkColorSpaceKHR.SRGBNonlinearKHR) => (2, 1),
        (VkFormat.A8B8G8R8UNormPack32, VkColorSpaceKHR.SRGBNonlinearKHR) => (2, 2),
        (VkFormat.A2B10G10R10UNormPack32, VkColorSpaceKHR.SRGBNonlinearKHR) => (3, 0),
        (VkFormat.A2R10G10B10UNormPack32, VkColorSpaceKHR.SRGBNonlinearKHR) => (3, 1),
        (VkFormat.B8G8R8A8SRGB, VkColorSpaceKHR.SRGBNonlinearKHR) => (4, 0),
        (VkFormat.R8G8B8A8SRGB, VkColorSpaceKHR.SRGBNonlinearKHR) => (4, 1),
        (VkFormat.A8B8G8R8SRGBPack32, VkColorSpaceKHR.SRGBNonlinearKHR) => (4, 2),
        _ => (-1, 0),
    };

    private static OutputEncoding Encoding(int rank, int hdr10, int scRgb) =>
        rank == hdr10 ? OutputEncoding.Pq
        : rank == scRgb ? OutputEncoding.ScRgb
        : rank == 4 ? OutputEncoding.SrgbByFormat
        : OutputEncoding.Srgb;
}
