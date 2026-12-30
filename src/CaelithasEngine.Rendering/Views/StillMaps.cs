using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Views;

// The Still Maps on the GPU (docs/design/still-maps.md): a second array image like ShadowMaps', a layer per cached
// cascade, for those SunShadows splits. It is there only while something moves: made in the Frame after the first motion, and
// freed once nothing has moved for KeepSeconds and the Frames in flight are done with it, so that a lone walker who stops and
// goes on does not make it again and again. Without the memory for it the cascades stay whole, as if nothing moved, and it is
// asked for again every KeepSeconds.
//
// Texels go from one map to the other by drawing them, depth as a fragment shader's output: the copy command would need
// the maps to be a transfer's target, which cost an AMD integrated GPU 0.27 ms more a Frame.
internal sealed unsafe partial class StillMaps : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/still.slang", "stillVertex", "stillFragment");

    public const double KeepSeconds = 10;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly List<(long Frame, Images Images)> _retired = [];
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkShaderModule _module;
    private readonly VkPipeline _pipeline;
    private Images? _images;
    private bool _drawing;
    private bool _refused;
    private long _frames;
    private long _wantedAt;
    private long _refusedAt;

    public StillMaps(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, TimeProvider time, ILogger logger)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's Still Map shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(PiecePush))
        {
            throw new InvalidOperationException($"still.slang's push constants take {shader.Layout.PushConstantBytes} bytes and StillMaps.PiecePush {sizeof(PiecePush)}: make the two layouts match.");
        }

        (_gpu, _device, _time, _logger) = (gpu, gpu.Device, time, logger);
        try
        {
            _setLayout = CreateSetLayout();
            _layout = CreateLayout();
            _module = CreateModule(shader);
            _pipeline = CreatePipeline(cache);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Whether there is one to draw into, since an earlier Frame.
    public bool Ready { get; private set; }

    // Whether there is one at all, which the next Frame may draw into.
    public bool Exists => _images is not null;

    // What the images take on the GPU, those waiting for the Frames in flight left out.
    public long Bytes => _images?.Bytes ?? 0;

    // For tests: how often they were made.
    internal int Made { get; private set; }

    // For tests: behaves as if the GPU had no memory left for the images.
    internal bool Refuse { get; set; }

    // Once a Frame, on the main thread, after ShadowMaps.Update: makes the images for these maps' layers from first on, keeps
    // them or lets them go.
    public void Update(ShadowMaps maps, int first, bool wanted)
    {
        _frames++;
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frames - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                Destroy(_retired[i].Images);
                _retired.RemoveAt(i);
            }
        }

        var now = _time.GetTimestamp();
        _wantedAt = wanted ? now : _wantedAt;
        if (_images is { } images && (images.Generation != maps.Generation || images.First != first || (!wanted && _time.GetElapsedTime(_wantedAt, now).TotalSeconds > KeepSeconds)))
        {
            _retired.Add((_frames, images));
            _images = null;
        }

        Ready = _images is not null;
        if (wanted && _images is null && !(_refused && _time.GetElapsedTime(_refusedAt, now).TotalSeconds <= KeepSeconds))
        {
            Create(maps, first, now);
        }
    }

    // Before drawing into them, in the shadows pass: every layer a depth attachment. A layer's cascade draws it whole first.
    [HotPath]
    public void ToDrawing(VkCommandBuffer commands)
    {
        if (!_drawing)
        {
            _drawing = true;
            Turn(
                commands, _images!.Fresh ? VkImageLayout.Undefined : VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.DepthAttachmentOptimal,
                VkPipelineStageFlags2.FragmentShaderBit, VkAccessFlags2.None,
                VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
                VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit);
            _images.Fresh = false;
        }
    }

    // After drawing into them, before their texels are drawn into the maps that are read.
    [HotPath]
    public void ToReading(VkCommandBuffer commands)
    {
        if (_drawing)
        {
            _drawing = false;
            Turn(
                commands, VkImageLayout.DepthAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentWriteBit,
                VkPipelineStageFlags2.FragmentShaderBit, VkAccessFlags2.ShaderSampledReadBit);
        }
    }

    // A cascade's layer's view, to draw what stands still into.
    public VkImageView Layer(int cascade) => _images!.Layers[cascade - _images.First];

    // A cascade's whole layer of the maps that are read into this image's, which is a depth attachment while those wait for receivers.
    [HotPath]
    public void Copy(VkCommandBuffer commands, int cascade, int size)
    {
        var depth = new VkRenderingAttachmentInfo
        {
            ImageView = Layer(cascade),
            ImageLayout = VkImageLayout.DepthAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.DontCare,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo { RenderArea = new VkRect2D { Extent = new VkExtent2D(size, size) }, LayerCount = 1, DepthAttachment = &depth };
        ref var table = ref _device.PInvoke;
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        Draw(commands, _images!.FromRead, cascade, size, [new int4(0, 0, size, size)]);
        table.vkCmdEndRendering.Invoke(commands);
    }

    // Pieces of a cascade's layer into the maps that are read, inside the rendering scope of its layer there. Leaves the
    // depth bias at none.
    [HotPath]
    public void DrawOver(VkCommandBuffer commands, int cascade, int size, ReadOnlySpan<int4> pieces) =>
        Draw(commands, _images!.FromStill, cascade - _images.First, size, pieces);

    public void Dispose()
    {
        foreach (var (_, images) in _retired)
        {
            Destroy(images);
        }

        _retired.Clear();
        if (_images is { } last)
        {
            Destroy(last);
            _images = null;
        }

        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _pipeline, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _module, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _setLayout, null);
    }

    [HotPath]
    private void Draw(VkCommandBuffer commands, VkDescriptorSet source, int layer, int size, ReadOnlySpan<int4> pieces)
    {
        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipeline);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &source, 0, null);
        var viewport = new VkViewport { Width = size, Height = size, MaxDepth = 1 };
        var scissor = new VkRect2D { Extent = new VkExtent2D(size, size) };
        table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
        table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
        table.vkCmdSetDepthBias.Invoke(commands, 0, 0, 0);
        foreach (var piece in pieces)
        {
            var push = new PiecePush { Piece = piece, Side = size, Layer = layer };
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(PiecePush), &push);
            table.vkCmdDraw.Invoke(commands, 6, 1, 0, 0);
        }
    }

    private void Turn(
        VkCommandBuffer commands, VkImageLayout from, VkImageLayout to, VkPipelineStageFlags2 before, VkAccessFlags2 written, VkPipelineStageFlags2 after, VkAccessFlags2 access)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = before,
            SrcAccessMask = written,
            DstStageMask = after,
            DstAccessMask = access,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _images!.Image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, LayerCount = _images.Layers.Length },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private void Create(ShadowMaps maps, int first, long now)
    {
        var layers = maps.Layers - first;
        var images = new Images(maps.Generation, first, layers);
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = ShadowMaps.Format,
            Extent = new VkExtent3D(maps.Size, maps.Size, 1),
            MipLevels = 1,
            ArrayLayers = layers,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };

        // Within the budget: a driver would sooner move other images out of the GPU's memory than say no. And memory of their own: the
        // allocator would open a shared block of 256 MB for them, and keep it when they are freed.
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.AutoPreferDevice,
            Flags = VmaAllocationCreateFlags.WithinBudgetBit | VmaAllocationCreateFlags.DedicatedMemoryBit,
        };
        var result = Refuse ? VkResult.ErrorOutOfDeviceMemory : _gpu.Allocator.CreateImage(info, allocation, out images.Image, out images.Memory, out images.Info);
        if (result != VkResult.Success)
        {
            if (!_refused)
            {
                LogRefused(_logger, layers, maps.Size, result);
            }

            (_refused, _refusedAt) = (true, now);
            return;
        }

        _refused = false;
        try
        {
            images.Array = View(images.Image, VkImageViewType._2DArray, 0, layers);
            for (var layer = 0; layer < layers; layer++)
            {
                images.Layers[layer] = View(images.Image, VkImageViewType._2D, layer, 1);
            }

            CreateSets(images, maps.All);
        }
        catch
        {
            Destroy(images);
            throw;
        }

        _images = images;
        _drawing = false;
        Made++;
    }

    private VkImageView View(VkImage image, VkImageViewType type, int first, int count) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = type,
            Format = ShadowMaps.Format,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, BaseArrayLayer = first, LayerCount = count },
        },
        null);

    // One set reads the maps that are read, the other these: both live as long as the images do.
    private void CreateSets(Images images, VkImageView read)
    {
        ref var table = ref _device.PInvoke;
        var poolSize = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = 2 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2, PoolSizeCount = 1, PoolSizes = &poolSize };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(_device.Handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        images.Pool = pool;
        var layouts = stackalloc VkDescriptorSetLayout[2] { _setLayout, _setLayout };
        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 2, SetLayouts = layouts };
        var sets = stackalloc VkDescriptorSet[2];
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(_device.Handle, &allocate, sets), "vkAllocateDescriptorSets");
        (images.FromRead, images.FromStill) = (sets[0], sets[1]);
        var infos = stackalloc VkDescriptorImageInfo[2];
        infos[0] = new VkDescriptorImageInfo { ImageView = read, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = new VkDescriptorImageInfo { ImageView = images.Array, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (var i = 0; i < 2; i++)
        {
            writes[i] = new VkWriteDescriptorSet { DstSet = sets[i], DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = infos + i };
        }

        table.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
    }

    private VkDescriptorSetLayout CreateSetLayout()
    {
        var binding = new VkDescriptorSetLayoutBinding { Binding = 0, DescriptorType = VkDescriptorType.SampledImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.FragmentBit };
        var info = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(_device.PInvoke.vkCreateDescriptorSetLayout.Invoke(_device.Handle, &info, null, &setLayout), "vkCreateDescriptorSetLayout");
        return setLayout;
    }

    private VkPipelineLayout CreateLayout()
    {
        var setLayout = _setLayout;
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(PiecePush) };
        var info = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(_device.PInvoke.vkCreatePipelineLayout.Invoke(_device.Handle, &info, null, &layout), "vkCreatePipelineLayout");
        return layout;
    }

    private VkShaderModule CreateModule(CompiledShader shader)
    {
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(_device.PInvoke.vkCreateShaderModule.Invoke(_device.Handle, &info, null, &module), "vkCreateShaderModule");
            return module;
        }
    }

    private VkPipeline CreatePipeline(VkPipelineCache cache)
    {
        fixed (byte* vertex = "stillVertex\0"u8)
        fixed (byte* fragment = "stillFragment\0"u8)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _module, Name = fragment };
            var input = new VkPipelineVertexInputStateCreateInfo();
            return ViewPass.CreateDepthOnlyPipeline(_gpu, cache, _layout, stages, 2, &input, VkCompareOp.Always);
        }
    }

    private void Destroy(Images images)
    {
        foreach (var layer in images.Layers)
        {
            if (!layer.IsNull())
            {
                _device.DestroyImageView(layer, null);
            }
        }

        if (!images.Array.IsNull())
        {
            _device.DestroyImageView(images.Array, null);
        }

        _device.PInvoke.vkDestroyDescriptorPool.Invoke(_device.Handle, images.Pool, null);
        _gpu.Allocator.DestroyImage(images.Image, images.Memory);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No GPU memory for Still Maps ({Layers} of {Size} x {Size}: {Result}); moving things redraw what stands around them in the sun's shadow maps")]
    private static partial void LogRefused(ILogger logger, int layers, int size, VkResult result);

    // still.slang's push constants, cbuffer Piece, which Slang rounds up to 16 bytes.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct PiecePush
    {
        public int4 Piece;
        public int Side;
        public int Layer;
    }

    // Of the maps of one generation, from a first layer of theirs on, with the sets that read them.
    private sealed class Images(int generation, int first, int layers)
    {
        public readonly int Generation = generation;
        public readonly int First = first;
        public readonly VkImageView[] Layers = new VkImageView[layers];
        public VkImage Image;
        public VmaAllocation Memory;
        public VmaAllocationInfo Info;
        public VkImageView Array;
        public VkDescriptorPool Pool;
        public VkDescriptorSet FromRead;
        public VkDescriptorSet FromStill;

        // Never drawn into.
        public bool Fresh = true;

        public long Bytes => (long)(ulong)Info.Size;
    }
}
