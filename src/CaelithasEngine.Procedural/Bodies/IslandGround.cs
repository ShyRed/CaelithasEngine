using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Bodies.SphereWays;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The islands of a body's <see cref="Archipelagos"/> on its ground: hill country whose floor lies under the sea.</summary>
/// <remarks>
/// <para>
/// In an archipelago the ground goes over from the map's smooth one to hills of a fractal, <c>tall · (shape(noise) − level)</c>. The level is
/// the one that so much of the noise stands above as there is to be land, found by counting, and so neither heights nor clumps change the
/// share of land: <see cref="IslandShape.Clumping"/> and <see cref="IslandShape.SizeSpread"/> move the level from place to place, <see cref="IslandShape.Unevenness"/> multiplies all,
/// depths too. The shape makes tops steep and floors broad, or few islands would be seen from another.
/// </para>
/// <para>
/// It ends where the map nears the sea's level, so the mainland, with its rivers, is as it would be without.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class IslandGround
{
    // Metres of a hill for 1 of the shape, on a body like Earth, metres between hills, and how much each finer size adds. From the counts in
    // docs/design/body-landforms.md.
    private const double Tall = 330;
    private const double Between = 4_000;
    private const double Gain = 0.6;
    private const double FineGain = 0.45;
    private const int Sizes = 6;

    // The sizes from here to there, 2 km to 250 m, are ridges: crests where the noise passes 0. So they run out into headlands with bays between,
    // where plain noise gives cushions. A crest is this round, and the middle of what is left stands at 0.
    private const int FirstRidge = 1;
    private const int LastRidge = 4;
    private const double Crest = 0.003;
    private const double Middle = 0.24;

    // Hills closer together than usual get so many times as steep at most: a twentieth of the land is then steeper than some 32 degrees.
    private const double Steepest = 1.5;

    // How round the shape is about 0, and how deep the sea's floor lies for a hollow as deep as a hill is high.
    private const double Round = 0.1;
    private const double Hollow = 0.35;

    // Clumps and stretches of one height: metres across a lattice cell, and how much they count.
    private const double ClumpWay = 18_000;
    private const double Clump = 0.42;
    private const double HeightWay = 9_000;

    // What makes islands unlike in size: broad swells of the floor, the widest, how many sizes, and how much each finer one adds. All alike: then
    // the number of islands falls with their size as on Earth.
    private const double SwellWay = 64_000;
    private const int Swells = 4;
    private const double SwellGain = 1;

    // How much deeper the floor lies at an archipelago's edge, for 1 of the shape: hardly any island is left there. And from what share of
    // the map's layer on the ground is all the islands'.
    private const double Thin = 0.4;
    internal const double Whole = 0.2;
    private const double LeastTall = 0.12;
    private const double MoreTall = 1.7;

    // Cliffs: how high, over how many metres of the ground's own rise they stand, so that they are no walls, and metres across a stretch of them.
    private const double Cliff = 50;
    private const double CliffFoot = 3;
    private const double CliffShare = 0.2;
    private const double CliffWay = 3_000;

    // Buttresses and clefts in them: the widest, how many sizes, and how far they bring the face forward or back, as a share of the way up to it.
    private const double RibWay = 260;
    private const int Ribs = 3;
    private const double Rib = 0.7;

    // The least a rib leaves of the ground's own rise, of 1.
    private const double LeastForward = 0.2;

    // Where the map lies less deep than the first it is all the mainland's, from the second on all the islands', in metres.
    private const double Shore = 8;
    private const double Free = 40;

    // How strong the land's own noise is on the islands, which makes small hills and gullies there, and from what height on in full: none at the
    // water, or it would make other islands. In metres on a body like Earth.
    private const double OwnNoise = 120;
    private const double OwnFrom = 80;

    // Places the level is found from.
    private const int Counted = 4_096;

    private readonly BodyGrid _grid;
    private readonly BodyField _map;
    private readonly BodyField _share;
    private readonly bool[] _near;
    private readonly Fbm[] _hills = new Fbm[Sizes];
    private readonly double[] _shares = new double[Sizes];
    private readonly Fbm _clumps;
    private readonly Fbm _swells;
    private readonly double _spread;
    private readonly Fbm _heights;
    private readonly Fbm _cliffs;
    private readonly Fbm _ribs;

    // All of them again, eight at once: the hills, then clumps and heights; and the swells, then cliffs and ribs.
    private readonly EightNoises _shapes;
    private readonly EightNoises _details;
    private const int Clumps = Sizes, Heights = Sizes + 1, Cliffs = Swells, FirstRib = Swells + 1;
    private readonly double _tall;
    private readonly double _cliff;
    private readonly double _cliffFoot;
    private readonly double _cliffWide;
    private readonly double _level;
    private readonly double _clumping;
    private readonly double _unevenness;
    private readonly double _shore;
    private readonly double _free;
    private readonly double _ownNoise;
    private readonly double _ownFrom;
    private readonly BodyLayer<byte> _layer;
    private readonly (double3 Place, double Reach, double Times)[] _pins;
    private readonly double _mostTimes = 1;

    private IslandGround(in BodyRecipe recipe, BodyMap map, BodyLayer<byte> layer, BodyField ground, in LandformParameters asked, double scale)
    {
        (_grid, _map) = (map.Grid, ground);
        var share = new float[_grid.Count];
        for (var cell = 0; cell < share.Length; cell++)
        {
            share[cell] = layer[cell] / 255f;
        }

        _share = new BodyField(new BodyMap(_grid, new BodyLayer<float>(Archipelagos.Layer, share)), Archipelagos.Layer);
        _near = Near(_grid, layer);
        var (shape, size) = (asked.Islands, SizeOf(recipe.Radius));
        var own = recipe.Seed.Derive("islands");
        for (var k = 0; k < Sizes; k++)
        {
            _hills[k] = new Fbm(own.Derive("hills").At((ulong)k), 1, recipe.Radius * (1 << k) / (Between * size * shape.Spacing), 1);
            _shares[k] = k == 0 ? 1 : _shares[k - 1] * (k < LastRidge ? Gain : FineGain);
        }

        _clumps = new Fbm(own.Derive("clumps"), 1, recipe.Radius / (ClumpWay * size), 1);
        _swells = new Fbm(own.Derive("swells"), Swells, recipe.Radius / (SwellWay * size), 1, 0, SwellGain, 0);
        _spread = shape.SizeSpread;
        _heights = new Fbm(own.Derive("heights"), 1, recipe.Radius / (HeightWay * size), 1);
        _cliffs = new Fbm(own.Derive("cliffs"), 1, recipe.Radius / (CliffWay * size), 1);
        _ribs = new Fbm(own.Derive("ribs"), Ribs, recipe.Radius / (RibWay * size), Rib, 0, Gain, 0);
        _shapes = new EightNoises([(_hills[0], 0), (_hills[1], 0), (_hills[2], 0), (_hills[3], 0), (_hills[4], 0), (_hills[5], 0), (_clumps, 0), (_heights, 0)]);
        _details = new EightNoises([(_swells, 0), (_swells, 1), (_swells, 2), (_swells, 3), (_cliffs, 0), (_ribs, 0), (_ribs, 1), (_ribs, 2)]);

        // Low islands have low cliffs and small hills.
        var low = Math.Min(1, shape.Height);
        (_cliff, _cliffFoot) = (Cliff * size * scale * shape.Cliffs * low, CliffFoot * size * scale);
        _cliffWide = CliffWide * size / recipe.Radius;
        _tall = Tall * size * scale * Math.Min(shape.Height, Steepest * shape.Spacing);
        (_clumping, _unevenness) = (Clump * shape.Clumping, shape.Unevenness);
        (_shore, _free) = (Shore * size, Free * size);
        (_ownNoise, _ownFrom, _layer) = (OwnNoise * size * scale * low, OwnFrom * size * scale, layer);
        _level = LevelFor(shape.Land);

        var pins = new List<(double3, double, double)>();
        foreach (var pin in asked.Pins)
        {
            if (pin.Kind == LandformKind.Archipelago && pin.Height is { } height && _tall > 0)
            {
                var times = height / (HighestOf * _tall);
                pins.Add((PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees), (pin.Width / recipe.Radius ?? Archipelagos.UsualWidth) / 2, times));
                _mostTimes = Math.Max(_mostTimes, times);
            }
        }

        _pins = [.. pins];
        All = Within((0, 1), HillsIn(default, double.MaxValue), FloorIn(default, double.MaxValue), (0, 1), (0, 0));
    }

    // The highest top of a group for 1 of the hills' height.
    private const double HighestOf = 0.85;

    /// <summary>Those of a map; null where it has none.</summary>
    /// <param name="recipe">What the map was made from.</param>
    /// <param name="map">Of the whole body.</param>
    /// <param name="ground">Its smooth heights.</param>
    public static IslandGround? Of(in BodyRecipe recipe, BodyMap map, BodyField ground)
    {
        if (map.Find<byte>(Archipelagos.Layer) is not { } layer)
        {
            return null;
        }

        var body = new BodyInput(recipe);
        return LandformParameters.Of(body) is { } asked ? new IslandGround(recipe, map, layer, ground, asked, HeightStage.ScaleOf(body)) : null;
    }

    /// <summary>How large lengths and heights of islands are against those on Earth: they shrink with a small body, and don't grow with a
    /// large one.</summary>
    public static double SizeOf(double radius) => Math.Min(1, radius / 6_371_000);

    /// <summary>Gives the cells of the archipelagos the strength of the islands' own noise.</summary>
    /// <param name="strengths">Of the noise in each cell of the map.</param>
    public void Strengthen(float[] strengths)
    {
        for (var cell = 0; cell < strengths.Length; cell++)
        {
            strengths[cell] = (float)(strengths[cell] + ((_ownNoise - strengths[cell]) * Math.Min(1, _layer[cell] / (255.0 * Whole))));
        }
    }

    /// <summary>Bounds on the ground in an archipelago, in metres.</summary>
    public HeightRange All { get; }

    /// <summary>What they add at a place, in metres.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="noise">How strong the noise is there, in metres.</param>
    /// <param name="kept">How much of it counts: none in the sea between islands and at their shores, and on them no more than is their own. At
    /// the rim of an archipelago it is that of the ground beside it, which may be mountains: an island would be a pillar.</param>
    [HotPath]
    public double Rise(double3 place, double noise, out double kept)
    {
        kept = 1;
        if (!_near[_grid.CellAt(place)])
        {
            return 0;
        }

        var (map, inside) = (_map.Sample(place), _share.Sample(place));
        var share = HillNoise.Ease(inside / Whole) * HillNoise.Ease((-map - _shore) / (_free - _shore));
        if (share <= 0)
        {
            return 0;
        }

        var edge = Math.Max(0, 1 - inside);
        var (shapes, details) = (_shapes.At(place), _details.At(place));
        var over = Shape(Hills(shapes)) - _level + Floor(shapes, details) - (Thin * edge * edge);
        var times = TimesAt(place, shapes.GetElement(Heights));
        var ground = _tall * times * over;
        kept = 1 - (share * (1 - (HillNoise.Ease(ground / _ownFrom) * (noise > _ownNoise ? _ownNoise / noise : 1))));
        if (ground > 0 && _cliff > 0)
        {
            var cliff = _cliff * times * HillNoise.Ease(0.4 + (1.6 * details.GetElement(Cliffs)));
            ground += cliff * HillNoise.Ease(ground * Math.Max(LeastForward, 1 + RibsOf(details)) / (_cliffFoot + (CliffShare * cliff)));
        }

        return share * (ground - map);
    }

    /// <summary>The same, with how both change, per unit of direction.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="map">The map's smooth height there, which who asks has read already.</param>
    /// <param name="mapSlope">How that changes.</param>
    /// <param name="noise">How strong the noise is there, in metres.</param>
    /// <param name="noiseSlope">How that changes.</param>
    /// <param name="kept">How much of it counts.</param>
    /// <param name="slope">How what they add changes.</param>
    /// <param name="keptSlope">How <paramref name="kept"/> does.</param>
    [HotPath]
    public double Rise(double3 place, double map, double3 mapSlope, double noise, double3 noiseSlope, out double kept, out double3 slope, out double3 keptSlope)
    {
        (kept, slope, keptSlope) = (1, default, default);
        if (!_near[_grid.CellAt(place)])
        {
            return 0;
        }

        var inside = _share.Sample(place, out var insideSlope);
        var (i, t) = (Math.Clamp(inside / Whole, 0, 1), Math.Clamp((-map - _shore) / (_free - _shore), 0, 1));
        var (among, ease) = (HillNoise.Ease(inside / Whole), HillNoise.Ease((-map - _shore) / (_free - _shore)));
        var share = among * ease;
        var shareSlope = (insideSlope * (6 * i * (1 - i) / Whole * ease)) - (mapSlope * (among * 6 * t * (1 - t) / (_free - _shore)));
        if (share <= 0)
        {
            return 0;
        }

        var (shapes, details) = (_shapes.At(place, out var shapeSlopes), _details.At(place, out var detailSlopes));
        var hills = Hills(shapes, shapeSlopes, out var overSlope);
        var edge = Math.Max(0, 1 - inside);
        var over = Shape(hills) - _level + Floor(shapes, details, shapeSlopes, detailSlopes, out var floorSlope) - (Thin * edge * edge);
        overSlope = (overSlope * ShapeSlope(hills)) + floorSlope + (insideSlope * (2 * Thin * edge));

        var times = TimesAt(place, shapes.GetElement(Heights), shapeSlopes[Heights], out var timesSlope);
        var ground = _tall * times * over;
        var groundSlope = ((overSlope * times) + (timesSlope * over)) * _tall;
        var part = Math.Clamp(ground / _ownFrom, 0, 1);
        var own = HillNoise.Ease(part);
        var (least, leastSlope) = noise > _ownNoise ? (_ownNoise / noise, noiseSlope * (-_ownNoise / (noise * noise))) : (1, default);
        kept = 1 - (share * (1 - (own * least)));
        keptSlope = (groundSlope * (share * least * 6 * part * (1 - part) / _ownFrom)) + (leastSlope * (share * own)) - (shareSlope * (1 - (own * least)));
        if (ground > 0 && _cliff > 0)
        {
            var c = Math.Clamp(0.4 + (1.6 * details.GetElement(Cliffs)), 0, 1);
            var eased = HillNoise.Ease(c);
            var cliff = _cliff * times * eased;
            var cliffSlope = ((detailSlopes[Cliffs] * (times * 1.6 * 6 * c * (1 - c))) + (timesSlope * eased)) * _cliff;
            var foot = _cliffFoot + (CliffShare * cliff);
            var forward = 1 + RibsOf(details);
            (forward, var ribSlope) = forward > LeastForward ? (forward, detailSlopes[FirstRib] + detailSlopes[FirstRib + 1] + detailSlopes[FirstRib + 2]) : (LeastForward, default);
            var up = Math.Min(1, ground * forward / foot);
            var (stands, rises) = (HillNoise.Ease(ground * forward / foot), 6 * up * (1 - up) / foot);
            groundSlope += (cliffSlope * stands) + (((groundSlope * forward) + (ribSlope * ground) - (cliffSlope * (CliffShare * ground * forward / foot))) * (cliff * rises));
            ground += cliff * stands;
        }

        slope = (shareSlope * (ground - map)) + ((groundSlope - mapSlope) * share);
        return share * (ground - map);
    }

    /// <summary>How much of the land's own detail a place keeps, 0 to 1: all of it far off, none among the islands. What
    /// <see cref="Rise(double3, double, out double)"/> says counts the islands' own too.</summary>
    /// <param name="place">A unit direction.</param>
    [HotPath]
    public double Kept(double3 place) =>
        _near[_grid.CellAt(place)] ? 1 - (HillNoise.Ease(_share.Sample(place) / Whole) * HillNoise.Ease((-_map.Sample(place) - _shore) / (_free - _shore))) : 1;

    /// <summary>Whether they change anything in a Node.</summary>
    [HotPath]
    public bool Reaches(NodeId node) => _share.Range(node).Max > 0;

    /// <summary>Bounds on what they add in a Node.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="centre">Its middle.</param>
    /// <param name="reach">From there to its farthest place, as a chord.</param>
    [HotPath]
    public HeightRange Range(NodeId node, double3 centre, double reach)
    {
        var share = _share.Range(node);
        return share.Max <= 0 ? default
            : Within((Math.Max(0, share.Min), Math.Min(1, share.Max)), HillsIn(centre, reach), FloorIn(centre, reach), Eased(_heights.Range(centre, reach)), _map.Range(node));
    }

    /// <summary>How far a grid can miss them in a Node, in metres.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="level">The grid's.</param>
    [HotPath]
    public double ErrorIn(NodeId node, int level)
    {
        var (_, most) = _share.Range(node);
        if (most <= 0)
        {
            return 0;
        }

        // Low stretches ask for little, and a small Node lies in one or not.
        var centre = RockyGround.Centre(node, out var reach);
        var isSmall = reach * _hills[0].Frequency < 1;
        var times = _mostTimes * (isSmall ? Times(Eased(_heights.Range(centre, reach)).Max) : Times(1));

        // Of each size what a straight line misses of the most curved wave, no more than the wave is high.
        var spacing = Math.PI / 2 / ((long)SurfaceChunk.Quads << level);
        var sum = 0.0;
        for (var k = 0; k < Sizes; k++)
        {
            // Of a crest it misses more, and that by how wide the grid is: worked out for a noise that climbs by 2 a wave; it seldom climbs more.
            var step = spacing * _hills[k].Frequency;
            sum += _shares[k] * Math.Min(0.7, k is >= FirstRidge and <= LastRidge ? Math.Min(2.3 * step, 36 * step * step) : 2.5 * step * step);
        }

        // And of a cliff nearly half where the grid is about as wide as it or wider, but only in a Node with a shore. How that falls with a
        // finer grid is measured, on 1,200 Nodes a level: ribs bend a cliff more than its height tells.
        var cliff = _cliff * times;
        if (cliff > 0 && isSmall)
        {
            var (hills, floor) = (HillsIn(centre, reach), FloorIn(centre, reach));
            var (low, high) = (Shape(hills.Min) - _level + floor.Min - Thin, Shape(hills.Max) - _level + floor.Max);
            cliff = high > 0 && low * _tall * times < 5 * (_cliffFoot + (CliffShare * cliff)) ? cliff : 0;
        }

        var wide = spacing / _cliffWide;
        return HillNoise.Ease(most / Whole) * ((_tall * times * UsualSlope * sum) + (cliff * Math.Min(0.45, Math.Max(0.35 * wide, Math.Min(1.2 * wide, 7 * wide * wide)))));
    }

    private const double UsualSlope = 1.3;

    // Metres from a cliff's foot to its top, on a body like Earth.
    private const double CliffWide = 25;

    // From what they add at least and at most of all it is made of.
    private HeightRange Within((double Min, double Max) inside, (double Min, double Max) hills, (double Min, double Max) floor, (double Min, double Max) eased, (double Min, double Max) map)
    {
        var (outer, inner) = (1 - inside.Min, 1 - inside.Max);
        var (low, high) = (Shape(hills.Min) - _level + floor.Min - (Thin * outer * outer), Shape(hills.Max) - _level + floor.Max - (Thin * inner * inner));
        var (least, most) = (Times(eased.Min) * Math.Min(1, LeastPin()), Times(eased.Max) * _mostTimes);
        (low, high) = (_tall * low * (low < 0 ? most : least), _tall * high * (high > 0 ? most : least));
        (low, high) = (low - map.Max, high - map.Min);

        high += high + map.Min > 0 ? _cliff * most : 0;

        // Near the mainland they have no share at all.
        var (none, all) = (map.Max > -_free ? 0 : HillNoise.Ease(inside.Min / Whole), HillNoise.Ease(inside.Max / Whole));
        return new HeightRange(low * (low < 0 ? all : none), high * (high > 0 ? all : none));
    }

    private double LeastPin()
    {
        var least = 1.0;
        foreach (var pin in _pins)
        {
            least = Math.Min(least, pin.Times);
        }

        return least;
    }

    // How far the floor stands up or down from place to place: clumps, and what makes islands unlike in size.
    private double Floor(in Vector512<double> shapes, in Vector512<double> details) =>
        (_clumping * shapes.GetElement(Clumps)) + (_spread * SwellsOf(details));

    private double Floor(
        in Vector512<double> shapes, in Vector512<double> details, in EightNoises.Slopes shapeSlopes, in EightNoises.Slopes detailSlopes, out double3 slope)
    {
        slope = (shapeSlopes[Clumps] * _clumping) + ((detailSlopes[0] + detailSlopes[1] + detailSlopes[2] + detailSlopes[3]) * _spread);
        return Floor(shapes, details);
    }

    private static double SwellsOf(in Vector512<double> details) => details.GetElement(0) + details.GetElement(1) + details.GetElement(2) + details.GetElement(3);

    private static double RibsOf(in Vector512<double> details) => details.GetElement(FirstRib) + details.GetElement(FirstRib + 1) + details.GetElement(FirstRib + 2);

    private (double Min, double Max) FloorIn(double3 centre, double reach)
    {
        var (clumps, swells) = (_clumps.Range(centre, reach), _swells.Range(centre, reach));
        return ((_clumping * clumps.Min) + (_spread * swells.Min), (_clumping * clumps.Max) + (_spread * swells.Max));
    }

    // The hills' noise: a sum of sizes, some of them ridges.
    private double Hills(in Vector512<double> shapes)
    {
        var sum = 0.0;
        for (var k = 0; k < Sizes; k++)
        {
            var noise = shapes.GetElement(k);
            sum += _shares[k] * (k is >= FirstRidge and <= LastRidge ? 2 * (Middle - Math.Sqrt((noise * noise) + Crest)) : noise);
        }

        return sum;
    }

    private double Hills(in Vector512<double> shapes, in EightNoises.Slopes slopes, out double3 slope)
    {
        var sum = 0.0;
        slope = default;
        for (var k = 0; k < Sizes; k++)
        {
            var (noise, rises) = (shapes.GetElement(k), slopes[k]);
            if (k is >= FirstRidge and <= LastRidge)
            {
                var size = Math.Sqrt((noise * noise) + Crest);
                (noise, rises) = (2 * (Middle - size), rises * (-2 * noise / size));
            }

            sum += _shares[k] * noise;
            slope += rises * _shares[k];
        }

        return sum;
    }

    private (double Min, double Max) HillsIn(double3 centre, double reach)
    {
        var (least, most) = (0.0, 0.0);
        for (var k = 0; k < Sizes; k++)
        {
            var (low, high) = _hills[k].Range(centre, reach);
            if (k is >= FirstRidge and <= LastRidge)
            {
                var (near, far) = (low <= 0 && high >= 0 ? 0 : Math.Min(Math.Abs(low), Math.Abs(high)), Math.Max(Math.Abs(low), Math.Abs(high)));
                (low, high) = (2 * (Middle - Math.Sqrt((far * far) + Crest)), 2 * (Middle - Math.Sqrt((near * near) + Crest)));
            }

            (least, most) = (least + (_shares[k] * low), most + (_shares[k] * high));
        }

        return (least - 1e-12, most + 1e-12);
    }

    // From how high the noise stands to how high the ground does. Its slope is even at 0.
    private static double Shape(double noise)
    {
        var size = Math.Abs(noise);
        var shape = size * size / Math.Sqrt(size + Round);
        return noise < 0 ? -Hollow * shape : shape;
    }

    private static double ShapeSlope(double noise)
    {
        var size = Math.Abs(noise);
        var over = size + Round;
        return size * ((1.5 * size) + (2 * Round)) / (over * Math.Sqrt(over)) * (noise < 0 ? Hollow : 1);
    }

    // Times how high hills are, by a noise that has been eased.
    private double Times(double eased) => 1 + (_unevenness * (LeastTall + (MoreTall * eased * eased) - 1));

    private static (double Min, double Max) Eased((double Min, double Max) noise) => (HillNoise.Ease(0.5 + (1.4 * noise.Min)), HillNoise.Ease(0.5 + (1.4 * noise.Max)));

    private double TimesAt(double3 place, double height)
    {
        var times = _unevenness > 0 ? Times(HillNoise.Ease(0.5 + (1.4 * height))) : 1;
        var own = 1.0;
        foreach (ref readonly var pin in _pins.AsSpan())
        {
            own += (pin.Times - own) * HillNoise.Ease(5 * (1 - (Math.Sqrt(Square(place - pin.Place)) / pin.Reach)));
        }

        return times * own;
    }

    private double TimesAt(double3 place, double height, double3 heightSlope, out double3 slope)
    {
        var times = 1.0;
        slope = default;
        if (_unevenness > 0)
        {
            var t = Math.Clamp(0.5 + (1.4 * height), 0, 1);
            var eased = HillNoise.Ease(t);
            times = Times(eased);
            slope = heightSlope * (_unevenness * MoreTall * 2 * eased * 6 * t * (1 - t) * 1.4);
        }

        // Where two pinned ones overlap the later one's height counts.
        var (own, ownSlope) = (1.0, default(double3));
        foreach (ref readonly var pin in _pins.AsSpan())
        {
            var away = place - pin.Place;
            var far = Math.Sqrt(Square(away));
            var t = Math.Clamp(5 * (1 - (far / pin.Reach)), 0, 1);
            var part = HillNoise.Ease(t);
            ownSlope *= 1 - part;
            if (t is > 0 and < 1)
            {
                ownSlope -= away * ((pin.Times - own) * 6 * t * (1 - t) * 5 / (pin.Reach * far));
            }

            own += (pin.Times - own) * part;
        }

        slope = (slope * own) + (ownSlope * times);
        return times * own;
    }

    // By counting over places all round the body.
    private double LevelFor(double land)
    {
        var all = new double[Counted];
        for (var k = 0; k < all.Length; k++)
        {
            var place = Anywhere(Seed.From(1).At((ulong)k));
            var (shapes, details) = (_shapes.At(place), _details.At(place));
            all[k] = Shape(Hills(shapes)) + Floor(shapes, details);
        }

        Array.Sort(all);
        return all[Math.Clamp((int)((1 - land) * Counted), 0, Counted - 1)];
    }

    // Cells whose places can read a share above 0: those of an archipelago and two around, at a cube's corner too.
    private static bool[] Near(BodyGrid grid, BodyLayer<byte> layer)
    {
        var near = new bool[grid.Count];
        for (var cell = 0; cell < near.Length; cell++)
        {
            near[cell] = layer[cell] != 0;
        }

        for (var round = 0; round < 2; round++)
        {
            var before = near.AsSpan().ToArray();
            for (var cell = 0; cell < near.Length; cell++)
            {
                for (var slot = 0; slot < BodyGrid.Slots && !near[cell]; slot++)
                {
                    near[cell] = grid.Neighbour(cell, slot) is >= 0 and var other && before[other];
                }
            }
        }

        return near;
    }
}
