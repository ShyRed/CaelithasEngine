using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What happens to the water in the air over one cell, for its humidity from 0 to about 1.</summary>
/// <param name="Full">The most water the air can hold, in kg/m².</param>
/// <param name="Source">The share of what is missing that evaporates from open water in a second.</param>
/// <param name="Rate">The share that rains in a second at middling humidity.</param>
/// <param name="Lift">The share that rains besides because the ground rises under the wind.</param>
/// <param name="Drying">What the ground can give back at most, in kg/m² in a second.</param>
/// <param name="Land">Whether rain falls on ground that gives some of it back.</param>
internal readonly record struct CellAir(float Full, float Source, float Rate, float Lift, float Drying, bool Land)
{
    // Drier air rains only where the ground climbs: elsewhere what falls from it is gone before it lands. From there the rate
    // grows evenly, over the humidity it is given for, and up to so many times as much.
    private const double Dry = 0.37;
    private const double Middling = 0.75;
    private const double AtMost = 1.8;

    // Above this humidity it pours: so much of what lies above it goes in a second.
    private const double Soaked = 0.77;
    private const double Pours = 4.0 / 86_400;

    /// <summary>Rain, in kg/m² in a second.</summary>
    /// <param name="humidity">The air's.</param>
    /// <param name="kept">What of it the ground doesn't give back.</param>
    /// <param name="steepness">How fast <paramref name="kept"/> grows with the humidity.</param>
    public double Rain(double humidity, out double kept, out double steepness)
    {
        var wetness = Math.Max(0, (humidity - Dry) / (Middling - Dry));
        var rate = (Rate * Math.Min(wetness, AtMost)) + Lift + (Math.Max(0, humidity - Soaked) * Pours);
        var rain = rate * humidity * Full;
        var grows = Full * (rate + (humidity * ((wetness > 0 && wetness < AtMost ? Rate / (Middling - Dry) : 0) + (humidity > Soaked ? Pours : 0))));
        if (Land && Drying > 0)
        {
            // Turc and Pike: ground gives back nearly all of a little rain, and of much no more than the warmth allows.
            var over = rain / Drying;
            var root = Math.Sqrt(1 + (over * over));
            kept = rain - (rain / root);
            steepness = grows * (1 - (1 / (root * root * root)));
        }
        else
        {
            (kept, steepness) = (rain, grows);
        }

        return rain;
    }
}

/// <summary>Carries water with the wind over a whole body until what comes into the air over each cell is what leaves it.</summary>
/// <remarks>
/// <para>
/// <b>Flows are given per side,</b> so what leaves one cell enters the next and no water is lost. Mixing also crosses corners:
/// the cells are skewed towards the cube's corners, and with their four sides alone mixing is a third too weak there in one
/// direction, which shows as the cube.
/// </para>
/// <para>
/// <b>No order of cells.</b> A round of the solver reads only the last round's values. The errors that would take many rounds to
/// cross the body are settled on coarser maps first (a multigrid V-cycle with Newton's step for the rain, which doesn't go
/// straight with the humidity). The coarsest map alone is gone over in the order of its
/// cells, by one thread, until that order no longer matters. So no face and no thread shows.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class AirMoisture
{
    /// <summary>How exact the balance is, as a share of what rises from the sea.</summary>
    public const double Exact = 0.001;

    private const int Coarsest = 16;
    private const double Damping = 0.8;
    private const int Grain = 2048;
    public const int MostCycles = 40;
    private const int MostRounds = 1_000;

    // In a season whose sea is frozen solid next to nothing rises, and there is no point in settling that to the last flake: this
    // share of what air full of water would rain counts as risen too. A share, as a cold body's little rain may be scaled up.
    private const double Trifle = 0.001;

    private readonly GenContext _context;
    private readonly Level[] _levels;
    private readonly Memory<double> _areas;
    private readonly Memory<double> _humidity;

    /// <summary>Prepares the cells of a body.</summary>
    /// <param name="grid">A whole body's.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public AirMoisture(BodyGrid grid, GenContext context)
    {
        _context = context;
        var levels = new List<Level>();
        for (var size = grid.Size; size >= Coarsest; size /= 2)
        {
            levels.Add(new Level(size == grid.Size ? grid : BodyGrid.Whole(size), context));
        }

        _levels = [.. levels];
        _areas = context.Rent<double>(grid.Count);
        _humidity = context.Rent<double>(grid.Count);
        context.For(grid.Count, Grain, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                _areas.Span[cell] = grid.Area(cell) * (1.0 / (1L << 40));
            }
        });
    }

    /// <summary>The cell over each side or corner, eight a cell as <see cref="BodyGrid.Neighbour"/>'s slots; the cell itself where
    /// there is none.</summary>
    public ReadOnlyMemory<int> Neighbours => _levels[0].Neighbours;

    /// <summary>Each cell's area, in steradians.</summary>
    public ReadOnlyMemory<double> Areas => _areas;

    /// <summary>What comes in over each side and corner for a humidity of 1 there, in kg/(m² s) times steradians: eight a cell.
    /// To be written before <see cref="Solve"/>.</summary>
    public Memory<float> Inflow => _levels[0].Inflow;

    /// <summary>The part of <see cref="Inflow"/> that the wind brings over the four sides.</summary>
    public Memory<float> Carried => _levels[0].Carried;

    /// <summary>The air's humidity over each cell. What it holds before <see cref="Solve"/> is where that starts.</summary>
    public Memory<double> Humidity => _humidity;

    /// <summary>How well each side and corner passes on what is mixed, eight a cell: for an even gradient over skewed cells the
    /// same in every direction.</summary>
    public static Memory<float> MixingWeights(BodyGrid grid, ReadOnlyMemory<int> neighbours, GenContext context)
    {
        var weights = context.Rent<float>(grid.Count * BodyGrid.Slots);
        context.For(grid.Count, 512, (from, to) =>
        {
            Span<double3> around = stackalloc double3[BodyGrid.Slots];
            Span<double> skew = stackalloc double[4];
            for (var cell = from; cell < to; cell++)
            {
                var here = grid.Direction(cell);
                var next = neighbours.Span.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
                var own = weights.Span.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    around[slot] = grid.Direction(next[slot]) - here;
                }

                // At each corner the cotangent of the angle between the rows and columns of the four cells that meet there. The
                // two that are nearer to each other across it exchange that much, and the four sides so much less.
                for (var corner = 0; corner < 4; corner++)
                {
                    var slot = 7 - corner;
                    skew[corner] = 0;
                    if (next[slot] != cell)
                    {
                        var (column, row) = (around[(corner & 1) != 0 ? 0 : 1], around[(corner & 2) != 0 ? 2 : 3]);
                        var (along, up) = (column + around[slot] - row, row + around[slot] - column);
                        var cross = double3.Cross(along, up);
                        var cotangent = double3.Dot(along, up) / Math.Sqrt(double3.Dot(cross, cross));
                        skew[corner] = Math.Abs(cotangent);
                        own[slot] = (float)Math.Max(0, -cotangent);
                    }
                }

                for (var slot = 0; slot < 4; slot++)
                {
                    var side = Side(grid, cell, slot, out _, out var start, out var end);
                    own[slot] = (float)((double3.Dot(side, side) / double3.Dot(side, around[slot])) - (0.5 * (skew[start] + skew[end])));
                }
            }
        });
        return weights;
    }

    /// <summary>The corners a side starts and ends at: bit 0 for the larger column, bit 1 for the larger row. Seen from outside
    /// the body, clockwise round the cell.</summary>
    public static (int Start, int End) EndsOf(int slot) => slot switch { 0 => (3, 1), 1 => (0, 2), 2 => (2, 3), _ => (1, 0) };

    /// <summary>A cell's side as a vector out of the cell, as long as the side is on the unit sphere.</summary>
    /// <param name="grid">The cells.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="slot">Which side, 0 to 3.</param>
    /// <param name="middle">The unit direction of the side's middle.</param>
    /// <param name="start">The corner it starts at, from <see cref="EndsOf"/>.</param>
    /// <param name="end">The corner it ends at.</param>
    public static double3 Side(BodyGrid grid, int cell, int slot, out double3 middle, out int start, out int end)
    {
        (start, end) = EndsOf(slot);
        var (face, x, y) = grid.Place(cell);
        var scale = 1.0 / grid.Size;
        var from = CubeSphere.Direction(face, (x + (start & 1)) * scale, (y + (start >> 1)) * scale);
        var to = CubeSphere.Direction(face, (x + (end & 1)) * scale, (y + (end >> 1)) * scale);
        var sum = from + to;
        middle = sum * (1 / Math.Sqrt(double3.Dot(sum, sum)));
        return double3.Cross(middle, to - from);
    }

    /// <summary>Finds the humidity at which every cell's air keeps its water, for the flows in <see cref="Inflow"/>.</summary>
    /// <remarks>Four corrections do on a body like Earth. A hot one whose seasons differ much, or a dry one with a puddle for a sea,
    /// takes several times as many: rain goes with a high power of the humidity there.</remarks>
    /// <param name="air">Each cell's.</param>
    /// <param name="exact">What all cells together may still gain or lose, as a share of what rises from the sea.</param>
    /// <param name="most">How often it is corrected at most.</param>
    /// <returns>How often it was corrected.</returns>
    public int Solve(ReadOnlyMemory<CellAir> air, double exact = Exact, int most = MostCycles)
    {
        for (var k = 0; k < _levels.Length; k++)
        {
            if (k > 0)
            {
                Gather(_levels[k - 1], _levels[k]);
            }

            SumOutflow(_levels[k]);
        }

        for (var cycle = 0; cycle < most; cycle++)
        {
            if (Look(air) <= exact)
            {
                return cycle;
            }

            Correct(0);
            _context.For(_levels[0].Count, Grain, (from, to) =>
            {
                var humidity = _humidity.Span;
                var error = _levels[0].Error.Span;
                for (var cell = from; cell < to; cell++)
                {
                    // Air far too dry would jump far too high, and from there comes down only slowly.
                    var here = humidity[cell];
                    humidity[cell] = Math.Clamp(here + error[cell], 0.1 * here, (2 * here) + 0.01);
                }
            });
        }

        return most;
    }

    // What each cell gains or loses, and all together as a share of what rises. A row at a time, so the sums have the same bits on
    // any threads.
    private double Look(ReadOnlyMemory<CellAir> air)
    {
        var finest = _levels[0];
        var size = finest.Size;
        var (off, risen) = (new double[6 * size], new double[6 * size]);
        _context.For(6 * size, Math.Max(1, Grain / size), (from, to) =>
        {
            var humidity = _humidity.Span;
            var area = _areas.Span;
            var cells = air.Span;
            var right = finest.Right.Span;
            var loss = finest.Loss.Span;
            var outflow = finest.Outflow.Span;
            var inflow = finest.Inflow.Span;
            var neighbours = finest.Neighbours.Span;
            for (var row = from; row < to; row++)
            {
                for (var cell = row * size; cell < (row + 1) * size; cell++)
                {
                    ref readonly var own = ref cells[cell];
                    var here = humidity[cell];
                    own.Rain(here, out var kept, out var steepness);
                    var source = (double)own.Source * own.Full;
                    right[cell] = Arriving(cell, inflow, neighbours, humidity) - (outflow[cell] * here) + (((source * (1 - here)) - kept) * area[cell]);
                    loss[cell] = (source + steepness) * area[cell];
                    off[row] += Math.Abs(right[cell]);
                    risen[row] += (Math.Max(0, source * (1 - here)) + (Trifle * own.Rate * own.Full)) * area[cell];
                }
            }
        });
        return off.Sum() / risen.Sum();
    }

    // Finds the error for the right-hand side of a level, starting from none.
    private void Correct(int index)
    {
        var level = _levels[index];
        if (index == _levels.Length - 1)
        {
            // So few cells that one thread goes over them in order, each reading what the others have by now.
            var error = level.Error.Span;
            var right = level.Right.Span;
            var loss = level.Loss.Span;
            var outflow = level.Outflow.Span;
            var inflow = level.Inflow.Span;
            var neighbours = level.Neighbours.Span;
            error.Clear();
            var (all, sum, lost) = (0.0, 0.0, 0.0);
            for (var cell = 0; cell < level.Count; cell++)
            {
                (all, sum, lost) = (all + Math.Abs(right[cell]), sum + right[cell], lost + loss[cell]);
            }

            var moved = double.MaxValue;
            for (var round = 0; round < MostRounds && moved > 0.01 * all; round++)
            {
                if (round % 8 == 0)
                {
                    // On a dry body hardly any water leaves the air, and rounds only pass the error about. What all cells together
                    // still have too much or too little goes at once.
                    var left = sum;
                    for (var cell = 0; cell < level.Count; cell++)
                    {
                        left -= loss[cell] * error[cell];
                    }

                    left /= lost;
                    for (var cell = 0; cell < level.Count; cell++)
                    {
                        error[cell] += left;
                    }

                    _context.PausePoint();
                }

                moved = 0;
                for (var cell = 0; cell < level.Count; cell++)
                {
                    var leaves = loss[cell] + outflow[cell];
                    var better = (right[cell] + Arriving(cell, inflow, neighbours, error)) / leaves;
                    moved += Math.Abs(better - error[cell]) * leaves;
                    error[cell] = better;
                }
            }

            return;
        }

        var next = _levels[index + 1];
        _context.For(level.Count, Grain, (from, to) =>
        {
            var error = level.Error.Span;
            var right = level.Right.Span;
            var loss = level.Loss.Span;
            var outflow = level.Outflow.Span;
            var inflow = level.Inflow.Span;
            var neighbours = level.Neighbours.Span;
            for (var cell = from; cell < to; cell++)
            {
                error[cell] = Damping * right[cell] / (loss[cell] + outflow[cell]);
            }
        });
        Smooth(level);
        _context.For(next.Count, Grain / 4, (from, to) =>
        {
            var error = level.Error.Span;
            var right = level.Right.Span;
            var loss = level.Loss.Span;
            var outflow = level.Outflow.Span;
            var inflow = level.Inflow.Span;
            var neighbours = level.Neighbours.Span;
            for (var parent = from; parent < to; parent++)
            {
                var (left, margin) = (0.0, 0.0);
                for (var child = 0; child < 4; child++)
                {
                    var cell = next.ChildOf(parent, child);
                    left += right[cell] + Arriving(cell, inflow, neighbours, error) - ((loss[cell] + outflow[cell]) * error[cell]);
                    margin += loss[cell];
                }

                (next.Right.Span[parent], next.Loss.Span[parent]) = (left, margin);
            }
        });
        Correct(index + 1);
        _context.For(next.Count, Grain / 4, (from, to) =>
        {
            var error = level.Error.Span;
            var coarse = next.Error.Span;
            for (var parent = from; parent < to; parent++)
            {
                for (var child = 0; child < 4; child++)
                {
                    error[next.ChildOf(parent, child)] += coarse[parent];
                }
            }
        });
        Smooth(level);
        Smooth(level);
    }

    // What comes in over a cell's sides and corners.
    private static double Arriving(int cell, ReadOnlySpan<float> inflow, ReadOnlySpan<int> neighbours, ReadOnlySpan<double> values)
    {
        var flows = inflow.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
        var others = neighbours.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
        var sum = 0.0;
        for (var slot = 0; slot < others.Length; slot++)
        {
            sum += flows[slot] * values[others[slot]];
        }

        return sum;
    }

    private void Smooth(Level level)
    {
        _context.For(level.Count, Grain, (from, to) =>
        {
            var error = level.Error.Span;
            var better = level.Spare.Span;
            var right = level.Right.Span;
            var loss = level.Loss.Span;
            var outflow = level.Outflow.Span;
            var inflow = level.Inflow.Span;
            var neighbours = level.Neighbours.Span;
            for (var cell = from; cell < to; cell++)
            {
                better[cell] = ((1 - Damping) * error[cell]) + (Damping * (right[cell] + Arriving(cell, inflow, neighbours, error)) / (loss[cell] + outflow[cell]));
            }
        });
        (level.Error, level.Spare) = (level.Spare, level.Error);
    }

    // The flows of a coarser map: those over its cells' borders. Mixing is halved, as twice the way lies between two cells.
    private void Gather(Level level, Level next) => _context.For(next.Count, Grain / 4, (from, to) =>
    {
        var inflow = level.Inflow.Span;
        var carried = level.Carried.Span;
        for (var parent = from; parent < to; parent++)
        {
            var own = next.Inflow.Span.Slice(parent * BodyGrid.Slots, BodyGrid.Slots);
            var brought = next.Carried.Span.Slice(parent * 4, 4);
            own.Clear();
            brought.Clear();
            for (var child = 0; child < 4; child++)
            {
                var cell = next.ChildOf(parent, child);
                var (x, y) = (child & 1, child >> 1);
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    // Over which side or corner of the coarser cell this one leads, if any.
                    var across = slot < 4 ? (slot == 0 ? 1 : slot == 1 ? -1 : 0) : (slot & 1) == 0 ? 1 : -1;
                    var up = slot < 4 ? (slot == 2 ? 1 : slot == 3 ? -1 : 0) : slot < 6 ? 1 : -1;
                    var (over, above) = ((x + across) >> 1, (y + up) >> 1);
                    if ((over | above) == 0)
                    {
                        continue;
                    }

                    var side = above == 0 ? (over > 0 ? 0 : 1) : over == 0 ? (above > 0 ? 2 : 3) : (above > 0 ? 4 : 6) + (over > 0 ? 0 : 1);
                    var wind = slot < 4 ? carried[(cell * 4) + slot] : 0;
                    own[side] += 0.5f * (inflow[(cell * BodyGrid.Slots) + slot] + wind);
                    if (slot < 4)
                    {
                        brought[side] += wind;
                    }
                }
            }
        }
    });

    // What leaves a cell is what the others get from it.
    private void SumOutflow(Level level) => _context.For(level.Count, Grain, (from, to) =>
    {
        var inflow = level.Inflow.Span;
        var neighbours = level.Neighbours.Span;
        var back = level.Back.Span;
        for (var cell = from; cell < to; cell++)
        {
            var sum = 0.0;
            for (var k = cell * BodyGrid.Slots; k < (cell + 1) * BodyGrid.Slots; k++)
            {
                sum += neighbours[k] == cell ? 0 : inflow[(neighbours[k] * BodyGrid.Slots) + back[k]];
            }

            level.Outflow.Span[cell] = sum;
        }
    });

    // One map of the V-cycle.
    private sealed class Level
    {
        private readonly BodyGrid _grid;

        public Level(BodyGrid grid, GenContext context)
        {
            _grid = grid;
            Count = grid.Count;
            Neighbours = context.Rent<int>(Count * BodyGrid.Slots);
            Back = context.Rent<byte>(Count * BodyGrid.Slots);
            Inflow = context.Rent<float>(Count * BodyGrid.Slots);
            Carried = context.Rent<float>(Count * 4);
            (Outflow, Loss, Right) = (context.Rent<double>(Count), context.Rent<double>(Count), context.Rent<double>(Count));
            (Error, Spare) = (context.Rent<double>(Count), context.Rent<double>(Count));
            context.For(Count, Grain, (from, to) =>
            {
                var neighbours = Neighbours.Span;
                var back = Back.Span;
                for (var cell = from; cell < to; cell++)
                {
                    for (var slot = 0; slot < BodyGrid.Slots; slot++)
                    {
                        var (k, other) = ((cell * BodyGrid.Slots) + slot, grid.Neighbour(cell, slot));
                        neighbours[k] = other < 0 ? cell : other;

                        // Inside a face the way back is the opposite slot; over an edge the other face's axes may be turned.
                        var opposite = slot < 4 ? slot ^ 1 : 11 - slot;
                        while (other >= 0 && grid.Neighbour(other, opposite) != cell)
                        {
                            opposite = (opposite + 1) % BodyGrid.Slots;
                        }

                        back[k] = (byte)opposite;
                    }
                }
            });
        }

        public int Count { get; }

        public int Size => _grid.Size;

        public Memory<int> Neighbours { get; }

        // The slot in which each neighbour has this cell.
        public Memory<byte> Back { get; }

        public Memory<float> Inflow { get; }

        public Memory<float> Carried { get; }

        public Memory<double> Outflow { get; }

        public Memory<double> Loss { get; }

        public Memory<double> Right { get; }

        public Memory<double> Error { get; set; }

        public Memory<double> Spare { get; set; }

        // The cell of the next finer map in a quarter of this one's.
        public int ChildOf(int cell, int child)
        {
            var (face, x, y) = _grid.Place(cell);
            return BodyGrid.Number(face, (2 * x) + (child & 1), (2 * y) + (child >> 1), 2 * _grid.Size);
        }
    }
}
