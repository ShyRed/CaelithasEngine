using Brutal.Numerics;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Zones follow their members: an entity outside every core makes a Zone, the origin moves to the members' centroid
/// when it drifts 1 km, groups more than 4 km apart split, groups less than 2 km apart merge, and a Zone with no player
/// and nothing awake for 30 s retires. Through all of it no member's Universe Position moves.
/// </summary>
public sealed class ZonesTests
{
    private const int TicksPerSecond = 30;
    private static readonly double3 Spawn = new(6.4e6, 0, 0);

    [Fact]
    public void Script_CreatesRebasesSplitsMergesAndRetires()
    {
        var world = new Surface();
        var zones = world.Zones;

        // Two players spawn together; a rock 5 km away is outside their core, so it gets its own Zone.
        var home = world.Add(1, Spawn, isPlayer: true);
        Assert.Equal(home, world.Add(2, Spawn + new double3(0, 500, 0), isPlayer: true));
        var rock = world.Add(3, Spawn + new double3(0, 0, 5_000), isPlayer: false);
        Assert.NotEqual(home, rock);

        // The rock sleeps: its Zone retires after exactly 30 s, and hands its members back to be saved.
        zones.SetAwake(3, false);
        for (var tick = 1; tick < 30 * TicksPerSecond; tick++)
        {
            Assert.Empty(world.Tick().ToArray());
        }

        var retired = Assert.Single(world.Tick().ToArray());
        Assert.Equal(new ZoneEvent(ZoneEventKind.Retired, rock, default, default, 0, 1), retired);
        Assert.Equal([new RetiredMember(3, new UniversePosition(world.BodyFixed, Spawn + new double3(0, 0, 5_000)))], zones.RetiredMembers.ToArray());
        Assert.Equal(1, zones.All.Length);

        // Player 2 walks east 100 m per Tick. At 2 km apart the centroid has drifted 1 km: the origin follows it.
        var events = new List<ZoneEvent>();
        while (zones.ZoneOf(2) == home)
        {
            world.Walk(2, new double3(0, 100, 0));
            events.AddRange(world.Tick().ToArray());
        }

        var rebase = events.First(e => e.Kind == ZoneEventKind.Rebased);
        Assert.Equal(home, rebase.Zone);
        Assert.True(rebase.Shift.Length() >= 1_000 && rebase.Shift.Length() < 1_100, $"Rebased by {rebase.Shift}.");

        // At more than 4 km apart they split. Both groups are one player, so the older member keeps the Zone.
        var split = events.Single(e => e.Kind == ZoneEventKind.Split);
        Assert.Equal(home, split.Zone);
        var away = split.Other;
        Assert.Equal(away, zones.ZoneOf(2));
        Assert.InRange(world.Gap(1, 2), 4_000, 4_100);

        // Walking back, they merge once less than 2 km apart, into the older Zone.
        events.Clear();
        while (zones.ZoneOf(2) == away)
        {
            world.Walk(2, new double3(0, -100, 0));
            events.AddRange(world.Tick().ToArray());
        }

        var merge = events.Single(e => e.Kind == ZoneEventKind.Merged);
        Assert.Equal((ZoneEventKind.Merged, home, away), (merge.Kind, merge.Zone, merge.Other));
        Assert.InRange(world.Gap(1, 2), 1_900, 2_000);

        // With everyone gone, the Zone retires at the next Tick.
        zones.Remove(1);
        zones.Remove(2);
        Assert.Equal(ZoneEventKind.Retired, Assert.Single(world.Tick().ToArray()).Kind);
        Assert.Equal(0, zones.All.Length);
    }

    [Fact]
    public void Rebasing_FarFromTheParentOrigin_LosesNothing()
    {
        // A ship 1 AU from its star, moved by physics in Zone-local metres, rebases on every one of 20,000 Ticks. The
        // origin rounds to 31 µm there, so each rebase must move members back by exactly what the origin moved.
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zones = new Zones(frames, TicksPerSecond);
        var start = new double3(1.5e11, 0, 0);
        zones.Add(1, new UniversePosition(system, start), isPlayer: true);
        var step = new double3(1_000.3, 0, 0);
        const int Ticks = 20_000;
        for (var tick = 0; tick < Ticks; tick++)
        {
            zones.Move(1, zones.PositionOf(1).Offset + step);
            Assert.Equal(ZoneEventKind.Rebased, Assert.Single(zones.Update().ToArray()).Kind);
        }

        var at = frames.Convert(zones.PositionOf(1), system).Offset;
        Assert.True(double3.Distance(at, start + (Ticks * step)) < 1e-4, $"Drifted to {at}.");
    }

    [Fact]
    public void RandomWalks_KeepEveryPositionAndEveryZoneRule()
    {
        var steps = Gen.Double[-250, 250].Select(Gen.Double[-250, 250], (y, z) => new double3(0, y, z)).Array[12];
        var starts = Gen.Double[-6_000, 6_000].Select(Gen.Double[-6_000, 6_000], (y, z) => new double3(0, y, z)).Array[2, 12];
        Gen.Select(starts, steps.Array[40]).Sample((start, walk) =>
        {
            var world = new Surface();
            for (var i = 0; i < start.Length; i++)
            {
                world.Add(i, Spawn + start[i], isPlayer: true);
            }

            foreach (var step in walk)
            {
                for (var i = 0; i < start.Length; i++)
                {
                    world.Walk(i, step[i]);
                }

                world.Tick();
                world.AssertRulesHold(start.Length);
            }
        }, iter: 300);
    }

    /// <summary>A planet's surface with Zones on it, and where every member truly is, in body-fixed metres.</summary>
    private sealed class Surface
    {
        private readonly Dictionary<long, double3> _truth = [];

        public Surface()
        {
            var galaxy = Frames.Add(FrameKind.Galaxy, Frames.Root, FramePlacement.InSector(default, default));
            var system = Frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
            var planet = Frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(new double3(1.5e11, 0, 0)));
            BodyFixed = Frames.AddBodyFixed(planet, new Spin(doubleQuat.Identity, 86_164_090_500, UniverseTime.Epoch, 0));
            Zones = new Zones(Frames, TicksPerSecond);
        }

        public ReferenceFrames Frames { get; } = new();

        public FrameId BodyFixed { get; }

        public Zones Zones { get; }

        public FrameId Add(long member, double3 at, bool isPlayer)
        {
            _truth[member] = at;
            return Zones.Add(member, new UniversePosition(BodyFixed, at), isPlayer);
        }

        // What physics does: moves the member inside its Zone, in Zone-local metres.
        public void Walk(long member, double3 step)
        {
            _truth[member] += step;
            var zone = Zones.ZoneOf(member);
            Zones.Move(member, _truth[member] - Zones.OriginOf(zone).Offset);
        }

        public ReadOnlySpan<ZoneEvent> Tick() => Zones.Update();

        public double Gap(long a, long b) => double3.Distance(_truth[a], _truth[b]);

        public void AssertRulesHold(int members)
        {
            for (var i = 0; i < members; i++)
            {
                var position = Frames.Convert(Zones.PositionOf(i), BodyFixed);
                Assert.True(double3.Distance(position.Offset, _truth[i]) < 1e-6, $"Member {i} moved to {position.Offset}, but is at {_truth[i]}.");
            }

            foreach (var zone in Zones.All)
            {
                var ids = Zones.MembersOf(zone).ToArray();
                var centroid = ids.Aggregate(default(double3), (sum, id) => sum + _truth[id]) / ids.Length;
                Assert.True(double3.Distance(centroid, Zones.OriginOf(zone).Offset) < 1_000, $"Zone {zone} drifted 1 km from its members.");
                Assert.Equal(ids.Length, Connected(ids, ids[0], 4_000).Count);
            }

            var all = Zones.All.ToArray();
            for (var a = 0; a < all.Length; a++)
            {
                for (var b = a + 1; b < all.Length; b++)
                {
                    var gap = Zones.MembersOf(all[a]).ToArray().Min(i => Zones.MembersOf(all[b]).ToArray().Min(j => Gap(i, j)));
                    Assert.True(gap >= 2_000, $"Zones {all[a]} and {all[b]} are {gap} m apart and should have merged.");
                }
            }
        }

        private HashSet<long> Connected(long[] ids, long from, double link)
        {
            var reached = new HashSet<long> { from };
            var queue = new Queue<long>([from]);
            while (queue.TryDequeue(out var id))
            {
                foreach (var other in ids)
                {
                    if (Gap(id, other) <= link && reached.Add(other))
                    {
                        queue.Enqueue(other);
                    }
                }
            }

            return reached;
        }
    }
}
