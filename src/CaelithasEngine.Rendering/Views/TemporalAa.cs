using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// TAA (docs/design/temporal-aa.md): while RenderingSettings.TemporalAa is on, every View's projection moves by a
// sub-pixel Halton (2, 3) jitter each Frame (ViewConstants.jitter), and after the Scene passes two passes resolve it,
// before anything that reads the Scene Target: "taa source" copies the Scene Target, then "taa" (compute,
// engine/shaders/taa.slang) blends each View's area of it into that View's history, reprojected by the pre-pass's
// motion, and writes the result back into the Scene Target and the history. Bloom, Glare, local exposure, the exposure
// histogram and the UI all come after, so TAA is their firewall against aliasing.
//
// The history is two pairs of images the size of the Scene Target, ping-ponged by Frame: colour with its sample count
// in alpha, and the front-most motion and distance each pixel had, which tell a disoccluded pixel. Views share them,
// each in its own area. They stay in GENERAL; the first barrier of each Frame orders the last Frame's reads and writes
// before this Frame's. A View's history restarts when it has no last Frame (ViewPass.Follows: added, moved, cut, its
// camera in another Reference Frame or jumped), when its area changed, when TAA was off in the last Frame and when the
// images are new. Owned by the main thread; recording allocates nothing.
internal sealed unsafe class TemporalAa : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/taa.slang", "resolveMain") { Floats = ShaderFloats.Precise };

    // The jitter's phases: Halton (2, 3) from index 1, as Unreal and Bevy at a Render Scale of 100%
    // (docs/research/nature-taa.md).
    public const int Phases = 8;

    public const VkFormat HistoryFormat = VkFormat.R16G16B16A16SFloat;

    private const int Bindings = 9;
    private const int Sampled = 6;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewPass _views;
    private readonly GraphResource _scene;
    private readonly GraphResource _source;
    private readonly GraphResource _depth;
    private readonly ThinGBuffer _gbuffer;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;

    // By parity: set p reads history p ^ 1 and writes history p.
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[2];
    private readonly History[] _colour = new History[2];
    private readonly History[] _info = new History[2];

    // Per View, the area its history holds; (0, 0) for none.
    private int4[] _areas = [];
    private int2 _size;
    private int _parity;
    private long _recordedFrame = -1;
    private float _recordedExposure;
    private bool _fresh;
    private bool _disposed;

    public TemporalAa(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, ViewPass views, GraphResource scene, GraphResource source, GraphResource depth, ThinGBuffer gbuffer)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's TAA shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"taa.slang's push constants take {shader.Layout.PushConstantBytes} bytes and TemporalAa.Push {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _views = views;
        _scene = scene;
        _source = source;
        _depth = depth;
        _gbuffer = gbuffer;
        try
        {
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            fixed (byte* code = shader.Spirv.Span)
            {
                var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
                VkShaderModule module;
                GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
                _module = module;
            }

            // 0 to 5: the source, depth, motion, material targets and the history read, loaded; 6 to 8: the Scene
            // Target and the history written.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
            for (var b = 0; b < Bindings; b++)
            {
                bindings[b] = new VkDescriptorSetLayoutBinding
                {
                    Binding = b,
                    DescriptorType = b < Sampled ? VkDescriptorType.SampledImage : VkDescriptorType.StorageImage,
                    DescriptorCount = 1,
                    StageFlags = VkShaderStageFlags.ComputeBit,
                };
            }

            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            _setLayout = setLayout;

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;

            var sizes = stackalloc VkDescriptorPoolSize[2];
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = 2 * Sampled };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 2 * (Bindings - Sampled) };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            for (var s = 0; s < 2; s++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[s] = set;
            }

            // A module of one entry point names it "main", as Slang emits it.
            fixed (byte* name = "main\0"u8)
            {
                var info = new VkComputePipelineCreateInfo
                {
                    Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                    Layout = _layout,
                };
                VkPipeline pipeline;
                GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
                _pipeline = pipeline;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The Scene Target's exposure scale (Exposure.Scale) this Frame; the renderer sets it before recording. History
    // drawn at another exposure is scaled by the ratio, as Unreal's pre-exposure does.
    public float Exposure { get; set; } = 1f;

    // A phase's jitter in pixels, +y down, each axis in [-0.5, 0.5): Halton (2, 3) at index phase + 1, less a half.
    [HotPath]
    public static float2 JitterOf(int phase) => new(Halton(phase + 1, 2) - 0.5f, Halton(phase + 1, 3) - 0.5f);

    // The jitter of a View of size pixels in NDC units, which ViewConstants.jitter holds: a pixel is 2 / size wide.
    [HotPath]
    public static float2 NdcJitterOf(int phase, int2 size)
    {
        var pixels = JitterOf(phase);
        return new float2(2f * pixels.X / size.X, 2f * pixels.Y / size.Y);
    }

    // A phase's offset of every cut-out's threshold (ViewConstants.jitter.z, instances.slang's cutoutThreshold): the
    // eight multiples of 1/8 in bit-reversed order, Halton base 2 at index phase, so over the phases each pixel's
    // thresholds are stratified and its coverage averages to within 1/8 (docs/research/nature-temporal-dither.md).
    [HotPath]
    public static float CutoutOffset(int phase) => Halton(phase, 2);

    // A phase's offset of the Detail Level fade's dither in 1/128ths (ViewConstants.jitter.w, instances.slang's dither,
    // InstanceCull.Dither): sixteenths 3k mod 8, which visit all eight 16 apart with neighbours far apart.
    [HotPath]
    public static uint FadeOffset(int phase) => (uint)((3 * phase) & 7) * 16;

    public static void RecordSource(in PassContext pass) => ((TemporalAa)pass.State!).RecordSourceInto(pass);

    public static void Record(in PassContext pass) => ((TemporalAa)pass.State!).RecordInto(pass);

    // Makes the history for the bound Scene Target's size and points both sets at the targets. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var size = images.Size(_scene);
        if (size != _size)
        {
            DestroyHistory();
            _size = size;
            for (var p = 0; p < 2; p++)
            {
                _colour[p] = CreateHistory(size);
                _info[p] = CreateHistory(size);
            }

            _fresh = true;
        }

        var infos = stackalloc VkDescriptorImageInfo[Bindings];
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        for (var p = 0; p < 2; p++)
        {
            infos[0] = new VkDescriptorImageInfo { ImageView = images.View(_source), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[1] = new VkDescriptorImageInfo { ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[2] = new VkDescriptorImageInfo { ImageView = images.View(_gbuffer.Motion), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[3] = new VkDescriptorImageInfo { ImageView = images.View(_gbuffer.Materials), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[4] = new VkDescriptorImageInfo { ImageView = _colour[p ^ 1].View, ImageLayout = VkImageLayout.General };
            infos[5] = new VkDescriptorImageInfo { ImageView = _info[p ^ 1].View, ImageLayout = VkImageLayout.General };
            infos[6] = new VkDescriptorImageInfo { ImageView = images.View(_scene), ImageLayout = VkImageLayout.General };
            infos[7] = new VkDescriptorImageInfo { ImageView = _colour[p].View, ImageLayout = VkImageLayout.General };
            infos[8] = new VkDescriptorImageInfo { ImageView = _info[p].View, ImageLayout = VkImageLayout.General };
            for (var b = 0; b < Bindings; b++)
            {
                writes[b] = new VkWriteDescriptorSet
                {
                    DstSet = _sets[p], DstBinding = b, DescriptorCount = 1,
                    DescriptorType = b < Sampled ? VkDescriptorType.SampledImage : VkDescriptorType.StorageImage,
                    ImageInfo = &infos[b],
                };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
        }
    }

    // Frees the history when TAA turns off, once the GPU has finished the Frames that read it: four full-size images.
    // Bind makes it again when TAA turns on, which restarts every View.
    public void Release()
    {
        if (_colour[0].Image.IsNull())
        {
            return;
        }

        _gpu.WaitIdle();
        DestroyHistory();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        DestroyHistory();
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    // The Scene Target as the Scene passes left it, which the resolve reads while it writes the Scene Target.
    [HotPath]
    private void RecordSourceInto(in PassContext pass)
    {

        var size = pass.Images.Size(_scene);
        var layers = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 };
        var region = new VkImageCopy { SrcSubresource = layers, DstSubresource = layers, Extent = new VkExtent3D(size.X, size.Y, 1) };
        _device.PInvoke.vkCmdCopyImage.Invoke(
            pass.Commands, pass.Images.Image(_scene), VkImageLayout.TransferSrcOptimal, pass.Images.Image(_source), VkImageLayout.TransferDstOptimal, 1, &region);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {

        var views = _views.TemporalViews;
        if (_colour[0].Image.IsNull())
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var frame = _views.Frame;

        // The whole history restarts when it is new or missed a Frame: TAA off, or a Frame never recorded.
        var restart = _fresh || _recordedFrame != frame - 1;
        if (_fresh)
        {
            var barriers = stackalloc VkImageMemoryBarrier2[4];
            for (var p = 0; p < 2; p++)
            {
                barriers[2 * p] = Fresh(_colour[p].Image);
                barriers[(2 * p) + 1] = Fresh(_info[p].Image);
            }

            var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 4, ImageMemoryBarriers = barriers };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            _fresh = false;
        }
        else
        {
            // The last Frame read one pair and wrote the other; this Frame writes the first and reads the second.
            Barrier(commands);
        }

        if (_areas.Length < views.Length)
        {
            Array.Resize(ref _areas, Math.Max(views.Length, 4));
        }

        var exposure = Exposure;
        var ratio = !restart && _recordedExposure > 0f ? exposure / _recordedExposure : 1f;
        var parity = _parity ^ 1;
        var set = _sets[parity];
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < views.Length; v++)
        {
            ref readonly var view = ref views[v];
            var area = new int4(view.Offset.X, view.Offset.Y, view.Size.X, view.Size.Y);
            ref readonly var held = ref _areas[v];
            var reset = restart || view.Cut || held.X != area.X || held.Y != area.Y || held.Z != area.Z || held.W != area.W;
            _areas[v] = area;
            var push = new Push
            {
                Offset = view.Offset,
                Size = view.Size,
                Projection = view.Projection,
                Previous = new float4(view.PreviousScales.X, view.PreviousScales.Y, ratio, reset ? 1f : 0f),
                Turn0 = view.Turn0,
                Turn1 = view.Turn1,
                Turn2 = view.Turn2,
            };
            if (v > 0)
            {
                // A later View may overlap an earlier one, such as an inset: its writes follow the earlier one's.
                Barrier(commands);
            }

            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, (view.Size.X + 7) / 8, (view.Size.Y + 7) / 8, 1);
        }

        for (var v = views.Length; v < _areas.Length; v++)
        {
            _areas[v] = default;
        }

        _parity = parity;
        _recordedFrame = frame;
        _recordedExposure = exposure;
    }

    // Compute reads and writes of the history and the Scene Target before the next ones.
    private void Barrier(VkCommandBuffer commands)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private static VkImageMemoryBarrier2 Fresh(VkImage image) => new()
    {
        DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
        DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        OldLayout = VkImageLayout.Undefined,
        NewLayout = VkImageLayout.General,
        SrcQueueFamilyIndex = -1,
        DstQueueFamilyIndex = -1,
        Image = image,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
    };

    private History CreateHistory(int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = HistoryFormat,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = HistoryFormat,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new History(image, view, memory);
    }

    private void DestroyHistory()
    {
        for (var p = 0; p < 2; p++)
        {
            Destroy(ref _colour[p]);
            Destroy(ref _info[p]);
        }

        _size = default;
    }

    private void Destroy(ref History history)
    {
        if (history.Image.IsNull())
        {
            return;
        }

        _device.DestroyImageView(history.View, null);
        _gpu.Allocator.DestroyImage(history.Image, history.Memory);
        history = default;
    }

    // The radical inverse of index in base: Halton's sequence.
    private static float Halton(int index, int @base)
    {
        var fraction = 1f;
        var result = 0f;
        while (index > 0)
        {
            fraction /= @base;
            result += fraction * (index % @base);
            index /= @base;
        }

        return result;
    }

    private readonly record struct History(VkImage Image, VkImageView View, VmaAllocation Memory);

    // taa.slang's push constants, cbuffer Taa.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int2 Offset;
        public int2 Size;
        public float4 Projection;
        public float4 Previous;
        public float4 Turn0;
        public float4 Turn1;
        public float4 Turn2;
    }
}

// What TAA's resolve needs of one View this Frame (ViewPass.TemporalViews): its area in pixels, its unjittered
// projection (x = f / aspect, y = f, z = near) with how far its camera moved since the last Frame in w, the last Frame's projection scales, the turn from this Frame's view axes
// into the last Frame's as rows, and whether its history restarts: it has no last Frame.
internal readonly record struct TemporalView(int2 Offset, int2 Size, float4 Projection, float2 PreviousScales, float4 Turn0, float4 Turn1, float4 Turn2, bool Cut);
