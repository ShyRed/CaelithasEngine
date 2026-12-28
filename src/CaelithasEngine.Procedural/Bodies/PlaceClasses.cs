using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which row of a body's <see cref="SurfaceClasses"/> covers a place on its ground (<see cref="ISurface.SampleClass"/>).</summary>
/// <remarks>
/// <para>
/// It asks the same table as <see cref="SurfaceClassStage"/>, with the place's own height and what only ground knows besides: how steep it
/// is, and how far above a river. Climate and age of the ground come from the coarse map, read smoothly, so classes change along lines and
/// not along its cells.
/// </para>
/// <para>
/// A lake covers what lies below its level within its own coarse cells, as for the rivers (<see cref="HeldWaters"/>).
/// </para>
/// <para>Immutable, allocates nothing on a read, and any thread may ask.</para>
/// </remarks>
[Deterministic]
internal sealed class PlaceClasses
{
    private readonly SurfaceClasses _table;
    private readonly BodyGrid _grid;
    private readonly BodyField _mean;
    private readonly BodyField _cosine;
    private readonly BodyField _sine;
    private readonly BodyField _rain;
    private readonly BodyField? _young;
    private readonly BodyLayer<int> _lake;

    // How high each lake stands, by its number, which is its first cell.
    private readonly Dictionary<int, float> _levels = [];
    private readonly double _lapse;
    private readonly double _pressure;

    private PlaceClasses(in BodyRecipe recipe, BodyMap map)
    {
        var nature = BodyNature.Of(recipe);
        (_table, _grid, _lapse, _pressure) = (recipe.SurfaceClasses, map.Grid, nature.Lapse, nature.Pressure);
        (_mean, _cosine, _sine, _rain) = (Read(map, ClimateStage.Temperature), Read(map, ClimateStage.Cosine), Read(map, ClimateStage.Sine), Read(map, RainStage.Rain));
        if (map.Find<byte>(Volcanoes.Young) is { } young)
        {
            var share = new float[map.Grid.Count];
            for (var cell = 0; cell < share.Length; cell++)
            {
                share[cell] = young[cell] / 255f;
            }

            _young = Read(new BodyMap(map.Grid, [new BodyLayer<float>(Volcanoes.Young, share)]), Volcanoes.Young);
        }

        _lake = map.Layer<int>(DrainageStage.Lake);
        foreach (var lake in Lake.Of(map))
        {
            _levels.Add(lake.Id, lake.Level);
        }
    }

    /// <summary>What it keeps in memory beside the map's own layers.</summary>
    public long Bytes => (_young is null ? 0 : _grid.Count * (long)sizeof(float)) + (_levels.Count * 6L * sizeof(int));

    /// <summary>The classes of a body's places; null where it has none: with an empty table, or on a map without a Climate.</summary>
    /// <param name="recipe">The body.</param>
    /// <param name="map">Its map.</param>
    /// <param name="failure">Why the map's layers can't be read, as a game's own stage may leave them; null where they can. Ground
    /// without classes is better than no ground, so the caller goes on, and says so where it can.</param>
    public static PlaceClasses? Of(in BodyRecipe recipe, BodyMap map, out Exception? failure)
    {
        failure = null;
        try
        {
            return recipe.SurfaceClasses.Count > 0 && map.Find<float>(ClimateStage.Temperature) is not null && map.Find<float>(RainStage.Rain) is not null && map.Find<int>(DrainageStage.Lake) is not null
                ? new PlaceClasses(recipe, map)
                : null;
        }
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            failure = unreadable;
            return null;
        }
    }

    /// <summary>The class at a direction of some ground of this body; null where no row fits.</summary>
    /// <param name="ground">The ground.</param>
    /// <param name="sea">The body's sea.</param>
    /// <param name="direction">A unit direction.</param>
    [HotPath]
    public SurfaceClass? At(ISurface ground, in LiquidSample sea, double3 direction)
    {
        var (sample, level) = (ground.Sample(direction), ground.SampleLiquid(direction).Level);
        var height = sample.Height;
        var up = double3.Dot(sample.Normal, direction);
        var slope = up > 0 ? DetMath.Asin(Math.Sqrt(Math.Max(0, 1 - (up * up)))) * (180 / Math.PI) : 90;
        var (cosine, sine, rain) = (_cosine.Sample(direction), _sine.Sample(direction), _rain.Sample(direction));
        var row = _table.At(new SurfacePlace(
            Math.Max(BodyClimate.Least, _mean.Sample(direction) - (_lapse * Math.Max(0, height))),
            Math.Sqrt((cosine * cosine) + (sine * sine)),
            rain,
            height,
            _pressure,
            _young?.Sample(direction) ?? 0,
            IsInLake(direction, height, rain) ? SurfaceLiquid.Lake : sea.DepthAt(height) > 0 ? SurfaceLiquid.Sea : SurfaceLiquid.None,
            slope,
            level > sea.Level ? height - level : double.NaN));
        return row < 0 ? null : _table[row];
    }

    private bool IsInLake(double3 direction, double height, double rain) =>
        _lake[_grid.CellAt(direction)] is >= 0 and var lake && height < _levels[lake] && rain > 0;

    private static BodyField Read(BodyMap map, string layer) => new(map, layer, unfinished: false, isForSamples: true);
}
