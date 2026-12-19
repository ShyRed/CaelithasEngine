using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// The CPU Scatter Layers of one Scatter, such as trees, bushes and rocks, drawn Node by Node as
/// <see cref="SurfaceScatter.Place"/> placed them (<see cref="Renderer.AddScatter(SurfaceScatter, UniversePosition, ReadOnlySpan{Mesh})"/>):
/// one Instance Group per Node, each instance turned about its chunk's up axis and scaled as placed.
/// </summary>
/// <remarks>
/// Owned by the main thread. <see cref="Place"/> copies the chunk's instances at once, so the chunk may be reused
/// straight after; the Node draws once its records have reached the GPU, a Frame or a few later. Placing and removing
/// allocate nothing once the scratch records and the renderer's group pool have grown to the largest Node.
/// </remarks>
/// <example>
/// <code>
/// var forest = renderer.AddScatter(scatter, new UniversePosition(body, default), [oak, spruce, birch, hazel, boulder]);
/// forest.SetSink(rockLayer, 0.08f);
/// scatter.Place(ground, chunk); // on a worker
/// forest.Place(chunk);          // on the main thread
/// forest.Remove(chunk.Node);    // once the player has walked away
/// </code>
/// </example>
public sealed class CpuScatterLayers
{
    private readonly Renderer _renderer;
    private readonly Dictionary<NodeId, InstanceGroup> _nodes = [];
    private readonly Mesh[] _meshes;
    private readonly int[] _firstVariant;
    private readonly float[] _sinks;
    private InstanceRecord[] _records = new InstanceRecord[1024];

    internal CpuScatterLayers(Renderer renderer, SurfaceScatter scatter, UniversePosition centre, Mesh[] meshes, int[] firstVariant)
    {
        _renderer = renderer;
        Scatter = scatter;
        Centre = centre;
        _meshes = meshes;
        _firstVariant = firstVariant;
        _sinks = new float[scatter.CpuLayers];
    }

    /// <summary>The Scatter whose CPU layers these are.</summary>
    public SurfaceScatter Scatter { get; }

    /// <summary>The body's centre: chunk origins are offsets from it in its frame's axes.</summary>
    public UniversePosition Centre { get; }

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
            foreach (var group in _nodes.Values)
            {
                drawn += group.Uploaded ? 1 : 0;
            }

            return drawn;
        }
    }

    internal bool Removed;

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
                var mesh = _meshes[first + instance.Variant];
                var half = instance.Turn * MathF.PI;
                var (s, c) = MathF.SinCos(half);
                var q = new doubleQuat(
                    (b.W * 0) + (b.X * c) + (b.Y * 0) - (b.Z * s),
                    (b.W * s) - (b.X * 0) + (b.Y * c) + (b.Z * 0),
                    (b.W * 0) + (b.X * s) - (b.Y * 0) + (b.Z * c),
                    (b.W * c) - (b.X * 0) - (b.Y * s) - (b.Z * 0));
                _records[count++] = new InstanceRecord(instance.Position - (up * (sink * instance.Scale)), q, instance.Scale, mesh.Row, new float3(1), foliage: mesh.VertexKind == VertexKind.Foliage);
            }
        }

        var group = _renderer.AddInstances(Centre with { Offset = Centre.Offset + placed.Origin }, _records.AsSpan(0, count));
        _nodes[placed.Node] = group;
        Instances += count;
    }

    /// <summary>Stops drawing the layers on <paramref name="node"/> and frees its instances.</summary>
    /// <returns>Whether they were placed there.</returns>
    [HotPath]
    public bool Remove(NodeId node)
    {
        if (!_nodes.Remove(node, out var group))
        {
            return false;
        }

        Instances -= group.Count;
        _renderer.RemoveInstances(group);
        return true;
    }

    // Room for a Node of count instances: grows while the largest Node is new, then never again.
    private void Grow(int count) => _records = new InstanceRecord[Math.Max(count, _records.Length * 2)];

    internal void RemoveAll()
    {
        foreach (var group in _nodes.Values)
        {
            _renderer.RemoveInstances(group);
        }

        _nodes.Clear();
        Instances = 0;
    }
}
