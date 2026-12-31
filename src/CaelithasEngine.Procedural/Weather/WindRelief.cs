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

    private readonly BodyField? _height;
    private readonly BodyField? _around;
    private readonly BodyField? _rough;
    private readonly double _perRadius;
    private readonly WindGround _same;

    /// <summary>Works it out.</summary>
    /// <param name="map">The body.</param>
    /// <param name="recipe">What it was made from.</param>
    /// <param name="roughness">Metres by the name of a Surface Class.</param>
    public WindRelief(BodyMap map, in BodyRecipe recipe, IReadOnlyDictionary<string, double> roughness)
    {
        _perRadius = 1 / recipe.Radius;
        var grid = map.Grid;
        var height = map.Layer<float>(HeightStage.Layer).Memory.Span;
        var classes = map.Find<byte>(SurfaceClassStage.Layer);
        var (open, sea) = (Of("open", new WindGround().Roughness), Of("sea", 0.0002));
        var byRow = new double[recipe.SurfaceClasses.Count];
        for (var row = 0; row < byRow.Length; row++)
        {
            byRow[row] = Of(recipe.SurfaceClasses[row].Name, open);
        }

        var coarse = BodyGrid.Whole(Math.Min(Coarse, grid.Size));
        var step = grid.Size / coarse.Size;
        var (land, rough) = (new float[coarse.Count], new float[coarse.Count]);
        var (lowest, highest, smoothest, roughest) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
        for (var cell = 0; cell < coarse.Count; cell++)
        {
            var (face, x, y) = coarse.Place(cell);
            var (metres, log) = (0.0, 0.0);
            for (var k = 0; k < step * step; k++)
            {
                var fine = BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size);
                var up = Math.Max(0, (double)height[fine]);
                var own = classes is not null && classes[fine] is var row && row < byRow.Length ? byRow[row] : height[fine] < 0 ? sea : open;
                (metres, log) = (metres + up, log + DetMath.Log(own));
                (lowest, highest) = (Math.Min(lowest, up), Math.Max(highest, up));
            }

            (land[cell], rough[cell]) = ((float)(metres / (step * step)), (float)(log / (step * step)));
            (smoothest, roughest) = (Math.Min(smoothest, rough[cell]), Math.Max(roughest, rough[cell]));
        }

        _same = new WindGround { Roughness = DetMath.Exp(rough[0]) };
        var means = new BodyMap(coarse, [new BodyLayer<float>("around", land), new BodyLayer<float>("rough", rough)]);
        if (highest - lowest >= Least)
        {
            _height = Field(map, HeightStage.Layer);
            _around = Field(means, "around");
        }

        _rough = roughest - smoothest > 1e-3 ? Field(means, "rough") : null;

        double Of(string name, double otherwise) => roughness.TryGetValue(name, out var metres) ? Math.Clamp(metres, 1e-5, 5) : otherwise;

        static BodyField Field(BodyMap map, string layer) => new(map, layer, unfinished: false, isForSamples: true);
    }

    /// <summary>The ground at a place.</summary>
    [HotPath]
    public WindGround At(double3 direction)
    {
        var ground = _same;
        if (_rough is { } rough)
        {
            ground = ground with { Roughness = DetMath.Exp(rough.Sample(direction, out _)) };
        }

        if (_height is { } height)
        {
            // A sea is level, whatever its floor does. The slope fades in over the first metres, or a coast would be a step.
            var up = height.Sample(direction, out var gradient);
            var dry = WeatherCurves.Rise(up / 50);
            ground = ground with { Slope = gradient * (_perRadius * dry), Above = Math.Max(0, up) - Math.Max(0, _around!.Sample(direction, out _)) };
        }

        return ground;
    }
}
