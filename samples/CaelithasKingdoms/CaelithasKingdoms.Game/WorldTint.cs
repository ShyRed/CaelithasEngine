using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasKingdoms.Game;

// One colour for the ground of another world, so that bare rock and desert aren't green: a stand-in until W7b gives generated bodies
// ground layers by Surface Class. Then this file goes, and TerrainMaterial.Tint and HasSnow with it.
//
// From the world's air, and from the mean warmth and rain of its land. The colours are measured reflectances at 645, 555 and 469 nm
// (docs/research/orbit-views.md). A world as warm and wet as the home keeps the home's layers.
internal readonly record struct WorldTint(float3? Colour, bool HasSnow)
{
    // The Moon's disk, nearly full.
    private static readonly float3 Bare = new(0.124f, 0.098f, 0.082f);

    // Four parts of rock desert to one of sand, as about a fifth of Earth's deserts is sand.
    private static readonly float3 Dry = new(0.263f, 0.182f, 0.108f);

    // The snow the ground has up high already.
    private static readonly float3 Frozen = new(0.80f, 0.82f, 0.86f);

    // Kelvin: the mean below which snow lies all year, and that from which on none is left where the drawn snow begins, 2,400 m up.
    private const double Freezes = 263;
    private const double Thaws = 300;

    public static WorldTint Of(BodyMap map, double pressure, float3 meadow)
    {
        // As BodyLook.Of: a world without air.
        if (pressure < DawnScene.LeastAir)
        {
            return new WorldTint(Bare, HasSnow: false);
        }

        var (warmth, rain) = OfLand(map);
        if (warmth < Freezes)
        {
            return new WorldTint(Frozen, HasSnow: true);
        }

        // Koeppen's border of dry climates where rain falls all year: 20 mm a year for each degree of the mean, and 140 more. Land with
        // under half of it is desert, with more than it none.
        var border = Math.Max(0.02 * (warmth - 273.15), 0) + 0.14;
        var dryness = Math.Clamp(2 - (2 * rain / border), 0, 1);
        return new WorldTint(dryness > 0 ? meadow + ((Dry - meadow) * (float)dryness) : null, HasSnow: warmth < Thaws && dryness < 1);
    }

    public TerrainMaterial On(TerrainMaterial usual) => usual with { Tint = Colour, HasSnow = HasSnow };

    // The means of the land, or of the whole world where there is none: kelvin, and metres of rain a year. Each cell counts the same,
    // as their areas differ little.
    private static (double Warmth, double Rain) OfLand(BodyMap map)
    {
        var (height, warmth, rain) = (map.Layer<float>("height"), map.Layer<float>("temperature"), map.Layer<float>("rain"));
        var (land, all) = (default(double3), default(double3));
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var here = new double3(warmth[cell], rain[cell], 1);
            all += here;
            land += height[cell] >= 0 ? here : default;
        }

        var of = land.Z > 0 ? land : all;
        return (of.X / of.Z, of.Y / of.Z);
    }
}
