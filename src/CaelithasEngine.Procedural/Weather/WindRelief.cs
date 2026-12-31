using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The ground of a whole body as the wind feels it, from its Body Map: slopes of the cells, what stands out of the land around, and how rough
/// each is. What a body doesn't have, such as relief, is neither kept nor read.</summary>
[Deterministic]
internal sealed class WindRelief
{
    // Cells along a face for the land around and its roughness: some 150 km on Earth.
    private const int Coarse = 64;

    // Metres between the highest and the lowest land that count as relief.
    private const double Least = 1;

    // What of the wind is left goes with this power of the roughness against the sea's. The law of a neutral boundary layer has half of it; the rest is what
    // calm nights take from land.
    private const double Drags = 0.045;
    private static readonly double SeasLog = DetMath.Log(0.0002);

    private readonly BodyField? _height;
    private readonly BodyField? _around;
    private readonly BodyField? _rough;
    private readonly BodyField? _heats;
    private readonly BodyField? _sinks;
    private readonly double _perRadius;
    private readonly WindGround _same;
    private readonly double _sameLog;

    /// <summary>Works it out.</summary>
    /// <param name="map">The body.</param>
    /// <param name="recipe">What it was made from.</param>
    /// <param name="roughness">Metres by the name of a Surface Class.</param>
    /// <param name="heating">And how well it warms the air.</param>
    public WindRelief(BodyMap map, in BodyRecipe recipe, IReadOnlyDictionary<string, double> roughness, IReadOnlyDictionary<string, double> heating)
    {
        _perRadius = 1 / recipe.Radius;
        var grid = map.Grid;
        var height = map.Layer<float>(HeightStage.Layer).Memory.Span;
        var classes = map.Find<byte>(SurfaceClassStage.Layer);
        var (open, sea) = (Of("open", new WindGround().Roughness), Of("sea", 0.0002));
        var (openHeat, seaHeat) = (HeatOf("open", new WindGround().Heats), HeatOf("sea", 0));
        var (byRow, heatByRow) = (new double[recipe.SurfaceClasses.Count], new double[recipe.SurfaceClasses.Count]);
        for (var row = 0; row < byRow.Length; row++)
        {
            (byRow[row], heatByRow[row]) = (Of(recipe.SurfaceClasses[row].Name, open), HeatOf(recipe.SurfaceClasses[row].Name, openHeat));
        }

        var coarse = BodyGrid.Whole(Math.Min(Coarse, grid.Size));
        var step = grid.Size / coarse.Size;
        var (land, rough, heats, sinks) = (new float[coarse.Count], new float[coarse.Count], new float[coarse.Count], new float[coarse.Count]);
        var (coolest, hottest) = (double.MaxValue, double.MinValue);
        var (lowest, highest, smoothest, roughest) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
        for (var cell = 0; cell < coarse.Count; cell++)
        {
            var (face, x, y) = coarse.Place(cell);
            var (metres, log, heat) = (0.0, 0.0, 0.0);
            for (var k = 0; k < step * step; k++)
            {
                var fine = BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size);
                var up = Math.Max(0, (double)height[fine]);
                var isKnown = classes is not null && classes[fine] < byRow.Length;
                var own = isKnown ? byRow[classes![fine]] : height[fine] < 0 ? sea : open;
                heat += isKnown ? heatByRow[classes![fine]] : height[fine] < 0 ? seaHeat : openHeat;
                (metres, log) = (metres + up, log + DetMath.Log(own));
                (lowest, highest) = (Math.Min(lowest, up), Math.Max(highest, up));
            }

            (land[cell], rough[cell]) = ((float)(metres / (step * step)), (float)(log / (step * step)));
            heats[cell] = (float)(heat / (step * step));
            (coolest, hottest) = (Math.Min(coolest, heats[cell]), Math.Max(hottest, heats[cell]));
            (smoothest, roughest) = (Math.Min(smoothest, rough[cell]), Math.Max(roughest, rough[cell]));
        }

        _sameLog = rough[0];
        _same = new WindGround { Roughness = DetMath.Exp(rough[0]), Heats = heats[0] };
        var means = new BodyMap(coarse, [new BodyLayer<float>("around", land), new BodyLayer<float>("rough", rough), new BodyLayer<float>("heats", heats), new BodyLayer<float>("sinks", sinks)]);
        if (highest - lowest >= Least)
        {
            _height = Field(map, HeightStage.Layer);
            _around = Field(means, "around");
            for (var cell = 0; cell < coarse.Count; cell++)
            {
                var (face, x, y) = coarse.Place(cell);
                var climbs = 0.0;
                for (var k = 0; k < step * step; k++)
                {
                    var slope = SlopeAt(grid.Direction(BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size)), out _);
                    climbs += SunWinds.ClimbsOn(Math.Sqrt(double3.Dot(slope, slope)));
                }

                sinks[cell] = (float)(climbs / (step * step));
            }

            _sinks = Field(means, "sinks");
        }

        _rough = roughest - smoothest > 1e-3 ? Field(means, "rough") : null;

        _heats = hottest - coolest > 1e-3 ? Field(means, "heats") : null;

        double HeatOf(string name, double otherwise) => heating.TryGetValue(name, out var share) ? Math.Clamp(share, 0, 1.5) : otherwise;

        double Of(string name, double otherwise) => roughness.TryGetValue(name, out var metres) ? Math.Clamp(metres, 1e-5, 5) : otherwise;

        static BodyField Field(BodyMap map, string layer) => new(map, layer, unfinished: false, isForSamples: true);
    }

    /// <summary>What the land around a place leaves of the weather's wind near the ground: all of it over a sea or anything as smooth.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="drag"><see cref="WeatherRecipe.GroundDrag"/>.</param>
    [HotPath]
    public double LeavesAt(double3 direction, double drag) => DetMath.Exp(-Drags * drag * Math.Max(0, (_rough?.Sample(direction, out _) ?? _sameLog) - SeasLog));

    /// <summary>The ground at a place.</summary>
    [HotPath]
    public WindGround At(double3 direction)
    {
        var ground = _same;
        if (_rough is { } rough)
        {
            ground = ground with { Roughness = DetMath.Exp(rough.Sample(direction, out _)) };
        }

        if (_heats is { } heats)
        {
            ground = ground with { Heats = heats.Sample(direction, out _) };
        }

        if (_height is not null)
        {
            var slope = SlopeAt(direction, out var up);
            ground = ground with { Slope = slope, Sinks = _sinks!.Sample(direction, out _), Above = Math.Max(0, up) - Math.Max(0, _around!.Sample(direction, out _)) };
        }

        return ground;
    }

    // A sea is level, whatever its floor does. The slope fades in over the first metres, or a coast would be a step.
    private double3 SlopeAt(double3 direction, out double up)
    {
        up = _height!.Sample(direction, out var gradient);
        return gradient * (_perRadius * WeatherCurves.Rise(up / 50));
    }
}
