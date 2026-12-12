using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe;

/// <summary>
/// The Zones of a Universe: each is an origin in a parent frame and the members simulated around it. Entities join,
/// and Zones rebase, split, merge and retire as members move.
/// </summary>
/// <remarks>
/// <para>
/// Each Zone is a <see cref="FrameKind.Zone"/> frame in <see cref="ReferenceFrames"/> with no rotation, so a member's
/// Universe Position is its Zone's frame plus its Zone-local offset. Physics owns the motion: it reports each member's
/// local position with <see cref="Move"/>, and follows the <see cref="ZoneEvent"/>s from <see cref="Update"/>.
/// </para>
/// <para>
/// <see cref="Update"/> runs at one fixed point in the Tick, in this order: retire, split, merge, rebase. Members keep
/// their Universe Position through all of it. Splitting compares every pair in a Zone, but only once some member is
/// farther than half the split gap from the origin.
/// </para>
/// <para>Owned by the Authority thread, with its <see cref="ReferenceFrames"/>. A steady Tick allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var zones = new Zones(frames, ticksPerSecond: 30);
/// var zone = zones.Add(player.Id, spawn, isPlayer: true);       // spawn: a body-fixed Universe Position
///
/// zones.Move(player.Id, physicsLocalPosition);                 // per member, each Tick
/// foreach (var change in zones.Update())                       // once per Tick
/// {
///     // Rebased: shift every body by -change.Shift. Split / Merged: move members' bodies between scenes.
/// }
/// </code>
/// </example>
public sealed class Zones
{
    private readonly ReferenceFrames _frames;
    private readonly List<ZoneState> _zones = [];
    private readonly List<FrameId> _ids = [];
    private readonly Dictionary<FrameId, ZoneState> _byFrame = [];
    private readonly Dictionary<long, Location> _where = [];
    private readonly List<ZoneEvent> _events = new(16);
    private readonly List<RetiredMember> _retired = new(16);
    private readonly long _retireTicks;
    private int[] _groups = new int[64];
    private ZoneState?[] _targets = new ZoneState?[64];
    private double3[] _sums = new double3[64];
    private int[] _sizes = new int[64];
    private long _joined;

    /// <summary>Creates an empty set of Zones whose frames live in <paramref name="frames"/>.</summary>
    /// <param name="frames">The Reference Frame chain the Zones' frames go in.</param>
    /// <param name="ticksPerSecond">How many Ticks, and so calls to <see cref="Update"/>, make a second.</param>
    /// <param name="rules">Distances and times; <see cref="ZoneRules.Default"/> when null.</param>
    public Zones(ReferenceFrames frames, int ticksPerSecond, ZoneRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        rules ??= ZoneRules.Default;
        if (!(rules.MergeGap < rules.SplitGap) || !(rules.RebaseDistance > 0) || !(rules.CoreRadius > 0) || rules.RetireAfter < TimeSpan.Zero)
        {
            throw new ArgumentException($"Zone rules need a positive core and rebase distance, a merge gap below the split gap and a retire time of zero or more; got {rules}.", nameof(rules));
        }

        _frames = frames;
        Rules = rules;

        // Whole Ticks, rounded up, so a Zone never retires early: 900 for 30 s at 30 Hz.
        var span = (Int128)rules.RetireAfter.Ticks * ticksPerSecond;
        _retireTicks = (long)((span + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    /// <summary>The distances and times Zones follow.</summary>
    public ZoneRules Rules { get; }

    /// <summary>Every Zone, oldest first.</summary>
    public ReadOnlySpan<FrameId> All => CollectionsMarshal.AsSpan(_ids);

    /// <summary>
    /// The members of the Zones retired by the last <see cref="Update"/>, as its events index them, each with its Universe
    /// Position in the frame its Zone sat in: what to save and freeze.
    /// </summary>
    public ReadOnlySpan<RetiredMember> RetiredMembers => CollectionsMarshal.AsSpan(_retired);

    /// <summary>Puts a member in the Zone whose origin is nearest within the core radius, or in a new Zone centred on it.</summary>
    /// <param name="member">The caller's id for it, such as an entity id; unique among members.</param>
    /// <param name="position">Where it is: in a body-fixed or body inertial frame, a Star System, or a Zone.</param>
    /// <param name="isPlayer">Whether it is a player, which keeps its Zone from retiring.</param>
    /// <returns>The member's Zone.</returns>
    /// <exception cref="ArgumentException">The member is already in a Zone, or the position's frame cannot hold Zones.</exception>
    public FrameId Add(long member, in UniversePosition position, bool isPlayer = false)
    {
        if (_where.TryGetValue(member, out var existing))
        {
            throw new ArgumentException($"Member {member} is already in {existing.Zone.Frame}; remove it first.", nameof(member));
        }

        var parent = position.Frame;
        var at = position.Offset;
        switch (_frames.KindOf(parent))
        {
            case FrameKind.Zone:
                parent = _frames.ParentOf(parent);
                at = _frames.Convert(position, parent).Offset;
                break;
            case FrameKind.BodyFixed or FrameKind.BodyInertial or FrameKind.StarSystem:
                break;
            default:
                throw new ArgumentException($"{position} is in a {_frames.KindOf(parent)} frame; Zones sit in body-fixed, body inertial or Star System frames.", nameof(position));
        }

        ZoneState? nearest = null;
        var best = Rules.CoreRadius;
        foreach (var zone in _zones)
        {
            var distance = double3.Distance(at, zone.Origin);
            if (zone.Parent == parent && distance <= best)
            {
                best = distance;
                nearest = zone;
            }
        }

        nearest ??= Create(parent, at);
        Join(nearest, member, new Member(at - nearest.Origin, _joined++, isPlayer, true));
        return nearest.Frame;
    }

    /// <summary>Sets a member's position in its Zone, in Zone-local metres, as physics moved it.</summary>
    [HotPath]
    public void Move(long member, double3 local)
    {
        var where = Find(member);
        CollectionsMarshal.AsSpan(where.Zone.Members)[where.Index].Local = local;
    }

    /// <summary>Sets whether a member is awake. A Zone retires once nothing in it is a player or awake for <see cref="ZoneRules.RetireAfter"/>.</summary>
    public void SetAwake(long member, bool awake)
    {
        var where = Find(member);
        CollectionsMarshal.AsSpan(where.Zone.Members)[where.Index].IsAwake = awake;
    }

    /// <summary>Takes a member out of its Zone. An empty Zone retires at the next <see cref="Update"/>.</summary>
    public void Remove(long member)
    {
        var where = Find(member);
        RemoveAt(where.Zone, where.Index);
        _where.Remove(member);
    }

    /// <summary>The member's Zone.</summary>
    public FrameId ZoneOf(long member) => Find(member).Zone.Frame;

    /// <summary>The member's Universe Position: its Zone's frame and its Zone-local offset.</summary>
    [HotPath]
    public UniversePosition PositionOf(long member)
    {
        var where = Find(member);
        return new UniversePosition(where.Zone.Frame, where.Zone.Members[where.Index].Local);
    }

    /// <summary>The Zone's origin, in the frame it sits in.</summary>
    public UniversePosition OriginOf(FrameId zone)
    {
        var state = Get(zone);
        return new UniversePosition(state.Parent, state.Origin);
    }

    /// <summary>The ids of the Zone's members.</summary>
    public ReadOnlySpan<long> MembersOf(FrameId zone) => CollectionsMarshal.AsSpan(Get(zone).Ids);

    /// <summary>Retires, splits, merges and rebases Zones. Call once per Tick, at one fixed point, after physics reported positions.</summary>
    /// <returns>What changed, valid until the next call.</returns>
    [HotPath]
    public ReadOnlySpan<ZoneEvent> Update()
    {
        _events.Clear();
        _retired.Clear();
        Retire();
        Split();
        while (MergeOne())
        {
        }

        Rebase();
        return CollectionsMarshal.AsSpan(_events);
    }

    private static double3 Centroid(List<Member> members)
    {
        var sum = default(double3);
        foreach (var member in members)
        {
            sum += member.Local;
        }

        return sum / members.Count;
    }

    private static double Radius(List<Member> members)
    {
        var radius = 0.0;
        foreach (var member in members)
        {
            radius = Math.Max(radius, member.Local.Length());
        }

        return radius;
    }

    private void Retire()
    {
        for (var i = 0; i < _zones.Count;)
        {
            var zone = _zones[i];
            var active = false;
            foreach (var member in zone.Members)
            {
                active |= member.IsPlayer || member.IsAwake;
            }

            if (zone.Ids.Count > 0)
            {
                zone.IdleTicks = active ? 0 : zone.IdleTicks + 1;
                if (active || zone.IdleTicks < _retireTicks)
                {
                    i++;
                    continue;
                }
            }

            var first = _retired.Count;
            for (var m = 0; m < zone.Ids.Count; m++)
            {
                var id = zone.Ids[m];
                _retired.Add(new RetiredMember(id, new UniversePosition(zone.Parent, zone.Origin + zone.Members[m].Local)));
                _where.Remove(id);
            }

            _events.Add(new ZoneEvent(ZoneEventKind.Retired, zone.Frame, default, default, first, zone.Ids.Count));
            Destroy(zone);
        }
    }

    private void Split()
    {
        var gapSquared = Rules.SplitGap * Rules.SplitGap;
        var count = _zones.Count;
        for (var z = 0; z < count; z++)
        {
            var zone = _zones[z];
            var members = CollectionsMarshal.AsSpan(zone.Members);
            if (members.Length < 2 || 2 * Radius(zone.Members) <= Rules.SplitGap)
            {
                continue; // every pair is within twice the radius, so no gap can exceed the split distance
            }

            Reserve(members.Length);
            for (var i = 0; i < members.Length; i++)
            {
                _groups[i] = i;
            }

            for (var i = 0; i < members.Length; i++)
            {
                for (var j = i + 1; j < members.Length; j++)
                {
                    if (double3.DistanceSquared(members[i].Local, members[j].Local) <= gapSquared)
                    {
                        _groups[Group(i)] = Group(j);
                    }
                }
            }

            // The biggest group keeps the Zone; between equals, the one holding the oldest member.
            var keeper = -1;
            for (var i = 0; i < members.Length; i++)
            {
                _sizes[i] = 0;
                _sums[i] = default;
                _targets[i] = null;
            }

            for (var i = 0; i < members.Length; i++)
            {
                var group = Group(i);
                _sizes[group]++;
                _sums[group] += members[i].Local;
            }

            for (var i = 0; i < members.Length; i++)
            {
                var group = Group(i);
                if (keeper < 0 || _sizes[group] > _sizes[keeper] || (_sizes[group] == _sizes[keeper] && members[i].Joined < OldestIn(members, keeper)))
                {
                    keeper = group;
                }
            }

            if (_sizes[keeper] == members.Length)
            {
                continue;
            }

            for (var i = 0; i < members.Length; i++)
            {
                var group = Group(i);
                if (group != keeper && _targets[group] is null)
                {
                    var origin = zone.Origin + (_sums[group] / _sizes[group]);
                    var shift = Moved(zone.Origin, origin);
                    _sums[group] = shift;
                    _targets[group] = Create(zone.Parent, origin);
                    _events.Add(new ZoneEvent(ZoneEventKind.Split, zone.Frame, _targets[group]!.Frame, shift, 0, 0));
                }
            }

            // Back to front, so the swap in RemoveAt only ever brings in a member already visited.
            for (var i = members.Length - 1; i >= 0; i--)
            {
                var group = Group(i);
                if (group != keeper)
                {
                    var member = zone.Members[i];
                    member.Local -= _sums[group];
                    var id = zone.Ids[i];
                    RemoveAt(zone, i);
                    Join(_targets[group]!, id, member);
                }
            }
        }
    }

    private long OldestIn(ReadOnlySpan<Member> members, int group)
    {
        var oldest = long.MaxValue;
        for (var i = 0; i < members.Length; i++)
        {
            if (Group(i) == group)
            {
                oldest = Math.Min(oldest, members[i].Joined);
            }
        }

        return oldest;
    }

    private bool MergeOne()
    {
        var gapSquared = Rules.MergeGap * Rules.MergeGap;
        for (var a = 0; a < _zones.Count; a++)
        {
            for (var b = a + 1; b < _zones.Count; b++)
            {
                var first = _zones[a];
                var second = _zones[b];
                var apart = first.Origin - second.Origin;
                if (first.Parent != second.Parent || apart.Length() - Radius(first.Members) - Radius(second.Members) >= Rules.MergeGap)
                {
                    continue;
                }

                var nearest = double.PositiveInfinity;
                foreach (var x in first.Members)
                {
                    foreach (var y in second.Members)
                    {
                        nearest = Math.Min(nearest, double3.DistanceSquared(x.Local + apart, y.Local));
                    }
                }

                if (nearest >= gapSquared)
                {
                    continue;
                }

                // The bigger Zone survives; between equals, the older.
                var (survivor, absorbed) = second.Members.Count > first.Members.Count ? (second, first) : (first, second);
                var shift = survivor.Origin - absorbed.Origin;
                for (var i = 0; i < absorbed.Members.Count; i++)
                {
                    var member = absorbed.Members[i];
                    member.Local -= shift;
                    Join(survivor, absorbed.Ids[i], member);
                }

                absorbed.Ids.Clear();
                absorbed.Members.Clear();
                _events.Add(new ZoneEvent(ZoneEventKind.Merged, survivor.Frame, absorbed.Frame, shift, 0, 0));
                Destroy(absorbed);
                return true;
            }
        }

        return false;
    }

    private void Rebase()
    {
        foreach (var zone in _zones)
        {
            if (zone.Members.Count == 0)
            {
                continue;
            }

            var centroid = Centroid(zone.Members);
            if (centroid.Length() < Rules.RebaseDistance)
            {
                continue;
            }

            var origin = zone.Origin + centroid;
            var shift = Moved(zone.Origin, origin);
            zone.Origin = origin;
            foreach (ref var member in CollectionsMarshal.AsSpan(zone.Members))
            {
                member.Local -= shift;
            }

            _frames.Place(zone.Frame, FramePlacement.At(zone.Origin));
            _events.Add(new ZoneEvent(ZoneEventKind.Rebased, zone.Frame, default, shift, 0, 0));
        }
    }

    // How far an origin really moved once rounded to the new origin: members move back by exactly this, so their
    // Universe Positions keep every bit the parent frame can hold however often the Zone rebases. The difference is exact
    // whenever the move is no bigger than the origin (Dekker's Fast2Sum); otherwise it is off by under an ulp of the move.
    private static double3 Moved(double3 from, double3 to) => to - from;

    private int Group(int member)
    {
        while (_groups[member] != member)
        {
            _groups[member] = _groups[_groups[member]];
            member = _groups[member];
        }

        return member;
    }

    private void Reserve(int members)
    {
        if (_groups.Length < members)
        {
            var size = Math.Max(members, _groups.Length * 2);
            _groups = new int[size];
            _targets = new ZoneState?[size];
            _sums = new double3[size];
            _sizes = new int[size];
        }
    }

    private ZoneState Create(FrameId parent, double3 origin)
    {
        var frame = _frames.Add(FrameKind.Zone, parent, FramePlacement.At(origin));
        var zone = new ZoneState(frame, parent, origin);
        _zones.Add(zone);
        _ids.Add(frame);
        _byFrame.Add(frame, zone);
        return zone;
    }

    private void Destroy(ZoneState zone)
    {
        _zones.Remove(zone);
        _ids.Remove(zone.Frame);
        _byFrame.Remove(zone.Frame);
        _frames.Remove(zone.Frame);
    }

    private void Join(ZoneState zone, long id, Member member)
    {
        zone.Ids.Add(id);
        zone.Members.Add(member);
        _where[id] = new Location(zone, zone.Ids.Count - 1);
    }

    private void RemoveAt(ZoneState zone, int index)
    {
        var last = zone.Ids.Count - 1;
        if (index != last)
        {
            zone.Ids[index] = zone.Ids[last];
            zone.Members[index] = zone.Members[last];
            _where[zone.Ids[index]] = new Location(zone, index);
        }

        zone.Ids.RemoveAt(last);
        zone.Members.RemoveAt(last);
    }

    private Location Find(long member)
    {
        if (!_where.TryGetValue(member, out var where))
        {
            ThrowNotMember(member);
        }

        return where;
    }

    private ZoneState Get(FrameId zone)
    {
        if (!_byFrame.TryGetValue(zone, out var state))
        {
            throw new ArgumentException($"{zone} is not one of these Zones: it retired or merged, or was never one.", nameof(zone));
        }

        return state;
    }

    private static void ThrowNotMember(long member) =>
        throw new ArgumentException($"Member {member} is in no Zone: add it first, or it was removed or its Zone retired.", nameof(member));

    private record struct Member(double3 Local, long Joined, bool IsPlayer, bool IsAwake);

    private readonly record struct Location(ZoneState Zone, int Index);

    private sealed class ZoneState(FrameId frame, FrameId parent, double3 origin)
    {
        public FrameId Frame { get; } = frame;

        public FrameId Parent { get; } = parent;

        public double3 Origin { get; set; } = origin;

        public long IdleTicks { get; set; }

        public List<long> Ids { get; } = [];

        public List<Member> Members { get; } = [];
    }
}
