using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Views;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Headless: which upscaler RenderingSettings.Upscaler picks (UpscalerPlugins, behind Renderer.AddUpscaler).
public sealed class UpscalerPluginsTests : IDisposable
{
    private readonly RecordingLoggerProvider _log = new();

    public void Dispose() => _log.Dispose();

    private string[] Warnings => [.. _log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)];

    // A plug-in whose creation fails as FSR's does without its native library (an InvalidOperationException) leaves TAA's
    // own upscale picked, with one warning naming it and the reason however often it is asked for again; so does a name
    // nobody has added yet, until a plug-in is added under it, which is then made: the order Features start in does not
    // matter. A plug-in that creates is made once and kept; picking another replaces it, handing the first back to
    // dispose. A second plug-in under a taken name is refused.
    [Fact]
    public void A_plug_in_that_cannot_load_falls_back_to_TAA_with_one_warning_and_one_that_loads_is_made_once()
    {
        var plugins = new UpscalerPlugins(_log.CreateLogger("test"));
        var device = new UpscalerDevice(1, 2, 3, 4, DeviceFeatures.None);
        var made = 0;
        plugins.Add("missing", _ => throw new InvalidOperationException("FSR 3.1 cannot load: its native library caelithas_fsr is missing."));
        plugins.Add("fake", seen =>
        {
            Assert.Equal(device, seen);
            made++;
            return new FakeUpscaler();
        });
        plugins.Add("other", _ => new FakeUpscaler());

        Assert.Null(plugins.Choose("", () => device, out _));
        Assert.Null(plugins.Choose("missing", () => device, out _));
        Assert.Null(plugins.Choose("missing", () => device, out _));
        Assert.Null(plugins.Choose("nobody", () => device, out _));
        Assert.Null(plugins.Choose("nobody", () => device, out _));
        Assert.Collection(
            Warnings,
            w => Assert.Equal("Upscaler 'missing' is unavailable, so TAA upscales instead: FSR 3.1 cannot load: its native library caelithas_fsr is missing.", w),
            w => Assert.StartsWith("Upscaler 'nobody' is unavailable, so TAA upscales instead: no upscaler is added under that name.", w, StringComparison.Ordinal));

        var fake = plugins.Choose("fake", () => device, out var replaced);
        Assert.IsType<FakeUpscaler>(fake);
        Assert.Null(replaced);
        Assert.Same(fake, plugins.Choose("fake", () => device, out _));
        Assert.Equal(1, made);
        var other = plugins.Choose("other", () => device, out replaced);
        Assert.Same(fake, replaced);
        Assert.NotSame(fake, other);

        Assert.Throws<ArgumentException>(() => plugins.Add("fake", _ => new FakeUpscaler()));
        plugins.Add("nobody", _ => new FakeUpscaler());
        Assert.IsType<FakeUpscaler>(plugins.Choose("nobody", () => device, out replaced));
        Assert.Same(other, replaced);
        Assert.Equal(2, Warnings.Length);
    }

    private sealed class FakeUpscaler : IUpscaler
    {
        public float MipBiasOffset => -1f;

        public void Bind(GraphImages images, in UpscalerTargets targets)
        {
        }

        public void Release()
        {
        }

        public void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views)
        {
        }

        public void Dispose()
        {
        }
    }
}
