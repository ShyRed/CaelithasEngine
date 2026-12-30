using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Lookouts;

/// <summary>A part of a body worth a look.</summary>
/// <param name="Middle">Its middle.</param>
/// <param name="Reach">How far it goes to all sides, on the unit sphere.</param>
/// <param name="Inside">How far around its middle not to look: a volcano is seen from beside it, a crater from its rim.</param>
/// <param name="Cell">Its cell of the coarse map, which may have a shore; −1 beside a river, a volcano or a crater.</param>
/// <param name="River">What that river may show from its bank, in radians: the map has none.</param>
internal readonly record struct Spot(double3 Middle, double Reach, double Inside, int Cell, double River)
{
    /// <summary>How many times as many places to look at as elsewhere: more where most of them are none.</summary>
    public int Times { get; init; } = 1;
}

/// <summary>Where on a coarse map a Lookout may be: spots of the kinds a game wishes for, and places in them.</summary>
[Deterministic]
internal static class Spots
{
    // The golden angle: places by it cover a disc evenly, however many there are.
    private const double Golden = 2.399_963_229_728_653;

    // Heights above a shore to stand at, in metres.
    private static readonly double[] _overShore = [4, 15, 40];

    // From rim to rim, of the body's radius: 20 km on the Moon. There a crater has a flat floor, and what lies in it is worth a look.
    private const double LargeCrater = 0.012;

    // How far from a river to look, in metres.
    private const double BesideRiver = 2_500;

    /// <summary>Where to look more closely, nothing twice. Land in the light asked for where there is any, else land where it comes
    /// nearest to that; the shallowest sea on a body without land.</summary>
    /// <param name="ground">The body.</param>
    /// <param name="shape">Its map's ground.</param>
    /// <param name="lights">Where light comes from; none if it doesn't count.</param>
    /// <param name="wishes">What is wished for.</param>
    /// <param name="isLand">Whether they are land at all.</param>
    public static Spot[] Of(BodyGround ground, MapShape shape, ReadOnlySpan<double3> lights, LookoutWishes wishes, out bool isLand)
    {
        var map = ground.Coarse;
        var (grid, height) = (map.Grid, map.Layer<float>(HeightStage.Layer));
        var hasSea = BodyNature.Of(ground.Recipe).OceanShare is not 0;
        var lit = lights.ToArray();
        var steep = map.Layers.OfType<BodyLayer<int>>().FirstOrDefault(layer => layer.Name == SteepVolcanoes.Layer);
        var (dry, sea) = (new List<(double Off, Likely One)>(), new List<(double Off, Likely One)>());
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var off = SeenGround.OffLight(grid.Direction(cell), lights, wishes);
            if (!IsLand(cell))
            {
                sea.Add((off, new Likely(cell, height[cell], 0, false)));
                continue;
            }

            var (rise, highest, isCoast) = (0.0, 0.0, false);
            for (var slot = 0; slot < 4; slot++)
            {
                var ahead = cell;
                for (var steps = 1; steps <= 2; steps++)
                {
                    ahead = grid.Neighbour(ahead, slot);
                    rise = Math.Max(rise, (height[ahead] - (hasSea ? Math.Max(height[cell], 0) : height[cell])) / steps);
                    highest = Math.Max(highest, height[ahead]);
                    isCoast |= steps == 1 && hasSea && height[ahead] < 0;
                }
            }

            dry.Add((off, new Likely(cell, rise, highest, isCoast)));
        }

        // To the map an Archipelago is sea. A fifth of it is land.
        var archipelagos = wishes.Kinds.HasFlag(LookoutKinds.Archipelagos) ? map.Layers.OfType<BodyLayer<byte>>().FirstOrDefault(layer => layer.Name == Archipelagos.Layer) : null;
        List<(double Off, Likely One)> shallows = archipelagos is null ? [] : [.. sea.Where(cell => archipelagos[cell.One.Cell] > 0)];
        Spot[] islands = shallows.Count == 0 ? [] :
        [
            .. Nearest(shallows).OrderByDescending(one => archipelagos![one.Cell]).ThenBy(one => Shuffled(one.Cell)).ThenBy(one => one.Cell).Take(wishes.Cells)
                .Select(one => SpotOf(one.Cell) with { Cell = -1, Times = 4 }),
        ];
        isLand = dry.Count + islands.Length > 0;
        if (dry.Count == 0 && isLand)
        {
            return islands;
        }

        var land = Nearest(isLand ? dry : sea);
        if (!isLand)
        {
            return [.. land.OrderByDescending(one => one.Rise).ThenBy(one => one.Cell).Take(wishes.Cells).Select(one => SpotOf(one.Cell))];
        }

        if (wishes.Grounds.Length > 0 && map.Find<byte>(SurfaceClassStage.Layer) is { } row)
        {
            var table = ground.Recipe.SurfaceClasses;
            var fitting = land.FindAll(one => row[one.Cell] < table.Count && wishes.Grounds.Contains(table[row[one.Cell]].Name));
            land = fitting.Count > 0 ? fitting : land;
        }

        var taken = new List<int>();
        if (wishes.Kinds.HasFlag(LookoutKinds.MountainFeet))
        {
            Take(land.OrderByDescending(one => one.Rise), wishes.Cells);
        }

        if (wishes.Kinds.HasFlag(LookoutKinds.Coasts))
        {
            // Half of them below high land, half anywhere along the shores.
            Take(land.Where(one => one.IsCoast).OrderByDescending(one => one.Highest), (wishes.Cells + 1) / 2);
            Take(land.Where(one => one.IsCoast).OrderBy(one => Shuffled(one.Cell)), wishes.Cells / 2);
        }

        List<Spot> spots = [.. islands, .. wishes.Kinds.HasFlag(LookoutKinds.Rivers) ? BesideRivers(ground, lights, wishes) : []];
        if (wishes.Kinds.HasFlag(LookoutKinds.Volcanoes) && shape.Steep is { } volcanoes)
        {
            var left = wishes.Cells;
            foreach (var volcano in volcanoes.Cones.ToArray().OrderByDescending(one => one.Height).ThenBy(one => one.Place.X))
            {
                if (left > 0 && SeenGround.IsLit(volcano.Place, lights, wishes))
                {
                    spots.Add(new Spot(volcano.Place, 1.6 * volcano.Reach, 0.6 * volcano.Reach, -1, 0) { Times = 2 });
                    left--;
                }
            }
        }

        if (wishes.Kinds.HasFlag(LookoutKinds.Craters) && shape.Craters is { } craters)
        {
            // The deepest first. A rim runs in and out by up to a tenth of the way to it, and a step inside of it the view opens.
            foreach (var crater in craters.From(LargeCrater * ground.Radius).OrderByDescending(one => one.Depth).ThenBy(one => one.At.X)
                .Where(one => SeenGround.IsLit(one.At, lit, wishes)).Take(wishes.Cells))
            {
                spots.Add(new Spot(crater.At, 1.08 / crater.PerWay, 0.93 / crater.PerWay, -1, 0) { Times = 3 });
            }
        }

        // Also where the body has nothing of what is wished for: some place is better than none.
        if (wishes.Kinds.HasFlag(LookoutKinds.Anywhere) || taken.Count + spots.Count == 0)
        {
            Take(land.OrderBy(one => Shuffled(one.Cell)), wishes.Cells);
        }

        spots.AddRange(taken.Distinct().Select(SpotOf));
        return [.. spots];

        // Those in the light asked for, or else where it comes nearest to that, give or take a few degrees.
        static List<Likely> Nearest(List<(double Off, Likely One)> cells)
        {
            var least = cells.Min(cell => cell.Off);
            return [.. cells.Where(cell => cell.Off <= (least > 0 ? least + (5 * Math.PI / 180) : 0)).Select(cell => cell.One)];
        }

        Spot SpotOf(int cell) => new(grid.Direction(cell), 1.1 / grid.Size, 0, cell, 0);

        bool IsSteep(int cell) => steep is not null && steep[cell] != 0;
        bool IsLand(int cell) => !hasSea || height[cell] >= 0 || IsSteep(cell);
        void Take(IOrderedEnumerable<Likely> order, int most) => taken.AddRange(order.ThenBy(one => one.Cell).Take(most).Select(one => one.Cell));
    }

    /// <summary>Places all over a spot and, where it has a shore, a little above that.</summary>
    public static void PlacesIn(SeenGround ground, BodyGrid grid, in Spot spot, int most, List<double3> places)
    {
        Around(spot.Middle, spot.Reach, spot.Times * most, places, spot.Inside);
        for (var slot = 0; slot < 4 && spot.Cell >= 0; slot++)
        {
            AboveShore(ground, spot.Middle, spot.Middle + ((grid.Direction(grid.Neighbour(spot.Cell, slot)) - spot.Middle) * 1.2), places);
        }
    }

    /// <summary>Places all over a disc about a place, that one first.</summary>
    /// <param name="middle">Its middle.</param>
    /// <param name="reach">Its radius, on the unit sphere.</param>
    /// <param name="most">How many.</param>
    /// <param name="places">Takes them.</param>
    /// <param name="inside">How far around the middle none are.</param>
    public static void Around(double3 middle, double reach, int most, List<double3> places, double inside = 0)
    {
        var axes = new Compass(middle);
        for (var k = 0; k < most; k++)
        {
            places.Add(SphereWays.Unit(middle + (axes.Way(k * Golden / (2 * Math.PI)) * Math.Sqrt((inside * inside) + (((reach * reach) - (inside * inside)) * k / most)))));
        }
    }

    /// <summary>Places at some heights above the shore on the way from one place to another, if just one of them is dry.</summary>
    public static void AboveShore(SeenGround ground, double3 from, double3 to, List<double3> places)
    {
        var (first, last) = (Over(0), Over(1));
        if (first > 0 == last > 0)
        {
            return;
        }

        var (dryEnd, wetEnd) = first > 0 ? (0.0, 1.0) : (1.0, 0.0);
        foreach (var up in _overShore)
        {
            if (Over(dryEnd) <= up)
            {
                continue;
            }

            var (dry, wet) = (dryEnd, wetEnd);
            for (var halving = 0; halving < 24; halving++)
            {
                var half = (dry + wet) / 2;
                (dry, wet) = Over(half) > up ? (half, wet) : (dry, half);
            }

            places.Add(At(dry));
        }

        double3 At(double part) => SphereWays.Unit(from + ((to - from) * part));

        // Without any liquid there is no shore.
        double Over(double part) => ground.At(At(part), out var level) - level is var over && double.IsFinite(over) ? over : 1;
    }

    // Along large rivers, one spot a cell of the coarse map.
    private static List<Spot> BesideRivers(BodyGround ground, ReadOnlySpan<double3> lights, LookoutWishes wishes)
    {
        var spots = new List<Spot>();
        if (ground.Wear is not { } wear)
        {
            return spots;
        }

        // Half of them along the widest, which lie in plains; the other half anywhere, as a river below mountains is the finer view.
        var (rivers, coarse, fine) = (wear.BodyWaters.Rivers, ground.Coarse.Grid, BodyGrid.Whole(ground.Cut.FineSize));
        var taken = new HashSet<int>();
        var nodes = Enumerable.Range(0, rivers.Nodes).ToArray();
        Take(nodes.OrderByDescending(rivers.WaterOf).ThenBy(node => node), (wishes.Cells + 1) / 2, lights);
        Take(nodes.OrderBy(node => Shuffled(rivers.CellOf(node))).ThenBy(node => node), wishes.Cells, lights);
        return spots;

        void Take(IEnumerable<int> order, int most, ReadOnlySpan<double3> lights)
        {
            foreach (var node in order)
            {
                var middle = fine.Direction(rivers.CellOf(node));
                if (spots.Count == most)
                {
                    break;
                }

                if (SeenGround.IsLit(middle, lights, wishes) && taken.Add(coarse.CellAt(middle)))
                {
                    // As from a bank of 60 m, half a kilometre off.
                    var angle = 60 * RiverShape.WidthOf(rivers.DischargeOf(node)) / (500 * 500.0);
                    middle = rivers.DownOf(node) >= 0 ? rivers.Reach(node).At(0.5).Direction : middle;
                    spots.Add(new Spot(middle, Math.Min(BesideRiver, 0.01 * ground.Radius) / ground.Radius, 0, -1, Math.Min(angle, LookoutSight.MuchRiver)));
                }
            }
        }
    }

    // Any order that has nothing to do with where a cell lies.
    private static uint Shuffled(int cell) => unchecked((uint)cell * 2_654_435_761u);

    private readonly record struct Likely(int Cell, double Rise, double Highest, bool IsCoast);
}
