using Brutal.Numerics;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class WalkerTests
{
    private const double TickSeconds = 1.0 / 30;

    // Ten minutes of ten walkers, with nobody near: each stays clear of trees, rocks, the wall, the model, steep ground, the rim and the others by
    // its own width, comes round, never turns or changes speed with a jerk, and does it all again the same.
    [Fact]
    [Trait("Category", "Slow")]
    public void Walkers_roam_clear_of_everything_smoothly_and_the_same_every_time()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var around = new WalkerRules(world, 1, hasStructures: true);
        var ground = new WalkerGround(world.Ground, ForestRecipe.Sample, world.Point, WalkerSystem.Reach, around.Wall.AsSpan(), around.Obstacles.AsSpan());

        Assert.Equal(0, ground.Clearance(ground.PlaceAt(world.ModelDirection)));
        Assert.Equal(Roam(), Roam());

        string Roam()
        {
            var rules = new WalkerRules(world, WalkerRules.Most, hasStructures: true);
            using var host = TestHost.Start();
            host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
            Tell(rules, default);
            var (before, walked) = (new Walker[WalkerRules.Most], new double[WalkerRules.Most]);
            for (var tick = 0; tick < 10 * 60 * 30; tick++)
            {
                host.Authority.RunTicks(1);
                var rows = rules.Walkers.Read(long.MaxValue).To;
                foreach (ref readonly var row in rows)
                {
                    var (walker, id) = (row.Walker, row.Walker.Id);
                    var place = ground.PlaceAt(walker.Direction);
                    var radius = rules.Bodies[id].Radius;
                    Assert.True(ground.Clearance(place) >= radius - 0.01, $"walker {id} at {tick * TickSeconds:F1} s has {ground.Clearance(place):F2} m of room, and needs {radius:F2} m");
                    foreach (ref readonly var other in rows)
                    {
                        var apart = (ground.PlaceAt(other.Walker.Direction) - place).Length();
                        Assert.True(other.Walker.Id == id || apart > radius + rules.Bodies[other.Walker.Id].Radius - 0.01, $"walkers {id} and {other.Walker.Id} touch at {tick * TickSeconds:F1} s: {apart:F2} m apart");
                    }

                    if (tick > 0)
                    {
                        Assert.InRange(Math.Abs(walker.Speed - before[id].Speed), 0, 0.75 * TickSeconds);
                        Assert.InRange(Math.Abs(walker.TurnRate - before[id].TurnRate), 0, 0.65 * TickSeconds);
                    }

                    walked[id] += walker.Speed * TickSeconds;
                    before[id] = walker;
                }
            }

            Assert.All(walked, metres => Assert.InRange(metres, 60, 900));
            return string.Join('\n', before);
        }
    }

    // The player comes up to a walker: it stops, turns to them and looks, then goes on though they stay. No Tick allocates. And
    // with the next morning it begins anew.
    [Fact]
    public void A_walker_stops_and_looks_at_the_player_who_comes_near_and_then_goes_on()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var rules = new WalkerRules(world, 1);
        using var host = TestHost.Start();
        host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
        Tell(rules, default);
        host.Authority.RunTicks(1);
        var start = Now().Walker;
        while (Now().Walker.Speed < 0.5)
        {
            host.Authority.RunTicks(1);
            Assert.InRange(host.Authority.TicksRun, 0, 30 * 60);
        }

        // Between two Ticks it is between its two places, as far along as the time is.
        var before = Now();
        host.Authority.RunTicks(1);
        var half = WalkerState.Between(before, Now(), 0.5);
        var step = Now().Walker.Direction - before.Walker.Direction;
        Assert.InRange(step.Length() * world.Ground.Radius, 0.4 * TickSeconds, 1.5 * TickSeconds);
        Assert.Equal(0, (half.Walker.Direction - before.Walker.Direction - (step * 0.5)).Length() * world.Ground.Radius, 1e-6);
        Assert.Equal(before.Age + (0.5 * TickSeconds), half.Age, 1e-9);

        // Eight metres to its left.
        var walker = Now().Walker;
        var left = double3.Cross(walker.Direction, walker.Heading);
        var player = (walker.Direction * world.Ground.Radius) + (left * 8);
        Tell(rules, player);
        host.Authority.RunTicks(8 * 30);

        var (seen, toPlayer) = (Now(), player - (Now().Walker.Direction * world.Ground.Radius));
        Assert.True(seen.Looks);
        Assert.Equal(player, seen.LookAt);
        Assert.Equal(0, seen.Walker.Speed, 1e-9);
        Assert.InRange(double3.Dot(seen.Walker.Heading, toPlayer) / toPlayer.Length(), 0.97, 1.001);

        Allocations.AssertNone(() => host.Authority.RunTicks(1));
        host.Authority.RunTicks(20 * 30);
        Assert.True((Now().Walker.Direction - seen.Walker.Direction).Length() * world.Ground.Radius > 2, "it stands there for good");

        // The main menu and Play again, all before the next Tick: it stands where it began, and of the last morning nothing is
        // seen any more, however far back one looks.
        Tell(rules, default, morning: 2);
        host.Authority.RunTicks(2);
        var again = rules.Walkers.Read(0);
        Assert.Equal(2, again.Epoch);
        Assert.Equal(start, again.From[0].Walker);

        WalkerState Now() => rules.Walkers.Read(long.MaxValue).To is [var row] ? row : default;
    }

    // Somebody stands on the way of a walker, where it went when nobody was there. By the sample's own rule it keeps its distance; without the rule it
    // looks at them, then walks right through where they stand, and it is their body that has to give way.
    [Fact]
    public void A_walker_keeps_away_from_the_player_only_by_the_rule()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var way = Walk(default, stops: true, seconds: 60);
        var arrives = way.FindIndex(30 * 20, walker => walker.Speed == 0);
        Assert.True(arrives > 0, "It never rests.");
        var player = way[arrives - (8 * 30)].Direction * world.Ground.Radius;

        var room = new WalkerRules(world, 1).Bodies[0].Radius + 1.5;
        Assert.InRange(Nearest(stops: true), room, 13);
        Assert.InRange(Nearest(stops: false), 0, 1);

        double Nearest(bool stops) => Walk(player, stops, seconds: 80).Min(walker => ((walker.Direction * world.Ground.Radius) - player).Length());

        List<Walker> Walk(double3 player, bool stops, int seconds)
        {
            var rules = new WalkerRules(world, 1, stopsForPlayer: stops);
            using var host = TestHost.Start();
            host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
            Tell(rules, player);
            var walked = new List<Walker>();
            for (var tick = 0; tick < seconds * 30; tick++)
            {
                host.Authority.RunTicks(1);
                walked.Add(rules.Walkers.Read(long.MaxValue).To[0].Walker);
            }

            return walked;
        }
    }

    // Runs that measure, capture or test name what they want, and none asks for walkers: they stay as they were.
    [Theory]
    [InlineData("", 3, true)]
    [InlineData("--stop meadow --screenshot a.png --quit", 0, true)]
    [InlineData("--walkers 0", 0, true)]
    [InlineData("--settings Quality=Low --walkers 10", 10, true)]
    [InlineData("--walkers 3:push", 3, false)]
    public void Only_a_game_started_without_a_flag_has_walkers_unasked(string commandLine, int walkers, bool stopForPlayer) =>
        Assert.Equal((walkers, stopForPlayer), WalkerFeature.Read(commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

    private static void Tell(WalkerRules rules, double3 player, int morning = 1) => rules.Player.Write(0, [new PlayerState(player, morning, IsHeld: false)]);
}
