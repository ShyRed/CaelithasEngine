using System.Runtime.InteropServices;
using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics;

/// <summary>Says what stands on each Surface Chunk of collision ground, such as the trees and rocks of a Scatter or a game's own
/// rule. Give it to <see cref="GroundColliderOptions.Sources"/>.</summary>
/// <remarks>
/// <para>
/// A chunk comes with everything on it or not at all, so nobody can already stand on it where a trunk appears. What is on it goes with
/// it. A trunk or a low limb at its border reaches into the chunk beside it, though: who stands right there when it comes is pushed
/// aside, over some steps.
/// </para>
/// <para>
/// Keep each <see cref="PhysicsDescription"/> and hand out the same object again: its shape is made once for each object, not for
/// each thing that stands somewhere. A new one each time costs a new shape each time.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // A post every ten metres along a road, as a rule of a game's own.
/// sealed class Posts(PhysicsDescription post) : IGroundColliderSource
/// {
///     public GroundState StateOf(NodeId node, IExactGround ground) => ground.StateOf(node);
///
///     public bool TryCollect(NodeId node, IExactGround ground, ChunkColliders into)
///     {
///         if (!ground.TryGround(node, out var surface)) { return false; }
///         foreach (var place in Road.PlacesOn(node, surface)) { into.Add(post, place); }
///         return true;
///     }
/// }
/// </code>
/// </example>
public interface IGroundColliderSource
{
    /// <summary>Whether all it needs for a Node is there. Asked each Frame while a chunk waits for it, from any
    /// thread, so keep it cheap.</summary>
    /// <returns><see cref="GroundState.Missing"/> holds the whole chunk back; <see cref="GroundState.Failed"/> lets it come without
    /// this source's things.</returns>
    GroundState StateOf(NodeId node, IExactGround ground);

    /// <summary>Adds what stands on a Node. Called on Generation threads, for several Nodes at once.</summary>
    /// <remarks>Each thing belongs to one Node, the one its place is on: a Node beside it doesn't add it too. If this throws, the chunk
    /// comes without this source's things, and the log says so once.</remarks>
    /// <param name="node">The Node.</param>
    /// <param name="ground">The body's exact ground.</param>
    /// <param name="into">What to add to; only valid during the call.</param>
    /// <returns>False when something it needs was let go of since <see cref="StateOf"/>: it is asked again.</returns>
    bool TryCollect(NodeId node, IExactGround ground, ChunkColliders into);
}

/// <summary>Collects what stands on one Surface Chunk (<see cref="IGroundColliderSource"/>) and makes one body of each set of layers of
/// it, however many things there are.</summary>
/// <remarks>Owned by one worker at a time. It keeps the shapes of the descriptions it has met, so the same tree is made once, and
/// starts anew between two chunks when they are more than a landscape has.</remarks>
public sealed class ChunkColliders
{
    /// <summary>The most different sets of layers on one chunk.</summary>
    public const int MostLayerSets = 8;

    // A forest has some dozens of variants. Past this they are another body's by now, or a source makes new ones each time.
    private const int MostShapes = 512;

    private readonly Dictionary<PhysicsDescription, Shape?> _shapes = [];
    private readonly List<Placed> _placed = [];
    private readonly List<LayerMask> _layerSets = [];

    internal ChunkColliders()
    {
    }

    /// <summary>How many things were added that have colliders.</summary>
    public int Count => _placed.Count;

    /// <summary>Adds something that stands on the chunk.</summary>
    /// <param name="description">Its colliders. One without any is fine, and adds nothing.</param>
    /// <param name="place">Where its own origin is, in the body's frame.</param>
    /// <param name="rotation">How it is turned; not at all when null.</param>
    /// <param name="scale">Its size against the description's.</param>
    /// <param name="layers">The layers it is on; <see cref="Layers.Solid"/> when null.</param>
    /// <exception cref="ArgumentOutOfRangeException">The scale isn't above 0, or the place isn't finite.</exception>
    /// <exception cref="InvalidOperationException">It is on a set of layers more than <see cref="MostLayerSets"/>.</exception>
    public void Add(PhysicsDescription description, double3 place, floatQuat? rotation = null, float scale = 1, LayerMask? layers = null)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (!(scale > 0 && float.IsFinite(scale)))
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "A scale is a finite number above 0.");
        }

        if (!double.IsFinite(place.Length()))
        {
            throw new ArgumentOutOfRangeException(nameof(place), place, "A place must be finite.");
        }

        ref var shape = ref CollectionsMarshal.GetValueRefOrAddDefault(_shapes, description, out var isKnown);
        if (!isKnown)
        {
            shape = ColliderShapes.Build(description, 1);
        }

        if (shape is not { } made)
        {
            return;
        }

        var on = layers ?? Layers.Solid;
        if (!_layerSets.Contains(on))
        {
            if (_layerSets.Count == MostLayerSets)
            {
                throw new InvalidOperationException($"More than {MostLayerSets} different sets of layers stand on one Surface Chunk. Put things that are met by the same Characters on the same layers.");
            }

            _layerSets.Add(on);
        }

        _placed.Add(new Placed(made, place, rotation ?? floatQuat.Identity, scale, on));
    }

    /// <summary>Forgets what was added since there were <paramref name="count"/>.</summary>
    internal void CutTo(int count)
    {
        _placed.RemoveRange(count, _placed.Count - count);
        if (count == 0)
        {
            _layerSets.Clear();
            if (_shapes.Count > MostShapes)
            {
                // Nothing placed needs them any more, and what is built holds on to its own.
                LetShapesGo();
            }
        }
    }

    /// <summary>Makes a shape for each set of layers, around a centre, and forgets the things. The caller disposes what is
    /// made, also when this throws.</summary>
    /// <param name="centre">What the shapes' own origin is.</param>
    /// <param name="into">Room for <see cref="MostLayerSets"/>.</param>
    /// <param name="made">How many are made.</param>
    internal void Build(double3 centre, Span<(Shape Shape, LayerMask Layers)> into, ref int made)
    {
        foreach (var layers in _layerSets)
        {
            using var parts = StaticCompoundShapeSettings.Create();
            var count = 0;
            foreach (var thing in _placed)
            {
                if (thing.Layers == layers)
                {
                    AddTo(parts, thing, centre);
                    count++;
                }
            }

            // None where a source that failed was the only one to use these layers.
            if (count > 0)
            {
                into[made] = (parts.CreateShape(), layers);
                made++;
            }
        }

        CutTo(0);
    }

    internal void Dispose()
    {
        _placed.Clear();
        LetShapesGo();
    }

    private void LetShapesGo()
    {
        foreach (var shape in _shapes.Values)
        {
            shape?.Dispose();
        }

        _shapes.Clear();
    }

    private static void AddTo(StaticCompoundShapeSettings parts, in Placed thing, double3 centre)
    {
        var place = Axes.ToFloat(thing.Place - centre);
        if (thing.Scale == 1)
        {
            parts.AddShape(place, thing.Rotation, thing.Shape, 0);
            return;
        }

        using var scaled = ScaledShape.Create(thing.Shape, new float3(thing.Scale, thing.Scale, thing.Scale));
        parts.AddShape(place, thing.Rotation, scaled, 0);
    }

    private readonly record struct Placed(Shape Shape, double3 Place, floatQuat Rotation, float Scale, LayerMask Layers);
}
