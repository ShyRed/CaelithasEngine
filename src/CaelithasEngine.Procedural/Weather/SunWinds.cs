using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The winds that blow because land warms by day and cools by night: off the sea and back, up the slopes and down.</summary>
/// <remarks>
/// <para>
/// Both go with one wave of the day (<see cref="WeatherSun.Breathes"/>) that adds up to 0, so the mean wind of a day stays what it was. By day it is the
/// stronger and shorter half, 3 hours after noon at its height.
/// </para>
/// <para>
/// <b>The coast</b> is where the share of land changes, read from a map of it whose cells are 25 km wide or more. A straight coast has the full breeze, some
/// 60 km to either side on Earth. An island gets the less the smaller it is, as the two sides of it even out; one that the map doesn't have gets none.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class SunWinds
{
    // Metres a second at a straight coast, on land and sea alike, for a wave of 1; and what a very steep slope has, with the slope for half of that.
    private const double Breeze = 5.5;
    private const double Slopes = 3;
    private const double Steep = 0.1;

    // Metres: how high a breeze reaches, where the air comes back over it and how wide that is, and over what a slope wind fades.
    private const double Reaches = 800;
    private const double Returns = 1_400;
    private const double ReturnsHalf = 800;
    private const double Back = 0.35;
    private const double SlopeFades = 100;

    private const double LeastCell = 25_000;

    private readonly BodyField _land;
    private readonly double _cell;

    private SunWinds(BodyField land, double cell) => (_land, _cell) = (land, cell);

    /// <summary>The height from which on there is neither.</summary>
    public const double Highest = Returns + ReturnsHalf;

    /// <summary>The coasts of a body; null for one that has none.</summary>
    /// <param name="map">The body.</param>
    /// <param name="radius">Its radius in metres.</param>
    public static SunWinds? Of(BodyMap map, double radius)
    {
        var grid = map.Grid;
        var height = map.Layer<float>(HeightStage.Layer).Memory.Span;
        var size = grid.Size;
        while (size > 8 && size % 2 == 0 && Math.PI / 2 * radius / size < LeastCell)
        {
            size /= 2;
        }

        var coarse = BodyGrid.Whole(size);
        var step = grid.Size / size;
        var land = new float[coarse.Count];
        var (least, most) = (1.0, 0.0);
        for (var cell = 0; cell < coarse.Count; cell++)
        {
            var (face, x, y) = coarse.Place(cell);
            var dry = 0;
            for (var k = 0; k < step * step; k++)
            {
                dry += height[BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size)] > 0 ? 1 : 0;
            }

            land[cell] = dry / (float)(step * step);
            (least, most) = (Math.Min(least, land[cell]), Math.Max(most, land[cell]));
        }

        return most > least
            ? new SunWinds(new BodyField(new BodyMap(coarse, [new BodyLayer<float>("land", land)]), "land", unfinished: false, isForSamples: true), Math.PI / 2 / size)
            : null;
    }

    /// <summary>The breeze off the sea for a wave of 1, m/s at 10 m over open land; 0 away from coasts.</summary>
    [HotPath]
    public double3 BreezeAt(double3 direction, double altitude)
    {
        _land.Sample(direction, out var inland);
        return inland * (_cell * Breeze * (1 - Rise(altitude / Reaches) - (Back * Hump((altitude - Returns) / ReturnsHalf))));
    }

    /// <summary>The wind up a slope for a wave of 1, with what it climbs, less what sinks for it over the land around.</summary>
    [HotPath]
    public static double3 UpSlope(double3 direction, double altitude, in WindGround ground)
    {
        var steep = Math.Sqrt(double3.Dot(ground.Slope, ground.Slope));
        var near = Slopes * DetMath.Exp(-altitude / SlopeFades) * altitude / (altitude + 1);
        return ((ground.Slope + (direction * (steep * steep))) * (near / (steep + Steep))) - (direction * (near * ground.Sinks));
    }

    /// <summary>What <see cref="UpSlope"/> climbs on a slope, in the same unit as <see cref="WindGround.Sinks"/>.</summary>
    public static double ClimbsOn(double steep) => steep * steep / (steep + Steep);
}
