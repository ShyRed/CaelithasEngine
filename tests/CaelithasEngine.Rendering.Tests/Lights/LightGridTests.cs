using Brutal.Numerics;
using CaelithasEngine.Rendering.Lights;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Lights;

/// <summary>The light grid (LightGrid, the CPU twin of light-grid.slang): which local lights a cell of a View names.</summary>
public sealed class LightGridTests
{
    // For any View, light and point it could light, near the eye, past the grid's end or at the View's edge: the cell the
    // receiver reads names the light. And cells do their work: a torch 5 m ahead is in few of them.
    [Fact]
    public void Cell_OfAnyPointALightReaches_NamesThatLight()
    {
        var gen =
            from tanY in Gen.Float[0.2f, 1.2f]
            from aspect in Gen.Float[0.5f, 3]
            from depth in Gen.Double[Math.Log(0.05), Math.Log(400)]
            from x in Gen.Float[-1, 1]
            from y in Gen.Float[-1, 1]
            from reach in Gen.Float[0.5f, 60]
            from share in Gen.Float[0, 0.999f]
            from turn in Gen.Float[0, 6.28f]
            from rise in Gen.Float[-1, 1]
            select (new float2(1 / (tanY * aspect), 1 / tanY), (float)Math.Exp(depth), x, y, reach, share, turn, rise);
        gen.Sample(
            t =>
            {
                var (scales, depth, x, y, reach, share, turn, rise) = t;
                var point = new float3(x * depth / scales.X, -y * depth / scales.Y, -depth);
                var flat = MathF.Sqrt(1 - (rise * rise));
                var light = point + (new float3(flat * MathF.Cos(turn), rise, flat * MathF.Sin(turn)) * (reach * share));
                return LightGrid.Reaches(LightGrid.CellOf(point, scales), light, reach, scales);
            },
            iter: 100_000);

        var named = Enumerable.Range(0, LightGrid.Cells).Count(c => LightGrid.Reaches(c, new float3(0, 0, -5), 3, new float2(1, 1.7f)));
        Assert.InRange(named, 1, LightGrid.Cells / 4);
    }
}
