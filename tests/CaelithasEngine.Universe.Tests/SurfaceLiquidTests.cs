using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The liquid side of the Surface seam: a Surface that says nothing about liquid has none anywhere, and one that answers
/// only for a point gives the same bits by Node, border included, without allocating.
/// </summary>
[Collection(SerialTests.Name)]
public sealed class SurfaceLiquidTests
{
    [Fact]
    public void Surface_ThatNamesNoLiquid_IsDryEverywhere()
    {
        ISurface surface = new SmoothSurface(6_000_000);
        var samples = new LiquidSample[SurfaceChunk.TileLength];
        Array.Fill(samples, new LiquidSample(LiquidKind.Water, 5));

        surface.BuildLiquid(new NodeId(2, 3, 1, 4), samples);

        Assert.All(samples, sample => Assert.Equal(LiquidSample.None, sample));
        Assert.Equal(LiquidSample.None, surface.SampleLiquid(new double3(0, 0, 1)));
        Assert.Null(LiquidSample.None.Kind);
        Assert.Equal(0, LiquidSample.None.DepthAt(-10_000));
        Assert.Equal(-10_000, Math.Max(-10_000, LiquidSample.None.Level)); // what is higher, ground or liquid, is the ground
    }

    [Fact]
    public void BuildLiquid_OfASurfaceThatAnswersPoints_HasThePointsBits()
    {
        ISurface surface = new RiverSurface();
        var buffer = new ThreadLocal<LiquidSample[]>(() => new LiquidSample[SurfaceChunk.TileLength + 1]); // CsCheck samples on many threads
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 24], Gen.Double[0, 1], Gen.Double[0, 1]).Sample((face, level, x, y) =>
        {
            var size = 1 << level;
            var node = new NodeId(face, level, (int)Math.Min(x * size, size - 1), (int)Math.Min(y * size, size - 1));
            var samples = buffer.Value!;
            surface.BuildLiquid(node, samples);

            var scale = 1.0 / ((long)SurfaceChunk.Quads << level);
            for (var j = -1; j <= SurfaceChunk.Samples; j++)
            {
                for (var i = -1; i <= SurfaceChunk.Samples; i++)
                {
                    var direction = CubeSphere.Direction(face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
                    var point = surface.SampleLiquid(direction);
                    var built = samples[SurfaceChunk.IndexOf(i, j)];
                    Assert.Same(point.Kind, built.Kind);
                    Assert.Equal(Bits(point), Bits(built));
                }
            }

            Assert.Equal(LiquidSample.None, samples[^1]); // past the tile, untouched
        }, iter: 100);

        Assert.Throws<ArgumentException>(() => surface.BuildLiquid(new NodeId(0, 0, 0, 0), new LiquidSample[SurfaceChunk.TileLength - 1]));
    }

    [Fact]
    public void BuildLiquid_ByDefault_AllocatesNothing()
    {
        ISurface surface = new RiverSurface();
        var samples = new LiquidSample[SurfaceChunk.TileLength];

        Allocations.AssertNone(() => surface.BuildLiquid(new NodeId(1, 4, 3, 2), samples), runs: 20);

        Assert.Contains(samples, sample => sample.Kind is not null);
    }

    private static (long Level, long X, long Y, long Z) Bits(in LiquidSample sample) => (
        BitConverter.DoubleToInt64Bits(sample.Level),
        BitConverter.DoubleToInt64Bits(sample.Flow.X),
        BitConverter.DoubleToInt64Bits(sample.Flow.Y),
        BitConverter.DoubleToInt64Bits(sample.Flow.Z));

    // Falling, flowing liquid on one side of the body and none on the other, by point only: what a game would write.
    private sealed class RiverSurface : ISurface
    {
        public double Radius => 1_000_000;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction) => new(0, direction);

        public LiquidSample SampleLiquid(double3 direction) => direction.X + (0.3 * direction.Y) > 0
            ? new LiquidSample(LiquidKind.Water, 1_000 * direction.Z, new double3(-direction.Y, direction.X, 0) * 1.7)
            : LiquidSample.None;
    }
}
