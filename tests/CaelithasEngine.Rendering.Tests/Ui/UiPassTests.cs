using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Timings;
using CaelithasEngine.Rendering.Ui;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Ui;

// Gpu: draws a UI source into the UI target on the real device (lavapipe in the nightly job) and reads the target back.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class UiPassTests
{
    private const int Size = 8;

    // Hand-worked premultiplied blending in the target's sRGB-encoded space (see Quads):
    // left half: 50 % red; top-left quadrant: green on top, cut by the scissor; right half: 25 % blue over the red.
    [Fact]
    public void The_UI_pass_draws_each_list_with_its_texture_scissor_and_premultiplied_blending()
    {
        using var cache = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = cache.Combine("assets"), CacheDirectory = cache.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(UiPassTests), Size = new(64, 64) },
                Validation = true,
            }));
        var gpu = host.Game.Rendering.Gpu;
        var shader = new ShaderCompiler([new EmbeddedAssetSource(typeof(Renderer).Assembly)], host.Game.Assets.Cache, NullLogger.Instance)
            .Compile(UiPass.Shader);

        var pixels = Render(gpu, shader);

        var red = new int4(128, 0, 0, 128);
        var blueOverRed = new int4(96, 0, 64, 160);
        var green = new int4(0, 255, 0, 255);
        Assert.Equal(
            [green, green, blueOverRed, red, blueOverRed, blueOverRed],
            [pixels(0, 0), pixels(3, 3), pixels(4, 3), pixels(0, 7), pixels(7, 7), pixels(7, 0)],
            (expected, actual) => Math.Abs(expected.X - actual.X) <= 1 && Math.Abs(expected.Y - actual.Y) <= 1
                && Math.Abs(expected.Z - actual.Z) <= 1 && Math.Abs(expected.W - actual.W) <= 1);
        Assert.Equal(0, gpu.ValidationErrorCount);
    }

    private static Func<int, int, int4> Render(GpuDevice gpu, CompiledShader shader)
    {
        var graph = new RenderGraph();
        var target = graph.CreateTarget("ui", VkFormat.R8G8B8A8UNorm);
        using var ui = new UiPass(gpu, shader, default, target, new Quads());
        using var readback = new Readback(gpu, target);
        graph.AddPass("ui", RenderPhase.Ui, UiPass.Record, ui).Use(target, ResourceAccess.ColorWrite);
        graph.AddPass("readback", RenderPhase.Capture, Readback.Record, readback)
            .Use(target, ResourceAccess.TransferSource)
            .KeepAlive();
        var plan = graph.Compile();

        var images = new GraphImages();
        using var targets = new RenderTargets(gpu);
        targets.Resolve(plan, new int2(Size, Size), images);
        using var timings = new GpuTimings(gpu, 0, 0f, "");
        Submit(gpu, commands =>
        {
            var recorder = new VulkanRecorder(gpu.Device, commands, images, timings, 0);
            plan.Execute(ref recorder);
        });

        var bytes = readback.Read();
        return (x, y) =>
        {
            var at = ((y * Size) + x) * 4;
            return new int4(bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]);
        };
    }

    private static void Submit(GpuDevice gpu, Action<VkCommandBuffer> record)
    {
        var device = gpu.Device;
        ref var table = ref device.PInvoke;
        var pool = device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.QueueFamily }, null);
        try
        {
            var commands = device.AllocateCommandBuffer(
                new VkCommandBufferAllocateInfo { CommandPool = pool, Level = VkCommandBufferLevel.Primary }).Handle;
            var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
            GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(commands, &begin), "vkBeginCommandBuffer");
            record(commands);
            GpuDevice.Check(table.vkEndCommandBuffer.Invoke(commands), "vkEndCommandBuffer");
            var info = new VkCommandBufferSubmitInfo { CommandBuffer = commands };
            var submit = new VkSubmitInfo2 { CommandBufferInfoCount = 1, CommandBufferInfos = &info };
            GpuDevice.Check(table.vkQueueSubmit2.Invoke(gpu.Queue.Handle, 1, &submit, default), "vkQueueSubmit2");
            GpuDevice.Check(table.vkQueueWaitIdle.Invoke(gpu.Queue.Handle), "vkQueueWaitIdle");
        }
        finally
        {
            device.DestroyCommandPool(pool, null);
        }
    }

    // Two lists over an 8 x 8 target. The first draws two full-target quads from one vertex range, the second through a
    // vertex offset and cut to the top-left quadrant. The second list samples the one blue texel of a 2 x 2 texture that
    // a whole-texture upload made red and a one-texel upload then changed.
    private sealed class Quads : IUiSource
    {
        public void Build(IUiRecorder ui)
        {
            var white = ui.CreateTexture(1, 1);
            ui.UpdateTexture(white, 0, 0, 1, 1, [255, 255, 255, 255], 4);
            var atlas = ui.CreateTexture(2, 2);
            ui.UpdateTexture(atlas, 0, 0, 2, 2, [255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255], 8);
            ui.UpdateTexture(atlas, 1, 0, 1, 1, [0, 0, 255, 255], 8);

            ui.Begin(new float2(0, 0), new float2(Size, Size), 12, 18);
            ui.AddList(
                [.. Quad(0, Size, Rgba(255, 0, 0, 128), new float2(0.5f, 0.5f)), .. Quad(0, Size, Rgba(0, 255, 0, 255), new float2(0.5f, 0.5f))],
                [0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3]);
            ui.Draw(new UiDrawCommand(new int2(0, 0), new int2(Size, Size), white, 0, 6, 0));
            ui.Draw(new UiDrawCommand(new int2(0, 0), new int2(Size / 2, Size / 2), white, 6, 6, 4));
            ui.AddList(Quad(Size / 2, Size, Rgba(255, 255, 255, 64), new float2(0.75f, 0.25f)), [0, 1, 2, 0, 2, 3]);
            ui.Draw(new UiDrawCommand(new int2(0, 0), new int2(Size, Size), atlas, 0, 6, 0));
        }

        private static UiVertex[] Quad(float left, float right, uint color, float2 uv) =>
        [
            new(new float2(left, 0), uv, color),
            new(new float2(right, 0), uv, color),
            new(new float2(right, Size), uv, color),
            new(new float2(left, Size), uv, color),
        ];

        // ImGui packs colours as IM_COL32: red in the lowest byte, which R8G8B8A8_UNORM reads first.
        private static uint Rgba(uint r, uint g, uint b, uint a) => r | (g << 8) | (b << 16) | (a << 24);
    }

    // A host-visible buffer the readback pass copies the whole target into, made visible to the host after the copy.
    private sealed class Readback : IDisposable
    {
        private const int Bytes = Size * Size * 4;
        private readonly GpuDevice _gpu;
        private readonly GraphResource _image;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly byte* _mapped;

        public Readback(GpuDevice gpu, GraphResource image)
        {
            _gpu = gpu;
            _image = image;
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)Bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
            _mapped = (byte*)allocated.PMappedData;
        }

        public static void Record(in PassContext pass)
        {
            var readback = (Readback)pass.State!;
            ref var table = ref pass.Device!.PInvoke;
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
                ImageExtent = new VkExtent3D(Size, Size, 1),
            };
            table.vkCmdCopyImageToBuffer.Invoke(
                pass.Commands, pass.Images.Image(readback._image), VkImageLayout.TransferSrcOptimal, readback._buffer, 1, &region);
            var barrier = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        public byte[] Read()
        {
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)Bytes), "vmaInvalidateAllocation");
            return new ReadOnlySpan<byte>(_mapped, Bytes).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }
}
