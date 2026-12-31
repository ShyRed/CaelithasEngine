using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// The Ground Cover map: every drawn Node's Grass Field splatted from above into a square of <see cref="Side"/> texels
/// of <see cref="Texel"/> m around the first View's camera, which terrain.slang reads for the sward's colour and cover
/// under and past the blades, and the litter that shows (docs/design/ground-cover.md).
/// </summary>
/// <remarks>
/// Owned by the main thread. The map lies on the plane square to the body's radius at an anchor, kept until the camera
/// strays <see cref="AnchorReach"/> from it, and its centre moves by whole steps of <see cref="CentreStep"/> texels on that plane, so a texel's ground
/// never moves while the camera walks. Its images hold it toroidally: a texel lies at its place on the anchor's lattice
/// modulo <see cref="Side"/>, so a move of the centre redraws only the band that enters (<see cref="BandsOf"/>), and a
/// Node that arrives, grows in or leaves only the box of texels it falls on, one a Frame. A new
/// anchor draws into the other of two layers, and the receivers crossfade to it over <see cref="FadeSeconds"/>.
/// ground-cover.slang draws it; <see cref="Twin"/> is its CPU mirror.
/// </remarks>
internal sealed unsafe class GroundCover : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/ground-cover.slang", "groundCoverSplat", "groundCoverResolve", "groundCoverClear");

    public const int Side = 512;
    public const double Texel = 0.5;

    // The texels over which the map fades out towards its edge, into the terrain's own sward.
    public const float EdgeTexels = 32;

    // Mips down to 32 texels a side, for grazing views far off.
    public const int Levels = 5;

    // The camera may stray this far from the anchor before the map's plane moves with it; tests set it smaller.
    public const double DefaultAnchorReach = 1_000;

    // The map's centre moves in steps of this many texels (4 m), redrawing the band that enters; a whole redraw cost
    // about 0.43 ms on a laptop RTX 3070 (115 W), so a step of one texel redrew it every 0.5 m walked (N6c-1's hold).
    // Its 32-texel fade hides a step's shift of its edge.
    public const int CentreStep = 8;

    // A Node's arrival, which weights its share of the map, in steps: each step redraws its footprint.
    public const int ArrivalSteps = 4;

    // Changed Nodes' footprints wait their turn, one a Frame; with more than this many on the map, one whole redraw is
    // cheaper than theirs, and the map never lags its Nodes by more than twice as many Frames.
    public const int MaxWaiting = 4;

    // The footprints worked out a Frame after a new anchor, which leaves every drawn Node's to find again.
    private const int FootprintsPerFrame = 4;

    // A new anchor's map fades in over this long.
    public const double FadeSeconds = 0.5;

    // ground-cover.slang's sums: eight planes of Side squared.
    public const int Planes = 8;
    public const float ColourScale = 65536;
    public const float WeightScale = 256;

    private const int FieldSide = GrassField.Side;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private TimeProvider _time = TimeProvider.System;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[2];
    private readonly VkPipeline _splat;
    private readonly VkPipeline _resolve;
    private readonly VkPipeline _clear;
    private readonly VkImage _sward;
    private readonly VmaAllocation _swardMemory;
    private readonly VkImage _ground;
    private readonly VmaAllocation _groundMemory;
    private readonly VkImageView[] _storage = new VkImageView[4];
    private readonly Buffer _sums;
    private readonly Buffer[] _tables = new Buffer[Swapchain.FramesInFlight];
    private CoverNode[] _records = [];
    private CoverNode[] _last = [];
    private int _count;

    // Footprints whose Nodes changed since they were drawn, on the anchor's lattice, oldest first.
    private readonly List<int4> _waiting = new(2 * GrassLayer.MaxNodes);
    private bool _nodesChanged;
    private bool _bandLast;
    private GrassLayer? _grass;
    private double3 _anchor;
    private bool _anchored;
    private double3 _centre;
    private float _flowerRho = 750;
    private double3 _drawnCentre;
    private int2 _shift;
    private long _anchors;
    private int2 _drawnShift;
    private bool _whole;
    private double3 _east;
    private double3 _north;
    private double3 _up;
    private int _layer;
    private MapFrame _previous;
    private long _fadeStart;
    private bool _fading;
    private bool _fresh = true;
    private bool _redraw;
    private bool _drawnOnce;
    private Buffer _probe;

    public GroundCover(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's ground cover shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"ground-cover.slang's push constants take {shader.Layout.PushConstantBytes} bytes and GroundCover.Push {sizeof(Push)}: make the two layouts match.");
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

        var bindings = stackalloc VkDescriptorSetLayoutBinding[2];
        for (var b = 0; b < 2; b++)
        {
            bindings[b] = new VkDescriptorSetLayoutBinding
            {
                Binding = b, DescriptorType = VkDescriptorType.StorageImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 2, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 4 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        (_sward, _swardMemory) = CreateMap();
        (_ground, _groundMemory) = CreateMap();
        Sward = CreateView(_sward, VkImageViewType._2DArray, 0, Levels, 0, 2);
        Ground = CreateView(_ground, VkImageViewType._2DArray, 0, Levels, 0, 2);
        var infos = stackalloc VkDescriptorImageInfo[2];
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (var l = 0; l < 2; l++)
        {
            _storage[2 * l] = CreateView(_sward, VkImageViewType._2D, 0, 1, l, 1);
            _storage[(2 * l) + 1] = CreateView(_ground, VkImageViewType._2D, 0, 1, l, 1);
            var layouts = setLayout;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &layouts };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _sets[l] = set;
            infos[0] = new VkDescriptorImageInfo { ImageView = _storage[2 * l], ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { ImageView = _storage[(2 * l) + 1], ImageLayout = VkImageLayout.General };
            for (var b = 0; b < 2; b++)
            {
                writes[b] = new VkWriteDescriptorSet { DstSet = set, DstBinding = b, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = &infos[b] };
            }

            table.vkUpdateDescriptorSets.Invoke(handle, 2, writes, 0, null);
        }

        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            MaxLod = Levels - 1,
            // The map wraps in its images; the receivers clamp to its edge themselves (ambient.slang's groundCoverAt).
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        Sampler = sampler;

        _sums = CreateBuffer(Planes * Side * Side * sizeof(uint), host: false);
        _splat = CreatePipeline(cache, "groundCoverSplat\0"u8);
        _resolve = CreatePipeline(cache, "groundCoverResolve\0"u8);
        _clear = CreatePipeline(cache, "groundCoverClear\0"u8);
    }

    // The two maps the receivers' set names, all their mips and both layers, in GENERAL, and their sampler.
    public VkImageView Sward { get; }

    public VkImageView Ground { get; }

    public VkSampler Sampler { get; }

    // Whether the map holds a drawing of the fields, which the receivers read.
    public bool Drawn { get; private set; }

    // Whether Prepare asked the cull pass to draw it this Frame.
    public bool Pending => _redraw;

    // The redraws since the map was made, for its centre's moving and for its Nodes' arriving, growing in or leaving;
    // one for both counts in each. One for the centre draws the band that enters, one for a Node its footprint.
    public long RedrawsForCentre { get; private set; }

    public long RedrawsForNodes { get; private set; }

    // The redraws of the whole map, for more Nodes than MaxWaiting, a new anchor, a jump or a new Quality's flowers.
    public long WholeRedraws { get; private set; }

    // The Nodes splatted over all redraws: each splats only those whose footprint meets it.
    public long SplattedNodes { get; private set; }

    // How far the camera may stray from the anchor before the map's plane moves with it (DefaultAnchorReach); a test sets
    // it smaller to cross an anchor in a few metres.
    public double AnchorReach { get; set; } = DefaultAnchorReach;

    // What the Views' rows are taken from this Frame: the layer to read and its plane, and while a new anchor fades in,
    // the last anchor's, with how far the new one has come, 0 to 1.
    public MapFrame Current => new(_centre, _east, _north, _up, _layer, _anchor, _shift);

    public MapFrame Previous => _previous;

    public float Fade => _fading ? (float)Math.Clamp(_time.GetElapsedTime(_fadeStart).TotalSeconds / FadeSeconds, 0, 1) : 1;

    // Once a Frame on the main thread, before recording: the fields to splat, from the drawn Nodes, and the map's centre
    // for the first View's camera at point, from the body's centre. A new centre, a Node arriving or leaving, or one
    // growing in by a step asks the cull pass to redraw what it changed.
    [HotPath]
    public void Prepare(double3 point, List<GrassDraw.Slice> slices, GrassLayer layer, TimeProvider time, float flowerRho)
    {
        _time = time;
        var now = time.GetTimestamp();
        if (_records.Length < slices.Count || _last.Length < slices.Count)
        {
            Grow(slices.Count);
        }

        (_records, _last) = (_last, _records);
        var before = _count;
        var count = 0;
        var changed = false;
        foreach (var slice in slices)
        {
            // One body's grass: a slice's offset is from its own layer's centre.
            if (slice.Layer != layer)
            {
                continue;
            }

            // A Node grows in by quarters (ArrivalSteps), so it redraws its footprint four times as it arrives, not every Frame.
            var arrival = MathF.Ceiling(GrassDraw.ArrivalOf(_time, slice, now) * ArrivalSteps) / ArrivalSteps;
            var at = LastOf(slice.Buffer.Address, count, before);
            // The same slot, Node and staged ground as last Frame: a slot staged again, even for the same Node, is not.
            var same = at >= 0 && _last[at].Origin == slice.Offset && _last[at].Generation == slice.Generation;
            ref var record = ref _records[count++];
            record = new CoverNode
            {
                Field = slice.Buffer.Address,
                Ground = slice.Buffer.Address + GrassDraw.FieldBytes,
                Offset = new float4(0, 0, 0, arrival),
                Origin = slice.Offset,
                Staged = slice.Staged,
                Generation = slice.Generation,
                Footprint = same ? _last[at].Footprint : default,
                FootprintFor = same ? _last[at].FootprintFor : -1,
            };
            if (same)
            {
                _last[at].Kept = true;
                if (_last[at].Offset.W == arrival)
                {
                    continue;
                }
            }

            changed = true;
            if (Drawn && !_whole)
            {
                FindFootprint(ref record);
                Wait(record);
            }
        }

        // What left, and what a slot staged again held before.
        for (var i = 0; i < before; i++)
        {
            if (!_last[i].Kept)
            {
                changed = true;
                Wait(_last[i]);
            }
        }

        _count = count;
        _nodesChanged |= changed;
        _whole |= flowerRho != _flowerRho || layer != _grass;
        _flowerRho = flowerRho;
        _grass = layer;

        var radius = Math.Sqrt(Dot(point, point));
        if (radius <= 0 || count == 0)
        {
            Forget();
            return;
        }

        if (!_anchored || Length(point - _anchor) > AnchorReach)
        {
            if (_anchored && _drawnOnce)
            {
                _previous = Current;
                _layer = 1 - _layer;
                _fadeStart = _time.GetTimestamp();
                _fading = true;
            }

            _up = point * (1 / radius);
            var side = Math.Abs(_up.Y) < 0.9 ? double3.UnitY : double3.UnitX;
            _east = Normalize(Cross(side, _up));
            _north = Cross(_up, _east);
            _anchor = point;
            _anchored = true;
            _anchors++;
            _whole = true;
        }

        // A new anchor's footprints a few a Frame: about 100 Nodes' at once would hold up one Frame (#297). Until a
        // Node's is known, every redraw splats it.
        var budget = FootprintsPerFrame;
        for (var i = 0; i < _count && budget > 0; i++)
        {
            budget -= FindFootprint(ref _records[i]) ? 1 : 0;
        }

        if (_fading && Fade >= 1)
        {
            _fading = false;
        }

        // The centre on the anchor's plane, in whole steps of whole texels from it, so a redraw lines up with the last.
        var offset = point - _anchor;
        const double step = Texel * CentreStep;
        var sx = (int)Math.Round(Dot(offset, _east) / step);
        var sy = (int)Math.Round(Dot(offset, _north) / step);
        var x = sx * step;
        var y = sy * step;
        _centre = _anchor + (_east * x) + (_north * y);
        _shift = new int2(sx * CentreStep, sy * CentreStep);
        _redraw = _whole || !Drawn || _waiting.Count > 0 || _centre != _drawnCentre;
    }

    // In a Frame with no grass to draw: the map is drawn whole once there is some again, and a later anchor starts afresh
    // instead of fading from fields that are gone.
    public void Forget()
    {
        _redraw = false;
        Drawn = false;
        _drawnOnce = false;
        _fading = false;
        _waiting.Clear();
    }

    // Where last Frame's records hold a slot's field, by its address, or -1; it mostly keeps its place in the list.
    private int LastOf(ulong field, int hint, int count)
    {
        if (hint < count && _last[hint].Field == field)
        {
            return hint;
        }

        for (var i = 0; i < count; i++)
        {
            if (_last[i].Field == field)
            {
                return i;
            }
        }

        return -1;
    }

    // A changed Node's footprint to draw again; one never found for this anchor takes the whole map.
    private void Wait(in CoverNode node)
    {
        if (!Drawn || _whole)
        {
            return;
        }

        if (node.FootprintFor != _anchors || (_waiting.Count == _waiting.Capacity && !_waiting.Contains(node.Footprint)))
        {
            _whole = true;
        }
        else if (!_waiting.Contains(node.Footprint))
        {
            _waiting.Add(node.Footprint);
        }
    }

    // A Node's footprint for this anchor, once; whether it had to be worked out.
    private bool FindFootprint(ref CoverNode node)
    {
        if (node.FootprintFor == _anchors)
        {
            return false;
        }

        node.Footprint = FootprintOf(node.Staged, node.Origin);
        node.FootprintFor = _anchors;
        return true;
    }

    // For tests: the next redraw draws the whole map, though the centre alone moved or nothing did.
    internal void RedrawWhole() => _whole = true;

    /// <summary>
    /// What a move of the map's centre by <paramref name="move"/> texels redraws, on the map from its corner: the texels
    /// that enter, as two rectangles that never overlap (x0, y0, x1, y1, ends excluded), and those to resolve again, as
    /// four: the band with the ring inside it, whose neighbours changed, and the edges the map left, whose neighbours
    /// it now clamps. Empty rectangles have x1 ≤ x0 or y1 ≤ y0.
    /// </summary>
    internal static (int4 A, int4 B, Resolves Resolve) BandsOf(int2 move)
    {
        var (enterX, edgeX, keepX) = Axis(move.X);
        var (enterY, edgeY, keepY) = Axis(move.Y);
        var restX = move.X > 0 ? new int2(0, Side - move.X) : new int2(-move.X, Side);
        var a = new int4(enterX.X, 0, enterX.Y, move.X == 0 ? 0 : Side);
        var b = new int4(restX.X, enterY.X, restX.Y, enterY.Y);
        var resolve = new Resolves(
            new int4(edgeX.X, 0, edgeX.Y, move.X == 0 ? 0 : Side),
            new int4(edgeX.Z, 0, edgeX.W, move.X == 0 ? 0 : Side),
            new int4(keepX.X, edgeY.X, keepX.Y, edgeY.Y),
            new int4(keepX.X, edgeY.Z, keepX.Y, edgeY.W));
        return (a, b, resolve);

        // Along one axis, for a move of d texels: the texels that enter; the two runs to resolve again, the entering
        // band with the texel inside it and the edge left behind; and what lies between them.
        static (int2 Enter, int4 Edges, int2 Keep) Axis(int d) => d switch
        {
            > 0 => (new int2(Side - d, Side), new int4(Side - d - 1, Side, 0, 1), new int2(1, Side - d - 1)),
            < 0 => (new int2(0, -d), new int4(0, 1 - d, Side - 1, Side), new int2(1 - d, Side - 1)),
            _ => (default, default, new int2(0, Side)),
        };
    }

    // The four rectangles a band's redraw resolves again (BandsOf).
    internal readonly record struct Resolves(int4 First, int4 Second, int4 Third, int4 Fourth);

    // In its own pass, ground cover, before the cull: the maps' first barrier, then a redraw if Prepare asked for one.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        ref var table = ref _device.PInvoke;
        if (_fresh)
        {
            var barriers = stackalloc VkImageMemoryBarrier2[2];
            barriers[0] = ToGeneral(_sward);
            barriers[1] = ToGeneral(_ground);
            var first = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = barriers };
            table.vkCmdPipelineBarrier2.Invoke(commands, &first);
            _fresh = false;
        }

        if (!_redraw)
        {
            return;
        }

        // The whole map for a new anchor, a jump past half its side or too many changed Nodes; else the band that enters
        // and one changed Node's footprint. A band wider than the map's fading edge would show the changed Nodes cut
        // where it ends, so with footprints waiting it takes the whole map too. A footprint off the map needs nothing:
        // its texels are drawn when they enter.
        var move = _shift - _drawnShift;
        var all = new int4(0, 0, Side, Side);
        for (var i = _waiting.Count - 1; i >= 0; i--)
        {
            if (!Meets(OnMap(_waiting[i]), all))
            {
                _waiting.RemoveAt(i);
            }
        }

        var far = Math.Max(Math.Abs(move.X), Math.Abs(move.Y));
        var whole = _whole || !Drawn || _waiting.Count > MaxWaiting || far > Side / 2 || (far > EdgeTexels && _waiting.Count > 0);
        var band = !whole && (move.X != 0 || move.Y != 0);
        // A footprint costs about what a band does, so it waits out a Frame with one, but not two running.
        var footprint = !whole && _waiting.Count > 0 && (!band || _bandLast);
        _bandLast = band;
        if (!whole && !band && !footprint)
        {
            _nodesChanged = false;
            _redraw = false;
            return;
        }

        ref var ring = ref _tables[slot];
        // The band's Nodes, then the footprint's.
        var bytes = 2 * _count * sizeof(NodeRecord);
        if (ring.Bytes < bytes)
        {
            // The slot's previous Frame has finished, so its table is free.
            if (!ring.Handle.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Handle, ring.Memory);
            }

            ring = CreateBuffer(Math.Max(_count, 64) * 4 * sizeof(NodeRecord), host: true);
        }

        var push = new Push
        {
            Sums = _sums.Address,
            East = Narrow(_east, Texel),
            North = Narrow(_north, Side),
            Shift = new int4(_shift.X, _shift.Y, 0, 0),
            FlowerCover = FlowerCoverOf(_flowerRho),
        };
        var set = _sets[_layer];
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var used = 0;
        if (whole)
        {
            _waiting.Clear();
            Redraw(commands, ring, ref used, ref push, all, default, new Resolves(all, default, default, default), fill: true);
        }

        if (band)
        {
            var (bandA, bandB, resolves) = BandsOf(move);
            Redraw(commands, ring, ref used, ref push, bandA, bandB, resolves, fill: false);
        }

        if (footprint)
        {
            var on = OnMap(_waiting[0]);
            _waiting.RemoveAt(0);
            var box = new int4(Math.Max(on.X, 0), Math.Max(on.Y, 0), Math.Min(on.Z, Side), Math.Min(on.W, Side));
            // A texel no field fell in takes its neighbours' mean. The box is a texel wider than its Node's samples, so
            // the ring around it matters only where the GPU rounds one into that texel.
            var around = new int4(Math.Max(box.X - 1, 0), Math.Max(box.Y - 1, 0), Math.Min(box.Z + 1, Side), Math.Min(box.W + 1, Side));
            Redraw(commands, ring, ref used, ref push, box, default, new Resolves(around, default, default, default), fill: false);
        }

        SplattedNodes += used;
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)Math.Max(used * sizeof(NodeRecord), 1)), "vmaFlushAllocation");

        Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferReadBit | VkAccessFlags2.TransferWriteBit);
        Mips(commands, _sward);
        Mips(commands, _ground);
        Barrier(commands, VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.CopyBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.TransferReadBit);
        if (Probing)
        {
            CopyProbe(commands);
        }

        RedrawsForCentre += _centre != _drawnCentre ? 1 : 0;
        RedrawsForNodes += footprint || (whole && _nodesChanged) ? 1 : 0;
        WholeRedraws += whole ? 1 : 0;
        _nodesChanged = _waiting.Count > 0;
        _drawnCentre = _centre;
        _drawnShift = _shift;
        _whole = false;
        Drawn = true;
        _drawnOnce = true;
        _redraw = false;
    }

    // Clears two rectangles of the map, splats into them the Nodes whose footprint meets either, and resolves what that
    // changed; fill: the rectangles are the whole map, whose sums a fill clears faster. used: the ring's records taken.
    private void Redraw(VkCommandBuffer commands, in Buffer ring, ref int used, ref Push push, int4 a, int4 b, in Resolves resolves, bool fill)
    {
        var records = (NodeRecord*)ring.Mapped + used;
        var splatted = 0;
        for (var i = 0; i < _count; i++)
        {
            ref var node = ref _records[i];
            if (node.FootprintFor == _anchors)
            {
                var on = OnMap(node.Footprint);
                if (!Meets(on, a) && !Meets(on, b))
                {
                    continue;
                }
            }

            var offset = node.Origin - _anchor;
            records[splatted++] = new NodeRecord
            {
                Field = node.Field,
                Ground = node.Ground,
                Offset = new float4((float)offset.X, (float)offset.Y, (float)offset.Z, node.Offset.W),
            };
            _gpu.CheckAddresses(records[splatted - 1]);
        }

        push.Nodes = ring.Address + ((ulong)used * (ulong)sizeof(NodeRecord));
        push.BandB = b;
        used += splatted;

        // The last redraw's passes, blits and probe copy, and the last Frame's receivers, may still read or write the
        // layer and the sums; they start at 0.
        const VkPipelineStageFlags2 before = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.BlitBit | VkPipelineStageFlags2.CopyBit;
        const VkAccessFlags2 written = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.TransferWriteBit;
        ref var table = ref _device.PInvoke;
        if (fill)
        {
            Barrier(commands, before, written, VkPipelineStageFlags2.ClearBit | VkPipelineStageFlags2.ComputeShaderBit,
                VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            table.vkCmdFillBuffer.Invoke(commands, _sums.Handle, default, (Brutal.ByteSize64)(Planes * Side * Side * sizeof(uint)), 0);
            Barrier(commands, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit,
                VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        }
        else
        {
            Barrier(commands, before, written, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _clear);
            DispatchOver(commands, ref push, a);
            DispatchOver(commands, ref push, b);
            Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
                VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        }

        if (splatted > 0)
        {
            push.BandA = a;
            fixed (Push* constants = &push)
            {
                _gpu.CheckAddresses(push);
                table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), constants);
            }

            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _splat);
            table.vkCmdDispatch.Invoke(commands, (FieldSide + 63) / 64, FieldSide, splatted);
            Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
                VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _resolve);
        DispatchOver(commands, ref push, resolves.First);
        DispatchOver(commands, ref push, resolves.Second);
        DispatchOver(commands, ref push, resolves.Third);
        DispatchOver(commands, ref push, resolves.Fourth);
    }

    // A footprint on the map as its centre lies now, in texels from the map's corner.
    private int4 OnMap(int4 footprint) => new(footprint.X - _shift.X, footprint.Y - _shift.Y, footprint.Z - _shift.X, footprint.W - _shift.Y);

    // A Node's footprint on the anchor's lattice, in texels from the corner of a map centred on the anchor (x0, y0, x1,
    // y1, ends excluded): the box of its ground points as the splat places them, a texel wider each side for rounding.
    // Each field texel lies on a triangle of these points, so inside it. Once a Node and anchor, not each Frame.
    private int4 FootprintOf(byte[] staged, double3 origin)
    {
        var ground = MemoryMarshal.Cast<byte, float4>(staged.AsSpan(GrassDraw.FieldBytes, SurfaceChunk.Samples * SurfaceChunk.Samples * 16));
        var offset = origin - _anchor;
        var o = new float3((float)offset.X, (float)offset.Y, (float)offset.Z);
        var east = new float3((float)_east.X, (float)_east.Y, (float)_east.Z);
        var north = new float3((float)_north.X, (float)_north.Y, (float)_north.Z);
        var (x0, y0, x1, y1) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        foreach (var g in ground)
        {
            var q = new float3(g.X, g.Y, g.Z) + o;
            var mx = ((q.X * east.X) + (q.Y * east.Y) + (q.Z * east.Z)) / (float)Texel;
            var my = ((q.X * north.X) + (q.Y * north.Y) + (q.Z * north.Z)) / (float)Texel;
            (x0, x1) = (MathF.Min(x0, mx), MathF.Max(x1, mx));
            (y0, y1) = (MathF.Min(y0, my), MathF.Max(y1, my));
        }

        const int half = Side / 2;
        return new int4((int)MathF.Floor(x0) + half - 1, (int)MathF.Floor(y0) + half - 1, (int)MathF.Floor(x1) + half + 2, (int)MathF.Floor(y1) + half + 2);
    }

    // Whether a footprint meets a band; an empty band meets nothing.
    private static bool Meets(int4 a, int4 b) => b.X < b.Z && b.Y < b.W && a.X < b.Z && b.X < a.Z && a.Y < b.W && b.Y < a.W;

    // One dispatch of the bound pipeline over a rectangle of the map, none for an empty one; it leaves the rectangle in
    // the push constants' bandA.
    private void DispatchOver(VkCommandBuffer commands, ref Push push, int4 band)
    {
        var size = new int2(band.Z - band.X, band.W - band.Y);
        if (size.X <= 0 || size.Y <= 0)
        {
            return;
        }

        push.BandA = band;
        ref var table = ref _device.PInvoke;
        fixed (Push* constants = &push)
        {
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), constants);
        }

        table.vkCmdDispatch.Invoke(commands, (size.X + 7) / 8, (size.Y + 7) / 8, 1);
    }

    // For tests: each redraw copies the drawn layer's top mip of both maps to the host, with the plane it was drawn on.
    // Not for a hot path: it reads 2 MB back.
    internal bool Probing { get; set; }

    internal MapFrame ProbedFrame { get; private set; }

    // The probed maps' texels once the GPU has finished the Frame that drew them, RGBA8 each, row by row from the map's
    // corner (not the images' toroidal order): the sward map's, then the ground map's.
    internal (uint[] Sward, uint[] Ground) ReadProbe()
    {
        var sward = new uint[Side * Side];
        var ground = new uint[Side * Side];
        if (_probe.Handle.IsNull())
        {
            return (sward, ground);
        }

        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_probe.Memory, default, (Brutal.ByteSize)_probe.Bytes), "vmaInvalidateAllocation");
        var images = new ReadOnlySpan<uint>(_probe.Mapped, 2 * Side * Side);
        var shift = ProbedFrame.Shift;
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var t = PhysicalOf(new int2(x, y), shift);
                sward[(y * Side) + x] = images[t];
                ground[(y * Side) + x] = images[(Side * Side) + t];
            }
        }

        return (sward, ground);
    }

    private void CopyProbe(VkCommandBuffer commands)
    {
        if (_probe.Handle.IsNull())
        {
            _probe = CreateBuffer(2 * Side * Side * sizeof(uint), host: true, random: true);
        }

        // The last Frame may have copied into the buffer too.
        Barrier(commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit);
        ref var table = ref _device.PInvoke;
        var region = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, BaseArrayLayer = _layer, LayerCount = 1 },
            ImageExtent = new VkExtent3D(Side, Side, 1),
        };
        table.vkCmdCopyImageToBuffer.Invoke(commands, _sward, VkImageLayout.General, _probe.Handle, 1, &region);
        region.BufferOffset = (Brutal.ByteSize64)(Side * Side * sizeof(uint));
        table.vkCmdCopyImageToBuffer.Invoke(commands, _ground, VkImageLayout.General, _probe.Handle, 1, &region);
        Barrier(commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
        ProbedFrame = Current;
    }

    // More room for the drawn Nodes, outside the hot path: it grows only as the grass's slots fill.
    private void Grow(int count)
    {
        var room = Math.Max(count, _records.Length * 2);
        Array.Resize(ref _records, room);
        Array.Resize(ref _last, room);
    }

    public void Dispose()
    {
        foreach (var ring in _tables)
        {
            if (!ring.Handle.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Handle, ring.Memory);
            }
        }

        _gpu.Allocator.DestroyBuffer(_sums.Handle, _sums.Memory);
        if (!_probe.Handle.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_probe.Handle, _probe.Memory);
        }

        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        foreach (var view in _storage)
        {
            _device.DestroyImageView(view, null);
        }

        _device.DestroyImageView(Sward, null);
        _device.DestroyImageView(Ground, null);
        _gpu.Allocator.DestroyImage(_sward, _swardMemory);
        _gpu.Allocator.DestroyImage(_ground, _groundMemory);
        table.vkDestroySampler.Invoke(handle, Sampler, null);
        table.vkDestroyPipeline.Invoke(handle, _splat, null);
        table.vkDestroyPipeline.Invoke(handle, _resolve, null);
        table.vkDestroyPipeline.Invoke(handle, _clear, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    /// <summary>
    /// ground-cover.slang's splat on the CPU, for one Node: adds its field's texels into <paramref name="sums"/>, the
    /// shader's planes of the map's texels.
    /// </summary>
    /// <param name="field">The Node's texels.</param>
    /// <param name="ground">Its ground points, <see cref="SurfaceChunk.Samples"/> squared, from its origin.</param>
    /// <param name="offset">Its origin less the map's anchor.</param>
    /// <param name="east">The map's x axis.</param>
    /// <param name="north">Its y axis.</param>
    /// <param name="arrival">How far the Node has grown in, 0 to 1.</param>
    /// <param name="sums">Planes of Side squared, as the shader's.</param>
    /// <param name="flowerRho">The Quality's flower heads per square metre at a full flowers byte (CardDistances).</param>
    /// <param name="shift">The map's centre in texels from the anchor (<see cref="MapFrame.Shift"/>): the sums are
    /// toroidal, as the shader's.</param>
    internal static void Twin(ReadOnlySpan<GrassFieldTexel> field, ReadOnlySpan<float3> ground, float3 offset, float3 east, float3 north, float arrival, Span<uint> sums, float flowerRho = 750, int2 shift = default)
    {
        var flowerCover = FlowerCoverOf(flowerRho);
        const int Plane = Side * Side;
        for (var j = 0; j < FieldSide; j++)
        {
            for (var i = 0; i < FieldSide; i++)
            {
                var qi = Math.Min(i / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var qj = Math.Min(j / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var tx = (i - (qi * GrassField.TexelsPerQuad)) / (float)GrassField.TexelsPerQuad;
                var ty = (j - (qj * GrassField.TexelsPerQuad)) / (float)GrassField.TexelsPerQuad;
                var p00 = ground[(qj * SurfaceChunk.Samples) + qi];
                var p10 = ground[(qj * SurfaceChunk.Samples) + qi + 1];
                var p01 = ground[((qj + 1) * SurfaceChunk.Samples) + qi];
                var p11 = ground[((qj + 1) * SurfaceChunk.Samples) + qi + 1];
                var p = tx >= ty
                    ? p00 + ((p10 - p00) * tx) + ((p11 - p10) * ty)
                    : p00 + ((p11 - p01) * tx) + ((p01 - p00) * ty);
                var q = p + offset;
                var mx = (((q.X * east.X) + (q.Y * east.Y) + (q.Z * east.Z)) / (float)Texel) + (Side * 0.5f);
                var my = (((q.X * north.X) + (q.Y * north.Y) + (q.Z * north.Z)) / (float)Texel) + (Side * 0.5f);
                var ax = (int)MathF.Floor(mx) - shift.X;
                var ay = (int)MathF.Floor(my) - shift.Y;
                if (ax < 0 || ay < 0 || ax >= Side || ay >= Side)
                {
                    continue;
                }

                var t = PhysicalOf(new int2(ax, ay), shift);
                var texel = field[(j * FieldSide) + i];
                var weights = texel.Weights;
                var density = (float)texel.DensityByte;
                var colour = default(float3);
                for (var k = 0; k < GrassFieldTexel.Kinds; k++)
                {
                    colour += KindColors[k] * (float)((weights >> (8 * k)) & 0xFF);
                }

                colour /= 255;
                var flowers = Math.Clamp(texel.FlowersByte * (flowerCover / 255), 0, 1);
                var flowerColour = FlowerColors[Math.Min((int)texel.FlowerKind, 3)];
                colour = colour + ((flowerColour - colour) * flowers);
                var litter = texel.LitterByte * (255 - density) / 255;
                sums[t] += (uint)((colour.X * arrival * ColourScale) + 0.5f);
                sums[Plane + t] += (uint)((colour.Y * arrival * ColourScale) + 0.5f);
                sums[(2 * Plane) + t] += (uint)((colour.Z * arrival * ColourScale) + 0.5f);
                sums[(3 * Plane) + t] += (uint)((density * arrival * WeightScale) + 0.5f);
                sums[(4 * Plane) + t] += (uint)((litter * arrival * WeightScale) + 0.5f);
                sums[(5 * Plane) + t] += (uint)((texel.HeightByte * arrival * WeightScale) + 0.5f);
                sums[(6 * Plane) + t] += (uint)((arrival * WeightScale) + 0.5f);
                sums[(7 * Plane) + t]++;
            }
        }
    }

    /// <summary>
    /// ground-cover.slang's resolve of texel (x, y) on the map, from its corner, on the CPU: the sward map's and the
    /// ground map's texel, from the twin's toroidal sums for a centre <paramref name="shift"/> texels from the anchor.
    /// </summary>
    internal static (float4 Sward, float4 Ground) TwinResolve(ReadOnlySpan<uint> sums, int x, int y, int2 shift = default)
    {
        const int Plane = Side * Side;
        Span<double> own = stackalloc double[Planes];
        Span<double> around = stackalloc double[Planes];
        around.Clear();
        var t = PhysicalOf(new int2(x, y), shift);
        for (var c = 0; c < Planes; c++)
        {
            own[c] = sums[(c * Plane) + t];
        }

        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var u = PhysicalOf(new int2(Math.Clamp(x + dx, 0, Side - 1), Math.Clamp(y + dy, 0, Side - 1)), shift);
                for (var c = 0; c < Planes; c++)
                {
                    around[c] += sums[(c * Plane) + u];
                }
            }
        }

        var s = own[7] < 0.5 ? around : own;
        var weight = s[6] / WeightScale;
        var inverse = weight > 0 ? 1 / weight : 0;
        var colour = new double3(s[0], s[1], s[2]) * (inverse / ColourScale);
        var cover = s[3] * (inverse / (WeightScale * 255));
        var litter = s[4] * (inverse / (WeightScale * 255));
        var height = s[5] * (inverse / (WeightScale * 255));
        var known = s[7] > 0.5 ? Math.Clamp(weight / s[7], 0, 1) : 0;
        return (
            new float4((float)Math.Sqrt(Math.Clamp(colour.X, 0, 1)), (float)Math.Sqrt(Math.Clamp(colour.Y, 0, 1)), (float)Math.Sqrt(Math.Clamp(colour.Z, 0, 1)), (float)Math.Clamp(cover, 0, 1)),
            new float4((float)Math.Clamp(litter, 0, 1), (float)known, (float)Math.Clamp(height, 0, 1), 0));
    }

    // ground-cover.slang's physical: a texel on the map, from its corner, to its index in the images, its place on the
    // anchor's lattice modulo the side.
    internal static int PhysicalOf(int2 at, int2 shift)
    {
        var x = (((at.X + shift.X) % Side) + Side) % Side;
        var y = (((at.Y + shift.Y) % Side) + Side) % Side;
        return (y * Side) + x;
    }

    // ground-cover.slang's flower colours (grass.slang's CardColors) and their cover at a full flowers byte.
    private static readonly float3[] FlowerColors = [new(0.76f, 0.74f, 0.62f), new(0.66f, 0.46f, 0.03f), new(0.74f, 0.18f, 0.36f), new(0.70f, 0.45f, 0.03f)];
    // A drift's cover from above at a full flowers byte, as the blades take past the heads: flowerRho heads per square
    // metre of grass.slang's HeadRadius (15 mm).
    private static float FlowerCoverOf(float flowerRho) => flowerRho * MathF.PI * 0.015f * 0.015f;

    // grass.slang's KindColors, which ground-cover.slang repeats.
    private static readonly float3[] KindColors = [new(0.105f, 0.185f, 0.033f), new(0.076f, 0.170f, 0.045f), new(0.190f, 0.180f, 0.065f), new(0.064f, 0.132f, 0.033f)];

    private (VkImage Image, VmaAllocation Memory) CreateMap()
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R8G8B8A8UNorm,
            Extent = new VkExtent3D(Side, Side, 1),
            MipLevels = Levels,
            ArrayLayers = 2,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferSrcBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out var image, out var memory, out _), "vmaCreateImage");
        return (image, memory);
    }

    private VkImageView CreateView(VkImage image, VkImageViewType type, int level, int levels, int layer, int layers) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = type,
            Format = VkFormat.R8G8B8A8UNorm,
            SubresourceRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit, BaseMipLevel = level, LevelCount = levels, BaseArrayLayer = layer, LayerCount = layers,
            },
        },
        null);

    private static VkImageMemoryBarrier2 ToGeneral(VkImage image) => new()
    {
        SrcStageMask = VkPipelineStageFlags2.None,
        DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.BlitBit,
        DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.TransferReadBit | VkAccessFlags2.TransferWriteBit,
        OldLayout = VkImageLayout.Undefined,
        NewLayout = VkImageLayout.General,
        SrcQueueFamilyIndex = -1,
        DstQueueFamilyIndex = -1,
        Image = image,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = Levels, LayerCount = 2 },
    };

    // The drawn layer's mips, each from the one above, in GENERAL.
    private void Mips(VkCommandBuffer commands, VkImage image)
    {
        ref var table = ref _device.PInvoke;
        for (var level = 1; level < Levels; level++)
        {
            var from = Side >> (level - 1);
            var to = Side >> level;
            var blit = new VkImageBlit
            {
                SrcSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = level - 1, BaseArrayLayer = _layer, LayerCount = 1 },
                DstSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = level, BaseArrayLayer = _layer, LayerCount = 1 },
            };
            blit.SrcOffsets[1] = new VkOffset3D(from, from, 1);
            blit.DstOffsets[1] = new VkOffset3D(to, to, 1);
            table.vkCmdBlitImage.Invoke(commands, image, VkImageLayout.General, image, VkImageLayout.General, 1, &blit, VkFilter.Linear);
            Barrier(commands, VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferReadBit);
        }
    }

    private void Barrier(VkCommandBuffer commands, VkPipelineStageFlags2 srcStage, VkAccessFlags2 srcAccess, VkPipelineStageFlags2 dstStage, VkAccessFlags2 dstAccess)
    {
        var barrier = new VkMemoryBarrier2 { SrcStageMask = srcStage, SrcAccessMask = srcAccess, DstStageMask = dstStage, DstAccessMask = dstAccess };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));

    private static double3 Normalize(double3 a) => a * (1 / Length(a));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static float4 Narrow(double3 v, double w) => new((float)v.X, (float)v.Y, (float)v.Z, (float)w);

    private Buffer CreateBuffer(int bytes, bool host, bool random = false)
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
            Flags = !host ? default
                : random ? VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit
                : VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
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

    // A map's plane and the layer it was drawn into, with its anchor and its centre's texels from the anchor's, which
    // place its texels in the images (Shift + texel, modulo Side).
    internal readonly record struct MapFrame(double3 Centre, double3 East, double3 North, double3 Up, int Layer, double3 Anchor, int2 Shift);

    private readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, ulong address, int bytes)
    {
        public readonly VkBuffer Handle = handle;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly ulong Address = address;
        public readonly int Bytes = bytes;
    }

    // A drawn Node, as Prepare found it, with its staged ground and its footprint on the anchor's lattice, once found.
    private struct CoverNode
    {
        public ulong Field;
        public ulong Ground;
        public float4 Offset;
        public double3 Origin;
        public byte[] Staged;
        public long Generation;
        public int4 Footprint;
        public long FootprintFor;

        // In last Frame's records: whether the Node is still drawn, unchanged but for its arrival.
        public bool Kept;
    }

    // ground-cover.slang's CoverNode.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeRecord : IAddressRecord
    {
        public ulong Field;
        public ulong Ground;
        public float4 Offset;

        public readonly string? NullAddress =>
            Field == 0 ? nameof(Field) :
            Ground == 0 ? nameof(Ground) : null;
    }

    // ground-cover.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong Nodes;
        public ulong Sums;
        public float4 East;
        public float4 North;
        public int4 BandA;
        public int4 BandB;
        public int4 Shift;
        public float FlowerCover;

        // To the shader's 112 bytes: its block rounds up to 16.
        private readonly float _pad0;
        private readonly float _pad1;
        private readonly float _pad2;

        public readonly string? NullAddress =>
            Nodes == 0 ? nameof(Nodes) :
            Sums == 0 ? nameof(Sums) : null;
    }
}
