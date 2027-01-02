using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The planets of the player's menu (docs/design/sample-worlds.md). Each feature the engine gives a body is to stand on one of
// them, so later slices add theirs here. One whose name promises something to see says so in its PlanetTag: that goes with it, also
// when the player changes it.
internal static class Planets
{
    // They share the orbit of this body of the home's Star System, spread along it: temperate, with days of 25 hours. So no two
    // are ever in one place, all are bright enough, and none changes another's light.
    public const int OrbitOf = 5;

    // Places along it; the first is the body's own.
    public const int Places = 8;

    // The class of ice on the sea.
    public const string SeaIce = "sea ice";

    // The sea's ice apart from that of lakes, which is bluer. It stands out of the water by 0.33 m at most.
    // Snow lies on both in patches, which the wind drew out: on a fifth of it, more than on the one lake that was measured and less than on a glacier (docs/research/walking-on-ice.md). It holds whoever walks or glides onto it.
    private static SurfaceClasses TwoIces { get; } = SurfaceClasses.Default
        .Before("water ice", new SurfaceClass("drift") { Liquid = SurfaceLiquid.Ice, Patches = new SurfacePatches(0.2, 6) { Drawn = 3 } })
        .Before("water ice", new SurfaceClass(SeaIce) { Liquid = SurfaceLiquid.Ice, OverSea = (null, 3) });

    // Half of Ice World's land gets next to no snow, and by its Climate would be bare. Here even the little there is stays, as none ever melts.
    private static SurfaceClasses WhiteAllOver { get; } = TwoIces.Before("polar desert", new SurfaceClass("frost") { Warmest = (null, 263) });

    // Gravel as the default table had it before its rock went by the Climate, where a planet's look is to stay as it is.
    private static SurfaceClass PlainScree { get; } = new("plain scree") { Below = (40, 30), Slope = (12, 40), Snow = (null, 1) };

    private static SurfaceClasses TanMountains { get; } = SurfaceClasses.Default.Before("scree", PlainScree).Before("rock", new SurfaceClass("tan rock") { Slope = (35, null) });

    // High mountains of pale rock, bare from 30 degrees on as real ones are, where the default begins at 35. Where more snow falls than
    // melts, which on level ground makes ice, it clings to rock up to 42 degrees: some 1.1 m stay on a slope of 45 (docs/research/surface-classes.md).
    // Walls of a kilometre stand on long slopes of loose stone. The default's scree ends 30 m below steep ground, and there grass or bare rock went on.
    private static SurfaceClasses GreyMountains { get; } = SurfaceClasses.Default
        .Before("scree", new SurfaceClass("mountain scree") { Below = (40, 200), Slope = (16, 40), Snow = (null, 1) })
        .Before("scree", PlainScree)
        .Before("rock", new SurfaceClass("snow on rock") { Slope = (30, 42), Snow = (1, null), Warmest = (null, 283.15) })
        .Before("rock", new SurfaceClass("mountain rock") { Slope = (30, null) });

    // Where it is warm and wet, woods cover all but the flattest ground and what is too steep for them, and only that is bare rock: as on the towers of Ha Long
    // Bay, which this planet's islands look like (docs/design/sample-worlds.md). By the default table all of it would be bare from 35 degrees on, with gravel
    // below. The wetness is well under what it has, or the borders' noise would open dry clearings.
    private static SurfaceClasses GreenCliffs { get; } = SurfaceClasses.Default
        .Before("scree", new SurfaceClass("steep forest") { Slope = (5, 70), Mean = (283, null), Wetness = (0.8, null), OverSea = (4, null) })
        .Before("scree", PlainScree)
        .Before("rock", new SurfaceClass("limestone") { Slope = (35, null) });

    // The Moon's own two kinds of ground (WorldGrounds). The names of the default table stay as they look on every other world.
    // Rock only where nothing loose holds: most walls of its craters are loose ground at some 35 degrees.
    private static SurfaceClasses MoonGround { get; } = [new SurfaceClass("grey rock") { Slope = (45, null) }, new SurfaceClass("grey regolith")];

    // On the salt itself, with water and hills in view where there are any: the best of many places, as the map can't tell where the salt ends.
    private static LookoutWishes OnSalt { get; } = new() { Grounds = ["salt flat"], Water = 3, Cells = 200, Tries = 8, Enough = double.PositiveInfinity };

    // Picked by their maps, then looked at in the game.
    public static IReadOnlyList<BodyChoice> Examples { get; } =
    [
        new("Thousand Islands", BodyRecipe.Temperate with { Seed = Seed.From(11), OceanShare = 0.88, MeanTemperature = 295, SurfaceClasses = GreenCliffs, Tectonics = new Tectonics { Scatter = 1, CoastRaggedness = 2 }, Landforms = new Landforms { Archipelagos = 6, Islands = IslandShape.HighAmongLow with { SizeSpread = 0.3 } } })
        {
            About = "Warm, 22 °C, and nearly all sea. Its shallows are full of islands.",
            Tag = new PlanetTag(LookoutWishes.ManyIslands),
        },
        new("One Continent", BodyRecipe.Temperate with { Seed = Seed.From(7), OceanShare = 0.65, Ice = LastingIce.Natural, SurfaceClasses = TwoIces, Tectonics = new Tectonics { Drift = 0, Scatter = 0 } })
        {
            About = "Mild, 15 °C. Nearly all land in one piece, and an ocean round it.",
            // Less for the sea than a coast by itself asks for, so that mountains behind it still count, and on green ground: its shores reach from ice to
            // ice.
            Tag = new PlanetTag(LookoutWishes.Coast with
            {
                Water = 0.6, Tries = 8, Cells = 200, Grounds = ["temperate forest", "temperate rain forest", "woodland", "steppe", "savanna"],
            }),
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
            Tag = new PlanetTag(LookoutWishes.HighMountains with
            {
                High = 1.5, Tall = 4, Hidden = 0.3, ShutIn = 0.4, Least = new LookoutSight { Tallest = 15 * Math.PI / 180 },
                Grounds = ["temperate forest", "temperate rain forest", "woodland"], Tries = 8, Enough = double.PositiveInfinity,
            }),
        },
        new("High Desert", BodyRecipe.Desert with { Seed = Seed.From(5), Relief = 1.8, SurfaceClasses = TanMountains, Landforms = new Landforms { YoungRanges = 0.6 } })
        {
            About = "Hot, 40 °C, and without any water. Heights nearly twice Earth's.",
        },
        new("Salt Lakes", BodyRecipe.Desert with
        {
            Seed = Seed.From(6), OceanShare = 0.35, MeanTemperature = 298, TemperatureContrast = 1, SeasonSwing = 1, Relief = 1.4, Landforms = new Landforms { YoungRanges = 0.6 },
            Lakes = Lakes.Natural,
        })
        {
            About = "Warm, 25 °C, and dry. Lakes without a way out, in wide flats of salt.",
            // Not in a basin under the sea's level: from there the sea hangs over its bank (docs/design/lakes.md, "Limits").
            Tag = new PlanetTag(OnSalt with { LeastPoints = 1e-6, Points = sight => sight.Height > 0 ? OnSalt.PointsOf(sight) : 0 }),
        },
        new("Ice World", BodyRecipe.Frozen with { Seed = Seed.From(7), OceanShare = 0.6, Lakes = Lakes.Natural, SurfaceClasses = WhiteAllOver })
        {
            About = "Frozen from pole to pole all year, −60 °C. One walks on its sea and lakes.",
        },
        new("River Country", BodyRecipe.Temperate with { Seed = Seed.From(3), OceanShare = 0.55, RainFactor = 1.5, Valleys = 1 })
        {
            About = "Mild, 15 °C, and wet. Rivers have shaped all of its hills.",
            Tag = new PlanetTag(LookoutWishes.LargeRiver),
        },
        new("Fire Islands", BodyRecipe.Temperate with
        {
            Seed = Seed.From(16), OceanShare = 0.7, MeanTemperature = 300, Valleys = 1, Landforms = new Landforms { VolcanoChains = 3, SteepVolcanoes = 3, OldRanges = 1 },
        })
        {
            About = "Hot, 27 °C. Volcanoes in rows in the sea and along its mountains.",
            Tag = new PlanetTag(LookoutWishes.Volcano),
        },

        // As large and heavy as the Moon, and as old as its highlands. One crater is pinned, as wide and as young as Copernicus: few young ones are so large.
        new("Grey Moon", new BodyRecipe
        {
            Seed = Seed.From(7), Radius = 1_737_400, Mass = 7.342e22, Relief = 0.3, OceanShare = 0, Pressure = 0, Tectonics = new Tectonics { Style = TectonicStyle.None }, SurfaceClasses = MoonGround,
            Landforms = new Landforms { ResurfacingAge = 4_050, Pins = [new LandformPin("Great Crater", LandformKind.Crater, 10, 20) { Width = 93_000, Age = 800 }] },
        })
        {
            About = "Small, without air or water. Craters of four billion years.",

            // Once round in as long as the Moon takes: the sun hardly moves while somebody is there, so all of a visit has low light.
            Tag = new PlanetTag(LookoutWishes.CraterRim with { HighestLight = 22 * Math.PI / 180 }) { Turn = TimeSpan.FromDays(27.32), Patches = 0.07f },
        },
    ];

    // As a flag names one: "Grey Moon" is grey-moon.
    public static BodyChoice? Named(string name) => Examples.FirstOrDefault(planet => NameOf(planet) == name);

    public static string NameOf(BodyChoice planet) => planet.Name.ToLowerInvariant().Replace(' ', '-');

    // The same way round the star, a part of a turn further on.
    public static Orbit Along(in Orbit orbit, int place)
    {
        var elements = orbit.Elements;
        return Orbit.Pinned(
            orbit.SemiMajorAxis, orbit.PeriodMicroseconds, elements with { MeanAnomalyAtEpoch = (elements.MeanAnomalyAtEpoch + (Math.Tau * place / Places)) % Math.Tau });
    }
}

// What goes with a planet of the menu besides its Recipe, also when the player changes it.
// Wishes: what its name promises to somebody who lands there.
internal sealed record PlanetTag(LookoutWishes Wishes)
{
    // Once round itself against the stars. Null for what all planets of the menu have, 25.1 hours.
    public TimeSpan? Turn { get; init; }

    // How much brighter its ground is from patch to patch, seen from afar. Null for what other worlds have, 0.22: on the walls of craters, which face
    // who looks at them, those lay as a net. At Low they stay, as they hide there that the textures repeat.
    public float? Patches { get; init; }

    public static PlanetTag? Of(BodyChoice? planet) => planet?.Tag as PlanetTag;

    // The same place for this planet: its own turn, which its Climate knows too.
    public BodyPlace At(BodyPlace place) => Turn is not { } turn ? place : place with
    {
        Spin = place.Spin with { PeriodMicroseconds = (long)turn.TotalMicroseconds },
        Seasons = place.Seasons is { } seasons ? seasons with { Day = turn.TotalSeconds } : null,
    };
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
