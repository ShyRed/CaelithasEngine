using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Finds the ground at which rivers and the crust's push balance.</summary>
/// <remarks>
/// <para>
/// A river cuts faster the more water it carries and the steeper it falls (stream power, with the root of the discharge). The
/// crust pushes ground back towards a goal, the faster the farther it lies below. Where both are equal a cell stands at
/// <c>(goal + F · water below) / (1 + F)</c>, with <c>F</c> the cutting against the push. No time is left in it: only the
/// rivers' ways have to settle, as they depend on the heights and the heights on them.
/// </para>
/// <para>
/// <b>The goal</b> is the height before erosion, and more where the land around was worn down: a lighter crust rises. That
/// makes peaks between valleys and keeps a wet continent from wearing flat. The rise fades out towards a highest goal, so
/// nothing grows without limit, and dry peaks in a wet land don't either.
/// </para>
/// <para>
/// <b>Coasts stay.</b> Water ends where it ended before, no land is cut below the sea's level, and land beside ground below it
/// keeps its height, as the shore drawn between two cells would move with it. Only where a large river comes out it may cut
/// there too, or it would fall off its last cell, and where a gorge has shore on all sides.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class Erosion
{
    /// <summary>The units of runoff per metre of water a year; times <see cref="BodyGrid.Area"/> they are what
    /// <see cref="Wear"/> takes.</summary>
    public const double UnitsPerMetre = 1_024;

    // So often routed and cut. Ways that still change afterwards, on one cell in a thousand, flip to and fro for ever.
    private const int Rounds = 30;

    /// <summary>Metres of water a year that run off Earth's land.</summary>
    public const double EarthRunoff = 0.27;

    // Cutting against push for middling rock: 1e-6 a year against 4 million years, with the water of Earth's land.
    private const double Cutting = 4;

    // How far the crust rises for each metre worn off the land around, and how much of a round's news it takes in: all at once
    // it would swing.
    private const double Rise = 6;
    private const double News = 0.25;

    // A river that cuts the coast too: 100 m wide on Earth, in steradians of land with Earth's runoff. On coarse maps one cell
    // of coast has as much, so it takes this many.
    private const double Large = 5.6e-4;
    private const int LargeCells = 8;

    // How far around counts, as a share of the radius: about 190 km on Earth.
    private const double Around = 0.03;

    private const int LiftSize = 64;
    private const int Grain = 2048;

    private readonly BodyGrid _grid;
    private readonly GenContext _context;
    private readonly Drainage _drainage;
    private readonly ReadOnlyMemory<float> _before;
    private readonly double _highest;
    private readonly double _low;
    private readonly double _large;
    private readonly Memory<float> _surface;
    private readonly Memory<byte> _isShore;
    private readonly Memory<float> _lift;
    private readonly Memory<float> _goal;

    private readonly BodyGrid _blocks;
    private readonly Memory<int> _besideBlock;
    private Memory<float> _worn;
    private Memory<float> _spare;

    /// <param name="grid">A whole body's cells.</param>
    /// <param name="routing">The Seed of <see cref="Drainage"/>, that of the finished map's: both then agree on the ways.</param>
    /// <param name="before">The ground without erosion, in metres above the sea.</param>
    /// <param name="highest">In metres above the sea: rising crust brings no ground beyond this.</param>
    /// <param name="low">In metres above the sea, what counts as low country: ground below this rises less, down to nothing at the
    /// sea's level, and ground twice as high is cut half as fast as
    /// mountains, and three times this is how deep a gorge one cell wide may be.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public Erosion(BodyGrid grid, Seed routing, ReadOnlyMemory<float> before, double highest, double low, GenContext context)
    {
        (_grid, _before, _highest, _low, _context) = (grid, before, highest, low, context);
        _drainage = new Drainage(grid, routing, context);
        _drainage.FindOutlets(before);
        (_surface, _lift, _isShore) = (context.Rent<float>(grid.Count), context.Rent<float>(grid.Count), context.Rent<byte>(grid.Count));
        _goal = context.Rent<float>(grid.Count);
        _large = LargeRiver(grid.Count);
        _drainage.Water.CopyTo(_surface);
        before.CopyTo(_goal);
        MarkShore();

        _blocks = grid.Size > LiftSize ? BodyGrid.Whole(LiftSize) : grid;
        _besideBlock = context.Rent<int>(_blocks.Count * BodyGrid.Slots);
        (_worn, _spare) = (context.Rent<float>(_blocks.Count), context.Rent<float>(_blocks.Count));
        for (var k = 0; k < _besideBlock.Length; k++)
        {
            _besideBlock.Span[k] = _blocks.Neighbour(k / BodyGrid.Slots, k % BodyGrid.Slots);
        }
    }

    /// <summary>Cutting against push for middling rock over a step of length 1, for the root of water in the units of
    /// <see cref="Wear"/>.</summary>
    public static double CuttingByWater => Cutting * Math.Sqrt(1 / (EarthRunoff * UnitsPerMetre * (1L << 40)));

    /// <summary>The runoff of a large river, in the units of <see cref="Wear"/>. It counts land seen from the body's centre, so a
    /// small body has large rivers too, for its size.</summary>
    /// <param name="cells">Of the whole body's map.</param>
    public static double LargeRiver(int cells) => Math.Max(Large, LargeCells * 4 * Math.PI / cells) * EarthRunoff * UnitsPerMetre * (1L << 40);

    /// <summary>The height each cell is pushed towards, after <see cref="Wear"/>: where it would stand without water.</summary>
    public ReadOnlyMemory<float> Goal => _goal;

    /// <summary>Wears the ground.</summary>
    /// <param name="water">Each cell's runoff, <see cref="UnitsPerMetre"/> times its area.</param>
    /// <param name="wear">How many times faster than middling rock each cell wears.</param>
    /// <param name="height">Starts as the ground before and ends as the ground after.</param>
    public void Wear(ReadOnlyMemory<long> water, ReadOnlyMemory<float> wear, Memory<float> height)
    {
        var cutting = CuttingByWater;
        Action<int> cut = cell => Cut(cell, cutting * wear.Span[cell], height.Span);
        for (var round = 0; round < Rounds; round++)
        {
            _drainage.Route(height);
            _drainage.Accumulate(water);
            Lift(height);
            _drainage.DownstreamFirst(cut);
        }

        OpenGorges(height.Span);
    }

    // A river that leaves a cell over its corner cuts between cells that stay high on all four sides, which would be drawn as a
    // string of holes. A valley so wide takes a flank down with it: the lowest, but one at the sea only where there is no other.
    // That can make the next gorge, so it goes on until there is none. Each step takes a cell down to the same height above a
    // lower one, so there is an end.
    private void OpenGorges(Span<float> height)
    {
        var deepest = (float)(3 * _low);
        for (var isOpen = false; !isOpen;)
        {
            isOpen = true;
            foreach (var cell in _drainage.LandCells.Span)
            {
                if (height[cell] < 0)
                {
                    continue;
                }

                var (flank, atTheSea) = (-1, -1);
                for (var slot = 0; slot < 4; slot++)
                {
                    var beside = _grid.Neighbour(cell, slot);
                    ref var lowest = ref _isShore.Span[beside] == 0 ? ref flank : ref atTheSea;
                    lowest = lowest < 0 || height[beside] < height[lowest] ? beside : lowest;
                }

                // Compared with the same sum that is written, so rounding can't bring a cell back here.
                var most = height[cell] + deepest;
                var isGorge = (flank < 0 || height[flank] > most) && (atTheSea < 0 || height[atTheSea] > most);
                flank = flank < 0 ? atTheSea : flank;

                // Only where the ground changed: a body without water keeps its own.
                if (isGorge && (height[cell] != _before.Span[cell] || height[flank] != _before.Span[flank]))
                {
                    (height[flank], isOpen) = (most, false);
                }
            }

            _context.PausePoint();
        }
    }

    private void Cut(int cell, double cutting, Span<float> height)
    {
        var surface = _surface.Span;
        double water = _drainage.Drained.Span[cell];
        var isShore = _isShore.Span[cell] != 0;
        if (isShore && water < _large)
        {
            // Under a lake's water it is still the lake that others run into.
            height[cell] = _before.Span[cell];
            surface[cell] = Math.Max(height[cell], surface[_drainage.Receiver.Span[cell]]);
            return;
        }

        var next = _drainage.Receiver.Span[cell];
        double below = surface[next];
        var goal = GoalOf(_before.Span[cell], isShore ? 0 : _lift.Span[cell]);
        _goal.Span[cell] = (float)goal;
        if (goal <= below)
        {
            // Under a lake no river cuts.
            (height[cell], surface[cell]) = ((float)goal, (float)below);
            return;
        }

        height[cell] = surface[cell] = (float)Balance(goal, below, cutting * Math.Sqrt(water) / _drainage.Distance(cell, next), _before.Span[cell], _low);
    }

    /// <summary>Where a cell stands between its goal and the water below it.</summary>
    /// <param name="goal">Metres above the sea, higher than <paramref name="below"/>.</param>
    /// <param name="below">The surface of the water it runs to.</param>
    /// <param name="against">Cutting against push.</param>
    /// <param name="before">The height it had, which says whether it is low country.</param>
    /// <param name="low">As for the constructor.</param>
    public static double Balance(double goal, double below, double against, double before, double low)
    {
        // In low country a river lays down nearly as much as it takes: without that a tenth of all land would be a plain at the
        // sea's level.
        against = against * before * before / ((before * before) + (4 * low * low));

        // A mean of the two, which rounding may put under the lower one.
        return Math.Max(below, (goal + (against * below)) / (1 + against));
    }

    private double GoalOf(double before, double lift)
    {
        var room = _highest - before;
        var rise = Rise * lift * Math.Clamp(before / _low, 0, 1);
        return room > 0 && rise > 0 ? before + (rise * room / (rise + room)) : before;
    }

    private void MarkShore() => _context.For(_grid.Count, Grain, (from, to) =>
    {
        for (var cell = from; cell < to; cell++)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(cell, slot) is >= 0 and var other && (_before.Span[other] < 0 || _drainage.IsOutlet(other)))
                {
                    _isShore.Span[cell] = 1;
                }
            }
        }
    });

    // Takes in how far the land around each cell was worn down, on blocks of cells and read back between their middles.
    private void Lift(ReadOnlyMemory<float> height)
    {
        var step = _grid.Size / _blocks.Size;
        _context.For(_blocks.Count, 256, (from, to) =>
        {
            var now = height.Span;
            var before = _before.Span;
            for (var block = from; block < to; block++)
            {
                var (face, x, y) = _blocks.Place(block);
                var sum = 0.0;
                for (var k = 0; k < step * step; k++)
                {
                    var cell = BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), _grid.Size);
                    sum += before[cell] > 0 ? before[cell] - now[cell] : 0;
                }

                _worn.Span[block] = (float)(sum / (step * step));
            }
        });

        // Each pass spreads by 0.4 blocks², so this many give the reach.
        var reach = Around * _blocks.Size / (Math.PI / 2);
        for (var pass = (int)Math.Round(reach * reach / 0.4); pass > 0; pass--)
        {
            _context.For(_blocks.Count, Grain, (from, to) =>
            {
                var worn = _worn.Span;
                var spread = _spare.Span;
                var beside = _besideBlock.Span;
                for (var block = from; block < to; block++)
                {
                    var at = block * BodyGrid.Slots;
                    spread[block] = (worn[block] + worn[beside[at]] + worn[beside[at + 1]] + worn[beside[at + 2]] + worn[beside[at + 3]]) / 5;
                }
            });
            (_worn, _spare) = (_spare, _worn);
        }

        var land = _drainage.LandCells;
        _context.For(land.Length, Grain, (from, to) =>
        {
            var lift = _lift.Span;
            foreach (var cell in land.Span[from..to])
            {
                lift[cell] += (float)(News * (Math.Max(0, WornAround(cell, step)) - lift[cell]));
            }
        });
    }

    // Between the four nearest blocks, over a face's edge too.
    private double WornAround(int cell, int step)
    {
        var (face, x, y) = _grid.Place(cell);
        var home = BodyGrid.Number(face, x / step, y / step, _blocks.Size);
        var worn = _worn.Span;
        if (step == 1)
        {
            return worn[home];
        }

        var (right, up) = ((((x % step) + 0.5) / step) - 0.5, (((y % step) + 0.5) / step) - 0.5);
        var beside = _besideBlock.Span.Slice(home * BodyGrid.Slots, BodyGrid.Slots);
        var (across, along, corner) = (beside[right > 0 ? 0 : 1], beside[up > 0 ? 2 : 3], beside[up > 0 ? (right > 0 ? 4 : 5) : (right > 0 ? 6 : 7)]);
        double mine = worn[home], a = worn[across], b = worn[along];
        var c = corner >= 0 ? worn[corner] : (mine + a + b) / 3;
        (right, up) = (Math.Abs(right), Math.Abs(up));
        return ((1 - up) * (((1 - right) * mine) + (right * a))) + (up * (((1 - right) * b) + (right * c)));
    }
}
