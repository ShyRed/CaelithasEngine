using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// The ground one Node's Scatter reads: the Node's Surface Chunk and the eight around it at the same level, across face
/// edges too. A caller owns it and reuses it for many Nodes, so building allocates nothing. Where many Nodes are placed side by side, a
/// <see cref="SharedGround"/> saves building each chunk for every Node around it.
/// </summary>
/// <remarks>
/// <para>
/// Slot <c>(dx, dy)</c>, each from −1 to 1, is the Node <c>dx</c> columns and <c>dy</c> rows away in the centre
/// Node's face lattice, folded onto the face it lies on (<see cref="TryGetNeighbour"/>). At a cube corner one diagonal
/// slot is empty: three faces meet there, not four.
/// </para>
/// <para>
/// <see cref="Build"/> builds the nine Surface Chunks with <see cref="ISurface.Build"/>, keeping any it already holds
/// for the same Surface, so a caller walking Node by Node builds about three per step. Owned by one thread.
/// </para>
/// </remarks>
public sealed class ScatterGround
{
    private const int Slots = 9;

    // Its own, or what it uses of the shared ground.
    private readonly SurfaceChunk?[] _chunks = new SurfaceChunk?[Slots];
    private readonly SharedGround? _shared;
    private readonly SharedGround.Entry?[] _taken = new SharedGround.Entry?[Slots];
    private readonly bool[] _built = new bool[Slots];
    private readonly bool[] _present = new bool[Slots];
    private readonly NodeId[] _wanted = new NodeId[Slots];

    // Each slot's Surface: all the same, or with exact ground made part by part one for each part.
    private readonly ISurface?[] _surfaces = new ISurface?[Slots];
    private object? _source;

    // Made at the first Scatter that looks uphill.
    private UphillGround? _uphill;

    /// <summary>Creates it with buffers of its own for nine Surface Chunks, about 1.3 MB, or to use <paramref name="shared"/>'s.</summary>
    /// <param name="shared">The ground to share with the other Nodes being placed; null to build every chunk itself.</param>
    public ScatterGround(SharedGround? shared = null)
    {
        _shared = shared;
        for (var i = 0; i < Slots && shared is null; i++)
        {
            _chunks[i] = new SurfaceChunk();
        }
    }

    /// <summary>The Surface the centre Node's chunk was built from; null before the first <see cref="Build"/>.</summary>
    public ISurface? Surface { get; private set; }

    /// <summary>The centre Node.</summary>
    public NodeId Node { get; private set; }

    /// <summary>The Node in slot <c>(dx, dy)</c> around <paramref name="node"/>, folded across a face edge.</summary>
    /// <param name="node">The centre Node.</param>
    /// <param name="dx">Columns away in the centre Node's face lattice, from −1 to 1.</param>
    /// <param name="dy">Rows away, from −1 to 1.</param>
    /// <param name="neighbour">The Node in that slot.</param>
    /// <returns>False for the empty slot past a cube corner.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dx"/> or <paramref name="dy"/> is outside −1 to 1.</exception>
    public static bool TryGetNeighbour(NodeId node, int dx, int dy, out NodeId neighbour)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)(dx + 1), 2u, nameof(dx));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)(dy + 1), 2u, nameof(dy));
        if (!CubeLattice.Fold(node.Face, (long)node.X + dx, (long)node.Y + dy, 1L << node.Level, out var face, out var x, out var y, out _))
        {
            neighbour = default;
            return false;
        }

        neighbour = new NodeId(face, node.Level, (int)x, (int)y);
        return true;
    }

    /// <summary>Builds the ground around <paramref name="node"/> from <paramref name="surface"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="surface"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="surface"/> is for looking only
    /// (<see cref="ISurface.IsForLookingOnly"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is at level 0, where a face has no
    /// neighbours of its own size around it.</exception>
    public void Build(ISurface surface, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentOutOfRangeException.ThrowIfZero(node.Level, nameof(node));
        if (surface.IsForLookingOnly)
        {
            throw new ArgumentException("This ground is for looking only: finer ground will take its place, and what stood on it would float or sink. Place on the body's exact ground.", nameof(surface));
        }

        for (var slot = 0; slot < Slots; slot++)
        {
            _present[slot] = TryGetNeighbour(node, (slot % 3) - 1, (slot / 3) - 1, out _wanted[slot]);
            _surfaces[slot] = surface;
        }

        BuildWanted(surface, surface, node);
        _uphill?.Use(surface, node);
    }

    /// <summary>Builds the ground around <paramref name="node"/> from a body's exact ground, if all of it is there.</summary>
    /// <param name="ground">The body's exact ground. What was once exact keeps its bits, so chunks built for another Node are kept.</param>
    /// <param name="node">The centre Node.</param>
    /// <param name="scatter">What will be placed. Needed where one of its layers looks uphill (<see cref="ScatterLayer.Below"/>),
    /// which reads ground farther off.</param>
    /// <returns>False while the Node or one around it isn't exact (<see cref="SurfaceScatter.StateOf"/>); then nothing can be placed
    /// from this.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ground"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is at level 0.</exception>
    public bool TryBuild(IExactGround ground, NodeId node, SurfaceScatter? scatter = null)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentOutOfRangeException.ThrowIfZero(node.Level, nameof(node));
        Release();
        Surface = null;
        _uphill?.Release();
        for (var slot = 0; slot < Slots; slot++)
        {
            _surfaces[slot] = null;
            _present[slot] = TryGetNeighbour(node, (slot % 3) - 1, (slot / 3) - 1, out _wanted[slot]);
            if (_present[slot] && !ground.TryGround(_wanted[slot], out _surfaces[slot]))
            {
                return false;
            }
        }

        if (scatter is { GroundRings: > 1 and var rings } && !(_uphill ??= new UphillGround()).TryUse(ground, node, rings))
        {
            return false;
        }

        BuildWanted(ground, _surfaces[Slots / 2]!, node);
        return true;
    }

    /// <summary>Gives its chunks back to the <see cref="SharedGround"/> it was made with: call it once what was placed from them has been read, as
    /// chunks in use can't serve other Nodes. Without one it does nothing. Afterwards there is no ground to read until the next <see cref="Build"/>.</summary>
    public void Release()
    {
        if (_shared is null)
        {
            return;
        }

        Surface = null;
        for (var slot = 0; slot < Slots; slot++)
        {
            if (_taken[slot] is { } taken)
            {
                _shared.Return(taken);
                (_taken[slot], _chunks[slot]) = (null, null);
            }
        }
    }

    // First what is there or nobody builds, then what others were building meanwhile: so little is waited for.
    private void TakeWanted(SharedGround shared, object source, ISurface centre, NodeId node)
    {
        Release();
        _source = source;
        for (var round = 0; round < 2; round++)
        {
            for (var slot = 0; slot < Slots; slot++)
            {
                if (_present[slot] && _taken[slot] is null && shared.Take(source, _surfaces[slot]!, _wanted[slot], waits: round > 0) is { } taken)
                {
                    (_taken[slot], _chunks[slot]) = (taken, taken.Chunk);
                }
            }
        }

        (Surface, Node) = (centre, node);
    }

    private void BuildWanted(object source, ISurface centre, NodeId node)
    {
        if (_shared is not null)
        {
            TakeWanted(_shared, source, centre, node);
            return;
        }

        if (!ReferenceEquals(source, _source))
        {
            Array.Clear(_built);
            _source = source;
        }

        (Surface, Node) = (centre, node);

        // Move every chunk already built for a wanted Node into its slot; what is left builds afresh.
        for (var slot = 0; slot < Slots; slot++)
        {
            if (!_present[slot] || (_built[slot] && _chunks[slot]!.Node == _wanted[slot]))
            {
                continue;
            }

            for (var other = 0; other < Slots; other++)
            {
                if (other != slot && _built[other] && _chunks[other]!.Node == _wanted[slot] && !(_present[other] && _chunks[other]!.Node == _wanted[other]))
                {
                    (_chunks[slot], _chunks[other]) = (_chunks[other], _chunks[slot]);
                    (_built[slot], _built[other]) = (_built[other], _built[slot]);
                    break;
                }
            }
        }

        for (var slot = 0; slot < Slots; slot++)
        {
            if (_present[slot] && !(_built[slot] && _chunks[slot]!.Node == _wanted[slot]))
            {
                _built[slot] = false;
                _surfaces[slot]!.Build(_wanted[slot], _chunks[slot]!);
                _built[slot] = true;
            }
        }
    }

    /// <summary>The Surface Chunk in slot <c>(dx, dy)</c>; false for the empty slot past a cube corner.</summary>
    /// <exception cref="InvalidOperationException">Nothing was built yet.</exception>
    public bool TryGetChunk(int dx, int dy, [MaybeNullWhen(false)] out SurfaceChunk chunk)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)(dx + 1), 2u, nameof(dx));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)(dy + 1), 2u, nameof(dy));
        chunk = Chunk(((dy + 1) * 3) + dx + 1);
        return chunk is not null;
    }

    /// <summary>What lies uphill of this ground.</summary>
    internal UphillGround Uphill
    {
        get
        {
            if (_uphill is null)
            {
                _uphill = new UphillGround();
                if (_source is ISurface surface)
                {
                    _uphill.Use(surface, Node);
                }
            }

            return _uphill;
        }
    }

    /// <summary>Slot <paramref name="slot"/>'s chunk, row by row from <c>(−1, −1)</c>, or null if it is empty.</summary>
    internal SurfaceChunk? Chunk(int slot)
    {
        if (Surface is null)
        {
            throw new InvalidOperationException("Build the ground before reading it.");
        }

        return _present[slot] ? _chunks[slot] : null;
    }
}
