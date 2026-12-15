using System.Buffers.Binary;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Timings;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Output;

// Gpu: runs the engine's final pass on the real device (lavapipe in the nightly job) into an offscreen image of each
// output format, reads one pixel back and compares it with OutputColor, the CPU reference the property tests pin.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class OutputPassTests
{
    private static readonly OutputCase[] Cases =
    [
        new(VkFormat.B8G8R8A8UNorm, new(OutputEncoding.Srgb, 203f, 203f), new(0.18f, 0.5f, 1.5f), default),
        new(VkFormat.B8G8R8A8UNorm, new(OutputEncoding.Srgb, 203f, 203f, Tonemapper.Clip), new(0.18f, 0.18f, 0.18f), new(64, 32, 128, 128)),
        new(VkFormat.B8G8R8A8SRGB, new(OutputEncoding.SrgbByFormat, 203f, 203f, Tonemapper.Clip), new(0.05f, 0.18f, 0.7f), default),
        new(VkFormat.A2B10G10R10UNormPack32, new(OutputEncoding.Pq, 203f, 1000f), new(0.18f, 1f, 4f), default),
        new(VkFormat.A2B10G10R10UNormPack32, new(OutputEncoding.Pq, 203f, 4000f), new(30f, 0.5f, 0.05f), default),
        new(VkFormat.A2B10G10R10UNormPack32, new(OutputEncoding.Pq, 203f, 10000f, Tonemapper.Clip), new(2f, 0.5f, 0.1f), new(200, 200, 200, 200)),
        new(VkFormat.R16G16B16A16SFloat, new(OutputEncoding.ScRgb, 160f, 1500f), new(0.18f, 1f, 3f), default),
        new(VkFormat.B8G8R8A8UNorm, new(OutputEncoding.Srgb, 203f, 203f, Tonemapper.Anime), new(0.9f, 0.3f, 2.5f), default),
        new(VkFormat.A2B10G10R10UNormPack32, new(OutputEncoding.Pq, 203f, 1000f, Tonemapper.Anime), new(6f, 0.5f, 0.1f), default),
        new(VkFormat.R16G16B16A16SFloat, new(OutputEncoding.ScRgb, 203f, 400f), new(0.7f, 0.7f, 0.7f), new(0, 128, 255, 255)),

        // A calibration pattern covers the scene and the UI at absolute nits: pixel (0, 0) falls in the inner block in the
        // first case and only in the outer one in the second.
        new(VkFormat.A2B10G10R10UNormPack32, new(OutputEncoding.Pq, 203f, 1000f), new(0.18f, 0.18f, 0.18f), new(255, 255, 255, 255))
        {
            Pattern = new CalibrationPattern(new(0f, 0f, 1f, 1f), 10000f, new(0f, 0f, 0.5f, 0.5f), 1000f),
        },
        new(VkFormat.R16G16B16A16SFloat, new(OutputEncoding.ScRgb, 203f, 400f), new(4f, 4f, 4f), default)
        {
            Pattern = new CalibrationPattern(new(0f, 0f, 1f, 1f), 10000f, new(0.5f, 0.5f, 1f, 1f), 600f),
        },
    ];

    [Fact]
    public void The_final_pass_encodes_every_output_format_as_the_CPU_reference_does()
    {
        using var cache = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = cache.Combine("assets"), CacheDirectory = cache.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(OutputPassTests), Size = new(64, 64) },
                Validation = true,
            }));
        var renderer = host.Game.Rendering;
        var gpu = renderer.Gpu;
        var shader = new ShaderCompiler([new EmbeddedAssetSource(typeof(Renderer).Assembly)], host.Game.Assets.Cache, NullLogger.Instance)
            .Compile(OutputPass.Shader);

        var mismatches = new List<string>();
        foreach (var test in Cases)
        {
            var actual = Render(gpu, shader, test);
            var expected = Expected(test);
            var tolerance = Tolerance(test.Format);
            for (var c = 0; c < 3; c++)
            {
                if (Math.Abs(actual[c] - expected[c]) > tolerance * Math.Max(1f, Math.Abs(expected[c])))
                {
                    mismatches.Add($"{test}: channel {c} is {actual[c]:F6}, the CPU reference {expected[c]:F6}");
                }
            }
        }

        Assert.Empty(mismatches);
        Assert.Equal(0, gpu.ValidationErrorCount);
    }

    // Draws one case: clear the scene (and the UI), run the final pass into a 4 x 4 image, copy pixel (0, 0) out.
    private static float[] Render(GpuDevice gpu, CompiledShader shader, OutputCase test)
    {
        var graph = new RenderGraph();
        var scene = graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat);
        var ui = graph.CreateTarget("ui", VkFormat.R8G8B8A8UNorm);
        var encoded = graph.CreateTarget("encoded", test.Format);
        using var output = new OutputPass(gpu, shader, default, scene, ui, encoded) { Settings = test.Settings, Pattern = test.Pattern };
        var readback = new Readback(gpu, encoded);
        try
        {
            graph.AddPass("scene clear", RenderPhase.Scene, ClearPass.Record, new ClearPass(scene, new float4(test.Scene, 1f)))
                .Use(scene, ResourceAccess.ColorWrite);
            var hasUi = test.Ui.W > 0;
            if (hasUi)
            {
                var color = new float4(test.Ui.X, test.Ui.Y, test.Ui.Z, test.Ui.W) / 255f;
                graph.AddPass("ui clear", RenderPhase.Ui, ClearPass.Record, new ClearPass(ui, color)).Use(ui, ResourceAccess.ColorWrite);
            }

            graph.AddPass("output", RenderPhase.Output, OutputPass.Record, output)
                .Use(scene, ResourceAccess.Sampled)
                .UseIfWritten(ui, ResourceAccess.Sampled)
                .Use(encoded, ResourceAccess.ColorWrite);
            graph.AddPass("readback", RenderPhase.Capture, Readback.Record, readback)
                .Use(encoded, ResourceAccess.TransferSource)
                .KeepAlive();
            var plan = graph.Compile();

            var images = new GraphImages();
            using var targets = new RenderTargets(gpu);
            targets.Resolve(plan, new int2(4, 4), images);
            output.Prepare(images, test.Format, hasUi);
            using var timings = new GpuTimings(gpu, 0, 0f, "");
            Submit(gpu, commands =>
            {
                var recorder = new VulkanRecorder(gpu.Device, commands, images, timings, 0);
                plan.Execute(ref recorder);
            });

            return readback.Read(test.Format);
        }
        finally
        {
            readback.Dispose();
        }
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

    // The reference sees what the GPU sees: the scene rounded to FP16 and the UI to 8 bits.
    private static float[] Expected(OutputCase test)
    {
        var scene = new float3((float)(Half)test.Scene.X, (float)(Half)test.Scene.Y, (float)(Half)test.Scene.Z);
        var ui = new float4(test.Ui.X, test.Ui.Y, test.Ui.Z, test.Ui.W) / 255f;
        var encoded = OutputColor.Encode(scene, ui, test.Settings);
        if (test.Pattern is { } pattern)
        {
            // Pixel (0, 0) of the 4 x 4 image samples at (0.125, 0.125).
            var at = new float2(0.125f, 0.125f);
            var nits = Inside(at, pattern.Inner) ? pattern.InnerNits : Inside(at, pattern.Outer) ? pattern.OuterNits : -1f;
            encoded = nits >= 0f ? OutputColor.EncodeNits(nits, test.Settings) : encoded;
        }

        float[] channels = [encoded.X, encoded.Y, encoded.Z];
        if (test.Format == VkFormat.B8G8R8A8SRGB)
        {
            // The format encodes what the shader wrote, linear, on the store.
            for (var c = 0; c < 3; c++)
            {
                channels[c] = OutputColor.SrgbEncode(channels[c]);
            }
        }

        return channels;
    }

    private static bool Inside(float2 at, float4 rect) => at.X >= rect.X && at.Y >= rect.Y && at.X < rect.Z && at.Y < rect.W;

    // One and a half steps of the format: rounding on the store plus the GPU's transcendental error.
    private static float Tolerance(VkFormat format) => format switch
    {
        VkFormat.A2B10G10R10UNormPack32 => 1.5f / 1023f,
        VkFormat.R16G16B16A16SFloat => 2e-3f,
        _ => 1.5f / 255f,
    };

    private sealed record OutputCase(VkFormat Format, OutputSettings Settings, float3 Scene, int4 Ui)
    {
        public CalibrationPattern? Pattern { get; init; }

        public override string ToString() =>
            $"{Settings.Encoding} {Settings.Tonemapper} into {Format}, paper {Settings.PaperWhiteNits} peak {Settings.PeakNits}, " +
            $"scene {Scene}, UI {Ui}, pattern {Pattern}";
    }

    private sealed class ClearPass(GraphResource target, float4 color)
    {
        public static void Record(in PassContext pass)
        {
            var clear = (ClearPass)pass.State!;
            ref var table = ref pass.Device!.PInvoke;
            var size = pass.Images.Size(clear._target);
            var attachment = new VkRenderingAttachmentInfo
            {
                ImageView = pass.Images.View(clear._target),
                ImageLayout = VkImageLayout.ColorAttachmentOptimal,
                LoadOp = VkAttachmentLoadOp.Clear,
                StoreOp = VkAttachmentStoreOp.Store,
            };
            attachment.ClearValue.Color.Float32[0] = clear._color.X;
            attachment.ClearValue.Color.Float32[1] = clear._color.Y;
            attachment.ClearValue.Color.Float32[2] = clear._color.Z;
            attachment.ClearValue.Color.Float32[3] = clear._color.W;
            var rendering = new VkRenderingInfo
            {
                RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
                LayerCount = 1,
                ColorAttachmentCount = 1,
                ColorAttachments = &attachment,
            };
            table.vkCmdBeginRendering.Invoke(pass.Commands, &rendering);
            table.vkCmdEndRendering.Invoke(pass.Commands);
        }

        private readonly GraphResource _target = target;
        private readonly float4 _color = color;
    }

    // A host-visible buffer the readback pass copies pixel (0, 0) into, made visible to the host after the copy.
    private sealed class Readback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly GraphResource _image;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly byte* _mapped;

        public Readback(GpuDevice gpu, GraphResource image)
        {
            _gpu = gpu;
            _image = image;
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)16, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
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
                ImageExtent = new VkExtent3D(1, 1, 1),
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

        public float[] Read(VkFormat format)
        {
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)16), "vmaInvalidateAllocation");
            var bytes = new ReadOnlySpan<byte>(_mapped, 16);
            switch (format)
            {
                case VkFormat.A2B10G10R10UNormPack32:
                    var packed = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                    return [(packed & 1023) / 1023f, ((packed >> 10) & 1023) / 1023f, ((packed >> 20) & 1023) / 1023f];
                case VkFormat.R16G16B16A16SFloat:
                    return
                    [
                        (float)BinaryPrimitives.ReadHalfLittleEndian(bytes),
                        (float)BinaryPrimitives.ReadHalfLittleEndian(bytes[2..]),
                        (float)BinaryPrimitives.ReadHalfLittleEndian(bytes[4..]),
                    ];
                default:
                    // B8G8R8A8: blue first.
                    return [bytes[2] / 255f, bytes[1] / 255f, bytes[0] / 255f];
            }
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }
}
