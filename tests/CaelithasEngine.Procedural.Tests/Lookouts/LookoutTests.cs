using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Tests.Bodies.BodyRegionsTests;

namespace CaelithasEngine.Procedural.Tests.Lookouts;

/// <summary>What a game may count on when it looks for places on a body, whatever its weights are.</summary>
public sealed class LookoutTests
{
    private static readonly double3 Sun = new(1, 0, 0);

    // The exact ground here lies lower than the map says, as an eroded shore does, so the best places of the map are under water. And whoever
    // stands there stands on ground as level as was asked for, over a few steps as over a hundred metres.
    [Theory]
    [InlineData(0f, 20)]
    [InlineData(-400f, 20)]
    [InlineData(0f, 0.7)]
    public void Place_ThatIsFound_IsDryLitAndLevelOnExactGround(float lower, double steepest)
    {
        var search = Find(Earth, LookoutWishes.Default with { SteepestGround = steepest * Math.PI / 180 }, [Sun], lower, threads: 4, out var ground);

        var found = Assert.Single(search.Found);
        Assert.True(found.IsExact && found.Sight.IsDry && found.Points > 0, $"{found}");
        Assert.InRange(double3.Dot(found.Place, Sun), Math.Sin(LookoutWishes.Default.LowestLight), Math.Sin(LookoutWishes.Default.HighestLight));
        Assert.Equal(0, double3.Dot(found.Place, found.Heading), 1e-9);
        Assert.True(Height(ground, found.Place) > 0, $"{Height(ground, found.Place)} m");
        var side = double3.Cross(found.Place, found.Heading);
        foreach (var (way, metres) in (ReadOnlySpan<(double3, double)>)[(found.Heading, 20), (side, 20), (found.Heading, 100), (side, 100)])
        {
            var half = way * (metres / 2 / Earth.Radius);
            var rise = Height(ground, found.Place + half) - Height(ground, found.Place - half);
            Assert.True(Math.Abs(rise) <= Math.Tan(steepest * 1.001 * Math.PI / 180) * metres, $"{rise} m over {metres} m");
        }
    }

    // A slow machine gets the same, however its threads take turns, and so does another system: the first place is pinned to the bit.
    [Fact]
    public void Search_OnOneThreadOrMany_FindsTheSame_OnEveryMachine()
    {
        var wishes = new LookoutWishes { Places = 3, Tries = 4 };
        var (one, many) = (Find(Earth, wishes, [Sun], -100, threads: 1, out _), Find(Earth, wishes, [Sun], -100, threads: 4, out _));

        Assert.Equal(3, one.Found.Count);
        Assert.Equal(one.Found, many.Found);
        using var hash = new GoldenHash();
        hash.Add<double3>([one.Found[0].Place, one.Found[0].Heading]).Add(one.Found[0].Points);
        Assert.Equal("d7f8ff974c663d9547c489342419c67f", hash.ToString());
    }

    // Two uses that have nothing in common: who lands wants mountains, villages want water and stand apart, by any light.
    [Fact]
    public void Wishes_DecideWhatIsSeen()
    {
        var alpine = Find(Earth, new LookoutWishes { Kinds = LookoutKinds.MountainFeet, Far = 0, Water = 0 }, [Sun], 0, threads: 4, out _).Found[0];
        var villages = Find(Earth, new LookoutWishes { Kinds = LookoutKinds.Coasts, High = 0, Far = 0, Places = 4, Tries = 12, Least = new LookoutSight { Water = 0.01 } }, [], 0, threads: 4, out _).Found;

        Assert.Equal(4, villages.Count);
        Assert.All(villages, village => Assert.True(village.IsAsWished && village.Sight.Water > 0.01 && village.Sight.Light == 1, $"{village}"));
        Assert.All(villages, village => Assert.True(alpine.Sight.Stands > village.Sight.Stands, $"{alpine} and {village}"));
        Assert.All(villages, village => Assert.Single(villages, other => (other.Place - village.Place).Length() * Earth.Radius < 30_000));
    }

    // What a planet's name promises is a wish kept with it. A place that is as wished shows it, and a body without it says so.
    [Theory]
    [InlineData("volcano", true)]
    [InlineData("volcano", false)]
    [InlineData("river", true)]
    [InlineData("river", false)]
    [InlineData("islands", true)]
    [InlineData("islands", false)]
    [InlineData("a wall beside a forest", true)]
    [InlineData("a wall beside a forest", false)]
    [InlineData("crater", true)]
    [InlineData("crater", false)]
    public void Wish_ThatABodyCantMeet_IsNotAsWished(string wish, bool hasIt)
    {
        var plain = new BodyRecipe { Seed = 5, OceanShare = 0.3, MeanTemperature = 288 };
        var volcano = new Landforms { Pins = [new LandformPin("it", LandformKind.SteepVolcano, 48, 11) { Height = 3_000, Width = 30_000 }] };
        var shallow = plain with { OceanShare = 0.8 };
        var archipelago = new Landforms { Pins = [IslandGroundTests.InOpenSea(Map(shallow)) with { Width = 1_200_000 }] };
        var (recipe, wishes) = wish switch
        {
            "islands" => (hasIt ? shallow with { Landforms = archipelago } : shallow, LookoutWishes.ManyIslands),
            "volcano" => (hasIt ? plain with { Landforms = volcano } : plain, LookoutWishes.Volcano),
            "a wall beside a forest" => (plain with { Relief = 2, Landforms = new Landforms { YoungRanges = hasIt ? 1 : 0 } }, LookoutWishes.HighMountains with
            {
                Tall = 4, Least = new LookoutSight { Tallest = 0.3 }, Grounds = ["temperate forest", "woodland"], Enough = double.PositiveInfinity,
            }),
            "crater" => (new BodyRecipe { Seed = 7, Radius = 1_737_400, Relief = 0.3, OceanShare = 0, Pressure = 0, Landforms = new Landforms { ResurfacingAge = hasIt ? 3_900 : 0 } }, LookoutWishes.CraterRim),
            _ => (Earth with { OceanShare = hasIt ? 0.6 : 0 }, LookoutWishes.LargeRiver),
        };

        var found = Assert.Single(Find(recipe, wishes with { Tries = 8 }, [], 0, threads: 4, out _).Found);
        Assert.True(found.IsAsWished == hasIt && found.Sight.IsDry, $"{found}");
        Assert.Equal(hasIt, wish switch
        {
            "volcano" => found.Sight.Volcano >= wishes.Least.Volcano,
            "river" => found.Sight.River >= wishes.Least.River,
            "a wall beside a forest" => found.Sight.Tallest >= wishes.Least.Tallest && found.Sight.Ground is "temperate forest" or "woodland",
            "crater" => found.Sight.Below >= wishes.Least.Below,
            _ => found.Sight.Islands >= wishes.Least.Islands && found.Sight.Stands >= wishes.Least.Stands,
        });
    }

    // Every body gets an answer, small ones too: one all of sea, one where no place has light at both moments, and both at once. Where the light
    // stands too low everywhere, it is still by day.
    [Theory]
    [InlineData(1.0, 0, false)]
    [InlineData(0.0, 0, true)]
    [InlineData(0.0, 180, true)]
    [InlineData(1.0, 180, false)]
    [InlineData(0.0, 160, true)]
    [InlineData(0.0, 0, true, 100_000)]
    [InlineData(0.6, 0, true, 1_048_000)]
    public void Body_WithoutLandOrLight_GetsAPlaceToo(double ocean, double turned, bool isDry, double radius = 6_371_000)
    {
        var angle = turned * Math.PI / 180;
        double3[] lights = turned > 0 ? [Sun, new(Math.Cos(angle), Math.Sin(angle), 0)] : [Sun];
        var found = Assert.Single(Find(Earth with { OceanShare = ocean, Radius = radius }, LookoutWishes.Default, lights, 0, threads: 4, out _).Found);

        Assert.Equal((isDry, turned == 0), (found.Sight.IsDry, found.Sight.IsLit));
        Assert.True(turned == 180 || lights.All(light => double3.Dot(light, found.Place) > 0), $"{found} lies in the dark.");
        Assert.Equal(1, found.Heading.Length(), 1e-9);
    }

    private static LookoutSearch Find(BodyRecipe recipe, LookoutWishes wishes, double3[] lights, float lower, int threads, out BodyGround ground)
    {
        using var launch = new Launch(threads: threads, stages: [new RegionHeightStage(), new FakeStage { Adds = (_, _) => lower }]);
        ground = launch.Regions.Of(recipe, Map(recipe), 1);
        var search = new LookoutSearch(ground, wishes, lights);
        launch.Until(search.Step, "the search ends");
        Assert.Null(search.Failure);
        return search;
    }

    private static double Height(BodyGround ground, double3 place) =>
        ground.TryGround(CubeSphere.NodeAt(place / place.Length(), 9), out var surface) ? surface.Sample(place / place.Length()).Height : double.NaN;
}
