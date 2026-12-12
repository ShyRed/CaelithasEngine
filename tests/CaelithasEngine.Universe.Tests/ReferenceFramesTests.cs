using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Conversions between Reference Frames: they round-trip under a micrometre, never touch frames above the two frames'
/// common ancestor, keep whole Sectors exact at Galaxy scale, turn body-fixed frames exactly once per period at any age,
/// follow the IAU pole convention, and give the same bits on every machine.
/// </summary>
public sealed class ReferenceFramesTests
{
    private static readonly long3 HomeSector = new(1_000, -20_000, 3);
    private static readonly double3 HomeOffset = new(2e16, -1e16, 3e15);
    private static readonly double3 PlanetAt = new(1.2e11, -9e10, 4e9); // about 1 AU

    [Fact]
    public void RoundTrip_WithinOneE9Metres_LosesUnderAMicrometre()
    {
        var worst = 0.0;
        Gen.Select(Gen.ULong, Gen.Int[0, TestChain.FrameCount - 1], Gen.Int[0, TestChain.FrameCount - 1]).Sample((seed, from, to) =>
        {
            var chain = TestChain.Build(seed, HomeSector, HomeOffset, PlanetAt);
            var start = new UniversePosition(chain.Frame(from), TestChain.PointIn(from, Seed.From(seed).Derive("point")));

            var there = chain.Frames.Convert(start, chain.Frame(to));
            var back = chain.Frames.Convert(there, chain.Frame(from));

            Assert.Equal(chain.Frame(to), there.Frame);
            var error = double3.Distance(back.Offset, start.Offset);
            worst = Math.Max(worst, error);
            Assert.True(error < 1e-6, $"Lost {error} m converting {start} to frame {to} and back.");
        }, iter: 20_000);

        TestContext.Current.TestOutputHelper?.WriteLine($"Worst round trip: {worst:e2} m");
    }

    [Fact]
    public void Conversion_IgnoresFramesAboveTheCommonAncestor()
    {
        Gen.Select(Gen.ULong, Gen.Long[-1_000_000_000_000, 1_000_000_000_000], Gen.Double[-1e12, 1e12]).Sample((seed, sector, offset) =>
        {
            var near = TestChain.Build(seed, HomeSector, HomeOffset, PlanetAt);
            var far = TestChain.Build(seed, new long3(sector, -sector, 7), new double3(offset * 1e4, 0, -offset), new double3(offset, offset, 0));
            var point = TestChain.PointIn(2, Seed.From(seed).Derive("point"));

            // Zone A (on the planet) to Zone B (on its moon) meet at the planet's inertial frame: where the Star System sits
            // in the Galaxy, or the planet in the Star System, never enters the sum, so not one bit changes.
            var fromNear = near.Frames.Convert(new UniversePosition(near.ZoneA, point), near.ZoneB);
            var fromFar = far.Frames.Convert(new UniversePosition(far.ZoneA, point), far.ZoneB);

            Assert.Equal(fromNear.Offset, fromFar.Offset);
        }, iter: 2_000);
    }

    [Fact]
    public void GalaxyPositions_KeepWholeSectorsExact_ThroughAStarSystem()
    {
        const double half = UniversePosition.SectorEdge / 2;
        var offsets = Gen.Double[-0.4 * half, 0.4 * half];
        Gen.Select(Gen.ULong, Gen.Long[-1_000_000_000_000, 1_000_000_000_000], Gen.Int[-2, 2], offsets, offsets, offsets).Sample((seed, sector, step, x, y, z) =>
        {
            var chain = TestChain.Build(seed, new long3(sector, 5, -sector), new double3(-half / 3, half / 2, 0), PlanetAt);
            var start = new UniversePosition(chain.Galaxy, new long3(sector + step, 5, -sector - step), new double3(x, y, z));

            var inSystem = chain.Frames.Convert(start, chain.System);
            var back = chain.Frames.Convert(inSystem, chain.Galaxy);

            Assert.Equal(start.Sector, back.Sector);
            var error = double3.Distance(back.Offset, start.Offset);
            var allowed = 1e-15 * (inSystem.Offset.Length() + half); // a few ulps of the largest number in the sum
            Assert.True(error <= allowed, $"Lost {error} m (allowed {allowed}) through the Star System.");
        }, iter: 5_000);

        // Leaving a Star System two Sectors out lands in a whole Sector with an offset inside half an edge, and the
        // Galaxy's own place in the Universe root adds whole Sectors on top.
        var system = TestChain.Build(1, HomeSector, HomeOffset, PlanetAt);
        var farOut = system.Frames.Convert(new UniversePosition(system.System, new double3(2.2 * UniversePosition.SectorEdge, 0, 0)), system.Galaxy);
        var inRoot = system.Frames.Convert(farOut, system.Frames.Root);
        foreach (var position in (ReadOnlySpan<UniversePosition>)[farOut, inRoot])
        {
            Assert.True(Math.Abs(position.Offset.X) <= half && Math.Abs(position.Offset.Y) <= half && Math.Abs(position.Offset.Z) <= half, $"{position} is outside its Sector.");
        }

        var sectors = inRoot.Sector - farOut.Sector - new long3(3, -7, 11);
        var gap = (new double3(sectors.X, sectors.Y, sectors.Z) * UniversePosition.SectorEdge) + inRoot.Offset - farOut.Offset - new double3(1e15, -2e15, 5e14);
        Assert.True(gap.Length() < 64, $"The Galaxy's placement was off by {gap}.");
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(1_000L)] // three years of a one-day spin
    [InlineData(10_000_000L)] // 27,000 years
    public void BodyFixedFrame_TurnsExactlyOncePerPeriod_AtAnyAge(long turns)
    {
        const long day = 86_164_090_500; // a sidereal day, in microseconds
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var body = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(default));
        var surface = frames.AddBodyFixed(body, new Spin(doubleQuat.Identity, day, UniverseTime.Epoch, 0));
        var point = new UniversePosition(surface, new double3(6.4e6, 0, 0));

        frames.Update(UniverseTime.Epoch);
        var atEpoch = frames.Convert(point, body).Offset;
        frames.Update(new UniverseTime(turns * day));
        var afterTurns = frames.Convert(point, body).Offset;
        frames.Update(new UniverseTime((turns * day) + (day / 4)));
        var quarterOn = frames.Convert(point, body).Offset;

        Assert.Equal(atEpoch, afterTurns); // the phase is reduced in whole microseconds, so age costs nothing
        Assert.True(double3.Distance(quarterOn, new double3(0, 6.4e6, 0)) < 1e-6, $"A quarter turn on was at {quarterOn}."); // east is +y
    }

    // IAU WGCCRE: the body's +z is its pole at (α0, δ0) in the parent's equatorial axes, and at W = 0 its +x, the prime
    // meridian, lies on the parent's equator at right ascension α0 + 90° (the node Q). Earth's J2000 row: α0 0°, δ0 90°.
    [Theory]
    [InlineData(0.0, 90.0)]
    [InlineData(269.9949, 66.5392)] // the Moon, 2009 report, without its libration terms
    [InlineData(40.0, -30.0)]
    public void SpinFromPole_FollowsTheIauConvention(double rightAscensionDegrees, double declinationDegrees)
    {
        var ra = double.DegreesToRadians(rightAscensionDegrees);
        var dec = double.DegreesToRadians(declinationDegrees);
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var body = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(default));
        var surface = frames.AddBodyFixed(body, Spin.FromPole(ra, dec, primeMeridianAtEpoch: 0, periodMicroseconds: 86_400_000_000, UniverseTime.Epoch));
        frames.Update(UniverseTime.Epoch);

        var pole = frames.Convert(new UniversePosition(surface, double3.UnitZ), body).Offset;
        var meridian = frames.Convert(new UniversePosition(surface, double3.UnitX), body).Offset;

        AssertNear(new double3(Math.Cos(dec) * Math.Cos(ra), Math.Cos(dec) * Math.Sin(ra), Math.Sin(dec)), pole);
        AssertNear(new double3(Math.Cos(ra + (Math.PI / 2)), Math.Sin(ra + (Math.PI / 2)), 0), meridian);
    }

    // Pinned on Windows x64; CI checks it on Linux. Rotations use DetMath, so a change here is a change in every save's
    // positions: it needs a reason.
    [Fact]
    public void Conversions_GiveTheSameBitsOnEveryMachine()
    {
        using var hash = new GoldenHash();
        for (ulong i = 0; i < 2_000; i++)
        {
            var seed = Seed.From(0x5EC7_0B5E).At(i);
            var chain = TestChain.Build(seed, HomeSector, HomeOffset, PlanetAt);
            var from = (int)(i % TestChain.SurfaceFrameCount);
            var to = (int)((i / TestChain.SurfaceFrameCount) % TestChain.SurfaceFrameCount);
            var result = chain.Frames.Convert(new UniversePosition(chain.Frame(from), TestChain.PointIn(from, seed.Derive("point"))), chain.Frame(to));
            hash.Add(result.Offset.X).Add(result.Offset.Y).Add(result.Offset.Z);
        }

        Assert.Equal("47b5994fb31ae33d64e14ae2a5159ca7", hash.ToString());
    }

    private static void AssertNear(double3 expected, double3 actual) =>
        Assert.True(double3.Distance(expected, actual) < 1e-12, $"Expected {expected}, got {actual}.");
}
