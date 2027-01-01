using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// The other worlds of the home's Star System (docs/design/sample-worlds.md): which one a run names, and where the player lands.
public sealed class OtherWorldTests
{
    private static readonly DawnWorld World = DawnWorld.Generate(DawnRecipe.Sample);

    [Theory]
    [InlineData("5", null)]
    [InlineData("12", null)]
    [InlineData("5:frozen", null)]
    [InlineData("5:frozen:7", null)]
    [InlineData("6", "0, 1, 2, 5, ")]
    [InlineData("8", "0, 1, 2, 5, ")]
    [InlineData("99", "0, 1, 2, 5, ")]
    [InlineData("5:lukewarm", "temperate, noise, desert, ocean, frozen or rocky")]
    [InlineData("5:frozen:cold", "--world 5:frozen:7")]
    [InlineData("frozen", "--world 5")]
    public void A_world_is_a_rocky_body_beside_the_home_as_it_is_or_made_to_order(string value, string? wrong)
    {
        BodyRecipe Read() => WorldChoice.Parse(value).Recipe(World.System, World.Recipe.Galaxy.Seed);
        if (wrong is not null)
        {
            Assert.Contains(wrong, Assert.Throws<ArgumentException>(() => Read()).Message, StringComparison.Ordinal);
            return;
        }

        var (recipe, choice) = (Read(), WorldChoice.Parse(value));
        Assert.Equal(value, choice.ToString());
        Assert.Equal(World.System.Bodies[choice.Body].Radius, recipe.Radius);
        Assert.Equal(choice.Kind is null ? null : BodyRecipe.Frozen.MeanTemperature, recipe.MeanTemperature);
        Assert.NotEqual((choice with { Seed = choice.Seed + 1 }).Recipe(World.System, World.Recipe.Galaxy.Seed).Seed, recipe.Seed);
    }

    // The six worlds a measurement goes to: from the commit's hash alone, so nobody picks them. Five like Earth, then one that isn't.
    [Fact]
    public void A_commit_picks_the_same_six_worlds_every_time()
    {
        var worlds = HashedWorlds.Of("45e576f2bb62");
        Assert.Equal(worlds, HashedWorlds.Of("45e576f2bb62"));
        Assert.Empty(worlds.Select(world => world.Recipe.Seed).Intersect(HashedWorlds.Of("45e576f2bb63").Select(world => world.Recipe.Seed)));
        Assert.Equal(["hash:1", "hash:2", "hash:3", "hash:4", "hash:5", "hash:6"], worlds.Select(world => world.Name));
        Assert.Equal([true, true, true, true, true, false], worlds.Select(world => world.Recipe.Check() is { Mass: >= 0.5 * 5.972e24 and <= 2 * 5.972e24, Pressure: >= 0.02 }));
    }

    // The last few worlds stay, so a second visit makes nothing; two can't share a place, the one the player is on is never
    // given up, and with the morning all are gone. A moon goes round its planet.
    [Fact]
    public void The_last_worlds_asked_for_stay_and_leave_with_the_morning()
    {
        using var host = TestHost.Start(builder => builder.UseBodies());
        var frames = new ReferenceFrames();
        var system = frames.Add(FrameKind.StarSystem, frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default)), FramePlacement.InSector(default, default));
        var home = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(World.Sky.Orbit.PositionAt(World.Start)));
        var worlds = new OtherWorlds(host.Game, World, frames, system, home);
        var first = worlds.Ask(new WorldChoice(5));
        var moon = worlds.Ask(new WorldChoice(12));
        Assert.Equal(home, frames.ParentOf(moon.Body.InertialFrame));
        Assert.Same(first, worlds.Ask(new WorldChoice(5)));
        Assert.Same(first, worlds.Last);

        Assert.Throws<InvalidOperationException>(() => worlds.Ask(new WorldChoice(5, "frozen"), on: first));
        var frozen = worlds.Ask(new WorldChoice(5, "frozen"), on: moon);
        Assert.True(first.Body.IsRemoved && !frozen.Body.IsRemoved);
        foreach (var body in (int[])[0, 1, 2])
        {
            worlds.Ask(new WorldChoice(body), on: moon);
        }

        Assert.Equal((OtherWorlds.Most, false, true), (host.Game.Bodies.Count, moon.Body.IsRemoved, frozen.Body.IsRemoved));

        // One the player is on the way to stays as well.
        Assert.Throws<InvalidOperationException>(() => worlds.Ask(new WorldChoice(2, "desert"), going: worlds.Ask(new WorldChoice(2))));

        // The sun as the orbits have it, for a moon whose planet moves with Universe Time too.
        var far = worlds.Ask(new WorldChoice(11), on: moon);
        var time = new UniverseTime(World.Start.Microseconds + (100 * 86_400_000_000L));
        worlds.MoveTo(time);
        frames.Update(time);
        var (planet, own) = (World.System.Bodies[World.System.Bodies[11].Parent].Orbit, World.System.Bodies[11].Orbit);
        var sun = frames.Between(far.Body.InertialFrame, far.Body.Frame).ApplyDirection((planet.PositionAt(time) + own.PositionAt(time)) * -1);
        Assert.Equal(1, double3.Dot(worlds.SunFrom(far.Body), sun / sun.Length()), 1e-9);

        // And where it will stand ten hours later, by the world's turning alone.
        var soon = worlds.SunFrom(far.Body, 36_000);
        worlds.MoveTo(new UniverseTime(time.Microseconds + 36_000_000_000L));
        frames.Update(new UniverseTime(time.Microseconds + 36_000_000_000L));
        Assert.InRange(double3.Dot(worlds.SunFrom(far.Body), soon), Math.Cos(0.02), 1.000_001);
        Assert.True(double3.Dot(worlds.SunFrom(far.Body), sun / sun.Length()) < Math.Cos(0.03), "It turns too slowly to tell.");
        worlds.MoveTo(time);
        frames.Update(time);

        // As bright as its light says against Earth's 1,361 W/m², give or take where it is on its way round, and as large as its star.
        var (lux, radius) = worlds.SunAt(far.Body);
        Assert.InRange(lux / 128_000 / (BodyOrbit.Of(World.System, 11).Light / 1_361), 0.8, 1.25);
        Assert.Equal(World.System.Star.Radius, Math.Sin(radius) * sun.Length(), 1);

        // The menu's planets have places of their own on one orbit, so any of them can be asked for from any other.
        var (ice, desert) = (Planets.Examples[4], Planets.Examples[3]);
        var there = worlds.Ask(ice);
        var second = worlds.Ask(desert, on: there);
        Assert.Equal((there, second, there), (worlds.Find(ice), worlds.Find(desert), worlds.Ask(ice)));
        Assert.NotEqual(there.Place, second.Place);
        frames.Update(time);
        var apart = frames.Between(there.Body.InertialFrame, second.Body.InertialFrame).Apply(default).Length();
        Assert.InRange(apart / World.System.Bodies[Planets.OrbitOf].Orbit.SemiMajorAxis, 0.5, 2.1);
        Assert.Equal(BodyOrbit.Of(World.System, Planets.OrbitOf), second.Body.Place!.Seasons);
        worlds.Clear();
        Assert.Empty(host.Game.Bodies);
    }

    // A cut: the change is made after a black Frame; it opens once the place is there, but not before the exposure and the shadows
    // had their Frames, and after two seconds at the latest.
    [Theory]
    [InlineData(1, 8)]
    [InlineData(30, 30)]
    [InlineData(int.MaxValue, 60)]
    public void A_cut_is_made_in_the_dark_which_ends_once_the_place_is_there(int thereAfter, int dark)
    {
        const double Frame = 1 / 30.0;
        var changed = 0;
        var curtain = Curtain.Before(() => changed++);
        for (var last = 0f; changed == 0; last = curtain.Black)
        {
            Assert.InRange(curtain.Black, last, 1);
            var wasBlack = curtain.Black == 1;
            curtain.Advance(Frame, isThere: false);
            Assert.Equal(wasBlack, changed == 1);
        }

        var frames = 0;
        for (; curtain.IsDown; frames++)
        {
            Assert.Equal(1, curtain.Black);
            curtain.Advance(Frame, isThere: frames + 1 >= thereAfter);
        }

        Assert.InRange(frames, dark, dark + 1);
        Eventually.Until(() => { curtain.Advance(Frame, isThere: false); return curtain.IsOpen; }, "it to open", maxSpins: 14);
        Assert.Equal((0f, 1), (curtain.Black, changed));
    }

    // Who has asked to go is taken from the game, the pause Screen and the planets, and not out of the middle of their settings.
    [Fact]
    public void A_trip_waits_until_the_player_has_left_the_settings()
    {
        Assert.True(DawnScene.MayLeave(null) && DawnScene.MayLeave(new PauseScreen(null!, null!)) && DawnScene.MayLeave(new BodyScreen(new PlanetTrips(null!))));
        Assert.False(DawnScene.MayLeave(new SettingsScreen(null!, null!)) || DawnScene.MayLeave(new ControlsScreen(null!)));
    }

    // No click is lost, whenever it comes: while the picture falls dark, is dark or opens again, the last wish is where the player ends
    // up. What isn't ready is waited for in the open, a wish given up leaves them where they are, and the same click twice makes one
    // cut.
    [Fact]
    public void The_last_wish_counts_whenever_it_is_made()
    {
        const double Frame = 1 / 60.0;
        Wish away = new(WishKind.World), home = new(WishKind.Home), later = new(WishKind.Land);
        for (var after = 0; after < 80; after++)
        {
            foreach (var last in (Wish?[])[away, home, null, later])
            {
                var (place, isReady, made) = (home, false, 0);
                var cuts = new Cuts(wish => wish != later || isReady, wish => (place, made) = (wish, made + 1));
                cuts.Want(away);
                Run(after);
                var left = place;
                if (last is { } wish)
                {
                    cuts.Want(wish);
                }
                else
                {
                    cuts.Forget();
                }

                Run(150);
                Assert.True(cuts.IsOpen, $"The picture is still dark after a click {after} Frames on.");
                Assert.Equal(last == later ? left : last ?? left, place);
                Assert.InRange(made, 0, last == away && after < 45 ? 1 : 2);
                isReady = true;
                Run(150);
                Assert.Equal((last ?? left, null, 0f), (place, cuts.Wish, cuts.Black));

                void Run(int frames)
                {
                    for (var n = 0; n < frames; n++)
                    {
                        cuts.Advance(Frame, isThere: true);
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData("4:go,9:down:15,31:home", 3)]
    [InlineData("0:go", 1)]
    [InlineData("0.6:use,5.3:use", 2)]
    [InlineData("4:go,3:home", 0)]
    [InlineData("4:down", 0)]
    [InlineData("go", 0)]
    public void A_tour_names_what_happens_and_when(string value, int steps)
    {
        if (steps == 0)
        {
            Assert.Contains("--tour 3:go,7:down:15,26:home", Assert.Throws<ArgumentException>(() => Tour.Parse(value)).Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(steps, Tour.Parse(value).Steps.Length);
    }

    // What kind of world it is: by the warmth and rain of the land alone, not of the sea beside it, and without air by neither. Only a warm desert has
    // stones.
    [Theory]
    [InlineData(1, 200, 288, 0.9, "Green", 0)]
    [InlineData(1, 200, 288, 0.35, "Green", 0)]
    [InlineData(1, 200, 288, 0.247, "Steppe", 0)]
    [InlineData(1, 200, 288, 0.05, "Desert", 1)]
    [InlineData(1, 200, 270, 0.02, "ColdDesert", 0)]
    [InlineData(1, 200, 305, 2.0, "Green", 0)]
    [InlineData(1, 200, 265, 0.07, "Green", 0)]
    [InlineData(1, 3_000, 280, 0.9, "Frozen", 0)]
    [InlineData(1, 200, 220, 0.05, "Frozen", 0)]
    [InlineData(0, 200, 220, 0.05, "Airless", 0)]
    public void A_worlds_kind_follows_from_its_air_and_its_lands_warmth_and_rain(double pressure, float height, float kelvin, float rain, string kind, int stones)
    {
        var grid = BodyGrid.Whole(BodyGrid.MinSize);

        // Land round a pole, and its climate some way out to sea, as a climate is smooth between cells.
        BodyLayer<float> Layer(string name, float land, float sea, double from = 0) => new(name, [.. Enumerable.Range(0, grid.Count).Select(cell => grid.Direction(cell).Z > from ? land : sea)]);
        var map = new BodyMap(grid, Layer("height", height, -3_000, from: 0.5), Layer("temperature", kelvin, 290), Layer("rain", rain, 1), Layer("season-cosine", 0, 0), Layer("season-sine", 0, 0), Layer("runoff", 0, 0));

        var found = WorldKinds.Of(map, BodyRecipe.Temperate, pressure);
        Assert.Equal((kind, stones), (found.ToString(), WorldStones.On(found, Seed.From(1)).Length));
    }

    // A place found before is kept while the sun stands well there, now and five minutes of play later, and looked for again after. One is
    // found too while time rushes on, faster than any search ends.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_player_lands_in_light_that_lasts_at_whatever_hour()
    {
        using var host = TestHost.Start(builder => builder.UseBodies());
        var frames = new ReferenceFrames();
        var system = frames.Add(FrameKind.StarSystem, frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default)), FramePlacement.InSector(default, default));
        var worlds = new OtherWorlds(host.Game, World, frames, system, frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(World.Sky.Orbit.PositionAt(World.Start))));
        var world = worlds.Ask(new BodyChoice("a planet", BodyRecipe.Temperate with { Seed = 3 }));
        const long Later = 6_000;
        var places = new List<double3>();
        for (var hour = 0; hour < 25; hour++)
        {
            Lookout? landing = null;
            MoveTo(hour * 3_600L);
            Eventually.Until(
                () =>
                {
                    // Nothing is drawn here, so nobody could go there yet; the place is found all the same.
                    worlds.Want(null, null);
                    host.Advance(TimeSpan.FromMilliseconds(50));
                    worlds.TryLand(world, out landing);
                    return landing is not null;
                },
                "a place to land");
            var place = landing!.Value.Place;
            places.Add(place);
            var now = Math.Asin(double3.Dot(place, worlds.SunFrom(world.Body))) * 180 / Math.PI;
            MoveTo((hour * 3_600L) + Later);
            var later = Math.Asin(double3.Dot(place, worlds.SunFrom(world.Body))) * 180 / Math.PI;
            Assert.True(now is > 9.9 and < 65.1 && later is > 9.8 and < 65.2, $"Hour {hour}: the sun stands {now:F1} degrees high, and later {later:F1}.");
        }

        Assert.InRange(places.Distinct().Count(), 3, 24);

        // The sun moves by three degrees with each step of the search.
        var rushed = worlds.Ask(new BodyChoice("another planet", BodyRecipe.Temperate with { Seed = 4 }));
        var rush = 0L;
        Eventually.Until(
            () =>
            {
                worlds.Want(null, null);
                host.Advance(TimeSpan.FromMilliseconds(50));
                MoveTo(rush += 720);
                worlds.TryLand(rushed, out var landing);
                return landing is not null;
            },
            "a place to land while time rushes on");

        void MoveTo(long seconds)
        {
            var time = new UniverseTime(World.Start.Microseconds + (seconds * UniverseTime.MicrosecondsPerSecond));
            worlds.MoveTo(time);
            frames.Update(time);
        }
    }

    // How long a world took to load, a few seconds more or less, doesn't choose where the player lands.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_player_lands_at_the_same_place_all_through_a_quarter_of_an_hour()
    {
        using var host = TestHost.Start(builder => builder.UseBodies());
        var frames = new ReferenceFrames();
        var system = frames.Add(FrameKind.StarSystem, frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default)), FramePlacement.InSector(default, default));
        var worlds = new OtherWorlds(host.Game, World, frames, system, frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(World.Sky.Orbit.PositionAt(World.Start))));
        var places = new List<double3>();
        foreach (var seconds in (int[])[0, 890])
        {
            var time = new UniverseTime(World.Start.Microseconds + (seconds * UniverseTime.MicrosecondsPerSecond));
            worlds.MoveTo(time);
            frames.Update(time);
            var world = worlds.Ask(new BodyChoice("a planet", BodyRecipe.Temperate with { Seed = 3 }));
            Lookout? landing = null;
            Eventually.Until(
                () =>
                {
                    worlds.Want(null, null);
                    host.Advance(TimeSpan.FromMilliseconds(50));
                    worlds.TryLand(world, out landing);
                    return landing is not null;
                },
                "a place to land");
            places.Add(landing!.Value.Place);
            worlds.Clear();
            frames.Update(time);
        }

        Assert.All(places, place => Assert.Equal(places[0], place));
    }

    // A planet may have classes of its own. One whose name WorldGrounds doesn't know would be bare grey ground, without a word; regolith is that.
    [Fact]
    public void Every_class_of_the_menus_planets_has_a_ground_of_its_own()
    {
        var grounds = WorldGrounds.Of(WorldKind.Green, new TerrainMaterial { Shore = default, Flat = default, Steep = default });
        Assert.All(
            Planets.Examples.SelectMany(planet => planet.Recipe.SurfaceClasses).Where(row => row.Name != "regolith"),
            row => Assert.False(ReferenceEquals(grounds.Other, grounds[row.Name]), $"'{row.Name}' has none."));

        // And only a world that needs one has a ground made for it: any with air and land that thaws may have deserts, green ones too.
        var fire = Planets.Examples.Single(planet => planet.Name == "Fire Islands").Recipe;
        Assert.Equal(["lava", "old lava", "ash", "hot desert", "cold desert", "sand"], MadeGrounds.NeededBy(fire, WorldKind.Green));
        Assert.Equal(["hot desert", "cold desert", "sand"], MadeGrounds.NeededBy(new BodyRecipe(), WorldKind.Green));
        Assert.Empty(MadeGrounds.NeededBy(new BodyRecipe(), WorldKind.Frozen));
    }

    // What a planet of the menu is called is what the player sees after landing, at whatever hour, and five minutes later still: or the search
    // says that it isn't.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("One Continent")]
    [InlineData("Giant Mountains")]
    [InlineData("High Desert")]
    [InlineData("Ice World")]
    [InlineData("River Country")]
    [InlineData("Fire Islands")]
    [InlineData("Thousand Islands")]
    [InlineData("Grey Moon")]

    // At one hour nearly all it tries lies in a basin with its salt under the sea's level, where this planet's wish lands nobody (docs/plans/worlds-results-lakes.md).
    [InlineData("Salt Lakes", 5)]
    public void The_player_sees_what_the_planet_is_called_for(string name, int hours = 6)
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var bakes = new BodyBakes(pool);
        using var regions = new BodyRegions(pool);
        var planet = Planets.Examples.Single(planet => planet.Name == name);
        var tag = PlanetTag.Of(planet);
        Assert.Equal(planet.Tag, tag); // Anything else would be ignored without a word.
        var wishes = tag?.Wishes ?? LookoutWishes.Default;

        // 100 minutes, in which most of them turn by 24 degrees and one as slow as the Moon by less than one.
        var later = tag?.Turn is { } turn ? Math.Tau * 100 / turn.TotalMinutes : 0.42;
        var bake = bakes.Request(planet.Recipe with { Orbit = BodyOrbit.Of(World.System, Planets.OrbitOf) });
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.Coarse is not null;
            },
            "the map");
        var ground = regions.Of(bake);
        var shown = 0;
        const int Hours = 6;
        for (var hour = 0; hour < Hours; hour++)
        {
            var search = new LookoutSearch(ground, wishes, SunAt(hour * Math.Tau / Hours), SunAt((hour * Math.Tau / Hours) - later));
            Eventually.Until(
                () =>
                {
                    var isDone = search.Step();
                    regions.Integrate();
                    return isDone;
                },
                "a place is found");
            var found = Assert.Single(search.Found);
            Assert.True(found is { IsExact: true, Sight: { IsDry: true, Light: > 0 } }, $"{found}");
            TestContext.Current.TestOutputHelper?.WriteLine($"{name} at {hour}: {found}");
            shown += found.IsAsWished ? 1 : 0;
        }

        Assert.True(shown >= hours, $"{shown} of {Hours} hours show it, and {hours} did.");

        static double3 SunAt(double angle) => new(Math.Cos(angle), Math.Sin(angle), 0);
    }
}
