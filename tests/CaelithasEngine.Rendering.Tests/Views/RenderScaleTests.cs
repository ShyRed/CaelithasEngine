using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Tests.Views;

// The Render Scale's arithmetic and the upscaler seam's dispatch (TemporalAa, UpscalerView), against what FSR 3.1's
// upscaler takes (docs/research/nature-render-scale.md).
public sealed class RenderScaleTests
{
    private static readonly int2 Output = new(1920, 1080);

    // A Render Scale, clamped to 50 to 100%, sizes the Views by rounding each axis. The jitter cycles at least FSR's
    // ceil(8 r^2) phases in whole periods of 8, each in [-0.5, 0.5) pixels of the inputs and never (0, 0). The texture
    // gradients shrink by the scale, a mip bias of log2(render / output). A View's dispatch hands an upscaler its areas,
    // its jitter, motion scaled to pixels of the inputs, the near plane and the vertical field of view.
    [Theory]
    [InlineData(1f, 1920, 1080, 8)]
    [InlineData(0.67f, 1286, 724, 24)]
    [InlineData(0.5f, 960, 540, 32)]
    [InlineData(0.25f, 960, 540, 32)]
    [InlineData(float.NaN, 1920, 1080, 8)]
    public void A_Render_Scale_sizes_the_Views_and_gives_an_upscaler_FSRs_jitter_mip_bias_and_inputs(float scale, int width, int height, int phases)
    {
        var render = TemporalAa.RenderSizeOf(Output, scale);
        Assert.Equal(new int2(width, height), render);
        Assert.Equal(phases, TemporalAa.PhasesAt(render, Output));
        Assert.Equal(width / 1920f, TemporalAa.GradientScale(render, Output), 1e-6f);
        Assert.Equal(width / 1920f / 2f, TemporalAa.GradientScale(render, Output, -1f), 1e-6f);
        for (var k = 0; k < phases; k++)
        {
            var jitter = TemporalAa.JitterOf(k);
            Assert.InRange(jitter.X, -0.5f, 0.4999f);
            Assert.InRange(jitter.Y, -0.5f, 0.4999f);
            Assert.False(jitter.X == 0 && jitter.Y == 0, $"Phase {k}'s jitter is (0, 0).");
        }

        // A camera with a vertical field of view of 60 degrees and a near plane of 0.1 m, at the View's aspect.
        var focal = 1f / MathF.Tan(MathF.PI / 6f);
        var view = new TemporalView(
            default, render, ViewArea.Full, TemporalAa.JitterOf(3), new float4(focal * render.Y / render.X, focal, 0.1f, 0), default, default, default, default, true);
        var dispatch = UpscalerView.Of(view, 0, Output, 2f, 16.7f, 0.5f);
        Assert.Equal((default(int2), render, default(int2), Output), (dispatch.RenderOffset, dispatch.RenderSize, dispatch.OutputOffset, dispatch.OutputSize));
        Assert.Equal(TemporalAa.JitterOf(3), dispatch.Jitter);
        Assert.Equal(new float2(width, height), dispatch.MotionScale);
        Assert.Equal((0.1f, true, 2f), (dispatch.Near, dispatch.Reset, dispatch.PreExposure));
        Assert.Equal(MathF.PI / 3f, dispatch.VerticalFov, 1e-5f);
    }
}
