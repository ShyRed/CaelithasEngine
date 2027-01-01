using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Rendering.Tests.Views;

/// <summary>The gusts' map round a camera holds the gusts that Gameplay asks for: wherever the camera goes, over the change of the minute and after a
/// jump, for a few texels a Frame.</summary>
public sealed class GustMapTests
{
    private const long Second = 1_000_000;
    private const double Radius = 6_360_000;
    private const int Frames = 2 * 60 * 60;

    internal static readonly SteadyWind Wind = new(new Plain()) { Mean = new double3(1, 9, -4), Seed = 3 };

    // Two minutes behind a camera that rides across the wind at 12 m/s, sixty Frames a second: patterns come and go, and the window scrolls.
    [Fact]
    public void Map_BehindAMovingCamera_HoldsTheAirsOwnGusts()
    {
        var random = new Random(2);
        var (off, all, made) = (default(double2), default(double2), 0L);
        var first = Ride((frame, camera, map, header, texels) =>
        {
            // Not in the first seconds of the ride, nor while a new pattern reaches out: it hardly counts yet.
            made = frame == 200 ? map.Made : frame == Frames - 1 ? map.Made - made : made;
            if (frame <= 200 || frame % 7 != 0)
            {
                return;
            }

            foreach (var (from, to, near) in ((double, double, bool)[])[(0, 150, true), (230, 600, false)])
            {
                var (away, turn) = (from + ((to - from) * random.NextDouble()), 2 * Math.PI * random.NextDouble());
                var place = Unit((camera * (Radius + 5)) + new double3(0, away * Math.Cos(turn), away * Math.Sin(turn))) * (Radius + 5);
                var gust = Wind.Air(Unit(place), 5, TimeOf(frame), Wind.Ground).Gust;
                var error = Read(header, texels, place - (camera * (Radius + 5))) - gust;
                off += near ? new double2(double3.Dot(error, error), 0) : new double2(0, double3.Dot(error, error));
                all += near ? new double2(double3.Dot(gust, gust), 0) : new double2(0, double3.Dot(gust, gust));
            }
        });

        var (fine, coarse) = (Math.Sqrt(off.X / all.X), Math.Sqrt(off.Y / all.Y));
        Assert.True(fine < 0.12 && coarse < 0.5, $"The map is off by {fine:P0} of a gust near by and {coarse:P0} far off.");

        // Two new patterns and what scrolled in, instead of ten thousand texels a Frame.
        Assert.InRange(made / (double)Frames, 0.5, 12);

        // What a Frame allocates it allocates on the same ride again. A single reading can't be trusted beside other tests: when a collection of
        // the oldest generation passes, the runtime counts what is left of the thread's block of 8 KB as allocated, even round no work at all.
        first.IntersectWith(Ride(null));
        Assert.True(first.Count == 0, $"Frames that allocate: {string.Join(", ", first.Take(12))}.");
    }

    [Fact]
    public void Map_AfterAJump_FillsFromTheCameraOut_AndHasNoGustsOnFastDays()
    {
        var (map, texels) = (new GustMap(), new ulong[GustMap.Texels]);
        var (frames, last) = (0, 0f);
        for (var jump = 0; jump < 2; jump++)
        {
            var camera = Unit(new double3(1, jump, 0.3));
            for (frames = 0; frames == 0 || !map.IsWhole || last < GustMap.MostReach; frames++)
            {
                var made = map.Made;
                var time = WindTime.AtRealPace(new((30 * Second) + (frames * Second / 60)));
                var header = map.Update(Wind.GustsAt(camera, 5, time), camera, camera * (Radius + 5), FrameTransform.Identity, texels, 256);
                Assert.InRange(map.Made - made, 0, 256);
                var reach = Math.Min(header.Old.Reach.X, header.New.Reach.X);
                Assert.True(reach <= (frames == 0 ? 0.5f : last + 0.5f), $"The gusts reach {reach} texels in Frame {frames} after {last}.");
                last = reach;
            }

            Assert.InRange(frames, 40, 90);
        }

        // Days so fast have no gusts, and the map nothing to do.
        var now = new UniverseTime(31 * Second);
        var before = map.Made;
        var none = map.Update(Wind.GustsAt(new double3(1, 0, 0), 5, new WindTime(now, now, 60)), new double3(1, 0, 0), new double3(Radius, 0, 0), FrameTransform.Identity, texels, 256);
        Assert.Equal((default(GustHeader), before), (none with { Mean = default }, map.Made));
    }

    // A game's steady wind, then its weather with the same gusts, then a front made by overrides that turns it by a quarter within twelve seconds: who stands still
    // sees no gust jump in the map, neither as the wind turns nor as another source takes over. The turn is known a minute ahead: a pattern that is growing already
    // is carried by the wind of the minute's end.
    [Fact]
    public void Map_WhileTheWindTurnsAndItsSourceChanges_NeverJumps()
    {
        var body = BodyRecipe.Temperate with { Seed = new Seed(47), Radius = Radius };
        var (from, to) = (new double3(0, 9, -4), new double3(0, 5, 11));
        var everywhere = new WeatherOverride { Radius = double.PositiveInfinity, Gusts = BodyWeather.PlainGusts, RampIn = 0 };
        var weather = BodyWeather.WithoutMap(body, cells: 16).Over(new Level());
        var before = weather.With(everywhere with { Wind = from });
        var turning = weather.With(everywhere with { Wind = from }, everywhere with { Wind = to, Start = new(20 * 61 * Second), RampIn = 20 * 12 });
        var steady = new SteadyWind(new Plain()) { Mean = from, Seed = BodyWeather.GustSeedOf(body.Seed) };
        var end = new SteadyWind(new Plain()) { Mean = to, Seed = steady.Seed };
        var (jumps, usual) = (MostChange(frame => frame < 600 ? steady : frame < 1200 ? before : turning), Math.Max(MostChange(_ => steady), MostChange(_ => end)));
        Assert.True(jumps < 1.2 * usual, $"From Frame to Frame a gust in the map changes by {jumps:F3} m/s, by {usual:F3} m/s in a steady wind.");

        static double MostChange(Func<int, IGustSource> air)
        {
            var (map, texels, camera) = (new GustMap(), new ulong[GustMap.Texels], new double3(1, 0, 0));
            var places = Enumerable.Range(0, 5).Select(k => new double3(0, 25 * k * Math.Cos(k), 25 * k * Math.Sin(k))).ToArray();
            var (last, most) = (new double3[places.Length], 0.0);
            for (var frame = 0; frame < 80 * 60; frame++)
            {
                var gusts = new UniverseTime(frame * Second / 60);
                var header = map.Update(air(frame).GustsAt(camera, 5, new WindTime(new(20 * gusts.Microseconds), gusts, 20)), camera, camera * (Radius + 5), FrameTransform.Identity, texels, GustMaps.Budget);
                for (var k = 0; k < places.Length; k++)
                {
                    // Once the map has filled.
                    var gust = Read(header, texels, places[k]);
                    most = frame <= 200 ? 0 : Math.Max(most, Math.Sqrt(double3.Dot(gust - last[k], gust - last[k])));
                    last[k] = gust;
                }
            }

            return most;
        }
    }

    private static WindTime TimeOf(int frame) => WindTime.AtRealPace(new((7 * Second) + (frame * Second / 60)));

    // One ride behind the camera with a map of its own. Returns the Frames in which bytes were counted.
    private static HashSet<int> Ride(Action<int, double3, GustMap, GustHeader, ulong[]>? look)
    {
        var (map, texels, counted) = (new GustMap(), new ulong[GustMap.Texels], new HashSet<int>());
        for (var frame = 0; frame < Frames; frame++)
        {
            var camera = Unit(new double3(Radius, 0, frame * 0.2));
            var before = GC.GetAllocatedBytesForCurrentThread();
            var gusts = Wind.GustsAt(camera, 5, TimeOf(frame));
            var header = map.Update(gusts, camera, camera * (Radius + 5), FrameTransform.Identity, texels, GustMaps.Budget);
            if (GC.GetAllocatedBytesForCurrentThread() != before)
            {
                counted.Add(frame);
            }

            look?.Invoke(frame, camera, map, header, texels);
        }

        return counted;
    }

    // gust-map.slang's gustAt.
    internal static double3 Read(in GustHeader header, ReadOnlySpan<ulong> texels, double3 fromCamera)
    {
        var sum = Pattern(header.Old, texels, fromCamera) + Pattern(header.New, texels, fromCamera);
        return (Of(header.Along) * sum.X) + (Of(header.Across) * sum.Y) + (Of(header.Up) * sum.Z);
    }

    internal static double3 Unit(double3 v) => v * (1 / Math.Sqrt(double3.Dot(v, v)));

    private static double3 Of(float4 v) => new(v.X, v.Y, v.Z);

    private static double3 Pattern(in GustRow row, ReadOnlySpan<ulong> texels, double3 fromCamera)
    {
        var fine = new double2(double3.Dot(fromCamera, Of(row.AxisX)), double3.Dot(fromCamera, Of(row.AxisY))) * (1 / GustMap.Cell);
        var coarse = fine * (1 / GustMap.Coarser);
        var isFine = 1 - Step(row.Reach.X, Length(fine));
        var isCoarse = 1 - Step(row.Reach.Y, Length(coarse));
        var first = (int)row.AxisY.W * GustMap.Levels * GustMap.Side * GustMap.Side;
        return ((Window(texels, first, new double2(row.Place.X, row.Place.Y) + fine) * isFine)
            + (Window(texels, first + (GustMap.Side * GustMap.Side), new double2(row.Place.Z, row.Place.W) + coarse) * ((1 - isFine) * isCoarse))) * row.AxisX.W;

        static double Length(double2 v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y));

        static double Step(float reach, double away) => Smooth(Math.Clamp((away - (reach - 6)) / 6, 0, 1));
    }

    private static double3 Window(ReadOnlySpan<ulong> texels, int first, double2 at)
    {
        at -= new double2(0.5, 0.5);
        var (i, j) = ((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
        var (x, y) = (Smooth(at.X - i), Smooth(at.Y - j));
        var low = (Texel(texels, i, j) * (1 - x)) + (Texel(texels, i + 1, j) * x);
        var high = (Texel(texels, i, j + 1) * (1 - x)) + (Texel(texels, i + 1, j + 1) * x);
        return (low * (1 - y)) + (high * y);

        double3 Texel(ReadOnlySpan<ulong> all, int k, int l)
        {
            var bits = all[first + ((l & (GustMap.Side - 1)) * GustMap.Side) + (k & (GustMap.Side - 1))];
            return new((double)BitConverter.UInt16BitsToHalf((ushort)bits), (double)BitConverter.UInt16BitsToHalf((ushort)(bits >> 16)), (double)BitConverter.UInt16BitsToHalf((ushort)(bits >> 32)));
        }
    }

    private static double Smooth(double x) => x * x * (3 - (2 * x));

    private sealed class Level : IWindGround
    {
        public WindGround GroundAt(double3 direction) => new();
    }

    private sealed class Plain : IAtmosphere
    {
        public AtmosphereDesc Desc => AtmosphereDesc.Earth;

        public double Density(double altitude) => 1;
    }
}
