using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class WalkerTests
{
    private const double TickSeconds = 1.0 / 30;

    // Ten minutes with nobody near, of a herd of hinds among stone walkers that go each their own way, and of stone walkers that keep together. Each stays clear of trees, rocks,
    // the wall, the model, steep ground, the rim and the others by its own width, comes round, never turns or changes speed with a jerk, and does it all again the
    // same. In a herd nobody is alone for longer than it takes to catch up, and of the hinds about one in seven has her head up (docs/design/herds.md).
    [Theory]
    [InlineData(4, false, 8)]
    [InlineData(5, true, 0)]
    [InlineData(2, false, 3, 2)]
    [Trait("Category", "Slow")]
    public void Walkers_and_herds_roam_clear_of_everything_smoothly_and_the_same_every_time(int stone, bool together, int hinds, int horses = 0)
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var around = new WalkerRules(world, 1, hasStructures: true);
        var ground = new WalkerGround(world.Ground, ForestRecipe.Sample, world.Point, WalkerSystem.Reach, around.Wall.AsSpan(), around.Obstacles.AsSpan());
        Assert.Equal(0, ground.RoomAt(ground.Map.PlaceAt(world.ModelDirection)));
        Assert.Equal(Roam(), Roam());

        string Roam()
        {
            var rules = new WalkerRules(world, stone, hasStructures: true, hinds: hinds, keepsTogether: together, horses: horses);
            using var host = TestHost.Start();
            host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
            Tell(rules, default);
            var (before, walked, alone) = (new Walker[rules.Bodies.Length], new double[rules.Bodies.Length], new double[rules.Bodies.Length]);
            var (heads, longest) = (0, 0.0);
            const int Ticks = 10 * 60 * 30;
            for (var tick = 0; tick < Ticks; tick++)
            {
                host.Authority.RunTicks(1);
                var rows = rules.Walkers.Read(long.MaxValue).To;
                foreach (ref readonly var row in rows)
                {
                    var (walker, id) = (row.Walker, row.Walker.Id);
                    var (place, isAnimal, isHorse) = (ground.Map.PlaceAt(walker.Direction), id >= stone, rules.IsHorse(id));
                    var (radius, nearest) = (rules.Bodies[id].Radius, double.PositiveInfinity);
                    Assert.True(ground.RoomAt(place) >= radius - 0.01, $"walker {id} at {tick * TickSeconds:F1} s has {ground.RoomAt(place):F2} m of room, and needs {radius:F2} m");
                    foreach (ref readonly var other in rows)
                    {
                        var apart = (ground.Map.PlaceAt(other.Walker.Direction) - place).Length();
                        Assert.True(other.Walker.Id == id || apart > radius + rules.Bodies[other.Walker.Id].Radius - 0.01, $"walkers {id} and {other.Walker.Id} touch at {tick * TickSeconds:F1} s: {apart:F2} m apart");
                        nearest = other.Walker.Id != id && other.Walker.Id >= stone == isAnimal && rules.IsHorse(other.Walker.Id) == isHorse ? Math.Min(nearest, apart) : nearest;
                    }

                    if (tick > 0)
                    {
                        Assert.InRange(Math.Abs(walker.Speed - before[id].Speed), 0, (isAnimal ? 1.05 : 0.75) * TickSeconds);
                        Assert.InRange(Math.Abs(walker.TurnRate - before[id].TurnRate), 0, (isAnimal ? 1.25 : 0.65) * TickSeconds);
                    }

                    var plan = isHorse ? WalkerHerds.Horses : isAnimal ? WalkerHerds.Hinds : WalkerHerds.Company;
                    alone[id] = (isAnimal || together) && nearest > plan.Far ? alone[id] + TickSeconds : 0;
                    longest = Math.Max(longest, alone[id]);
                    heads += isAnimal && plan.Habits[row.Habit].Name is not (WalkerHerds.Graze or WalkerHerds.StepOn) ? 1 : 0;
                    walked[id] += walker.Speed * TickSeconds;
                    before[id] = walker;
                }
            }

            var share = (double)heads / (Ticks * Math.Max(1, hinds + horses));
            TestContext.Current.TestOutputHelper!.WriteLine($"Longest alone {longest:F0} s, heads up {share:P0}, walked {string.Join(", ", walked.Select(static metres => $"{metres:F0}"))} m.");
            Assert.InRange(longest, 0, 20);
            Assert.InRange(share, hinds > 0 ? 0.1 : 0, 0.2);
            Assert.All(walked, metres => Assert.InRange(metres, 40, 900));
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

    // Hinds that belong to a place graze about there, three minutes long, and never leave it by more than it takes them to catch up, stop and turn.
    [Fact]
    public void Hinds_keep_to_the_place_they_are_given()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var rules = new WalkerRules(world, 0, hinds: 4, hindsAt: new HindPlace(165, 24, Within: 12));
        using var host = TestHost.Start();
        host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
        Tell(rules, default);
        host.Authority.RunTicks(1);
        var home = rules.Walkers.Read(long.MaxValue).To[0].Walker.Direction;
        for (var tick = 0; tick < 3 * 60 * 30; tick++)
        {
            host.Authority.RunTicks(1);
            foreach (ref readonly var row in rules.Walkers.Read(long.MaxValue).To)
            {
                Assert.InRange((row.Walker.Direction - home).Length() * world.Ground.Radius, 0, 12 + 4);
            }
        }

        // Other systems find them in the World where the client is told they are.
        var told = rules.Walkers.Read(long.MaxValue).To.ToArray().Select(static row => row.Walker).ToHashSet();
        foreach (ref var chunk in host.Authority.World.Query(new QueryDescription().WithAll<Walker>()))
        {
            Assert.All(chunk.GetSpan<Walker>()[..chunk.Count].ToArray(), walker => Assert.Contains(walker, told));
        }
    }

    // As the game draws them: what hangs loose on a hind goes over the very pose her gait makes, and lags when she is moved on. A stone walker
    // has nothing loose.
    [Fact]
    public void What_hangs_loose_on_a_figure_goes_over_its_own_pose()
    {
        var context = new GenContext(new GenScratch(0));
        Assert.Null(new Figure(WalkerBody.Of(StoneWalkerRecipe.From(2, Seed.From(1)), context), []).Loose);
        var hind = WalkerBody.Of(AnimalRecipe.From(AnimalPlan.RedDeerHind, height: 1.05f, Seed.From(1)), context);
        var figure = new Figure(hind, []);
        var pose = figure.Driver.Pose;
        for (var frame = 0; frame < 6; frame++)
        {
            pose.Origin += new double3(0.02, 0, 0);
            figure.Loose!.Apply(pose, default, default, 1.0 / 60);
        }

        Assert.True(pose.Bones[hind.Made!.Names.IndexOf("tail")].Rotation.W < 0.9999f, "Her tail doesn't lag.");
        Assert.Equal(System.Numerics.Quaternion.Identity, pose.Bones[0].Rotation);
    }

    // Something six metres beside a hind frightens her, a player who stands before her doesn't: she goes over into her trot, gets away from it until she feels safe, and stops there.
    [Fact]
    public void A_hind_trots_away_from_what_frightens_her()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var rules = new WalkerRules(world, 0, hinds: 1, hindsAt: new HindPlace(165, 24));
        var map = new FlatMap(world.Point, world.Ground.Radius);
        var scare = new double2(12, -21.6);
        using var host = TestHost.Start();
        host.Authority.Add(new WalkerSystem(host.Authority.World, rules));
        rules.Player.Write(0, [new PlayerState(map.DirectionAt(new double2(2.6, -9.7)) * world.Ground.Radius, 1, IsHeld: false, map.DirectionAt(scare))]);
        var (fastest, way) = (0.0, new List<string>());
        for (var tick = 0; tick < 25 * 30; tick++)
        {
            host.Authority.RunTicks(1);
            var walker = rules.Walkers.Read(long.MaxValue).To[0].Walker;
            fastest = Math.Max(fastest, walker.Speed);
            var place = map.PlaceAt(walker.Direction);
            if (tick % 30 == 29)
            {
                way.Add($"{(tick + 1) / 30}s ({place.X:F0},{place.Y:F0}) {walker.Speed:F1}");
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine("WAY " + string.Join(" ", way));
        var hind = rules.Walkers.Read(long.MaxValue).To[0].Walker;
        Assert.True(fastest > rules.Bodies[0].Gait.Until, $"She went at {fastest:F1} m/s at most and trots from {rules.Bodies[0].Gait.Until:F1} on.");
        Assert.InRange((map.PlaceAt(hind.Direction) - scare).Length(), 28, 45);
        Assert.InRange(hind.Speed, 0, rules.Bodies[0].Gait.Speed);
    }

    // Runs that measure, capture or test name what they want, and none asks for walkers: they stay as they were.
    [Theory]
    [InlineData("", 3, true, 8, null, 0.0, 20.0, false, 1)]
    [InlineData("--stop meadow --screenshot a.png --quit", 0, true)]
    [InlineData("--walkers 0", 0, true)]
    [InlineData("--settings Quality=Low --walkers 10", 10, true)]
    [InlineData("--walkers 3:push", 3, false)]
    [InlineData("--walkers 5:together:push", 5, false, 0, null, 0.0, 20.0, true)]
    [InlineData("--hinds 2 --quit", 0, true, 2)]
    [InlineData("--horses 2 --quit", 0, true, 0, null, 0.0, 20.0, false, 2)]
    [InlineData("--hinds 1:255:40", 0, true, 1, 255.0, 40.0)]
    [InlineData("--hinds 1:255:40:8", 0, true, 1, 255.0, 40.0, 8.0)]
    public void Only_a_game_started_without_a_flag_has_walkers_unasked(string commandLine, int walkers, bool stopForPlayer, int hinds = 0, double? bearing = null, double metres = 0, double within = 20, bool together = false, int horses = 0)
    {
        var args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((walkers, stopForPlayer, together), WalkerFeature.Read(args));
        Assert.Equal(hinds, WalkerFeature.ReadHinds(args).Count);
        Assert.Equal(horses, WalkerFeature.ReadHorses(args).Count);
        Assert.Equal(bearing is { } way ? new HindPlace(way, metres, within) : null, WalkerFeature.ReadHinds(args).At);
    }

    private static void Tell(WalkerRules rules, double3 player, int morning = 1) => rules.Player.Write(0, [new PlayerState(player, morning, IsHeld: false)]);
}
