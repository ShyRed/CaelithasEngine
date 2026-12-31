using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Universe Time advances by whole microseconds at the warp rate and never drifts: after any number of Ticks it equals
/// the exact sum, rounded down once, of every warp segment so far.
/// </summary>
public sealed class UniverseClockTests
{
    // Segments are "warp×ticks", applied in order. Expected microseconds are worked out by hand from
    // floor(ticks × 1e6 × warp / tickRate) per segment, so a tick rate that does not divide a second never accumulates error.
    [Theory]
    [InlineData(30, "1x1", 33_333)]
    [InlineData(30, "1x2", 66_666)]
    [InlineData(30, "1x3", 100_000)]
    [InlineData(30, "1x108000", 3_600_000_000)] // one hour at 30 Hz
    [InlineData(60, "100000x216000", 360_000_000_000_000)] // one hour at 100,000x: about 11.4 years
    [InlineData(30, "1x1,10x1,0x5,3x2", 33_333 + 333_333 + 0 + 200_000)]
    [InlineData(24, "1000000x1000000", 41_666_666_666_666_666)] // 1.3 million years: past double's microsecond range
    public void Tick_AdvancesByTheWarpedTickLength_WithoutDrift(int ticksPerSecond, string segments, long expectedMicroseconds)
    {
        var clock = new UniverseClock(UniverseTime.Epoch, ticksPerSecond);

        var ticks = 0L;
        foreach (var segment in segments.Split(','))
        {
            var parts = segment.Split('x');
            clock.WarpRate = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            var some = long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            clock.Tick(some);
            ticks += some;
        }

        Assert.Equal(expectedMicroseconds, clock.Now.Microseconds);

        // Gusts pass in the Ticks' own seconds, whatever the rates were.
        Assert.Equal(new WindTime(clock.Now, new UniverseTime((long)((Int128)ticks * 1_000_000 / ticksPerSecond)), clock.WarpRate), clock.WindNow);
    }
}
