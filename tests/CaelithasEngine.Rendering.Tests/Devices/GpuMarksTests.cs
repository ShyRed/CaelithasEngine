using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

// LocalGpu: lavapipe has no markers. Each row prefers one vendor's GPU, and falls back to the best one where it is missing.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class GpuMarksTests
{
    // Far longer than two empty submits take, and far shorter than a person waits.
    private const long WaitNanoseconds = 5_000_000_000;

    // The second half of a pass is a submit of its own that waits for the CPU. The GPU is idle meanwhile, so no watchdog
    // runs, and the CPU always lets it go, whatever failed before.
    [Theory]
    [Trait("Category", "LocalGpu")]
    [InlineData("Radeon")]
    [InlineData("RTX")]
    public void A_pass_the_GPU_has_begun_but_not_finished_is_the_one_it_was_in(string vendor)
    {
        using var folder = new TemporaryFolder();
        using var host = TestHost.Start(builder =>
        {
            builder.SettingsStore = new InMemorySettingsStore { Text = $$"""{ "RenderingSettings": { "Device": "{{vendor}}" } }""" };
            builder
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
                .UseRendering(new RenderingOptions
                {
                    NoBrutalSplash = "Engine test, not distributed",
                    MainWindow = new WindowOptions { Title = nameof(GpuMarksTests), Size = new(64, 48) },
                    Validation = true,
                });
        });
        var gpu = host.Game.Rendering.Gpu;
        Assert.SkipUnless(gpu.Marks is not null, $"{gpu.Info.Name} has no VK_AMD_buffer_marker.");
        TestContext.Current.TestOutputHelper?.WriteLine($"{gpu.Info.Name}: {gpu.EnabledFeatures}");

        var marks = gpu.Marks!;
        var device = gpu.Device;
        ref var table = ref device.PInvoke;
        gpu.WaitIdle();
        var pool = device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.QueueFamily }, null);
        var type = new VkSemaphoreTypeCreateInfo { SemaphoreType = VkSemaphoreType.Timeline };
        var gate = device.CreateSemaphore(new VkSemaphoreCreateInfo { Next = &type }, null);
        var type2 = type;
        var done = device.CreateSemaphore(new VkSemaphoreCreateInfo { Next = &type2 }, null);
        try
        {
            marks.Begin(GpuMarkQueue.Frame, 0, 1000);
            var first = Commands();
            marks.Enter(GpuMarkQueue.Frame, first, 0, "shadows");
            marks.Leave(GpuMarkQueue.Frame, first, 0);
            marks.Enter(GpuMarkQueue.Frame, first, 0, "views");
            GpuDevice.Check(table.vkEndCommandBuffer.Invoke(first), "vkEndCommandBuffer");
            var second = Commands();
            marks.Leave(GpuMarkQueue.Frame, second, 0);
            GpuDevice.Check(table.vkEndCommandBuffer.Invoke(second), "vkEndCommandBuffer");

            Submit(first, default, 1);
            Submit(second, gate, 2);
            Wait(1);
            Assert.Contains("Frame 1000: finished shadows, was in views", marks.Describe(), StringComparison.Ordinal);

            Open();
            Wait(2);
            Assert.Contains("Frame 1000: finished", marks.Describe(), StringComparison.Ordinal);
            Assert.DoesNotContain("shadows", marks.Describe(), StringComparison.Ordinal);
        }
        finally
        {
            Open();
            gpu.WaitIdle();
            device.DestroySemaphore(gate, null);
            device.DestroySemaphore(done, null);
            device.DestroyCommandPool(pool, null);
        }

        // The marks of a real Frame, validated with synchronization validation; the Frame before it is long done.
        for (var i = 0; i < 4; i++)
        {
            host.Client.RunFrame();
        }

        gpu.WaitIdle();
        Assert.Equal("Frame 2: finished. Frame 3: finished", marks.Describe());
        Assert.Equal(0, gpu.ValidationErrorCount);

        VkCommandBuffer Commands()
        {
            var commands = device.AllocateCommandBuffer(new VkCommandBufferAllocateInfo { CommandPool = pool, Level = VkCommandBufferLevel.Primary }).Handle;
            var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
            GpuDevice.Check(device.PInvoke.vkBeginCommandBuffer.Invoke(commands, &begin), "vkBeginCommandBuffer");
            return commands;
        }

        void Submit(VkCommandBuffer commands, VkSemaphore after, int value)
        {
            var info = new VkCommandBufferSubmitInfo { CommandBuffer = commands };
            var wait = new VkSemaphoreSubmitInfo { Semaphore = after, Value = 1, StageMask = VkPipelineStageFlags2.AllCommandsBit };
            var signal = new VkSemaphoreSubmitInfo { Semaphore = done, Value = value, StageMask = VkPipelineStageFlags2.AllCommandsBit };
            var submit = new VkSubmitInfo2
            {
                WaitSemaphoreInfoCount = value - 1, WaitSemaphoreInfos = &wait,
                CommandBufferInfoCount = 1, CommandBufferInfos = &info,
                SignalSemaphoreInfoCount = 1, SignalSemaphoreInfos = &signal,
            };
            gpu.CheckDevice(device.PInvoke.vkQueueSubmit2.Invoke(gpu.Queue.Handle, 1, &submit, default), "vkQueueSubmit2");
        }

        void Wait(ulong value)
        {
            var semaphore = done;
            var info = new VkSemaphoreWaitInfo { SemaphoreCount = 1, Semaphores = &semaphore, Values = (nint*)&value };
            gpu.CheckDevice(device.PInvoke.vkWaitSemaphores.Invoke(device.Handle, &info, unchecked((nint)WaitNanoseconds)), "vkWaitSemaphores");
        }

        // Once: a timeline may not be signalled with the value it has.
        void Open()
        {
            nint now;
            GpuDevice.Check(device.PInvoke.vkGetSemaphoreCounterValue.Invoke(device.Handle, gate, &now), "vkGetSemaphoreCounterValue");
            if (now == 0)
            {
                var info = new VkSemaphoreSignalInfo { Semaphore = gate, Value = 1 };
                GpuDevice.Check(device.PInvoke.vkSignalSemaphore.Invoke(device.Handle, &info), "vkSignalSemaphore");
            }
        }
    }
}
