using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>What the Weather Systems near a place add up to.</summary>
internal struct WeatherSum
{
    /// <summary>The wind they add, m/s in the body-fixed frame.</summary>
    public double3 Wind;

    /// <summary>In kelvin.</summary>
    public double Warmer;

    /// <summary>In times the mean gusts.</summary>
    public double Gusts;

    /// <summary>In times the Climate's mean rain.</summary>
    public double Rain;

    /// <summary>The same before showers shared it out: how thick the clouds are.</summary>
    public double Clouds;

    /// <summary>How much of <see cref="Rain"/> falls as showers.</summary>
    public double Showers;
}

/// <summary>Where the systems of one <see cref="WeatherKind"/> are at any time, and what they do.</summary>
/// <remarks>
/// <para>
/// <b>Rings.</b> The body is cut into rings of latitude and each ring into cells of one area. In each cell two systems overlap in time: as one
/// fades the other grows, and their strengths add up to one. A ring turns as a whole with the wind that steers it, at a constant rate whose
/// period is a whole number of microseconds: so a system's place is exact at any age, and it is always in or beside its cell. A read visits the
/// cells within reach, on day 9000 as on day 1.
/// </para>
/// <para>
/// <b>Even by chance.</b> A system's place in its cell is drawn evenly. So the mean over time of what they do at a place is the same everywhere:
/// what one system does, summed over its area and life, for each cell's area. That sum is taken once, when the rings are made, whatever the Kind
/// does. Rain is divided by it; from wind and warmth the mean is taken off, spread over each system like its fading, so that nothing has to know
/// where north is at a pole.
/// </para>
/// <para>
/// <b>But systems look to their pole.</b> One whose rain lies on one side of it brings the equator too little, as those of both halves turn away from
/// it, and a pole too much, as all round it face it. That hangs on the latitude alone, so it is measured once for some latitudes (<see cref="Lean"/>)
/// and the rain divided by it too. Wind and warmth keep what little this makes: some tenths of a m/s by the poles.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class WeatherRings
{
    // The largest sine of the angle that a system spans from its middle, and radians that one strays from its cell.
    private const double WidestSine = 0.6;
    private const double FarthestStray = 0.4;

    // The least wind that turns a ring, m/s.
    private const double Still = 0.05;

    // Systems tried to find what one does in the mean, and points along each side of them. Many systems with few points each, as they differ
    // more than a point from its neighbour: right to half a percent.
    private const int Tried = 4_096;
    private const int Points = 6;

    // The same for how a Kind leans: latitudes by the equator and by the pole, systems tried at each, and the least share of its rain a latitude
    // counts as having: a Kind that leaves the equator dry is not made up for by a flood.
    private const int LeansByEquator = 6;
    private const int LeansByPole = 10;
    private const int LeanTried = 16_384;
    private const double LeastLean = 0.1;

    private const double Turn = 2 * Math.PI;
    private const double PerBits21 = 1.0 / (1 << 21);
    private const double PerBits22 = 1.0 / (1 << 22);

    private readonly WeatherKind _kind;
    private readonly Ring[] _rings;
    private readonly double _sine;
    private readonly double _reach;
    private readonly double _sineOfReach;
    private readonly double _cosineOfReach;
    private readonly double _strays;
    private readonly long _half;

    // What to multiply rain by, and what to take off the others for each unit of a system's fading.
    private readonly double _perRain;
    private readonly WeatherEffect _mean;
    private readonly (double Latitude, double Share)[] _leans;

    /// <summary>Lays out a Kind's systems.</summary>
    /// <param name="kind">The Kind.</param>
    /// <param name="seed">The weather's Seed.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="scale">Times the Kind's size and life.</param>
    /// <param name="steers">The year's mean wind to the east along a parallel, m/s, by the sine of the latitude.</param>
    public WeatherRings(WeatherKind kind, Seed seed, double radius, double scale, Func<double, double> steers)
    {
        _kind = kind;
        var own = seed.Derive(kind.Name);
        _sine = Math.Min(WidestSine, kind.Radius * scale / radius);
        var life = kind.Life * (_sine * radius / kind.Radius);
        _half = Math.Max(1_000_000, (long)(life * 1e6 / 2));
        _strays = Math.Min(FarthestStray, kind.Wander * life / radius);
        _reach = DetMath.Asin(_sine) + (_strays / 2);
        (_sineOfReach, _cosineOfReach) = (DetMath.Sin(_reach), DetMath.Cos(_reach));

        var side = kind.Spacing * _sine;
        var half = Math.Max(1, (int)Math.Round(Math.PI / 2 / side));
        _rings = new Ring[2 * half];
        for (var k = 0; k < _rings.Length; k++)
        {
            var (from, to) = ((k - half) * (Math.PI / 2 / half), (k + 1 - half) * (Math.PI / 2 / half));
            var (low, high) = (k == half ? 0 : DetMath.Sin(from), k == half - 1 ? 0 : DetMath.Sin(to));
            var cells = Math.Max(1, (int)Math.Round(Turn * (high - low) / (side * side)));

            // The mean of three parallels, so that no ring hangs on one.
            var middle = (low + high) / 2;
            var wind = (steers((low + middle) / 2) + steers(middle) + steers((middle + high) / 2)) / 3 * kind.Steering;
            var around = Turn * radius * Math.Sqrt(1 - (middle * middle));
            _rings[k] = new Ring(
                own.At((ulong)k),
                from - _reach,
                to + _reach,
                low,
                high - low,
                cells,
                Math.Abs(wind) < Still ? 0 : (long)(around / Math.Abs(wind) * 1e6),
                wind > 0,
                Turn * (high - low) / (cells * side * side));
        }

        (_perRain, _mean) = MeanOf(own.Derive("mean"), side);
        _leans = _perRain > 0 ? LeansOf(own.Derive("lean")) : [];
    }

    /// <summary>Whether it ever rains from these.</summary>
    public bool Rains => _perRain > 0;

    /// <summary>How much of their rain falls as showers.</summary>
    public double Showery => Math.Clamp(_kind.Showery, 0, 1);

    /// <summary>Adds what the systems near a place do.</summary>
    /// <param name="at">Where and when.</param>
    /// <param name="chance">How often they come there; the share is of all the place's rain.</param>
    /// <param name="sum">Takes it.</param>
    [HotPath]
    public void Add(in WeatherMoment at, in WeatherChance chance, ref WeatherSum sum)
    {
        var systems = chance.Systems;
        var wet = chance.RainShare > 0 ? chance.Wet : 0;
        var most = Math.Max(systems, wet);
        if (most <= 0)
        {
            return;
        }

        // How far to the east and west anything within reach can lie, in turns.
        var width = _sineOfReach >= at.Across ? 0.5 : DetMath.Asin(_sineOfReach / at.Across) / Turn;
        var rainEach = wet > 0 ? chance.RainShare * _perRain / (WeatherChances.Felt * wet * Lean(Math.Abs(at.Latitude))) : 0;

        var (south, north) = RowsAt(at.Latitude);
        for (var row = south; row <= north; row++)
        {
            ref readonly var ring = ref _rings[row];
            if (at.Latitude >= ring.South && at.Latitude <= ring.North)
            {
                AddRing(at, ring, width, systems, wet, rainEach, ref sum);
            }
        }
    }

    /// <summary><see cref="Add"/> at some instants within minutes or hours of each other, to the bit, for far less than as many times the work: which systems are near
    /// and what they are like is asked once. Rain is added at the first instant alone.</summary>
    /// <param name="at">Where, and the first instant.</param>
    /// <param name="times">All of them.</param>
    /// <param name="chance">How often systems come there.</param>
    /// <param name="sums">Takes one for each.</param>
    [HotPath]
    public void AddAll(in WeatherMoment at, ReadOnlySpan<UniverseTime> times, in WeatherChance chance, Span<WeatherSum> sums)
    {
        var systems = chance.Systems;
        var wet = chance.RainShare > 0 ? chance.Wet : 0;
        if (Math.Max(systems, wet) <= 0)
        {
            return;
        }

        Span<double> turned = stackalloc double[times.Length];
        Span<double> ages = stackalloc double[times.Length];
        var width = _sineOfReach >= at.Across ? 0.5 : DetMath.Asin(_sineOfReach / at.Across) / Turn;
        var rainEach = wet > 0 ? chance.RainShare * _perRain / (WeatherChances.Felt * wet * Lean(Math.Abs(at.Latitude))) : 0;
        var (south, north) = RowsAt(at.Latitude);
        for (var row = south; row <= north; row++)
        {
            ref readonly var ring = ref _rings[row];
            if (at.Latitude < ring.South || at.Latitude > ring.North)
            {
                continue;
            }

            var (west, east) = (double.MaxValue, double.MinValue);
            for (var k = 0; k < times.Length; k++)
            {
                turned[k] = ring.TurnedAt(times[k]);
                (west, east) = (Math.Min(west, at.Turns - turned[k]), Math.Max(east, at.Turns - turned[k]));
            }

            var first = (int)Math.Floor((west - width) * ring.Cells);
            var last = (int)Math.Floor((east + width) * ring.Cells);
            if (last - first + 1 >= ring.Cells)
            {
                // By a pole, or as a turn of the ring ends: each by itself, so that all are added up in the order they always are.
                for (var k = 0; k < times.Length; k++)
                {
                    AddRing(at with { Time = times[k] }, ring, width, systems, k == 0 ? wet : 0, k == 0 ? rainEach : 0, ref sums[k]);
                }

                continue;
            }

            for (var index = first; index <= last; index++)
            {
                var cell = ((index % ring.Cells) + ring.Cells) % ring.Cells;
                var own = ring.Seed.At((ulong)cell);
                var offset = (long)(own.ToUnitDouble() * _half);
                var beat = BeatOf(times[0], offset, out var into);
                ages[0] = 0.5 * into / _half;
                var isOne = true;
                for (var k = 1; k < times.Length; k++)
                {
                    isOne &= BeatOf(times[k], offset, out into) == beat;
                    ages[k] = 0.5 * into / _half;
                }

                if (!isOne)
                {
                    for (var k = 0; k < times.Length; k++)
                    {
                        AddCell(at with { Time = times[k] }, ring, cell, turned[k], systems, k == 0 ? wet : 0, k == 0 ? rainEach : 0, ref sums[k]);
                    }

                    continue;
                }

                for (var which = 0; which < 2; which++)
                {
                    var seed = own.At((ulong)(beat - which));
                    if (!IsFelt(seed, systems, wet, ring, cell, out var system))
                    {
                        continue;
                    }

                    var (stray, isKnown) = (default(Stray), false);
                    for (var k = 0; k < times.Length; k++)
                    {
                        if (IsNear(at, system, turned[k], out var turns))
                        {
                            (stray, isKnown) = (isKnown ? stray : StrayOf(seed), true);
                            AddTo(at, system, stray, turns, which == 0 ? ages[k] : 0.5 + ages[k], k == 0 ? rainEach : 0, ring.Weight, ref sums[k]);
                        }
                    }
                }
            }
        }
    }

    // All rings are as wide, so those within reach are known without a look at the others: a small body or small systems have thousands. One
    // more to each side, as the quotients round; the latitudes of each decide.
    private (int South, int North) RowsAt(double latitude)
    {
        var perRing = _rings.Length / Math.PI;
        return (Math.Max(0, (int)Math.Floor((latitude - _reach + (Math.PI / 2)) * perRing) - 1), Math.Min(_rings.Length - 1, (int)Math.Floor((latitude + _reach + (Math.PI / 2)) * perRing) + 1));
    }

    private void AddRing(in WeatherMoment at, in Ring ring, double width, double systems, double wet, double rainEach, ref WeatherSum sum)
    {
        var turned = ring.TurnedAt(at.Time);
        var here = at.Turns - turned;
        var first = (int)Math.Floor((here - width) * ring.Cells);
        var last = (int)Math.Floor((here + width) * ring.Cells);
        if (last - first + 1 >= ring.Cells)
        {
            (first, last) = (0, ring.Cells - 1);
        }

        for (var k = first; k <= last; k++)
        {
            AddCell(at, ring, ((k % ring.Cells) + ring.Cells) % ring.Cells, turned, systems, wet, rainEach, ref sum);
        }
    }

    private void AddCell(in WeatherMoment at, in Ring ring, int cell, double turned, double systems, double wet, double rainEach, ref WeatherSum sum)
    {
        // Every cell has its own beat, or all systems would fade at once.
        var own = ring.Seed.At((ulong)cell);
        var beat = BeatOf(at.Time, (long)(own.ToUnitDouble() * _half), out var into);
        AddOne(at, ring, cell, turned, own.At((ulong)beat), 0.5 * into / _half, systems, wet, rainEach, ref sum);
        AddOne(at, ring, cell, turned, own.At((ulong)(beat - 1)), 0.5 + (0.5 * into / _half), systems, wet, rainEach, ref sum);
    }

    private long BeatOf(UniverseTime time, long offset, out long into)
    {
        var beat = Math.DivRem(time.Microseconds + offset, _half, out into);
        if (into < 0)
        {
            (beat, into) = (beat - 1, into + _half);
        }

        return beat;
    }

    private void AddOne(in WeatherMoment at, in Ring ring, int cell, double turned, Seed seed, double age, double systems, double wet, double rainEach, ref WeatherSum sum)
    {
        if (IsFelt(seed, systems, wet, ring, cell, out var system) && IsNear(at, system, turned, out var turns))
        {
            AddTo(at, system, StrayOf(seed), turns, age, rainEach, ring.Weight, ref sum);
        }
    }

    // What a system is by itself, whenever it is asked for.
    private static bool IsFelt(Seed seed, double systems, double wet, in Ring ring, int cell, out Drawn system)
    {
        // A system has a rank: a place feels those below its share, the upper half of them less and less.
        var rank = (seed.Value >> 43) * PerBits21;
        var (felt, rained) = (WeatherChances.FeltAt(rank, systems), WeatherChances.FeltAt(rank, wet));
        if (felt <= 0 && rained <= 0)
        {
            system = default;
            return false;
        }

        var z = ring.Low + (ring.Height * (((seed.Value >> 22) & ((1 << 21) - 1)) * PerBits21));
        system = new(seed, felt, rained, z, Math.Sqrt(1 - (z * z)), (cell + ((seed.Value & ((1 << 22) - 1)) * PerBits22)) / ring.Cells);
        return true;
    }

    // Most are too far, which the first terms of the cosine between them tell without an angle: they are never less than it.
    private bool IsNear(in WeatherMoment at, in Drawn system, double turned, out double turns)
    {
        turns = system.Turns + turned;
        var apart = turns - at.Turns;
        apart = (apart - Math.Round(apart)) * Turn;
        apart *= apart;
        return (system.Z * at.Place.Z) + (system.Across * at.Across * (1 - (apart / 2) + (apart * apart / 24))) >= _cosineOfReach;
    }

    private static Stray StrayOf(Seed seed)
    {
        var draws = seed.At(0);
        var (cos, sin) = (((draws.Value >> 32) * (2.0 / (1L << 32))) - 1, ((draws.Value & uint.MaxValue) * (2.0 / (1L << 32))) - 1);
        var far = Math.Sqrt((cos * cos) + (sin * sin) + 1e-12);
        return new(cos / far, sin / far, far, seed.At(1));
    }

    private void AddTo(in WeatherMoment at, in Drawn system, in Stray way, double turns, double age, double rainEach, double weight, ref WeatherSum sum)
    {
        var longitude = turns * Turn;
        var (cos, sin) = (DetMath.Cos(longitude), DetMath.Sin(longitude));
        var (z, across, wayCos, waySin) = (system.Z, system.Across, way.Cos, way.Sin);
        var middle = new double3(across * cos, across * sin, z);
        if (Dot(middle, at.Place) < _cosineOfReach)
        {
            return;
        }

        // It strays along a great circle and is at its cell's place half way through its life. Its own east and north go with it, so they
        // turn nowhere, not even over a pole.
        var (east, north) = (new double3(-sin, cos, 0), new double3(-z * cos, -z * sin, across));
        var (along, aside) = ((east * wayCos) + (north * waySin), (north * wayCos) - (east * waySin));
        var strayed = (age - 0.5) * _strays * Math.Min(1, way.Far);
        var length = 1 / Math.Sqrt(1 + (strayed * strayed));
        var now = (middle + (along * strayed)) * length;
        if (Dot(now, at.Place) <= 0)
        {
            return;
        }

        along = (along - (middle * strayed)) * length;
        (east, north) = ((along * wayCos) - (aside * waySin), (along * waySin) + (aside * wayCos));
        var pole = z >= 0 ? north : north * -1;
        var (x, y) = (Dot(at.Place, east) / _sine, Dot(at.Place, pole) / _sine);
        var near = 1 - ((x * x) + (y * y));
        if (near <= 0)
        {
            return;
        }

        var fades = near * near * Envelope(age) * weight;
        var effect = _kind.At(new WeatherSpot(x, y, age, way.Own));
        sum.Rain += fades * system.Rained * rainEach * Math.Max(0, effect.Rain);
        fades *= system.Felt;
        sum.Wind += ((east * (effect.East - _mean.East)) + (pole * (effect.Poleward - _mean.Poleward))) * fades;
        sum.Warmer += fades * (effect.Warmer - _mean.Warmer);
        sum.Gusts += fades * effect.Gusts;
    }

    // Two systems half a life apart always add up to one.
    private static double Envelope(double age) => age < 0.5 ? Rise(2 * age) : 1 - Rise((2 * age) - 1);

    // What one system does, summed over its area on the sphere and over its life, against the area of a cell.
    private (double PerRain, WeatherEffect Mean) MeanOf(Seed seed, double side)
    {
        var (all, rain, east, poleward, warmer) = (0.0, 0.0, 0.0, 0.0, 0.0);
        for (var system = 0; system < Tried; system++)
        {
            var age = (system * 0.6180339887498949) % 1;
            var own = seed.At((ulong)system);

            // Each has its points a little beside the last one's.
            var (right, up) = ((system * 0.7548776662466927) % 1, (system * 0.5698402909980532) % 1);
            for (var k = 0; k < Points * Points; k++)
            {
                var (x, y) = ((((k % Points) + right) * (2.0 / Points)) - 1, (((k / Points) + up) * (2.0 / Points)) - 1);
                var near = 1 - ((x * x) + (y * y));
                if (near <= 0)
                {
                    continue;
                }

                // Seen from above, the sphere's ground lies the steeper the farther out.
                var weight = near * near * Envelope(age) / Math.Sqrt(1 - ((1 - near) * _sine * _sine));
                var effect = _kind.At(new WeatherSpot(x, y, age, own));
                all += weight;
                rain += weight * Math.Max(0, effect.Rain);
                east += weight * effect.East;
                poleward += weight * effect.Poleward;
                warmer += weight * effect.Warmer;
            }
        }

        // Two at a time in a cell.
        var each = 2 * (4.0 / (Points * Points)) * _sine * _sine / (Tried * side * side);
        return (rain > 0 ? 1 / (rain * each) : 0, new WeatherEffect { East = east / all, Poleward = poleward / all, Warmer = warmer / all });
    }

    // The rain that a latitude gets against what it should.
    private double Lean(double latitude)
    {
        var (low, high) = (0, _leans.Length - 1);
        if (high < 0)
        {
            return 1;
        }

        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = _leans[middle].Latitude <= latitude ? (middle, high) : (low, middle);
        }

        var (from, to) = (_leans[low], _leans[high]);
        return from.Share + (Math.Clamp((latitude - from.Latitude) / (to.Latitude - from.Latitude), 0, 1) * (to.Share - from.Share));
    }

    // By latitude: most where it changes, within a system's reach of the equator, and the closer the nearer to the pole.
    private (double Latitude, double Share)[] LeansOf(Seed seed)
    {
        var latitudes = new List<double>();
        for (var k = 0; k <= LeansByEquator; k++)
        {
            latitudes.Add(1.1 * _sine * k / LeansByEquator);
        }

        for (var k = 0; k <= LeansByPole; k++)
        {
            // Even steps of one over the distance.
            var near = 1 - ((1 - (_sine / ((Math.PI / 2) + _sine))) * k / LeansByPole);
            latitudes.Add((Math.PI / 2) - ((_sine / near) - _sine));
        }

        latitudes.Sort();
        var leans = new List<(double Latitude, double Share)>();
        var plain = 0.0;
        for (var k = -1; k < latitudes.Count; k++)
        {
            if (k > 0 && latitudes[k] - latitudes[k - 1] < 1e-9)
            {
                continue;
            }

            // The first round is for a plane, where there is no pole to look to.
            var latitude = k < 0 ? 0 : latitudes[k];
            var rain = RainAt(seed, k < 0 ? null : (DetMath.Cos(latitude), DetMath.Sin(latitude)));
            if (k < 0)
            {
                plain = rain;
            }
            else
            {
                leans.Add((latitude, Math.Max(LeastLean, rain / plain)));
            }
        }

        return [.. leans];
    }

    // The rain that systems all round a place bring to it, in some unit: at a latitude, or on a plane.
    private double RainAt(Seed seed, (double Cos, double Sin)? latitude)
    {
        var sum = 0.0;
        for (var k = 0; k < LeanTried; k++)
        {
            // The place as the system sees it if the ground is a plane.
            var (x, y) = ((2 * ((k * 0.7548776662466927) % 1)) - 1, (2 * ((k * 0.5698402909980532) % 1)) - 1);
            var (age, off) = ((k * 0.6180339887498949) % 1, (x * x) + (y * y));
            if (off >= 1)
            {
                continue;
            }

            var up = Math.Sqrt(1 - (off * _sine * _sine));
            var weight = (1 - off) * (1 - off) * Envelope(age) / up;
            if (latitude is var (cos, sin))
            {
                // Where such a system's middle is, and how the place lies to its own east and pole.
                var place = new double3(cos, 0, sin);
                var middle = (place * up) - (new double3(-sin * y, x, cos * y) * _sine);
                var across = Math.Sqrt((middle.X * middle.X) + (middle.Y * middle.Y)) + 1e-12;
                var pole = new double3(-middle.Z * middle.X / across, -middle.Z * middle.Y / across, across);
                (x, y) = (-middle.Y * place.X / (across * _sine), Dot(place, pole) / _sine * (middle.Z >= 0 ? 1 : -1));
            }

            sum += weight * Math.Max(0, _kind.At(new WeatherSpot(x, y, age, seed.At((ulong)k))).Rain);
        }

        return sum;
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    /// <summary>A ring of latitude.</summary>
    /// <param name="Seed">Its own.</param>
    /// <param name="South">The least latitude that its systems reach.</param>
    /// <param name="North">The greatest.</param>
    /// <param name="Low">The sine of its latitude in the south.</param>
    /// <param name="Height">And how much more it is in the north.</param>
    /// <param name="Cells">How many cells it has.</param>
    /// <param name="Period">Microseconds for a whole turn, 0 if it stands.</param>
    /// <param name="IsEastward">Which way it turns.</param>
    /// <param name="Weight">Its cells' area against what they should have.</param>
    private readonly record struct Ring(Seed Seed, double South, double North, double Low, double Height, int Cells, long Period, bool IsEastward, double Weight)
    {
        // Turns to the east since the epoch, less than one.
        public double TurnedAt(UniverseTime time)
        {
            var turned = Period == 0 ? 0 : time.PhaseOf(Period, UniverseTime.Epoch) / (double)Period;
            return IsEastward ? turned : -turned;
        }
    }

    // What the Seed says of a system: how much of it is felt here, and where it is when its ring hasn't turned.
    private readonly record struct Drawn(Seed Seed, double Felt, double Rained, double Z, double Across, double Turns);

    // The way it strays, how far, and the Seed of its Kind's own draws.
    private readonly record struct Stray(double Cos, double Sin, double Far, Seed Own);
}

/// <summary>A place and an instant, with what every Kind asks of them.</summary>
/// <param name="Place">The unit direction.</param>
/// <param name="Across">The cosine of its latitude.</param>
/// <param name="Latitude">In radians.</param>
/// <param name="Turns">Its longitude, in turns.</param>
/// <param name="Time">The instant.</param>
internal readonly record struct WeatherMoment(double3 Place, double Across, double Latitude, double Turns, UniverseTime Time);

/// <summary>Who feels which system.</summary>
[Deterministic]
internal static class WeatherChances
{
    /// <summary>What a place feels of all systems, in times its share: the mean of <see cref="FeltAt"/> over the ranks.</summary>
    public const double Felt = 0.75;

    /// <summary>How much of a system of a rank, 0 to 1, is felt where a share of them comes.</summary>
    [HotPath]
    public static double FeltAt(double rank, double share) => rank >= share ? 0 : Rise(2 * (1 - (rank / share)));
}
