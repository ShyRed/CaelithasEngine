using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Gameplay.Movement;

namespace CaelithasEngine.Gameplay.Tests;

/// <summary>Three unlike herds on one stony field: hinds that graze, stone walkers that wander together, and people on a market place.</summary>
public class HerdTests
{
    private const double Tick = 0.05;
    private static readonly Stones Field = new();

    private static readonly HerdPlan Hinds = new()
    {
        Habits =
        [
            new("graze") { Seconds = (5, 20), Weight = 3, Catching = 1 },
            new("step") { Seconds = (3, 8), Metres = (1, 3), Pace = 0.4, Weight = 3 },
            new("look up") { Seconds = (4, 10), Weight = 0.8, Catching = 0.5 },
        ],
        Near = 3,
    };

    private static readonly HerdPlan Walkers = new()
    {
        Habits =
        [
            new("walk") { Seconds = (20, 60), Metres = (10, 30), Pace = 1, Catching = 2 },
            new("stand") { Seconds = (3, 12) },
        ],
        Near = 4,
        Far = 15,
    };

    private static readonly HerdPlan Market = new()
    {
        Habits =
        [
            new("talk") { Seconds = (20, 60), Facing = Facing.Neighbour, Catching = 2 },
            new("stroll") { Seconds = (5, 15), Metres = (3, 8), Pace = 0.7, Weight = 0.5 },
        ],
        Neighbours = 1,
        Near = 0.9,
        Far = 2,
    };

    public static TheoryData<string> Herds => ["hinds", "walkers", "market"];

    [Theory]
    [MemberData(nameof(Herds))]
    public void A_herd_keeps_together_and_touches_nothing(string name)
    {
        var (plan, body, within) = Of(name);
        var (herd, again) = (Make(plan, body, within), Make(plan, body, within));
        var (alone, longest) = (new double[8], 0.0);
        var did = new int[plan.Habits.Length];
        var went = 0.0;
        for (var tick = 0; tick < 600 / Tick; tick++)
        {
            var before = Field.Map.PlaceAt(herd.Members[0].Course.Direction);
            herd.Tick([], Tick);
            again.Tick([], Tick);
            went += Far(before, Field.Map.PlaceAt(herd.Members[0].Course.Direction));
            for (var i = 0; i < herd.Members.Length; i++)
            {
                var place = Field.Map.PlaceAt(herd.Members[i].Course.Direction);
                did[herd.Members[i].Habit]++;
                Assert.True(Field.RoomAt(place) >= body.Radius, $"{i} is {Field.RoomAt(place):F2} m from a stone after {tick * Tick:F0} s");
                Assert.True(Far(place, default) <= within + plan.Far, $"{i} is {Far(place, default):F1} m out after {tick * Tick:F0} s");

                var near = double.PositiveInfinity;
                for (var k = 0; k < herd.Members.Length; k++)
                {
                    near = k == i ? near : Math.Min(near, Far(place, Field.Map.PlaceAt(herd.Members[k].Course.Direction)));
                }

                Assert.True(near >= 2 * body.Radius, $"{i} is {near:F2} m from another after {tick * Tick:F0} s");
                alone[i] = near > plan.Far ? alone[i] + Tick : 0;
                longest = Math.Max(longest, alone[i]);
            }
        }

        // Nobody stays alone for longer than it needs to catch up, everything in the plan is done, and nobody stands rooted.
        Assert.True(longest < 30, $"one was alone for {longest:F0} s");
        Assert.All(did, count => Assert.True(count > 0.02 * did.Sum(), string.Join(", ", did)));
        Assert.True(went > 5, $"the first went {went:F1} m in ten minutes");
        Assert.Equal(herd.Members, again.Members);
    }

    [Fact]
    public void Who_talks_faces_the_nearest_other()
    {
        var herd = new Herd(Market, Field, default, Seed.From(3));
        herd.Add(Of("market").Body, Field.Map.Standing(new double2(0, 0), new double2(-1, 0)));
        herd.Add(Of("market").Body, Field.Map.Standing(new double2(1.4, 0), new double2(1, 0)));
        var (talked, facing) = (0, 0);
        for (var tick = 0; tick < 300 / Tick; tick++)
        {
            herd.Tick([], Tick);
            var (one, other) = (herd.Members[0].Course, herd.Members[1].Course);
            if (herd.Members[0].Habit == Market.IndexOf("talk"))
            {
                var towards = Field.Map.PlaceAt(other.Direction) - Field.Map.PlaceAt(one.Direction);
                talked++;
                facing += double2.Dot(Field.Map.WayOf(one.Heading), towards) > 0.9 * Far(towards, default) ? 1 : 0;
            }
        }

        // The rest of the time it still turns, as at the start, when they stand back to back.
        Assert.True(facing > 0.7 * talked, $"{facing} of {talked} Ticks");
    }

    // One is shot, one is born, and somebody rides a third right through the herd, for a minute. The numbers stay whose they were, the ridden one goes where it is
    // taken, nobody runs into it, and once its rider is off it goes its own way. Only a larger herd than ever takes memory.
    [Fact]
    public void Members_come_and_go_and_can_be_led()
    {
        var (plan, body, within) = Of("hinds");
        var herd = Make(plan, body, within);
        herd.Remove(2);
        Assert.Throws<ArgumentException>(() => herd.Remove(2));
        Assert.Equal(8, herd.Add(body with { Radius = 0.5 }, Field.Map.Standing(new double2(0, 12), new double2(1, 0))));
        Assert.Equal([0, 1, 3, 4, 5, 6, 7, 8], herd.Members.ToArray().Select(static member => member.Id));

        var steering = new Steering(Field, body);
        var ridden = herd.Members[0].Course;
        for (var tick = 0; tick < 60 / Tick; tick++)
        {
            // Its rider sees nobody, but goes slowly.
            ridden = steering.Step(ridden, [], new double2(0, 1), 0.3, Tick);
            herd.Lead(0, ridden);
            herd.Tick([], Tick);
            Assert.Equal(new HerdMember(0, ridden, herd.Members[0].Habit, IsLed: true), herd.Members[0]);
        }

        herd.Release(0);
        Allocations.AssertNone(() => herd.Tick([], Tick), runs: 60 * 20);
        Assert.False(herd.Members[0].IsLed);
        Assert.NotEqual(ridden, herd.Members[0].Course);
    }

    // The middle of its two neighbours is where it stands, and both are too far off: it goes after one of them, and all three come together.
    [Fact]
    public void One_just_between_two_far_ones_goes_after_one()
    {
        var herd = new Herd(Hinds, Field, default, Seed.From(5));
        foreach (var east in (ReadOnlySpan<double>)[0, -12, 12])
        {
            herd.Add(Of("hinds").Body, Field.Map.Standing(new double2(east, 0), new double2(0, 1)));
        }

        for (var tick = 0; tick < 40 / Tick; tick++)
        {
            herd.Tick([], Tick);
        }

        var places = herd.Members.ToArray().Select(static member => Field.Map.PlaceAt(member.Course.Direction)).ToArray();
        Assert.All(places, place => Assert.InRange(places.Max(other => Far(place, other)), 2, Hinds.Far + 1));
    }

    [Theory]
    [InlineData("gallop", "'gallop'. It has: 'graze', 'step', 'look up'")]
    [InlineData("graze", "'graze', which stands")]
    public void A_wrong_name_is_told_when_the_herd_is_made(string following, string message) =>
        Assert.Contains(message, Assert.Throws<ArgumentException>(() => Make(Hinds with { Following = following }, Of("hinds").Body, 20)).Message, StringComparison.Ordinal);

    private static (HerdPlan Plan, SteeringPlan Body, double Within) Of(string name) => name switch
    {
        "hinds" => (Hinds, new SteeringPlan(0.9, 1.1), 20),
        "walkers" => (Walkers, new SteeringPlan(1.2, 1.3) { Gap = 0.6 }, 40),
        _ => (Market, new SteeringPlan(0.3, 1.2) { Gap = 0.1, MostTurn = 1.5, TurnPush = 3 }, 10),
    };

    private static Herd Make(HerdPlan plan, SteeringPlan body, double within)
    {
        var herd = new Herd(plan with { Range = within }, Field, default, Seed.From(11));
        for (var i = 0; i < 8; i++)
        {
            herd.Add(body, Field.Map.Standing(new double2(((i % 3) - 1) * (plan.Near + 1), ((i / 3) - 1) * (plan.Near + 1)), new double2(i % 2 == 0 ? 1 : -1, 0)));
        }

        return herd;
    }

    private static double Far(double2 a, double2 b) => Math.Sqrt(double2.Dot(a - b, a - b));

    // A stone every 17 m, 1 m across.
    private sealed class Stones : IOpenGround
    {
        public FlatMap Map { get; } = new(new double3(1, 0.4, 0.3), 200_000);

        public double RoomAt(double2 place)
        {
            var x = place.X - 8.5 - (17 * Math.Round((place.X - 8.5) / 17));
            var y = place.Y - 8.5 - (17 * Math.Round((place.Y - 8.5) / 17));
            return Math.Max(0, Math.Sqrt((x * x) + (y * y)) - 0.5);
        }
    }
}
