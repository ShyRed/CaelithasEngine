using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.SdlApi;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Tests.Swapchains;

// Gpu: opens a real window on the real Vulkan device (lavapipe under Xvfb in the nightly job) and runs under the
// Khronos validation layer with synchronization validation, so a missing barrier or semaphore fails the test.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class PresentTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    // The real functions and what the fakes below did: Vulkan's functions carry no state. The queue is the main one.
    private static VkQueueWaitIdle s_waitIdle;
    private static VkQueueSubmit2 s_submit;
    private static VkWaitForFences s_wait;
    private static VkQueue s_queue;
    private static VkFence s_hungFence;
    private static int s_submitsUntilHung;
    private static int s_submitsAfter;
    private static long s_waitedNanoseconds;

    [Fact]
    public void Frames_render_the_graph_without_validation_errors_or_allocations_and_time_every_pass()
    {
        using var cache = new TemporaryFolder();
        using var host = Start(nameof(Frames_render_the_graph_without_validation_errors_or_allocations_and_time_every_pass), cache);
        var renderer = host.Game.Rendering;
        host.RunFrame(Step);

        Allocations.AssertNone(host.Client.RunFrame, runs: 50);

        Assert.True(renderer.Gpu.IsValidating, "The Khronos validation layer is not installed.");
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        Assert.Equal(61, renderer.FramesPresented);
        Assert.Equal(["scene clear", "scene copy", "output"], renderer.Plan.Passes.Select(p => p.Pass.Name));

        // Timestamps are read two Frames late through availability bits, so all but the last Frames are measured.
        var report = renderer.Timings.Report();
        Assert.True(renderer.Timings.IsSupported, "The graphics queue writes no timestamps.");
        Assert.InRange(report.Frames + report.DroppedFrames, 55, 61);
        Assert.Equal(["scene clear", "scene copy", "output"], report.Passes.Select(p => p.Pass));
        Assert.All(report.Passes, pass => Assert.True(pass.Min >= 0 && pass.Max >= pass.Min, $"{pass.Pass}: {pass.Min} to {pass.Max} ms"));
        Assert.Contains(renderer.Gpu.Info.Name, report.ToJson(), StringComparison.Ordinal);
        Assert.True(report.TimestampPeriodNanoseconds > 0);
    }

    [Fact]
    public void A_second_start_creates_its_pipeline_cache_from_what_the_first_stored()
    {
        const string title = nameof(A_second_start_creates_its_pipeline_cache_from_what_the_first_stored);
        using var cache = new TemporaryFolder();
        using (var first = Start(title, cache, ownCache: true))
        {
            first.RunFrame(Step);
            Assert.False(first.Game.Rendering.PipelineCacheLoaded);
            Report(first.Game.Rendering); // A cold start, whichever tests ran before.
        }

        // Issue #429: a layer that is unloaded between two renderers may come back at another address, where an overlay's
        // patch crashes the second one. So the first renderer's layers stay.
        using (var process = Process.GetCurrentProcess())
        {
            Assert.Contains(process.Modules.Cast<ProcessModule>(), module => module.ModuleName.Contains("VkLayer_khronos_validation", StringComparison.OrdinalIgnoreCase));
        }

        using var second = Start(title, cache, ownCache: true);
        second.RunFrame(Step);

        // Every GPU round-trips its cache. Lavapipe, the nightly's CPU device, cannot: Mesa 26.2.4 writes its 32-byte
        // header but reports 20 bytes written (nightly run 48955820196), and caches no pipelines anyway. So its
        // second start begins empty, as any driver data that fails the blob check does.
        var renderer = second.Game.Rendering;
        Assert.Equal(renderer.Gpu.Info.Kind != DeviceKind.Cpu, renderer.PipelineCacheLoaded);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    [Fact]
    public void The_swapchain_is_recreated_on_resize_on_an_HDR_mode_change_and_without_vsync()
    {
        const string title = nameof(The_swapchain_is_recreated_on_resize_on_an_HDR_mode_change_and_without_vsync);
        using var cache = new TemporaryFolder();
        var store = new InMemorySettingsStore();
        using var host = Start(title, cache, store);
        var renderer = host.Game.Rendering;
        var swapchain = renderer.MainSwapchain;
        host.RunFrame(Step);
        var generation = swapchain.Generation;

        Assert.True(Sdl.Video.SetWindowSize(FindWindow(title), 400, 300));
        Eventually.Until(
            () =>
            {
                host.RunFrame(Step);
                return swapchain.Extent == renderer.MainWindow.PixelSize && swapchain.Generation > generation;
            },
            "the swapchain follows the new window size");

        // Forcing a mode the display lacks falls back to the next one down instead of failing. The player's settings
        // apply at once, in one recreation, and are what the settings file saves. Without vsync it presents uncapped:
        // every surface the tests run on (Windows, X11 under Xvfb) offers immediate or mailbox.
        generation = swapchain.Generation;
        renderer.Settings = renderer.Settings with { Hdr = HdrMode.Hdr10, PaperWhiteNits = 240f, PeakNits = 600f, VSync = false };
        host.RunFrame(Step);
        Assert.Equal(generation + 1, swapchain.Generation);
        Assert.Equal(600f, renderer.Output.PeakNits);
        Assert.NotEqual(VkPresentModeKHR.FifoKHR, swapchain.PresentMode);
        host.Game.Settings.Save();
        Assert.Contains("\"Hdr\": \"Hdr10\"", store.Text, StringComparison.Ordinal);
        Assert.Contains("\"VSync\": false", store.Text, StringComparison.Ordinal);

        var presented = renderer.FramesPresented;
        host.RunFrame(Step);
        Assert.Equal(presented + 1, renderer.FramesPresented);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    // Issue #142: the Frame whose submit lost the device left its fence reset but never submitted, and dispose waited
    // for it without a bound, so the crashed run hung with its window on screen. A Frame that fails before its submit
    // for any other reason must not look like a lost device either. A GPU that hangs may never tell: then the wait runs out,
    // and with careful submits nothing more is sent after the pass that hangs, which the log names.
    [Theory]
    [InlineData("lost")]
    [InlineData("out of memory")]
    [InlineData("hangs")]
    [InlineData("hangs, careful")]
    public async Task A_failed_Frame_throws_and_disposing_returns(string gpu)
    {
        var title = $"{nameof(A_failed_Frame_throws_and_disposing_returns)}({gpu})";
        using var cache = new TemporaryFolder();
        var (lost, hangs, careful) = (gpu != "out of memory", gpu.StartsWith("hangs", StringComparison.Ordinal), gpu == "hangs, careful");
        var limit = TimeSpan.FromSeconds(2.5);

        // This loss is a fake, so it tells this test and does not end the process, and leaves its mark in this test's folder.
        var told = new List<string>();
        var mark = cache.Combine("marks", "gpu-lost.txt");
        Environment.SetEnvironmentVariable(GpuLostMark.Variable, mark);
        AppContext.SetData(GpuLoss.Hook, (Action<string>)told.Add);

        // The whole host lives on one thread, which SDL's windows need, and the test bounds it: before the fix the
        // dispose never returned.
        var run = Task.Factory.StartNew(
            () =>
            {
                var host = Start(title, cache, options: options => options with { WaitLimit = hangs ? limit : null, CarefulSubmits = careful });
                var renderer = host.Game.Rendering;
                Assert.Equal(hangs ? limit : GpuOptions.DefaultWaitLimit(renderer.Gpu.Info.Kind), renderer.Gpu.WaitLimit);
                host.RunFrame(Step);
                Assert.Equal(1, renderer.FramesPresented);

                // The GPU edge: from now on every submit loses the device, after the work already queued finished, and
                // submits nothing, so the Frame's fence is never signalled. Or every recording runs out of memory. Or one submit
                // never finishes, as far as anyone who waits for it is told: the next one, or a careful Frame's second.
                ref var table = ref renderer.Gpu.Device.PInvoke;
                (s_waitIdle, s_submit, s_wait, s_queue) = (table.vkQueueWaitIdle, table.vkQueueSubmit2, table.vkWaitForFences, renderer.Gpu.Queue.Handle);
                (s_hungFence, s_submitsUntilHung, s_submitsAfter, s_waitedNanoseconds) = (default, careful ? 2 : 1, 0, 0);
                unsafe
                {
                    if (hangs)
                    {
                        table.vkQueueSubmit2 = new VkQueueSubmit2(&SubmitUntilHung);
                        table.vkWaitForFences = new VkWaitForFences(&WaitForAllButHung);
                    }
                    else if (lost)
                    {
                        table.vkQueueSubmit2 = new VkQueueSubmit2(&LoseDevice);
                        table.vkGetDeviceFaultInfoEXT = new VkGetDeviceFaultInfoEXT(&TellFault);
                    }
                    else
                    {
                        table.vkEndCommandBuffer = new VkEndCommandBuffer(&RunOutOfMemory);
                    }
                }

                // Without careful submits the CPU is a Frame ahead before it waits for the one that hangs.
                var failed = Assert.Throws<InvalidOperationException>(() =>
                {
                    for (var i = 0; i < (hangs && !careful ? 3 : 1); i++)
                    {
                        host.RunFrame(Step);
                    }
                });
                Assert.Contains(hangs ? "was lost" : lost ? "ErrorDeviceLost" : "ErrorOutOfDeviceMemory", failed.Message, StringComparison.Ordinal);
                Assert.Equal(lost, renderer.Gpu.IsLost);
                if (hangs)
                {
                    Assert.Equal((limit.Ticks * 100, careful ? 0 : 1), (s_waitedNanoseconds, s_submitsAfter));
                }
                else if (lost)
                {
                    // Asked directly too: lavapipe lacks the extension, so there the run doesn't ask.
                    Assert.Equal(Fault, GpuFault.Read(renderer.Gpu.Device));
                }

                // A pipeline cache too large to store doesn't fail the exit either.
                unsafe
                {
                    table.vkGetPipelineCacheData = new VkGetPipelineCacheData(&TellThreeGibibytes);
                }

                host.Dispose();
                Assert.Equal(lost, renderer.Gpu.IsLost);

                // The Run Log says which GPU it was and which call saw the loss.
                var log = File.ReadAllText(Assert.Single(Directory.GetFiles(cache.Combine("logs"), "*.log")));
                Assert.Contains($"GPU: {renderer.Gpu.Info.Name}, ", log, StringComparison.Ordinal);
                Assert.Contains("Pipeline cache not stored: its 3221225472 bytes", log, StringComparison.Ordinal);
                Assert.Equal(lost && !hangs, log.Contains("GPU device lost: seen by vkQueueSubmit2", StringComparison.Ordinal));
                var hung = careful ? "vkWaitForFences for pass scene clear of Frame 1, which ran out after 2.5 s" : "vkWaitForFences, which ran out after 2.5 s";
                Assert.Equal(hangs, log.Contains("GPU device lost: seen by " + hung, StringComparison.Ordinal));
                Assert.Equal(careful, log.Contains("sending pass scene copy of Frame 0", StringComparison.Ordinal));
                Assert.Equal(careful, log.Contains("sending pass scene clear of Frame 1", StringComparison.Ordinal));
                Assert.DoesNotContain("sending pass scene copy of Frame 1", log, StringComparison.Ordinal);
                Assert.Equal((lost ? 1 : 0, lost), (told.Count, File.Exists(mark)));
                if (lost)
                {
                    var seen = "seen by " + (hangs ? hung : "vkQueueSubmit2");
                    Assert.Contains(seen, told[0], StringComparison.Ordinal);
                    Assert.Contains(seen, File.ReadLines(mark).First(), StringComparison.Ordinal);
                }

                // And, where the GPU has the extensions, how far it got and what its driver says.
                var features = renderer.Gpu.EnabledFeatures;
                Assert.Equal(
                    lost && !hangs && (features & DeviceFeatures.BufferMarkers) != 0,
                    log.Contains("GPU at the loss, by its own marks: Frame 0: finished. Frame 1: not begun", StringComparison.Ordinal));
                Assert.Equal(lost && !hangs && (features & DeviceFeatures.DeviceFault) != 0, log.Contains($"GPU fault, by its driver: {Fault}", StringComparison.Ordinal));
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        try
        {
            var first = await Task.WhenAny(run, Task.Delay(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken));
            Assert.True(first == run, "Disposing the app hung after the device was lost.");
            await run;
        }
        finally
        {
            GpuLoss.Process.Watch();
        }
    }

    // Sends the work and remembers the fence of the submit that hangs, and how many came after it.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe VkResult SubmitUntilHung(VkQueue queue, int count, VkSubmitInfo2* submits, VkFence fence)
    {
        if (!fence.IsNull())
        {
            s_submitsAfter += s_submitsUntilHung == 0 ? 1 : 0;
            if (s_submitsUntilHung > 0 && --s_submitsUntilHung == 0)
            {
                s_hungFence = fence;
            }
        }

        return s_submit.Invoke(queue, count, submits, fence);
    }

    // Says of that fence at once that the time ran out. The work is done by then, as what the test disposes must not be in use.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe VkResult WaitForAllButHung(VkDevice device, int count, VkFence* fences, Brutal.Bool32 all, nint timeout)
    {
        for (var i = 0; i < count; i++)
        {
            if (fences[i].Equals(s_hungFence) && !s_hungFence.IsNull())
            {
                s_waitIdle.Invoke(s_queue);
                s_waitedNanoseconds += timeout;
                return VkResult.Timeout;
            }
        }

        return s_wait.Invoke(device, count, fences, all, timeout);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe VkResult LoseDevice(VkQueue queue, int count, VkSubmitInfo2* submits, VkFence fence)
    {
        s_waitIdle.Invoke(queue);
        return VkResult.ErrorDeviceLost;
    }

    // A driver whose text names files in the player's folders and the computer, and which has more to say than fits.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe VkResult TellFault(VkDevice device, VkDeviceFaultCountsEXT* counts, VkDeviceFaultInfoEXT* info)
    {
        var user = Environment.UserName;
        var text = $@"Page fault, see C:\Users\{user}\gpu.log or /home/{user}/gpu.log by {Environment.MachineName}";
        info->Description[System.Text.Encoding.UTF8.GetBytes(text, new Span<byte>(info->Description, 255))] = 0;
        info->AddressInfos[0] = new VkDeviceFaultAddressInfoKHR
        {
            AddressType = VkDeviceFaultAddressTypeKHR.ReadInvalidKHR,
            ReportedAddress = Unsafe.BitCast<ulong, VkDeviceAddress>(0x12_3456_7000),
            AddressPrecision = (Brutal.ByteSize64)4096,
        };
        new Span<byte>(info->VendorInfos[0].Description, 256).Fill((byte)'x');
        info->VendorInfos[0].VendorFaultCode = 0x2A;
        (counts->AddressInfoCount, counts->VendorInfoCount) = (1, 1);
        return VkResult.Incomplete;
    }

    private static readonly string Fault =
        $"Page fault, see … or … by …; invalid read at 0x001234567000, to 4096 bytes; {new string('x', GpuFault.MaxText)}… (code 0x2A, data 0x0)";

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe VkResult TellThreeGibibytes(VkDevice device, VkPipelineCache cache, nuint* size, void* data)
    {
        *size = (nuint)3 << 30;
        return VkResult.Success;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult RunOutOfMemory(VkCommandBuffer commands) => VkResult.ErrorOutOfDeviceMemory;

    private static TestHost Start(string title, TemporaryFolder cache, InMemorySettingsStore? store = null, bool ownCache = false, Func<RenderingOptions, RenderingOptions>? options = null) => TestHost.Start(builder =>
    {
        builder.SettingsStore = store;
        builder
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = cache.Combine("assets"), CacheDirectory = ownCache ? cache.Combine("cache") : cache.GpuCache() })
            .UseRendering((options ?? (o => o))(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = title, Size = new(640, 360) },
                Validation = true,
            }));
    }, ["--run-log", cache.Combine("logs")]);

    // The platform keeps SDL handles to itself; the test finds its window by its unique title.
    internal static SdlWindow FindWindow(string title)
    {
        for (uint id = 1; id < 1024; id++)
        {
            try
            {
                var window = Sdl.Video.GetWindowFromID(id);
                if (Sdl.Video.GetWindowTitle(window) == title)
                {
                    return window;
                }
            }
            catch (SdlException)
            {
                // No window has this id.
            }
        }

        throw new InvalidOperationException($"No SDL window is titled {title}.");
    }

    private static void Report(Renderer renderer) => TestContext.Current.TestOutputHelper?.WriteLine(
        $"{renderer.Gpu.Info.Name}: first present after {renderer.FirstPresentTime.TotalMilliseconds:F0} ms, " +
        $"{renderer.MainSwapchain.Format.Format} {renderer.MainSwapchain.Format.ColorSpace}, " +
        $"{renderer.MainSwapchain.ImageCount} images, present fences {renderer.MainSwapchain.HasPresentFences}\n" +
        renderer.Timings.Report().ToJson() + "\n" + renderer.Plan);
}
