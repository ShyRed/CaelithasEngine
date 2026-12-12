using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// A Tick of the Universe allocates nothing: refreshing frames, converting positions, updating Zones and selecting
/// Detail Levels.
/// </summary>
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

    [Fact]
    public void ZoneUpdate_WithRebases_AllocatesNothing()
    {
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var planet = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(default));
        var surface = frames.AddBodyFixed(planet, new Spin(doubleQuat.Identity, 86_400_000_000, UniverseTime.Epoch, 0));
        var zones = new Zones(frames, ticksPerSecond: 30);
        for (var i = 0; i < 64; i++)
        {
            zones.Add(i, new UniversePosition(surface, new double3(6.4e6, i * 10, 0)), isPlayer: i == 0);
        }

        // Everyone walks together, 50 m per Tick, so the Zone rebases every 20 Ticks.
        Allocations.AssertNone(() =>
        {
            for (var i = 0; i < 64; i++)
            {
                zones.Move(i, zones.PositionOf(i).Offset + new double3(0, 0, 50));
            }

            zones.Update();
        }, runs: 200);
    }

    [Fact]
    public void DetailSelection_OverTwentyLevels_AllocatesNothing()
    {
        var surface = new SmoothSurface(6.0e6);
        var selector = new DetailSelector(capacity: 8192);
        var step = 0;
        var selected = 0;

        // A camera walking 2 m above the ground, refining to level 20.
        Allocations.AssertNone(() =>
        {
            var camera = new double3(6.0e6 + 2, step++, 0);
            selected += selector.Select(surface, DetailView.Perspective(camera, 1080, Math.PI / 3, pixelError: 4)).Length;
        }, runs: 20);

        Assert.False(selector.Truncated);
        Assert.True(selected > 0);
    }
}
