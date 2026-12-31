using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// A body's forest canopy (<see cref="Renderer.AddCanopy"/>): the crowns of its CPU Scatter, placed one Node at a time,
/// which shade the ground and whatever stands beneath them from the sky.
/// </summary>
/// <remarks>
/// Owned by the main thread. <see cref="Place"/> copies the crowns at once, so the chunk may be reused straight after.
/// The renderer splats the crowns within about 500 m of the first View's camera into a map seen from above and dims
/// the sky's light below their tops by their cover (docs/design/sky-ambient.md).
/// </remarks>
public sealed class CanopyLayer
{
    private readonly Canopy _owner;
    private readonly CanopyShape[] _shapes;
    private CanopyCrown[] _crowns = [];

    internal CanopyLayer(Canopy owner, UniversePosition centre, CanopyShape[] shapes)
    {
        _owner = owner;
        Centre = centre;
        _shapes = shapes;
    }

    /// <summary>The body's centre: chunk origins are offsets from it in its frame's axes.</summary>
    public UniversePosition Centre { get; }

    /// <summary>The Nodes whose crowns are placed.</summary>
    public int Nodes => _owner.NodeCount;

    internal bool Removed;

    /// <summary>Places a Node's crowns (<see cref="ScatterCanopy.Crowns"/>), replacing any it had.</summary>
    /// <param name="placed">A Node placed by <see cref="SurfaceScatter.Place"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="placed"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The layer was removed from the renderer.</exception>
    public void Place(ScatterChunk placed)
    {
        ArgumentNullException.ThrowIfNull(placed);
        if (Removed)
        {
            throw new InvalidOperationException("This canopy was removed from the renderer.");
        }

        var instances = placed.Instances.Length;
        if (_crowns.Length < instances)
        {
            _crowns = new CanopyCrown[Math.Max(instances, _crowns.Length * 2)];
        }

        var count = ScatterCanopy.Crowns(placed, _shapes, _crowns);
        _owner.Place(placed.Node, placed.Origin, _crowns.AsSpan(0, count));
    }

    // Places crowns as they are, for tests that need no Scatter: tops relative to origin, an offset from Centre.
    internal void PlaceCrowns(NodeId node, double3 origin, ReadOnlySpan<CanopyCrown> crowns) => _owner.Place(node, origin, crowns);

    /// <summary>Takes a Node's crowns away.</summary>
    /// <returns>Whether the Node had crowns placed.</returns>
    public bool Remove(NodeId node) => _owner.Remove(node);
}

// The canopy map's GPU side (engine/shaders/canopy.slang): each Node's crowns in a small buffer of their own, written
// once; a map of 512 x 512 texels of 2 m around a point that follows the first View's camera in whole texels, on the
// plane square to the body's radius through an anchor that moves when the camera strays 128 m from it. The map is
// redrawn, in the cull pass, only when its centre moves or the crowns change. Owned by the main thread.
internal sealed unsafe class Canopy : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/canopy.slang", "canopySplat", "canopyBlur");

    public const int Side = 512;
    public const double Texel = 2;

    // The texels over which the darkening fades out towards the map's edge.
    public const float EdgeTexels = 32;

    // The deepest cover canopy.slang stores: a transmittance of 1/1,000, below every measured stand's.
    public const float MaxDepth = 6.9f;

    // The least depth a crown's darkening builds over, in metres, so a crown placed without one keeps a soft top.
    public const float MinCrownDepth = 1f;

    // A crown in its Node's buffer: two float4s.
    private const int CrownBytes = 2 * 16;

    // The camera may stray this far from the anchor before the map's plane moves with it.
    private const double AnchorReach = 128;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkPipeline _splat;
    private readonly VkPipeline _blur;
    private readonly VkImage _map;
    private readonly VmaAllocation _mapMemory;
    private readonly Buffer _cover;
    private readonly Buffer _tops;
    private readonly Buffer _bases;
    private readonly Buffer[] _tables = new Buffer[Swapchain.FramesInFlight];
    private readonly Dictionary<NodeId, Node> _nodes = [];
    private readonly Stack<Node> _free = [];
    private readonly List<(long Frame, Node Node)> _retired = [];
    private Node[] _inRange = [];
    private long _frames;
    private long _version;
    private long _drawnVersion = -1;
    private double3 _anchor;
    private bool _anchored;
    private double3 _centre;
    private double3 _drawnCentre;
    private double3 _east;
    private double3 _north;
    private double3 _up;
    private bool _fresh = true;
    private bool _redraw;

    public Canopy(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's canopy shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"canopy.slang's push constants take {shader.Layout.PushConstantBytes} bytes and Canopy.Push {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        var binding = new VkDescriptorSetLayoutBinding
        {
            Binding = 0, DescriptorType = VkDescriptorType.StorageImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
        };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 1 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
        VkDescriptorSet set;
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
        _set = set;

        var imageInfo = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R16G16B16A16SFloat,
            Extent = new VkExtent3D(Side, Side, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        GpuDevice.Check(gpu.Allocator.CreateImage(imageInfo, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out var image, out var memory, out _), "vmaCreateImage");
        _map = image;
        _mapMemory = memory;
        Map = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = VkFormat.R16G16B16A16SFloat,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        var storage = new VkDescriptorImageInfo { ImageView = Map, ImageLayout = VkImageLayout.General };
        var write = new VkWriteDescriptorSet { DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = &storage };
        table.vkUpdateDescriptorSets.Invoke(handle, 1, &write, 0, null);

        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        Sampler = sampler;

        _cover = CreateBuffer(Side * Side * sizeof(uint), host: false);
        _tops = CreateBuffer(Side * Side * sizeof(uint), host: false);
        _bases = CreateBuffer(Side * Side * sizeof(uint), host: false);
        _splat = CreatePipeline(cache, "canopySplat\0"u8);
        _blur = CreatePipeline(cache, "canopyBlur\0"u8);
    }

    // The map the receivers' set names, in GENERAL, and its linear sampler.
    public VkImageView Map { get; }

    public VkSampler Sampler { get; }

    // The layer placing crowns, while there is one.
    public CanopyLayer? Layer { get; set; }

    public int NodeCount => _nodes.Count;

    // Whether the map holds a drawing of the crowns, which the receivers read.
    public bool Drawn { get; private set; }

    // The centre and axes of the map this Frame draws, in the layer's frame from the body's centre, for the Views' rows.
    public (double3 Centre, double3 East, double3 North, double3 Up) Frame => (_centre, _east, _north, _up);

    public void Place(NodeId node, double3 origin, ReadOnlySpan<CanopyCrown> crowns)
    {
        Remove(node);
        var entry = _free.TryPop(out var reused) ? reused : new Node();
        if (entry.Capacity < crowns.Length)
        {
            entry.Release(_gpu);
            entry.Buffer = CreateBuffer(Math.Max(crowns.Length, 64) * CrownBytes, host: true);
            entry.Capacity = Math.Max(crowns.Length, 64);
        }

        // Per crown two float4s, as canopy.slang reads them: its top and radius, then the optical depth of its full cover
        // and its depth below the top in metres.
        var target = (float4*)entry.Buffer.Mapped;
        for (var i = 0; i < crowns.Length; i++)
        {
            var c = crowns[i];
            target[2 * i] = new float4(c.Top, c.Radius);
            target[(2 * i) + 1] = new float4(DepthOf(c.Transmittance), c.Depth > MinCrownDepth ? c.Depth : MinCrownDepth, 0, 0);
        }

        // A Node without trees keeps no buffer: a new entry has none to flush, and its record reads no crowns.
        if (crowns.Length > 0)
        {
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(entry.Buffer.Memory, default, (Brutal.ByteSize)(crowns.Length * CrownBytes)), "vmaFlushAllocation");
        }

        entry.Origin = origin;
        entry.Count = crowns.Length;
        _nodes[node] = entry;
        _version++;
    }

    public bool Remove(NodeId node)
    {
        if (!_nodes.Remove(node, out var entry))
        {
            return false;
        }

        // Frames in flight may still splat it.
        _retired.Add((_frames, entry));
        _version++;
        return true;
    }

    public void RemoveAll()
    {
        foreach (var entry in _nodes.Values)
        {
            _retired.Add((_frames, entry));
        }

        _nodes.Clear();
        _version++;
        Drawn = false;
        _anchored = false;
    }

    // Once a Frame on the main thread, before recording: the map's centre for the first View's camera at point, from
    // the body's centre in the layer's frame. A new centre or new crowns ask the cull pass to redraw.
    [HotPath]
    public void Prepare(double3 point)
    {
        _frames++;
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frames - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                _free.Push(_retired[i].Node);
                _retired.RemoveAt(i);
            }
        }

        var radius = Math.Sqrt(Dot(point, point));
        if (radius <= 0 || _nodes.Count == 0)
        {
            _redraw = false;
            Drawn = false;
            return;
        }

        if (!_anchored || Length(point - _anchor) > AnchorReach)
        {
            _up = point * (1 / radius);
            var side = Math.Abs(_up.Y) < 0.9 ? double3.UnitY : double3.UnitX;
            _east = Normalize(Cross(side, _up));
            _north = Cross(_up, _east);
            _anchor = point;
            _anchored = true;
        }

        // The centre on the anchor's plane, in whole texels from it, so a redraw lines up with the last.
        var offset = point - _anchor;
        var x = Math.Round(Dot(offset, _east) / Texel) * Texel;
        var y = Math.Round(Dot(offset, _north) / Texel) * Texel;
        _centre = _anchor + (_east * x) + (_north * y);
        _redraw = !Drawn || _version != _drawnVersion || _centre != _drawnCentre;
    }

    // In the cull pass, before the Views pass: the map's first barrier, then a redraw if Prepare asked for one.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        ref var table = ref _device.PInvoke;
        if (_fresh)
        {
            var toGeneral = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.None,
                DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
                DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
                OldLayout = VkImageLayout.Undefined,
                NewLayout = VkImageLayout.General,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = _map,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            };
            var first = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toGeneral };
            table.vkCmdPipelineBarrier2.Invoke(commands, &first);
            _fresh = false;
        }

        if (!_redraw)
        {
            return;
        }

        // The Nodes whose crowns may reach the map: within its half-diagonal plus a Node's.
        var reach = (Side * Texel * 0.75) + 200;
        var count = 0;
        if (_inRange.Length < _nodes.Count)
        {
            GrowRange();
        }

        foreach (var node in _nodes.Values)
        {
            if (Length(node.Origin - _centre) <= reach)
            {
                _inRange[count++] = node;
            }
        }

        ref var ring = ref _tables[slot];
        // With no Node in range the slot's first redraw still needs a table to flush and bind.
        if (ring.Handle.IsNull() || ring.Bytes < count * sizeof(NodeRecord))
        {
            // The slot's previous Frame has finished, so its table is free.
            if (!ring.Handle.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Handle, ring.Memory);
            }

            ring = CreateBuffer(Math.Max(count, 64) * 2 * sizeof(NodeRecord), host: true);
        }

        var records = (NodeRecord*)ring.Mapped;
        for (var i = 0; i < count; i++)
        {
            var node = _inRange[i];
            var offset = node.Origin - _centre;
            records[i] = new NodeRecord
            {
                Crowns = node.Buffer.Address,
                Count = (uint)node.Count,
                Offset = new float4((float)offset.X, (float)offset.Y, (float)offset.Z, 0),
            };
            _gpu.CheckAddresses(records[i]);
        }

        Array.Clear(_inRange, 0, count);
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)Math.Max(count * sizeof(NodeRecord), 1)), "vmaFlushAllocation");

        // The last Frame's receivers may still read the map; the buffers start at 0.
        var waits = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageReadBit,
            DstStageMask = VkPipelineStageFlags2.ClearBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &waits };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        table.vkCmdFillBuffer.Invoke(commands, _cover.Handle, default, (Brutal.ByteSize64)(Side * Side * sizeof(uint)), 0);
        table.vkCmdFillBuffer.Invoke(commands, _tops.Handle, default, (Brutal.ByteSize64)(Side * Side * sizeof(uint)), 0);
        table.vkCmdFillBuffer.Invoke(commands, _bases.Handle, default, (Brutal.ByteSize64)(Side * Side * sizeof(uint)), 0);
        var filled = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &filled };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var push = new Push
        {
            Nodes = ring.Address,
            Cover = _cover.Address,
            Tops = _tops.Address,
            Bases = _bases.Address,
            East = Narrow(_east, Texel),
            North = Narrow(_north, Side),
            Up = Narrow(_up, 0),
        };
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        if (count > 0)
        {
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _splat);
            table.vkCmdDispatch.Invoke(commands, count, 1, 1);
        }

        var splatted = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &splatted };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _blur);
        table.vkCmdDispatch.Invoke(commands, Side / 8, Side / 8, 1);
        var blurred = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &blurred };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _drawnVersion = _version;
        _drawnCentre = _centre;
        Drawn = true;
        _redraw = false;
    }

    public void Dispose()
    {
        foreach (var node in _nodes.Values)
        {
            node.Release(_gpu);
        }

        foreach (var (_, node) in _retired)
        {
            node.Release(_gpu);
        }

        foreach (var node in _free)
        {
            node.Release(_gpu);
        }

        foreach (var ring in _tables)
        {
            if (!ring.Handle.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Handle, ring.Memory);
            }
        }

        _gpu.Allocator.DestroyBuffer(_cover.Handle, _cover.Memory);
        _gpu.Allocator.DestroyBuffer(_tops.Handle, _tops.Memory);
        _gpu.Allocator.DestroyBuffer(_bases.Handle, _bases.Memory);
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        _device.DestroyImageView(Map, null);
        _gpu.Allocator.DestroyImage(_map, _mapMemory);
        table.vkDestroySampler.Invoke(handle, Sampler, null);
        table.vkDestroyPipeline.Invoke(handle, _splat, null);
        table.vkDestroyPipeline.Invoke(handle, _blur, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    private void GrowRange() => _inRange = new Node[Math.Max(_nodes.Count, _inRange.Length * 2)];

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));

    private static double3 Normalize(double3 a) => a * (1 / Length(a));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static float4 Narrow(double3 v, double w) => new((float)v.X, (float)v.Y, (float)v.Z, (float)w);

    private Buffer CreateBuffer(int bytes, bool host)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = host ? VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit : default,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private VkPipeline CreatePipeline(VkPipelineCache cache, ReadOnlySpan<byte> entry)
    {
        fixed (byte* name = entry)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    private readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, ulong address, int bytes)
    {
        public readonly VkBuffer Handle = handle;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly ulong Address = address;
        public readonly int Bytes = bytes;
    }

    // One Node's crowns on the GPU.
    private sealed class Node
    {
        public Buffer Buffer;
        public int Capacity;
        public int Count;
        public double3 Origin;

        public void Release(GpuDevice gpu)
        {
            if (!Buffer.Handle.IsNull())
            {
                gpu.Allocator.DestroyBuffer(Buffer.Handle, Buffer.Memory);
            }

            Buffer = default;
            Capacity = 0;
        }
    }

    // The optical depth of a crown's full cover, -ln T, within 0 and MaxDepth (NaN and T at or below 0 the most); the
    // splat keeps each texel's deepest, and the blur averages the light it lets through.
    internal static float DepthOf(float transmittance) => transmittance >= 1 ? 0 : transmittance > 0 ? Math.Min(-MathF.Log(transmittance), MaxDepth) : MaxDepth;

    // canopy.slang's CanopyNode.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeRecord : IAddressRecord
    {
        public ulong Crowns;
        public uint Count;
        public uint Pad;
        public float4 Offset;

        public readonly string? NullAddress =>
            Crowns == 0 ? nameof(Crowns) : null;
    }

    // canopy.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong Nodes;
        public ulong Cover;
        public ulong Tops;
        public ulong Bases;
        public float4 East;
        public float4 North;
        public float4 Up;

        public readonly string? NullAddress =>
            Nodes == 0 ? nameof(Nodes) :
            Cover == 0 ? nameof(Cover) :
            Tops == 0 ? nameof(Tops) :
            Bases == 0 ? nameof(Bases) : null;
    }
}
