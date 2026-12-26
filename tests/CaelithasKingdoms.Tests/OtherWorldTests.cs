using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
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
    [InlineData("5:lukewarm", "temperate, desert, ocean, frozen or rocky")]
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
        worlds.Clear();
        Assert.Empty(host.Game.Bodies);
    }

    // Wherever the sun stands, the player lands by day, on the shore facing open water where there is one, on low land where
    // there is no sea, and on the sea where there is no land.
    [Theory]
    [InlineData(0.6, 1, 6_371_000, LandingGround.Shore)]
    [InlineData(0, 1, 6_371_000, LandingGround.Land)]
    [InlineData(1, 1, 6_371_000, LandingGround.Sea)]
    [InlineData(0.6, 3, 1_048_000, LandingGround.Shore)]
    [InlineData(0, 0, 100_000, LandingGround.Land)]
    [InlineData(1, 0, 100_000, LandingGround.Sea)]
    public void The_player_lands_by_day_on_the_best_ground_there_is(double sea, double relief, double radius, object expected)
    {
        var recipe = new BodyRecipe { Seed = 11, OceanShare = sea, Relief = relief, Radius = radius };
        using var pool = new GenerationPool();
        using var bakes = new BodyBakes(pool);
        var bake = bakes.Request(recipe);
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.Shape is not null;
            },
            "the shape");
        var ground = new CoarseSurface(bake.Recipe, bake.Shape!);
        foreach (var sun in (ReadOnlySpan<double3>)[new(1, 0, 0), new(0, 0, 1), new(-0.6, 0.64, -0.48)])
        {
            var landing = LandingSearch.Find(bake.Shape!, ground, sun);
            Assert.Equal(expected, landing.Ground);
            Assert.InRange(double3.Dot(landing.Direction, sun), 0.24, 0.88);
            Assert.True(LandingSearch.IsDay(landing.Direction, sun) && !LandingSearch.IsDay(landing.Direction, sun * -1));
            Assert.Equal(0, double3.Dot(landing.Direction, landing.Heading), 1e-9);
            var height = ground.Sample(landing.Direction).Height;
            if (landing.Ground == LandingGround.Sea)
            {
                Assert.True(height < 0);
                continue;
            }

            Assert.True(landing.Ground == LandingGround.Shore ? height is > 1 and < 3 : height > 0, $"{landing.Ground} at {height} m");
            var ahead = landing.Direction + (landing.Heading * 0.004);
            Assert.True(landing.Ground == LandingGround.Land || ground.Sample(ahead / ahead.Length()).Height < 0);
        }
    }
}
