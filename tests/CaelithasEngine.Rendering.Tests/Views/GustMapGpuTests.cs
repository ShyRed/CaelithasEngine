using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Shaders;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: two Views' gust maps as the renderer makes and writes them, read by gust-map.slang's own gustAt in a shader of this test, against the air that
// Gameplay asks for.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class GustMapGpuTests
{
    private const int Places = 64;

    private const string Source = """
        #include "gust-map.slang"

        [[vk::push_constant]] cbuffer Push { GustHeader* header; uint2* texels; float4* places; float4* gusts; }

        [shader("compute")] [numthreads(1, 1, 1)]
        void gustProbe(uint3 id : SV_DispatchThreadID) { gusts[id.x] = float4(gustAt(header, texels, places[id.x].xyz), 1.0); }
        """;

    [Fact]
    public void A_shader_reads_the_airs_own_gusts_from_each_Views_map()
    {
        using var log = new RecordingLoggerProvider();
        using var cache = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = cache.Combine("assets"), CacheDirectory = cache.GpuCache() })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(GustMapGpuTests), Size = new(64, 64) },
                Validation = true,
            }));
        var renderer = host.Game.Rendering;
        var frame = new ReferenceFrames().Root;
        var radius = GustMapTests.Wind.Desc.GroundRadius;
        var cameras = new[] { new double3(radius + 5, 0, 0), new double3(0, 0.6, 0.8) * (radius + 5) };
        foreach (var camera in cameras)
        {
            renderer.AddView(new Camera { Position = new UniversePosition(frame, camera) });
        }

        Assert.Null(renderer.GustMaps);
        var time = WindTime.AtRealPace(new UniverseTime(43_000_000));
        renderer.Air = new AirField(frame, GustMapTests.Wind, time);
        var maps = renderer.GustMaps!;
        for (var k = 0; k < 140 && (k < 4 || !maps.MapOf(0).IsWhole || !maps.MapOf(1).IsWhole || k < 60); k++)
        {
            host.Client.RunFrame();
        }

        Assert.True(maps.Count == 2 && maps.MapOf(0).IsWhole && maps.MapOf(1).IsWhole);
        var gpu = renderer.Gpu;
        GpuDevice.Check(gpu.Device.PInvoke.vkQueueWaitIdle.Invoke(gpu.Queue.Handle), "vkQueueWaitIdle");
        var shader = Compile(host.Game.Assets.Cache);
        var random = new Random(1);
        for (var view = 0; view < 2; view++)
        {
            var up = GustMapTests.Unit(cameras[view]);
            var aside = GustMapTests.Unit(double3.Cross(up, new double3(0.3, 0.2, -0.9)));
            var ahead = double3.Cross(up, aside);
            var places = Enumerable.Range(0, Places).Select(_ => (aside * ((random.NextDouble() - 0.5) * 200)) + (ahead * ((random.NextDouble() - 0.5) * 200))).ToArray();
            for (var slot = 0; slot < Swapchain.FramesInFlight; slot++)
            {
                var read = Run(gpu, shader, maps.AddressOf(view, slot), places);
                var (off, all) = (0.0, 0.0);
                for (var k = 0; k < Places; k++)
                {
                    var gust = GustMapTests.Wind.Air(GustMapTests.Unit(cameras[view] + places[k]), 5, time, GustMapTests.Wind.Ground).Gust;
                    var error = read[k] - gust;
                    (off, all) = (off + double3.Dot(error, error), all + double3.Dot(gust, gust));
                }

                Assert.True(all > 1 && Math.Sqrt(off / all) < 0.2, $"View {view}, slot {slot}: off by {Math.Sqrt(off / all):P0} of a gust.");
            }
        }

        Assert.True(gpu.ValidationErrorCount == 0, string.Join('\n', log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message)));
    }

    internal static CompiledShader Compile(AssetCache cache)
    {
        var source = new MemorySource { ["engine/shaders/gust-probe.slang"] = Source };
        var shader = new ShaderCompiler([source, new EmbeddedAssetSource(typeof(Renderer).Assembly)], cache, NullLogger.Instance).Compile(new ShaderRequest("engine/shaders/gust-probe.slang", "gustProbe"));
        Assert.True(shader.Succeeded, shader.Diagnostics);
        return shader;
    }

    // The probe's pipeline, which ShaderCodeTests reads too. The caller destroys all three.
    internal static (VkShaderModule Module, VkPipelineLayout Layout, VkPipeline Pipeline) MakePipeline(GpuDevice gpu, CompiledShader shader)
    {
        var device = gpu.Device;
        ref var table = ref device.PInvoke;
        VkShaderModule module;
        VkPipelineLayout layout;
        VkPipeline pipeline;
        fixed (byte* code = shader.Spirv.Span)
        fixed (byte* name = "gustProbe\0"u8)
        {
            var moduleInfo = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(device.Handle, &moduleInfo, null, &module), "vkCreateShaderModule");
            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { PushConstantRangeCount = 1, PushConstantRanges = &range };
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(device.Handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            var info = new VkComputePipelineCreateInfo { Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = module, Name = name }, Layout = layout };
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(device.Handle, default, 1, &info, null, &pipeline), "vkCreateComputePipelines");
        }

        return (module, layout, pipeline);
    }

    internal static void Destroy(GpuDevice gpu, (VkShaderModule Module, VkPipelineLayout Layout, VkPipeline Pipeline) made)
    {
        ref var table = ref gpu.Device.PInvoke;
        table.vkDestroyPipeline.Invoke(gpu.Device.Handle, made.Pipeline, null);
        table.vkDestroyPipelineLayout.Invoke(gpu.Device.Handle, made.Layout, null);
        table.vkDestroyShaderModule.Invoke(gpu.Device.Handle, made.Module, null);
    }

    private static double3[] Run(GpuDevice gpu, CompiledShader shader, (ulong Header, ulong Texels) map, double3[] places)
    {
        var device = gpu.Device;
        ref var table = ref device.PInvoke;
        var bytes = 2 * Places * sizeof(float4);
        var bufferInfo = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(bufferInfo, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer }));
        var mapped = (float4*)allocated.PMappedData;
        for (var k = 0; k < Places; k++)
        {
            mapped[k] = new float4((float)places[k].X, (float)places[k].Y, (float)places[k].Z, 0);
        }

        GpuDevice.Check(gpu.Allocator.FlushAllocation(memory, default, (Brutal.ByteSize)(nuint)bytes), "vmaFlushAllocation");
        var made = MakePipeline(gpu, shader);
        var (_, layout, pipeline) = made;
        var pool = device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.QueueFamily }, null);
        try
        {
            var commands = device.AllocateCommandBuffer(new VkCommandBufferAllocateInfo { CommandPool = pool, Level = VkCommandBufferLevel.Primary }).Handle;
            var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
            GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(commands, &begin), "vkBeginCommandBuffer");
            var push = new Push { Header = map.Header, Texels = map.Texels, Places = address, Gusts = address + (ulong)(Places * sizeof(float4)) };
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, pipeline);
            table.vkCmdPushConstants.Invoke(commands, layout, VkShaderStageFlags.ComputeBit, default, (Brutal.ByteSize32)sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, Places, 1, 1);
            var barrier = new VkMemoryBarrier2 { SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit, DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            GpuDevice.Check(table.vkEndCommandBuffer.Invoke(commands), "vkEndCommandBuffer");
            var info = new VkCommandBufferSubmitInfo { CommandBuffer = commands };
            var submit = new VkSubmitInfo2 { CommandBufferInfoCount = 1, CommandBufferInfos = &info };
            GpuDevice.Check(table.vkQueueSubmit2.Invoke(gpu.Queue.Handle, 1, &submit, default), "vkQueueSubmit2");
            GpuDevice.Check(table.vkQueueWaitIdle.Invoke(gpu.Queue.Handle), "vkQueueWaitIdle");
            GpuDevice.Check(gpu.Allocator.InvalidateAllocation(memory, default, (Brutal.ByteSize)(nuint)bytes), "vmaInvalidateAllocation");
            return [.. Enumerable.Range(Places, Places).Select(k => new double3(mapped[k].X, mapped[k].Y, mapped[k].Z))];
        }
        finally
        {
            device.DestroyCommandPool(pool, null);
            Destroy(gpu, made);
            gpu.Allocator.DestroyBuffer(buffer, memory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public ulong Header;
        public ulong Texels;
        public ulong Places;
        public ulong Gusts;
    }
}
