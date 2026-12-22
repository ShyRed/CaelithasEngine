using CaelithasEngine.Rendering.Timings;

namespace CaelithasKingdoms.Game;

/// <summary>
/// One group of passes a measuring run checks against its share of the GPU Frame on the RTX 5090 at 1920 × 1080 output:
/// a regression alarm on the local GPU, not the budget itself (docs/plans/nature-results-baseline.md).
/// </summary>
/// <remarks>
/// They are the phase's targets, not today's costs: at N4a's baseline the GPU Frame, shadows, foliage and early draw
/// are over at High, so until the phase's levers land a flag is read against the last recorded run's numbers. The
/// local 5090 is capped at 60 fps by its driver, so it idles most of a Frame and its runs spread by about 20%.
/// </remarks>
/// <param name="Name">The group's name in the output.</param>
/// <param name="Tail">Whether it is checked at p95, for work that changes along the walk; otherwise at p50, for
/// full-screen work that is the same every Frame, whose p95 shows only clocks and contention.</param>
/// <param name="HighMs">Its share at High, in ms.</param>
/// <param name="Passes">The graph passes it sums, by name; empty with no <paramref name="Parts"/> for the whole GPU Frame.</param>
/// <param name="Parts">The first View's parts it sums.</param>
internal sealed record Tripwire(string Name, bool Tail, double HighMs, string[] Passes, ViewPart[] Parts)
{
    // The GPU Frame's tripwire per Graphics Quality, ms p95: the budget's World share on a 3060-class GPU over 5.0
    // (docs/research/visual-foundation-budget.md), until the maintainer fixes them. Lavapipe has none.
    public static double FrameMs(GraphicsQuality quality) => quality switch
    {
        GraphicsQuality.Low => 1.0,
        GraphicsQuality.Medium => 1.7,
        GraphicsQuality.High => 2.3,
        GraphicsQuality.Ultra => 3.5,
        _ => 0,
    };

    // The groups and their shares of High's 2.3 ms. Grass blades (N6b) are their own row. Grass's, contact shadows' and
    // clouds' shares are the RTX 5090's, provisional until that GPU measures them (#221).
    public static readonly Tripwire[] All =
    [
        new("GPU Frame", true, 2.3, [], []),
        new("early draw", true, 0.20, ["cull"], [ViewPart.EarlyDraw, ViewPart.Pyramid, ViewPart.LateCull, ViewPart.LateDraw]),
        new("foliage", true, 0.70, [], [ViewPart.FoliagePyramid, ViewPart.FoliageCull, ViewPart.FoliageDraw, ViewPart.FoliageShading]),
        new("grass", true, 0.30, ["grass interaction"], [ViewPart.GrassBlades, ViewPart.GrassDraw, ViewPart.GrassShading]),
        new("solid shading", true, 0.20, [], [ViewPart.SolidShading, ViewPart.Finish]),
        new("shadows", true, 0.45, ["shadows"], []),
        new("GTAO", false, 0.03, [], [ViewPart.Occlusion]),
        new("contact shadows", false, 0.05, [], [ViewPart.ContactShadows]),
        new("TAA", false, 0.20, ["upscaler inputs", "post clear", "taa", "taa sharpen", "scene copy"], []),
        new("sky", false, 0.12, ["atmosphere", "sky", "sky objects"], []),
        new("clouds", false, 0.15, ["clouds"], []),
        new("post", false, 0.10, ["exposure", "glare", "bloom", "local exposure", "output"], []),
    ];

    // This group's tripwire at a Graphics Quality: High's share scaled by the Quality's Frame, 0 where it has none.
    public double MsAt(GraphicsQuality quality) => HighMs * FrameMs(quality) / FrameMs(GraphicsQuality.High);

    // Whether a run's numbers can be held to the tripwires: the GPU and the output they were set on.
    public static bool Apply(string gpu, int width, int height) =>
        gpu.Contains("RTX 5090", StringComparison.OrdinalIgnoreCase) && width == 1920 && height == 1080;
}
