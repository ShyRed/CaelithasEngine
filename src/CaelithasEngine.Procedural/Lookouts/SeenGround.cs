using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Lookouts;

/// <summary>The ground somebody looks over: exact where it is given, and that of the coarse map farther off.</summary>
/// <remarks>What lies farther off is never the drawn ground: that changes while it is made, and the same body has to give the same place
/// each time. Immutable; any thread may ask.</remarks>
[Deterministic]
internal sealed class SeenGround
{
    // Looked at in each direction: every step a little farther than the last, finer far away, where a mountain or an island fills few of
    // them.
    private const double First = 12;
    private const double Wider = 1.3;
    private const double WiderFar = 1.15;
    private const double FarFrom = 1_000;
    private const double Farthest = 90_000;

    // What is closer hides the view, what is farther is the view.
    private const double Near = 4_000;

    // From how far on what stands counts as tall: a bank or a boulder beside one's feet doesn't.
    private const double TallFrom = 1_500;
    private const double Eye = 1.7;

    // A single peak counts by its middle, up to a height at which it fills the picture.
    private const double PeakShare = 0.8;
    private const double HighPeak = 12 * Math.PI / 180;

    // A piece of land counts as an island if it rises so high over its shore: some pixels of a picture.
    private const double LeastIsland = 0.3 * Math.PI / 180;

    // So far outside the heights asked for, light is still daylight.
    private const double NearLight = 15 * Math.PI / 180;

    // Looks for a river's water between two steps.
    private const int RiverLooks = 6;

    private const int MostIslands = 64;

    // Half as far again as another, a piece of land is one of its own and not the same with a gap.
    private const double AsFar = 1.5;

    // For small islands: even steps close by, as wide as a narrow channel, and then as fine a share of the distance as shows one.
    private const double Even = 100;
    private const double EvenTo = 3_000;
    private const double WiderFine = 1.03;
    private const double FineTo = 25_000;
    private const byte Wet = 1;
    private const byte Land = 2;
    private const byte SeenLand = 3;

    private static readonly double[] _rings = Rings();
    private static readonly double[] _fineRings = FineRings();

    private readonly MapGround _map;
    private readonly bool _hasSea;
    private readonly BodyGrid _grid;
    private readonly BodyLayer<int>? _steep;
    private readonly (NodeId Node, FineSurface Ground)[] _exact;
    private readonly int _level;

    public SeenGround(BodyGround ground, MapShape shape)
    {
        var map = ground.Coarse;
        (_map, _grid, Radius, _exact) = (new MapGround(shape), map.Grid, ground.Radius, []);
        _hasSea = BodyNature.Of(ground.Recipe).OceanShare is not 0;

        // For the view alone, so a map that lacks it, or holds something else by that name, shows no volcanoes.
        _steep = map.Layers.OfType<BodyLayer<int>>().FirstOrDefault(layer => layer.Name == SteepVolcanoes.Layer);
    }

    private SeenGround(SeenGround far, (NodeId Node, FineSurface Ground)[] exact)
    {
        (_map, _hasSea, _grid, _steep, Radius) = (far._map, far._hasSea, far._grid, far._steep, far.Radius);
        (_exact, _level) = (exact, exact[0].Node.Level);
    }

    /// <summary>How many directions a full look takes.</summary>
    public const int Ways = 48;

    public double Radius { get; }

    /// <summary>How far round a place exact ground is looked at, in metres.</summary>
    public double ExactReach => Math.Min(8_000, 0.03 * Radius);

    /// <summary>The same with exact ground in some Nodes of one level.</summary>
    public SeenGround With((NodeId Node, FineSurface Ground)[] exact) => new(this, exact);

    /// <summary>The ground's height, and the level of the liquid over or under it; negative infinity where there is none.</summary>
    public double At(double3 direction, out double level) => At(direction, out level, out _);

    private double At(double3 direction, out double level, out bool isExact)
    {
        isExact = true;
        if (_exact.Length > 0)
        {
            var node = CubeSphere.NodeAt(direction, _level);
            foreach (var (known, ground) in _exact)
            {
                if (known == node)
                {
                    return ground.Height(direction, out level);
                }
            }
        }

        isExact = false;
        return OnMap(direction, out level);
    }

    // Only where it counts: it takes some looks of its own.
    private string? ClassAt(double3 place)
    {
        if (_exact.Length == 0)
        {
            return null;
        }

        var node = CubeSphere.NodeAt(place, _level);
        foreach (var (known, ground) in _exact)
        {
            if (known == node)
            {
                return ground.SampleClass(place)?.Name;
            }
        }

        return null;
    }

    /// <summary>How steep the ground is about a place, in radians: over 20 m or over 100 m, whichever is more.</summary>
    public double SlopeAt(double3 place)
    {
        var axes = new Compass(place);
        var (east, north) = (axes.Way(0.25), axes.Way(0));
        var steepest = 0.0;
        foreach (var metres in (ReadOnlySpan<double>)[20, 100])
        {
            var (x, y) = (Rise(place, east, metres), Rise(place, north, metres));
            steepest = Math.Max(steepest, Math.Sqrt((x * x) + (y * y)));
        }

        return DetMath.Atan(steepest);
    }

    private double Rise(double3 place, double3 way, double metres)
    {
        var half = way * (metres / 2 / Radius);
        return (At(SphereWays.Unit(place + half), out _) - At(SphereWays.Unit(place - half), out _)) / metres;
    }

    /// <summary>The best way to look from a place, by the wishes.</summary>
    /// <param name="place">Its direction.</param>
    /// <param name="lights">Where light comes from, one for each moment that counts; none if light doesn't count.</param>
    /// <param name="wishes">What is good.</param>
    /// <param name="ways">In how many directions it looks: <see cref="Ways"/>, or fewer for a glance; a multiple of 8, or 12.</param>
    /// <param name="towards">The one way that counts; null for the best.</param>
    public Lookout Look(double3 place, ReadOnlySpan<double3> lights, LookoutWishes wishes, int ways = Ways, double3? towards = null)
    {
        var ground = At(place, out var level, out var isExact);
        var (slope, isLit, name) = (SlopeAt(place), IsLit(place, lights, wishes), ClassAt(place));
        if (!(ground >= level + 0.5))
        {
            var across = Across(place, lights);
            return new Lookout(place, across, new LookoutSight { Height = ground, Slope = slope, IsLit = isLit, Light = LightOf(place, across, lights, wishes) }, 0) { IsExact = isExact };
        }

        // A glance takes every other step only; a full look for islands takes finer ones.
        var stride = ways < Ways / 2 ? 2 : 1;
        ReadOnlySpan<double> rings = ways == Ways && wishes.AsksForIslands ? _fineRings : _rings;
        var count = rings.Length / stride;
        var axes = new Compass(place);
        Span<Along> along = stackalloc Along[ways];
        Span<byte> kinds = stackalloc byte[ways * count];
        for (var way = 0; way < ways; way++)
        {
            along[way] = LookAlong(place, axes.Way((double)way / ways), ground + Eye, rings, stride, kinds.Slice(way * count, count));
            isExact &= along[way].IsExact;
        }

        var shutIn = double.PositiveInfinity;
        foreach (ref readonly var one in along)
        {
            shutIn = Math.Min(shutIn, one.Skyline);
        }

        Span<Island> islands = stackalloc Island[MostIslands];
        islands = islands[..FindIslands(kinds, ways, rings, stride, islands)];

        // A quarter of the way round fills the picture.
        var side = ways / 8;
        var share = 1.0 / ((2 * side) + 1);
        var (best, hasOne) = (default(Lookout), false);
        for (var way = 0; way < ways; way++)
        {
            var heading = axes.Way((double)way / ways);
            if (towards is { } only && double3.Dot(only, heading) < DetMath.Cos(Math.PI / ways) - 1e-9)
            {
                continue;
            }

            var (high, far, wet, river, shut, peak, tallest, volcano, deep, shown) = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0UL);
            for (var turn = -side; turn <= side; turn++)
            {
                var k = (way + turn + ways) % ways;
                ref readonly var one = ref along[k];
                (high, far, wet, river, shut) = (high + (one.Stands * share), far + (one.Reach * share), wet + (one.Water * share), river + (one.River * share), shut + (one.Hidden * share));
                deep += one.Below * share;

                // What stands by itself has to stand in the middle.
                if (Math.Abs(turn) <= side / 3)
                {
                    (peak, volcano) = (Math.Max(peak, one.Stands), Math.Max(volcano, one.Volcano));
                }

                // At its very edge a picture shows no island whole, nor much of a wall.
                tallest = Math.Abs(turn) < side ? Math.Max(tallest, one.Tallest) : tallest;
                shown |= Math.Abs(turn) < side ? 1UL << k : 0;
            }

            var pieces = 0;
            foreach (var island in islands)
            {
                pieces += (island.Shown & shown) != 0 ? 1 : 0;
            }

            var sight = new LookoutSight
            {
                IsDry = true,
                Height = ground,
                Ground = name,
                Slope = slope,
                Stands = Math.Max(high, Math.Min(peak, HighPeak) * PeakShare),
                Tallest = tallest,
                Volcano = volcano,
                Below = deep,
                Reach = far,
                Water = wet,
                River = river,
                Islands = pieces,
                Hidden = shut,
                ShutIn = Math.Max(shutIn, 0),
                IsLit = isLit,
                Light = LightOf(place, heading, lights, wishes),
            };
            var look = wishes.Rate(new Lookout(place, heading, sight, 0) { IsExact = isExact });
            if (!hasOne || (look.IsAsWished && !best.IsAsWished) || (look.IsAsWished == best.IsAsWished && look.Points > best.Points))
            {
                (best, hasOne) = (look, true);
            }
        }

        return best;
    }

    /// <summary>Whether every light stands as high there as the wishes ask.</summary>
    public static bool IsLit(double3 place, ReadOnlySpan<double3> lights, LookoutWishes wishes) => OffLight(place, lights, wishes) <= 0;

    /// <summary>How far outside the heights the wishes ask for the worst light stands there, in radians; 0 inside.</summary>
    public static double OffLight(double3 place, ReadOnlySpan<double3> lights, LookoutWishes wishes)
    {
        var off = 0.0;
        foreach (var light in lights)
        {
            var high = DetMath.Asin(Math.Clamp(double3.Dot(place, light), -1, 1));
            off = Math.Max(off, Math.Max(wishes.LowestLight - high, high - wishes.HighestLight));
        }

        return off;
    }

    private static double LightOf(double3 place, double3 heading, ReadOnlySpan<double3> lights, LookoutWishes wishes)
    {
        var off = OffLight(place, lights, wishes);
        if (off > 0)
        {
            // Daylight that is too low or too high is far better than the dark, and any light at the right height far better than that.
            var near = Math.Max(0, 1 - (off / NearLight));
            return (0.1 * near * near) + (0.001 * (1 - (off / Math.PI)));
        }

        var worst = 1.0;
        foreach (var light in lights)
        {
            var level = light - (place * double3.Dot(light, place));
            var ahead = double3.Dot(heading, level) / Math.Sqrt(Math.Max(double3.Dot(level, level), 1e-12));
            worst = Math.Min(worst, 1 - (ahead > 0 ? wishes.AgainstLight * ahead : wishes.WithLight * -ahead));
        }

        return worst;
    }

    // Light from the side, or north.
    private static double3 Across(double3 place, ReadOnlySpan<double3> lights)
    {
        if (!lights.IsEmpty)
        {
            var across = double3.Cross(place, lights[0]);
            if (double3.Dot(across, across) > 1e-6)
            {
                return SphereWays.Unit(across);
            }
        }

        return new Compass(place).Way(0);
    }

    private Along LookAlong(double3 place, double3 heading, double eye, ReadOnlySpan<double> rings, int stride, Span<byte> kinds)
    {
        var (line, near, high, tallest, volcano, reach, water, river, shore, deep) = (double.NegativeInfinity, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
        var (exact, end, isExact) = (ExactReach, Math.Min(Farthest, 0.3 * Radius), true);
        kinds.Clear();
        for (var ring = 0; ring < kinds.Length && rings[ring * stride] <= end; ring++)
        {
            var metres = rings[ring * stride];
            var at = SphereWays.Unit(place + (heading * (metres / Radius)));
            double level;
            double ground;
            if (metres <= exact)
            {
                ground = At(at, out level, out var isExactThere);
                isExact &= isExactThere;
            }
            else
            {
                ground = OnMap(at, out level);
            }
            var isWet = ground < level;

            // A river is narrower than a step. Its level goes on under its banks, so one that has it lies close by.
            if (!isWet && _exact.Length > 0 && metres <= exact && IsRiver(level) && ring > 0)
            {
                river += RiverBetween(place, heading, eye, rings[(ring - 1) * stride], metres, line);
            }

            var slope = Slope(isWet ? level : ground, eye, metres);
            shore = isWet ? level : shore;
            if (slope > line)
            {
                var seen = isWet && double.IsFinite(line) ? DetMath.Atan(slope) - DetMath.Atan(line) : 0;
                (water, river) = (water + seen, river + (seen > 0 && IsRiver(level) ? seen : 0));
                reach = !isWet && metres > FarFrom ? metres : reach;
                deep = !isWet && metres >= Near ? Math.Max(deep, -slope) : deep;
                line = slope;
            }

            tallest = metres >= TallFrom && slope >= line ? Math.Max(tallest, slope) : tallest;
            kinds[ring] = isWet ? Wet : slope >= line && (ground - shore) / metres > LeastIsland ? SeenLand : Land;
            if (metres < Near)
            {
                near = Math.Max(near, slope);
            }
            else
            {
                high = Math.Max(high, slope - near);
                volcano = _steep is not null && slope >= line && _steep[_grid.CellAt(at)] != 0 ? Math.Max(volcano, slope - near) : volcano;
            }
        }

        return new Along(DetMath.Atan(high), DetMath.Atan(tallest), DetMath.Atan(volcano), reach, water + (river > water ? river - water : 0), river, DetMath.Atan(near), DetMath.Atan(line), DetMath.Atan(deep), isExact);
    }

    // The angle that a river's water fills between two places on one way, as far as nothing nearer hides it.
    private double RiverBetween(double3 place, double3 heading, double eye, double from, double to, double line)
    {
        var seen = 0.0;
        for (var look = 1; look < RiverLooks; look++)
        {
            var metres = from + ((to - from) * look / RiverLooks);
            var at = SphereWays.Unit(place + (heading * (metres / Radius)));
            var ground = At(at, out var level);
            var isWet = ground < level;
            var slope = Slope(isWet ? level : ground, eye, metres);
            if (slope > line)
            {
                seen += isWet && double.IsFinite(line) ? DetMath.Atan(slope) - DetMath.Atan(line) : 0;
                line = slope;
            }
        }

        return seen;
    }

    // Seen over the horizon of level ground, from which the body falls away.
    private double Slope(double height, double eye, double metres) => ((height - eye) / metres) - (metres / (2 * Radius));

    private bool IsRiver(double level) => double.IsFinite(level) && level > (_hasSea ? 0 : double.NegativeInfinity);

    // Pieces of land that hang together all round, as they look from the place: with a bit for every way in which each is seen. The one with the
    // place in it is none.
    private static int FindIslands(Span<byte> kinds, int ways, ReadOnlySpan<double> rings, int stride, Span<Island> islands)
    {
        var count = rings.Length / stride;
        Span<short> open = stackalloc short[kinds.Length];
        for (var way = 0; way < ways; way++)
        {
            if (kinds[way * count] is Land or SeenLand)
            {
                Take(kinds, ways, count, way * count, open);
            }
        }

        var found = 0;
        for (var start = 0; start < kinds.Length; start++)
        {
            if (kinds[start] is not (Land or SeenLand) || Take(kinds, ways, count, start, open) is not { Shown: not 0 } piece)
            {
                continue;
            }

            // Steps far out pass over narrow parts of an island. So pieces side by side at much the same distance are one.
            for (var k = 0; k < found; k++)
            {
                if (IsOne(piece, islands[k], ways, rings, stride))
                {
                    piece = new Island(piece.Shown | islands[k].Shown, Math.Min(piece.Near, islands[k].Near), Math.Max(piece.Far, islands[k].Far));
                    islands[k] = islands[--found];
                    k = -1;
                }
            }

            if (found < islands.Length)
            {
                islands[found++] = piece;
            }
        }

        return found;
    }

    private static bool IsOne(in Island a, in Island b, int ways, ReadOnlySpan<double> rings, int stride)
    {
        var all = ways == 64 ? ulong.MaxValue : (1UL << ways) - 1;
        var beside = (a.Shown | (a.Shown << 1) | (a.Shown >> (ways - 1)) | (a.Shown >> 1) | (a.Shown << (ways - 1))) & all;
        return (beside & b.Shown) != 0 && rings[a.Near * stride] <= AsFar * rings[b.Far * stride] && rings[b.Near * stride] <= AsFar * rings[a.Far * stride];
    }

    // Takes a piece of land away, and says in which ways it was seen, and between which steps.
    private static Island Take(Span<byte> kinds, int ways, int count, int start, Span<short> open)
    {
        var (shown, near, far, left) = (0UL, int.MaxValue, 0, 1);
        See(start, kinds[start], ref shown, ref near, ref far);
        (open[0], kinds[start]) = ((short)start, Wet);
        while (left > 0)
        {
            var cell = open[--left];
            var (way, ring) = (cell / count, cell % count);
            for (var turn = -1; turn <= 1; turn++)
            {
                for (var step = -1; step <= 1; step++)
                {
                    var next = (((way + turn + ways) % ways) * count) + ring + step;
                    if (ring + step < 0 || ring + step >= count || kinds[next] is not (Land or SeenLand))
                    {
                        continue;
                    }

                    See(next, kinds[next], ref shown, ref near, ref far);
                    (kinds[next], open[left++]) = (Wet, (short)next);
                }
            }
        }

        return new Island(shown, near, far);

        void See(int cell, byte kind, ref ulong shown, ref int near, ref int far)
        {
            if (kind == SeenLand)
            {
                (shown, near, far) = (shown | (1UL << (cell / count)), Math.Min(near, cell % count), Math.Max(far, cell % count));
            }
        }
    }

    private static double[] FineRings()
    {
        var rings = new List<double> { First, 30 };
        for (var metres = 60.0; metres <= Farthest; metres = metres < EvenTo ? metres + Even : metres * (metres < FineTo ? WiderFine : WiderFar))
        {
            rings.Add(metres);
        }

        return [.. rings];
    }

    private static double[] Rings()
    {
        var rings = new List<double>();
        for (var metres = First; metres <= Farthest; metres *= metres < FarFrom ? Wider : WiderFar)
        {
            rings.Add(metres);
        }

        return [.. rings];
    }

    // The map's lakes have no water yet (W5g), so they are none here either: only what a Surface has counts.
    private double OnMap(double3 direction, out double level)
    {
        level = _hasSea ? 0 : double.NegativeInfinity;
        return _map.Height(direction);
    }
}

/// <summary>What one way shows; angles in radians, lengths in metres.</summary>
internal readonly record struct Along(double Stands, double Tallest, double Volcano, double Reach, double Water, double River, double Hidden, double Skyline, double Below, bool IsExact);

/// <summary>A piece of land across the water: a bit for each way in which it is seen, and its nearest and farthest step seen.</summary>
internal readonly record struct Island(ulong Shown, int Near, int Far);

/// <summary>Level directions at a place.</summary>
[Deterministic]
internal readonly struct Compass
{
    private readonly double3 _east;
    private readonly double3 _north;

    public Compass(double3 up)
    {
        _east = SphereWays.Unit(double3.Cross(Math.Abs(up.Z) < 0.99 ? new double3(0, 0, 1) : new double3(1, 0, 0), up));
        _north = double3.Cross(up, _east);
    }

    /// <summary>A share of the way round, from north over east.</summary>
    public double3 Way(double share)
    {
        var angle = share * 2 * Math.PI;
        return (_north * DetMath.Cos(angle)) + (_east * DetMath.Sin(angle));
    }
}
