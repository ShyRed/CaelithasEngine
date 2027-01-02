using System.Buffers;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>
/// Runs a <see cref="TextureGraph"/> at one size: each node into a pooled float tile, returned to the pool once the last
/// node that reads it has run. Texel (x, y) samples the tile at ((x + origin.x + 0.5) / size, (y + origin.y + 0.5) / size).
/// </summary>
/// <remarks>
/// The origin moves where the tile starts, in whole texels. A graph that tiles gives the same map rolled by the origin,
/// which is how the tiling test checks every op (<c>MaterialGeneratorTests</c>).
/// </remarks>
[Deterministic]
internal sealed partial class TextureGraphRunner : IDisposable
{
    private const int AODirections = 8;
    private const int AOSteps = 8;

    private readonly TextureGraph _graph;
    private readonly int _size;
    private readonly Seed _seed;
    private readonly int _originX;
    private readonly int _originY;
    private readonly float[]?[] _tiles;
    private readonly LeafBundle?[] _leaves;

    // The stones laid last, and for which op.
    private List<Laid>? _laid;
    private GraphNode _laidFor;
    private readonly FlowerHeadAtlas?[] _flowers;
    private readonly BarkBundle?[] _barks;
    private readonly TwigBundle?[] _twigs;

    private TextureGraphRunner(TextureGraph graph, int size, Seed seed, int originX, int originY)
    {
        _originX = originX;
        _originY = originY;
        _graph = graph;
        _size = size;
        _seed = seed;
        _tiles = new float[]?[graph.NodeCount];
        _leaves = new LeafBundle?[graph.Leaves.Length];
        _flowers = new FlowerHeadAtlas?[graph.Flowers.Length];
        _barks = new BarkBundle?[graph.Barks.Length];
        _twigs = new TwigBundle?[graph.Twigs.Length];
    }

    /// <summary>Runs every node; the output nodes' tiles stay until <see cref="Dispose"/>.</summary>
    public static TextureGraphRunner Run(TextureGraph graph, int size, Seed seed, in GenContext context, int originX = 0, int originY = 0)
    {
        var runner = new TextureGraphRunner(graph, size, seed, originX, originY);
        try
        {
            runner.RunAll(context);
            return runner;
        }
        catch
        {
            runner.Dispose();
            throw;
        }
    }

    /// <summary>A node's tile: <c>size²</c> texels of its channel count, interleaved.</summary>
    public ReadOnlySpan<float> Tile(TextureNode node) => _tiles[node.Index].AsSpan(0, _size * _size * node.Channels);

    public void Dispose()
    {
        for (var i = 0; i < _tiles.Length; i++)
        {
            if (_tiles[i] is { } tile)
            {
                ArrayPool<float>.Shared.Return(tile);
                _tiles[i] = null;
            }
        }
    }

    private static double Wrap(double t) => t - Math.Floor(t + 0.5); // into [-0.5, 0.5)

    private static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

    private void RunAll(in GenContext context)
    {
        var nodes = _graph.Nodes;
        var lastUse = new int[nodes.Length];
        for (var i = 0; i < nodes.Length; i++)
        {
            foreach (var input in (ReadOnlySpan<int>)[nodes[i].A, nodes[i].B, nodes[i].C])
            {
                if (input >= 0)
                {
                    lastUse[input] = i;
                }
            }
        }

        var outputs = _graph.Outputs;
        foreach (var output in (ReadOnlySpan<int>)[outputs.Albedo.Index, outputs.Normal.Index, outputs.Height.Index, outputs.Roughness.Index,
            outputs.Occlusion.Index, outputs.Metallic.Index, outputs.Alpha?.Index ?? -1])
        {
            if (output >= 0)
            {
                lastUse[output] = int.MaxValue;
            }
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            context.ThrowIfCancelled();
            var node = nodes[i];
            var tile = ArrayPool<float>.Shared.Rent(_size * _size * node.Channels);
            _tiles[i] = tile;
            var output = tile.AsSpan(0, _size * _size * node.Channels);
            switch (node.Op)
            {
                case TextureOp.Constant:
                    output.Fill((float)node.P0);
                    break;
                case TextureOp.Noise:
                    Noise(node, output, context);
                    break;
                case TextureOp.Worley:
                    Worley(node, output);
                    break;
                case TextureOp.Waves:
                    Waves(node, output);
                    break;
                case TextureOp.Ripples:
                    Ripples(node, output);
                    break;
                case TextureOp.Pack:
                    Pack(node, output);
                    break;
                case TextureOp.Fractures:
                    Fractures(node, output, context);
                    break;
                case TextureOp.Gradient:
                    Gradient(node, output);
                    break;
                case TextureOp.Splat:
                    Splat(node, output);
                    break;
                case TextureOp.Blend:
                    Blend(node, output);
                    break;
                case TextureOp.Warp:
                    Warp(node, output);
                    break;
                case TextureOp.Blur:
                    Blur(node, output);
                    break;
                case TextureOp.Levels:
                    Levels(node, output);
                    break;
                case TextureOp.Map:
                    Map(node, output);
                    break;
                case TextureOp.HeightToNormal:
                    HeightToNormal(node, output);
                    break;
                case TextureOp.Curvature:
                    Curvature(node, output);
                    break;
                case TextureOp.Leaf:
                    Leaf(node, output, context);
                    break;
                case TextureOp.Bark:
                    Bark(node, output, context);
                    break;
                case TextureOp.FlowerHead:
                    FlowerHead(node, output, context);
                    break;
                case TextureOp.Twig:
                    Twig(node, output, context);
                    break;
                default:
                    HeightToAO(node, output, context);
                    break;
            }

            // Free every input this node read last.
            foreach (var input in (ReadOnlySpan<int>)[node.A, node.B, node.C])
            {
                if (input >= 0 && lastUse[input] == i && _tiles[input] is { } done)
                {
                    ArrayPool<float>.Shared.Return(done);
                    _tiles[input] = null;
                }
            }
        }
    }

    private ReadOnlySpan<float> Input(int index) => _tiles[index].AsSpan(0, _size * _size * _graph.Nodes[index].Channels);

    private double U(int x) => (x + _originX + 0.5) / _size;

    private double V(int y) => (y + _originY + 0.5) / _size;

    private int WrapIndex(int i) => ((i % _size) + _size) % _size;

    // Octave k reads its own field (seed.At(k)) at 2^k times the cells, each axis repeating every 2^k times its cells,
    // moved by less than a cell (as Fbm does), so the sum repeats once per tile along each axis.
    private void Noise(in GraphNode node, Span<float> output, in GenContext context)
    {
        var seed = _seed.At((ulong)node.P0);
        var ridged = (NoiseKind)node.I0 == NoiseKind.Ridged;
        var octaves = node.I2;
        output.Clear();
        var sum = 0.0;
        for (var k = 0; k < octaves; k++)
        {
            context.PausePoint();
            var octave = seed.At((ulong)k);
            var key = NoiseKey.From(octave);
            var across = (uint)node.I1 << k;
            var down = (uint)node.P1 << k;
            var period = new uint3(across, down, 1);
            var offset = new double3(octave.At(1).ToUnitDouble(), octave.At(2).ToUnitDouble(), octave.At(3).ToUnitDouble());
            var amplitude = 1.0 / (1L << k);
            sum += amplitude;
            for (var y = 0; y < _size; y++)
            {
                var py = (V(y) * down) + offset.Y;
                for (var x = 0; x < _size; x++)
                {
                    var n = GradientNoise.Sample(key, new double3((U(x) * across) + offset.X, py, offset.Z), period, out _);
                    ref var texel = ref output[(y * _size) + x];
                    texel = (float)(texel + (amplitude * (ridged ? 1 - Math.Abs(n) : n)));
                }
            }
        }

        for (var i = 0; i < output.Length; i++)
        {
            output[i] = (float)(ridged ? output[i] / sum : 0.5 + (0.5 * output[i] / sum));
        }
    }

    private void Worley(in GraphNode node, Span<float> output)
    {
        var cells = node.I1;
        var key = NoiseKey.From(_seed.At((ulong)node.P0));
        var period = new uint3((uint)cells, (uint)cells, (uint)cells);
        var kind = (WorleyKind)node.I0;
        if (kind == WorleyKind.Border)
        {
            var borders = new CellBorders(_seed.At((ulong)node.P0), cells);
            for (var t = 0; t < output.Length; t++)
            {
                output[t] = (float)borders.DistanceAt(U(t % _size) * cells, V(t / _size) * cells);
            }

            return;
        }

        for (var y = 0; y < _size; y++)
        {
            for (var x = 0; x < _size; x++)
            {
                var f = WorleyNoise.Sample(key, new double3(U(x) * cells, V(y) * cells, 0.5), period);
                var f1 = Math.Sqrt(f.X);
                var f2 = Math.Sqrt(f.Y);
                output[(y * _size) + x] = (float)(kind switch
                {
                    WorleyKind.F1 => f1,
                    WorleyKind.F2 => f2,
                    _ => f2 - f1,
                });
            }
        }
    }

    private void Waves(in GraphNode node, Span<float> output)
    {
        var by = node.A >= 0 ? Input(node.A) : default;
        for (var y = 0; y < _size; y++)
        {
            for (var x = 0; x < _size; x++)
            {
                var phase = (node.I0 * U(x)) + (node.I1 * V(y)) + (node.A >= 0 ? node.P0 * by[(y * _size) + x] : 0);
                output[(y * _size) + x] = (float)(0.5 + (0.5 * DetMath.Sin(2 * Math.PI * (phase - Math.Floor(phase)))));
            }
        }
    }

    // Waves in a ripple's band.
    private const int Band = 12;

    // The waves of a narrow band, summed as numbers of two parts: their angle is where in a ripple a place lies, and where their length is near 0 one ends.
    private void Ripples(in GraphNode node, Span<float> output)
    {
        var by = node.A >= 0 ? Input(node.A) : default;
        var (down, spread, lean, seed) = (node.I0, node.P1, node.P2, _seed.At((ulong)node.P0));
        var across = ArrayPool<double2>.Shared.Rent(2 * Band * _size);
        var columns = across.AsSpan(0, Band * _size);
        var rows = across.AsSpan(Band * _size, Band * _size);
        for (var wave = 0; wave < Band; wave++)
        {
            // About as often far from the middle as a bell curve has it.
            var draw = seed.At((ulong)wave);
            var turns = (int)Math.Round(2 * (draw.At(0).ToUnitDouble() + draw.At(1).ToUnitDouble() + draw.At(2).ToUnitDouble() - 1.5) * spread * down);
            var count = Math.Max(1, (int)Math.Round((1 + (2 * (draw.At(3).ToUnitDouble() + draw.At(4).ToUnitDouble() + draw.At(5).ToUnitDouble() - 1.5) * spread)) * down));
            var start = draw.At(6).ToUnitDouble();
            for (var k = 0; k < _size; k++)
            {
                columns[(wave * _size) + k] = Turned((turns * U(k)) + start);
                rows[(wave * _size) + k] = Turned(count * V(k));
            }
        }

        // As high as its highest place.
        var most = 0.0;
        for (var k = 0; k < 64; k++)
        {
            most = Math.Max(most, Leaning(k / 64.0, lean));
        }

        for (var y = 0; y < _size; y++)
        {
            for (var x = 0; x < _size; x++)
            {
                var (real, other) = (0.0, 0.0);
                for (var wave = 0; wave < Band; wave++)
                {
                    var (a, b) = (columns[(wave * _size) + x], rows[(wave * _size) + y]);
                    real += (a.X * b.X) - (a.Y * b.Y);
                    other += (a.X * b.Y) + (a.Y * b.X);
                }

                var strong = Clamp01(Math.Sqrt(((real * real) + (other * other)) / Band) / 0.45);
                var t = (y * _size) + x;
                var phase = (DetMath.Atan2(other, real) / (2 * Math.PI)) + (node.A >= 0 ? by[t] : 0);
                output[t] = (float)(0.5 + (0.5 * strong * strong * (3 - (2 * strong)) * Leaning(phase - Math.Floor(phase), lean) / most));
            }
        }

        ArrayPool<double2>.Shared.Return(across);

        static double2 Turned(double turns)
        {
            var angle = 2 * Math.PI * (turns - Math.Floor(turns));
            return new double2(DetMath.Cos(angle), DetMath.Sin(angle));
        }

        // A wave, and those of half its width and less, which lean it over.
        static double Leaning(double phase, double lean)
        {
            var (sum, share) = (0.0, 1.0);
            for (var part = 1; part <= (lean > 0 ? 4 : 1); part++)
            {
                var turns = part * phase;
                sum += share / part * DetMath.Sin(2 * Math.PI * (turns - Math.Floor(turns)));
                share *= lean;
            }

            return sum;
        }
    }

    // A stone of a Pack op: its middle, half its width and length, how it is turned, how high it is and lies, and the draws of its own.
    private readonly record struct Laid(double X, double Y, double Across, double Along, double Cos, double Sin, double Height, double Base, Seed Draws)
    {
        // How far it reaches from its middle towards a direction of length 1.
        public double Towards(double x, double y)
        {
            var (across, along) = (((x * Cos) + (y * Sin)) / Across, ((y * Cos) - (x * Sin)) / Along);
            return 1 / Math.Sqrt((across * across) + (along * along));
        }
    }

    private void Pack(in GraphNode node, Span<float> output)
    {
        output.Clear();
        var givesNumber = (SplatOutput)(node.I0 >> 24) == SplatOutput.Number;
        var rounded = ((node.I0 >> 8) & 0xFF) / 255.0;
        Span<double3> sides = stackalloc double3[PackedSides + 1];

        // Its height and its numbers are most often asked for one after the other.
        var key = node with { I0 = 0 };
        if (_laid is null || _laidFor != key)
        {
            (_laid, _laidFor) = (Lay(node, _seed.At((ulong)node.P0)), key);
        }

        var heights = givesNumber ? ArrayPool<float>.Shared.Rent(output.Length) : null;
        var tops = givesNumber ? heights.AsSpan(0, output.Length) : output;
        tops.Clear();
        foreach (var stone in _laid)
        {
            BreakPacked(stone.Draws, sides);
            var number = (float)stone.Draws.At(NumberDraw).ToUnitDouble();
            var reach = Math.Max(stone.Across, stone.Along);
            var x0 = (int)Math.Floor(((stone.X - reach) * _size) - 0.5);
            var x1 = (int)Math.Ceiling(((stone.X + reach) * _size) - 0.5);
            var y0 = (int)Math.Floor(((stone.Y - reach) * _size) - 0.5);
            var y1 = (int)Math.Ceiling(((stone.Y + reach) * _size) - 0.5);
            for (var y = y0; y <= y1; y++)
            {
                var dy = ((y + 0.5) / _size) - stone.Y;
                var row = WrapIndex(y - _originY) * _size;
                for (var x = x0; x <= x1; x++)
                {
                    var dx = ((x + 0.5) / _size) - stone.X;
                    var value = Stone(sides, ((dx * stone.Cos) + (dy * stone.Sin)) / stone.Across, ((dy * stone.Cos) - (dx * stone.Sin)) / stone.Along, rounded);
                    var t = row + WrapIndex(x - _originX);
                    var top = (float)Clamp01((value * stone.Height) + stone.Base);
                    if (value > 0.02 && top > tops[t])
                    {
                        tops[t] = top;
                        if (givesNumber)
                        {
                            output[t] = number;
                        }
                    }
                }
            }
        }

        if (heights is not null)
        {
            ArrayPool<float>.Shared.Return(heights);
        }
    }

    private const int PackedSides = 7;

    // As Break, but with steep sides around a wide top, which on every second stone is flat and lies low: seen from above, that is most of what shows of it.
    private static void BreakPacked(Seed stamp, Span<double3> sides)
    {
        for (var side = 0; side < PackedSides; side++)
        {
            var draw = StoneDraw + (3 * (ulong)side);
            var turn = 2 * Math.PI * (side + (0.9 * stamp.At(draw).ToUnitDouble())) / PackedSides;
            var away = 0.68 + (0.30 * stamp.At(draw + 1).ToUnitDouble());
            var steep = 1 / (0.12 + (0.35 * stamp.At(draw + 2).ToUnitDouble()));
            sides[side] = new double3(steep * DetMath.Cos(turn), steep * DetMath.Sin(turn), steep * away);
        }

        const ulong top = StoneDraw + (3 * PackedSides);
        var isFlat = stamp.At(top + 2).ToUnitDouble() < 0.5;
        var tilt = isFlat ? 0.12 : 0.45;
        sides[PackedSides] = new double3(tilt * Signed(stamp.At(top)), tilt * Signed(stamp.At(top + 1)), isFlat ? 0.62 : 0.85);
    }

    // Stones in the order of their size, each where no other lies yet, or a little on one that does. The next one's width goes by how much of the ground is covered already.
    private static List<Laid> Lay(in GraphNode node, Seed seed)
    {
        const int most = 65_536;
        const int tries = 400_000;
        var (largest, smallest, cover, falloff, stretch, leaning, lower) = (node.P1, node.P2, node.P3, node.P4, node.P5, node.I1 / 255.0, node.I2 / 255.0);
        var laid = new List<Laid>();
        var cells = Math.Clamp((int)(1 / (largest * Math.Sqrt((2 * stretch) - 1))), 1, 256);
        cells = cells < 3 ? 1 : cells;
        var byCell = new List<int>[cells * cells];
        var (covered, counted, missed) = (0.0, 0.0, 0);
        for (var k = 0; k < tries && covered < cover && laid.Count < most; k++)
        {
            var width = Math.Clamp(smallest * DetMath.Exp(-DetMath.Log(Math.Max(counted / cover, 1e-6)) / falloff), smallest, largest);
            var draw = seed.At((ulong)k);
            var (x, y) = (draw.At(0).ToUnitDouble(), draw.At(1).ToUnitDouble());
            var longer = Math.Sqrt(1 + (2 * (stretch - 1) * draw.At(2).ToUnitDouble()));
            var turn = Math.PI * draw.At(3).ToUnitDouble();
            var stone = new Laid(x, y, 0.5 * width / longer, 0.5 * width * longer, DetMath.Cos(turn), DetMath.Sin(turn), Math.Sqrt(width / largest) * (1 - (lower * draw.At(4).ToUnitDouble())), 0, draw);
            var under = 0.0;
            if (IsTaken(stone, draw.At(NumberDraw - 1).At(1).ToUnitDouble() < leaning ? 0.68 : 0.95, ref under))
            {
                // Where no more of this width finds room, on to smaller ones.
                if (++missed % 60 == 0)
                {
                    if (width <= smallest && missed >= 12_000)
                    {
                        break;
                    }

                    counted += 0.02 * cover;
                }

                continue;
            }

            missed = 0;
            (byCell[CellOf(x, y)] ??= []).Add(laid.Count);
            laid.Add(stone with { Base = 0.35 * under });

            // Its sides cut off about a fifth of the oval it lies in, and some of it may lie on others.
            var area = (under > 0 ? 0.6 : 0.8) * Math.PI * stone.Across * stone.Along;
            (covered, counted) = (covered + area, counted + area);
        }

        return laid;

        int CellOf(double x, double y) => (Math.Min((int)(y * cells), cells - 1) * cells) + Math.Min((int)(x * cells), cells - 1);

        // under: how high the highest is that it leans on.
        bool IsTaken(in Laid stone, double room, ref double under)
        {
            var (column, row) = (Math.Min((int)(stone.X * cells), cells - 1), Math.Min((int)(stone.Y * cells), cells - 1));
            var span = Math.Min(1, (cells - 1) / 2);
            for (var j = -span; j <= span; j++)
            {
                for (var i = -span; i <= span; i++)
                {
                    if (byCell[((row + j + cells) % cells * cells) + ((column + i + cells) % cells)] is not { } others)
                    {
                        continue;
                    }

                    foreach (var at in others)
                    {
                        var other = laid[at];
                        var (dx, dy) = (Wrap(stone.X - other.X), Wrap(stone.Y - other.Y));
                        var apart = Math.Sqrt((dx * dx) + (dy * dy));
                        var both = apart < 1e-9 ? double.MaxValue : stone.Towards(dx / apart, dy / apart) + other.Towards(dx / apart, dy / apart);
                        if (apart < room * both)
                        {
                            return true;
                        }

                        under = apart < 0.9 * both ? Math.Max(under, other.Height) : under;
                    }
                }
            }

            return false;
        }
    }

    private void Gradient(in GraphNode node, Span<float> output)
    {
        var kind = (GradientKind)node.I0;
        for (var y = 0; y < _size; y++)
        {
            var dy = Wrap(V(y) - node.P1) / node.P3;
            for (var x = 0; x < _size; x++)
            {
                var dx = Wrap(U(x) - node.P0) / node.P2;
                var distance = kind switch
                {
                    GradientKind.Horizontal => Math.Abs(dx),
                    GradientKind.Vertical => Math.Abs(dy),
                    _ => Math.Sqrt((dx * dx) + (dy * dy)),
                };
                output[(y * _size) + x] = (float)Math.Max(0, 1 - distance);
            }
        }
    }

    // A map of a leaf atlas drawn at this run's size and Seed, once per species, read with the run's origin.
    private void Leaf(in GraphNode node, Span<float> output, in GenContext context)
    {
        var leaves = _leaves[node.I1] ??= new LeafGenerator().Generate(_graph.Leaves[node.I1] with { Seed = _seed, Size = _size }, context);
        var channels = node.Channels;
        for (var y = 0; y < _size; y++)
        {
            var row = WrapIndex(y + _originY) * _size;
            for (var x = 0; x < _size; x++)
            {
                var from = row + WrapIndex(x + _originX);
                var to = ((y * _size) + x) * channels;
                switch ((LeafChannel)node.I0)
                {
                    case LeafChannel.Albedo:
                        output[to] = leaves.Albedo[from * 4];
                        output[to + 1] = leaves.Albedo[(from * 4) + 1];
                        output[to + 2] = leaves.Albedo[(from * 4) + 2];
                        break;
                    case LeafChannel.Coverage:
                        output[to] = leaves.Albedo[(from * 4) + 3];
                        break;
                    case LeafChannel.Height:
                        output[to] = leaves.Height[from];
                        break;
                    case LeafChannel.Normal:
                        var nx = leaves.Normal[from * 2];
                        var ny = leaves.Normal[(from * 2) + 1];
                        output[to] = nx;
                        output[to + 1] = ny;
                        output[to + 2] = (float)Math.Sqrt(Math.Max(0, 1 - ((nx * nx) + (ny * ny))));
                        break;
                    default:
                        output[to] = leaves.Roughness[from * 2];
                        break;
                }
            }
        }
    }

    // A map of a flower head atlas drawn at this run's size and Seed, once per Recipe, read with the run's origin.
    private void FlowerHead(in GraphNode node, Span<float> output, in GenContext context)
    {
        var recipe = _graph.Flowers[node.I1];
        var side = FlowerHeadRecipe.SideFor(recipe.Heads.Length + (recipe.Litter.IsDefault ? 0 : recipe.Litter.Length));
        var atlas = _flowers[node.I1] ??= new FlowerHeadGenerator().Generate(recipe with { Seed = _seed, CellSize = Math.Max(32, _size / side) }, context);
        // An atlas wider than the map (its cells are at least 32 texels, so a coarse rung's are) is box-filtered down
        // by whole texels, so every rung holds the whole grid of cells.
        var width = atlas.Columns * atlas.CellSize;
        var scale = Math.Max(1, width / _size);
        var weight = 1f / (scale * scale);
        var channels = node.Channels;
        for (var y = 0; y < _size; y++)
        {
            var top = WrapIndex(y + _originY) * scale;
            for (var x = 0; x < _size; x++)
            {
                var left = WrapIndex(x + _originX) * scale;
                float r = 0, g = 0, b = 0, a = 0;
                for (var dy = 0; dy < scale; dy++)
                {
                    var row = Math.Min(top + dy, width - 1) * width;
                    for (var dx = 0; dx < scale; dx++)
                    {
                        var from = (row + Math.Min(left + dx, width - 1)) * 4;
                        r += atlas.Albedo[from];
                        g += atlas.Albedo[from + 1];
                        b += atlas.Albedo[from + 2];
                        a += atlas.Albedo[from + 3];
                    }
                }

                var to = ((y * _size) + x) * channels;
                if (channels == 3)
                {
                    output[to] = r * weight;
                    output[to + 1] = g * weight;
                    output[to + 2] = b * weight;
                }
                else
                {
                    output[to] = a * weight;
                }
            }
        }
    }

    // A map of a bark tile drawn at this run's size and Seed, once per Recipe, read with the run's origin.
    private void Bark(in GraphNode node, Span<float> output, in GenContext context)
    {
        if (_size < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(node), _size, "A material that draws bark needs a size of 16 or more, such as 1024 or 64.");
        }

        var bark = _barks[node.I1] ??= new BarkGenerator().Generate(_graph.Barks[node.I1] with { Seed = _seed, Size = _size }, context);
        var channels = node.Channels;
        var channel = (BarkChannel)node.I0;
        for (var y = 0; y < _size; y++)
        {
            var row = WrapIndex(y + _originY) * _size;
            for (var x = 0; x < _size; x++)
            {
                var from = row + WrapIndex(x + _originX);
                var to = ((y * _size) + x) * channels;
                switch (channel)
                {
                    case BarkChannel.Albedo:
                        output[to] = bark.Albedo[from * 3];
                        output[to + 1] = bark.Albedo[(from * 3) + 1];
                        output[to + 2] = bark.Albedo[(from * 3) + 2];
                        break;
                    case BarkChannel.Height:
                        output[to] = bark.Height[from];
                        break;
                    case BarkChannel.Moss:
                        output[to] = bark.Moss[from];
                        break;
                    case BarkChannel.Lichen:
                        output[to] = bark.Lichen[from];
                        break;
                    case BarkChannel.Normal:
                        var nx = bark.Normal[from * 2];
                        var ny = bark.Normal[(from * 2) + 1];
                        output[to] = nx;
                        output[to + 1] = ny;
                        output[to + 2] = (float)Math.Sqrt(Math.Max(0, 1 - ((nx * nx) + (ny * ny))));
                        break;
                    default:
                        output[to] = bark.Roughness[from];
                        break;
                }
            }
        }
    }

    // A map of a baked Leaf Cluster atlas at this run's size and Seed, once per Recipe, read with the run's origin.
    private void Twig(in GraphNode node, Span<float> output, in GenContext context)
    {
        if (_size is < 64 or > 2048)
        {
            throw new ArgumentOutOfRangeException(nameof(node), _size, "A material that bakes twigs needs a size from 64 to 2048, such as 1024.");
        }

        var twigs = _twigs[node.I1] ??= new TwigGenerator().Generate(_graph.Twigs[node.I1] with { Seed = _seed, Size = _size }, context);
        var channels = node.Channels;
        var channel = (TwigChannel)node.I0;
        for (var y = 0; y < _size; y++)
        {
            var row = WrapIndex(y + _originY) * _size;
            for (var x = 0; x < _size; x++)
            {
                var from = row + WrapIndex(x + _originX);
                var to = ((y * _size) + x) * channels;
                switch (channel)
                {
                    case TwigChannel.Albedo:
                        output[to] = twigs.Albedo[from * 4];
                        output[to + 1] = twigs.Albedo[(from * 4) + 1];
                        output[to + 2] = twigs.Albedo[(from * 4) + 2];
                        break;
                    case TwigChannel.Coverage:
                        output[to] = twigs.Albedo[(from * 4) + 3];
                        break;
                    case TwigChannel.Height:
                        output[to] = twigs.Height[from];
                        break;
                    case TwigChannel.Occlusion:
                        output[to] = twigs.Occlusion[from];
                        break;
                    case TwigChannel.Normal:
                        var nx = twigs.Normal[from * 2];
                        var ny = twigs.Normal[(from * 2) + 1];
                        output[to] = nx;
                        output[to + 1] = ny;
                        output[to + 2] = (float)Math.Sqrt(Math.Max(0, 1 - ((nx * nx) + (ny * ny))));
                        break;
                    default:
                        output[to] = twigs.Roughness[from];
                        break;
                }
            }
        }
    }

    private void Splat(in GraphNode node, Span<float> output)
    {
        output.Clear();
        var shape = (SplatShape)(node.I0 & 0xFF);
        var leafCluster = shape is SplatShape.Twig or SplatShape.Spray;
        var rounded = ((node.I0 >> 8) & 0xFF) / 255.0;
        var grid = node.I2;
        var count = grid > 0 ? grid * grid : node.I1;
        var seed = _seed.At((ulong)node.P0);
        Span<Part> parts = stackalloc Part[MaxParts];
        Span<double3> sides = stackalloc double3[StoneSides + 1];

        // Anything but heights needs the heights beside it, to know which stamp is on top.
        var gives = (SplatOutput)(node.I0 >> 24);
        var heights = gives != SplatOutput.Height ? ArrayPool<float>.Shared.Rent(output.Length) : null;
        var tops = heights is not null ? heights.AsSpan(0, output.Length) : output;
        tops.Clear();
        for (var i = 0; i < count; i++)
        {
            var stamp = seed.At((ulong)i);
            var used = leafCluster ? LeafCluster(shape, (node.I0 >> 8) & 0xFF, (node.I0 >> 16) & 0xFF, stamp, parts) : 0;
            double cx, cy;
            if (grid > 0)
            {
                cx = ((i % grid) + 0.5) / grid;
                cy = ((i / grid) + 0.5) / grid;
            }
            else
            {
                cx = stamp.At(0).ToUnitDouble();
                cy = stamp.At(1).ToUnitDouble();
            }

            var radius = node.P1 * (1 - (node.P2 * stamp.At(2).ToUnitDouble()));
            var length = radius * node.P3;
            var turn = 2 * Math.PI * node.P4 * stamp.At(3).ToUnitDouble();
            var height = 1 - (node.P5 * stamp.At(4).ToUnitDouble());
            var number = gives == SplatOutput.Number ? (float)stamp.At(NumberDraw).ToUnitDouble() : 0;
            if (shape == SplatShape.Stone)
            {
                height *= radius / node.P1;
                Break(stamp, sides);
            }
            else if (shape == SplatShape.Lobe)
            {
                height *= 0.55 + (0.45 * radius / node.P1);
            }

            var cos = DetMath.Cos(turn);
            var sin = DetMath.Sin(turn);
            var reach = Math.Max(radius, length);
            var x0 = (int)Math.Floor(((cx - reach) * _size) - 0.5);
            var x1 = (int)Math.Ceiling(((cx + reach) * _size) - 0.5);
            var y0 = (int)Math.Floor(((cy - reach) * _size) - 0.5);
            var y1 = (int)Math.Ceiling(((cy + reach) * _size) - 0.5);
            // x and y count texel positions from the tile's corner; the texel stored is the position less the origin.
            for (var y = y0; y <= y1; y++)
            {
                var dy = ((y + 0.5) / _size) - cy;
                var row = WrapIndex(y - _originY) * _size;
                for (var x = x0; x <= x1; x++)
                {
                    var dx = ((x + 0.5) / _size) - cx;
                    var across = ((dx * cos) + (dy * sin)) / radius;
                    var along = ((dy * cos) - (dx * sin)) / length;
                    var value = height * (leafCluster ? Evaluate(parts[..used], across, -along)
                        : shape == SplatShape.Stone ? Stone(sides, across, along, rounded)
                        : Stamp(shape, across, along));
                    var t = row + WrapIndex(x - _originX);
                    if (value > tops[t])
                    {
                        tops[t] = (float)value;
                        if (gives == SplatOutput.Number)
                        {
                            output[t] = number;
                        }
                        else if (gives == SplatOutput.Along)
                        {
                            output[t] = (float)(0.5 * length * (1 + along + (0.55 * across * across)));
                        }
                    }
                }
            }
        }

        if (heights is not null)
        {
            ArrayPool<float>.Shared.Return(heights);
        }
    }

    // A stamp's draws: 0 to 4 place it, these are its number, and from here on a stone's sides.
    private const ulong NumberDraw = 5;
    private const ulong StoneDraw = 6;
    private const int StoneSides = 6;

    // A stone's sides, evenly around it but for a jitter: each falls from height 1 along X, Y and is as high as Z in the middle. The last is its top.
    private static void Break(Seed stamp, Span<double3> sides)
    {
        for (var side = 0; side < StoneSides; side++)
        {
            var draw = StoneDraw + (3 * (ulong)side);
            var turn = 2 * Math.PI * (side + (0.8 * stamp.At(draw).ToUnitDouble())) / StoneSides;
            var away = 0.62 + (0.33 * stamp.At(draw + 1).ToUnitDouble());
            var steep = 1 / (0.45 + (0.5 * stamp.At(draw + 2).ToUnitDouble()));
            sides[side] = new double3(steep * DetMath.Cos(turn), steep * DetMath.Sin(turn), steep * away);
        }

        const ulong top = StoneDraw + (3 * StoneSides);
        sides[StoneSides] = new double3(0.3 * Signed(stamp.At(top)), 0.3 * Signed(stamp.At(top + 1)), 0.85);
    }

    private static double Stone(ReadOnlySpan<double3> sides, double across, double along, double rounded)
    {
        var inside = 1 - (across * across) - (along * along);
        if (inside <= 0)
        {
            return 0;
        }

        var lowest = 1.0;
        foreach (var side in sides)
        {
            lowest = Math.Min(lowest, side.Z - (side.X * across) - (side.Y * along));
        }

        return Clamp01(((1 - rounded) * lowest) + (rounded * Math.Sqrt(inside)));
    }

    // A Leaf Cluster's parts: at most 6 twigs of 3 stem pieces and 16 leaves, or 6 sprays of a stem and 16 shoots.
    private const int MaxParts = 6 * 19;

    // Lays out a twig or a spray in the stamp's frame: x across and y up, each ±1 at its edge, the base at the bottom
    // edge. A fan of several shares the base, spread out and shrunk to fit (docs/research/leaf-clusters.md).
    private static int LeafCluster(SplatShape shape, int leaves, int fan, Seed stamp, Span<Part> parts)
    {
        var used = 0;
        var scale = fan == 1 ? 1 : 1 / (1 + (0.05 * (fan - 1)));
        var spread = fan == 1 ? 0 : Math.Min(0.55, 1.4 / (fan - 1));
        for (var f = 0; f < fan; f++)
        {
            var twig = stamp.At((ulong)(16 + f));
            var angle = ((f - ((fan - 1) * 0.5)) * spread) + (0.12 * Signed(twig.At(0)));
            var (dx, dy) = (DetMath.Sin(angle), DetMath.Cos(angle));
            used = shape == SplatShape.Twig
                ? Twig(leaves, twig, 0, -0.96, dx, dy, scale, parts, used)
                : Spray(leaves, twig, 0, -0.96, dx, dy, scale, parts, used);
        }

        return used;
    }

    // A stem of three pieces, bending a little, with alternate leaves along it and one at its tip; from half the leaves
    // to all of them.
    private static int Twig(int leaves, Seed twig, double x, double y, double dx, double dy, double scale, Span<Part> parts, int used)
    {
        var count = leaves - (int)(twig.At(1).ToUnitDouble() * ((leaves / 2) + 1));
        var stem = 1.32 * scale;
        var bend = 0.15 * Signed(twig.At(2));
        var flip = twig.At(3).ToUnitDouble() < 0.5 ? 1 : -1;
        var length = scale;
        Span<double> px = stackalloc double[4];
        Span<double> py = stackalloc double[4];
        Span<double> ux = stackalloc double[3];
        Span<double> uy = stackalloc double[3];
        (px[0], py[0]) = (x, y);
        for (var k = 0; k < 3; k++)
        {
            var (c, s) = (DetMath.Cos(bend * k / 3), DetMath.Sin(bend * k / 3));
            (ux[k], uy[k]) = ((dx * c) - (dy * s), (dx * s) + (dy * c));
            (px[k + 1], py[k + 1]) = (px[k] + (ux[k] * stem / 3), py[k] + (uy[k] * stem / 3));
            parts[used++] = new Part(px[k], py[k], ux[k], uy[k], stem / 3, 0.022 * scale * (1 - (0.25 * k)), PartKind.Stem);
        }

        for (var i = 0; i < count - 1; i++)
        {
            var leaf = twig.At((ulong)(8 + i));
            var along = 0.03 + (0.9 * (i + 0.5) / (count - 1));
            var piece = Math.Min(2, (int)(along * 3));
            var t = (along * 3) - piece;
            var side = ((i & 1) == 0 ? 1 : -1) * flip;
            var turn = side * (1.1 + (0.2 * Signed(leaf.At(0))));
            var (c, s) = (DetMath.Cos(turn), DetMath.Sin(turn));
            var (lx, ly) = ((ux[piece] * c) - (uy[piece] * s), (ux[piece] * s) + (uy[piece] * c));
            var reach = length * (1 - (0.3 * along)) * (0.85 + (0.15 * leaf.At(1).ToUnitDouble()));
            var (bx, by) = (px[piece] + (ux[piece] * t * stem / 3), py[piece] + (uy[piece] * t * stem / 3));
            parts[used++] = new Part(bx, by, lx, ly, Fit(bx, by, lx, ly, reach), 0.34, PartKind.Leaf);
        }

        parts[used++] = new Part(px[3], py[3], ux[2], uy[2], Fit(px[3], py[3], ux[2], uy[2], 0.7 * length), 0.3, PartKind.Leaf);
        return used;
    }

    // A conifer shoot: a needled stem with side shoots set alternately along it, shorter towards its tip.
    private static int Spray(int shoots, Seed spray, double x, double y, double dx, double dy, double scale, Span<Part> parts, int used)
    {
        var stem = 1.86 * scale;
        var flip = spray.At(3).ToUnitDouble() < 0.5 ? 1 : -1;
        parts[used++] = new Part(x, y, dx, dy, Fit(x, y, dx, dy, stem), 0.26 * scale, PartKind.Shoot);
        for (var i = 0; i < shoots; i++)
        {
            var shoot = spray.At((ulong)(8 + i));
            var along = 0.06 + (0.8 * (i + 0.5) / shoots);
            var side = ((i & 1) == 0 ? 1 : -1) * flip;
            var turn = side * (0.95 + (0.2 * Signed(shoot.At(0))));
            var (c, s) = (DetMath.Cos(turn), DetMath.Sin(turn));
            var reach = scale * (1 - (0.55 * along)) * (0.85 + (0.15 * shoot.At(1).ToUnitDouble()));
            var (bx, by, sx, sy) = (x + (dx * along * stem), y + (dy * along * stem), (dx * c) - (dy * s), (dx * s) + (dy * c));
            parts[used++] = new Part(bx, by, sx, sy, Fit(bx, by, sx, sy, reach), 0.23 * scale, PartKind.Shoot);
        }

        return used;
    }

    // The highest part at a point: stems 0.12; a leaf from 0.25 at its edge to 1 on its midrib, on a stalk; a shoot's
    // needles from 0.25 at their tips to 1 at the shoot, angled forward, with gaps between them.
    private static double Evaluate(ReadOnlySpan<Part> parts, double x, double y)
    {
        var best = 0.0;
        foreach (ref readonly var part in parts)
        {
            var (rx, ry) = (x - part.X, y - part.Y);
            var t = (rx * part.Dx) + (ry * part.Dy);
            if (t < 0 || t > part.Length)
            {
                continue;
            }

            var a = Math.Abs((ry * part.Dx) - (rx * part.Dy));
            var u = t / part.Length;
            switch (part.Kind)
            {
                case PartKind.Stem:
                    best = a < part.Width ? Math.Max(best, 0.12) : best;
                    break;
                case PartKind.Leaf:
                    // A stalk for the first tenth, then a blade widest a third of the way along it.
                    if (u < 0.1)
                    {
                        best = a < 0.012 ? Math.Max(best, 0.12) : best;
                        break;
                    }

                    var w = (u - 0.1) / 0.9;
                    var half = 2.6 * part.Width * part.Length * Math.Sqrt(w) * (1 - w);
                    best = a < half ? Math.Max(best, 0.25 + (0.75 * (1 - (a / half)))) : best;
                    break;
                default:
                    best = a < 0.014 ? Math.Max(best, 0.12) : best;
                    var band = part.Width * (1 - (0.45 * u)) * Math.Min(1, (1 - u) * 8) * Math.Min(1, 0.3 + (u * 6));
                    if (a < band)
                    {
                        // Solid near the shoot, where needles overlap, with grooves between them; separate needle
                        // tips in the outer part.
                        var phase = (t - (0.8 * a)) / 0.034;
                        var needle = phase - Math.Floor(phase) < 0.6;
                        var value = 0.25 + (0.75 * (1 - (a / band)));
                        best = needle ? Math.Max(best, value) : a < 0.75 * band ? Math.Max(best, Math.Max(0.21, 0.7 * value)) : best;
                    }

                    break;
            }
        }

        return best;
    }

    private static double Signed(Seed seed) => (2 * seed.ToUnitDouble()) - 1;

    // A part's length cut short so its tip stays inside the stamp, not clipped by its edge.
    private static double Fit(double x, double y, double dx, double dy, double length)
    {
        const double edge = 0.97;
        var fit = length;
        fit = dx > 0 ? Math.Min(fit, (edge - x) / dx) : dx < 0 ? Math.Min(fit, (-edge - x) / dx) : fit;
        fit = dy > 0 ? Math.Min(fit, (edge - y) / dy) : dy < 0 ? Math.Min(fit, (-edge - y) / dy) : fit;
        return Math.Max(0, fit);
    }

    // A stamp's height at a point in its own frame: across and along its length, each ±1 at its edge.
    private static double Stamp(SplatShape shape, double across, double along)
    {
        switch (shape)
        {
            case SplatShape.Disc:
                var t = 1 - ((across * across) + (along * along));
                return t > 0 ? t * t * (3 - (2 * t)) : 0;
            case SplatShape.Leaf:
                // Widest a little below the middle, pointed at both ends.
                var half = 0.45 * (1 - (along * along)) * (1 - (0.3 * along));
                var a = Math.Abs(across);
                return along > -1 && along < 1 && a < half ? 1 - (a / half) : 0;
            case SplatShape.Lobe:
                // Half a dome from its far end, rising towards along = +1, where it ends as steeply as at its sides.
                var reach = (across * across) + (along * along);
                if (reach >= 1)
                {
                    return 0;
                }

                var rise = Math.Min(1, (along + 1) / 1.7);
                var inside = 1 - (reach * reach);
                return (0.12 + (0.88 * rise * rise * (3 - (2 * rise)))) * inside * (2 - inside);
            default:
                // From a 0.24 half-width base at along = −1 to a point at +1.
                var blade = 0.12 * (1 - along);
                var b = Math.Abs(across);
                return along > -1 && along < 1 && b < blade ? 1 - (b / blade) : 0;
        }
    }

    private void Blend(in GraphNode node, Span<float> output)
    {
        var a = Input(node.A);
        var b = Input(node.B);
        var mask = node.C >= 0 ? Input(node.C) : default;
        var mode = (BlendMode)node.I0;
        var channels = node.Channels;
        var ca = _graph.Nodes[node.A].Channels;
        var cb = _graph.Nodes[node.B].Channels;
        var opacity = node.P0;
        for (var t = 0; t < _size * _size; t++)
        {
            for (var c = 0; c < channels; c++)
            {
                double va = a[(t * ca) + (ca == 1 ? 0 : c)];
                double vb = b[(t * cb) + (cb == 1 ? 0 : c)];
                double result;
                if (mode == BlendMode.Lerp)
                {
                    result = va + (opacity * mask[t] * (vb - va));
                }
                else
                {
                    var combined = mode switch
                    {
                        BlendMode.Add => va + vb,
                        BlendMode.Subtract => va - vb,
                        BlendMode.Multiply => va * vb,
                        BlendMode.Min => Math.Min(va, vb),
                        _ => Math.Max(va, vb),
                    };
                    result = va + (opacity * (combined - va));
                }

                output[(t * channels) + c] = (float)result;
            }
        }
    }

    private void Warp(in GraphNode node, Span<float> output)
    {
        var input = Input(node.A);
        var by = Input(node.B);
        var channels = node.Channels;
        var push = node.P0 * 0.5 * _size * _size; // strength × slope per tile width, in texels
        for (var y = 0; y < _size; y++)
        {
            var up = WrapIndex(y - 1) * _size;
            var down = WrapIndex(y + 1) * _size;
            for (var x = 0; x < _size; x++)
            {
                var left = WrapIndex(x - 1);
                var right = WrapIndex(x + 1);
                var sx = x + (push * (by[(y * _size) + right] - by[(y * _size) + left]));
                var sy = y + (push * (by[down + x] - by[up + x]));
                var fx = Math.Floor(sx);
                var fy = Math.Floor(sy);
                var tx = sx - fx;
                var ty = sy - fy;
                var x0 = WrapIndex((int)fx);
                var x1 = WrapIndex((int)fx + 1);
                var r0 = WrapIndex((int)fy) * _size;
                var r1 = WrapIndex((int)fy + 1) * _size;
                for (var c = 0; c < channels; c++)
                {
                    double a = input[((r0 + x0) * channels) + c];
                    double b = input[((r0 + x1) * channels) + c];
                    double d = input[((r1 + x0) * channels) + c];
                    double e = input[((r1 + x1) * channels) + c];
                    var top = a + (tx * (b - a));
                    var bottom = d + (tx * (e - d));
                    output[((((y * _size) + x) * channels) + c)] = (float)(top + (ty * (bottom - top)));
                }
            }
        }
    }

    private void Blur(in GraphNode node, Span<float> output)
    {
        var input = Input(node.A);
        input.CopyTo(output);
        var radius = (int)Math.Round(node.P0 * _size);
        if (radius < 1)
        {
            return;
        }

        radius = Math.Min(radius, (_size - 1) / 2);
        if (radius < 1)
        {
            return;
        }

        var channels = node.Channels;
        var line = ArrayPool<double>.Shared.Rent(_size);
        try
        {
            for (var pass = 0; pass < 3; pass++)
            {
                for (var c = 0; c < channels; c++)
                {
                    // All rows, then all columns: one after the other in turn, a column would see some rows blurred and some not.
                    for (var i = 0; i < _size; i++)
                    {
                        BoxLine(output, (i * _size * channels) + c, channels, radius, line);
                    }

                    for (var i = 0; i < _size; i++)
                    {
                        BoxLine(output, (i * channels) + c, _size * channels, radius, line);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<double>.Shared.Return(line);
        }
    }

    // A wrapped box of 2r + 1 texels along one row or column, with a running sum in double.
    private void BoxLine(Span<float> texels, int start, int stride, int radius, double[] line)
    {
        for (var i = 0; i < _size; i++)
        {
            line[i] = texels[start + (i * stride)];
        }

        var sum = 0.0;
        for (var i = -radius; i <= radius; i++)
        {
            sum += line[WrapIndex(i)];
        }

        var scale = 1.0 / ((2 * radius) + 1);
        for (var i = 0; i < _size; i++)
        {
            texels[start + (i * stride)] = (float)(sum * scale);
            sum += line[WrapIndex(i + radius + 1)] - line[WrapIndex(i - radius)];
        }
    }

    private void Levels(in GraphNode node, Span<float> output)
    {
        var input = Input(node.A);
        var smooth = (LevelsCurve)node.I0 == LevelsCurve.Smooth;
        var width = node.P1 - node.P0;
        for (var i = 0; i < output.Length; i++)
        {
            double t = width > 0 ? Clamp01((input[i] - node.P0) / width) : input[i] >= node.P0 ? 1 : 0;
            if (smooth)
            {
                t = t * t * (3 - (2 * t));
            }

            output[i] = (float)(node.P2 + (t * (node.P3 - node.P2)));
        }
    }

    private void Map(in GraphNode node, Span<float> output)
    {
        var input = Input(node.A);
        var stops = _graph.Stops.Slice(node.I0, node.I1);
        for (var t = 0; t < _size * _size; t++)
        {
            double v = input[t];
            var hi = 0;
            while (hi < stops.Length && stops[hi].Position < v)
            {
                hi++;
            }

            ColourStop colour;
            if (hi == 0)
            {
                colour = stops[0];
            }
            else if (hi == stops.Length)
            {
                colour = stops[^1];
            }
            else
            {
                var a = stops[hi - 1];
                var b = stops[hi];
                var s = (v - a.Position) / (b.Position - a.Position);
                colour = new ColourStop(v, a.R + (s * (b.R - a.R)), a.G + (s * (b.G - a.G)), a.B + (s * (b.B - a.B)));
            }

            output[t * 3] = (float)colour.R;
            output[(t * 3) + 1] = (float)colour.G;
            output[(t * 3) + 2] = (float)colour.B;
        }
    }

    private void HeightToNormal(in GraphNode node, Span<float> output)
    {
        var h = Input(node.A);
        var scale = node.P0 * 0.5 * _size; // central difference → rise per tile width, times strength
        for (var y = 0; y < _size; y++)
        {
            var up = WrapIndex(y - 1) * _size;
            var down = WrapIndex(y + 1) * _size;
            for (var x = 0; x < _size; x++)
            {
                var row = y * _size;
                var sx = (h[row + WrapIndex(x + 1)] - h[row + WrapIndex(x - 1)]) * scale;
                var sy = (h[down + x] - h[up + x]) * scale; // rows run down, +Y points up
                var nx = -sx;
                var ny = sy;
                var length = Math.Sqrt((nx * nx) + (ny * ny) + 1);
                var o = (row + x) * 3;
                output[o] = (float)(nx / length);
                output[o + 1] = (float)(ny / length);
                output[o + 2] = (float)(1 / length);
            }
        }
    }

    private void Curvature(in GraphNode node, Span<float> output)
    {
        var h = Input(node.A);
        var scale = node.P0 * _size * _size;
        for (var y = 0; y < _size; y++)
        {
            var row = y * _size;
            var up = WrapIndex(y - 1) * _size;
            var down = WrapIndex(y + 1) * _size;
            for (var x = 0; x < _size; x++)
            {
                double centre = h[row + x];
                var laplacian = (double)h[row + WrapIndex(x - 1)] + h[row + WrapIndex(x + 1)] + h[up + x] + h[down + x] - (4 * centre);
                output[row + x] = (float)Clamp01(0.5 - (scale * laplacian));
            }
        }
    }

    private void HeightToAO(in GraphNode node, Span<float> output, in GenContext context)
    {
        var h = Input(node.A);
        var reach = Math.Max(1.0, node.P0 * _size);
        var strength = node.P1;
        Span<int> offsets = stackalloc int[AOSteps];
        for (var s = 0; s < AOSteps; s++)
        {
            offsets[s] = Math.Max(1, (int)Math.Round(reach * (s + 1) / AOSteps));
        }

        ReadOnlySpan<int> dx = [1, 1, 0, -1, -1, -1, 0, 1];
        ReadOnlySpan<int> dy = [0, 1, 1, 1, 0, -1, -1, -1];
        var diagonal = Math.Sqrt(2);
        for (var y = 0; y < _size; y++)
        {
            context.PausePoint();
            for (var x = 0; x < _size; x++)
            {
                double centre = h[(y * _size) + x];
                var occlusion = 0.0;
                for (var d = 0; d < AODirections; d++)
                {
                    var step = (dx[d] != 0 && dy[d] != 0 ? diagonal : 1) / _size; // tile widths per offset
                    var steepest = 0.0;
                    for (var s = 0; s < AOSteps; s++)
                    {
                        var o = offsets[s];
                        double sample = h[(WrapIndex(y + (dy[d] * o)) * _size) + WrapIndex(x + (dx[d] * o))];
                        var slope = (sample - centre) * strength / (o * step);
                        steepest = Math.Max(steepest, slope);
                    }

                    occlusion += steepest / Math.Sqrt(1 + (steepest * steepest)); // sine of the horizon's elevation
                }

                output[(y * _size) + x] = (float)(1 - (occlusion / AODirections));
            }
        }
    }

    private enum PartKind : byte
    {
        Stem,
        Leaf,
        Shoot,
    }

    // A piece of a Leaf Cluster from (X, Y) along the unit (Dx, Dy): a stem's half width, a leaf's widest half width over
    // its length, or a shoot's needle reach.
    private readonly record struct Part(double X, double Y, double Dx, double Dy, double Length, double Width, PartKind Kind);
}
