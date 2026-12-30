using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Lakes in the ground: which are near a place, how far inside or outside it lies, and how ground and rivers go over into them.</summary>
/// <remarks>
/// <para>
/// A lake is a level and the cells it covers, whoever says which: the coarse map's lakes, a region's hollows, a crater's floor. Each counts at a
/// place by the smooth weights of its cells there (<see cref="BodyField.CellsAt"/>), 1 far inside and 0 a cell and a half away. Its shore is where
/// that is <see cref="Shore"/>, so shores run smoothly over the grid.
/// </para>
/// <para>
/// <b>Two lakes never touch:</b> at least one dry cell lies between. A flood finds them so, and <see cref="HeldWaters.MayBeWet"/> keeps beds so. So where one's level holds, no other one has a say,
/// and nothing has to be picked.
/// </para>
/// <para>Immutable, and any thread may ask. A place far from every lake costs one look at a bit.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class LakeField
{
    /// <summary>The weight at a lake's shore, but for hills. Under a half, so that cells that touch at a corner only are one water; a cell alone still
    /// has 0.56 in its middle.</summary>
    public const double Shore = 0.42;

    /// <summary>From this weight on a river has the lake's level, and all ground but its bed lies above that outside.</summary>
    public const double Holds = 0.34;

    /// <summary>Below this one a river is as high as it was, and smooth ground goes back to its own.</summary>
    public const double Free = 0.14;

    // How high smooth ground stands over the level where the hold ends, and how deep below it lies in the middle, in metres of a body of Earth's
    // cells. Outside that is one in sixty.
    private const double Bank = 80;
    private const double Floor = 40;

    // How strong the noise may be right at a shore, which makes bays and islands of some metres; and how deep hills reach under the smooth ground
    // for each metre of it, with their gullies.
    private const double AtShore = 17;
    private const double HillsReach = 0.82;

    private const int PageSide = BakeRegions.Fineness;

    private readonly BodyGrid _grid;
    private readonly double[] _levels;
    private readonly float[]? _frozen;
    private readonly double _size;
    private readonly int _pages;

    // A bit for each page of cells that lies in a lake or beside one; the lake of each cell in those that have any.
    private readonly ulong[] _near;
    private readonly Dictionary<int, short[]> _lakes = [];
    private readonly Dictionary<NodeId, (double Lowest, double Highest)> _nodes = [];

    /// <param name="grid">The whole body's cells that the lakes are given in.</param>
    /// <param name="levels">Each lake's level, in metres above the sea.</param>
    /// <param name="cells">The cells each covers, by its place in <paramref name="levels"/>.</param>
    /// <param name="size">Metres of the body for one of a body of Earth's cells (<see cref="RiverField.Size"/>).</param>
    /// <param name="frozen">For how much of the year each is frozen, 0 to 1; null for never.</param>
    /// <exception cref="ArgumentException">More lakes than there is room for, or a cell in two of them.</exception>
    public LakeField(BodyGrid grid, double[] levels, IEnumerable<(int Cell, int Lake)> cells, double size, float[]? frozen = null)
    {
        if (levels.Length > short.MaxValue)
        {
            throw new ArgumentException($"Expected at most {short.MaxValue} lakes, but got {levels.Length}. Split them over several fields.", nameof(levels));
        }

        (_grid, _levels, _frozen, _size, _pages) = (grid, levels, frozen, size, grid.Size / PageSide);
        _near = new ulong[((6 * _pages * _pages) + 63) / 64];
        var last = System.Numerics.BitOperations.Log2((uint)grid.Size);
        var nodes = new List<NodeId>();
        foreach (var (cell, lake) in cells)
        {
            var (face, x, y) = grid.Place(cell);
            var page = PageOf(face, x, y, out var at);
            if (!_lakes.TryGetValue(page, out var held))
            {
                _lakes.Add(page, held = new short[PageSide * PageSide]);
            }

            if (held[at] != 0 && held[at] != lake + 1)
            {
                throw new ArgumentException($"Cell {cell} is in lakes {held[at] - 1} and {lake}. A cell has one level.", nameof(cells));
            }

            held[at] = (short)(lake + 1);

            // Over a face's edge the cells beside lie turned, so they are asked for and not worked out. Reads near a cube corner reach a cell more.
            for (var j = -2; j <= 2; j++)
            {
                for (var i = -2; i <= 2; i++)
                {
                    if (BodyGrid.Number(face, x + i, y + j, grid.Size) is >= 0 and var beside)
                    {
                        var (f, u, v) = grid.Place(beside);
                        var other = PageOf(f, u, v, out _);
                        _near[other / 64] |= 1UL << (other % 64);
                        Join(new NodeId(f, last, u, v), levels[lake], levels[lake]);
                    }
                }
            }
        }

        // Level by level upwards: a Node's own are all there once the first of the next coarser level comes.
        for (var k = 0; k < nodes.Count; k++)
        {
            if (nodes[k].Level > 0)
            {
                var (lowest, highest) = _nodes[nodes[k]];
                Join(nodes[k].Parent, lowest, highest);
            }
        }

        void Join(NodeId node, double lowest, double highest)
        {
            ref var held = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_nodes, node, out var isThere);
            held = isThere ? (Math.Min(held.Lowest, lowest), Math.Max(held.Highest, highest)) : (lowest, highest);
            if (!isThere)
            {
                nodes.Add(node);
            }
        }
    }

    /// <summary>The lakes every Bake Region holds, on fine cells: where rivers end and begin.</summary>
    /// <param name="map">The body's coarse map.</param>
    /// <param name="waters">Its waters.</param>
    /// <param name="ground">Coarse ground on fine cells, as <paramref name="waters"/> were made from.</param>
    /// <param name="size">As for the constructor.</param>
    /// <param name="lapse">Colder by this with each metre of height.</param>
    public static LakeField Of(BodyMap map, HeldWaters waters, FineGround ground, double size, double lapse)
    {
        var fine = BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness);
        var levels = new List<double>();
        var cells = new List<(int, int)>();
        var numbers = new Dictionary<int, int>();
        foreach (var lake in Lake.Of(map))
        {
            numbers.Add(lake.Id, levels.Count);
            levels.Add(0);
        }

        var lakes = map.Find<int>(DrainageStage.Lake);
        for (var block = 0; numbers.Count > 0 && block < map.Grid.Count; block++)
        {
            if (lakes![block] < 0)
            {
                continue;
            }

            // As the waters have it: a dry basin's is found on fine cells, and the map's is only about right. NaN for a dry bed, which has no cell.
            levels[numbers[lakes[block]]] = waters.LakeIn(block);
            var (face, x, y) = fine.Place(waters.FirstCellOf(block));
            for (var k = 0; k < BakeRegions.Fineness * BakeRegions.Fineness; k++)
            {
                var cell = BodyGrid.Number(face, x + (k % BakeRegions.Fineness), y + (k / BakeRegions.Fineness), fine.Size);
                if (waters.At(cell, ground.At(cell), out _) == Water.Lake)
                {
                    cells.Add((cell, numbers[lakes[block]]));
                }
            }
        }

        return new LakeField(fine, [.. levels], cells, size, FrozenOf(map, numbers, levels, lapse));
    }

    // For how much of the year the air over each is colder than 0 °C, by the mean of its cells of the map.
    private static float[] FrozenOf(BodyMap map, Dictionary<int, int> numbers, List<double> levels, double lapse)
    {
        var (sums, cells) = (new double3[levels.Count], new int[levels.Count]);
        var frozen = new float[levels.Count];
        if (map.Find<float>(Climate.ClimateStage.Temperature) is not { } mean || levels.Count == 0)
        {
            return frozen;
        }

        var (cosine, sine, lakes) = (map.Layer<float>(Climate.ClimateStage.Cosine), map.Layer<float>(Climate.ClimateStage.Sine), map.Layer<int>(DrainageStage.Lake));
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            if (lakes[cell] >= 0)
            {
                var lake = numbers[lakes[cell]];
                sums[lake] += new double3(mean[cell], cosine[cell], sine[cell]);
                cells[lake]++;
            }
        }

        for (var lake = 0; lake < frozen.Length; lake++)
        {
            // A dry bed has no level, and nothing asks for it.
            var year = sums[lake] * (1.0 / Math.Max(1, cells[lake]));
            var (warm, swing) = (year.X - Climate.BodyClimate.Freezing - (lapse * Math.Max(0, levels[lake])), Math.Sqrt((year.Y * year.Y) + (year.Z * year.Z)));
            frozen[lake] = double.IsNaN(warm) || warm >= swing ? 0 : warm <= -swing ? 1 : (float)(0.5 - (DetMath.Asin(warm / swing) / Math.PI));
        }

        return frozen;
    }

    /// <summary>Its cells along a face.</summary>
    public int Size => _grid.Size;

    /// <summary>What it keeps in memory, about.</summary>
    public long Bytes => (_near.Length * 8L) + (_levels.Length * 8L) + (_lakes.Count * 100L) + (_nodes.Count * 48L);

    /// <summary>Between what levels the lakes stand that have a say in a Node; the lowest above the highest where there is none.</summary>
    [HotPath]
    public (double Lowest, double Highest) LevelsIn(NodeId node)
    {
        var finer = node.Level - System.Numerics.BitOperations.Log2((uint)_grid.Size);
        var held = finer <= 0 ? node : new NodeId(node.Face, node.Level - finer, node.X >> finer, node.Y >> finer);
        return _nodes.TryGetValue(held, out var levels) ? levels : (double.PositiveInfinity, double.NegativeInfinity);
    }

    /// <summary>How far under the lowest of its lakes' levels a Node's smooth ground and its rivers can lie for them, and how far over the highest.</summary>
    public (double Under, double Over) Reach => (2 * Floor * _size, Bank * _size);

    /// <summary>How far a grid can lie off what lakes make of smooth ground, beyond what it lies off that itself, in metres.</summary>
    /// <remarks>Their weights are parabolas a cell long, and the steepest of what is eased by them bends by under a hundred times the difference it
    /// leads over, a cell.</remarks>
    /// <param name="spacing">How far apart the grid's points lie, in metres.</param>
    /// <param name="cell">How wide a cell is, in the same.</param>
    /// <param name="differs">How far the ground lies off a level there at most, and a lake's own depth and bank.</param>
    public static double OffOf(double spacing, double cell, double differs) => differs * Math.Min(1, 25 * spacing * spacing / (cell * cell));

    /// <summary>The lakes that have a say at a place.</summary>
    /// <param name="direction">A unit direction.</param>
    [HotPath]
    public Near At(double3 direction)
    {
        var cell = _grid.CellAt(direction);
        var (face, x, y) = _grid.Place(cell);
        var page = PageOf(face, x, y, out _);
        if ((_near[page / 64] >> (page % 64) & 1) == 0)
        {
            return default;
        }

        Span<int> cells = stackalloc int[BodyField.MostCells];
        Span<double> weights = stackalloc double[BodyField.MostCells];
        var count = BodyField.CellsAt(_grid, direction, cells, weights);
        var near = new Near(this);
        for (var k = 0; k < count; k++)
        {
            if (LakeOf(cells[k]) is >= 0 and var lake)
            {
                near.Add(lake, weights[k]);
            }
        }

        return near;
    }

    private int LakeOf(int cell)
    {
        var (face, x, y) = _grid.Place(cell);
        return _lakes.TryGetValue(PageOf(face, x, y, out var at), out var held) ? held[at] - 1 : -1;
    }

    private int PageOf(int face, int x, int y, out int at)
    {
        at = (y % PageSide * PageSide) + (x % PageSide);
        return (((face * _pages) + (y / PageSide)) * _pages) + (x / PageSide);
    }

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    // What one lake makes of the ground: from its shore on both sides it goes over into what was there.
    private (double Smooth, double Strength) GroundOf(int lake, double weight, double smooth, double strength)
    {
        var level = _levels[lake];
        if (weight < Shore)
        {
            var rise = _size * Bank * (Shore - weight) / Shore;
            var stands = rise + (Math.Max(0, smooth - level - rise) * Ease((Shore - weight) / (Shore - Free)));
            return (level + stands, Math.Min(strength, Math.Max(_size * AtShore, (stands - _size) / HillsReach)));
        }

        // Inside, hills make islands near the shore only.
        var deep = DeepAt(weight);
        deep += Math.Max(0, level - deep - smooth) * Ease((weight - Shore) / 0.3);
        return (level - deep, Math.Min(strength, _size * AtShore * (1 - Ease((weight - Shore) / 0.3))));
    }

    private double DeepAt(double weight) => _size * Floor * (weight - Shore) / (1 - Shore);

    private double RiverOf(int lake, double weight, double level) =>
        weight <= Free ? level
        : weight > Shore ? _levels[lake] - (2 * DeepAt(weight))
        : _levels[lake] + ((level - _levels[lake]) * Ease((Holds - weight) / (Holds - Free)));

    /// <summary>The lakes near a place, three at most; <c>default</c> for none. All count together, so nothing leaps where one takes over from
    /// another.</summary>
    internal struct Near(LakeField of)
    {
        private Three<int> _lakes;
        private Three<double> _weights;
        private int _count;

        /// <summary>Whether no lake is near.</summary>
        public readonly bool IsNone => _count == 0;

        /// <summary>How much the nearest one counts: from <see cref="Shore"/> on it is a lake but for islands.</summary>
        public readonly double Weight => IsNone ? 0 : _weights[Main];

        /// <summary>Its level where it has water or holds a river's, negative infinity farther off.</summary>
        public readonly double Level => Weight >= Holds ? of._levels[_lakes[Main]] : double.NegativeInfinity;

        /// <summary>As <see cref="LiquidSample.FrozenShare"/>, of the nearest one.</summary>
        public readonly float FrozenShare => IsNone ? 0 : of._frozen?[_lakes[Main]] ?? 0;

        /// <summary>The same of the nearest one, however far off. Only where one is near.</summary>
        public readonly double Nearest => of._levels[_lakes[Main]];

        private readonly int Main
        {
            get
            {
                var main = 0;
                for (var k = 1; k < _count; k++)
                {
                    main = _weights[k] > _weights[main] ? k : main;
                }

                return main;
            }
        }

        internal void Add(int lake, double weight)
        {
            var k = 0;
            while (k < _count && _lakes[k] != lake)
            {
                k++;
            }

            // A fourth one around one place would have no more than a corner of a cell there.
            if (k < 3)
            {
                (_lakes[k], _weights[k]) = (lake, (k < _count ? _weights[k] : 0) + weight);
                _count = Math.Max(_count, k + 1);
            }
        }

        /// <summary>A river's level there: its own far off, the lake's from <see cref="Holds"/> on, and inside the lake below its floor, so that no
        /// bank of it stands out of the water.</summary>
        /// <param name="level">In metres above the sea.</param>
        public readonly double River(double level)
        {
            Span<double> shares = stackalloc double[3];
            _ = Shares(shares);
            var moves = 0.0;
            for (var k = 0; k < _count; k++)
            {
                moves += shares[k] * (of.RiverOf(_lakes[k], _weights[k], level) - level);
            }

            return level + moves;
        }

        // How much of the word each lake has, together 1, and what is left for the ground's own, 0 to 1. A lake alone has all of it. Where one has
        // water, no other has any: a much lower one near by would draw its shore down under its level. Each one's share comes up from nothing with its
        // weight, so nothing leaps where one more comes near.
        private readonly double Shares(Span<double> shares)
        {
            var (all, free) = (0.0, 1.0);
            for (var k = 0; k < _count; k++)
            {
                var held = Ease(_weights[k] / Free);
                free *= 1 - held;
                for (var other = 0; other < _count; other++)
                {
                    held *= other == k ? 1 : Ease((Holds - _weights[other]) / Holds);
                }

                (shares[k], all) = (held, all + held);
            }

            for (var k = 0; k < _count; k++)
            {
                shares[k] = all > 0 ? shares[k] / all : k == Main ? 1 : 0;
            }

            return free;
        }

        /// <summary>The same as a factor and what is added to it.</summary>
        public readonly (double Times, double Plus) RiverTakes()
        {
            var plus = River(0);
            return IsNone ? (1, 0) : (River(1) - plus, plus);
        }

        /// <summary>The ground without its small hills, and how strong the noise may be that makes them.</summary>
        /// <param name="smooth">Its height, in metres.</param>
        /// <param name="strength">The noise's strength, in metres.</param>
        public readonly (double Smooth, double Strength) Ground(double smooth, double strength)
        {
            Span<double> shares = stackalloc double[3];
            var free = Shares(shares);
            var (sumSmooth, sumStrength) = (0.0, 0.0);
            for (var k = 0; k < _count; k++)
            {
                var (s, n) = of.GroundOf(_lakes[k], _weights[k], smooth, strength);
                (sumSmooth, sumStrength) = (sumSmooth + (shares[k] * s), sumStrength + (shares[k] * n));
            }

            return IsNone ? (smooth, strength) : ((smooth * free) + (sumSmooth * (1 - free)), (strength * free) + (sumStrength * (1 - free)));
        }
    }

    [System.Runtime.CompilerServices.InlineArray(3)]
    private struct Three<T>
    {
        private T _first;
    }
}
