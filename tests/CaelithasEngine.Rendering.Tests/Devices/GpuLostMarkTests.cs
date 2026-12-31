using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

// Serial: the environment is the whole process's. PresentTests has the renderer's half, a loss that leaves the mark.
[Collection(SerialTests.Name)]
public sealed class GpuLostMarkTests
{
    // Each Build() here fails before it opens a window or looks for a GPU, as the app lacks the splash.
    [Fact]
    public void Build_WhileALostGpusMarkIsThere_FailsNamingIt()
    {
        using var folder = new TemporaryFolder();
        var mark = folder.Combine("runs", "gpu-lost.txt");
        var before = Environment.GetEnvironmentVariable(GpuLostMark.Variable);
        try
        {
            Environment.SetEnvironmentVariable(GpuLostMark.Variable, mark);
            Assert.DoesNotContain(mark, Problems(), StringComparison.Ordinal);

            GpuLostMark.Leave("The GPU device Test GPU was lost, seen by vkQueueSubmit2.");

            Assert.Contains("seen by vkQueueSubmit2", File.ReadAllText(mark), StringComparison.Ordinal);
            Assert.Contains(mark, Problems(), StringComparison.Ordinal);

            // A player's game has no such variable: the file means nothing to it.
            Environment.SetEnvironmentVariable(GpuLostMark.Variable, null);
            Assert.DoesNotContain(mark, Problems(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(GpuLostMark.Variable, before);
        }

        static string Problems()
        {
            using var platform = new FakePlatform();
            return Assert.Throws<InvalidOperationException>(
                () => EngineApp.CreateBuilder([]).UseClient().UsePlatform(platform).UseAssets().UseRendering().Build()).Message;
        }
    }
}
