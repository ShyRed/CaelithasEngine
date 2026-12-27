using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A body's plates in closed form: who owns a direction, how two plates move against each other, and how far inland a
/// place lies on the continents they carry.</summary>
/// <remarks>
/// <para>
/// It plays one breakup. A first continent, and some smaller ones beside it, lie on the large plates of the past. Each large
/// plate then turns about an axis of its own to where it is now and takes its piece along. So an ocean opens behind a piece,
/// with matching coasts, and the piece's front meets another plate. Small plates sit on the borders of the large ones and
/// take their crust from the large one beneath.
/// </para>
/// <para>
/// Everything is a function of direction and holds for any grid, so a body's two maps show one world and no cube face shows.
/// Lengths are chords of the unit sphere. Making one takes 10 to 40 ms on one thread, most of it for the plates' sizes; reading it takes any number of threads. A
/// later stage that needs the plates' motion makes it again from the same parameters.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class PlateModel
{
    /// <summary>What <see cref="Inland"/> gives at least; where no continent is near, it is about −1.</summary>
    public const double NoCrust = -2.5;

    // The cells the plates' areas are fitted on: 6,144.
    private const int FitSize = 32;
    private const int FitRounds = 24;
    private const double Sphere = 4 * Math.PI;

    // 20 cells of the fit: a smaller plate could vanish between them.
    private const double LeastArea = 0.041;

    // Bird's law, from the eighth plate on: the k-th largest has (7 / k)³ sr. Before it, Earth's own seven.
    private static readonly double[] EarthPlates = [2.58, 1.44, 1.43, 1.37, 1.20, 1.13, 1.03];

    private readonly double3[] _sites;
    private readonly double[] _reach;
    private readonly double3[] _spin;
    private readonly int _large;
    private readonly double3[] _pastSites;
    private readonly double _whole;
    private readonly double[] _pastReach;
    private readonly Turn[] _back;
    private readonly double3[] _cratons;
    private readonly double[] _cratonReach;
    private readonly Fields _fields;

    private PlateModel(in PlateParameters parameters)
    {
        var seed = parameters.Seed;
        _fields = new Fields(seed, raggedness: 1, FitSize * 2);
        var target = Targets(parameters);
        Count = target.Length;
        _large = 0;
        while (_large < Count && target[_large] >= 0.75 * Sphere / Count)
        {
            _large++;
        }

        _sites = new double3[Count];
        _reach = new double[Count];
        _spin = new double3[Count];
        _pastSites = new double3[_large];
        _back = new Turn[_large];
        for (var k = 0; k < Count; k++)
        {
            _reach[k] = ReachOf(target[k]);
        }

        // The past: large plates only, spread out, which share the whole sphere.
        var grid = BodyGrid.Whole(FitSize);
        var (cells, areas) = (new double3[grid.Count], new long[grid.Count]);
        for (var cell = 0; cell < cells.Length; cell++)
        {
            cells[cell] = grid.Direction(cell);
            areas[cell] = grid.Area(cell);
        }

        var random = new Draw(seed.Derive("past"));
        for (var k = 0; k < _large; k++)
        {
            _pastSites[k] = Farthest(_pastSites.AsSpan(0, k), ref random);
        }

        var points = Array.ConvertAll(cells, _fields.PastEdge);
        _pastReach = _reach[.._large];
        Fit(points, areas, _pastSites, _pastReach, target, 0);

        random = new Draw(seed.Derive("continents"));
        (_cratons, _cratonReach) = Cratons(parameters.Scatter ?? (0.15 + (0.3 * seed.Derive("scatter").ToUnitDouble())), ref random);
        var centre = _cratons[0];
        var carried = Carried(cells, points, areas);

        // Then to where they are now.
        var drift = parameters.Drift ?? (0.6 + (0.4 * seed.Derive("drift").ToUnitDouble()));
        _whole = 2 * Math.Max(0, 1 - (5 * drift));
        random = new Draw(seed.Derive("motion"));
        for (var k = 0; k < _large; k++)
        {
            var axis = Unit(Cross(centre, _pastSites[k]));
            var aside = random.Direction() * (0.15 + (0.45 * random.Unit()));

            // Pieces of the continent leave its middle and the sea's plates come towards it, slower: only so do most of the
            // coasts in front meet a plate that sinks beneath them.
            var isLand = carried[k] > 0.2;
            var way = (axis * (isLand ? 0.5 + (0.6 * random.Unit()) : -0.2 - (0.4 * random.Unit()))) + aside;
            _spin[k] = way;
            var angle = Length(way) * drift * 0.85;
            _sites[k] = Turn.About(Unit(way), angle).Apply(_pastSites[k]);
            _back[k] = Turn.About(Unit(way), -angle);
        }

        KeepApart();
        points = Array.ConvertAll(cells, _fields.Edge);
        Fit(points, areas, _sites.AsSpan(0, _large), _reach.AsSpan(0, _large), target, 0);
        random = new Draw(seed.Derive("small"));
        for (var k = _large; k < Count; k++)
        {
            PlaceSmall(k, ref random);
        }

        Fit(points, areas, _sites, _reach, target, _large);
    }

    /// <summary>The plates, numbered from the largest wanted to the smallest.</summary>
    public int Count { get; }

    /// <summary>The plates of a body.</summary>
    public static PlateModel Create(in PlateParameters parameters) => new(parameters);

    /// <summary>The plate that owns a place, and the large one that owns it or lies beneath a small one.</summary>
    /// <param name="edge">The place, moved by <see cref="Fields.Edge"/>.</param>
    public (int Plate, int Large) OwnerOf(double3 edge)
    {
        var (large, best) = (0, double.MaxValue);
        for (var k = 0; k < _large; k++)
        {
            var distance = Distance(edge, _sites[k]) - _reach[k];
            if (distance < best)
            {
                (large, best) = (k, distance);
            }
        }

        var plate = large;
        for (var k = _large; k < _sites.Length; k++)
        {
            var distance = Distance(edge, _sites[k]) - _reach[k];
            if (distance < best)
            {
                (plate, best) = (k, distance);
            }
        }

        return (plate, large);
    }

    /// <summary>How many of them, the first ones, are large and carry crust.</summary>
    public int Large => _large;

    /// <summary>The axis a plate turns about, as long as it is fast: across a place it moves by the cross product of the two, about 1
    /// for fast plates.</summary>
    public double3 SpinOf(int plate) => _spin[plate];

    /// <summary>The large plate a plate is or lies on at a place.</summary>
    public int LargeOf(int plate, double3 edge) => plate < _large ? plate : OwnerOf(edge).Large;

    /// <summary>How fast two plates close at a place: about 1 for fast ones, below 0 where they part.</summary>
    /// <param name="plate">The one the way across starts on.</param>
    /// <param name="other">The one behind the border.</param>
    /// <param name="place">Where on the border.</param>
    /// <param name="edge">The same, moved by <see cref="Fields.Edge"/>.</param>
    /// <param name="across">The way from the first to the other, of length 1.</param>
    public double Closing(int plate, int other, double3 place, double3 edge, out double3 across)
    {
        across = Unit(Unit(edge - _sites[plate]) - Unit(edge - _sites[other]));
        return Dot(Cross(_spin[plate] - _spin[other], place), across);
    }

    /// <summary>How far inland a place lies on the continent a large plate carries, as a chord; below 0 at sea. Its zero is
    /// arbitrary: the coast goes where the share of ocean puts it.</summary>
    public double Inland(int large, double3 place, Fields fields)
    {
        var past = _back[large].Apply(place);
        var inland = Continent(past, fields);

        // Where the first continent broke: past that border the ground is younger and all sea. Pieces that hardly moved have
        // hardly any such ground between them.
        var edge = fields.PastEdge(past);
        var own = Distance(edge, _pastSites[large]) - _pastReach[large];
        for (var k = 0; k < _large; k++)
        {
            if (k != large)
            {
                inland = Math.Min(inland, _whole + (0.5 * (Distance(edge, _pastSites[k]) - _pastReach[k] - own)));
            }
        }

        return Math.Max(inland, NoCrust);
    }

    private double Continent(double3 past, Fields fields)
    {
        var bent = fields.Coast(past, out var rough);
        var inland = NoCrust;
        for (var k = 0; k < _cratons.Length; k++)
        {
            inland = Math.Max(inland, _cratonReach[k] - Distance(bent, _cratons[k]));
        }

        return inland + rough;
    }

    private static double[] Targets(in PlateParameters parameters)
    {
        var target = new double[parameters.Plates ?? (18 + (int)(13 * parameters.Seed.Derive("count").ToUnitDouble()))];
        var random = new Draw(parameters.Seed.Derive("areas"));
        var sum = 0.0;
        for (var k = 0; k < target.Length; k++)
        {
            var law = k < EarthPlates.Length ? EarthPlates[k] : 343.0 / ((k + 1.0) * (k + 1) * (k + 1));
            law *= 0.8 + (0.4 * random.Unit());
            target[k] = law;
            sum += law;
        }

        for (var k = 0; k < target.Length; k++)
        {
            target[k] = Math.Max(LeastArea, Sphere * ((parameters.Spread * target[k] / sum) + ((1 - parameters.Spread) / target.Length)));
        }

        // The jitter may have swapped neighbours.
        for (var k = 1; k < target.Length; k++)
        {
            for (var j = k; j > 0 && target[j] > target[j - 1]; j--)
            {
                (target[j], target[j - 1]) = (target[j - 1], target[j]);
            }
        }

        return target;
    }

    // Of a few random places, the one farthest from those taken.
    private static double3 Farthest(ReadOnlySpan<double3> taken, ref Draw random)
    {
        var (best, far) = (random.Direction(), -1.0);
        for (var attempt = 0; attempt < 12 && taken.Length > 0; attempt++)
        {
            var place = random.Direction();
            var near = double.MaxValue;
            foreach (var other in taken)
            {
                near = Math.Min(near, Distance(place, other));
            }

            if (near > far)
            {
                (best, far) = (place, near);
            }
        }

        return best;
    }

    // Moves each plate's reach until its area is the one wanted. Plates before from stay as they are.
    private static void Fit(double3[] points, long[] areas, ReadOnlySpan<double3> sites, Span<double> reach, double[] target, int from)
    {
        if (from == sites.Length)
        {
            return;
        }

        var total = 0L;
        foreach (var area in areas)
        {
            total += area;
        }

        var wanted = 0.0;
        for (var k = 0; k < sites.Length; k++)
        {
            wanted += target[k];
        }

        Span<long> owned = stackalloc long[Tectonics.MaxPlates];
        for (var round = 0; round < FitRounds; round++)
        {
            owned.Clear();
            for (var point = 0; point < points.Length; point++)
            {
                var (plate, best) = (0, double.MaxValue);
                for (var k = 0; k < sites.Length; k++)
                {
                    var distance = Distance(points[point], sites[k]) - reach[k];
                    if (distance < best)
                    {
                        (plate, best) = (k, distance);
                    }
                }

                owned[plate] += areas[point];
            }

            for (var k = from; k < sites.Length; k++)
            {
                reach[k] += 0.6 * (ReachOf(Sphere * target[k] / wanted) - ReachOf(Sphere * owned[k] / total));
            }

            // A plate whose own site another one owns has no area left and nothing to grow from.
            for (var k = from; k < sites.Length; k++)
            {
                for (var other = 0; other < sites.Length; other++)
                {
                    if (other != k)
                    {
                        reach[k] = Math.Max(reach[k], reach[other] - Distance(sites[k], sites[other]) + 0.02);
                    }
                }
            }
        }
    }

    private static (double3[] Cratons, double[] Reach) Cratons(double scatter, ref Draw random)
    {
        const int Most = 40;
        var others = (int)Math.Round(scatter * scatter * (Most - 1));
        others = Math.Max(others, scatter > 0 ? 2 : 0);
        var (cratons, reach) = (new double3[others + 1], new double[others + 1]);
        cratons[0] = random.Direction();
        reach[0] = 1.0 - (0.8 * scatter * scatter);
        for (var k = 1; k <= others; k++)
        {
            cratons[k] = Farthest(cratons.AsSpan(0, k), ref random);
            var size = random.Unit();
            reach[k] = (0.2 + (0.35 * size * size)) * (1 - (0.5 * scatter * scatter * scatter));
        }

        return (cratons, reach);
    }

    // The share of each past plate that lies on a continent, at about Earth's share of land: a body's own share of ocean must
    // not reach the plates' motion.
    private double[] Carried(double3[] cells, double3[] points, long[] areas)
    {
        var inland = new double[cells.Length];
        var (low, high) = (NoCrust, 2.0);
        var total = 0L;
        for (var cell = 0; cell < cells.Length; cell++)
        {
            inland[cell] = Continent(cells[cell], _fields);
            total += areas[cell];
        }

        for (var halving = 0; halving < 24; halving++)
        {
            var middle = 0.5 * (low + high);
            var above = 0L;
            for (var cell = 0; cell < inland.Length; cell++)
            {
                above += inland[cell] > middle ? areas[cell] : 0;
            }

            (low, high) = above > total * 0.33 ? (middle, high) : (low, middle);
        }

        var (land, all) = (new long[_large], new long[_large]);
        for (var cell = 0; cell < cells.Length; cell++)
        {
            var (plate, best) = (0, double.MaxValue);
            for (var k = 0; k < _large; k++)
            {
                var distance = Distance(points[cell], _pastSites[k]) - _pastReach[k];
                if (distance < best)
                {
                    (plate, best) = (k, distance);
                }
            }

            all[plate] += areas[cell];
            land[plate] += inland[cell] > low ? areas[cell] : 0;
        }

        var share = new double[_large];
        for (var k = 0; k < _large; k++)
        {
            share[k] = all[k] == 0 ? 0 : (double)land[k] / all[k];
        }

        return share;
    }

    // Two plates may have come to the same place, and no fit could then give both an area. Their middles move apart; the crust
    // they carry stays where the drift left it.
    private void KeepApart()
    {
        for (var round = 0; round < 12; round++)
        {
            for (var k = 1; k < _large; k++)
            {
                for (var other = 0; other < k; other++)
                {
                    var away = _sites[k] - _sites[other];
                    var missing = (0.65 * (_reach[k] + _reach[other])) - Length(away);
                    if (missing > 0)
                    {
                        var step = Unit(away) * (0.5 * missing);
                        _sites[k] = Unit(_sites[k] + step);
                        _sites[other] = Unit(_sites[other] - step);
                    }
                }
            }
        }
    }

    // On a border between two others, away from the small ones already there.
    private void PlaceSmall(int plate, ref Draw random)
    {
        var least = double.MaxValue;
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var place = random.Direction();
            var (first, second) = (double.MaxValue, double.MaxValue);
            var crowd = 0.0;
            for (var k = 0; k < plate; k++)
            {
                var apart = Distance(place, _sites[k]);
                if (k < _large)
                {
                    var distance = apart - _reach[k];
                    (first, second) = distance < first ? (distance, first) : (first, Math.Min(second, distance));
                }

                crowd = Math.Max(crowd, _reach[plate] + (k < _large ? 0 : _reach[k]) - apart);
            }

            var score = (_large > 1 ? second - first : 0) + (4 * crowd);
            if (score < least)
            {
                (least, _sites[plate]) = (score, place);
            }
        }

        // It is dragged along by its neighbour and turns by itself.
        _spin[plate] = (_spin[OwnerOfLarge(_sites[plate])] * 0.6) + (random.Direction() * (0.3 + (0.7 * random.Unit())));
    }

    private int OwnerOfLarge(double3 place)
    {
        var (large, best) = (0, double.MaxValue);
        for (var k = 0; k < _large; k++)
        {
            var distance = Distance(place, _sites[k]) - _reach[k];
            if (distance < best)
            {
                (large, best) = (k, distance);
            }
        }

        return large;
    }

    // The chord from the middle of a round cap of this area to its rim.
    private static double ReachOf(double area) => Math.Sqrt(area / Math.PI);

    private static double Distance(double3 a, double3 b) => Length(a - b);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // A vector without a direction gets one, so that a plate right above the continent's middle still turns.
    private static double3 Unit(double3 v)
    {
        var length = Length(v);
        return length > 1e-9 ? v * (1 / length) : new double3(0, 0, 1);
    }

    /// <summary>The noise that bends the plates' borders and the coasts, as fine as a grid's cells can show.</summary>
    [Deterministic]
    internal sealed class Fields
    {
        private readonly Fbm[] _edge;
        private readonly Fbm[] _pastEdge;
        private readonly Fbm[] _bend;
        private readonly Fbm _shape;
        private readonly Fbm _ragged;
        private readonly Fbm _fine;
        private readonly Fbm _where;
        private readonly double _raggedness;

        internal Fields(Seed seed, double raggedness, int size)
        {
            _edge = Three(seed.Derive("edge"), 2.2, 0.115, 5, size);
            _pastEdge = Three(seed.Derive("past-edge"), 2.6, 0.11, 5, size);
            _bend = Three(seed.Derive("bend"), 1.3, 0.3, 3, size);
            _shape = Octaves(seed.Derive("shape"), 2.1, 0.34, 7, size);
            _ragged = Octaves(seed.Derive("ragged"), 8, 0.14, 4, size);
            _fine = Octaves(seed.Derive("fine"), 26, 0.12, 4, size);
            _where = Octaves(seed.Derive("where-ragged"), 1.9, 1, 2, size);
            _raggedness = raggedness;
        }

        /// <summary>A place, moved as the borders between plates are bent.</summary>
        public double3 Edge(double3 place) => Moved(_edge, place);

        /// <summary>A place in the past, moved as the borders between the plates of then are bent.</summary>
        public double3 PastEdge(double3 past) => Moved(_pastEdge, past);

        /// <summary>A place in the past, moved as the continents are bent, and what noise adds to how far inland it
        /// lies.</summary>
        public double3 Coast(double3 past, out double rough)
        {
            // Fine noise in some places only: a coast is ragged here and smooth there.
            var where = Math.Clamp(0.05 + (4 * _where.Sample(past)), 0, 1.9);
            where *= _raggedness;
            rough = _shape.Sample(past) + (where > 0 ? where * (_ragged.Sample(past) + _fine.Sample(past)) : 0);
            return Moved(_bend, past);
        }

        // Octaves down to lattice cells of two of the grid's; finer ones would only alias.
        internal static Fbm Octaves(Seed seed, double frequency, double amplitude, int most, int size)
        {
            var kept = 0;
            while (kept < most && frequency * (1 << kept) * Math.PI <= size)
            {
                kept++;
            }

            return new Fbm(seed, kept, frequency, amplitude);
        }

        private static Fbm[] Three(Seed seed, double frequency, double amplitude, int most, int size) =>
            [Octaves(seed.At(0), frequency, amplitude, most, size), Octaves(seed.At(1), frequency, amplitude, most, size), Octaves(seed.At(2), frequency, amplitude, most, size)];

        private static double3 Moved(Fbm[] fields, double3 place) =>
            place + new double3(fields[0].Sample(place), fields[1].Sample(place), fields[2].Sample(place));
    }

    /// <summary>A turn about an axis through the body's middle.</summary>
    [Deterministic]
    private readonly record struct Turn(double3 X, double3 Y, double3 Z)
    {
        public static Turn About(double3 axis, double angle)
        {
            var (sin, cos) = (DetMath.Sin(angle), DetMath.Cos(angle));
            var rest = 1 - cos;
            return new Turn(
                new double3((axis.X * axis.X * rest) + cos, (axis.X * axis.Y * rest) - (axis.Z * sin), (axis.X * axis.Z * rest) + (axis.Y * sin)),
                new double3((axis.Y * axis.X * rest) + (axis.Z * sin), (axis.Y * axis.Y * rest) + cos, (axis.Y * axis.Z * rest) - (axis.X * sin)),
                new double3((axis.Z * axis.X * rest) - (axis.Y * sin), (axis.Z * axis.Y * rest) + (axis.X * sin), (axis.Z * axis.Z * rest) + cos));
        }

        public double3 Apply(double3 v) => new(Dot(X, v), Dot(Y, v), Dot(Z, v));
    }

    /// <summary>Numbers from a Seed, one after the other.</summary>
    [Deterministic]
    private struct Draw(Seed seed)
    {
        private ulong _next;

        public double Unit() => seed.At(_next++).ToUnitDouble();

        /// <summary>Anywhere on the sphere, each place as likely.</summary>
        public double3 Direction()
        {
            var z = (2 * Unit()) - 1;
            var angle = 2 * Math.PI * Unit();
            var across = Math.Sqrt(Math.Max(0, 1 - (z * z)));
            return new double3(across * DetMath.Cos(angle), across * DetMath.Sin(angle), z);
        }
    }
}
