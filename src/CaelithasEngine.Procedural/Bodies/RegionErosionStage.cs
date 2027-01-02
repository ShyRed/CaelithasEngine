using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What the erosion of regions reads of a body besides its coarse map.</summary>
/// <param name="Seed">Picks the ways on even ground and each cell's rock.</param>
/// <param name="Limits">How far ground may be moved.</param>
/// <param name="Low">Metres above the sea up to which land is low country, as for the whole body.</param>
/// <param name="Evaporation">How much the air takes from lakes (<see cref="Lakes.Evaporation"/>). In the key only where a body asks for it, so that no
/// other's solve is made again.</param>
internal readonly record struct RegionErosionParameters(Seed Seed, HeightLimits Limits, double Low, double Evaporation = 0) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Limits.Scale);
        writer.Write(Low);
        if (Evaporation != 0)
        {
            writer.Write("lakes");
            writer.Write(Evaporation);
        }
    }
}

/// <summary>A solve's second stage: ridges and side valleys the coarse map is too coarse for.</summary>
/// <remarks>
/// <para>
/// The same balance as the whole body's (<see cref="Erosion"/>), on cells a quarter as wide: rivers cut, and the crust pushes
/// ground towards a goal, the one coarse ground had itself. So a region needs nothing from afar.
/// </para>
/// <para>
/// <b>Neighbours' solves fit together,</b> as large rivers, lakes and the sea are held alike in each (<see cref="HeldWaters"/>), and
/// the land beside the sea keeps its height, so the shore stays. Water that comes in from outside the solve is the coarse map's.
/// At the solve's rim ground stays as it is; that lies far outside the region.
/// </para>
/// <para>
/// <b>Ground moves within limits</b> (<see cref="HeightLimits"/>): a ridge rises so far over coarse ground at most, and a river cuts so
/// deep, a stream never deeper than a large river would lie there. Both hold in every round and not only at the end, so rivers find
/// their ways over ground that is within them.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class RegionErosionStage : RegionStage<RegionErosionParameters>
{
    // So often routed and cut, as the whole body is.
    private const int Rounds = 30;

    // Rock differs so many times as much between cells of a region as the coarse map says: with less, steep and gentle land are
    // more alike than on Earth, to which this is fitted.
    private const double Contrast = 1.5;

    // How deep a gorge one cell wide may be, in metres on ground of Earth's heights. On Earth 63 of 1.8 million cells are deeper.
    private const double Gorge = 500;

    private const int Grain = 1024;

    public override string Id => "region-erosion";

    public override int Version => 5;

    protected override RegionErosionParameters Read(BodyInput body) => new(body.Recipe.Seed, HeightLimits.Of(body), ErosionStage.Low * HeightStage.ScaleOf(body), body.Recipe.Lakes.Evaporation);

    protected override ChangeLimit Limit(RegionErosionParameters parameters) => new((HeightLimits.Up + HeightLimits.Down) * parameters.Limits.Scale, HeightLimits.Down * parameters.Limits.Scale);

    protected override BodyMap Run(RegionErosionParameters parameters, RegionStageInput input, GenContext context)
    {
        var before = input.Before.Layer<float>(HeightStage.Layer);
        var height = before.Values.ToArray();
        var (ways, flow) = (new int[height.Length], new float[height.Length]);
        Array.Fill(ways, RegionRivers.Ends);
        if (input.Wear is { } wear && parameters.Limits.Scale > 0)
        {
            var solve = new Solve(parameters, input.Grid, wear, input.Shape.Strength, before.Memory, context);
            solve.Wear(height);
            solve.Drain(height, ways, flow);
        }

        return new BodyMap(input.Grid, [new BodyLayer<float>(HeightStage.Layer, height), new BodyLayer<int>(RegionRivers.Ways, ways), new BodyLayer<float>(RegionRivers.Flow, flow)]);
    }

    /// <summary>One region in the making.</summary>
    private sealed class Solve
    {
        private readonly BodyGrid _grid;
        private readonly CoarseWear _coarse;
        private readonly BodyField _strength;
        private readonly GenContext _context;
        private readonly Drainage _drainage;
        private readonly ReadOnlyMemory<float> _before;
        private readonly double _scale;
        private readonly double _low;

        // Of each cell: where it is pushed to, how deep it may be cut, how fast it wears, and its water with what comes in there.
        private readonly Memory<float> _goal;
        private readonly Memory<float> _lowest;
        private readonly Memory<float> _wear;
        private readonly Memory<long> _water;

        // Where water ends and how high it stands there, NaN elsewhere; and land that keeps its height.
        private readonly Memory<float> _held;
        private readonly Memory<byte> _stays;
        private readonly Memory<float> _surface;

        public Solve(RegionErosionParameters parameters, BodyGrid grid, CoarseWear coarse, BodyField strength, ReadOnlyMemory<float> before, GenContext context)
        {
            (_grid, _coarse, _strength, _before, _context, _scale) = (grid, coarse, strength, before, context, parameters.Limits.Scale);
            _low = parameters.Low;
            (_goal, _lowest, _wear) = (context.Rent<float>(grid.Count), context.Rent<float>(grid.Count), context.Rent<float>(grid.Count));
            (_water, _held) = (context.Rent<long>(grid.Count), context.Rent<float>(grid.Count));
            (_stays, _surface) = (context.Rent<byte>(grid.Count), context.Rent<float>(grid.Count));
            var own = parameters.Seed.Derive("fine-hardness");
            context.For(grid.Count, Grain, (from, to) => Read(own, from, to));
            context.For(grid.Count, Grain, KeepBanks);
            TakeInWater();
            _drainage = new Drainage(grid, parameters.Seed.Derive("fine-routing"), context);
            _drainage.HoldOutlets(_held.Span);
            _held.CopyTo(_surface);
        }

        public void Wear(float[] height)
        {
            for (var cell = 0; cell < height.Length; cell++)
            {
                // A river's bed is the ground there. Lakes and the sea stand over ground that stays.
                if (_stays.Span[cell] == 0 && !float.IsNaN(_held.Span[cell]))
                {
                    height[cell] = _held.Span[cell];
                }
            }

            var cutting = Erosion.CuttingByWater;
            Action<int> cut = cell => Cut(cell, cutting, height);
            for (var round = 0; round < Rounds; round++)
            {
                _drainage.Route(height);
                _drainage.Accumulate(_water);
                _drainage.DownstreamFirst(cut);
                _context.PausePoint();
            }

            OpenGorges(height);
        }

        // Where water goes on the finished ground, and how much: what rivers are made from. Where the air takes from lakes, less goes on, and it ends
        // in those that lose all they get.
        public void Drain(float[] height, int[] ways, float[] flow)
        {
            int[] lakes;
            LakeBalance? balance = null;
            if (_coarse.Waters.Loses is { } loses)
            {
                balance = new LakeBalance(_grid, _drainage, height, _water, LossesOf(loses), _held, _context);
                balance.Solve();
                lakes = balance.Full;
                foreach (var end in balance.Ends)
                {
                    // Its own number tells it from held water and the rim, where water ends too.
                    (ways[end], flow[end]) = (RegionRivers.Ends | ((end + 1) << 4), balance.Water[end]);
                }
            }
            else
            {
                _drainage.Route(height);
                _drainage.Accumulate(_water);
                lakes = _drainage.Lakes(height);
            }

            var firsts = FirstOnTheBody(lakes);
            var receivers = balance?.Receiver ?? _drainage.Receiver;
            _context.For(ways.Length, Grain, (from, to) =>
            {
                var receiver = receivers.Span;
                for (var cell = from; cell < to; cell++)
                {
                    if (receiver[cell] < 0)
                    {
                        continue;
                    }

                    var slot = 0;
                    while (_grid.Neighbour(cell, slot) != receiver[cell])
                    {
                        slot++;
                    }

                    ways[cell] = slot | (lakes[cell] < 0 ? 0 : (firsts[lakes[cell]] + 1) << 4);
                    flow[cell] = balance is null ? _drainage.Drained.Span[cell] : balance.Water[cell];
                }
            });
            FitToLargeRivers(receivers.Span, flow);
        }

        // Fine ground drains some land another way than the coarse map, which says what large rivers carry. So more may come to one than it has, and it would
        // go on narrower. Then all rivers that come in there have so much less, each by the same share from its springs on: so they still add up.
        private void FitToLargeRivers(ReadOnlySpan<int> receiver, float[] flow)
        {
            var waters = _coarse.BodyWaters;
            var share = _context.Rent<double>(_grid.Count).Span;
            var way = _context.Rent<int>(_grid.Count).Span;
            share.Clear();
            for (var cell = 0; cell < flow.Length; cell++)
            {
                if (receiver[cell] >= 0 && float.IsNaN(_held.Span[cell]))
                {
                    share[receiver[cell]] += float.IsNaN(_held.Span[receiver[cell]]) ? 0 : flow[cell];
                }
            }

            for (var cell = 0; cell < flow.Length; cell++)
            {
                if (receiver[cell] < 0)
                {
                    var river = share[cell] > 0 ? waters.Held.IndexOf(_grid.BodyCell(cell)) : -1;
                    share[cell] = river >= 0 && share[cell] > waters.LargeWater[river] ? waters.LargeWater[river] / share[cell] : 1;
                }
                else
                {
                    share[cell] = -1;
                }
            }

            for (var start = 0; start < flow.Length; start++)
            {
                var (cell, steps) = (start, 0);
                for (; share[cell] < 0; cell = receiver[cell])
                {
                    way[steps++] = cell;
                }

                var found = share[cell];
                while (steps > 0)
                {
                    cell = way[--steps];
                    share[cell] = found;
                    flow[cell] = (float)(flow[cell] * found);
                }
            }
        }

        private Memory<long> LossesOf(OpenWater water)
        {
            var (losses, waters) = (_context.Rent<long>(_grid.Count), _coarse.Waters);
            _context.For(_grid.Count, Grain, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    losses.Span[cell] = _grid.BodyCell(cell) is >= 0 and var number ? water.UnitsIn(waters.BlockOf(number)) * _grid.Area(cell) : 0;
                }
            });
            return losses;
        }

        // A lake's cell with the lowest number on the body, by its lowest one here: over a face's edge these differ.
        private Dictionary<int, int> FirstOnTheBody(int[] lakes)
        {
            var firsts = new Dictionary<int, int>();
            for (var cell = 0; cell < lakes.Length; cell++)
            {
                if (lakes[cell] >= 0 && (!firsts.TryGetValue(lakes[cell], out var first) || _grid.BodyCell(cell) < _grid.BodyCell(first)))
                {
                    firsts[lakes[cell]] = cell;
                }
            }

            return firsts;
        }

        private void Read(Seed own, int from, int to)
        {
            var whole = BodyGrid.Whole(_grid.Size);
            for (var cell = from; cell < to; cell++)
            {
                var number = _grid.BodyCell(cell);
                (_held.Span[cell], _stays.Span[cell]) = (float.NaN, 0);
                if (number < 0)
                {
                    (_water.Span[cell], _stays.Span[cell]) = (0, 1);
                    continue;
                }

                var ground = _before.Span[cell];
                var direction = _grid.Direction(cell);
                // Frozen ground hardly wears, so it hardly rises for it either.
                var thaw = _coarse.ThawOf(direction, ground);
                var rise = thaw * Math.Max(0, _coarse.Rise.Sample(direction, out _)) * Math.Clamp(ground / _low, 0, 1);
                _goal.Span[cell] = (float)(ground + rise);

                // No stream cuts deeper than a large river would lie there, or it would take away the banks of those that are held.
                _lowest.Span[cell] = (float)Math.Max(_coarse.Limits.Lowest(ground, _strength.Sample(direction)), Math.Min(ground, _coarse.Bed.Sample(direction, out _)));
                _water.Span[cell] = (long)(Math.Max(0, _coarse.Runoff.Sample(direction, out _)) * Erosion.UnitsPerMetre) * _grid.Area(cell);

                // Middling rock is 128.
                var hardness = 128 + (Contrast * (_coarse.Rock.Sample(direction, out _) - 128)) - (64 * ErosionStage.OfItsOwn * ((2 * own.At((ulong)number).ToUnitDouble()) - 1));
                _wear.Span[cell] = (float)(ErosionStage.WearOf(hardness) * thaw);

                var kind = _coarse.Waters.At(number, ground, out var level);
                if (kind != Water.None)
                {
                    (_held.Span[cell], _stays.Span[cell]) = (level, kind == Water.River ? (byte)0 : (byte)1);
                    continue;
                }

                var stays = ground < 0;
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    var other = _grid.Neighbour(cell, slot);
                    if (other >= 0)
                    {
                        stays |= _before.Span[other] < 0;
                    }
                    else if (whole.Neighbour(number, slot) >= 0)
                    {
                        // The solve's rim: water leaves it over ground as it was.
                        (_held.Span[cell], stays) = (Math.Max(0, ground), true);
                    }
                }

                _stays.Span[cell] = stays ? (byte)1 : (byte)0;
            }
        }

        // Ground beside a river or a lake isn't cut below its level, or the water would stand over its banks.
        private void KeepBanks(int from, int to)
        {
            var held = _held.Span;
            var before = _before.Span;
            var lowest = _lowest.Span;
            for (var cell = from; cell < to; cell++)
            {
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    if (_grid.Neighbour(cell, slot) is >= 0 and var other && !float.IsNaN(held[other]))
                    {
                        lowest[cell] = Math.Max(lowest[cell], Math.Min(before[cell], held[other]));
                    }
                }
            }
        }

        // What runs into the solve from outside comes in at the lowest ground of the coarse cell it runs to, and so does what leaves
        // a lake. Large rivers don't need it: they are held.
        private void TakeInWater()
        {
            var waters = _coarse.Waters;
            var blocks = _grid.Side / BakeRegions.Fineness;
            for (var block = 0; block < blocks * blocks; block++)
            {
                var (x, y) = (block % blocks * BakeRegions.Fineness, block / blocks * BakeRegions.Fineness);
                var first = _grid.BodyCell((y * _grid.Side) + x);
                if (first < 0)
                {
                    continue;
                }

                var (coarse, comes) = (waters.BlockOf(first), 0L);
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    if (waters.DonorOver(coarse, slot) is >= 0 and var donor
                        && (waters.LeavesALake(donor) || (!waters.IsHeld(donor) && _grid.IndexOfBody(waters.FirstCellOf(donor)) < 0)))
                    {
                        comes += waters.WaterOf(donor);
                    }
                }

                var best = -1;
                for (var k = 0; k < BakeRegions.Fineness * BakeRegions.Fineness && comes > 0; k++)
                {
                    var cell = ((y + (k / BakeRegions.Fineness)) * _grid.Side) + x + (k % BakeRegions.Fineness);
                    best = float.IsNaN(_held.Span[cell]) && _before.Span[cell] >= 0 && (best < 0 || _before.Span[cell] < _before.Span[best]) ? cell : best;
                }

                if (best >= 0)
                {
                    _water.Span[best] += comes;
                }
            }
        }

        private void Cut(int cell, double cutting, Span<float> height)
        {
            var next = _drainage.Receiver.Span[cell];
            var surface = _surface.Span;
            double below = surface[next];
            if (_stays.Span[cell] != 0)
            {
                (height[cell], surface[cell]) = (_before.Span[cell], (float)Math.Max(_before.Span[cell], below));
                return;
            }

            // Under a lake no river cuts.
            double goal = _goal.Span[cell], ground = _before.Span[cell];
            var level = goal;
            if (goal > below)
            {
                var against = cutting * _wear.Span[cell] * Math.Sqrt((double)_drainage.Drained.Span[cell]) / _drainage.Distance(cell, next);
                level = Math.Max(Erosion.Balance(goal, below, against, goal, _low), _lowest.Span[cell]);
            }

            level = level > ground ? _coarse.Limits.Raised(ground, level - ground) : level;
            (height[cell], surface[cell]) = ((float)level, (float)Math.Max(level, below));
        }

        // As in the whole body's erosion a valley one cell wide takes its lowest flank down with it, but no water that others hold
        // too, nor ground that stays.
        private void OpenGorges(float[] height)
        {
            var deepest = (float)(Gorge * _scale);
            for (var isOpen = false; !isOpen;)
            {
                isOpen = true;
                foreach (var cell in _drainage.LandCells.Span)
                {
                    var (flank, isGorge) = (-1, height[cell] >= 0);
                    for (var slot = 0; slot < 4 && isGorge; slot++)
                    {
                        var beside = _grid.Neighbour(cell, slot);
                        isGorge = beside >= 0 && height[beside] > height[cell] + deepest;
                        flank = isGorge && _stays.Span[beside] == 0 && float.IsNaN(_held.Span[beside]) && (flank < 0 || height[beside] < height[flank]) ? beside : flank;
                    }

                    if (!isGorge || flank < 0)
                    {
                        continue;
                    }

                    // Only a flank that really comes down counts, or it would go on for ever.
                    // And ground without water keeps its own.
                    var lower = Math.Max(height[cell] + deepest, _lowest.Span[flank]);
                    var isWorn = height[cell] != _before.Span[cell] || height[flank] != _before.Span[flank];
                    if (isWorn && lower < height[flank])
                    {
                        (height[flank], isOpen) = (lower, false);
                    }
                }

                _context.PausePoint();
            }
        }
    }
}
