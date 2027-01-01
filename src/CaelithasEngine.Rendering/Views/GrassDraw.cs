using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// Grass blades on a body's Nodes (<see cref="Renderer.AddGrass"/>): each placed Node's Grass Field, from which the
/// renderer grows blades around every View's camera each Frame.
/// </summary>
/// <remarks>
/// Owned by the main thread. <see cref="Place"/> copies the field and the ground at once, so both may be reused straight
/// after; the Node's blades show once its copy has reached the GPU, a Frame or a few later.
/// </remarks>
public sealed class GrassLayer
{
    private readonly GrassDraw _owner;
    private readonly Dictionary<NodeId, GrassDraw.Slice> _nodes = [];

    internal GrassLayer(GrassDraw owner, UniversePosition centre)
    {
        _owner = owner;
        Centre = centre;
    }

    /// <summary>The most Nodes with grass at once, over every grass layer of the renderer: give it to the nearest.</summary>
    /// <remarks>
    /// Past it <see cref="Place"/> returns false and the Node keeps what it had. A removed Node counts for a few Frames
    /// more, until the GPU is done with its field, so place a Node refused after a <see cref="Remove"/> again on a later
    /// Frame. Each takes 594 KB on the GPU and as much in memory, set aside when the first layer is added.
    /// </remarks>
    public const int MaxNodes = 40;

    /// <summary>The body's centre: Node origins are offsets from it in its frame's axes.</summary>
    public UniversePosition Centre { get; }

    /// <summary>The Nodes placed, uploading or drawn.</summary>
    public int Nodes => _nodes.Count;

    /// <summary>The Nodes whose fields are on the GPU.</summary>
    public int Drawn { get; internal set; }

    /// <summary>
    /// The flower head and fallen leaf atlas the grass's cards sample, as a <see cref="FlowerHeadMaterials.Atlas"/>
    /// material made with <see cref="Renderer.CreateMaterial"/>; null draws them in flat colours, as before it arrives.
    /// </summary>
    public Material? Cards { get; set; }

    internal bool Removed;

    /// <summary>
    /// Places grass on <paramref name="placed"/>'s Node from its Grass Field, replacing any earlier placement there.
    /// </summary>
    /// <param name="ground">The built ground of the Node and its neighbours, as the Scatter placed on.</param>
    /// <param name="placed">The Node's CPU Scatter: its origin and axes.</param>
    /// <param name="field">The Node's Grass Field, built from <paramref name="ground"/> and <paramref name="placed"/>.</param>
    /// <returns>Whether the Node was placed: false while no place is free (<see cref="MaxNodes"/>), which replacing a
    /// Node's grass needs too; any earlier placement there then stays.</returns>
    /// <exception cref="ArgumentException">The field, ground and chunk are of different Nodes.</exception>
    /// <exception cref="InvalidOperationException">The layer was removed.</exception>
    [HotPath]
    public bool Place(ScatterGround ground, ScatterChunk placed, GrassField field)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(field);
        if (Removed)
        {
            throw new InvalidOperationException("This grass layer was removed from the renderer.");
        }

        if (placed.Node != ground.Node || field.Node != ground.Node || !ground.TryGetChunk(0, 0, out _))
        {
            throw new ArgumentException("The ground, the placed chunk and the field must be built for the same Node.", nameof(field));
        }

        // A new slot first: with none free, the Node keeps the grass it had.
        var slice = _owner.Queue(this, ground, placed, field);
        if (slice is null)
        {
            return false;
        }

        Remove(placed.Node);
        _nodes[placed.Node] = slice;
        return true;
    }

    /// <summary>Stops drawing grass on <paramref name="node"/>.</summary>
    /// <returns>Whether grass was placed there.</returns>
    [HotPath]
    public bool Remove(NodeId node)
    {
        if (!_nodes.Remove(node, out var slice))
        {
            return false;
        }

        _owner.Release(slice);
        return true;
    }

    internal void RemoveAll()
    {
        foreach (var slice in _nodes.Values)
        {
            _owner.Release(slice);
        }

        _nodes.Clear();
    }
}

// The grass blades (engine/shaders/grass.slang): each placed Node's Grass Field and ground in a buffer of its own, sent
// through the Staging Ring; per View and Frame, the tile pass, the blade pass, the card pass and the four counted
// indirect draws, into the pre-pass and the shading after the foliage. Each Node is an empty Instance Group, so its
// transform from each View and the last Frame's come from the Views pass's GroupView tables. The blade and work-item
// lists, sized by the Quality (GrassLists), are one set for both frame slots; the counts, settings and node table are
// per slot. Owned by the main thread.
internal sealed unsafe class GrassDraw : IDisposable
{
    // One request per Shading Preset, by its Index, as TerrainDraw's.
    public static readonly ImmutableArray<ShaderRequest> Shaders = [.. ShadingPreset.All.Select(static preset =>
        new ShaderRequest(
            "engine/shaders/grass.slang", "grassTiles", "grassDispatch", "grassBlades", "grassDraws", "grassCards", "grassPress", "bladeVertex", "bladeFragment", "bladePrepassVertex", "bladePrepass",
            "cardVertex", "cardFragment", "cardPrepassVertex", "cardPrepass")
        {
            Links = [preset.Module],
            Floats = ShaderFloats.Precise,
        })];

    // Field slots, one a Node with grass, each 528 KB of field and 66 KB of ground.
    public const int Slots = GrassLayer.MaxNodes;

    // Each View's run of blade records (GrassLists, by the Quality): the near list, the far list, then the cards, the
    // flower heads on their stems to grass.slang's StemFar (10 m), then quads alone, the heads past it and the fallen
    // leaves.

    // The atlas row grass.slang reads as none.
    private const uint AtlasNone = uint.MaxValue;

    public const int FieldBytes = GrassField.Side * GrassField.Side * 8;

    // A Node's grass grows in over this long once its field arrives.
    public const double GrowSeconds = 0.25;

    private const int GroundSamples = SurfaceChunk.Samples * SurfaceChunk.Samples;
    private const int GroundBytes = GroundSamples * 16;

    // A Grass Contact this far above or below the ground still presses where the grass is lower or bare, in metres: a foot's own height, and what a step sinks or lifts it.
    private const float LeastReach = 0.25f;
    private const int SliceBytes = FieldBytes + GroundBytes;
    private const int BladeBytes = GrassLists.BladeBytes;
    private const int CountWords = 33;
    private const int TilesPerNode = SurfaceChunk.Quads * SurfaceChunk.Quads;
    private const VkShaderStageFlags DrawStages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
    private const VkShaderStageFlags AllStages = DrawStages | VkShaderStageFlags.ComputeBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly PipelineShader[] _modules = new PipelineShader[ShadingPreset.All.Length];
    private readonly VkPipelineLayout _layout;

    private readonly MaterialTable _materials;
    private uint _atlasRow = AtlasNone;
    private readonly VkDescriptorSetLayout _shadowSetLayout;
    private readonly VkPipeline _tiles;
    private readonly VkPipeline _dispatch;
    private readonly VkPipeline _blades;
    private readonly VkPipeline _draws;
    private readonly VkPipeline _cards;
    private readonly VkPipeline _press;
    // Per Shading Preset (preset * 2 + prepass): the blades' shading and pre-pass pipelines, then the cards', which
    // draw both card lists.
    private readonly VkPipeline[] _pipelines = new VkPipeline[ShadingPreset.All.Length * 4];
    private readonly VkFormat _sceneFormat;
    private readonly VkFormat _depthFormat;
    private VkSampleCountFlags _samples = VkSampleCountFlags._1Bit;
    private readonly Buffer _indices;

    // Where in _indices the indices start, so that their device address leaves IndexPlace over a multiple of 256. The
    // blades' draws reread these few indices for every instance, and an RTX 3070 takes up to a fifth longer over the
    // pre-pass's at some addresses, whichever other buffers happened to put them there (#366,
    // docs/design/gpu-workarounds.md).
    private readonly int _indexStart;
    private const int IndexPeriod = 256;
    private const ulong IndexPlace = 176;
    private readonly Slice[] _slices = new Slice[Slots];
    private readonly Stack<Slice> _free = new();
    private readonly List<Slice> _uploading = [];
    private readonly List<Slice> _arrived = [];
    private readonly List<NodeId> _probeNodes = [];
    private readonly bool[] _recorded = new bool[Swapchain.FramesInFlight];
    private readonly bool[] _copied = new bool[Swapchain.FramesInFlight];
    private readonly List<Slice> _drawn = [];
    private readonly List<GrassLayer> _layers = [];
    private readonly Frame[] _frames = new Frame[Swapchain.FramesInFlight];
    private SharedLists _lists;
    private readonly List<(long Frame, SharedLists Lists)> _retired = [];
    private long _barrierFrame = -1;
    private GrassLists _wanted = GrassLists.High;
    private (BladeDistances, CardDistances) _wantedFor = (BladeDistances.Of(ScatterQuality.High), CardDistances.Of(ScatterQuality.High));
    private NodeRecord[] _nodeRecords = new NodeRecord[Slots];
    private int _nodeCount;
    private long _frame;

    // Per View the camera's place on the gust field, cells.
    private double2[] _cameraPlaces = new double2[4];
    private double2[] _lastCameraPlaces = new double2[4];
    private bool _disposed;

    public GrassDraw(
        GpuDevice gpu, IReadOnlyList<CompiledShader> shaders, VkPipelineCache cache, VkFormat sceneFormat, VkFormat depthFormat, ViewContent content, VkDescriptorSetLayout cullSetLayout,
        MaterialTable materials)
    {
        foreach (var shader in shaders)
        {
            if (!shader.Succeeded)
            {
                throw new InvalidOperationException($"The engine's grass shader failed to compile:\n{shader.Diagnostics}");
            }

            if (shader.Layout.PushConstantBytes != sizeof(Push))
            {
                throw new InvalidOperationException(
                    $"grass.slang's push constants take {shader.Layout.PushConstantBytes} bytes and GrassDraw.Push {sizeof(Push)}: make the two layouts match.");
            }
        }

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _materials = materials;
        _sceneFormat = sceneFormat;
        _depthFormat = depthFormat;
        ref var vk = ref _device.PInvoke;
        var handle = _device.Handle;
        try
        {
            for (var i = 0; i < _modules.Length; i++)
            {
                _modules[i] = new PipelineShader(_device, shaders[i]);
            }

            _shadowSetLayout = ShadowMaps.CreateSetLayout(_device);
            // Set 0: the material table's textures, which the cards' head atlas is sampled from (materials.slang's set);
            // set 1: the receivers' shadow maps and lighting; set 2: the View's Hi-Z pyramid, as the cull binds it.
            var setLayouts = stackalloc VkDescriptorSetLayout[3];
            setLayouts[0] = materials.SetLayout;
            setLayouts[1] = _shadowSetLayout;
            setLayouts[2] = cullSetLayout;
            var range = new VkPushConstantRange { StageFlags = AllStages, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 3, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(vk.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;
            _tiles = CreateCompute(cache, "grassTiles\0"u8);
            _dispatch = CreateCompute(cache, "grassDispatch\0"u8);
            _blades = CreateCompute(cache, "grassBlades\0"u8);
            _draws = CreateCompute(cache, "grassDraws\0"u8);
            _cards = CreateCompute(cache, "grassCards\0"u8);
            _press = CreateCompute(cache, "grassPress\0"u8);
            CreateDrawPipelines(cache);

            ushort[] indices = [.. BladeIndices(7), .. BladeIndices(3), .. CardIndices];
            _indices = CreateBuffer((indices.Length * sizeof(ushort)) + IndexPeriod, host: true, VkBufferUsageFlags.IndexBufferBit);
            _indexStart = (int)((IndexPlace - _indices.Address) % IndexPeriod);
            MemoryMarshal.AsBytes(indices.AsSpan()).CopyTo(new Span<byte>(_indices.Mapped + _indexStart, indices.Length * sizeof(ushort)));
            GpuDevice.Check(gpu.Allocator.FlushAllocation(_indices.Memory, default, (Brutal.ByteSize)_indices.Bytes), "vmaFlushAllocation");

            for (var i = Slots - 1; i >= 0; i--)
            {
                var buffer = CreateBuffer(SliceBytes, host: false, default);
                _slices[i] = new Slice(buffer, new byte[SliceBytes]);
                _free.Push(_slices[i]);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Indices of one blade of pairs pairs and a tip: two triangles a pair of pairs, wound either way (the blade is
    // drawn double-sided), then the tip's.
    public static ushort[] BladeIndices(int pairs)
    {
        var indices = new List<ushort>();
        for (var p = 0; p < pairs - 1; p++)
        {
            var a = (ushort)(2 * p);
            indices.AddRange([a, (ushort)(a + 1), (ushort)(a + 3), a, (ushort)(a + 3), (ushort)(a + 2)]);
        }

        var last = (ushort)(2 * (pairs - 1));
        indices.AddRange([last, (ushort)(last + 1), (ushort)(last + 2)]);
        return [.. indices];
    }

    // A card's indices, after the blades' 54 (grass.slang's CardFirstIndex): its stem's quad, vertices 0 to 3, then its
    // head's or leaf's, 4 to 7, two triangles each.
    public static readonly ushort[] CardIndices = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6];

    // The density by distance for the Views' Quality (RenderingSettings.Scatter).
    public BladeDistances Distances { get; set; } = BladeDistances.Of(ScatterQuality.High);

    // The cards' densities and far distances for the same Quality.
    public CardDistances Cards { get; set; } = CardDistances.Of(ScatterQuality.High);

    // Whether blades draw (RenderingSettings.Grass).
    public bool Enabled { get; set; } = true;

    // Blades this Frame, from the counts of the Frame that last finished in a slot: near, far, and whether a list or
    // the work items overflowed.
    public int Near { get; private set; }

    public int Far { get; private set; }

    public bool Overflowed { get; private set; }

    // Cards this Frame, as Near and Far count blades: heads on their stems, and quads (heads past StemFar, fallen leaves).
    public int StemmedCards { get; private set; }

    public int QuadCards { get; private set; }

    public int CardCount => StemmedCards + QuadCards;

    // The head atlas the first layer that has one gives, which the cards sample; null for flat colours.
    public Material? CardMaterial
    {
        get
        {
            foreach (var layer in _layers)
            {
                if (layer.Cards is { } cards)
                {
                    return cards;
                }
            }

            return null;
        }
    }

    // Whether a layer's cards sample the material.
    public bool HasCards(Material material)
    {
        foreach (var layer in _layers)
        {
            if (layer.Cards == material)
            {
                return true;
            }
        }

        return false;
    }

    // Whether any Node draws: the Views pass then runs its foliage phase for the blades.
    public bool HasNodes => Enabled && _drawn.Count > 0;

    // The Nodes drawing this Frame, which the Ground Cover map splats too.
    public List<Slice> Drawn => _drawn;

    // How far a drawn Node has grown in, 0 to 1, over GrowSeconds from its arrival: its blades' height and its share of
    // the Ground Cover map.
    public static float ArrivalOf(TimeProvider time, Slice slice, long now) => (float)Math.Clamp(time.GetElapsedTime(slice.ArrivedAt, now).TotalSeconds / GrowSeconds, 0, 1);

    public GrassLayer AddLayer(UniversePosition centre)
    {
        var layer = new GrassLayer(this, centre);
        _layers.Add(layer);
        return layer;
    }

    public void RemoveLayer(GrassLayer layer)
    {
        if (_layers.Remove(layer))
        {
            layer.RemoveAll();
            layer.Removed = true;
        }
    }

    // A Node's field and ground into a free slot's CPU copy, to upload over the next Frames; null with no slot free.
    public Slice? Queue(GrassLayer layer, ScatterGround ground, ScatterChunk placed, GrassField field)
    {
        if (!_free.TryPop(out var slice))
        {
            return null;
        }

        slice.Generation++;
        MemoryMarshal.AsBytes(field.Texels).CopyTo(slice.Staged.AsSpan(0, FieldBytes));
        ground.TryGetChunk(0, 0, out var chunk);
        var points = chunk!.Points;
        var origin = placed.Origin;
        var target = MemoryMarshal.Cast<byte, float4>(slice.Staged.AsSpan(FieldBytes, GroundBytes));
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var p = points[SurfaceChunk.IndexOf(i, j)] - origin;
                target[(j * SurfaceChunk.Samples) + i] = new float4((float)p.X, (float)p.Y, (float)p.Z, 0);
            }
        }

        slice.Layer = layer;
        slice.Node = placed.Node;
        var node = placed.Node;
        slice.Hash = BladePlacement.Hash(BladePlacement.Hash((uint)((node.Face << 8) | node.Level), (uint)node.X), (uint)node.Y);
        slice.Origin = layer.Centre with { Offset = layer.Centre.Offset + origin };
        slice.Offset = origin;
        slice.Up = new float3((float)placed.Up.X, (float)placed.Up.Y, (float)placed.Up.Z);
        slice.East = new float3((float)placed.East.X, (float)placed.East.Y, (float)placed.East.Z);
        slice.Uploaded = 0;
        slice.State = SliceState.Uploading;
        _uploading.Add(slice);
        return slice;
    }

    // A Node's grass stops drawing; its slot is free again once the Frames that may read it have finished.
    public void Release(Slice slice)
    {
        switch (slice.State)
        {
            case SliceState.Uploading:
                _uploading.Remove(slice);
                break;
            case SliceState.Arrived:
                _arrived.Remove(slice);
                break;
            case SliceState.Drawn:
                _drawn.Remove(slice);
                _content.Groups.Remove(slice.Group!);
                slice.Group!.Removed = true;
                _content.ReturnGroup(slice.Group);
                slice.Group = null;
                slice.Layer!.Drawn--;
                break;
        }

        slice.State = SliceState.Retiring;
        slice.RetiredAt = _frame;
    }

    // Between the Staging Ring's BeginFrame and EndFrame: copies what fits of every uploading Node; one fully copied
    // becomes an empty Instance Group and draws from this Frame on.
    [HotPath]
    public void Upload(StagingRing ring)
    {
        _frame++;
        foreach (var slice in _slices)
        {
            if (slice.State == SliceState.Retiring && _frame - slice.RetiredAt > Swapchain.FramesInFlight)
            {
                slice.State = SliceState.Free;
                _free.Push(slice);
            }
        }

        for (var i = 0; i < _uploading.Count && ring.HasRoom; i++)
        {
            var slice = _uploading[i];
            var copied = ring.CopyToBuffer(slice.Staged.AsSpan(slice.Uploaded), slice.Buffer.Handle, (ulong)slice.Uploaded);
            slice.Uploaded += copied;
            if (slice.Uploaded < SliceBytes)
            {
                continue;
            }

            ring.FinishBuffer(slice.Buffer.Handle);
            _uploading.RemoveAt(i--);
            slice.State = SliceState.Arrived;
            _arrived.Add(slice);
        }
    }

    // At the start of the Views pass's Prepare, before it writes the groups' transforms: every Node whose field
    // arrived in an earlier Frame becomes an empty Instance Group, and draws from this Frame on.
    [HotPath]
    public void Adopt()
    {
        foreach (var slice in _arrived)
        {
            var group = _content.RentGroup();
            group.Reset(slice.Origin, 0, 0, foliage: 0, scatter: true);
            group.Uploaded = true;
            _content.Groups.Add(group);
            slice.Group = group;
            slice.ArrivedAt = _content.Time.GetTimestamp();
            slice.State = SliceState.Drawn;
            slice.Layer!.Drawn++;
            _drawn.Add(slice);
        }

        _arrived.Clear();
    }

    // Whether a place, from the centre of a body in its axes, is in the grass or near enough to press it: no farther above or below the ground than the blades are high there. It is the ground the blades stand
    // on, from the CPU copy they were uploaded from, which is also what Characters stand on. Where no grass draws nothing is there to tell, and it is let through.
    [HotPath]
    public bool Reaches(UniversePosition centre, double3 place)
    {
        var distance = Math.Sqrt((place.X * place.X) + (place.Y * place.Y) + (place.Z * place.Z));
        if (!(distance > 0))
        {
            return false;
        }

        var direction = place * (1 / distance);
        var face = CubeSphere.FaceOf(direction, out var s, out var t);
        foreach (var slice in _drawn)
        {
            var node = slice.Node;
            if (node.Face != face || slice.Layer!.Centre != centre)
            {
                continue;
            }

            // Where it is on the Node, in quads.
            var side = (double)(1L << node.Level);
            var (x, y) = (((s * side) - node.X) * SurfaceChunk.Quads, ((t * side) - node.Y) * SurfaceChunk.Quads);
            if (x < 0 || y < 0 || x > SurfaceChunk.Quads || y > SurfaceChunk.Quads)
            {
                continue;
            }

            var (i, j) = (Math.Min((int)x, SurfaceChunk.Quads - 1), Math.Min((int)y, SurfaceChunk.Quads - 1));
            var points = MemoryMarshal.Cast<byte, float4>(slice.Staged.AsSpan(FieldBytes, GroundBytes));
            var at = (j * SurfaceChunk.Samples) + i;
            var ground = BladePlacement.OnQuad(points[at].XYZ, points[at + 1].XYZ, points[at + SurfaceChunk.Samples].XYZ, points[at + SurfaceChunk.Samples + 1].XYZ, (float)(x - i), (float)(y - j));
            var above = ((place.X - slice.Offset.X - ground.X) * direction.X) + ((place.Y - slice.Offset.Y - ground.Y) * direction.Y) + ((place.Z - slice.Offset.Z - ground.Z) * direction.Z);
            BladePlacement.Texel(MemoryMarshal.Cast<byte, uint2>(slice.Staged.AsSpan(0, FieldBytes)), (float)x * BladePlacement.TileTexels, (float)y * BladePlacement.TileTexels, out _, out var height);
            return Math.Abs(above) <= Math.Max(height, LeastReach);
        }

        return true;
    }

    // In the Views pass's Prepare, once the groups' rows are known: the node table, and the gust field's offset from
    // the wind clock. meshCount is the GroupView table's first group row.
    [HotPath]
    public void Prepare(int meshCount, int atlasRow)
    {
        _atlasRow = atlasRow < 0 ? AtlasNone : (uint)atlasRow;
        if (_nodeRecords.Length < _drawn.Count)
        {
            Array.Resize(ref _nodeRecords, _drawn.Count * 2);
        }

        _nodeCount = 0;
        var groups = _content.Groups;
        var now = _content.Time.GetTimestamp();
        foreach (var slice in _drawn)
        {
            var row = groups.IndexOf(slice.Group!);
            var arrival = ArrivalOf(_content.Time, slice, now);
            _nodeRecords[_nodeCount++] = new NodeRecord
            {
                Field = slice.Buffer.Address,
                Ground = slice.Buffer.Address + FieldBytes,
                Hash = slice.Hash,
                Group = (uint)(meshCount + row),
                Place = _content.Interaction?.PlaceOf(slice.Layer, slice.Offset) ?? default,
                Up = new float4(slice.Up, arrival),
                East = new float4(slice.East, 0),
            };
            _gpu.CheckAddresses(_nodeRecords[_nodeCount - 1]);
        }
    }

    // In the Views pass before any View records: buffers for every View in this slot, grown only here, never while
    // the Frame's commands may already name the old ones. The slot's last Frame has finished, so its own are free; the
    // shared lists, which the other slot's Frame may still read, are retired and freed once no Frame can.
    public void BeginViews(int slot, int views)
    {
        views = Math.Max(views, 1);
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                DestroyLists(_retired[i].Lists);
                _retired.RemoveAt(i);
            }
        }

        if ((Distances, Cards) != _wantedFor)
        {
            _wantedFor = (Distances, Cards);
            _wanted = GrassLists.Of(Distances, Cards);
        }

        if (_lists.Views < views || _lists.Sizes != _wanted)
        {
            if (_lists.Views > 0)
            {
                _retired.Add((_frame, _lists));
            }

            _lists = new SharedLists
            {
                Views = Math.Max(views, _lists.Views),
                Sizes = _wanted,
                Items = CreateBuffer((long)Math.Max(views, _lists.Views) * _wanted.Items * GrassLists.ItemBytes, host: false, default),
                Blades = CreateBuffer((long)Math.Max(views, _lists.Views) * _wanted.Blades * BladeBytes, host: false, default),
            };
        }

        var frame = _frames[slot];
        if (frame.Views < views || frame.Nodes.Handle.IsNull())
        {
            Grow(slot, views);
        }
    }

    // In the Views pass, per View once its foliage pyramid is built: clears its counts, then the tile pass, the
    // dispatch's fix-up, the blade pass and the draws' fix-up, with barriers between and to the draws.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot, int view, in GrassInputs inputs, VkDescriptorSet pyramid, VkDescriptorSet shadows)
    {
        var frame = PrepareFrame(slot, view, inputs);
        var push = PushFor(frame, slot, view, inputs);
        ref var table = ref _device.PInvoke;
        if (_barrierFrame != _frame)
        {
            // The lists are both slots': the last Frame's passes and draws, earlier on the queue, read and wrote them.
            _barrierFrame = _frame;
            GpuArena.Barrier(
                _device, commands, VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.CopyBit,
                VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        }

        _frames[slot].Sizes = _lists.Sizes;
        table.vkCmdFillBuffer.Invoke(commands, frame.Counts.Handle, (Brutal.ByteSize64)(ulong)(view * CountWords * sizeof(uint)), (Brutal.ByteSize64)(ulong)(CountWords * sizeof(uint)), 0);
        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        var sets = stackalloc VkDescriptorSet[3];
        sets[0] = _materials.Set(slot);
        sets[1] = shadows;
        sets[2] = pyramid;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 3, sets, 0, null);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, AllStages, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _tiles);
        table.vkCmdDispatch.Invoke(commands, _nodeCount * TilesPerNode / 64, 1, 1);
        ComputeBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _dispatch);
        table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _blades);
        table.vkCmdDispatchIndirect.Invoke(commands, frame.Counts.Handle, (Brutal.ByteSize64)(ulong)(((view * CountWords) + 4) * sizeof(uint)));
        ComputeBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _draws);
        table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cards);
        table.vkCmdDispatch.Invoke(commands, (_lists.Sizes.Stemmed + _lists.Sizes.Quads + 63) / 64, 1, 1);
        if (_content.Interaction is { Current.Now: not 0 })
        {
            // Bends what the contacts press, over the kept blades and cards; while nothing is pressed they are as they grew.
            GpuArena.Barrier(
                _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
                VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.ComputeShaderBit,
                VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _press);
            table.vkCmdDispatchIndirect.Invoke(commands, frame.Counts.Handle, (Brutal.ByteSize64)(ulong)(((view * CountWords) + 30) * sizeof(uint)));
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit,
            VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit);
        if (view == 0)
        {
            _recorded[slot] = true;
        }
    }

    // Inside the pre-pass or the shading scope, after the foliage: the near and the far blades, each one counted
    // indirect draw.
    [HotPath]
    public void Draw(VkCommandBuffer commands, int slot, int view, in GrassInputs inputs, VkDescriptorSet shadows, ShadingPreset preset, bool prepass)
    {
        var frame = _frames[slot];
        var push = PushFor(frame, slot, view, inputs);
        ref var table = ref _device.PInvoke;
        var drawSets = stackalloc VkDescriptorSet[2];
        drawSets[0] = _materials.Set(slot);
        drawSets[1] = shadows;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 2, drawSets, 0, null);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipelines[(preset.Index * 2) + (prepass ? 1 : 0)]);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, AllStages, 0, sizeof(Push), &push);

        table.vkCmdBindIndexBuffer.Invoke(commands, _indices.Handle, (Brutal.ByteSize64)(ulong)_indexStart, VkIndexType.UInt16);
        DrawPair(commands, frame, view, 8, 5);

        // The cards: the stemmed heads' command (counts 19 to 23) and the quads' (25 to 29), six words apart, in one
        // indirect draw with the cards' pipeline.
        var pass = (ShadingPreset.All.Length * 2) + (preset.Index * 2) + (prepass ? 1 : 0);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipelines[pass]);
        DrawPair(commands, frame, view, 19, 6);
    }

    // Two of a View's draw commands, from a word of its counts and a stride of words apart. Counted, though the count, word
    // 7, is always 2: on lavapipe a plain indirect draw takes the count of the last counted one, and drew nothing after an
    // empty terrain phase (#311, docs/design/gpu-workarounds.md).
    [HotPath]
    private void DrawPair(VkCommandBuffer commands, in Frame frame, int view, int first, int stride)
    {
        var counts = (long)view * CountWords;
        _device.PInvoke.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, frame.Counts.Handle, (Brutal.ByteSize64)(ulong)((counts + first) * sizeof(uint)),
            frame.Counts.Handle, (Brutal.ByteSize64)(ulong)((counts + 7) * sizeof(uint)), 2, stride * sizeof(uint));
    }

    // After the Frame that last used a slot finished: what its counts say, for the walk's tests and the overlay.
    [HotPath]
    public void Collect(int slot)
    {
        var frame = _frames[slot];
        if (frame.Readback.Handle.IsNull() || !_copied[slot])
        {
            (Near, Far, Overflowed, StemmedCards, QuadCards) = (0, 0, false, 0, 0);
            return;
        }

        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(frame.Readback.Memory, default, (Brutal.ByteSize)(nuint)frame.Readback.Bytes), "vmaInvalidateAllocation");
        var counts = (uint*)frame.Readback.Mapped;
        var sizes = frame.Sizes;
        Near = (int)Math.Min(counts[1], (uint)sizes.Near);
        Far = (int)Math.Min(counts[2], (uint)sizes.Far);
        Overflowed = counts[3] != 0;
        StemmedCards = (int)Math.Min(counts[18], (uint)sizes.Stemmed);
        QuadCards = (int)Math.Min(counts[24], (uint)sizes.Quads);
        if (Probing && !frame.Probe.Handle.IsNull())
        {
            ReadProbe(frame, counts);
        }
    }

    // For the Gpu test's comparison with the CPU twin: while set, the first View's blades come back each Frame, each
    // with its Node and root, in Probe. Not for a hot path: it reads megabytes back.
    internal bool Probing { get; set; }

    internal List<BladeProbe> Probe { get; } = [];

    private void ReadProbe(in Frame frame, uint* counts)
    {
        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(frame.Probe.Memory, default, (Brutal.ByteSize)(nuint)frame.Probe.Bytes), "vmaInvalidateAllocation");
        Probe.Clear();
        var near = Math.Min(counts[1], (uint)frame.Sizes.Near);
        var far = Math.Min(counts[2], (uint)frame.Sizes.Far);
        var records = (byte*)frame.Probe.Mapped;
        for (var i = 0; i < near + far; i++)
        {
            var index = i < near ? i : frame.Sizes.Near + (i - near);
            var record = (float*)(records + ((long)index * BladeBytes));
            var row = (int)(((uint*)record)[3] & 0xFFFF);
            if (row < _probeNodes.Count)
            {
                Probe.Add(new BladeProbe(_probeNodes[row], new float3(record[0], record[1], record[2]), i < near));
            }
        }
    }

    // At the end of the Views pass: the first View's counts to the host.
    [HotPath]
    public void CopyCounts(VkCommandBuffer commands, int slot)
    {
        // A Frame whose first View grew no grass leaves nothing to count: Collect then reads zeros.
        var frame = _frames[slot];
        _copied[slot] = _recorded[slot] && !frame.Counts.Handle.IsNull();
        _recorded[slot] = false;
        if (!_copied[slot])
        {
            return;
        }

        // The compute fix-up's counts and the blades the draws read, to the copy; the copy to the host, which reads
        // them once the Frame's fence says it finished (Collect).
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.DrawIndirectBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferReadBit);
        var region = new VkBufferCopy { Size = (Brutal.ByteSize64)(ulong)(CountWords * sizeof(uint)) };
        _device.PInvoke.vkCmdCopyBuffer.Invoke(commands, frame.Counts.Handle, frame.Readback.Handle, 1, &region);
        if (Probing)
        {
            CopyProbe(commands, slot);
        }

        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
    }

    private void CopyProbe(VkCommandBuffer commands, int slot)
    {
        ref var frame = ref _frames[slot];
        var bytes = (long)(frame.Sizes.Near + frame.Sizes.Far) * BladeBytes;
        if (frame.Probe.Bytes < bytes)
        {
            DestroyBuffer(frame.Probe);
            frame.Probe = CreateBuffer(bytes, host: true, default, random: true);
        }

        // The node table's order this Frame, which the blades' rows name.
        _probeNodes.Clear();
        foreach (var slice in _drawn)
        {
            _probeNodes.Add(slice.Node);
        }

        var region = new VkBufferCopy { Size = (Brutal.ByteSize64)(ulong)bytes };
        _device.PInvoke.vkCmdCopyBuffer.Invoke(commands, _lists.Blades.Handle, frame.Probe.Handle, 1, &region);
    }

    public void UseSamples(VkPipelineCache cache, VkSampleCountFlags samples)
    {
        if (samples == _samples)
        {
            return;
        }

        DestroyDrawPipelines();
        _samples = samples;
        CreateDrawPipelines(cache);
    }

    private Frame PrepareFrame(int slot, int view, in GrassInputs inputs)
    {
        var frame = _frames[slot];

        // The node table, then this View's settings: the distances, the frustum, the gust field.
        var nodes = new Span<NodeRecord>(frame.Nodes.Mapped, Slots);
        _nodeRecords.AsSpan(0, Math.Min(_nodeCount, Slots)).CopyTo(nodes);
        if (_cameraPlaces.Length <= view)
        {
            Array.Resize(ref _cameraPlaces, (view + 1) * 2);
            Array.Resize(ref _lastCameraPlaces, (view + 1) * 2);
        }

        var axes = inputs.WindAxisX;
        var axisY = inputs.WindAxisY;
        var camera = inputs.CameraPlace;
        var place = new double2(Wrap(camera.X / GrassWind.Cell), Wrap(camera.Y / GrassWind.Cell));
        var last = _lastCameraPlaces[view] = _cameraPlaces[view] == default || inputs.AxesChosen ? place : _cameraPlaces[view];
        _cameraPlaces[view] = place;
        var settings = (ViewRecord*)frame.Settings.Mapped + view;
        var d = Distances;
        var c = Cards;
        var lay = _content.Interaction?.Current ?? default;
        var isPressed = lay.Now != 0;
        var hasBefore = isPressed && (!inputs.Follows || lay.HasBefore);
        var record = new ViewRecord
        {
            Distances = new float4(d.Rho0, d.Full, d.Knee, d.Far),
            Cards = new float4(c.FlowerRho, c.LeafRho, c.FlowerFar, c.LeafFar),
            Atlas = new uint4(_atlasRow, hasBefore ? 1u : 0u, GustsFor(slot, view).Gusts != _gpu.Zeros ? 1u : 0u, 0),
            LayEast = lay.East,
            LayNorth = lay.North,
            LayShift = inputs.Follows ? lay.Shift : new int4(lay.Shift.X, lay.Shift.Y, 0, 0),
            LayLive = lay.Live,
            LayLiveBefore = inputs.Follows ? lay.LiveBefore : lay.Live,
            LayNow = isPressed ? lay.Now : _content.Interaction!.AnyField,
            LayBefore = !isPressed ? _content.Interaction!.AnyField : inputs.Follows ? lay.Before : lay.Now,
            Planes = inputs.Planes,
            Wind = new float4((float)_content.Gusts.Offset, 0, (float)_content.Gusts.LastOffset, 0),
            WindAxes = new float4(axes, (float)(1 / GrassWind.Cell)),
            WindAxisY = new float4(axisY, (float)place.X),
            WindCamera = new float4((float)place.Y, 0, (float)last.X, (float)last.Y),
        };
        _gpu.CheckAddresses(record);
        *settings = record;

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(frame.Nodes.Memory, default, (Brutal.ByteSize)(nuint)frame.Nodes.Bytes), "vmaFlushAllocation");
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(frame.Settings.Memory, default, (Brutal.ByteSize)(nuint)frame.Settings.Bytes), "vmaFlushAllocation");
        return frame;
    }

    private static double Wrap(double cells)
    {
        var w = cells % GrassWind.Period;
        return w < 0 ? w + GrassWind.Period : w;
    }

    // Where a View's gusts are. While the game hands in no air, which its row tells the shader (GrassView.atlas): zeros for the header, which holds no
    // address, and for the 128 KB of texels a buffer that is as large.
    private (ulong Gusts, ulong Texels) GustsFor(int slot, int view) =>
        _content is { Air: not null, GustMaps: { } maps } && maps.AddressOf(view, slot) is { Header: not 0 } map ? map : (_gpu.Zeros, _content.Interaction!.AnyField);

    // The shared lists for this Frame's Quality, the slot's counts, settings and node table.
    private Push PushFor(Frame frame, int slot, int view, in GrassInputs inputs)
    {
        var (gusts, texels) = GustsFor(slot, view);
        var sizes = _lists.Sizes;
        return new Push
        {
            View = inputs.View,
            Groups = inputs.Groups,
            Nodes = frame.Nodes.Address,
            Items = _lists.Items.Address + (ulong)((long)view * sizes.Items * GrassLists.ItemBytes),
            Blades = _lists.Blades.Address + (ulong)((long)view * sizes.Blades * BladeBytes),
            Counts = frame.Counts.Address + (ulong)(view * CountWords * sizeof(uint)),
            Settings = frame.Settings.Address + (ulong)(view * sizeof(ViewRecord)),
            NodeCount = (uint)Math.Min(_nodeCount, Slots),
            NearCapacity = (uint)sizes.Near,
            FarCapacity = (uint)sizes.Far,
            FarFirst = (uint)sizes.Near,
            Area = inputs.Area,
            Levels = inputs.Levels,
            ItemCapacity = (uint)sizes.Items,
            StemmedCapacity = (uint)sizes.Stemmed,
            StemmedFirst = (uint)(sizes.Near + sizes.Far),
            QuadCapacity = (uint)sizes.Quads,
            QuadFirst = (uint)(sizes.Near + sizes.Far + sizes.Stemmed),
            Gusts = gusts,
            GustTexels = texels,
        };
    }

    private Frame Grow(int slot, int views)
    {
        var old = _frames[slot];
        DestroyFrame(old);
        var frame = new Frame
        {
            Views = views,
            Nodes = CreateBuffer(Slots * sizeof(NodeRecord), host: true, default),
            Settings = CreateBuffer(views * sizeof(ViewRecord), host: true, default),
            Counts = CreateBuffer(views * CountWords * sizeof(uint), host: false, VkBufferUsageFlags.IndirectBufferBit),
            Readback = CreateBuffer(CountWords * sizeof(uint), host: true, default, random: true),
        };
        _frames[slot] = frame;
        return frame;
    }

    private void ComputeBarrier(VkCommandBuffer commands) => GpuArena.Barrier(
        _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
        VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);

    private VkPipeline CreateCompute(VkPipelineCache cache, ReadOnlySpan<byte> entryPoint)
    {
        fixed (byte* name = entryPoint)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Name = name },
                Layout = _layout,
            };
            return _modules[0].CreateCompute(cache, info);
        }
    }

    private void CreateDrawPipelines(VkPipelineCache cache)
    {
        for (var preset = 0; preset < _modules.Length; preset++)
        {
            _pipelines[preset * 2] = CreateDraw(cache, _modules[preset], preset, "bladeVertex\0"u8, "bladeFragment\0"u8, prepass: false, _layout);
            _pipelines[(preset * 2) + 1] = CreateDraw(cache, _modules[preset], preset, "bladePrepassVertex\0"u8, "bladePrepass\0"u8, prepass: true, _layout);
            var stemmed = (ShadingPreset.All.Length * 2) + (preset * 2);
            _pipelines[stemmed] = CreateDraw(cache, _modules[preset], preset, "cardVertex\0"u8, "cardFragment\0"u8, prepass: false, _layout);
            _pipelines[stemmed + 1] = CreateDraw(cache, _modules[preset], preset, "cardPrepassVertex\0"u8, "cardPrepass\0"u8, prepass: true, _layout);
        }
    }

    private void DestroyDrawPipelines()
    {
        for (var i = 0; i < _pipelines.Length; i++)
        {
            if (!_pipelines[i].IsNull())
            {
                _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _pipelines[i], null);
                _pipelines[i] = default;
            }
        }
    }

    // As the foliage's pipelines: double-sided, the pre-pass writing depth, normal, material and motion, the shading
    // testing depth EQUAL and writing colour alone.
    private VkPipeline CreateDraw(VkPipelineCache cache, PipelineShader module, int preset, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, bool prepass, VkPipelineLayout layout)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var presetValue = (uint)preset;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &presetValue };
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Name = vertex, SpecializationInfo = &specialization };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Name = fragment, SpecializationInfo = &specialization };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill,
                CullMode = VkCullModeFlags.None,
                FrontFace = VkFrontFace.CounterClockwise,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = _samples };
            var stencil = (RenderTargets.AspectOf(_depthFormat) & VkImageAspectFlags.StencilBit) != 0;
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = prepass,
                DepthCompareOp = prepass ? VkCompareOp.Greater : VkCompareOp.Equal,
                StencilTestEnable = stencil && prepass,

                // Grass counts as ground: the Anime lines found an edge along nearly every blade (#280).
                Front = ViewPass.StencilWrite(ground: true),
                Back = ViewPass.StencilWrite(ground: true),
            };
            var blendAttachments = stackalloc VkPipelineColorBlendAttachmentState[ThinGBuffer.Targets];
            blendAttachments[0] = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = prepass
                    ? VkColorComponentFlags.RBit | VkColorComponentFlags.GBit
                    : VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            blendAttachments[1] = blendAttachments[0];
            blendAttachments[2] = blendAttachments[0];
            var colorCount = prepass ? ThinGBuffer.Targets : 1;
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = colorCount, Attachments = blendAttachments };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var colorFormats = stackalloc VkFormat[ThinGBuffer.Targets];
            colorFormats[0] = prepass ? ThinGBuffer.NormalFormat : _sceneFormat;
            colorFormats[1] = ThinGBuffer.MaterialFormat;
            colorFormats[2] = ThinGBuffer.MotionFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = colorCount,
                ColorAttachmentFormats = colorFormats,
                DepthAttachmentFormat = _depthFormat,
                StencilAttachmentFormat = stencil ? _depthFormat : VkFormat.Undefined,
            };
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
                DepthStencilState = &depthState,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = layout,
            };
            return module.CreateGraphics(cache, info);
        }
    }

    private Buffer CreateBuffer(long bytes, bool host, VkBufferUsageFlags extra, bool random = false)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.ShaderDeviceAddressBit | extra,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = host
            ? new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = (random ? VmaAllocationCreateFlags.HostAccessRandomBit : VmaAllocationCreateFlags.HostAccessSequentialWriteBit) | VmaAllocationCreateFlags.MappedBit,
            }
            : new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private void DestroyBuffer(in Buffer buffer)
    {
        if (!buffer.Handle.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(buffer.Handle, buffer.Memory);
        }
    }

    private void DestroyLists(in SharedLists lists)
    {
        DestroyBuffer(lists.Items);
        DestroyBuffer(lists.Blades);
    }

    private void DestroyFrame(in Frame frame)
    {
        DestroyBuffer(frame.Nodes);
        DestroyBuffer(frame.Settings);
        DestroyBuffer(frame.Counts);
        DestroyBuffer(frame.Readback);
        DestroyBuffer(frame.Probe);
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
        foreach (var frame in _frames)
        {
            DestroyFrame(frame);
        }

        DestroyLists(_lists);
        foreach (var (_, lists) in _retired)
        {
            DestroyLists(lists);
        }

        foreach (var slice in _slices)
        {
            if (slice is not null)
            {
                DestroyBuffer(slice.Buffer);
            }
        }

        DestroyBuffer(_indices);
        DestroyDrawPipelines();
        foreach (var pipeline in (ReadOnlySpan<VkPipeline>)[_tiles, _dispatch, _blades, _draws, _cards, _press])
        {
            if (!pipeline.IsNull())
            {
                table.vkDestroyPipeline.Invoke(handle, pipeline, null);
            }
        }

        if (!_layout.IsNull())
        {
            table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        }


        if (!_shadowSetLayout.IsNull())
        {
            table.vkDestroyDescriptorSetLayout.Invoke(handle, _shadowSetLayout, null);
        }

    }

    internal enum SliceState
    {
        Free,
        Uploading,
        Arrived,
        Drawn,
        Retiring,
    }

    // One Node's field slot: its device buffer and the CPU copy it uploads from.
    internal sealed class Slice(Buffer buffer, byte[] staged)
    {
        public readonly Buffer Buffer = buffer;
        public readonly byte[] Staged = staged;

        // Counts each Node staged into the slot, so what its staged ground holds is told apart from before (GroundCover).
        public long Generation;
        public GrassLayer? Layer;
        public NodeId Node;
        public uint Hash;
        public UniversePosition Origin;
        public double3 Offset;
        public float3 Up;
        public float3 East;
        public int Uploaded;
        public SliceState State;
        public long RetiredAt;
        public long ArrivedAt;
        public InstanceGroup? Group;
    }

    // A frame slot's own buffers, and the list sizes its last Frame recorded with, which its counts are clamped to.
    private struct Frame
    {
        public int Views;
        public GrassLists Sizes;
        public Buffer Nodes;
        public Buffer Settings;
        public Buffer Counts;
        public Buffer Readback;
        public Buffer Probe;
    }

    // The blade and work-item lists, every View's, for both slots.
    private struct SharedLists
    {
        public int Views;
        public GrassLists Sizes;
        public Buffer Items;
        public Buffer Blades;
    }

    internal readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, ulong address, long bytes)
    {
        public VkBuffer Handle { get; } = handle;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }

    // grass.slang's GrassNode, 64 bytes.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeRecord : IAddressRecord
    {
        public ulong Field;
        public ulong Ground;
        public uint Hash;
        public uint Group;
        public float2 Place;
        public float4 Up;
        public float4 East;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Field) ? nameof(Field) :
            GpuDevice.IsNull(Ground) ? nameof(Ground) : null;
    }

    // grass.slang's GrassView, 224 bytes.
    [StructLayout(LayoutKind.Sequential)]
    private struct ViewRecord : IAddressRecord
    {
        public float4 Distances;
        public float4 Planes;
        public float4 Wind;
        public float4 WindAxes;
        public float4 WindAxisY;
        public float4 WindCamera;
        public float4 Cards;
        public uint4 Atlas;
        public float4 LayEast;
        public float4 LayNorth;
        public int4 LayShift;
        public int4 LayLive;
        public int4 LayLiveBefore;
        public ulong LayNow;
        public ulong LayBefore;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(LayNow) ? nameof(LayNow) :
            GpuDevice.IsNull(LayBefore) ? nameof(LayBefore) : null;
    }

    // grass.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong View;
        public ulong Groups;
        public ulong Nodes;
        public ulong Items;
        public ulong Blades;
        public ulong Counts;
        public ulong Settings;
        public uint NodeCount;
        public uint NearCapacity;
        public uint FarCapacity;
        public uint FarFirst;
        public int2 Area;
        public uint Levels;
        public uint ItemCapacity;
        public uint StemmedCapacity;
        public uint StemmedFirst;
        public uint QuadCapacity;
        public uint QuadFirst;
        public ulong Gusts;
        public ulong GustTexels;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(View) ? nameof(View) :
            GpuDevice.IsNull(Groups) ? nameof(Groups) :
            GpuDevice.IsNull(Nodes) ? nameof(Nodes) :
            GpuDevice.IsNull(Items) || Items == zeros ? nameof(Items) :
            GpuDevice.IsNull(Blades) || Blades == zeros ? nameof(Blades) :
            GpuDevice.IsNull(Counts) || Counts == zeros ? nameof(Counts) :
            GpuDevice.IsNull(Settings) ? nameof(Settings) :
            GpuDevice.IsNull(Gusts) ? nameof(Gusts) :
            GpuDevice.IsNull(GustTexels) ? nameof(GustTexels) : null;
    }
}

// One blade the probe read back: its Node, its root in the Node's frame, and whether it drew in the near list.
internal readonly record struct BladeProbe(NodeId Node, float3 Root, bool Near);

// What the Views pass hands the grass for one View: its constants and group transforms, its frustum, pyramid and size,
// and the gust field's axes and the camera's place on them.
// Follows: whether the View continues its last Frame; else its grass was pressed then as it is now.
// AxesChosen: the gust field's axes were chosen again this Frame, so the last Frame's place, on the old ones, is dropped.
internal readonly record struct GrassInputs(
    ulong View, ulong Groups, float4 Planes, int2 Area, uint Levels, float3 WindAxisX, float3 WindAxisY, double2 CameraPlace, bool AxesChosen, bool Follows);
