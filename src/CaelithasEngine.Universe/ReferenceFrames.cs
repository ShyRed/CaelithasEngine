using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe;

/// <summary>
/// The Reference Frame chain: Universe root, Galaxy, Star System, planet inertial, moon inertial, body-fixed, Zone.
/// Converts Universe Positions between any two frames.
/// </summary>
/// <remarks>
/// <para>
/// <b>Never through the root.</b> A conversion composes each frame's placement up to the two frames' nearest common
/// ancestor and back down, so a Zone on a moon and a Zone on its planet meet at the planet's inertial frame; where the
/// Star System sits never enters the sum. At most six steps a side inside a Star System. Sectors are summed as
/// integers, so Galaxy-scale positions keep whole Sectors exact.
/// </para>
/// <para>
/// <b>Cached per Tick.</b> Each frame holds its placement as a ready rotation matrix. <see cref="Update"/> turns every
/// body-fixed frame to Universe Time with <see cref="Core.Maths.DetMath"/>, once per Tick; <see cref="Place"/> takes
/// effect at once. Recent pair transforms are cached until the next change. Rails place moving frames before
/// <see cref="Update"/>.
/// </para>
/// <para>
/// Owned by the Authority thread: conversions are reads, but the pair cache is not thread-safe. Hand workers a
/// <see cref="FrameTransform"/> instead. Converting allocates nothing; adding frames grows storage now and then.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var frames = new ReferenceFrames();
/// var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
/// var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(new long3(10, -3, 2), default));
/// var home = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(new double3(1.5e11, 0, 0)));
/// var surface = frames.AddBodyFixed(home, Spin.FromPole(0, Math.PI / 2, 0, 86_164_090_500, UniverseTime.Epoch));
///
/// frames.Update(clock.Now);                                     // once per Tick
/// var toCamera = frames.Between(zone, cameraFrame);             // once per Tick per pair
/// var offset = toCamera.Apply(entityLocal);                     // per entity
/// </code>
/// </example>
[Deterministic]
public sealed class ReferenceFrames
{
    private const int CacheSize = 8;

    private readonly PairCache[] _cache = new PairCache[CacheSize];
    private Slot[] _slots = new Slot[16];
    private int _used;
    private int _free = -1;
    private long _version = 1;
    private UniverseTime _now;

    /// <summary>Creates a chain holding only the Universe root.</summary>
    public ReferenceFrames()
    {
        _slots[0] = new Slot
        {
            Parent = -1,
            Kind = FrameKind.Root,
            Generation = 1,
            Placement = FramePlacement.At(default),
            Turn = doubleQuat.Identity,
            Matrix = Rotation3.Identity,
        };
        _used = 1;
        Root = new FrameId(0, 1);
    }

    /// <summary>The Universe root, which places Galaxies.</summary>
    public FrameId Root { get; }

    /// <summary>Adds a frame of any kind but <see cref="FrameKind.BodyFixed"/> (see <see cref="AddBodyFixed"/>).</summary>
    /// <param name="kind">What the frame is attached to; it fixes which parents are allowed.</param>
    /// <param name="parent">The frame it sits in.</param>
    /// <param name="placement">Where it sits; a Sector only when the parent is a Galaxy or the root.</param>
    /// <exception cref="ArgumentException">The parent is gone or of the wrong kind, or the placement does not fit it.</exception>
    public FrameId Add(FrameKind kind, FrameId parent, in FramePlacement placement)
    {
        if (kind is FrameKind.Root or FrameKind.BodyFixed)
        {
            throw new ArgumentException($"Add cannot make a {kind} frame: there is one root, and body-fixed frames come from AddBodyFixed with a Spin.", nameof(kind));
        }

        var parentIndex = Resolve(parent, nameof(parent));
        CheckParent(kind, _slots[parentIndex].Kind);
        CheckPlacement(kind, _slots[parentIndex].Kind, placement);
        var index = Allocate();
        ref var slot = ref _slots[index];
        slot.Parent = parentIndex;
        slot.Depth = _slots[parentIndex].Depth + 1;
        slot.Kind = kind;
        slot.Placement = placement;
        slot.HasSpin = false;
        slot.SetTurn(Rotation.Normalize(placement.Rotation));
        return Changed(new FrameId(index, slot.Generation));
    }

    /// <summary>Adds the frame that turns with an Orbital Body, under the body's inertial frame.</summary>
    /// <param name="bodyInertial">The body's inertial frame.</param>
    /// <param name="spin">How the body turns; its rotation is set at the last <see cref="Update"/>'s time and each one after.</param>
    public FrameId AddBodyFixed(FrameId bodyInertial, in Spin spin)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spin.PeriodMicroseconds, nameof(spin));
        var parentIndex = Resolve(bodyInertial, nameof(bodyInertial));
        CheckParent(FrameKind.BodyFixed, _slots[parentIndex].Kind);
        var index = Allocate();
        ref var slot = ref _slots[index];
        slot.Parent = parentIndex;
        slot.Depth = _slots[parentIndex].Depth + 1;
        slot.Kind = FrameKind.BodyFixed;
        slot.Placement = FramePlacement.At(default);
        slot.HasSpin = true;
        slot.Spin = spin;
        slot.SetTurn(spin.RotationAt(_now));
        return Changed(new FrameId(index, slot.Generation));
    }

    /// <summary>Moves a frame in its parent, at once. Rails call it for moving bodies each Tick; Zones when they rebase.</summary>
    /// <exception cref="ArgumentException">The frame is gone, is the root or body-fixed, or the placement does not fit its parent.</exception>
    public void Place(FrameId frame, in FramePlacement placement)
    {
        var index = Resolve(frame, nameof(frame));
        ref var slot = ref _slots[index];
        if (slot.Kind is FrameKind.Root or FrameKind.BodyFixed)
        {
            throw new ArgumentException($"{frame} is {slot.Kind}: the root never moves, and a body-fixed frame follows its Spin.", nameof(frame));
        }

        CheckPlacement(slot.Kind, _slots[slot.Parent].Kind, placement);
        slot.Placement = placement;
        slot.SetTurn(Rotation.Normalize(placement.Rotation));
        _version++;
    }

    /// <summary>Removes a frame with no frames left in it. Its id stays invalid.</summary>
    /// <exception cref="ArgumentException">The frame is gone, is the root, or still has frames in it.</exception>
    public void Remove(FrameId frame) => Remove([frame]);

    /// <summary>Removes several frames that may lie in each other, such as a body's two: all of them, or none if another
    /// frame still lies in one. Their ids stay invalid.</summary>
    /// <exception cref="ArgumentException">One of them is gone, is the root, or still has a frame in it that isn't named
    /// here.</exception>
    public void Remove(params ReadOnlySpan<FrameId> frames)
    {
        foreach (var frame in frames)
        {
            var index = Resolve(frame, nameof(frames));
            if (index == 0)
            {
                throw new ArgumentException("The Universe root cannot be removed.", nameof(frames));
            }

            for (var i = 0; i < _used; i++)
            {
                if (_slots[i].Generation > 0 && _slots[i].Parent == index && !frames.Contains(new FrameId(i, _slots[i].Generation)))
                {
                    throw new ArgumentException($"{frame} still holds Frame {i}.{_slots[i].Generation}; remove the frames in it first.", nameof(frames));
                }
            }
        }

        foreach (var frame in frames)
        {
            // Named twice, it is gone already.
            ref var slot = ref _slots[frame.Index];
            if (slot.Generation == frame.Generation)
            {
                slot.Generation = -(slot.Generation + 1); // negative while free; the next frame here gets a new generation
                slot.Parent = _free;
                _free = frame.Index;
            }
        }

        _version++;
    }

    /// <summary>Whether <paramref name="frame"/> names a frame in this chain.</summary>
    public bool Contains(FrameId frame) =>
        !frame.IsNone && frame.Index < _used && _slots[frame.Index].Generation == frame.Generation;

    /// <summary>What a frame is attached to.</summary>
    public FrameKind KindOf(FrameId frame) => _slots[Resolve(frame, nameof(frame))].Kind;

    /// <summary>The frame a frame sits in; <see cref="FrameId.None"/> for the root.</summary>
    public FrameId ParentOf(FrameId frame)
    {
        var parent = _slots[Resolve(frame, nameof(frame))].Parent;
        return parent < 0 ? FrameId.None : new FrameId(parent, _slots[parent].Generation);
    }

    /// <summary>Turns every body-fixed frame to <paramref name="now"/>. Call once per Tick, after Rails place their frames.</summary>
    [HotPath]
    public void Update(UniverseTime now)
    {
        _now = now;
        for (var i = 0; i < _used; i++)
        {
            ref var slot = ref _slots[i];
            if (slot.Generation > 0 && slot.HasSpin)
            {
                slot.SetTurn(slot.Spin.RotationAt(now));
            }
        }

        _version++;
    }

    /// <summary>The transform from one frame to another, composed through their nearest common ancestor.</summary>
    /// <remarks>Sectors between them are folded into the translation; exact below Galaxy scale.</remarks>
    [HotPath]
    public FrameTransform Between(FrameId from, FrameId to)
    {
        var a = Resolve(from, nameof(from));
        var b = Resolve(to, nameof(to));
        return Cached(a, b);
    }

    /// <summary>The same place, written in frame <paramref name="to"/>.</summary>
    /// <remarks>
    /// Round trips lose under 1 µm while the frames' common ancestor is within 1e9 m of both positions. Into a Galaxy
    /// or the root the result is a whole Sector plus an offset within half an edge of its centre.
    /// </remarks>
    /// <exception cref="ArgumentException">A frame is gone, or a position below a Galaxy has a Sector.</exception>
    [HotPath]
    public UniversePosition Convert(in UniversePosition position, FrameId to)
    {
        var a = Resolve(position.Frame, nameof(position));
        var b = Resolve(to, nameof(to));
        var fromSectors = IsSectorScale(_slots[a].Kind);
        if (!fromSectors && !IsZero(position.Sector))
        {
            ThrowSectorBelowGalaxy(position);
        }

        if (!IsSectorScale(_slots[b].Kind))
        {
            var transform = fromSectors ? Compose(a, b, position.Sector) : Cached(a, b);
            return new UniversePosition(to, transform.Apply(position.Offset));
        }

        // Into a Galaxy or the root every step above the target is a translation (Galaxies never rotate in the root),
        // so whole Sectors add as integers and only the offset is summed in double.
        var ancestor = CommonAncestor(a, b);
        var up = Lift(a, ancestor, out var sectorsUp);
        var down = Lift(b, ancestor, out var sectorsDown);
        var sector = position.Sector + sectorsUp - sectorsDown;
        var offset = Rotation3.From(up.Turn).Apply(position.Offset, up.Origin - down.Origin);
        Normalize(ref sector, ref offset);
        return new UniversePosition(to, sector, offset);
    }

    private static bool IsSectorScale(FrameKind kind) => kind is FrameKind.Root or FrameKind.Galaxy;

    private static bool IsZero(long3 v) => v.X == 0 && v.Y == 0 && v.Z == 0;

    private static double3 Metres(long3 sectors) =>
        new(sectors.X * UniversePosition.SectorEdge, sectors.Y * UniversePosition.SectorEdge, sectors.Z * UniversePosition.SectorEdge);

    private static void Normalize(ref long3 sector, ref double3 offset)
    {
        var carry = new double3(
            Math.Round(offset.X / UniversePosition.SectorEdge),
            Math.Round(offset.Y / UniversePosition.SectorEdge),
            Math.Round(offset.Z / UniversePosition.SectorEdge));
        sector += new long3((long)carry.X, (long)carry.Y, (long)carry.Z);
        offset -= carry * UniversePosition.SectorEdge;
    }

    private static void CheckParent(FrameKind kind, FrameKind parent)
    {
        var allowed = kind switch
        {
            FrameKind.Galaxy => parent == FrameKind.Root,
            FrameKind.StarSystem => parent == FrameKind.Galaxy,
            FrameKind.BodyInertial => parent is FrameKind.StarSystem or FrameKind.BodyInertial,
            FrameKind.BodyFixed => parent == FrameKind.BodyInertial,
            FrameKind.Zone => parent is FrameKind.BodyFixed or FrameKind.BodyInertial or FrameKind.StarSystem,
            _ => false,
        };
        if (!allowed)
        {
            throw new ArgumentException($"A {kind} frame cannot sit in a {parent} frame. The chain is root, Galaxy, Star System, body inertial (a moon's under its planet's), body-fixed, Zone.", nameof(kind));
        }
    }

    private static void CheckPlacement(FrameKind kind, FrameKind parent, in FramePlacement placement)
    {
        if (!IsSectorScale(parent) && !IsZero(placement.Sector))
        {
            throw new ArgumentException($"A {kind} frame in a {parent} frame has no Sector; only frames in a Galaxy or the root do.", nameof(placement));
        }

        var rotation = Rotation.Normalize(placement.Rotation);
        if (kind == FrameKind.Galaxy && (rotation.X != 0 || rotation.Y != 0 || rotation.Z != 0))
        {
            throw new ArgumentException("A Galaxy cannot be rotated in the Universe root; turn its Star Systems instead.", nameof(placement));
        }
    }

    private static void ThrowSectorBelowGalaxy(in UniversePosition position) =>
        throw new ArgumentException($"{position} has a Sector, but only positions in a Galaxy or the root do.", nameof(position));

    private static void ThrowUnknown(FrameId frame, string parameter) =>
        throw new ArgumentException($"{frame} is not in this chain: it was removed or belongs to another one.", parameter);

    private int Resolve(FrameId frame, string parameter)
    {
        if (!Contains(frame))
        {
            ThrowUnknown(frame, parameter);
        }

        return frame.Index;
    }

    private FrameId Changed(FrameId frame)
    {
        _version++;
        return frame;
    }

    private int Allocate()
    {
        int index;
        if (_free >= 0)
        {
            index = _free;
            _free = _slots[index].Parent;
            _slots[index].Generation = -_slots[index].Generation;
            return index;
        }

        if (_used == _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        index = _used++;
        _slots[index].Generation = 1;
        return index;
    }

    private FrameTransform Cached(int from, int to)
    {
        ref var entry = ref _cache[((from * 31) + to) & (CacheSize - 1)];
        if (entry.Version != _version || entry.From != from || entry.To != to)
        {
            entry.From = from;
            entry.To = to;
            entry.Transform = Compose(from, to, default);
            entry.Version = _version; // last, so a throw in Compose leaves the entry stale rather than wrong
        }

        return entry.Transform;
    }

    // from → to: turn into the common ancestor's axes, add the offset between the two frames there (whole Sectors summed
    // as integers first, with the input's own Sector for a position in a Galaxy or the root), turn into the target's.
    private FrameTransform Compose(int from, int to, long3 inputSector)
    {
        var ancestor = CommonAncestor(from, to);
        var up = Lift(from, ancestor, out var sectorsUp);
        var down = Lift(to, ancestor, out var sectorsDown);
        var shift = up.Origin - down.Origin;
        var sectors = inputSector + sectorsUp - sectorsDown;
        if (!IsZero(sectors))
        {
            shift += Metres(sectors);
        }

        return new FrameTransform(Rotation3.From(up.Turn), shift, Rotation3.From(Conjugate(down.Turn)));
    }

    private static doubleQuat Conjugate(doubleQuat q) => new(-q.X, -q.Y, -q.Z, q.W);

    // Where a frame sits in one of its ancestors: the rotation of its axes and its origin there, and the whole Sectors
    // crossed on the way. Rotations compose as quaternions and are normalised once, so the matrix built from the result
    // stays orthogonal to an ulp or two however long the chain.
    private Lifted Lift(int frame, int ancestor, out long3 sectors)
    {
        sectors = default;
        var turn = doubleQuat.Identity;
        var origin = default(double3);
        for (var i = frame; i != ancestor; i = _slots[i].Parent)
        {
            ref readonly var slot = ref _slots[i];
            origin = slot.Matrix.Apply(origin, slot.Placement.Position);
            turn = Rotation.Compose(slot.Turn, turn);
            if (IsSectorScale(_slots[slot.Parent].Kind))
            {
                sectors += slot.Placement.Sector;
            }
        }

        return new Lifted(Rotation.Normalize(turn), origin);
    }

    private int CommonAncestor(int a, int b)
    {
        while (_slots[a].Depth > _slots[b].Depth)
        {
            a = _slots[a].Parent;
        }

        while (_slots[b].Depth > _slots[a].Depth)
        {
            b = _slots[b].Parent;
        }

        while (a != b)
        {
            a = _slots[a].Parent;
            b = _slots[b].Parent;
        }

        return a;
    }

    private struct Slot
    {
        public int Parent; // the free list's next slot while free
        public int Depth;
        public int Generation; // positive while in use
        public FrameKind Kind;
        public bool HasSpin;
        public FramePlacement Placement;
        public Spin Spin;
        public doubleQuat Turn; // the placement's or the Spin's rotation, normalised
        public Rotation3 Matrix; // the same, as a matrix

        public void SetTurn(doubleQuat turn)
        {
            Turn = turn;
            Matrix = Rotation3.From(turn);
        }
    }

    private readonly record struct Lifted(doubleQuat Turn, double3 Origin);

    private struct PairCache
    {
        public int From;
        public int To;
        public long Version;
        public FrameTransform Transform;
    }
}
