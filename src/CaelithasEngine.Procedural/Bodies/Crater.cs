using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>One crater as it is now: where it lies, how wide and deep, and how worn. What it adds to the ground goes by <c>x</c>, the way from
/// its middle over the way to its rim.</summary>
[Deterministic]
[StructLayout(LayoutKind.Auto)]
internal readonly struct Crater
{
    /// <summary>Where it ends, in ways to the rim. What was thrown out thins with the third power of the way.</summary>
    public const double End = 2.75;

    // From where what was thrown out fades away, and up to where a crater clears away all that was there before it.
    private const double Fading = 1.5;
    private const double Clears = 0.95;

    /// <summary>From where on it clears nothing away.</summary>
    public const double ClearsTo = 1.6;

    // One of so many times the size of an older one begins to clear it, one as large does.
    private const double Partly = 0.6;

    // The rim of a young one turns within this share of the way to it, as Linné's does on photographs, that of the oldest within the other.
    private const double Sharpest = 0.015;
    private const double Softest = 0.3;

    // A rim is no sharper than so many steps of the grid, and a crater narrower than the first many isn't shown, from the second on in full.
    private const double RimSteps = 0.75;
    private const double Hidden = 3;
    private const double Shown = 6;

    // How steep the wall starts at the floor and ends at the rim, for a depth and a wall of 1.
    private const double Foot = 0.55;
    private const double Lip = 0.95;

    private readonly float _depth;
    private readonly float _rim;
    private readonly float _floor;
    private readonly float _peak;
    private readonly float _wide;
    private readonly float _soft;
    private readonly float _foot;

    /// <param name="at">Its middle, a unit direction.</param>
    /// <param name="kind">Its size's number (<see cref="CraterField"/>); a pinned one's is above all.</param>
    /// <param name="fresh">What it was like when it fell.</param>
    /// <param name="age">In millions of years.</param>
    /// <param name="wear">How it wears.</param>
    /// <param name="radius">The body's, in metres.</param>
    /// <param name="deep">How deep it is now, whatever its age; null for what its age leaves of it.</param>
    public Crater(double3 at, int kind, in Fresh fresh, double age, in CraterWear wear, double radius, double? deep = null)
    {
        (At, Kind, Width, Age) = (at, kind, (float)fresh.Width, (float)age);
        PerWay = 2 * radius / fresh.Width;
        Reach = End / PerWay;

        // Small impacts spread the ground as heat spreads: after 52 times the way squared over the width squared half the depth is left.
        var spread = wear.SpreadOf(fresh.Width) * age;
        var kept = 1 / (1 + (52 * spread / (fresh.Width * fresh.Width)));
        var filled = Math.Min(0.85, wear.BuriedAt(age) + (wear.FillOf(age) / (fresh.Depth * kept)));
        _depth = (float)(fresh.Depth * kept * (1 - filled));
        _rim = (float)(fresh.Rim * kept * (1 - (0.6 * filled)));
        _peak = (float)(fresh.Peak * kept * Math.Max(0, 1 - (3 * filled)));
        _floor = (float)(fresh.Floor + ((1 - fresh.Floor) * 0.6 * filled));
        _wide = (float)fresh.PeakWide;
        _soft = (float)Math.Clamp(4 * Math.Sqrt(spread) / fresh.Width, Sharpest, Softest);
        _foot = (float)(Foot * kept);
        if (deep is { } now)
        {
            var times = now / _depth;
            (_depth, _rim, _peak) = ((float)now, (float)(_rim * times), (float)(_peak * times));
        }
    }

    /// <summary>Its middle.</summary>
    public double3 At { get; }

    /// <summary>As far as it adds anything, as a chord.</summary>
    public double Reach { get; }

    /// <summary>What turns a chord into <c>x</c>.</summary>
    public double PerWay { get; }

    public int Kind { get; }

    /// <summary>From rim to rim, in metres.</summary>
    public float Width { get; }

    /// <summary>In millions of years.</summary>
    public float Age { get; }

    /// <summary>From the rim to the floor, in metres.</summary>
    public double Depth => _depth;

    /// <summary>The rim's height over the land, in metres.</summary>
    public double Rim => _rim;

    /// <summary>How much of a crater a grid shows, 0 to 1.</summary>
    /// <param name="width">In metres.</param>
    /// <param name="coarse">Between the grid's points, in metres; 0 for all of it.</param>
    public static double ShownOn(double width, double coarse) => coarse <= 0 ? 1 : Ease((width - (Hidden * coarse)) / ((Shown - Hidden) * coarse), out _);

    /// <summary>The narrowest a grid shows anything of, in metres.</summary>
    public static double NarrowestOn(double coarse) => Hidden * coarse;

    /// <summary>What it adds, in metres.</summary>
    /// <param name="x">0 at its middle, 1 at its rim.</param>
    /// <param name="coarse">As for <see cref="ShownOn"/>.</param>
    /// <param name="slope">How that changes with <paramref name="x"/>.</param>
    public double Rise(double x, double coarse, out double slope)
    {
        var soft = coarse <= 0 ? _soft : Math.Min(Softest, Math.Max(_soft, RimSteps * 2 * coarse / Width));
        if (Math.Abs(x - 1) >= soft)
        {
            return Sharp(x, out slope);
        }

        // Rounded: a cubic from the wall to the slope outside.
        var (inner, outer) = (Sharp(1 - soft, out var up), Sharp(1 + soft, out var down));
        var wide = 2 * soft;
        var t = (x - 1 + soft) / wide;
        var u = 1 - t;
        slope = (6 * t * u * (outer - inner) / wide) + (u * (1 - (3 * t)) * up) + (t * ((3 * t) - 2) * down);
        return (inner * (1 + (2 * t)) * u * u) + (outer * t * t * (3 - (2 * t))) + (up * wide * t * u * u) - (down * wide * t * t * u);
    }

    /// <summary>How much of what was there before it is gone, 0 to 1.</summary>
    /// <param name="x">As for <see cref="Rise"/>.</param>
    /// <param name="slope">How that changes.</param>
    public static double Cleared(double x, out double slope)
    {
        var left = Ease((x - Clears) / (ClearsTo - Clears), out slope);
        slope /= Clears - ClearsTo;
        return 1 - left;
    }

    /// <summary>The share of <see cref="Cleared"/> that counts for another one: none for a younger or a much larger one, on whose wall this one lies.</summary>
    public double Over(in Crater other) => Age >= other.Age || Width <= Partly * other.Width ? 0 : Width >= other.Width ? 1 : Ease(((Width / (double)other.Width) - Partly) / (1 - Partly), out _);

    /// <summary>Bounds on what it adds between two distances from its middle.</summary>
    /// <param name="near">The nearer, as for <see cref="Rise"/>.</param>
    /// <param name="far">The farther.</param>
    /// <param name="coarse">The coarsest grid they have to hold for: <see cref="ShownOn"/>.</param>
    public (double Low, double High) Range(double near, double far, double coarse)
    {
        if (near >= End)
        {
            return (0, 0);
        }

        var soft = coarse <= 0 ? _soft : Math.Min(Softest, Math.Max(_soft, RimSteps * 2 * coarse / Width));
        var (low, high) = (double.PositiveInfinity, double.NegativeInfinity);
        if (near < 1 + soft && far > 1 - soft)
        {
            // On the rounded rim it lies between what is on either side and its crest.
            var (inner, outer) = (Sharp(1 - soft, out var up), Sharp(1 + soft, out var down));
            (low, high) = (Math.Min(inner, outer), _rim);
            if (soft <= _soft)
            {
                // Every grid shows the same one: no farther from its middle there than the cubic climbs.
                var (from, to) = (Math.Max(near, 1 - soft), Math.Min(far, 1 + soft));
                var (middle, off) = (Rise((from + to) / 2, 0, out _), ((0.75 * Math.Abs(outer - inner) / soft) + Math.Abs(up) + Math.Abs(down)) * (to - from) / 2);
                (low, high) = (Math.Max(low, middle - off), Math.Min(high, middle + off));
            }
        }

        if (far > 1 + soft)
        {
            // It falls all the way out.
            low = Math.Min(low, far >= End ? 0 : Sharp(far, out _));
            high = Math.Max(high, Sharp(Math.Max(1 + soft, near), out _));
        }

        if (near < 1 - soft)
        {
            // It rises all the way in, but for the peak, which falls from its middle.
            far = Math.Min(far, 1 - soft);
            low = Math.Min(low, Bowl(near) + PeakAt(far));
            high = Math.Max(high, Math.Max(Bowl(far), Bowl(Math.Min(far, _wide)) + PeakAt(near)));
        }

        return (low, high);
    }

    /// <summary>0 at 0 and below, 1 at 1 and above, and smooth between.</summary>
    internal static double Ease(double t, out double slope)
    {
        if (t is <= 0 or >= 1)
        {
            slope = 0;
            return t <= 0 ? 0 : 1;
        }

        slope = 6 * t * (1 - t);
        return t * t * (3 - (2 * t));
    }

    // Its floor and wall without the peak, up to the rim.
    private double Bowl(double x)
    {
        var t = Math.Max(0, (x - _floor) / (1 - (double)_floor));
        return (double)_rim - _depth + (_depth * t * (_foot + (t * (3 - (2 * _foot) - Lip + (t * (_foot + Lip - 2))))));
    }

    // How high the peak stands over the floor.
    private double PeakAt(double x)
    {
        var m = x < _wide ? 1 - (x * x / ((double)_wide * _wide)) : 0;
        return _peak * m * m;
    }

    private double Sharp(double x, out double slope)
    {
        if (x > 1)
        {
            var fade = 1 - Ease((x - Fading) / (End - Fading), out var fades);
            var thin = 1 / (x * x * x);
            slope = -_rim * thin * ((3 * fade / x) + (fades / (End - Fading)));
            return _rim * thin * fade;
        }

        var height = (double)_rim - _depth;
        slope = 0;
        var wall = 1 - (double)_floor;
        var t = (x - _floor) / wall;
        if (t > 0)
        {
            var (second, third) = (3 - (2 * _foot) - Lip, _foot + Lip - 2);
            height += _depth * t * (_foot + (t * (second + (t * third))));
            slope = _depth * (_foot + (t * ((2 * second) + (3 * third * t)))) / wall;
        }

        if (x < _wide)
        {
            var q = x / _wide;
            var m = 1 - (q * q);
            height += _peak * m * m;
            slope -= 4 * _peak * q * m / _wide;
        }

        return height;
    }

    /// <summary>What a crater of a size is like on its first day. Ways are shares of that to the rim, the rest is in metres.</summary>
    [StructLayout(LayoutKind.Auto)]
    public readonly record struct Fresh(double Width, double Depth, double Rim, double Floor, double Peak, double PeakWide)
    {
        /// <summary>What lies between two of them.</summary>
        public static Fresh Between(in Fresh a, in Fresh b, double part) => new(
            Mix(a.Width, b.Width, part), Mix(a.Depth, b.Depth, part), Mix(a.Rim, b.Rim, part),
            Mix(a.Floor, b.Floor, part), Mix(a.Peak, b.Peak, part), Mix(a.PeakWide, b.PeakWide, part));

        private static double Mix(double a, double b, double part) => a + ((b - a) * part);
    }
}
