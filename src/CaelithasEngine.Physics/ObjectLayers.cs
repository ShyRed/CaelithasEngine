using Brutal.JoltApi;

namespace CaelithasEngine.Physics;

/// <summary>Turns sets of layers into Jolt's object layers: one for each different pair of what a thing is on and what it
/// asks for, entered into Jolt's own table.</summary>
/// <remarks>So Jolt decides by a bit in its table and never calls into C#, which would cost a call for each thing nearby and
/// needs reflection that NativeAOT drops without a word (docs/design/physics.md, "Gotchas we design around").</remarks>
internal sealed class ObjectLayers : IDisposable
{
    private const int Capacity = 64;

    // Jolt's trees of bodies: what is fixed, and what moves, so that a step of a walker leaves the forest's tree as it is.
    private const byte Fixed = 0;
    private const byte Moving = 1;
    private const int Trees = 2;

    private readonly List<(LayerMask On, LayerMask Wants, bool Moves)> _used = [];
    private readonly BroadPhaseLayerInterfaceTable _broad;
    private readonly ObjectLayerPairFilterTable _pairs;
    private readonly ObjectVsBroadPhaseLayerFilterTable _objectVsBroad;

    public ObjectLayers()
    {
        _broad = BroadPhaseLayerInterfaceTable.Create(Capacity, Trees);
        _pairs = ObjectLayerPairFilterTable.Create(Capacity);
        for (ushort layer = 0; layer < Capacity; layer++)
        {
            _broad.MapObjectToBroadPhaseLayer(layer, Fixed);
        }

        // It copies what the pairs say now, which is nothing: only Jolt's own step reads it, and nothing dynamic is in one.
        _objectVsBroad = ObjectVsBroadPhaseLayerFilterTable.Create(_broad, Trees, _pairs, Capacity);
    }

    public void Init(PhysicsSystem system, int maxBodies) => system.Init((uint)maxBodies, 0, 1024, 1024, _broad, _objectVsBroad, _pairs);

    /// <summary>The object layer of things on <paramref name="on"/> that ask for <paramref name="wants"/>. Two things meet if
    /// either asks for the other. <paramref name="moves"/>: whether they are bodies that move.</summary>
    public ushort Of(LayerMask on, LayerMask wants, bool moves = false)
    {
        var index = _used.IndexOf((on, wants, moves));
        if (index >= 0)
        {
            return (ushort)index;
        }

        if (_used.Count == Capacity)
        {
            throw new InvalidOperationException($"A Physics Scene knows at most {Capacity} different combinations of layers. Put things that are met by the same Characters on the same layers.");
        }

        index = _used.Count;
        _used.Add((on, wants, moves));
        _broad.MapObjectToBroadPhaseLayer((ushort)index, moves ? Moving : Fixed);
        for (var other = 0; other <= index; other++)
        {
            var (otherOn, otherWants, _) = _used[other];
            if ((wants & otherOn) != default || (otherWants & on) != default)
            {
                _pairs.EnableCollision((ushort)index, (ushort)other);
            }
        }

        return (ushort)index;
    }

    /// <summary>The layers that things of an object layer are on.</summary>
    public LayerMask On(ushort layer) => _used[layer].On;

    public DefaultObjectLayerFilter Filter(ushort layer) => DefaultObjectLayerFilter.Create(_pairs, layer);

    public void Dispose()
    {
        _objectVsBroad.Dispose();
        _pairs.Dispose();
        _broad.Dispose();
    }
}
