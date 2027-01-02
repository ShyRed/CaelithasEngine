using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Where on a body some <see cref="SurfacePatches"/> lie: a noise of the place alone, above the value that leaves as much of it as is asked for.</summary>
/// <remarks>It reads no ground, so it is known everywhere, and the same from every Node. Immutable; a read allocates nothing.</remarks>
[Deterministic]
internal sealed class PatchGround
{
    // Waves from some patches wide, by which they lie in groups, down to a part of one, by which each has an outline of its own.
    private const int Waves = 5;
    private const double Gain = 0.8;

    // The longest of them, in widths of a patch: by it patches of a fifth of the ground come out as wide as asked for.
    private const double Longest = 7;

    // So many places say what value the noise has to pass: the share is right to a hundredth.
    private const int Counted = 8_192;

    // Where the noise hardly rises an edge would lie anywhere, so it counts as at least so steep, against what is usual.
    private const double LeastSteep = 0.4;

    private readonly SurfacePatches _patches;
    private readonly EightNoises _noise;
    private readonly double _radius;
    private readonly double _least;
    private readonly double _flattest;

    // How far each wave usually is from 0, squared.
    private readonly double[] _spreads = new double[Waves];

    /// <param name="patches">What is asked for.</param>
    /// <param name="body">The body's Seed.</param>
    /// <param name="radius">Its radius, in metres.</param>
    public PatchGround(in SurfacePatches patches, Seed body, double radius)
    {
        (_patches, _radius) = (patches, radius);
        var seed = body.Derive("surface-patches");
        var waves = new Fbm(seed, Waves, 1 / (Longest * patches.Width * patches.Drawn), 1, period: 0, Gain, first: 0);
        _noise = new EightNoises([.. Enumerable.Range(0, 8).Select(wave => (waves, Math.Min(wave, Waves - 1)))]);

        var (values, squares, places) = (new double[Counted], 0.0, seed.Derive("counted"));
        for (var k = 0; k < Counted; k++)
        {
            var up = SphereWays.Anywhere(places.At((ulong)k));
            var eight = _noise.At(PlaceOf(up), out var slopes);
            var rise = default(double3);
            for (var wave = 0; wave < Waves; wave++)
            {
                var value = eight.GetElement(wave);
                (values[k], rise) = (values[k] + value, rise + slopes[wave]);
                _spreads[wave] += value * value / Counted;
            }

            var steep = SteepOf(up, rise);
            squares += steep * steep;
        }

        Array.Sort(values);
        _least = values[Math.Clamp((int)Math.Round((1 - patches.Share) * Counted), 0, Counted - 1)];
        _flattest = LeastSteep * Math.Sqrt(squares / Counted);
    }

    /// <summary>How much of the ground around a point is a patch, from 0 to 1. Points too far apart to show single ones show their groups, each as thick as patches lie in it, and
    /// from farther still all ground has the share.</summary>
    /// <param name="up">A unit direction.</param>
    /// <param name="spacing">Metres from one point to the next: no edge is narrower, or it would run in steps along them. 0 for a place by itself.</param>
    [HotPath]
    public double Covers(double3 up, double spacing)
    {
        var eight = _noise.At(PlaceOf(up), out var slopes);
        var (value, missing, rise, groups) = (0.0, 0.0, default(double3), 1.0);
        for (var (wave, across) = (0, Longest * _patches.Width); wave < Waves; wave++, across /= 2)
        {
            // All of a wave that is two points long, none of one as short as the way between them.
            var shown = spacing > 0 ? Math.Clamp((across / spacing) - 1, 0, 1) : 1;
            groups = wave == 0 ? shown : groups;
            value += shown * eight.GetElement(wave);
            rise += slopes[wave] * shown;
            missing += (1 - (shown * shown)) * _spreads[wave];
        }

        // How far past the value it has to pass, against how far what isn't shown may move it, and the edge. In four of these it goes from none to all, as a share of ground does.
        var edge = 0.25 * Math.Max(_patches.Edge, spacing) * Math.Max(SteepOf(up, rise), _flattest);
        var spread = Math.Sqrt(missing + (edge * edge));
        var part = spread > 0 ? Math.Clamp(0.5 + ((value - _least) / (4 * spread)), 0, 1) : value >= _least ? 1 : 0;
        return (groups * part * part * (3 - (2 * part))) + ((1 - groups) * _patches.Share);
    }

    // Going north and south the noise changes so many times quicker, so what lies there is drawn out from east to west. Towards a pole that wears off, as there both ways are
    // alike.
    private double3 PlaceOf(double3 up) => new(up.X * _radius, up.Y * _radius, up.Z * _radius * _patches.Drawn);

    // How steeply it rises along the ground, for each metre.
    private double SteepOf(double3 up, double3 rise)
    {
        rise = new double3(rise.X, rise.Y, rise.Z * _patches.Drawn);
        rise -= up * double3.Dot(rise, up);
        return Math.Sqrt(SphereWays.Square(rise));
    }
}
