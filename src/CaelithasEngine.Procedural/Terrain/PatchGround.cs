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
            (values[k], var steep) = At(SphereWays.Anywhere(places.At((ulong)k)));
            squares += steep * steep;
        }

        Array.Sort(values);
        _least = values[Math.Clamp((int)Math.Round((1 - patches.Share) * Counted), 0, Counted - 1)];
        _flattest = LeastSteep * Math.Sqrt(squares / Counted);
    }

    /// <summary>How far inside a patch a place lies, in metres from its edge; less than 0 outside.</summary>
    /// <param name="up">A unit direction.</param>
    [HotPath]
    public double Inside(double3 up)
    {
        var (value, steep) = At(up);
        return (value - _least) / Math.Max(steep, _flattest);
    }

    /// <summary>How much of the ground around a point is a patch. Where points lie too far apart to show patches it is the share they have of all ground, and
    /// they come in as one gets nearer.</summary>
    /// <param name="inside">From <see cref="Inside"/>.</param>
    /// <param name="spacing">Metres from one point to the next: no edge is narrower, or it would run in steps along them. 0 for a place by itself.</param>
    [HotPath]
    public double Covers(double inside, double spacing)
    {
        var shown = Shown(spacing);
        var edge = Math.Max(_patches.Edge, spacing);
        return (shown * (edge > 0 ? Math.Clamp(0.5 + (inside / edge), 0, 1) : inside >= 0 ? 1 : 0)) + ((1 - shown) * _patches.Share);
    }

    /// <summary>Whether points so far apart, each so far outside, have none of it.</summary>
    /// <param name="most">The largest <see cref="Inside"/> of them.</param>
    /// <param name="spacing">As for <see cref="Covers"/>.</param>
    public bool IsNone(double most, double spacing) => !(Covers(most, spacing) > 0);

    // All of them from two points a patch on, none at half a point.
    private double Shown(double spacing) => Math.Clamp(((2 * _patches.Width) - spacing) / (1.5 * _patches.Width), 0, 1);

    // The noise and how steeply it rises along the ground, for each metre. Going north and south it changes so many times quicker, so what lies there is drawn out
    // from east to west. Towards a pole that wears off, as there both ways are alike.
    [HotPath]
    private (double Value, double Steep) At(double3 up)
    {
        var place = up * _radius;
        var eight = _noise.At(new double3(place.X, place.Y, place.Z * _patches.Drawn), out var slopes);
        var (value, rise) = (0.0, default(double3));
        for (var wave = 0; wave < Waves; wave++)
        {
            value += eight.GetElement(wave);
            rise += slopes[wave];
        }

        rise = new double3(rise.X, rise.Y, rise.Z * _patches.Drawn);
        rise -= up * double3.Dot(rise, up);
        return (value, Math.Sqrt(SphereWays.Square(rise)));
    }
}
