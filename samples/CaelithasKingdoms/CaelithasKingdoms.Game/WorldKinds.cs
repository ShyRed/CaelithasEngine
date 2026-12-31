using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasKingdoms.Game;

// What kind of world another one is, by its air and the mean warmth and rain of its land.
internal enum WorldKind
{
    // As warm and wet as the home, whose ground it has.
    Green,

    // Between that and desert.
    Steppe,
    Desert,

    // As dry, but below freezing in the mean: with snow high up.
    ColdDesert,

    // Snow on all of its land.
    Frozen,

    // Bare rock without air.
    Airless,
}

// By the world's air, and the mean warmth and rain of its land. What each place looks like goes by its Surface Class (WorldGrounds); this says what
// is one for a whole world: its stones, how its ground varies from far, and its cliffs where all is frozen or without air.
internal static class WorldKinds
{
    // Kelvin: the mean of the land below which snow lies on all of it, as for BodyFamily.Frozen, and from which on none is, high up either:
    // that is some 10 K colder there, at 2,400 m.
    private const double Freezes = 263;
    private const double Melts = 273.15;
    private const double Thaws = 295;

    public static WorldKind Of(BodyMap map, in BodyRecipe recipe, double pressure)
    {
        // As BodyLook.Of: a world without air.
        if (pressure < DawnScene.LeastAir)
        {
            return WorldKind.Airless;
        }

        var (warmth, rain) = OfLand(map, new BodyClimate(map, recipe));
        if (warmth < Freezes)
        {
            return WorldKind.Frozen;
        }

        // Koeppen's border of dry climates where rain falls all year: 20 mm a year for each degree Celsius of the mean, and 140 more.
        // Land with under half of it is desert. With more it is steppe, which is still the home's ground in its wetter half.
        var border = (0.02 * (warmth - Melts)) + 0.14;
        var dryness = border > 0 ? Math.Clamp(2 - (2 * rain / border), 0, 1) : 0;
        var hasSnow = warmth < Melts || (warmth < Thaws && dryness < 1);
        return dryness >= 1 ? hasSnow ? WorldKind.ColdDesert : WorldKind.Desert : dryness >= 0.5 ? WorldKind.Steppe : WorldKind.Green;
    }

    // The means of the land, or of the whole world where there is none: kelvin, and metres of rain a year. Each cell counts the same,
    // as their areas differ little.
    private static (double Warmth, double Rain) OfLand(BodyMap map, BodyClimate climate)
    {
        var height = map.Layer<float>("height");
        var (land, all) = (default(double3), default(double3));
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var direction = map.Grid.Direction(cell);
            var here = new double3(climate.MeanAt(direction, Math.Max(0, height[cell])), climate.RainAt(direction), 1);
            all += here;
            land += height[cell] >= 0 ? here : default;
        }

        var of = land.Z > 0 ? land : all;
        return (of.X / of.Z, of.Y / of.Z);
    }
}
