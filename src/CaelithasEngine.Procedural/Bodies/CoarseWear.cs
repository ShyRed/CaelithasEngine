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
    private readonly BodyRecipe _recipe;
    private readonly MapShape _shape;
    private readonly BodyGrid _fine;
    private readonly double _share;
    private BodyWaters? _body;

    private readonly LakeParameters? _lakes;
    private HeldWaters? _waters;

    // Until all of its waters are laid out.
    private BodyMap? _map;
    private SeaReach? _sea;
    private FineGround? _ground;
    private IEnumerator<BodyWaters?>? _steps;

    private CoarseWear(in BodyRecipe recipe, BodyMap map, MapShape shape)
    {
        var body = new BodyInput(recipe);
        Limits = HeightLimits.Of(body);
        _lapse = body.Nature.Lapse;
        (_recipe, _shape) = (recipe, shape);
        var grid = map.Grid;
        _fine = BodyGrid.Whole(grid.Size * BakeRegions.Fineness);
        _share = RiverField.ShareOf(recipe, map);
        _lakes = LakeParameters.Of(body);
        (_map, _ground) = (map, new FineGround(shape, _fine));
        _sea = BodyWaters.HasSea(recipe, _share) ? new SeaReach(map, _ground, BodyWaters.LandOf(recipe, _fine, shape, _share, null), keepsLakes: _lakes is { Lakes.HaveWater: true }) : null;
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
            layers[4][cell] = (float)HeldWaters.BedOf(grid, Limits, height, cell);
        }

        (Rise, Rock, Runoff, _warmest, Bed) = (Field(0), Field(1), Field(2), Field(3), Field(4));

        BodyField Field(int k) => new(new BodyMap(grid, new BodyLayer<float>("wear", layers[k])), "wear");
    }

    /// <summary>The rivers, lakes and seas.</summary>
    /// <exception cref="InvalidOperationException">They aren't laid out yet.</exception>
    public HeldWaters Waters => _waters ?? throw new InvalidOperationException("The body's waters aren't laid out yet: call Lay until it returns true.");

    /// <summary>The same waters for all that comes after the ground: the large rivers as curves.</summary>
    /// <exception cref="InvalidOperationException">The rivers aren't laid out yet.</exception>
    public BodyWaters BodyWaters => _body ?? throw new InvalidOperationException("The body's rivers aren't laid out yet: call Lay until it returns true.");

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

    /// <summary>Goes on with the body's waters: first how far the sea reaches (<see cref="SeaReach.Look"/>), then lakes and rivers, as
    /// <see cref="HeldWaters.Lay(int)"/> does, and at the end their curves, step by step. No solve may read this before all are.</summary>
    /// <param name="most">How much at most, in what those two count.</param>
    /// <returns>Whether all is laid out.</returns>
    public bool Lay(int most)
    {
        if (_map is not { } map)
        {
            return true;
        }

        var whole = most;
        if (_sea?.Look(ref most) == false)
        {
            return false;
        }

        _waters ??= new HeldWaters(map, _ground!, Limits, _recipe.Seed.Derive("river-ways"), 1 - _share, _lakes, _sea);
        if (!_waters.Lay(ref most))
        {
            return false;
        }

        _steps ??= Steps(map, _waters, _ground!).GetEnumerator();
        while (HeldWaters.MayStep(ref most, whole))
        {
            _steps.MoveNext();
            if (_steps.Current is { } body)
            {
                (_body, _map, _sea, _ground, _steps) = (body, null, null, null, null);
                return true;
            }
        }

        return false;
    }

    // What comes after the rivers' ways. The ground remembers what the waters asked of it, which is most of what these ask.
    private IEnumerable<BodyWaters?> Steps(BodyMap map, HeldWaters waters, FineGround ground)
    {
        LakeField? lakes = null;
        if (waters.HasLakes)
        {
            var size = RiverField.SizeOf(_recipe.Radius, _fine.Size);
            var beds = LakeField.BedsOf(map, waters, ground, size);
            yield return null;

            lakes = LakeField.Of(map, waters, beds, size, _lapse);
            yield return null;
        }

        foreach (var made in BodyWaters.InSteps(_recipe, ground, _fine, _shape, waters, _share, lakes))
        {
            yield return made;
        }
    }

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
