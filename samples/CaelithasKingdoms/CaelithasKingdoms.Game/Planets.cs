using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The planets of the player's menu (docs/design/sample-worlds.md). Each feature the engine gives a body is to stand on one of
// them, so later slices add theirs here. One whose name promises something to see says so in its Tag, as LookoutWishes: that goes with it, also
// when the player changes it.
internal static class Planets
{
    // They share the orbit of this body of the home's Star System, spread along it: temperate, with days of 25 hours. So no two
    // are ever in one place, all are bright enough, and none changes another's light.
    public const int OrbitOf = 5;

    // Places along it; the first is the body's own.
    public const int Places = 8;

    // Half of Ice World's land gets next to no snow, and by its Climate would be bare. Here even the little there is stays, as none ever melts.
    private static SurfaceClasses WhiteAllOver { get; } = SurfaceClasses.Default.Before("polar desert", new SurfaceClass("frost") { Warmest = (null, 263) });

    // High mountains of pale rock, bare from 30 degrees on as real ones are, where the default is red-brown and begins at 35. Where more snow falls than
    // melts, which on level ground makes ice, it clings to rock up to 42 degrees: some 1.1 m stay on a slope of 45 (docs/research/surface-classes.md).
    // Walls of a kilometre stand on long slopes of loose stone. The default's scree ends 30 m below steep ground, and there grass or bare rock went on.
    private static SurfaceClasses GreyMountains { get; } = SurfaceClasses.Default
        .Before("scree", new SurfaceClass("grey scree") { Below = (40, 200), Slope = (16, 40), Snow = (null, 1) })
        .Before("rock", new SurfaceClass("snow on rock") { Slope = (30, 42), Snow = (1, null), Warmest = (null, 283.15) })
        .Before("rock", new SurfaceClass("grey rock") { Slope = (30, null) });

    // Where it is warm and wet, woods cover all but the flattest ground and what is too steep for them, and only that is bare rock: as on the towers of Ha Long
    // Bay, which this planet's islands look like (docs/design/sample-worlds.md). By the default table all of it would be bare from 35 degrees on, with gravel
    // below. The wetness is well under what it has, or the borders' noise would open dry clearings.
    private static SurfaceClasses GreenCliffs { get; } = SurfaceClasses.Default
        .Before("scree", new SurfaceClass("steep forest") { Slope = (5, 70), Mean = (283, null), Wetness = (0.8, null), OverSea = (4, null) })
        .Before("rock", new SurfaceClass("limestone") { Slope = (35, null) });

    // Picked by their maps, then looked at in the game.
    public static IReadOnlyList<BodyChoice> Examples { get; } =
    [
        new("Thousand Islands", BodyRecipe.Temperate with { Seed = Seed.From(11), OceanShare = 0.88, MeanTemperature = 295, SurfaceClasses = GreenCliffs, Tectonics = new Tectonics { Scatter = 1, CoastRaggedness = 2 }, Landforms = new Landforms { Archipelagos = 6, Islands = IslandShape.HighAmongLow with { SizeSpread = 0.3 } } })
        {
            About = "Warm, 22 °C, and nearly all sea. Its shallows are full of islands.",
            Tag = LookoutWishes.ManyIslands,
        },
        new("One Continent", BodyRecipe.Temperate with { Seed = Seed.From(7), OceanShare = 0.65, Tectonics = new Tectonics { Drift = 0, Scatter = 0 } })
        {
            About = "Mild, 15 °C. Nearly all land in one piece, and an ocean round it.",
            // Less for the sea than a coast by itself asks for, so that mountains behind it still count, and on green ground: its shores reach from ice to
            // ice.
            Tag = LookoutWishes.Coast with
            {
                Water = 0.6, Tries = 8, Cells = 200, Grounds = ["temperate forest", "temperate rain forest", "woodland", "steppe", "savanna"],
            },
        },
        new("Giant Mountains", BodyRecipe.Temperate with
        {
            Seed = Seed.From(8), OceanShare = 0.5, Relief = 2, Tectonics = new Tectonics { Strength = 2 }, Landforms = new Landforms { YoungRanges = 1 },
            SurfaceClasses = GreyMountains,
        })
        {
            About = "Mild, 15 °C. Mountain belts more than 20 km high.",
            // Beside a wall of rock, in green ground: much of its land lies in the mountains' rain shadow and is bare. The best of many places, as most
            // of them have some mountains in view.
            Tag = LookoutWishes.HighMountains with
            {
                High = 1.5, Tall = 4, Hidden = 0.3, ShutIn = 0.4, Least = new LookoutSight { Tallest = 15 * Math.PI / 180 },
                Grounds = ["temperate forest", "temperate rain forest", "woodland"], Tries = 8, Enough = double.PositiveInfinity,
            },
        },
        new("High Desert", BodyRecipe.Desert with { Seed = Seed.From(5), Relief = 1.8, Landforms = new Landforms { YoungRanges = 0.6 } })
        {
            About = "Hot, 40 °C, and without any water. Heights nearly twice Earth's.",
        },
        new("Ice World", BodyRecipe.Frozen with { Seed = Seed.From(7), OceanShare = 0.6, SurfaceClasses = WhiteAllOver })
        {
            About = "Frozen from pole to pole all year, −60 °C.",
        },
        new("River Country", BodyRecipe.Temperate with { Seed = Seed.From(3), OceanShare = 0.55, RainFactor = 1.5, Valleys = 1 })
        {
            About = "Mild, 15 °C, and wet. Rivers have shaped all of its hills.",
            Tag = LookoutWishes.LargeRiver,
        },
        new("Fire Islands", BodyRecipe.Temperate with
        {
            Seed = Seed.From(16), OceanShare = 0.7, MeanTemperature = 300, Valleys = 1, Landforms = new Landforms { VolcanoChains = 3, SteepVolcanoes = 3, OldRanges = 1 },
        })
        {
            About = "Hot, 27 °C. Volcanoes in rows in the sea and along its mountains.",
            Tag = LookoutWishes.Volcano,
        },
    ];

    // The same way round the star, a part of a turn further on.
    public static Orbit Along(in Orbit orbit, int place)
    {
        var elements = orbit.Elements;
        return Orbit.Pinned(
            orbit.SemiMajorAxis, orbit.PeriodMicroseconds, elements with { MeanAnomalyAtEpoch = (elements.MeanAnomalyAtEpoch + (Math.Tau * place / Places)) % Math.Tau });
    }
}

// The menu's way to the morning's other worlds.
internal sealed class PlanetTrips(DawnScene dawn) : IBodyTrips
{
    public bool CanTravel => true;

    public bool IsAway => dawn.Away is not null;

    public void Ask(BodyChoice choice) => dawn.Ask(choice);

    public BodyTrip TripTo(BodyChoice choice) => dawn.TripTo(choice);

    public void Go(BodyChoice choice) => dawn.Go(choice);

    public void Stay() => dawn.Stay();

    public void GoHome() => dawn.GoHome();
}
