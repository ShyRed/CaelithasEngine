using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Ui;

// The UI pass (engine/shaders/ui.slang): asks its IUiSource to build the Frame's UI and records what it gets straight
// into the Frame's command buffer. Texture copies come first, outside rendering, with their own barriers (the textures
// are not graph resources); then one dynamic-rendering scope clears the UI target to transparent and draws every list.
// Vertices and indices go into persistently mapped buffers, one pair per frame slot, grown by doubling. Textures are
// bindless: an index into one update-after-bind array of combined image samplers. Owned by the main thread; recording
// allocates nothing once the buffers have grown.
internal sealed unsafe class UiPass : IUiRecorder, IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/ui.slang", "vertexMain", "fragmentMain");

    // Bindless slots; index 0 stays unbound so that 0 means "no texture", as ImGui's invalid id does.
    public const int TextureCapacity = 1024;

    private const int MinimumBufferBytes = 64 * 1024;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly IUiSource _source;
    private readonly VkShaderModule _module;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkPipeline _pipeline;
    private readonly HostBuffer[] _vertices = new HostBuffer[Swapchain.FramesInFlight];
    private readonly HostBuffer[] _indices = new HostBuffer[Swapchain.FramesInFlight];
    private readonly HostBuffer[] _staging = new HostBuffer[Swapchain.FramesInFlight];
    private readonly List<HostBuffer>[] _retired = new List<HostBuffer>[Swapchain.FramesInFlight];
    private readonly Texture[] _textures = new Texture[TextureCapacity];
    private readonly Stack<int> _freeSlots = new(TextureCapacity);
    private readonly Queue<(int Slot, long Frame)> _dying = new(TextureCapacity);

    // The Frame being recorded.
    private VkCommandBuffer _commands;
    private int _slot;
    private long _frame;
    private int2 _targetSize;
    private VkImageView _view;
    private bool _began;
    private int _stagingUsed;
    private int _vertexCapacity;
    private int _indexCapacity;
    private int _vertexCursor;
    private int _indexCursor;
    private int _listVertexBase;
    private int _listIndexBase;
    private int _boundTexture;
    private bool _disposed;

    public UiPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource target, IUiSource source)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's UI shader failed to compile:\n{shader.Diagnostics}");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _source = source;
        Target = target;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        for (var i = 0; i < Swapchain.FramesInFlight; i++)
        {
            _retired[i] = [];
        }

        for (var i = TextureCapacity - 1; i >= 1; i--)
        {
            _freeSlots.Push(i);
        }

        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        // Bilinear, as Dear ImGui's backends must sample (BACKENDS.md).
        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _sampler = sampler;

        var bindingFlags = VkDescriptorBindingFlags.PartiallyBoundBit | VkDescriptorBindingFlags.UpdateAfterBindBit;
        var flagsInfo = new VkDescriptorSetLayoutBindingFlagsCreateInfo { BindingCount = 1, BindingFlags = &bindingFlags };
        var binding = new VkDescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            DescriptorCount = TextureCapacity,
            StageFlags = VkShaderStageFlags.FragmentBit,
        };
        var setInfo = new VkDescriptorSetLayoutCreateInfo
        {
            Next = &flagsInfo,
            Flags = VkDescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit,
            BindingCount = 1,
            Bindings = &binding,
        };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var range = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            Size = (Brutal.ByteSize32)sizeof(Constants),
        };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = TextureCapacity };
        var poolInfo = new VkDescriptorPoolCreateInfo
        {
            Flags = VkDescriptorPoolCreateFlags.UpdateAfterBindBit, MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size,
        };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
        VkDescriptorSet set;
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
        _set = set;
        _pipeline = CreatePipeline(cache);
    }

    public GraphResource Target { get; }

    // How many textures are alive, for tests and the Debug View.
    public int TextureCount => TextureCapacity - 1 - _freeSlots.Count - _dying.Count;

    // Records the pass: the PassRecorder the graph calls, with this pass as the state.
    public static void Record(in PassContext pass) => ((UiPass)pass.State!).RecordInto(pass);

    [HotPath]
    public int CreateTexture(int width, int height)
    {
        ThrowIfDrawing(nameof(CreateTexture));
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), new int2(width, height), "A UI texture needs a positive width and height.");
        }

        if (_freeSlots.Count == 0)
        {
            throw new InvalidOperationException(
                $"The UI uses all {TextureCapacity - 1} bindless texture slots. Destroy textures it no longer draws.");
        }

        var slot = _freeSlots.Pop();
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R8G8B8A8UNorm,
            Extent = new VkExtent3D(width, height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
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
                Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        _textures[slot] = new Texture(image, view, memory, new int2(width, height), IsAlive: true, HasContent: false);

        var imageInfo = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = view, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        var write = new VkWriteDescriptorSet
        {
            DstSet = _set,
            DstBinding = 0,
            DstArrayElement = slot,
            DescriptorCount = 1,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            ImageInfo = &imageInfo,
        };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, &write, 0, null);
        return slot;
    }

    [HotPath]
    public void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels, int pitch)
    {
        ThrowIfDrawing(nameof(UpdateTexture));
        ref var target = ref Live(texture);
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > target.Size.X || y + height > target.Size.Y)
        {
            throw new ArgumentOutOfRangeException(
                nameof(x), new int4(x, y, width, height), $"The rectangle must lie inside texture {texture} of {target.Size.X} by {target.Size.Y} texels.");
        }

        var row = width * 4;
        if (pitch < row || pixels.Length < (pitch * (height - 1)) + row)
        {
            throw new ArgumentException($"{height} rows of {row} bytes at a pitch of {pitch} need more than the {pixels.Length} bytes given.", nameof(pixels));
        }

        var bytes = row * height;
        var offset = Stage(bytes);
        var destination = _staging[_slot].Mapped + offset;
        for (var r = 0; r < height; r++)
        {
            pixels.Slice(r * pitch, row).CopyTo(new Span<byte>(destination + (r * row), row));
        }

        // Earlier Frames may still sample the old texels (write after read), and an earlier copy this Frame wrote them.
        var toTransfer = new VkImageMemoryBarrier2
        {
            SrcStageMask = target.HasContent ? VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.CopyBit : VkPipelineStageFlags2.None,
            SrcAccessMask = target.HasContent ? VkAccessFlags2.TransferWriteBit : VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = target.HasContent ? VkImageLayout.ShaderReadOnlyOptimal : VkImageLayout.Undefined,
            NewLayout = VkImageLayout.TransferDstOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = target.Image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        Barrier(toTransfer);

        var region = new VkBufferImageCopy
        {
            BufferOffset = (Brutal.ByteSize64)offset,
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
            ImageOffset = new VkOffset3D { X = x, Y = y },
            ImageExtent = new VkExtent3D(width, height, 1),
        };
        _device.PInvoke.vkCmdCopyBufferToImage.Invoke(_commands, _staging[_slot].Buffer, target.Image, VkImageLayout.TransferDstOptimal, 1, &region);

        Barrier(toTransfer with
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.TransferDstOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
        });
        target = target with { HasContent = true };
    }

    [HotPath]
    public void DestroyTexture(int texture)
    {
        ThrowIfDrawing(nameof(DestroyTexture));
        ref var target = ref Live(texture);
        target = target with { IsAlive = false };

        // Frames up to this one may still sample it; the slot comes back once they are all done.
        _dying.Enqueue((texture, _frame));
    }

    [HotPath]
    public void Begin(float2 displayPosition, float2 displaySize, int vertexCount, int indexCount)
    {
        ThrowIfDrawing(nameof(Begin));
        ArgumentOutOfRangeException.ThrowIfNegative(vertexCount);
        ArgumentOutOfRangeException.ThrowIfNegative(indexCount);
        EnsureCapacity(_vertices, vertexCount * sizeof(UiVertex), VkBufferUsageFlags.VertexBufferBit);
        EnsureCapacity(_indices, indexCount * sizeof(ushort), VkBufferUsageFlags.IndexBufferBit);
        _vertexCapacity = vertexCount;
        _indexCapacity = indexCount;
        BeginRendering();

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(_commands, VkPipelineBindPoint.Graphics, _pipeline);
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(_commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        var vertexBuffer = _vertices[_slot].Buffer;
        var zero = default(Brutal.ByteSize64);
        table.vkCmdBindVertexBuffers.Invoke(_commands, 0, 1, &vertexBuffer, &zero);
        table.vkCmdBindIndexBuffer.Invoke(_commands, _indices[_slot].Buffer, zero, VkIndexType.UInt16);

        var scale = new float2(
            displaySize.X > 0 ? 2f / displaySize.X : 0f,
            displaySize.Y > 0 ? 2f / displaySize.Y : 0f);
        var constants = new Constants
        {
            Scale = scale,
            Translate = new float2(-1f - (displayPosition.X * scale.X), -1f - (displayPosition.Y * scale.Y)),
        };
        table.vkCmdPushConstants.Invoke(
            _commands, _layout, VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Constants), &constants);
        _boundTexture = 0;
    }

    [HotPath]
    public void AddList(ReadOnlySpan<UiVertex> vertices, ReadOnlySpan<ushort> indices)
    {
        if (!_began || _vertexCursor + vertices.Length > _vertexCapacity || _indexCursor + indices.Length > _indexCapacity)
        {
            throw new InvalidOperationException(
                $"Call Begin with the total counts before AddList; this list overruns the {_vertexCapacity} vertices and {_indexCapacity} indices Begin declared.");
        }

        vertices.CopyTo(new Span<UiVertex>((UiVertex*)_vertices[_slot].Mapped + _vertexCursor, vertices.Length));
        indices.CopyTo(new Span<ushort>((ushort*)_indices[_slot].Mapped + _indexCursor, indices.Length));
        _listVertexBase = _vertexCursor;
        _listIndexBase = _indexCursor;
        _vertexCursor += vertices.Length;
        _indexCursor += indices.Length;
    }

    [HotPath]
    public void Draw(in UiDrawCommand command)
    {
        if (!_began)
        {
            throw new InvalidOperationException("Call Begin and AddList before Draw.");
        }

        Live(command.Texture);

        // A texture created but never uploaded is still in UNDEFINED layout, which its descriptor does not promise.
        if (command.IndexCount <= 0 || !_textures[command.Texture].HasContent)
        {
            return;
        }

        // Clamped to the target: Vulkan rejects negative offsets, and a resize can leave the UI a Frame behind.
        var x0 = Math.Max(command.ScissorOffset.X, 0);
        var y0 = Math.Max(command.ScissorOffset.Y, 0);
        var x1 = Math.Min(command.ScissorOffset.X + command.ScissorSize.X, _targetSize.X);
        var y1 = Math.Min(command.ScissorOffset.Y + command.ScissorSize.Y, _targetSize.Y);
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        if (command.Texture != _boundTexture)
        {
            var texture = (uint)command.Texture;
            table.vkCmdPushConstants.Invoke(
                _commands, _layout, VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, Constants.TextureOffset, sizeof(uint), &texture);
            _boundTexture = command.Texture;
        }

        var scissor = new VkRect2D { Offset = new VkOffset2D { X = x0, Y = y0 }, Extent = new VkExtent2D(x1 - x0, y1 - y0) };
        table.vkCmdSetScissor.Invoke(_commands, 0, 1, &scissor);
        table.vkCmdDrawIndexed.Invoke(_commands, command.IndexCount, 1, _listIndexBase + command.IndexOffset, _listVertexBase + command.VertexOffset, 0);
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
        for (var i = 1; i < TextureCapacity; i++)
        {
            if (!_textures[i].Image.IsNull())
            {
                Free(i);
            }
        }

        for (var i = 0; i < Swapchain.FramesInFlight; i++)
        {
            Destroy(_vertices[i]);
            Destroy(_indices[i]);
            Destroy(_staging[i]);
            foreach (var buffer in _retired[i])
            {
                Destroy(buffer);
            }
        }

        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _sampler, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        _commands = pass.Commands;
        _slot = pass.Slot;
        _targetSize = pass.Images.Size(Target);
        _view = pass.Images.View(Target);
        _frame++;
        StartSlot();

        _source.Build(this);
        if (!_began)
        {
            // Nothing drawn: the UI target is still written, transparent, because the final pass reads it.
            BeginRendering();
        }

        _device.PInvoke.vkCmdEndRendering.Invoke(_commands);
        _began = false;
        Flush(_vertices[_slot], _vertexCursor * sizeof(UiVertex));
        Flush(_indices[_slot], _indexCursor * sizeof(ushort));
        Flush(_staging[_slot], _stagingUsed);
    }

    // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffers are free again.
    private void StartSlot()
    {
        var retired = _retired[_slot];
        for (var i = 0; i < retired.Count; i++)
        {
            Destroy(retired[i]);
        }

        retired.Clear();
        while (_dying.Count > 0 && _frame - _dying.Peek().Frame > Swapchain.FramesInFlight)
        {
            var (slot, _) = _dying.Dequeue();
            Free(slot);
            _freeSlots.Push(slot);
        }

        _stagingUsed = 0;
        _vertexCursor = 0;
        _indexCursor = 0;
        _vertexCapacity = 0;
        _indexCapacity = 0;
    }

    private void BeginRendering()
    {
        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = _view,
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var area = new VkRect2D { Extent = new VkExtent2D(_targetSize.X, _targetSize.Y) };
        var rendering = new VkRenderingInfo { RenderArea = area, LayerCount = 1, ColorAttachmentCount = 1, ColorAttachments = &attachment };
        ref var table = ref _device.PInvoke;
        table.vkCmdBeginRendering.Invoke(_commands, &rendering);
        var viewport = new VkViewport { Width = _targetSize.X, Height = _targetSize.Y, MaxDepth = 1 };
        table.vkCmdSetViewport.Invoke(_commands, 0, 1, &viewport);
        _began = true;
    }

    private ref Texture Live(int texture)
    {
        if ((uint)texture >= TextureCapacity || !_textures[texture].IsAlive)
        {
            throw new ArgumentOutOfRangeException(nameof(texture), texture, "Not a live UI texture: use an index CreateTexture returned and has not destroyed.");
        }

        return ref _textures[texture];
    }

    private void ThrowIfDrawing(string call)
    {
        if (_began)
        {
            throw new InvalidOperationException($"{call} must come before Begin: texture changes are copied before the UI draws.");
        }
    }

    private void Barrier(in VkImageMemoryBarrier2 barrier)
    {
        fixed (VkImageMemoryBarrier2* pointer = &barrier)
        {
            var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = pointer };
            _device.PInvoke.vkCmdPipelineBarrier2.Invoke(_commands, &dependency);
        }
    }

    // Reserves staging bytes for a copy this Frame. Growing retires the old buffer: earlier copies still read it.
    private int Stage(int bytes)
    {
        var offset = (_stagingUsed + 15) & ~15;
        if (offset + bytes > _staging[_slot].Bytes)
        {
            if (!_staging[_slot].Buffer.IsNull())
            {
                Flush(_staging[_slot], _stagingUsed);
                _retired[_slot].Add(_staging[_slot]);
            }

            _staging[_slot] = CreateBuffer(Grown(_staging[_slot].Bytes, bytes), VkBufferUsageFlags.TransferSrcBit);
            offset = 0;
        }

        _stagingUsed = offset + bytes;
        return offset;
    }

    // Only before this Frame's first write into the slot's buffer, so the old one holds nothing still needed.
    private void EnsureCapacity(HostBuffer[] buffers, int bytes, VkBufferUsageFlags usage)
    {
        if (bytes <= buffers[_slot].Bytes && !buffers[_slot].Buffer.IsNull())
        {
            return;
        }

        Destroy(buffers[_slot]);
        buffers[_slot] = CreateBuffer(Grown(buffers[_slot].Bytes, bytes), usage);
    }

    private static int Grown(int current, int needed)
    {
        var size = Math.Max(current, MinimumBufferBytes);
        while (size < needed)
        {
            size *= 2;
        }

        return size;
    }

    private HostBuffer CreateBuffer(int bytes, VkBufferUsageFlags usage)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = usage, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new HostBuffer(buffer, memory, (byte*)allocated.PMappedData, bytes);
    }

    private void Flush(in HostBuffer buffer, int bytes)
    {
        if (bytes > 0)
        {
            // A no-op on coherent memory, which is what host-visible memory is on most desktop GPUs.
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(buffer.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        }
    }

    private void Destroy(in HostBuffer buffer)
    {
        if (!buffer.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(buffer.Buffer, buffer.Memory);
        }
    }

    private void Free(int slot)
    {
        ref var texture = ref _textures[slot];
        _device.DestroyImageView(texture.View, null);
        _gpu.Allocator.DestroyImage(texture.Image, texture.Memory);
        texture = default;
    }

    private VkPipeline CreatePipeline(VkPipelineCache cache)
    {
        var vertexName = "vertexMain\0"u8;
        var fragmentName = "fragmentMain\0"u8;
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _module, Name = fragment };
            var vertexBinding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)sizeof(UiVertex), InputRate = VkVertexInputRate.Vertex };
            var attributes = stackalloc VkVertexInputAttributeDescription[3];
            attributes[0] = new VkVertexInputAttributeDescription { Location = 0, Binding = 0, Format = VkFormat.R32G32SFloat, Offset = (Brutal.ByteSize32)0 };
            attributes[1] = new VkVertexInputAttributeDescription { Location = 1, Binding = 0, Format = VkFormat.R32G32SFloat, Offset = (Brutal.ByteSize32)8 };
            attributes[2] = new VkVertexInputAttributeDescription { Location = 2, Binding = 0, Format = VkFormat.R8G8B8A8UNorm, Offset = (Brutal.ByteSize32)16 };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &vertexBinding,
                VertexAttributeDescriptionCount = 3,
                VertexAttributeDescriptions = attributes,
            };
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill, CullMode = VkCullModeFlags.None, FrontFace = VkFrontFace.CounterClockwise, LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };

            // Premultiplied "over" for colour and alpha, so the target's alpha is coverage for the final pass.
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = VkBlendFactor.One,
                DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = VkBlendOp.Add,
                SrcAlphaBlendFactor = VkBlendFactor.One,
                DstAlphaBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = VkBlendOp.Add,
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var format = VkFormat.R8G8B8A8UNorm;
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &format };
            var info = new VkGraphicsPipelineCreateInfo
            {
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInputState = &vertexInput,
                InputAssemblyState = &assembly,
                ViewportState = &viewport,
                RasterizationState = &raster,
                MultisampleState = &multisample,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    // The shader's push constants (ui.slang, cbuffer Ui).
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public const int TextureOffset = 16;

        public float2 Scale;
        public float2 Translate;
        public uint Texture;
    }

    private readonly struct HostBuffer(VkBuffer buffer, VmaAllocation memory, byte* mapped, int bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public int Bytes { get; } = bytes;
    }

    private readonly record struct Texture(VkImage Image, VkImageView View, VmaAllocation Memory, int2 Size, bool IsAlive, bool HasContent);
}
