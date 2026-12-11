using CaelithasEngine.Core.Time;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Time;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class TickClockTests
{
    [Theory]
    [InlineData(30, 1_000, 1_000, 30)]
    [InlineData(30, 20_000, 3, 1)]
    [InlineData(60, 16_667, 600, 600)]
    [InlineData(144, 7_000, 1_000, 1_008)]
    public void TakeDueTicks_OverManyFrames_RunsEveryWholeTickWithoutDrift(
        int ticksPerSecond, int frameMicroseconds, int frames, int expectedTicks)
    {
        var time = new FakeTimeProvider();
        var clock = new TickClock(time, ticksPerSecond);

        var ticks = 0;
        for (var i = 0; i < frames; i++)
        {
            time.Advance(TimeSpan.FromMicroseconds(frameMicroseconds));
            ticks += clock.TakeDueTicks();
        }

        Assert.Equal(expectedTicks, ticks);
    }

    [Fact]
    public void TakeDueTicks_AfterHitch_CatchesUpAtMostMaxCatchUpAndDropsTheRest()
    {
        var time = new FakeTimeProvider();
        var clock = new TickClock(time, ticksPerSecond: 30, maxCatchUp: 5);

        time.Advance(TimeSpan.FromSeconds(1));
        var afterHitch = clock.TakeDueTicks();
        time.Advance(TimeSpan.FromMilliseconds(34));
        var nextFrame = clock.TakeDueTicks();

        Assert.Equal((5, 25L, 1), (afterHitch, clock.TicksDropped, nextFrame));
    }

    [Theory]
    [InlineData(0, 333_334)]
    [InlineData(20, 133_334)]
    [InlineData(40, 0)]
    public void UntilNextTick_RoundsUpSoAWaitNeverEndsEarly(int elapsedMilliseconds, long expectedTimeSpanTicks)
    {
        var time = new FakeTimeProvider();
        var clock = new TickClock(time, ticksPerSecond: 30);

        time.Advance(TimeSpan.FromMilliseconds(elapsedMilliseconds));

        Assert.Equal(TimeSpan.FromTicks(expectedTimeSpanTicks), clock.UntilNextTick());
    }

    [Fact]
    public void TakeDueTicks_InSteadyState_AllocatesNothing()
    {
        var time = new FakeTimeProvider();
        var clock = new TickClock(time);

        Allocations.AssertNone(() =>
        {
            time.Advance(TimeSpan.FromMilliseconds(16));
            clock.TakeDueTicks();
            clock.UntilNextTick();
        });
    }
}
