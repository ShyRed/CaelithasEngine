using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;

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

    // Terraces: how far blocks lie up or down along them, in steps, and how far the rim runs in and out, in ways
    // to it. The floor's hummocks, of the depth, and how high the highest of a group of peaks stands against one alone.
    private const double Block = 1.6;
    private const double Bay = 0.1;
    private const double Hummock = 0.04;

    // How far a face at the rim is taller than one at the floor, and how the stretches lie that have terraces at all.
    private const double Taller = 0.35;
    private const double HalfHave = 0.6;
    private const double Stretch = 1.1;
    private const double Lowest = 0.1;
    private const double Lumps = 1.3;
    private const double Crest = 0.004;
    private const double MostNoise = GradientNoise.MaxValue;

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
    private readonly float _broken;
    private readonly int _steps;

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
        _steps = (int)(fresh.Steps + 0.5);
        _broken = (float)(fresh.Broken * kept * Math.Max(0, 1 - (1.4 * filled)));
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

    /// <summary>How much of its terraces a grid shows, 0 for none: the wall over their number, or as good as none of them would be seen.</summary>
    /// <param name="coarse">As for <see cref="ShownOn"/>.</param>
    public double BrokenOn(double coarse) => _broken <= 0 ? 0 : _broken * ShownOn(Width * (1 - _floor) / _steps, coarse);

    // How much of a step is its face: half of it, and up to all of it on a grid that can't hold so narrow a one. It gets rounder before it goes.
    private double FaceOn(double coarse) => 1 - (0.5 * ShownOn(0.35 * Width * (1 - _floor) / _steps, coarse));

    /// <summary>What it adds with terraces, bays in its rim and a group of peaks, in metres.</summary>
    /// <param name="x">As for <see cref="Rise(double, double, out double)"/>.</param>
    /// <param name="coarse">As for <see cref="ShownOn"/>.</param>
    /// <param name="broken">From <see cref="BrokenOn"/>.</param>
    /// <param name="bay">A noise that changes over half the way to the rim.</param>
    /// <param name="block">One that changes over a fifth of it.</param>
    /// <param name="crag">One that changes over a tenth of it, asked for only where <see cref="HasPeaksAt"/> says so, less of it the coarser the grid.</param>
    /// <param name="melted">What stands for the rest of it there: its usual size, squared.</param>
    /// <param name="slope">How that changes with <paramref name="x"/>.</param>
    /// <param name="byBay">How with <paramref name="bay"/>.</param>
    /// <param name="byBlock">How with <paramref name="block"/>.</param>
    /// <param name="byCrag">How with <paramref name="crag"/>.</param>
    public double Rise(double x, double coarse, double broken, double bay, double block, double crag, double melted, out double slope, out double byBay, out double byBlock, out double byCrag)
    {
        // Further in or out than it is, less so where what was thrown out lies.
        var near = 1 - Ease((x - 1.2) / (BrokenTo - 1.2), out var fades);
        var bends = Bay * broken * bay;
        var at = x * (1 + (bends * near));
        var soft = coarse <= 0 ? _soft : Math.Min(Softest, Math.Max(_soft, RimSteps * 2 * coarse / Width));
        double height, along;
        byCrag = 0;
        var face = FaceOn(coarse);
        if (Math.Abs(at - 1) >= soft)
        {
            height = Broken(at, broken, face, bay, block, crag, melted, out along, out byBlock, out byBay, out byCrag);
        }
        else
        {
            var (inner, outer) = (Broken(1 - soft, broken, face, bay, block, 0, 0, out var up, out var innerBy, out var innerByBay, out _), Sharp(1 + soft, out var down));
            var wide = 2 * soft;
            var t = (at - 1 + soft) / wide;
            var u = 1 - t;
            along = (6 * t * u * (outer - inner) / wide) + (u * (1 - (3 * t)) * up) + (t * ((3 * t) - 2) * down);
            (byBlock, byBay) = (innerBy * (1 + (2 * t)) * u * u, innerByBay * (1 + (2 * t)) * u * u);
            height = (inner * (1 + (2 * t)) * u * u) + (outer * t * t * (3 - (2 * t))) + (up * wide * t * u * u) - (down * wide * t * t * u);
        }

        slope = along * (1 + (bends * (near - (x * fades / (BrokenTo - 1.2)))));
        byBay += along * Bay * broken * x * near;
        return height;
    }

    /// <summary>Whether its peaks may stand at a place, bays counted.</summary>
    public bool HasPeaksAt(double x) => x * (1 - (Bay * MostNoise)) < _wide;

    /// <summary>From where on it is smooth and round.</summary>
    public const double BrokenTo = 1.8;

    /// <summary>How much of what was there before it is gone, 0 to 1.</summary>
    /// <param name="x">As for <see cref="Rise(double, double, out double)"/>.</param>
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
    public (double Low, double High) Range(double near, double far)
    {
        if (near >= End)
        {
            return (0, 0);
        }

        // Bays bring other parts of it here, and blocks lie up or down by so much of the depth, never under its floor's hollows or over its rim.
        var isBroken = _broken > 0 && near < BrokenTo;
        if (isBroken)
        {
            (near, far) = (near * (1 - (Bay * MostNoise)), far * (1 + (Bay * MostNoise)));
        }

        // It rises from its floor to its rim and falls from there on, but for the peak in the middle.
        var (first, last) = (Rise(near, 0, out _), far >= End ? 0 : Rise(far, 0, out _));
        var (low, high) = (Math.Min(first, last), near <= 1 + Softest && far >= 1 - Softest ? _rim : Math.Max(first, last));
        if (near < _wide)
        {
            low = _rim - _depth;
            high = Math.Max(high, low + (isBroken ? (Lowest + Lumps) * _peak : _peak));
        }

        if (isBroken && near < 1)
        {
            var off = _broken * _depth * (((0.5 + (Block * MostNoise)) / _steps) + 0.15);
            (low, high) = (Math.Max(low - off, _rim - (_depth * (1 + (Hummock * MostNoise)))), Math.Max(high, Math.Min(high + off, _rim)));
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

    // As Sharp, with terraces on the wall, hummocks on the floor and peaks of unlike height.
    private double Broken(double x, double broken, double wide, double bay, double block, double crag, double melted, out double slope, out double byBlock, out double byBay, out double byCrag)
    {
        (byBlock, byBay, byCrag) = (0, 0, 0);
        if (x > 1)
        {
            return Sharp(x, out slope);
        }

        var height = (double)_rim - _depth;
        slope = 0;
        var wall = 1 - (double)_floor;
        var t = (x - _floor) / wall;
        var level = 1 - Ease(t / 0.4, out var ends);
        height += _depth * Hummock * broken * block * level;
        slope -= _depth * Hummock * broken * block * ends / (0.4 * wall);
        byBlock += _depth * Hummock * broken * level;
        if (t > 0)
        {
            var (second, third) = (3 - (2 * _foot) - Lip, _foot + Lip - 2);
            var plain = t * (_foot + (t * (second + (t * third))));
            var steep = _foot + (t * ((2 * second) + (3 * third * t)));

            // Each step is a tread and then a face. Along the wall they shift, most in its middle, so that they are blocks and no rings, and
            // some stretches have none.
            var rest = 1 - t;
            var shift = Block * 16 * t * t * rest * rest;
            var u = (_steps * t) + (shift * block);
            var step = Math.Floor(u);
            var face = Ease((u - step - 1 + wide) / wide, out var rises);
            var stairs = (step + face) / _steps;
            var tall = stairs * (1 - Taller + (Taller * stairs));
            var grows = rises / wide * (1 - Taller + (2 * Taller * stairs));
            var have = Ease(HalfHave + (Stretch * bay), out var ending);
            var part = broken * have;
            height += _depth * (plain + (part * (tall - plain)));
            slope += _depth / wall * (steep + (part * ((grows * (1 + (Block * 32 * t * rest * (1 - (2 * t)) * block / _steps))) - steep)));
            byBlock += _depth * part * grows * shift / _steps;
            byBay += _depth * broken * (tall - plain) * ending * Stretch;
        }

        if (x < _wide)
        {
            var q = x / _wide;
            var m = 1 - (q * q);

            // Ridges where the noise passes 0, with tops as round as a crest: hills beside each other and not one cone.
            var size = Math.Sqrt((crag * crag) + Crest + melted);
            var times = 1 + (broken * (Lowest + (Lumps * Math.Max(0, 1 - (2 * size))) - 1));
            height += _peak * m * m * times;
            slope -= 4 * _peak * q * m * times / _wide;
            byCrag = size < 0.5 ? -2 * _peak * m * m * broken * Lumps * crag / size : 0;
        }

        return height;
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
    public readonly record struct Fresh(double Width, double Depth, double Rim, double Floor, double Peak, double PeakWide, double Steps = 1, double Broken = 0)
    {
        /// <summary>What lies between two of them.</summary>
        public static Fresh Between(in Fresh a, in Fresh b, double part) => new(
            Mix(a.Width, b.Width, part), Mix(a.Depth, b.Depth, part), Mix(a.Rim, b.Rim, part),
            Mix(a.Floor, b.Floor, part), Mix(a.Peak, b.Peak, part), Mix(a.PeakWide, b.PeakWide, part),
            Mix(a.Steps, b.Steps, part), Mix(a.Broken, b.Broken, part));

        private static double Mix(double a, double b, double part) => a + ((b - a) * part);
    }
}
