using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>How a place's rain is shared out over the year, against an even share: 1 + a wave once a year + one twice a year.</summary>
/// <remarks>
/// <para>
/// The Bake works out the rain of eight times of year and keeps their mean. One layer more there would give every later stage, rivers too, a new key and
/// each player a new Bake of the same bits. So the weather works the eight out again when it is made, on a map of 64 cells a face: the shares change over
/// hundreds of kilometres, and the year's rain itself stays the Bake's.
/// </para>
/// <para>Both waves have a mean of 0 over the year. Where they would ask for less than no rain both are made smaller, so a blend of cells never does
/// either.</para>
/// </remarks>
/// <param name="Cosine">Of the wave once a year, by <see cref="BodyClimate.SeasonAt"/>.</param>
/// <param name="Sine">And its sine.</param>
/// <param name="CosineTwice">Of the wave twice a year.</param>
/// <param name="SineTwice">And its sine.</param>
[Deterministic]
internal readonly record struct RainYear(float Cosine, float Sine, float CosineTwice, float SineTwice)
{
    private const int Fine = 64;

    /// <summary>The shares of each cell of a coarser grid.</summary>
    /// <param name="map">The body.</param>
    /// <param name="recipe">What it was made from.</param>
    /// <param name="grid">The grid, of 64 cells a face at most.</param>
    /// <param name="times">Times how far wet and dry seasons lie apart.</param>
    /// <param name="context">The run whose memory it uses.</param>
    public static RainYear[] Over(BodyMap map, in BodyRecipe recipe, BodyGrid grid, double times, GenContext context)
    {
        var fine = map.Grid.Size > Fine ? Averaged(map, BodyGrid.Whole(Fine)) : map;
        var sky = new RainStage.Sky(RainParameters.Of(recipe, BodyNature.Of(recipe)), fine, context);
        var falls = new float[Winds.Seasons * fine.Grid.Count];
        sky.Seasons(falls);
        var years = new RainYear[grid.Count];

        // A tiny map, as tests have, has larger cells than the grid.
        var (step, shrink) = (Math.Max(1, fine.Grid.Size / grid.Size), Math.Max(1, grid.Size / fine.Grid.Size));
        for (var cell = 0; cell < years.Length; cell++)
        {
            var (face, x, y) = grid.Place(cell);
            (x, y) = (x / shrink, y / shrink);
            var (all, c, s, c2, s2) = (0.0, 0.0, 0.0, 0.0, 0.0);
            for (var season = 0; season < Winds.Seasons; season++)
            {
                var fall = 0.0;
                for (var k = 0; k < step * step; k++)
                {
                    fall += falls[(season * fine.Grid.Count) + BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), fine.Grid.Size)];
                }

                var phase = sky.Winds.PhaseOf(season);
                all += fall;
                c += fall * DetMath.Cos(phase);
                s += fall * DetMath.Sin(phase);
                c2 += fall * DetMath.Cos(2 * phase);
                s2 += fall * DetMath.Sin(2 * phase);
            }

            if (all > 0)
            {
                var (once, twice) = (2 * times / all * Math.Sqrt((c * c) + (s * s)), 2 * times / all * Math.Sqrt((c2 * c2) + (s2 * s2)));
                var each = 2 * times / all / Math.Max(1, once + twice);
                years[cell] = new((float)(c * each), (float)(s * each), (float)(c2 * each), (float)(s2 * each));
            }
        }

        return years;
    }

    // What the rain reads, height and temperatures, each cell the mean of those in it.
    private static BodyMap Averaged(BodyMap map, BodyGrid grid)
    {
        var step = map.Grid.Size / grid.Size;
        return new BodyMap(grid, [Mean(HeightStage.Layer), Mean(ClimateStage.Temperature), Mean(ClimateStage.Cosine), Mean(ClimateStage.Sine)]);

        BodyLayer<float> Mean(string layer)
        {
            var from = map.Layer<float>(layer).Memory.Span;
            var to = new float[grid.Count];
            for (var cell = 0; cell < to.Length; cell++)
            {
                var (face, x, y) = grid.Place(cell);
                var sum = 0.0;
                for (var k = 0; k < step * step; k++)
                {
                    sum += from[BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), map.Grid.Size)];
                }

                to[cell] = (float)(sum / (step * step));
            }

            return new BodyLayer<float>(layer, to);
        }
    }
}
