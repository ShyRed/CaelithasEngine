using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>All steep volcanoes of a body on its ground (<see cref="SteepVolcanoes"/>). The coarse map holds the mean of each over a cell; the
/// ground takes that away and adds the volcano itself.</summary>
[Deterministic]
internal sealed class SteepGround
{
    private readonly SteepShape.Placed[] _cones;
    private readonly (int Cone, float Mean)[] _means;

    // Which reach into a cell: as the feet of two may come near, a run of a list. 0 for none.
    private readonly int[] _runs;
    private readonly int[] _lists;
    private readonly BodyGrid _grid;
    private readonly SteepShape _shape;

    private SteepGround(SteepShape.Placed[] cones, (int, float)[] means, BodyGrid grid, SteepShape shape)
    {
        (_cones, _means, _grid, _shape, _runs) = (cones, means, grid, shape, new int[grid.Count]);
        var reached = new Dictionary<int, List<int>>();
        for (var k = 0; k < cones.Length; k++)
        {
            foreach (var cell in Reached(grid, cones[k]))
            {
                if (!reached.TryGetValue(cell, out var there))
                {
                    reached.Add(cell, there = []);
                }

                there.Add(k);
            }
        }

        var lists = new List<int> { 0 };
        foreach (var (cell, there) in reached.OrderBy(one => one.Key))
        {
            _runs[cell] = lists.Count;
            lists.Add(there.Count);
            lists.AddRange(there);
        }

        _lists = [.. lists];

        // Two may touch with their feet, never with more.
        var (low, high) = (0.0, 0.0);
        foreach (var cone in cones)
        {
            var (least, most) = shape.Range(cone, 0, 1);
            (low, high) = (Math.Min(low, 2 * least), Math.Max(high, 1.2 * most));
        }

        All = new HeightRange(low, high);
    }

    /// <summary>Those of a map; null where it has none.</summary>
    /// <param name="recipe">What the map was made from.</param>
    /// <param name="map">Of the whole body.</param>
    public static SteepGround? Of(in BodyRecipe recipe, BodyMap map)
    {
        if (map.Find<int>(SteepVolcanoes.Layer) is not { } layer)
        {
            return null;
        }

        var body = new BodyInput(recipe);
        if (LandformParameters.Of(body) is not { } asked)
        {
            return null;
        }

        var scale = HeightStage.ScaleOf(body);
        var volcanoes = new SteepVolcanoes(asked, scale, recipe.Seed);
        var numbers = new SortedSet<int>();
        foreach (var number in layer.Values)
        {
            if (number != 0)
            {
                numbers.Add(number);
            }
        }

        var cones = new List<SteepShape.Placed>();
        var means = new List<(int, float)>();
        foreach (var number in numbers)
        {
            cones.Add(new SteepShape.Placed(volcanoes.Of(number), scale, recipe.Radius));
            foreach (var (cell, mean) in SteepVolcanoes.Means(map.Grid, volcanoes.Of(number)))
            {
                means.Add((cell, (float)(mean * scale)));
            }
        }

        return new SteepGround([.. cones], [.. means], map.Grid, new SteepShape(recipe.Seed.Derive("steep-volcanoes")));
    }

    /// <summary>Bounds on what they add anywhere, in metres.</summary>
    public HeightRange All { get; }

    /// <summary>The coarse map's heights without the means.</summary>
    /// <param name="heights">The map's.</param>
    public float[] Without(BodyLayer<float> heights)
    {
        var bare = heights.Values.ToArray();
        foreach (var (cell, mean) in _means)
        {
            bare[cell] -= mean;
        }

        return bare;
    }

    /// <summary>What they add at a place, in metres.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="kept">How much of the noise stays there.</param>
    [HotPath]
    public double Rise(double3 place, out double kept)
    {
        kept = 1;
        var run = _runs[_grid.CellAt(place)];
        var sum = 0.0;
        for (var k = 1; k <= _lists[run]; k++)
        {
            sum += _shape.Rise<Height>(_cones[_lists[run + k]], place, out var part).Value;
            kept *= part.Value;
        }

        return sum;
    }

    /// <summary>The same, with how both change, per unit of direction.</summary>
    [HotPath]
    public double Rise(double3 place, out double kept, out double3 slope, out double3 keptSlope)
    {
        (kept, slope, keptSlope) = (1, default, default);
        var run = _runs[_grid.CellAt(place)];
        var sum = 0.0;
        for (var k = 1; k <= _lists[run]; k++)
        {
            ref readonly var cone = ref _cones[_lists[run + k]];
            var rise = _shape.Rise<Sloped>(cone, place, out var part);
            sum += rise.Value;
            slope += (cone.East * rise.East) + (cone.North * rise.North);
            keptSlope = (keptSlope * part.Value) + (((cone.East * part.East) + (cone.North * part.North)) * kept);
            kept *= part.Value;
        }

        return sum;
    }

    /// <summary>How much of the land's own detail a place keeps, 0 to 1: a tenth on the upper flank of one, all of it at its foot and
    /// beyond.</summary>
    /// <param name="place">A unit direction.</param>
    [HotPath]
    public double Kept(double3 place)
    {
        var kept = 1.0;
        var run = _runs[_grid.CellAt(place)];
        for (var k = 1; k <= _lists[run]; k++)
        {
            ref readonly var cone = ref _cones[_lists[run + k]];
            kept *= SteepShape.Kept(new Height(Math.Sqrt(SphereWays.Square(place - cone.Place)) / cone.Reach)).Value;
        }

        return kept;
    }

    /// <summary>Their mean over a fine cell, from nine places in it.</summary>
    /// <param name="place">The cell's middle.</param>
    /// <param name="side">Its side, as a chord.</param>
    /// <param name="kept">How much of the noise stays at the middle.</param>
    public double MeanAround(double3 place, double side, out double kept)
    {
        var mean = Rise(place, out kept);
        var east = SphereWays.Unit(double3.Cross(Math.Abs(place.Z) < 0.8 ? new double3(0, 0, 1) : new double3(1, 0, 0), place)) * (side / 3);
        var north = double3.Cross(place, east);
        for (var k = 0; k < 9; k++)
        {
            mean += k == 4 ? 0 : Rise(SphereWays.Unit(place + (east * ((k % 3) - 1)) + (north * ((k / 3) - 1))), out _);
        }

        return mean / 9;
    }

    /// <summary>Bounds on what they add in a part of the body.</summary>
    /// <param name="centre">Its middle.</param>
    /// <param name="reach">From there to its farthest place, as a chord.</param>
    [HotPath]
    public HeightRange Range(double3 centre, double reach)
    {
        var (low, high) = (0.0, 0.0);
        foreach (ref readonly var cone in _cones.AsSpan())
        {
            var square = SphereWays.Square(cone.Place - centre);
            var far = reach + cone.Reach;
            if (square < far * far)
            {
                var away = Math.Sqrt(square);
                var (least, most) = _shape.Range(cone, Math.Max(0, away - reach) / cone.Reach, (away + reach) / cone.Reach);
                (low, high) = (low + least, high + most);
            }
        }

        return new HeightRange(low, high);
    }

    /// <summary>How far a grid can miss them in a part of the body, in metres.</summary>
    /// <param name="centre">Its middle.</param>
    /// <param name="reach">From there to its farthest place, as a chord.</param>
    /// <param name="spacing">Between the grid's points, as a chord.</param>
    [HotPath]
    public double ErrorIn(double3 centre, double reach, double spacing)
    {
        var most = 0.0;
        foreach (ref readonly var cone in _cones.AsSpan())
        {
            var square = SphereWays.Square(cone.Place - centre);
            var far = reach + cone.Reach;
            if (square < far * far)
            {
                most = Math.Max(most, SteepShape.ErrorOf(cone, Math.Max(0, Math.Sqrt(square) - reach) / cone.Reach, spacing));
            }
        }

        return most;
    }

    // Its own cell and those around, as far as any place of one can lie within its reach.
    private static List<int> Reached(BodyGrid grid, SteepShape.Placed cone)
    {
        var cells = new List<int> { grid.CellAt(cone.Place) };
        for (var k = 0; k < cells.Count; k++)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (grid.Neighbour(cells[k], slot) is >= 0 and var next && !cells.Contains(next))
                {
                    var (face, x, y) = grid.Place(next);
                    var middle = CubeSphere.Direction(face, (x + 0.5) / grid.Size, (y + 0.5) / grid.Size);
                    var half = 0.0;
                    for (var corner = 0; corner < 4; corner++)
                    {
                        half = Math.Max(half, SphereWays.Square(CubeSphere.Direction(face, (x + (corner & 1)) / (double)grid.Size, (y + (corner >> 1)) / (double)grid.Size) - middle));
                    }

                    var far = cone.Reach + Math.Sqrt(half);
                    if (SphereWays.Square(middle - cone.Place) < far * far)
                    {
                        cells.Add(next);
                    }
                }
            }
        }

        return cells;
    }
}
