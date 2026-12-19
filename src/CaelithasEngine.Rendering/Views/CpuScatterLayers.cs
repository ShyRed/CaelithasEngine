using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>One variant of a CPU Scatter layer as <see cref="Renderer.AddScatter(SurfaceScatter, UniversePosition, ReadOnlySpan{ScatterVariant})"/> takes it.</summary>
/// <param name="Species">
/// Which variants of the same layer stand in for each other: an instance whose own mesh is missing draws a sibling's of
/// the same species, such as another oak (docs/design/progressive-content.md). Any number; equal means the same species.
/// </param>
/// <param name="Kind">What its mesh's vertices carry: <see cref="VertexKind.Foliage"/> for a tree's or a bush's, which
/// sway and draw with the foliage.</param>
public readonly record struct ScatterVariant(int Species, VertexKind Kind);

/// <summary>
/// The CPU Scatter Layers of one Scatter, such as trees, bushes and rocks, drawn Node by Node as
/// <see cref="SurfaceScatter.Place"/> placed them (<see cref="Renderer.AddScatter(SurfaceScatter, UniversePosition, ReadOnlySpan{ScatterVariant})"/>):
/// one Instance Group per Node, each instance turned about its chunk's up axis and scaled as placed.
/// </summary>
/// <remarks>
/// <para>
/// Each variant is a slot that its mesh fills when it exists (<see cref="SetVariant"/>), before or after Nodes are
/// placed, so placements, which are Gameplay Output, never wait for meshes (ADR 0031). Until then its instances draw a
/// <b>Stand-in</b>: a sibling of the same layer and species whose mesh is resident, or nothing when none is. When what a
/// slot draws changes under placed instances, the new mesh fades in over <see cref="ArrivalSeconds"/> with the Fade
/// Band's dither while the one it replaces fades out, in every View; shadow cascades swap at the fade's midpoint. A
/// Node placed fades in the same way from nothing, from the first Frame it draws.
/// </para>
/// <para>
/// Owned by the main thread. <see cref="Place"/> copies the chunk's instances at once, so the chunk may be reused
/// straight after; the Node draws once its records have reached the GPU, a Frame or a few later. Placing and removing
/// allocate nothing once the scratch records, the Node pool and the renderer's group pool have grown to the largest Node.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var forest = renderer.AddScatter(scatter, new UniversePosition(body, default), [new(0, VertexKind.Foliage), new(0, VertexKind.Foliage), new(1, VertexKind.Static)]);
/// scatter.Place(ground, chunk); // on a worker
/// forest.Place(chunk);          // on the main thread: the first oak draws nothing yet
/// forest.SetVariant(1, oak);    // both oak variants draw it, fading in; variant 0 later fades to its own
/// forest.Remove(chunk.Node);    // once the player has walked away
/// </code>
/// </example>
public sealed class CpuScatterLayers
{
    /// <summary>How long an arrival fades, in seconds of the renderer's clock, as Unreal's dithered Detail Level fade does.</summary>
    public const double ArrivalSeconds = InstanceCull.ArrivalSeconds;

    private readonly Renderer _renderer;
    private readonly Dictionary<NodeId, Node> _nodes = [];
    private readonly Stack<Node> _freeNodes = new();
    private readonly Mesh[] _slots;
    private readonly int[] _species;
    private readonly int[] _layerOf;
    private readonly int[] _firstVariant;
    private readonly float[] _sinks;
    private InstanceRecord[] _records = new InstanceRecord[1024];

    internal CpuScatterLayers(Renderer renderer, SurfaceScatter scatter, UniversePosition centre, Mesh[] slots, ReadOnlySpan<ScatterVariant> variants, int[] firstVariant)
    {
        _renderer = renderer;
        Scatter = scatter;
        Centre = centre;
        _slots = slots;
        _firstVariant = firstVariant;
        _sinks = new float[scatter.CpuLayers];
        _species = new int[variants.Length];
        _layerOf = new int[variants.Length];
        for (var v = 0; v < variants.Length; v++)
        {
            _species[v] = variants[v].Species;
        }

        for (var layer = 0; layer < firstVariant.Length; layer++)
        {
            var end = layer + 1 < firstVariant.Length ? firstVariant[layer + 1] : variants.Length;
            for (var v = firstVariant[layer]; v < end; v++)
            {
                _layerOf[v] = layer;
            }
        }
    }

    /// <summary>The Scatter whose CPU layers these are.</summary>
    public SurfaceScatter Scatter { get; }

    /// <summary>The body's centre: chunk origins are offsets from it in its frame's axes.</summary>
    public UniversePosition Centre { get; }

    /// <summary>The variants of every CPU layer, layer by layer.</summary>
    public int Variants => _slots.Length;

    /// <summary>The Nodes placed.</summary>
    public int Nodes => _nodes.Count;

    /// <summary>The instances the placed Nodes hold.</summary>
    public long Instances { get; private set; }

    /// <summary>The placed Nodes whose instances have reached the GPU, so that Views draw them.</summary>
    public int Drawn
    {
        get
        {
            var drawn = 0;
            foreach (var node in _nodes.Values)
            {
                drawn += node.Group.Uploaded ? 1 : 0;
            }

            return drawn;
        }
    }

    /// <summary>The placed instances that drew themselves or a Stand-in in the last Frame, on the GPU or on their way.</summary>
    public long Shown
    {
        get
        {
            var shown = 0L;
            foreach (var slot in _slots)
            {
                shown += slot.Target is null ? 0 : slot.Placed;
            }

            return shown;
        }
    }

    /// <summary>
    /// Whether every placed instance drew itself or a Stand-in in the last Frame: no variant with instances drew nothing.
    /// With <see cref="Drawn"/> equal to <see cref="Nodes"/>, the layers are Visible (<c>Readiness.Visible</c>).
    /// </summary>
    public bool Showing
    {
        get
        {
            foreach (var slot in _slots)
            {
                if (slot.Placed > 0 && slot.Target is null)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Whether every placed Node within <paramref name="metres"/> of <paramref name="direction"/> along the ground draws
    /// whole: its instances on the GPU, and every instance drawing its own mesh or a Stand-in, fading in or not. The near
    /// part of Visible (<c>Readiness.Visible</c>). Fades never gate it: a test's clock may stand still while it waits.
    /// </summary>
    /// <param name="direction">Where the eye is, a direction from <see cref="Centre"/> in its frame's axes.</param>
    /// <param name="metres">How far along the ground from it a Node's origin may lie and still count: its angle from the
    /// direction times its distance from the centre.</param>
    [HotPath]
    public bool ShowsWithin(double3 direction, double metres)
    {
        var length = Math.Sqrt(double3.Dot(direction, direction));
        foreach (var node in _nodes.Values)
        {
            var origin = node.Origin;
            var radius = Math.Sqrt(double3.Dot(origin, origin));
            var cos = radius > 0 && length > 0 ? Math.Clamp(double3.Dot(origin, direction) / (radius * length), -1, 1) : 1;
            if (Math.Acos(cos) * radius > metres)
            {
                continue;
            }

            if (!node.Group.Uploaded)
            {
                return false;
            }

            var scales = node.Scales;
            for (var v = 0; v < scales.Length; v++)
            {
                if (scales[v] > 0 && _slots[v].Target is null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Whether a placed Node on the GPU draws an instance of <paramref name="layer"/>, its own mesh or a Stand-in.</summary>
    /// <param name="layer">The CPU layer, from 0 to <see cref="SurfaceScatter.CpuLayers"/> less one.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not a CPU layer.</exception>
    [HotPath]
    public bool Draws(int layer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, _sinks.Length);
        var first = _firstVariant[layer];
        var end = layer + 1 < _firstVariant.Length ? _firstVariant[layer + 1] : _slots.Length;
        foreach (var node in _nodes.Values)
        {
            if (!node.Group.Uploaded)
            {
                continue;
            }

            for (var v = first; v < end; v++)
            {
                if (node.Scales[v] > 0 && _slots[v].Target is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal bool Removed;

    internal ReadOnlySpan<Mesh> Slots => _slots;

    /// <summary>The mesh <see cref="SetVariant"/> gave a variant, or null while it has none.</summary>
    /// <param name="variant">The variant, from 0 to <see cref="Variants"/> less one, layer by layer.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="variant"/> is not a variant.</exception>
    public Mesh? Variant(int variant)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(variant, _slots.Length);
        return _slots[variant].Own;
    }

    /// <summary>
    /// Fills a variant's slot with its mesh: its instances, placed or placed later, draw it from the first Frame it is
    /// resident, fading in where they drew a Stand-in or nothing, and the siblings of its species still missing their
    /// own draw it as their Stand-in. Setting another mesh later swaps it the same way.
    /// </summary>
    /// <param name="variant">The variant, from 0 to <see cref="Variants"/> less one, layer by layer.</param>
    /// <param name="mesh">Its mesh, with the vertex kind its <see cref="ScatterVariant"/> named: a tree's from
    /// <see cref="Renderer.CreateMesh(Procedural.Trees.TreeBundle, ReadOnlySpan{Materials.Material})"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="variant"/> is not a variant.</exception>
    /// <exception cref="ArgumentException">The mesh's vertex kind is not the variant's.</exception>
    /// <exception cref="ObjectDisposedException">The mesh was disposed of.</exception>
    /// <exception cref="InvalidOperationException">The layers were removed.</exception>
    public void SetVariant(int variant, Mesh mesh)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(variant, _slots.Length);
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.ThrowIfDisposed();
        if (Removed)
        {
            throw new InvalidOperationException("These Scatter Layers were removed from the renderer.");
        }

        var slot = _slots[variant];
        if (mesh.IsProxy || mesh.VertexKind != slot.VertexKind)
        {
            throw new ArgumentException($"Variant {variant} draws {slot.VertexKind} meshes, not {mesh.VertexKind} ones.", nameof(mesh));
        }

        slot.Own = mesh;

        // Every sibling of its species takes the lowest variant with a mesh as its Stand-in.
        var layer = _layerOf[variant];
        var species = _species[variant];
        for (var v = 0; v < _slots.Length; v++)
        {
            if (_layerOf[v] != layer || _species[v] != species)
            {
                continue;
            }

            Mesh? standIn = null;
            for (var u = 0; u < _slots.Length && standIn is null; u++)
            {
                if (u != v && _layerOf[u] == layer && _species[u] == species)
                {
                    standIn = _slots[u].Own;
                }
            }

            _slots[v].StandIn = standIn;
        }
    }

    /// <summary>
    /// How much each variant is wanted now: its largest instance scale over its distance from <paramref name="eye"/> among
    /// the placed Nodes, as a projected size, 0 for a variant with no instance placed. A Generator's priority, so the
    /// meshes nearest and largest on screen come first.
    /// </summary>
    /// <param name="eye">The eye as an offset from <see cref="Centre"/> in its frame's axes, in metres.</param>
    /// <param name="sizes">Receives one size per variant.</param>
    /// <exception cref="ArgumentException"><paramref name="sizes"/> does not hold one per variant.</exception>
    [HotPath]
    public void Wanted(double3 eye, Span<float> sizes)
    {
        if (sizes.Length != _slots.Length)
        {
            throw new ArgumentException($"There are {_slots.Length} variants and room for {sizes.Length} sizes.", nameof(sizes));
        }

        sizes.Clear();
        foreach (var node in _nodes.Values)
        {
            var d = node.Origin - eye;
            var distance = (float)Math.Max(1, Math.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z)));
            var scales = node.Scales;
            for (var v = 0; v < sizes.Length; v++)
            {
                sizes[v] = MathF.Max(sizes[v], scales[v] / distance);
            }
        }
    }

    /// <summary>
    /// Sets how deep a layer's instances sit below their ground points, in metres at scale 1 along the Node's up axis,
    /// so that a rock's underside stays buried where the ground slopes away from it. Nodes placed from now on use it.
    /// </summary>
    /// <param name="layer">The CPU layer, from 0 to <see cref="SurfaceScatter.CpuLayers"/> less one.</param>
    /// <param name="metres">How deep; negative raises the instances.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not a CPU layer.</exception>
    public void SetSink(int layer, float metres)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, _sinks.Length);
        _sinks[layer] = metres;
    }

    /// <summary>
    /// Draws <paramref name="placed"/>'s CPU layers on its Node, replacing any earlier placement there. A Node with no
    /// instances draws nothing.
    /// </summary>
    /// <param name="placed">The Node's CPU layers, placed by <see cref="Scatter"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="placed"/> is another Scatter's.</exception>
    /// <exception cref="InvalidOperationException">The layers were removed.</exception>
    [HotPath]
    public void Place(ScatterChunk placed)
    {
        ArgumentNullException.ThrowIfNull(placed);
        if (Removed)
        {
            throw new InvalidOperationException("These Scatter Layers were removed from the renderer.");
        }

        if (placed.Scatter != Scatter)
        {
            throw new ArgumentException("The chunk was placed by another Scatter.", nameof(placed));
        }

        Remove(placed.Node);
        var all = placed.Instances.Length;
        if (all == 0)
        {
            return;
        }

        if (_records.Length < all)
        {
            Grow(all);
        }

        var node = RentNode();
        var scales = node.Scales;
        Array.Clear(scales);

        // A turn about the mesh's up axis by the instance's turn, then the base from the mesh's axes (x east, y up,
        // z east × up) into the body's: the GPU Scatter's convention (scatter.slang), so a variant faces alike in both.
        var b = GpuScatter.BaseOf(placed.East, placed.Up);
        var up = new float3((float)placed.Up.X, (float)placed.Up.Y, (float)placed.Up.Z);
        var count = 0;
        for (var layer = 0; layer < Scatter.CpuLayers; layer++)
        {
            var first = _firstVariant[layer];
            var sink = _sinks[layer];
            foreach (ref readonly var instance in placed.Layer(layer))
            {
                var variant = first + instance.Variant;
                var slot = _slots[variant];
                slot.Placed++;
                scales[variant] = MathF.Max(scales[variant], instance.Scale);
                var half = instance.Turn * MathF.PI;
                var (s, c) = MathF.SinCos(half);
                var q = new doubleQuat(
                    (b.W * 0) + (b.X * c) + (b.Y * 0) - (b.Z * s),
                    (b.W * s) - (b.X * 0) + (b.Y * c) + (b.Z * 0),
                    (b.W * 0) + (b.X * s) - (b.Y * 0) + (b.Z * c),
                    (b.W * c) - (b.X * 0) - (b.Y * s) - (b.Z * 0));
                _records[count++] = new InstanceRecord(instance.Position - (up * (sink * instance.Scale)), q, instance.Scale, slot.Row, new float3(1), foliage: slot.VertexKind == VertexKind.Foliage);
            }
        }

        node.Group = _renderer.AddInstances(Centre with { Offset = Centre.Offset + placed.Origin }, _records.AsSpan(0, count), fades: true);
        node.Origin = placed.Origin;
        _nodes[placed.Node] = node;
        Instances += count;
    }

    /// <summary>Stops drawing the layers on <paramref name="node"/> and frees its instances.</summary>
    /// <returns>Whether they were placed there.</returns>
    [HotPath]
    public bool Remove(NodeId node)
    {
        if (!_nodes.Remove(node, out var placed))
        {
            return false;
        }

        Forget(placed);
        return true;
    }

    // A Node from the pool, which grows while more Nodes are placed than ever before.
    private Node RentNode() => _freeNodes.TryPop(out var free) ? free : new Node(_slots.Length);

    // Room for a Node of count instances: grows while the largest Node is new, then never again.
    private void Grow(int count) => _records = new InstanceRecord[Math.Max(count, _records.Length * 2)];

    // A Node's instances leave its slots' counts and the GPU; its object is reused.
    private void Forget(Node node)
    {
        var group = node.Group;
        Instances -= group.Count;
        var rows = group.MeshRows;
        var counts = group.MeshCounts;
        for (var k = 0; k < rows.Length; k++)
        {
            foreach (var slot in _slots)
            {
                if (slot.Row == rows[k])
                {
                    slot.Placed -= counts[k];
                }
            }
        }

        _renderer.RemoveInstances(group);
        _freeNodes.Push(node);
    }

    internal void RemoveAll()
    {
        foreach (var node in _nodes.Values)
        {
            Forget(node);
        }

        _nodes.Clear();
        Instances = 0;
    }

    // A placed Node: its group, its origin from the centre, and each variant's largest instance scale, 0 where it has none.
    private sealed class Node(int variants)
    {
        public InstanceGroup Group = null!;
        public double3 Origin;
        public readonly float[] Scales = new float[variants];
    }
}
