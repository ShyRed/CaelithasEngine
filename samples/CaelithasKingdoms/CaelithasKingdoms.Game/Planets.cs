using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe.Rails;

namespace CaelithasKingdoms.Game;

// Where to land on a planet, for one whose name promises something: kept in its choice, also when the player changes it.
internal enum LandingHint
{
    // By the usual rules: a shore, low land, the shallowest sea.
    None,

    // On low land before the steepest mountain front.
    Mountains,

    // Some 12 km from a steep volcano that stands free.
    Volcano,
}

// The planets of the player's menu (docs/design/sample-worlds.md). Each feature the engine gives a body is to stand on one of
// them, so later slices add theirs here.
internal static class Planets
{
    // They share the orbit of this body of the home's Star System, spread along it: temperate, with days of 25 hours. So no two
    // are ever in one place, all are bright enough, and none changes another's light.
    public const int OrbitOf = 5;

    // Places along it; the first is the body's own.
    public const int Places = 8;

    // Picked by their maps, then looked at in the game.
    public static IReadOnlyList<BodyChoice> Examples { get; } =
    [
        new("Thousand Islands", BodyRecipe.Temperate with { Seed = Seed.From(11), OceanShare = 0.88, MeanTemperature = 295, Tectonics = new Tectonics { Scatter = 1, CoastRaggedness = 2 }, Landforms = new Landforms { Archipelagos = 6, Islands = IslandShape.HighAmongLow with { SizeSpread = 0.3 } } })
        {
            About = "Warm, 22 °C, and nearly all sea. Its shallows are full of islands.",
        },
        new("One Continent", BodyRecipe.Temperate with { Seed = Seed.From(7), OceanShare = 0.65, Tectonics = new Tectonics { Drift = 0, Scatter = 0 } })
        {
            About = "Mild, 15 °C. Nearly all land in one piece, and an ocean round it.",
        },
        new("Giant Mountains", BodyRecipe.Temperate with { Seed = Seed.From(8), OceanShare = 0.5, Relief = 2, Tectonics = new Tectonics { Strength = 2 } })
        {
            About = "Mild, 15 °C. Mountain belts more than 20 km high.",
            Tag = LandingHint.Mountains,
        },
        new("High Desert", BodyRecipe.Desert with { Seed = Seed.From(5), Relief = 1.8 })
        {
            About = "Hot, 40 °C, and without any water. Heights nearly twice Earth's.",
            Tag = LandingHint.Mountains,
        },
        new("Ice World", BodyRecipe.Frozen with { Seed = Seed.From(7), OceanShare = 0.6 })
        {
            About = "Frozen from pole to pole all year, −60 °C.",
        },
        new("River Country", BodyRecipe.Temperate with { Seed = Seed.From(3), OceanShare = 0.55, RainFactor = 1.5, Valleys = 1 })
        {
            About = "Mild, 15 °C, and wet. Rivers have shaped all of its hills.",
        },
        new("Fire Islands", BodyRecipe.Temperate with
        {
            Seed = Seed.From(16), OceanShare = 0.7, MeanTemperature = 293, Valleys = 1, Landforms = new Landforms { VolcanoChains = 3, SteepVolcanoes = 3, OldRanges = 1 },
        })
        {
            About = "Warm, 20 °C. Volcanoes in rows in the sea and along its mountains.",
            Tag = LandingHint.Volcano,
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
