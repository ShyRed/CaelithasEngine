using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Fsr.Tests;

// Headless: FsrUpscaler loads caelithas_fsr, shipped beside the tests as beside a game, without touching a device.
// .github/workflows/fsr.yml runs these on each fresh build, so the DLL and the shared object both load and resolve.
public sealed class FsrUpscalerTests
{
    // The shipped library loads, has the interface this package expects and holds FSR 3.1.4. A device without
    // separateDepthStencilLayouts, which FSR's depth barriers need, is refused with an InvalidOperationException that says
    // why, which the renderer turns into its one warning and TAA's upscale.
    [Fact]
    public void The_shipped_library_loads_as_FSR_3_1_4_and_a_device_without_separate_depth_stencil_layouts_is_refused()
    {
        using var fsr = new FsrUpscaler(new UpscalerDevice(0, 0, 0, 0, DeviceFeatures.SeparateDepthStencilLayouts));
        Assert.Equal(30104, fsr.Version);
        Assert.Equal(-1f, fsr.MipBiasOffset);

        var refused = Assert.Throws<InvalidOperationException>(() => new FsrUpscaler(new UpscalerDevice(0, 0, 0, 0, DeviceFeatures.None)));
        Assert.Contains("separateDepthStencilLayouts", refused.Message, StringComparison.Ordinal);
    }

    // FSR's sharpness for the seam's RCAS strength sharpens as much as TAA's sharpening: RCAS's lobe scaled by
    // 2^-(2 - 2f) equals the strength. Under FSR's least, a quarter, sharpening is off.
    [Theory]
    [InlineData(0.25f, 0f)]
    [InlineData(0.5f, 0.5f)]
    [InlineData(1f, 1f)]
    [InlineData(0.1f, -1f)]
    [InlineData(0f, -1f)]
    public void FSR_sharpens_as_strongly_as_TAA_would(float strength, float sharpness) =>
        Assert.Equal(sharpness, FsrUpscaler.SharpnessOf(strength), 1e-6f);
}
