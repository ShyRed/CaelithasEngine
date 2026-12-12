using Brutal.Numerics;

namespace CaelithasEngine.Universe.Tests;

/// <summary>A Tick of the Universe allocates nothing: refreshing frames and converting positions.</summary>
[Collection(SerialTests.Name)]
public sealed class UniverseAllocationTests
{
    [Fact]
    public void FrameUpdateAndConversion_AllocateNothing()
    {
        var chain = TestChain.Build(42, new long3(5, 6, 7), new double3(1e15, 0, 0), new double3(1.5e11, 0, 0));
        var time = 0L;
        var sum = default(double3);

        Allocations.AssertNone(() =>
        {
            chain.Frames.Update(new UniverseTime(time += 33_333));
            var toCamera = chain.Frames.Between(chain.ZoneA, chain.ZoneB);
            sum += toCamera.Apply(new double3(1, 2, 3));
            sum += chain.Frames.Convert(new UniversePosition(chain.ZoneB, new double3(4, 5, 6)), chain.PlanetFixed).Offset;
            sum += chain.Frames.Convert(new UniversePosition(chain.System, new double3(4e16, 5, 6)), chain.Galaxy).Offset;
        });

        Assert.True(double.IsFinite(sum.X));
    }
}
