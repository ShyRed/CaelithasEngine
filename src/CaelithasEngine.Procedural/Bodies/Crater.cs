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

    // Terraces: how far blocks lie up or down along them, in steps, and how much of that goes with the rim's long bays and how much with the short
    // waves: mostly with the bays, else they wind like worms and don't run along the rim. How far the rim runs in and out, in ways to it.
    // The floor's hummocks, of the depth.
    private const double Block = 1.6;
    private const double Along = 0.6;
    private const double Across = 0.35;
    private const double Bay = 0.1;
    private const double Hummock = 0.04;

    // How far a face at the rim is taller than one at the floor, and how the stretches lie that have terraces at all.
    private const double Taller = 0.35;
    private const double HalfHave = 0.6;
    private const double Stretch = 1.1;

    // The peaks: a massif, highest in the middle, that the lower of two noises cuts into crests. How high over one round peak, how much is held up in
    // the middle and pressed down at the foot, how far the noises go, how softly a hill begins, and how round a crest is.
    private const double Massif = 1.6;
    private const double Held = 0.95;
    private const double Pressed = 0.2;
    private const double Craggy = 1.2;
    private const double HillFoot = 0.12;
    private const double Crest = 0.004;
    private const double MostNoise = GradientNoise.MaxValue;

    // How rough the wall is where most blocks lie, how that varies along it, and the peaks: their ridges' heights for a width of 1.
    private const double RoughWall = 0.12;
    private const double Bare = 0.75;
    private const double Patchy = 0.9;
    private const double RoughPeak = 0.24;
    private const double RoughBeyond = 0.06;
    private const double RoughFloor = 0.05;
    private const double RoughPatch = 0.09;

    // No less than any of these, and than the wall's where most lie on it.
    private const double MostRough = 0.25;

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
    private readonly float _rough;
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
        _rough = (float)(wear.Roughness * fresh.Rough * kept * Math.Max(0, 1 - (1.4 * filled)));
        if (deep is { } now)
        {
            var times = now / _depth;
            (_depth, _rim, _peak) = ((float)now, (float)(_rim * times), (float)(_peak * times));

            // Blocks no higher for its depth than in one that nobody asked to be shallow; a deeper one gets no rougher.
            _rough *= (float)Math.Min(1, times);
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
    public double BrokenOn(double coarse) => _broken <= 0 ? 0 : _broken * ShownOn(StepWide, coarse);

    // From one step of the wall to the next, in metres: the wall goes from the floor to the rim, half of the crater's width less the floor's.
    private double StepWide => 0.5 * Width * (1 - _floor) / _steps;

    // How much of a step is its face: half of it, and up to all of it on a grid that can't hold so narrow a one. It gets rounder before it goes.
    private double FaceOn(double coarse) => 1 - (0.5 * ShownOn(0.5 * StepWide, coarse));

    /// <summary>What it adds with terraces, bays in its rim and a group of peaks, in metres.</summary>
    /// <param name="x">As for <see cref="Rise(double, double, out double)"/>.</param>
    /// <param name="coarse">As for <see cref="ShownOn"/>.</param>
    /// <param name="broken">From <see cref="BrokenOn"/>.</param>
    /// <param name="bay">A noise that changes over half the way to the rim.</param>
    /// <param name="block">One that changes over a fifth of it.</param>
    /// <param name="crag">One that changes over a seventh of it, asked for only where <see cref="HasPeaksAt"/> says so, less of it the coarser the grid.</param>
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

    /// <summary>Whether blocks and hummocks lie in it.</summary>
    public bool IsRough => _rough > 0;

    /// <summary>The roughest a place in it can be, of <see cref="CraterRoughness"/>'s heights.</summary>
    public double Roughest => _rough * MostRough;

    /// <summary>The same on its first day.</summary>
    /// <param name="fresh">What it is like then.</param>
    /// <param name="wear">How it wears.</param>
    public static double RoughestOf(in Fresh fresh, in CraterWear wear) => wear.Roughness * fresh.Rough * MostRough;

    /// <summary>How much <see cref="RoughAt"/> changes at most within so far a way and so much change of its noises.</summary>
    /// <param name="from">The nearest place to its middle.</param>
    /// <param name="way">How far <c>x</c> changes.</param>
    /// <param name="bay">How far <c>bay</c>.</param>
    /// <param name="block">How far <c>block</c>.</param>
    /// <param name="crag">How far <c>crag</c>.</param>
    public double RoughChange(double from, double way, double bay, double block, double crag)
    {
        // The steepest there is where the wall ends at the rim, and on a peak's foot.
        var isPeak = HasPeaksAt(from);
        var steepest = isPeak ? RoughPeak / 0.35 * 16 / _wide : 1.5 * RoughWall * (Bare + (Patchy * MostNoise)) / 0.06;
        return 1.2 * _rough * ((steepest * (way + (0.2 * bay))) + (block * ((RoughWall * Patchy) + (3.3 * RoughPatch) + (isPeak ? 1.1 : 0))) + (isPeak ? 1.4 * crag : 0));
    }

    /// <summary>How rough a place is: most on the peaks, then on the wall, less beyond the rim and in patches on the floor.</summary>
    /// <param name="x">As for <see cref="Rise(double, double, out double)"/>.</param>
    /// <param name="broken">From <see cref="BrokenOn"/>.</param>
    /// <param name="bay">As for the other <c>Rise</c>.</param>
    /// <param name="block">As for the other <c>Rise</c>.</param>
    /// <param name="crag">As for the other <c>Rise</c>.</param>
    /// <param name="melted">As for the other <c>Rise</c>.</param>
    /// <param name="slope">How that changes with <paramref name="x"/>.</param>
    /// <param name="byBay">How with <paramref name="bay"/>.</param>
    /// <param name="byBlock">How with <paramref name="block"/>.</param>
    /// <param name="byCrag">How with <paramref name="crag"/>.</param>
    public double RoughAt(double x, double broken, double bay, double block, double crag, double melted, out double slope, out double byBay, out double byBlock, out double byCrag)
    {
        var near = 1 - Ease((x - 1.2) / (BrokenTo - 1.2), out var fades);
        var bends = Bay * broken * bay;
        var at = x * (1 + (bends * near));

        // The wall from its foot to the rim, the ground beyond, and the floor.
        var (begins, beginning) = (Ease((at - _floor + 0.06) / 0.14, out var b), b / 0.14);
        var (ends, ending) = (Ease((at - 0.97) / 0.06, out var e), e / 0.06);
        var (thins, thinning) = (Ease((at - 1) / 0.45, out var f), f / 0.45);
        var (leaves, leaving) = (Ease((at - _floor + 0.03) / 0.1, out var l), l / 0.1);
        var (patch, patching) = (Ease(0.35 + (2.2 * block), out var p), 2.2 * p);
        var (stands, standing) = block > -Bare / Patchy ? (Bare + (Patchy * block), Patchy) : (0, 0.0);
        var (wall, beyond, floor) = (RoughWall * stands, RoughBeyond, RoughFloor + (RoughPatch * patch));
        var rough = (wall * begins * (1 - ends)) + (beyond * ends * (1 - thins)) + (floor * (1 - leaves));
        var along = (wall * ((beginning * (1 - ends)) - (begins * ending))) + (beyond * ((ending * (1 - thins)) - (ends * thinning))) - (floor * leaving);
        byBlock = (RoughWall * standing * begins * (1 - ends)) + (RoughPatch * patching * (1 - leaves));
        byCrag = 0;
        if (at < _wide)
        {
            var q = at / _wide;
            var peak = PeaksAt(1 - (q * q), broken, crag, block, melted * Craggy * Craggy, out var byM, out var byOne, out var byTwo);

            // They take the floor's place and don't add to it: so nothing is ever rougher than the roughest of all parts.
            var (share, more) = (peak / (peak + 0.35), RoughPeak - rough);
            var grows = more * 0.35 / ((peak + 0.35) * (peak + 0.35));
            rough += more * share;
            along = (along * (1 - share)) - (grows * byM * 2 * q / _wide);
            byCrag = _rough * grows * byOne;
            byBlock = (byBlock * (1 - share)) + (grows * byTwo);
        }

        slope = _rough * along * (1 + (bends * (near - (x * fades / (BrokenTo - 1.2)))));
        byBay = _rough * along * Bay * broken * x * near;
        byBlock *= _rough;
        return _rough * rough;
    }

    /// <summary>Whether the noise that shifts its blocks counts at a place: on the floor, the wall and the rim's rounding, bays counted.</summary>
    /// <param name="x">As for <see cref="Rise(double, double, out double)"/>.</param>
    /// <param name="coarse">As for <see cref="ShownOn"/>.</param>
    public bool HasBlocksAt(double x, double coarse)
    {
        var soft = coarse <= 0 ? _soft : Math.Min(Softest, Math.Max(_soft, RimSteps * 2 * coarse / Width));
        return x * (1 - (Bay * MostNoise)) < 1 + Math.Max(soft, 0.03);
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
    /// <param name="near">The nearer, 0 at its middle, 1 at its rim.</param>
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

    /// <summary>Whether it has terraces anywhere.</summary>
    public bool IsBroken => _broken > 0;

    /// <summary>The same with its terraces, bays and peaks, from how far their noises may go there.</summary>
    /// <param name="near">As for the other.</param>
    /// <param name="far">As for the other.</param>
    /// <param name="coarse">The coarsest grid it has to hold for: <see cref="ShownOn"/>.</param>
    /// <param name="bay">The least and the most of <c>bay</c>.</param>
    /// <param name="block">Of <c>block</c>.</param>
    /// <param name="crag">Of <c>crag</c>.</param>
    public (double Low, double High) Range(double near, double far, double coarse, (double Low, double High) bay, (double Low, double High) block, (double Low, double High) crag)
    {
        // Where the bays put it: all of them inside, less from 1.2 on, and less on a grid that shows less of them.
        var (first, last) = (near, far);
        var shown = BrokenOn(coarse);
        var (fades, stays) = (1 - Ease((far - 1.2) / (BrokenTo - 1.2), out _), 1 - Ease((near - 1.2) / (BrokenTo - 1.2), out _));
        var (least, most) = Times((Bay * shown * fades, Bay * _broken * stays), bay);
        (near, far) = (near * (1 + least), far * (1 + most));

        // Within a rounded rim it lies between what is on either side and its crest.
        var soft = coarse <= 0 ? _soft : Math.Min(Softest, Math.Max(_soft, RimSteps * 2 * coarse / Width));
        var isRim = near < 1 + soft && far > 1 - soft;
        (near, far) = isRim ? (Math.Min(near, 1 - soft), Math.Max(far, 1 + soft)) : (near, far);
        var (low, high) = (double.PositiveInfinity, isRim ? _rim : double.NegativeInfinity);
        if (far > 1)
        {
            var (inner, outer) = (Sharp(Math.Max(1, near), out _), far >= End ? 0 : Sharp(far, out _));
            (low, high) = (Math.Min(low, Math.Min(inner, outer)), Math.Max(high, inner));
        }

        if (near < 1)
        {
            var (inner, outer) = Wall(near, Math.Min(1, far), coarse, bay, block, crag);
            (low, high) = (Math.Min(low, inner), Math.Max(high, outer));
        }

        // A rim's rounding is hundreds of metres wide on a large one, and as high as that is steep. A small Node on it takes the height in its middle and
        // what it can climb from there, where every grid shows the same.
        if (isRim && last <= 1.2 && far <= 1.2 && soft <= _soft && shown >= _broken && FaceOn(coarse) <= 0.5)
        {
            var off = Climb(near, (last - first) / 2, (bay.High - bay.Low) / 2, (block.High - block.Low) / 2);
            var middle = Rise((first + last) / 2, 0, _broken, (bay.Low + bay.High) / 2, (block.Low + block.High) / 2, 0, 0, out _, out _, out _, out _);
            (low, high) = (Math.Max(low, middle - off), Math.Min(high, middle + off));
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

    // How far it can rise or fall from a place on the wall or the rim within so far a way and so much change of its noises.
    private double Climb(double near, double way, double bay, double block)
    {
        var wall = 1 - (double)_floor;
        var t = (near - _floor) / wall;
        if (t < 0.5)
        {
            // Hummocks and peaks begin.
            return double.PositiveInfinity;
        }

        // The steepest face: 1.5 of its mean over half a step, taller at the rim, and what the shifts squeeze it by, less the nearer the rim. Then the
        // rounding, which is no steeper than one and a half times its mean and both its ends.
        var shift = ShiftAt(t);
        var face = 3 * (1 + Taller);
        var steep = _depth / wall * face * (1 + (Block * 32 * (1 - t) * MostNoise / _steps));
        var outer = Sharp(1 + _soft, out var down);
        var along = (0.75 * Math.Max((_rim - outer) / _soft, steep)) + steep + Math.Abs(down);
        var level = Math.Max(1 - PlainAt(t), 1 - TallAt((_steps * t) - (shift * MostNoise), 0.5));
        return 1.1 * ((along * way * (1 + (Bay * MostNoise)))
            + (bay * ((along * Bay * (1 + _soft + way)) + (_depth * ((face * shift * Along / _steps) + (1.5 * Stretch * level)))))
            + (block * _depth * face * shift * Across / _steps));
    }

    // What Broken gives between two places inside the rim at least and at most. All its parts rise with what they are made of, so their ends do.
    private (double Low, double High) Wall(double near, double far, double coarse, (double Low, double High) bay, (double Low, double High) block, (double Low, double High) crag)
    {
        var wall = 1 - (double)_floor;
        var (t0, t1) = (Math.Clamp((near - _floor) / wall, 0, 1), Math.Clamp((far - _floor) / wall, 0, 1));
        var (shown, wide) = (BrokenOn(coarse), FaceOn(coarse));
        var (low, high) = ((double)_rim - _depth, (double)_rim - _depth);
        var (even, uneven) = (1 - Ease((far - _floor) / (0.4 * wall), out _), 1 - Ease((near - _floor) / (0.4 * wall), out _));
        var (hollow, hump) = Times((_depth * Hummock * shown * even, _depth * Hummock * _broken * uneven), block);
        low += hollow;

        // Blocks shift most in the middle of the wall.
        var (s0, s1) = (ShiftAt(t0), ShiftAt(t1));
        var (least, most) = (Math.Min(s0, s1), t0 < 0.5 && t1 > 0.5 ? Block : Math.Max(s0, s1));
        var (back, forth) = Times((least, most), ((Across * block.Low) + (Along * bay.Low), (Across * block.High) + (Along * bay.High)));
        var (down, up) = (TallAt((_steps * t0) + back, 0.5), TallAt((_steps * t1) + forth, wide));
        var (p0, p1) = (shown * Ease(HalfHave + (Stretch * bay.Low), out _), _broken * Ease(HalfHave + (Stretch * bay.High), out _));
        var (plain, steep) = (PlainAt(t0), PlainAt(t1));
        low += _depth * Math.Min(plain + (p0 * (down - plain)), plain + (p1 * (down - plain)));
        high += _depth * Math.Max(steep + (p0 * (up - steep)), steep + (p1 * (up - steep)));

        // Humps lie on the floor and the lowest part of the wall, far below the rim.
        high = Math.Max(high, Math.Min(high + hump, _rim));
        if (near < _wide)
        {
            var (q0, q1) = (near / _wide, Math.Min(1, far / _wide));
            var (m0, m1) = (1 - (q0 * q0), 1 - (q1 * q1));
            var isWhole = ShownOn(0.5 * Width / CraterGround.Crags, coarse) >= 1 && shown >= _broken;
            var craggiest = isWhole ? crag.High : MostNoise;
            var tallest = Math.Max(PeaksAt(m0, _broken, craggiest, block.High, 0, out _, out _, out _), PeaksAt(m0, shown, craggiest, block.High, 0, out _, out _, out _));
            low += isWhole ? _peak * PeaksAt(m1, _broken, crag.Low, block.Low, 0, out _, out _, out _) : 0;

            // It stands on the floor, which goes on beyond it.
            high = Math.Max(high, _rim - _depth + hump + (_peak * tallest));
        }

        return (low, high);
    }

    // The least and the most of a product whose first factor is never below 0.
    private static (double Low, double High) Times((double Low, double High) times, (double Low, double High) of) =>
        (Math.Min(times.Low * of.Low, times.High * of.Low), Math.Max(times.Low * of.High, times.High * of.High));

    // How far blocks shift on the way up the wall, in steps.
    private static double ShiftAt(double t) => Block * 16 * t * t * (1 - t) * (1 - t);

    // The smooth wall's height, 0 to 1.
    private double PlainAt(double t) => t * (_foot + (t * (3 - (2 * _foot) - Lip + (t * (_foot + Lip - 2)))));

    // The terraces' height, 0 to 1, so many steps up.
    private double TallAt(double steps, double face)
    {
        steps = Math.Clamp(steps, 0, _steps);
        var step = Math.Floor(steps);
        var stairs = (step + Ease((steps - step - 1 + face) / face, out _)) / _steps;
        return stairs * (1 - Taller + (Taller * stairs));
    }

    // How high the peaks stand, against the highest of a round one, by how near to the middle and by their noises; and how that changes.
    private double PeaksAt(double m, double broken, double crag, double block, double round, out double byM, out double byCrag, out double byBlock)
    {
        // Where only one noise counts, ridges close into rings around nothing.
        var lower = Lower(Craggy * crag, block, Crest + round, out var byOne);
        var v = (Held * m * m) - Pressed + lower;
        (byM, byCrag, byBlock) = (2 * m * (1 - broken), 0, 0);
        if (v <= 0)
        {
            return m * m * (1 - broken);
        }

        var ends = Ease(3 * m, out var ending);
        var hill = v * v / (v + HillFoot);
        var steeper = broken * Massif * ends * v * (v + (2 * HillFoot)) / ((v + HillFoot) * (v + HillFoot));
        byM += (steeper * 2 * Held * m) + (broken * Massif * hill * 3 * ending);
        (byCrag, byBlock) = (steeper * byOne * Craggy, steeper * (1 - byOne));
        return (m * m * (1 - broken)) + (broken * Massif * hill * ends);
    }

    // The lower of two, rounded where they cross, and how it goes with the first; with the second goes the rest.
    private static double Lower(double one, double two, double round, out double byOne)
    {
        var apart = one - two;
        var size = Math.Sqrt((apart * apart) + round);
        byOne = 0.5 * (1 - (apart / size));
        return 0.5 * (one + two - size);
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
            // Never past the floor or the rim: each step begins and ends level, so nothing creases there.
            var bend = (Across * block) + (Along * bay);
            var u = Math.Clamp((_steps * t) + (shift * bend), 0, _steps);
            var step = Math.Floor(u);
            var face = Ease((u - step - 1 + wide) / wide, out var rises);
            var stairs = (step + face) / _steps;
            var tall = stairs * (1 - Taller + (Taller * stairs));
            var grows = rises / wide * (1 - Taller + (2 * Taller * stairs));
            var have = Ease(HalfHave + (Stretch * bay), out var ending);
            var part = broken * have;
            height += _depth * (plain + (part * (tall - plain)));
            slope += _depth / wall * (steep + (part * ((grows * (1 + (Block * 32 * t * rest * (1 - (2 * t)) * bend / _steps))) - steep)));
            byBlock += _depth * part * grows * shift * Across / _steps;
            byBay += _depth * part * grows * shift * Along / _steps;
            byBay += _depth * broken * (tall - plain) * ending * Stretch;
        }

        if (x < _wide)
        {
            var q = x / _wide;
            var m = 1 - (q * q);

            height += _peak * PeaksAt(m, broken, crag, block, melted * Craggy * Craggy, out var byM, out var byOne, out var byTwo);
            slope -= 2 * _peak * q * byM / _wide;
            byCrag = _peak * byOne;
            byBlock += _peak * byTwo;
        }

        return height;
    }

    // Its floor and wall without the peak, up to the rim.
    private double Bowl(double x) => (double)_rim - _depth + (_depth * PlainAt(Math.Max(0, (x - _floor) / (1 - (double)_floor))));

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
    public readonly record struct Fresh(double Width, double Depth, double Rim, double Floor, double Peak, double PeakWide, double Steps = 1, double Broken = 0, double Rough = 0)
    {
        /// <summary>What lies between two of them.</summary>
        public static Fresh Between(in Fresh a, in Fresh b, double part) => new(
            Mix(a.Width, b.Width, part), Mix(a.Depth, b.Depth, part), Mix(a.Rim, b.Rim, part),
            Mix(a.Floor, b.Floor, part), Mix(a.Peak, b.Peak, part), Mix(a.PeakWide, b.PeakWide, part),
            Mix(a.Steps, b.Steps, part), Mix(a.Broken, b.Broken, part), Mix(a.Rough, b.Rough, part));

        private static double Mix(double a, double b, double part) => a + ((b - a) * part);
    }
}
