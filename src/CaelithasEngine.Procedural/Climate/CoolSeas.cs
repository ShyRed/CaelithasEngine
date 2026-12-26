using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>Where the trades leave cold water at the surface: in the east of a wide sea, before a long coast.</summary>
/// <remarks>
/// <para>
/// Trades push the warm water of a sea to the west, and cold water comes up where it left. How much of that a place gets goes
/// with how near the next long coast to its east is, and it takes open sea to the west: a narrow sea has nowhere to push its
/// water. An island is no coast, as water flows round it.
/// </para>
/// <para>
/// Worked out along rows of latitude, on a table that knows nothing of the cube's faces. All lengths are angles seen from the
/// body's centre, as belts and continents are.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class CoolSeas
{
    private const int Rows = 90;
    private const int Columns = 180;

    // Points along each side of a box at which it is looked up what lies there.
    private const int Looks = 3;

    // Radians. How far from the coast its share has fallen to 1/e, and how much land in a row makes a coast.
    private const double Reach = 0.94;
    private const double Wide = 0.094;

    // How often each row takes in the ones beside it: over some 6 degrees, so that under the trades a coast 5 degrees long
    // leaves nothing and one of 11 degrees all.
    private const int Long = 20;

    // The share at which the water starts to be cool, and at which it is as cool as it gets.
    private const double Starts = 0.3;
    private const double Full = 0.6;

    // The share at which cold water starts along the equator. It takes less of a coast there, so it reaches further west.
    private const double StartsAlong = 0.2;

    // Radians of open sea to the west: with less there is no cool water, with more all of it.
    private const double Narrow = 0.26;
    private const double Open = 0.61;

    private readonly double[] _cool;

    /// <summary>The cool seas of a body.</summary>
    /// <param name="grid">Its cells.</param>
    /// <param name="sea">1 for sea, 0 for land.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public CoolSeas(BodyGrid grid, ReadOnlyMemory<float> sea, GenContext context)
    {
        var cool = new double[Rows * Columns];
        var (rows, columns) = (Turns(Rows * Looks, Math.PI, -0.5), Turns(Columns * Looks, 2 * Math.PI, 0));
        context.For(Rows, 4, (from, to) =>
        {
            Span<double> land = stackalloc double[Columns];
            for (var row = from; row < to; row++)
            {
                for (var column = 0; column < Columns; column++)
                {
                    var dry = 0;
                    for (var look = 0; look < Looks * Looks; look++)
                    {
                        var (up, along) = (rows[(row * Looks) + (look / Looks)], columns[(column * Looks) + (look % Looks)]);
                        dry += sea.Span[grid.CellAt(new double3(up.Cos * along.Cos, up.Cos * along.Sin, up.Sin))] > 0 ? 0 : 1;
                    }

                    land[column] = (double)dry / (Looks * Looks);
                }

                Along(row, land, cool.AsSpan(row * Columns, Columns));
            }
        });

        // Between rows only: along them it is smooth already.
        var next = new double[cool.Length];
        for (var pass = 0; pass < Long; pass++)
        {
            for (var at = 0; at < cool.Length; at++)
            {
                next[at] = (0.5 * cool[at]) + (0.25 * (cool[Math.Max(at % Columns, at - Columns)] + cool[Math.Min(((Rows - 1) * Columns) + (at % Columns), at + Columns)]));
            }

            (cool, next) = (next, cool);
        }

        _cool = cool;
    }

    /// <summary>How cool the sea is at a place, from 0 to 1, under trades at their strongest. What it says over land means
    /// nothing.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="alongEquator">The same for cold water that comes up along the equator: it starts sooner, so it reaches further
    /// west.</param>
    public double At(double3 place, out double alongEquator)
    {
        var row = Math.Clamp((((DetMath.Asin(place.Z) / Math.PI) + 0.5) * Rows) - 0.5, 0, Rows - 1);
        var column = (((DetMath.Atan2(place.Y, place.X) / (2 * Math.PI)) + 1) * Columns) - 0.5;
        var (low, left) = (Math.Min((int)row, Rows - 2), (int)column);
        var (up, right) = (row - low, column - left);
        var share = ((1 - up) * Between(low, left, right)) + (up * Between(low + 1, left, right));
        alongEquator = Math.Clamp((share - StartsAlong) / (Full - StartsAlong), 0, 1);
        var cool = Math.Clamp((share - Starts) / (Full - Starts), 0, 1);
        return cool * cool * (3 - (2 * cool));
    }

    // Sine and cosine at the middle of each of so many parts of an angle.
    private static (double Sin, double Cos)[] Turns(int count, double all, double from)
    {
        var turns = new (double, double)[count];
        for (var k = 0; k < count; k++)
        {
            var angle = (((k + 0.5) / count) + from) * all;
            turns[k] = (DetMath.Sin(angle), DetMath.Cos(angle));
        }

        return turns;
    }

    // For a row's boxes how near a coast to the east is, times whether there is open sea to the west.
    private static void Along(int row, ReadOnlySpan<double> land, Span<double> cool)
    {
        var step = DetMath.Cos((((row + 0.5) / Rows) - 0.5) * Math.PI) * 2 * Math.PI / Columns;
        var fades = DetMath.Exp(-step / Reach);
        var stops = Math.Min(1, step / Wide);

        // Both go round the body and must end where they began. Each step is a straight line of what came before, so one round
        // from 0, and how much of a start is left after it, give the start.
        var (coast, left) = (0.0, 1.0);
        for (var column = Columns - 1; column >= 0; column--)
        {
            var here = land[column] * stops;
            (coast, left) = ((coast * fades * (1 - here)) + here, left * fades * (1 - here));
        }

        coast /= 1 - left;
        for (var column = Columns - 1; column >= 0; column--)
        {
            var here = land[column] * stops;
            coast = (coast * fades * (1 - here)) + here;
            cool[column] = coast;
        }

        var (open, kept) = (0.0, 1.0);
        for (var column = 0; column < Columns; column++)
        {
            var here = land[column] * stops;
            (open, kept) = ((open + step) * (1 - here), kept * (1 - here));
        }

        // Without land in the row there is no end to it, and no coast either.
        open = kept < 0.999 ? open / (1 - kept) : Open;
        for (var column = 0; column < Columns; column++)
        {
            open = (open + step) * (1 - (land[column] * stops));
            var share = Math.Clamp((open - Narrow) / (Open - Narrow), 0, 1);
            cool[column] *= share * share * (3 - (2 * share));
        }
    }

    private double Between(int row, int column, double right)
    {
        var start = row * Columns;
        return ((1 - right) * _cool[start + (column % Columns)]) + (right * _cool[start + ((column + 1) % Columns)]);
    }
}
