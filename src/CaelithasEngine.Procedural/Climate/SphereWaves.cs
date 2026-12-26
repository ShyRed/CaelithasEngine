using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>The large waves of a field round a body: what is left of it after its mean along each latitude and everything
/// smaller than some thousand kilometres on Earth are taken away.</summary>
/// <remarks>
/// Spherical harmonics up to degree 12, fainter the shorter they are. They are functions of the direction alone and know nothing
/// of the cube's faces: means of neighbouring cells would do for the values, but bend their slope along a face's edge, and winds
/// follow the slope.
/// </remarks>
[Deterministic]
internal sealed class SphereWaves
{
    private const int Degree = 12;
    private const int Count = Degree * (Degree + 1) / 2;

    // Radians: waves shorter than this fade.
    private const double Fades = 0.17;

    // The normalised Legendre functions, without their factor cos(latitude)^order: the first of each order, and what leads from
    // one degree to the next.
    private static readonly double[] First = new double[Degree + 1];
    private static readonly double[] Now = new double[Count];
    private static readonly double[] Before = new double[Count];

    // One for each degree n and order m from 1 to n, by order and then degree.
    private readonly double[] _cosine = new double[Count];
    private readonly double[] _sine = new double[Count];

    static SphereWaves()
    {
        var first = Math.Sqrt(1 / (4 * Math.PI));
        var k = 0;
        for (var order = 1; order <= Degree; order++)
        {
            First[order] = first *= Math.Sqrt(((2.0 * order) + 1) / (2 * order)) * (order == 1 ? Math.Sqrt(2) : 1);
            for (var degree = order; degree <= Degree; degree++, k++)
            {
                double n = degree + 1, m = order;
                Now[k] = Math.Sqrt(((2 * n) + 1) * ((2 * n) - 1) / ((n - m) * (n + m)));
                Before[k] = degree == order ? 0 : Math.Sqrt(((2 * n) + 1) * (n + m - 1) * (n - m - 1) / (((2 * n) - 3) * (n - m) * (n + m)));
            }
        }
    }

    /// <summary>The waves of a field.</summary>
    /// <param name="grid">A whole body's cells: 64 along a face are plenty.</param>
    /// <param name="values">One a cell.</param>
    /// <param name="context">The run whose threads it uses.</param>
    public SphereWaves(BodyGrid grid, ReadOnlyMemory<float> values, GenContext context)
    {
        // Each order for itself, always in the order of cells, so the sums have the same bits on any threads.
        context.For(Degree, 1, (from, to) =>
        {
            for (var order = from + 1; order <= to; order++)
            {
                Fit(grid, values.Span, order);
            }
        });
    }

    /// <summary>The waves' value at a place.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="eastward">Its change with the longitude, for a radian.</param>
    public double Sample(double3 place, out double eastward)
    {
        var (sum, turn) = (0.0, 0.0);
        var (cos, sin) = (1.0, 0.0);
        var k = 0;
        for (var order = 1; order <= Degree; order++)
        {
            (cos, sin) = ((cos * place.X) - (sin * place.Y), (cos * place.Y) + (sin * place.X));
            var (before, now) = (0.0, First[order]);
            for (var degree = order; degree <= Degree; degree++, k++)
            {
                sum += now * ((_cosine[k] * cos) + (_sine[k] * sin));
                turn += order * now * ((_sine[k] * cos) - (_cosine[k] * sin));
                (before, now) = (now, (Now[k] * place.Z * now) - (Before[k] * before));
            }
        }

        eastward = turn;
        return sum;
    }

    private void Fit(BodyGrid grid, ReadOnlySpan<float> values, int order)
    {
        var first = 0;
        for (var before = 1; before < order; before++)
        {
            first += Degree - before + 1;
        }

        Span<double> cosine = stackalloc double[Degree];
        Span<double> sine = stackalloc double[Degree];
        cosine.Clear();
        sine.Clear();
        for (var cell = 0; cell < values.Length; cell++)
        {
            var place = grid.Direction(cell);
            var weight = values[cell] * (grid.Area(cell) * (1.0 / (1L << 40)));
            var (cos, sin) = (1.0, 0.0);
            for (var k = 0; k < order; k++)
            {
                (cos, sin) = ((cos * place.X) - (sin * place.Y), (cos * place.Y) + (sin * place.X));
            }

            var (before, now) = (0.0, First[order]);
            for (var degree = order; degree <= Degree; degree++)
            {
                var k = first + degree - order;
                cosine[degree - order] += weight * now * cos;
                sine[degree - order] += weight * now * sin;
                (before, now) = (now, (Now[k] * place.Z * now) - (Before[k] * before));
            }
        }

        for (var degree = order; degree <= Degree; degree++)
        {
            var fades = DetMath.Exp(-degree * (degree + 1) * Fades * Fades / 2);
            _cosine[first + degree - order] = cosine[degree - order] * fades;
            _sine[first + degree - order] = sine[degree - order] * fades;
        }
    }
}
