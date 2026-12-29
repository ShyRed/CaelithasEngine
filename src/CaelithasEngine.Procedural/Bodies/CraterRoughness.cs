using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The slumped blocks and hummocks in large craters (<see cref="CraterShape.Roughness"/>): ridges of eight sizes on the walls, the peaks and
/// parts of the floor, the small ones worn first. Where they stand, <see cref="Crater.RoughAt"/> says.</summary>
/// <remarks>All craters of a body share them, so a place asks once however many lie over each other there. Immutable.</remarks>
[Deterministic]
internal sealed class CraterRoughness
{
    /// <summary>The widest of them on the Moon, in metres; each next one is so much narrower. The last is some 85 m.</summary>
    private const double Widest = 5_200;
    private const double Narrower = 1.8;

    // Where gravity is stronger craters of one look are smaller, and their blocks with them, down to what the ground that things stand on can hold.
    private const double LeastWidest = 2_500;
    private const double Moon = 1.62;

    // How high a ridge stands for its width, times how rough the place is, and how round its crest is. On a coarse grid it is rounder, by so much of a
    // step over its width: else the slope turns round from one point to the next, and lit slopes looked like combs.
    private const double Steep = 1.6;
    private const double Crest = 0.004;
    private const double CrestPerStep = 1.2;

    // A grid shows none narrower than so many of its steps, and from twice as many on in full. With three the combs were still there.
    private const double FewestSteps = 4;

    // A noise's usual value, squared: what is taken off so that ridges add nothing in the mean, and no grid lies lower than another.
    private const double Usual = 0.044;

    // A crater has none wider than this share of the way to its rim, and from the second on in full.
    private const double Fewest = 4;
    private const double Enough = 9;

    // How much sooner they wear than a crater as wide: they are loose and steep.
    private const double Sooner = 2.5;

    // How far they go together at most, for the widest one's width. Hardly any place comes near, but Bounds have to hold for all.
    private const double Most = 0.4;

    private readonly EightNoises _noises;
    private readonly Vector512<double> _waves;
    private readonly Vector512<double> _wears;
    private readonly double[] _perWave = new double[8];
    private readonly double _most;

    /// <param name="asked">The body's craters.</param>
    /// <param name="seed">Theirs.</param>
    public CraterRoughness(in CraterParameters asked, Seed seed)
    {
        var octaves = new (Fbm Noise, int Octave)[8];
        var wave = WidestOf(asked.Gravity);
        for (var k = 0; k < 8; k++)
        {
            octaves[k] = (new Fbm(seed.At((ulong)k), 1, asked.Radius / wave, 1), 0);
            _waves = _waves.WithElement(k, wave);
            _wears = _wears.WithElement(k, Sooner * 52 * asked.Wear.SpreadOf(wave) / (wave * wave));
            _perWave[k] = asked.Radius / wave;
            wave /= Narrower;
        }

        _noises = new EightNoises(octaves);
        _most = MostOf(asked.Gravity);
    }

    /// <summary>How far up or down all of them go together at most where it is fully rough, in metres.</summary>
    /// <param name="gravity">On the ground, in m/s².</param>
    public static double MostOf(double gravity) => Most * WidestOf(gravity);

    private static double WidestOf(double gravity) => Math.Clamp(Widest * Moon / gravity, LeastWidest, Widest);

    /// <summary>The waves at a place, for all craters over it.</summary>
    /// <param name="Values">Each one's.</param>
    /// <param name="Slopes">How they rise, per unit of direction.</param>
    public readonly record struct Found(Vector512<double> Values, EightNoises.Slopes Slopes);

    /// <summary>The waves at a place.</summary>
    /// <param name="place">A unit direction.</param>
    [HotPath]
    public Found At(double3 place)
    {
        var values = _noises.At(place, out var slopes);
        return new Found(values, slopes);
    }

    /// <summary>How high each stands in a crater on a grid, and how round its crest is there; false where none does. The same at every place.</summary>
    /// <param name="crater">Which crater.</param>
    /// <param name="coarse">Between the grid's points, in metres; 0 for all of them.</param>
    /// <param name="heights">In metres.</param>
    /// <param name="rounds">What rounds the crests, squared.</param>
    public bool Shares(in Crater crater, double coarse, out Vector512<double> heights, out Vector512<double> rounds)
    {
        heights = SharesOf(crater, coarse);
        var step = Vector512.Create(CrestPerStep * Math.Max(0, coarse)) / _waves;
        rounds = (step * step) + Vector512.Create(Crest);
        return heights != Vector512<double>.Zero;
    }

    /// <summary>What they add where a crater is fully rough, in metres.</summary>
    /// <param name="found">The place's waves.</param>
    /// <param name="heights">From <see cref="Shares"/>.</param>
    /// <param name="rounds">From <see cref="Shares"/>.</param>
    /// <param name="slope">How that changes, per unit of direction.</param>
    [HotPath]
    public double Rise(in Found found, in Vector512<double> heights, in Vector512<double> rounds, out double3 slope)
    {
        var size = Vector512.Sqrt((found.Values * found.Values) + rounds);
        var turns = heights * found.Values / size * Vector512.Create(-Steep);
        var sum = Sum(heights * Vector512.Create(Steep) * (Vector512.Sqrt(rounds + Vector512.Create(Usual)) - size));
        var held = Held(sum, out var by);
        slope = new double3(Sum(turns * found.Slopes.X), Sum(turns * found.Slopes.Y), Sum(turns * found.Slopes.Z)) * by;
        return held;
    }

    /// <summary>Bounds on that within a Node, on any grid up to a coarsest.</summary>
    /// <param name="found">The waves in its middle.</param>
    /// <param name="reach">From there to its farthest place, as a chord.</param>
    /// <param name="crater">Which crater's.</param>
    /// <param name="coarse">The coarsest grid.</param>
    [HotPath]
    public (double Low, double High) Range(in Found found, double reach, in Crater crater, double coarse)
    {
        var (all, shown) = (SharesOf(crater, 0), SharesOf(crater, coarse));
        var (low, high) = (0.0, 0.0);
        for (var k = 0; k < 8; k++)
        {
            // A wave changes by its slope in the middle and by how fast that turns, but never by more than the steepest there is.
            var (value, waves) = (found.Values.GetElement(k), _perWave[k] * reach);
            var step = CrestPerStep * Math.Max(0, coarse) / _waves.GetElement(k);
            var roundest = Crest + (step * step);
            var off = Math.Min(GradientNoise.MaxSlope * waves, (found.Slopes[k].Length() * reach) + (0.5 * GradientNoise.MaxCurvature * waves * waves));
            var (from, to) = (Math.Max(-GradientNoise.MaxValue, value - off), Math.Min(GradientNoise.MaxValue, value + off));
            var (near, far) = (from <= 0 && to >= 0 ? 0 : Math.Min(Math.Abs(from), Math.Abs(to)), Math.Max(Math.Abs(from), Math.Abs(to)));

            // Rounder crests bring all of it nearer to nothing, as a grid that shows less does.
            var (down, up) = (RidgeAt(far, Crest), RidgeAt(near, Crest));
            low += down < 0 ? down * all.GetElement(k) : RidgeAt(far, roundest) * shown.GetElement(k);
            high += up > 0 ? up * all.GetElement(k) : RidgeAt(near, roundest) * shown.GetElement(k);
        }

        return (Held(low, out _), Held(high, out _));
    }

    // Never more than the most, and nearly itself far from it.
    private double Held(double sum, out double by)
    {
        var part = sum / _most;
        var size = 1 / Math.Sqrt(1 + (part * part));
        by = size * size * size;
        return sum * size;
    }

    // A ridge's height for a width of 1, by its noise and how round its crest is.
    private static double RidgeAt(double value, double round) => Steep * (Math.Sqrt(Usual + round) - Math.Sqrt((value * value) + round));

    // How high each stands in a crater: none too wide for it, less the older it is, and none that the grid can't hold.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector512<double> SharesOf(in Crater crater, double coarse)
    {
        var fits = Ease(((Vector512.Create(0.5 * crater.Width) / _waves) - Vector512.Create(Fewest)) * Vector512.Create(1 / (Enough - Fewest)));
        var shares = _waves * fits / (Vector512<double>.One + (_wears * Vector512.Create((double)crater.Age)));
        return coarse <= 0 ? shares : shares * Ease((_waves - Vector512.Create(FewestSteps * coarse)) * Vector512.Create(1 / (FewestSteps * coarse)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Ease(Vector512<double> t)
    {
        t = Vector512.Min(Vector512.Max(t, Vector512<double>.Zero), Vector512<double>.One);
        return t * t * (Vector512.Create(3.0) - (t + t));
    }

    // In one order on every machine.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Sum(Vector512<double> v)
    {
        var four = v.GetLower() + v.GetUpper();
        var two = four.GetLower() + four.GetUpper();
        return two.GetElement(0) + two.GetElement(1);
    }
}
