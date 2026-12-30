using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How fast craters wear down on a body.</summary>
/// <param name="Times">Times the usual.</param>
/// <param name="Air">How much of what thin air carries there is, 0 to 1.</param>
/// <param name="Roughness">How rough large ones are to begin with, times the Moon's.</param>
[Deterministic]
internal readonly record struct CraterWear(double Times, double Air, double Roughness)
{
    // Millions of years ago when a young planet's air stopped filling craters fast.
    private const double Calm = 3_500;

    /// <summary>Square metres in a million years by which small impacts spread the ground. Small craters live longer than one number for all
    /// would let them (docs/research/craters.md).</summary>
    /// <param name="width">The crater's, in metres.</param>
    public double SpreadOf(double width) => Times * Math.Min(5.5, 3.6 * DetMath.Pow(width / 1_000, 0.87));

    /// <summary>How much of one's depth is filled with what later ones threw out, 0 to 1. Nearly all of them fell early, so it is the oldest
    /// that lie flat and low, however wide.</summary>
    public double BuriedAt(double age) => Math.Min(0.7, Times * 0.5 * CraterField.Fallen(age) / 75);

    /// <summary>Metres of dust that lie in one of an age, in millions of years.</summary>
    public double FillOf(double age) => Times * Air * ((0.01 * age) + (2.5 * Math.Max(0, age - Calm)));

    public static CraterWear Of(in BodyNature nature, in CraterShape shape) =>
        new(shape.Wear, Math.Min(1, nature.Pressure / 0.006), shape.Roughness);
}

/// <summary>What decides a body's craters.</summary>
/// <param name="Age">Of its ground, in millions of years; 0 for pinned ones alone.</param>
/// <param name="Shape">As asked for.</param>
/// <param name="Pins">All of the body's; only craters count here.</param>
/// <param name="Wear">How they wear.</param>
/// <param name="Radius">The body's, in metres.</param>
/// <param name="Gravity">On its ground, in m/s².</param>
/// <param name="Smallest">In metres.</param>
/// <param name="Largest">In metres.</param>
[Deterministic]
internal readonly record struct CraterParameters(double Age, CraterShape Shape, LandformPins Pins, CraterWear Wear, double Radius, double Gravity, double Smallest, double Largest);

/// <summary>All craters of a body, from the widest basin to bowls some 25 m wide: how many there are, where each lies, how old and how wide it is.</summary>
/// <remarks>
/// <para>
/// There are billions, so none is listed. Those between a width and its double are of one kind, and lie in cubes of space around the sphere: points
/// of a thin shell, thrown onto it. A cube's own number says what is in it. So there are no faces, no poles and no seams, and any part of
/// the body can be asked for by itself.
/// </para>
/// <para>
/// <b>Every one that could ever have fallen has its own number, width and age.</b> It is there if the ground is older than it and it hasn't worn
/// away yet. So older ground has the same craters and more of them. How long one lasts is what keeps old ground from
/// getting ever fuller: the counts on the Moon stop at 2 to 5% of the closest packing there could be. The rate and the ages are the Moon's, for every body.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class CraterField
{
    /// <summary>The widest a crater may be, of the body's radius.</summary>
    public const double MostShare = 0.3;

    /// <summary>The oldest ground, in millions of years.</summary>
    public const double Oldest = 4_200;

    /// <summary>The kind of pinned ones: always looked at one by one.</summary>
    public const int Pinned = int.MaxValue;

    // In each kind's tables.
    private const int Steps = 32;
    private const int AgeSteps = 128;

    // No cube holds more; there are 3 to 8 in one.
    private const int MostInCube = 64;

    // log10 of how many there are over a width a km² after a billion years, by powers of log10 of the width in km (Neukum, Ivanov and Hartmann 2001).
    private static readonly double[] Counts =
        [-3.0768, -3.557528, 0.781027, 1.021521, -0.156012, -0.444058, 0.019977, 0.086850, -0.005874, -0.006809, 8.25e-4, 5.54e-5];

    // Beyond this many km the counts of basins fall with the square of the width.
    private const double Basins = 300;
    private const double Ten = 2.302_585_092_994_046;

    private readonly Kind[] _kinds;
    private readonly Crater[] _pins;
    private readonly CraterParameters _asked;

    /// <param name="asked">What there is to be.</param>
    /// <param name="seed">The body's own.</param>
    public CraterField(in CraterParameters asked, Seed seed)
    {
        _asked = asked;
        var kinds = new List<Kind>();
        seed = seed.Derive("craters");
        for (var width = asked.Smallest; width < asked.Largest && asked.Age > 0 && asked.Shape.Amount > 0; width *= 2)
        {
            kinds.Add(new Kind(asked, width, seed.At((ulong)kinds.Count)));
        }

        _kinds = [.. kinds];
        var pins = new List<Crater>();
        foreach (var pin in asked.Pins)
        {
            if (pin.Kind == LandformKind.Crater)
            {
                var width = pin.Width ?? (Usual * asked.Radius);
                pins.Add(new Crater(
                    SphereWays.PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees), Pinned, FreshOf(width, asked.Gravity), pin.Age, asked.Wear, asked.Radius, pin.Height));
            }
        }

        _pins = [.. pins];
        (Deepest, Highest) = (new double[_kinds.Length + 1], new double[_kinds.Length + 1]);
        for (var k = 0; k < _kinds.Length; k++)
        {
            Deepest[k + 1] = Deepest[k] + _kinds[k].Deepest;
            Highest[k + 1] = Highest[k] + _kinds[k].Highest;
        }

        MostPinned = (0, 0);
        foreach (ref readonly var pin in _pins.AsSpan())
        {
            var rough = pin.Roughest * CraterRoughness.MostOf(asked.Gravity);
            MostPinned = (MostPinned.Low + pin.Rim - (1.05 * pin.Depth) - rough, MostPinned.High + pin.Rim + rough);
        }
    }

    /// <summary>The width of a pinned one that says none, of the body's radius: Copernicus on the Moon.</summary>
    public const double Usual = 0.055;

    /// <summary>How many kinds there are; the first are the narrowest.</summary>
    public int Kinds => _kinds.Length;

    /// <summary>How deep all kinds below one can go together, in metres.</summary>
    public double[] Deepest { get; }

    /// <summary>How high all kinds below one can rise together, in metres.</summary>
    public double[] Highest { get; }

    /// <summary>The same for all pinned ones.</summary>
    public (double Low, double High) MostPinned { get; }

    /// <summary>The first kind that has any wider than so many metres.</summary>
    [HotPath]
    public int FirstOver(double width)
    {
        var k = 0;
        while (k < _kinds.Length && _kinds[k].High <= width)
        {
            k++;
        }

        return k;
    }

    /// <summary>The deepest hole that a grid doesn't show, in metres.</summary>
    /// <param name="coarse">As for <see cref="Crater.ShownOn"/>.</param>
    public double MostHidden(double coarse)
    {
        var most = 0.0;
        for (var steps = 1.0; steps <= 2 && coarse > 0 && Kinds > 0; steps += 0.125)
        {
            var width = Math.Clamp(steps * Crater.NarrowestOn(coarse), _asked.Smallest, _asked.Largest);
            most = Math.Max(most, FreshOf(width, _asked.Gravity).Depth * (1 - Crater.ShownOn(width, coarse)));
        }

        return most;
    }

    /// <summary>Pinned ones that reach into a part of the sphere, added to a list.</summary>
    public void GatherPins(double3 centre, double reach, ref Crater[] into, ref int count)
    {
        foreach (ref readonly var pin in _pins.AsSpan())
        {
            Add(pin, centre, reach, ref into, ref count);
        }
    }

    /// <summary>Those of some kinds that reach into a part of the sphere, added to a list: the widest kinds first, always in the same order.</summary>
    /// <param name="centre">The part's middle, a unit direction.</param>
    /// <param name="reach">How far it goes from there, as a chord.</param>
    /// <param name="from">The first kind.</param>
    /// <param name="to">The one after the last.</param>
    /// <param name="into">The list, which grows when it has to.</param>
    /// <param name="count">How many are in it.</param>
    [HotPath]
    public void Gather(double3 centre, double reach, int from, int to, ref Crater[] into, ref int count)
    {
        for (var k = Math.Min(to, _kinds.Length) - 1; k >= from; k--)
        {
            Gather(k, centre, reach, ref into, ref count);
        }
    }

    private void Gather(int number, double3 centre, double reach, ref Crater[] into, ref int count)
    {
        var kind = _kinds[number];
        var (side, half) = (kind.Side, kind.Shell / 2);
        var ball = kind.Reach + reach + half;
        var (x0, x1) = (Cube(centre.X - ball), Cube(centre.X + ball));
        var (y0, y1) = (Cube(centre.Y - ball), Cube(centre.Y + ball));
        var (z0, z1) = (Cube(centre.Z - ball), Cube(centre.Z + ball));
        for (var z = z0; z <= z1; z++)
        {
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    // Not those that miss the part, nor those that miss the shell.
                    var middle = new double3((x + 0.5) * side, (y + 0.5) * side, (z + 0.5) * side);
                    var (dx, dy, dz) = (Past(middle.X - centre.X), Past(middle.Y - centre.Y), Past(middle.Z - centre.Z));
                    if ((dx * dx) + (dy * dy) + (dz * dz) >= ball * ball || Math.Abs(Math.Sqrt(SphereWays.Square(middle)) - 1) > half + (0.8661 * side))
                    {
                        continue;
                    }

                    Open(number, kind, x, y, z, centre, reach, ref into, ref count);
                }
            }
        }

        int Cube(double a) => (int)Math.Floor(a / side);

        double Past(double away) => Math.Max(0, Math.Abs(away) - (side / 2));
    }

    // What is in one cube.
    private void Open(int number, Kind kind, int x, int y, int z, double3 centre, double reach, ref Crater[] into, ref int count)
    {
        var own = kind.Seed.At(((ulong)(uint)x * 0x9E37_79B9_7F4A_7C15) ^ ((ulong)(uint)y * 0xC2B2_AE3D_27D4_EB4F) ^ ((ulong)(uint)z * 0x1656_67B1_9E37_79F9));
        var (draw, chance, sum) = (own.ToUnitDouble(), kind.None, kind.None);
        for (var i = 0; i < MostInCube && draw > sum; i++)
        {
            chance *= kind.Expected / (i + 1);
            sum += chance;
            var bits = own.At((ulong)i).Value;
            var place = new double3(x + Part(bits), y + Part(bits >> 21), z + Part(bits >> 42)) * kind.Side;
            var far = Math.Sqrt(SphereWays.Square(place));
            if (Math.Abs(far - 1) > kind.Shell / 2)
            {
                continue;
            }

            place *= 1 / far;
            var limit = kind.Reach + reach;
            if (SphereWays.Square(place - centre) >= limit * limit)
            {
                continue;
            }

            var more = own.At((ulong)(i + MostInCube)).Value;
            var (size, age) = ((more & 0xFFFF_FFFF) * (1.0 / 4_294_967_296), kind.SinceItFell((more >> 32) * (1.0 / 4_294_967_296)));
            if (age < _asked.Age && kind.At(size, out var fresh) > age && fresh.Width <= _asked.Largest)
            {
                Add(new Crater(place, number, fresh, age, _asked.Wear, _asked.Radius), centre, reach, ref into, ref count);
            }
        }

        static double Part(ulong bits) => (bits & 0x1F_FFFF) * (1.0 / 2_097_152);
    }

    private static void Add(in Crater crater, double3 centre, double reach, ref Crater[] into, ref int count)
    {
        var limit = crater.Reach + reach;
        if (SphereWays.Square(crater.At - centre) >= limit * limit)
        {
            return;
        }

        if (count == into.Length)
        {
            Array.Resize(ref into, Math.Max(16, 2 * count));
        }

        into[count++] = crater;
    }

    /// <summary>How many are over a width on each km² of ground of an age, by the formula and the longest they last.</summary>
    /// <param name="width">In metres.</param>
    /// <param name="age">In millions of years.</param>
    public static double CountOver(double width, double age)
    {
        // By slices: each lasts as long as its own width does.
        var (sum, below) = (0.0, width);
        while (below < 1_000_000)
        {
            var above = below * 1.02;
            sum += (PerKm2(below) - PerKm2(above)) * Fallen(Math.Min(age, LifeOf(Math.Sqrt(below * above))));
            below = above;
        }

        return sum;
    }

    /// <summary>What a crater of a width is like when it falls (docs/research/craters.md).</summary>
    /// <param name="width">In metres.</param>
    /// <param name="gravity">In m/s²: where it is strong, small craters have flat floors already.</param>
    public static Crater.Fresh FreshOf(double width, double gravity)
    {
        // As wide as one on the Moon that looks like it, in km, and its metres to a km there.
        var alike = gravity / 1.62;
        var (km, metres) = (width / 1_000 * alike, 1_000 / alike);

        // The smallest are shallow: loose ground doesn't hold a deep bowl.
        var deep = 0.1 + (0.1 * Math.Clamp(DetMath.Log(width / 10) / 3.689, 0, 1));
        var bowl = new Crater.Fresh(width, deep * width, 0.185 * deep * width, 0.2, 0, 0);
        if (km <= 12)
        {
            return bowl;
        }

        // Basins get no deeper than one of 200 km, and have a ring in place of the peak, which isn't drawn.
        var (log, low) = (DetMath.Log(km), DetMath.Log(Math.Min(km, 200)));
        var peak = 0.003 * DetMath.Exp(1.297 * low) * (1 - HillNoise.Ease((km - 140) / 110));
        var flat = new Crater.Fresh(
            width, 1.044 * DetMath.Exp(0.301 * low) * metres, 0.236 * DetMath.Exp(0.399 * low) * metres,
            Math.Min(0.8, 0.187 * DetMath.Exp(0.249 * log)), peak * metres, 0.22 * DetMath.Exp(0.053 * log),
            Math.Clamp(2 + ((km - 20) / 60), 2, 4), 0.7 * HillNoise.Ease((km - 20) / 40), HillNoise.Ease((km - 20) / 12));
        return Crater.Fresh.Between(bowl, flat, HillNoise.Ease((km - 12) / 8));
    }

    // Over a width in metres, on each km² after a billion years.
    private static double PerKm2(double width)
    {
        var km = width / 1_000;
        var held = Math.Min(km, Basins);
        var log = DetMath.Log(held) / Ten;
        var sum = 0.0;
        for (var k = Counts.Length - 1; k >= 0; k--)
        {
            sum = (sum * log) + Counts[k];
        }

        return DetMath.Exp(sum * Ten) * (held / km) * (held / km);
    }

    /// <summary>How many have fallen since so many millions of years, for 1 since a billion: by far most in the first few hundred.</summary>
    public static double Fallen(double age) => (6.4916e-11 * (DetMath.Exp(0.00693 * age) - 1)) + (age / 1_000);

    // How long one of a width can be seen, in millions of years: as long as it takes for so many to fall as are counted where old ones go as fast as
    // new ones come. That is a share of the closest packing, and more of it for large ones.
    private static double LifeOf(double width)
    {
        var km = width / 1_000;
        if (km > 100)
        {
            // Of basins nobody can say: each is there since it fell.
            return Oldest;
        }

        var share = km <= 1 ? 0.022 : km <= 5 ? 0.022 + (0.0087 * DetMath.Log(km)) : km <= 20 ? 0.036 + (0.00866 * DetMath.Log(km / 5)) : 0.048;
        return AgeOf(share * 1.54 / (km * km) / PerKm2(width));
    }

    // The turn of Fallen, to the oldest ground.
    private static double AgeOf(double fallen)
    {
        var (low, high) = (0.0, Oldest);
        if (fallen >= Fallen(high))
        {
            return high;
        }

        for (var k = 0; k < 40; k++)
        {
            var middle = (low + high) / 2;
            (low, high) = Fallen(middle) < fallen ? (middle, high) : (low, middle);
        }

        return low;
    }

    /// <summary>Those between a width and its double.</summary>
    private sealed class Kind
    {
        private readonly Crater.Fresh[] _fresh = new Crater.Fresh[Steps + 1];
        private readonly double[] _lives = new double[Steps + 1];
        private readonly double[] _ages = new double[AgeSteps + 1];

        public Kind(in CraterParameters asked, double low, Seed seed)
        {
            (Seed, High) = (seed, 2 * low);
            Reach = Crater.End * low / asked.Radius;
            Side = 2 * Reach;
            Shell = Reach;

            // Each width as likely as they fall.
            var (most, least) = (PerKm2(low), PerKm2(High));
            for (var k = 0; k <= Steps; k++)
            {
                var over = most - ((most - least) * k / Steps);
                var (a, b) = (low, High);
                for (var n = 0; n < 40; n++)
                {
                    var middle = (a + b) / 2;
                    (a, b) = PerKm2(middle) > over ? (middle, b) : (a, middle);
                }

                var width = k == 0 ? low : k == Steps ? High : a;
                (_fresh[k], _lives[k]) = (FreshOf(width, asked.Gravity), LifeOf(width));
            }

            var longest = 0.0;
            foreach (var life in _lives)
            {
                longest = Math.Max(longest, life);
            }

            // All that ever fell and may be seen still, on however old ground: then each keeps its number.
            var fallen = Fallen(longest);
            for (var k = 0; k <= AgeSteps; k++)
            {
                _ages[k] = AgeOf(fallen * k / AgeSteps);
            }

            var radius = asked.Radius / 1_000;
            Expected = asked.Shape.Amount * (most - least) * fallen * radius * radius * Side * Side * Side / Shell;
            None = DetMath.Exp(-Expected);
            var widest = High <= asked.Largest ? _fresh[Steps] : FreshOf(asked.Largest, asked.Gravity);
            var rough = Crater.RoughestOf(widest, asked.Wear) * CraterRoughness.MostOf(asked.Gravity);
            (Deepest, Highest) = ((1.05 * widest.Depth) - widest.Rim + rough, (1.5 * widest.Rim) + rough);
        }

        public Seed Seed { get; }

        public double High { get; }

        /// <summary>How far the widest reach, as a chord.</summary>
        public double Reach { get; }

        /// <summary>Of a cube.</summary>
        public double Side { get; }

        /// <summary>How thick the shell is they lie in.</summary>
        public double Shell { get; }

        /// <summary>How many a cube holds, and how likely it is that it holds none.</summary>
        public double Expected { get; }

        public double None { get; }

        public double Deepest { get; }

        public double Highest { get; }

        /// <summary>How long one lasts, and what it was like, by a number from 0 to 1.</summary>
        public double At(double draw, out Crater.Fresh fresh)
        {
            var k = (int)(draw * Steps);
            var part = (draw * Steps) - k;
            fresh = Crater.Fresh.Between(_fresh[k], _fresh[k + 1], part);
            return _lives[k] + ((_lives[k + 1] - _lives[k]) * part);
        }

        /// <summary>How long ago one fell, by a number from 0 to 1.</summary>
        public double SinceItFell(double draw)
        {
            var k = (int)(draw * AgeSteps);
            return _ages[k] + ((_ages[k + 1] - _ages[k]) * ((draw * AgeSteps) - k));
        }
    }
}
