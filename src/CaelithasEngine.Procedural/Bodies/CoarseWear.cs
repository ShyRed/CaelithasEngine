using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a body's coarse map says of the erosion of its Bake Regions: the waters all of them hold, and how far ground may
/// still rise, its rock, its rain and its frost, read smoothly between coarse cells.</summary>
/// <remarks>Made once for a body in some tenths of a second and then only read, so every solve sees the same.</remarks>
[Deterministic]
internal sealed class CoarseWear
{
    // °C in the warmest time of year, at the sea's level.
    private readonly BodyField _warmest;
    private readonly double _lapse;

    private CoarseWear(in BodyRecipe recipe, BodyMap map, MapShape shape)
    {
        var body = new BodyInput(recipe);
        Limits = HeightLimits.Of(body);
        _lapse = body.Nature.Lapse;
        var grid = map.Grid;
        Waters = new HeldWaters(map, new FineGround(shape, BodyGrid.Whole(grid.Size * BakeRegions.Fineness)), Limits, recipe.Seed.Derive("river-ways"));
        var (height, goal) = (map.Layer<float>(HeightStage.Layer), map.Layer<float>(ErosionStage.Goal));
        var (hardness, runoff) = (map.Layer<byte>(ErosionStage.Hardness), map.Layer<float>(RainStage.Runoff));
        var (mean, cosine, sine) = (map.Layer<float>(ClimateStage.Temperature), map.Layer<float>(ClimateStage.Cosine), map.Layer<float>(ClimateStage.Sine));
        var layers = new float[5][];
        for (var k = 0; k < layers.Length; k++)
        {
            layers[k] = new float[grid.Count];
        }

        for (var cell = 0; cell < grid.Count; cell++)
        {
            double c = cosine[cell], s = sine[cell];
            layers[0][cell] = height[cell] < 0 ? 0 : Math.Max(0, goal[cell] - height[cell]);
            layers[1][cell] = hardness[cell];
            layers[2][cell] = runoff[cell];
            layers[3][cell] = (float)(mean[cell] + Math.Sqrt((c * c) + (s * s)) - BodyClimate.Freezing);
            layers[4][cell] = (float)Waters.BedOf(height, cell);
        }

        (Rise, Rock, Runoff, _warmest, Bed) = (Field(0), Field(1), Field(2), Field(3), Field(4));

        BodyField Field(int k) => new(new BodyMap(grid, new BodyLayer<float>("wear", layers[k])), "wear");
    }

    /// <summary>The rivers, lakes and seas.</summary>
    public HeldWaters Waters { get; }

    /// <summary>How far ground may be moved.</summary>
    public HeightLimits Limits { get; }

    /// <summary>Metres by which ground would stand higher without rivers, before <see cref="HeightLimits"/>.</summary>
    public BodyField Rise { get; }

    /// <summary>How high a large river would lie, in metres above the sea.</summary>
    public BodyField Bed { get; }

    /// <summary>Layer <c>hardness</c>.</summary>
    public BodyField Rock { get; }

    /// <summary>Metres of water a year.</summary>
    public BodyField Runoff { get; }

    /// <summary>How many times faster than thawed ground this one wears.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="ground">Metres above the sea there, by which it is colder.</param>
    public double ThawOf(double3 direction, double ground) => ErosionStage.ThawOf(_warmest.Sample(direction, out _) - (_lapse * Math.Max(0, ground)));

    /// <summary>Lays more of the rivers out, as <see cref="HeldWaters.Lay"/> does. No solve may read this before all are.</summary>
    public bool Lay(int most) => Waters.Lay(most);

    /// <summary>That of a body, its rivers still to be laid out; null for a map made without erosion, rain or drainage.</summary>
    public static CoarseWear? Of(in BodyRecipe recipe, BodyMap map, MapShape shape)
    {
        string[] needed = [ErosionStage.Goal, ErosionStage.Hardness, RainStage.Runoff, DrainageStage.Downstream, DrainageStage.Lake, ClimateStage.Temperature];
        foreach (var name in needed)
        {
            if (!map.Layers.Any(layer => layer.Name == name))
            {
                return null;
            }
        }

        return new CoarseWear(recipe, map, shape);
    }
}
