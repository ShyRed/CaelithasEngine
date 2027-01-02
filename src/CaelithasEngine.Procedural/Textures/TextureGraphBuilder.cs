using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>Adds the ops of a <see cref="TextureGraph"/> one by one, then builds it. Sizes and radii are in tile widths.</summary>
/// <remarks>
/// Each method returns the new node, which later ops take as input. Grey ops make 1-channel tiles; <see cref="Map"/>
/// and <see cref="HeightToNormal"/> make 3. Ops that act per texel (<see cref="Blend"/>, <see cref="Warp"/>,
/// <see cref="Blur"/>, <see cref="Levels"/>) accept either. Arguments are checked here, so a built graph always runs.
/// </remarks>
public sealed class TextureGraphBuilder
{
    private readonly List<GraphNode> _nodes = [];
    private readonly List<ColourStop> _stops = [];
    private readonly List<LeafRecipe> _leaves = [];
    private readonly List<FlowerHeadRecipe> _flowers = [];
    private readonly List<BarkRecipe> _barks = [];
    private readonly List<TwigRecipe> _twigs = [];

    /// <summary>The same value everywhere.</summary>
    public TextureNode Constant(double value) => Add(new GraphNode(TextureOp.Constant, 1, -1, -1, -1, 0, 0, 0, Finite(value, nameof(value)), 0, 0, 0, 0, 0));

    /// <summary>Periodic fractal gradient noise, about 0 to 1.</summary>
    /// <param name="kind">fBm or ridged.</param>
    /// <param name="cells">Lattice cells across the tile in the first octave, 1 to 4096; each octave doubles them.</param>
    /// <param name="octaves">Octaves, 1 to 12.</param>
    /// <param name="seed">Which child of the Recipe's Seed picks the noise.</param>
    /// <param name="cellsDown">Cells down the tile in the first octave, 1 to 4096, for noise stretched along one axis
    /// (bark's fibres); 0 for as many as across.</param>
    public TextureNode Noise(NoiseKind kind, int cells, int octaves = 1, uint seed = 0, int cellsDown = 0)
    {
        CheckCells(cells);
        if (cellsDown != 0)
        {
            CheckCells(cellsDown);
        }

        if (octaves is < 1 or > 12 || ((long)Math.Max(cells, cellsDown) << (octaves - 1)) > (1L << 20))
        {
            throw new ArgumentOutOfRangeException(nameof(octaves), octaves, "Octaves is from 1 to 12, and the finest octave has at most 2^20 cells across.");
        }

        return Add(new GraphNode(TextureOp.Noise, 1, -1, -1, -1, (int)kind, cells, octaves, seed, cellsDown == 0 ? cells : cellsDown, 0, 0, 0, 0));
    }

    /// <summary>Periodic Worley (cellular) noise: a distance in lattice cells, 0 to about 1.5.</summary>
    /// <param name="kind">F1, F2, F2 − F1 or the way to the nearest edge.</param>
    /// <param name="cells">Lattice cells across the tile, 1 to 4096.</param>
    /// <param name="seed">Which child of the Recipe's Seed places the feature points.</param>
    public TextureNode Worley(WorleyKind kind, int cells, uint seed = 0)
    {
        CheckCells(cells);
        return Add(new GraphNode(TextureOp.Worley, 1, -1, -1, -1, (int)kind, cells, 0, seed, 0, 0, 0, 0, 0));
    }

    /// <summary>Stripes, a sine from 0 to 1: straight ones, bent by a grey tile, or along its level lines like the rings of a log.</summary>
    /// <remarks>With <paramref name="across"/> and <paramref name="down"/> 0 only the tile's level lines are left.</remarks>
    /// <param name="by">What bends them, or null for straight ones.</param>
    /// <param name="count">How many stripes a rise of <paramref name="by"/> by 1 moves them on.</param>
    /// <param name="across">Whole stripes across the tile, −4096 to 4096.</param>
    /// <param name="down">Whole stripes down the tile, −4096 to 4096.</param>
    /// <example>
    /// <code>
    /// // Wind ripples in sand, 24 to a tile, that wander and fork a little.
    /// var ripples = graph.Waves(graph.Noise(NoiseKind.Fbm, cells: 3, octaves: 4), count: 9, down: 24);
    /// </code>
    /// </example>
    public TextureNode Waves(TextureNode? by, double count = 0, int across = 0, int down = 0)
    {
        if (by is { } input)
        {
            Grey(input, nameof(by));
        }

        if (across is < -4096 or > 4096 || down is < -4096 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(across), (across, down), "Across and down are whole numbers of stripes from -4096 to 4096, so the tile repeats.");
        }

        return Add(new GraphNode(TextureOp.Waves, 1, by?.Index ?? -1, -1, -1, across, down, 0, Finite(count, nameof(count)), 0, 0, 0, 0, 0));
    }

    /// <summary>Ripples as wind lays them in sand: stripes across the tile that run on for a long way, wander, and fork or end one at a time, 0 to 1.</summary>
    /// <remarks>They are a narrow band of waves of nearly one length, all as high as each other, and level where two of them part. <see cref="Waves"/> gives stripes that
    /// never end.</remarks>
    /// <param name="by">What bends them, or null: a rise by 1 moves them on by one stripe, down the tile.</param>
    /// <param name="down">Stripes down the tile, 2 to 1024.</param>
    /// <param name="spread">How far their widths and directions differ, from 0 to 0.3: 0.03 forks about every tenth stripe within some twenty stripes' length.</param>
    /// <param name="lean">How much shorter and steeper the side is that faces up the tile, from 0, alike, to 1.</param>
    /// <param name="seed">Which child of the Recipe's Seed picks the waves.</param>
    /// <example>
    /// <code>
    /// var bend = graph.Blend(BlendMode.Multiply, graph.Noise(NoiseKind.Fbm, cells: 2, octaves: 3), graph.Constant(4));
    /// var ripples = graph.Ripples(bend, down: 40, lean: 0.8);
    /// </code>
    /// </example>
    public TextureNode Ripples(TextureNode? by, int down, double spread = 0.03, double lean = 0, uint seed = 0)
    {
        if (by is { } input)
        {
            Grey(input, nameof(by));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(down, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(down, 1024);
        Within(spread, 0, 0.3, nameof(spread));
        Within(lean, 0, 1, nameof(lean));
        return Add(new GraphNode(TextureOp.Ripples, 1, by?.Index ?? -1, -1, -1, down, 0, 0, seed, spread, lean, 0, 0, 0));
    }

    /// <summary>Stones laid one by one, the largest first, each where there is room, some leaning on others: a pavement, scattered pebbles, scales. 0 to 1, and 0 between them.</summary>
    /// <remarks><see cref="Splat"/> lets stamps lie over one another, for heaps and gravel on gravel.</remarks>
    public TextureNode Pack(PackOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Within(options.Largest, 0.002, 0.25, "Largest");
        Within(options.Smallest, 0.002, options.Largest, "Smallest");
        Within(options.Cover, 0, 0.75, "Cover");
        Within(options.Falloff, 0.2, 5, "Falloff");
        Within(options.Stretch, 1, 3, "Stretch");
        Within(options.Rounded, 0, 1, "Rounded");
        Within(options.Leaning, 0, 1, "Leaning");
        Within(options.HeightJitter, 0, 1, "HeightJitter");
        return Add(new GraphNode(
            TextureOp.Pack, 1, -1, -1, -1, ((int)Math.Round(options.Rounded * 255) << 8) | ((int)options.Output << 24), (int)Math.Round(options.Leaning * 255), (int)Math.Round(options.HeightJitter * 255),
            options.Seed, options.Largest, options.Smallest, options.Cover, options.Falloff, options.Stretch));
    }

    /// <summary>Cracks laid one by one as lines: an uneven net where they are short, wander and end at each other, long ones across everything where they don't. 1 in the middle of the
    /// strongest, falling to 0 at its sides.</summary>
    /// <remarks>The borders of <see cref="Worley"/>'s cells make a net of closed plates, in which no crack runs on.</remarks>
    public TextureNode Fractures(FractureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Within(options.Spacing, 0.01, 4, "Spacing");
        Within(options.Length, 0.02, 4, "Length");
        Within(options.Width, 0.0005, 0.05, "Width");
        Within(options.Wander, 0, 1, "Wander");
        Within(options.Branches, 0, 6, "Branches");
        Within(options.Crossing, 0, 1, "Crossing");
        Within(options.Faint, 0, 1, "Faint");
        return Add(new GraphNode(
            TextureOp.Fractures, 1, -1, -1, -1, (int)Math.Round(options.Crossing * 255), (int)Math.Round(options.Faint * 255), 0, options.Seed, options.Spacing, options.Length, options.Width, options.Wander, options.Branches));
    }

    private static void Within(double value, double least, double most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} is from {least} to {most}.");
        }
    }

    /// <summary>A ramp from 1 at a centre to 0 at a distance, wrapped across the tile's edges.</summary>
    /// <param name="kind">Across, down or around the centre.</param>
    /// <param name="centreX">The centre across, 0 to 1.</param>
    /// <param name="centreY">The centre down, 0 to 1.</param>
    /// <param name="scaleX">The reach across, above 0.</param>
    /// <param name="scaleY">The reach down, above 0.</param>
    public TextureNode Gradient(GradientKind kind, double centreX = 0.5, double centreY = 0.5, double scaleX = 0.5, double scaleY = 0.5)
    {
        Positive(scaleX, nameof(scaleX));
        Positive(scaleY, nameof(scaleY));
        return Add(new GraphNode(
            TextureOp.Gradient, 1, -1, -1, -1, (int)kind, 0, 0, Finite(centreX, nameof(centreX)), Finite(centreY, nameof(centreY)), scaleX, scaleY, 0, 0));
    }

    /// <summary>Stamps scattered by hash or laid on a grid, the higher stamp winning where they overlap, 0 to 1.</summary>
    public TextureNode Splat(SplatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count is < 0 or > 65_536 || options.Grid is < 0 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Count is from 0 to 65,536 and Grid from 0 to 64.");
        }

        Positive(options.Size, "Size");
        Positive(options.Stretch, "Stretch");
        Share(options.SizeJitter, "SizeJitter");
        Share(options.RotationJitter, "RotationJitter");
        Share(options.HeightJitter, "HeightJitter");
        Share(options.Rounded, "Rounded");
        var leafCluster = options.Shape is SplatShape.Twig or SplatShape.Spray;
        if (leafCluster && (options.Leaves is < 2 or > 16 || options.Fan is < 1 or > 6))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "A twig or spray has 2 to 16 Leaves and a Fan of 1 to 6.");
        }

        // A Leaf Cluster's leaves and fan ride in the shape's upper bytes, so other shapes write the bytes they always did.
        // So do a stone's roundness, in 255ths, and what the op gives.
        var shape = leafCluster ? (int)options.Shape | (options.Leaves << 8) | (options.Fan << 16)
            : options.Shape == SplatShape.Stone ? (int)options.Shape | ((int)Math.Round(options.Rounded * 255) << 8)
            : (int)options.Shape;
        shape |= (int)options.Output << 24;
        return Add(new GraphNode(
            TextureOp.Splat, 1, -1, -1, -1, shape, options.Count, options.Grid,
            options.Seed, options.Size, options.SizeJitter, options.Stretch, options.RotationJitter, options.HeightJitter));
    }

    /// <summary>Combines two tiles, at an opacity, and for <see cref="BlendMode.Lerp"/> by a grey mask.</summary>
    /// <param name="mode">How.</param>
    /// <param name="a">The base; a grey input against a colour one is used in each channel.</param>
    /// <param name="b">The other.</param>
    /// <param name="mask">For <see cref="BlendMode.Lerp"/>: how far towards <paramref name="b"/>, grey.</param>
    /// <param name="opacity">How much of the result replaces <paramref name="a"/>, 0 to 1.</param>
    public TextureNode Blend(BlendMode mode, TextureNode a, TextureNode b, TextureNode? mask = null, double opacity = 1)
    {
        Check(a, nameof(a));
        Check(b, nameof(b));
        if (mode == BlendMode.Lerp && mask is null)
        {
            throw new ArgumentException("A Lerp blend needs a mask: pass a grey node as mask.", nameof(mask));
        }

        if (mask is { } m)
        {
            Grey(m, nameof(mask));
        }

        Share(opacity, nameof(opacity));
        return Add(new GraphNode(TextureOp.Blend, Math.Max(a.Channels, b.Channels), a.Index, b.Index, mask?.Index ?? -1, (int)mode, 0, 0, opacity, 0, 0, 0, 0, 0));
    }

    /// <summary>Pushes a tile along the slope of a grey one: each texel reads from <c>strength</c> times the slope away.</summary>
    /// <param name="input">What moves.</param>
    /// <param name="by">The grey field whose slope (change per tile width) pushes it.</param>
    /// <param name="strength">Tile widths moved per unit of slope; negative pushes downhill.</param>
    public TextureNode Warp(TextureNode input, TextureNode by, double strength)
    {
        Check(input, nameof(input));
        Grey(by, nameof(by));
        return Add(new GraphNode(TextureOp.Warp, input.Channels, input.Index, by.Index, -1, 0, 0, 0, Finite(strength, nameof(strength)), 0, 0, 0, 0, 0));
    }

    /// <summary>Three box passes each way, close to a Gaussian of about the radius.</summary>
    /// <param name="input">What blurs.</param>
    /// <param name="radius">Each box's half-width in tile widths, 0 to 0.25; rounded to whole texels.</param>
    public TextureNode Blur(TextureNode input, double radius)
    {
        Check(input, nameof(input));
        if (!(radius >= 0 && radius <= 0.25))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "A blur radius is from 0 to 0.25 tile widths, such as 0.01.");
        }

        return Add(new GraphNode(TextureOp.Blur, input.Channels, input.Index, -1, -1, 0, 0, 0, radius, 0, 0, 0, 0, 0));
    }

    /// <summary>Maps <c>[low, high]</c> to <c>[outLow, outHigh]</c> through a curve, clamping outside it.</summary>
    /// <param name="input">What changes.</param>
    /// <param name="low">The input that becomes <paramref name="outLow"/>.</param>
    /// <param name="high">The input that becomes <paramref name="outHigh"/>; equal to <paramref name="low"/> makes a step.</param>
    /// <param name="outLow">The output at and below <paramref name="low"/>.</param>
    /// <param name="outHigh">The output at and above <paramref name="high"/>; below <paramref name="outLow"/> inverts.</param>
    /// <param name="curve">Straight or smooth in between.</param>
    public TextureNode Levels(TextureNode input, double low, double high, double outLow = 0, double outHigh = 1, LevelsCurve curve = LevelsCurve.Linear)
    {
        Check(input, nameof(input));
        if (!(Finite(high, nameof(high)) >= Finite(low, nameof(low))))
        {
            throw new ArgumentOutOfRangeException(nameof(high), high, $"Levels needs high ({high}) at or above low ({low}); swap outLow and outHigh to invert.");
        }

        return Add(new GraphNode(
            TextureOp.Levels, input.Channels, input.Index, -1, -1, (int)curve, 0, 0, low, high, Finite(outLow, nameof(outLow)), Finite(outHigh, nameof(outHigh)), 0, 0));
    }

    /// <summary>Colours a grey tile through a ramp of stops, linear between them and flat past the ends.</summary>
    /// <param name="input">Where on the ramp.</param>
    /// <param name="ramp">Two to 64 stops in increasing position.</param>
    public TextureNode Map(TextureNode input, ReadOnlySpan<ColourStop> ramp)
    {
        Grey(input, nameof(input));
        if (ramp.Length is < 2 or > 64)
        {
            throw new ArgumentException($"A ramp has 2 to 64 stops, not {ramp.Length}.", nameof(ramp));
        }

        for (var i = 0; i < ramp.Length; i++)
        {
            var stop = ramp[i];
            Finite(stop.Position, nameof(ramp));
            Finite(stop.R, nameof(ramp));
            Finite(stop.G, nameof(ramp));
            Finite(stop.B, nameof(ramp));
            if (i > 0 && !(stop.Position > ramp[i - 1].Position))
            {
                throw new ArgumentException($"Ramp stop {i} at {stop.Position} must lie after stop {i - 1} at {ramp[i - 1].Position}.", nameof(ramp));
            }
        }

        var first = _stops.Count;
        foreach (var stop in ramp)
        {
            _stops.Add(stop);
        }

        return Add(new GraphNode(TextureOp.Map, 3, input.Index, -1, -1, first, ramp.Length, 0, 0, 0, 0, 0, 0, 0));
    }

    /// <summary>A tangent-space normal (OpenGL style) from a grey height's slope.</summary>
    /// <param name="height">The height, usually 0 to 1.</param>
    /// <param name="strength">How many tile widths a height of 1 rises, such as 0.02.</param>
    public TextureNode HeightToNormal(TextureNode height, double strength)
    {
        Grey(height, nameof(height));
        return Add(new GraphNode(TextureOp.HeightToNormal, 3, height.Index, -1, -1, 0, 0, 0, Finite(strength, nameof(strength)), 0, 0, 0, 0, 0));
    }

    /// <summary>Curvature of a grey height, 0 to 1 around 0.5: above on ridges and edges, below in hollows.</summary>
    /// <param name="height">The height.</param>
    /// <param name="strength">Output per unit of the height's Laplacian per tile width squared, such as 1e-4.</param>
    public TextureNode Curvature(TextureNode height, double strength)
    {
        Grey(height, nameof(height));
        return Add(new GraphNode(TextureOp.Curvature, 1, height.Index, -1, -1, 0, 0, 0, Finite(strength, nameof(strength)), 0, 0, 0, 0, 0));
    }

    /// <summary>Ambient occlusion of a grey height from its horizons in 8 directions, 1 open, 0 hidden.</summary>
    /// <param name="height">The height.</param>
    /// <param name="radius">How far each direction looks, in tile widths, above 0 and at most 0.25.</param>
    /// <param name="strength">How many tile widths a height of 1 rises, as for <see cref="HeightToNormal"/>.</param>
    public TextureNode HeightToAO(TextureNode height, double radius, double strength)
    {
        Grey(height, nameof(height));
        if (!(radius > 0 && radius <= 0.25))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "An occlusion radius is above 0 and at most 0.25 tile widths, such as 0.03.");
        }

        return Add(new GraphNode(TextureOp.HeightToAO, 1, height.Index, -1, -1, 0, 0, 0, radius, Finite(strength, nameof(strength)), 0, 0, 0, 0));
    }

    /// <summary>
    /// A <see cref="FlowerHeadGenerator"/> atlas's albedo (3 channels) or coverage (1), drawn at the run's size and Seed.
    /// </summary>
    /// <param name="heads">The heads and fallen leaves; its Seed and cell size are the run's.</param>
    /// <param name="channel"><see cref="LeafChannel.Albedo"/> or <see cref="LeafChannel.Coverage"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is neither.</exception>
    public TextureNode FlowerHeads(in FlowerHeadRecipe heads, LeafChannel channel)
    {
        if (channel is not (LeafChannel.Albedo or LeafChannel.Coverage))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "A flower head atlas has an Albedo and a Coverage channel.");
        }

        var shape = heads with { Seed = default, CellSize = 128 };
        var index = _flowers.IndexOf(shape);
        if (index < 0)
        {
            index = _flowers.Count;
            _flowers.Add(shape);
        }

        return Add(new GraphNode(TextureOp.FlowerHead, channel == LeafChannel.Albedo ? 3 : 1, -1, -1, -1, (int)channel, index, 0, 0, 0, 0, 0, 0, 0));
    }

    /// <summary>
    /// One map of a <see cref="LeafGenerator"/> atlas of <paramref name="leaves"/>, drawn at the graph's size with its
    /// Seed: the same atlas the generator makes for that Recipe at that size and Seed. Every Leaf op of one species and
    /// cell count reads one atlas, drawn once per run.
    /// </summary>
    /// <param name="leaves">The species and cell count; its Seed, size and targets are ignored.</param>
    /// <param name="channel">Which map.</param>
    /// <exception cref="ArgumentOutOfRangeException">The leaves' Recipe is out of range; the graph's size must also give
    /// each cell 16 texels or more.</exception>
    public TextureNode Leaves(in LeafRecipe leaves, LeafChannel channel)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Pick a LeafChannel: Albedo, Coverage, Height, Normal or Roughness.");
        }

        var shape = leaves with { Seed = default, Size = 16 * leaves.Cells, Targets = default };
        LeafGenerator.Check(shape);
        var index = _leaves.IndexOf(shape);
        if (index < 0)
        {
            index = _leaves.Count;
            _leaves.Add(shape);
        }

        var channels = channel is LeafChannel.Albedo or LeafChannel.Normal ? 3 : 1;
        return Add(new GraphNode(TextureOp.Leaf, channels, -1, -1, -1, (int)channel, index, 0, 0, 0, 0, 0, 0, 0));
    }

    /// <summary>
    /// One map of a <see cref="BarkGenerator"/> tile of <paramref name="bark"/>, drawn at the graph's size with its Seed:
    /// the same tile the generator makes for that Recipe at that size and Seed. Every Bark op of one Recipe reads one
    /// tile, drawn once per run.
    /// </summary>
    /// <param name="bark">The species and age; its Seed, size and targets are ignored.</param>
    /// <param name="channel">Which map.</param>
    /// <exception cref="ArgumentOutOfRangeException">The bark's Recipe is out of range, or the channel is not a
    /// <see cref="BarkChannel"/>. Running the graph at a size under 16 throws too.</exception>
    public TextureNode Bark(in BarkRecipe bark, BarkChannel channel)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Pick a BarkChannel: Albedo, Height, Normal, Roughness, Moss or Lichen.");
        }

        var shape = bark with { Seed = default, Size = 16, Targets = default };
        BarkGenerator.Check(shape);
        var index = _barks.IndexOf(shape);
        if (index < 0)
        {
            index = _barks.Count;
            _barks.Add(shape);
        }

        var channels = channel is BarkChannel.Albedo or BarkChannel.Normal ? 3 : 1;
        return Add(new GraphNode(TextureOp.Bark, channels, -1, -1, -1, (int)channel, index, 0, 0, 0, 0, 0, 0, 0));
    }

    /// <summary>
    /// One map of a <see cref="TwigGenerator"/> Leaf Cluster atlas of <paramref name="twigs"/>, baked at the graph's size
    /// with its Seed, once per Recipe and run. A graph with one is a leaf-cluster atlas, which a tree's cards take.
    /// </summary>
    /// <param name="twigs">The species; its Seed, size and targets are ignored.</param>
    /// <param name="channel">Which map.</param>
    /// <exception cref="ArgumentOutOfRangeException">The twigs' Recipe is out of range, or the channel is not a
    /// <see cref="TwigChannel"/>. Running the graph at a size that is not a power of two from 64 to 2048 throws too.</exception>
    public TextureNode Twigs(in TwigRecipe twigs, TwigChannel channel)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Pick a TwigChannel: Albedo, Coverage, Height, Normal, Roughness or Occlusion.");
        }

        var shape = twigs with { Seed = default, Size = 64, Targets = default, Leaves = twigs.Leaves with { Seed = default, Size = 64, Cells = 4, Targets = default } };
        TwigGenerator.Check(shape);
        var index = _twigs.IndexOf(shape);
        if (index < 0)
        {
            index = _twigs.Count;
            _twigs.Add(shape);
        }

        var channels = channel is TwigChannel.Albedo or TwigChannel.Normal ? 3 : 1;
        return Add(new GraphNode(TextureOp.Twig, channels, -1, -1, -1, (int)channel, index, 0, 0, 0, 0, 0, 0, 0));
    }

    /// <summary>The graph, with the nodes that become the material's maps.</summary>
    /// <exception cref="ArgumentException">An output is not a node of this builder or has the wrong channel count.</exception>
    public TextureGraph Build(MaterialChannels outputs)
    {
        Colour(outputs.Albedo, "Albedo");
        Colour(outputs.Normal, "Normal");
        Grey(outputs.Height, "Height");
        Grey(outputs.Roughness, "Roughness");
        Grey(outputs.Occlusion, "Occlusion");
        Grey(outputs.Metallic, "Metallic");
        if (outputs.Alpha is { } alpha)
        {
            Grey(alpha, "Alpha");
        }

        return new TextureGraph([.. _nodes], [.. _stops], [.. _leaves], [.. _barks], [.. _twigs], [.. _flowers], outputs);
    }

    private static void CheckCells(int cells)
    {
        if (cells is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(cells), cells, "Cells is the whole number of lattice cells across the tile, from 1 to 4096, so the tile repeats.");
        }
    }

    private static double Finite(double value, string name) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(name, value, "Expected a finite number.");

    private static void Positive(double value, string name)
    {
        if (!(double.IsFinite(value) && value > 0))
        {
            throw new ArgumentOutOfRangeException(name, value, "Expected a positive finite number.");
        }
    }

    private static void Share(double value, string name)
    {
        if (!(value >= 0 && value <= 1))
        {
            throw new ArgumentOutOfRangeException(name, value, "Expected a share from 0 to 1.");
        }
    }

    private TextureNode Add(GraphNode node)
    {
        _nodes.Add(node);
        return new TextureNode(_nodes.Count - 1, node.Channels);
    }

    private void Check(TextureNode node, string name)
    {
        if ((uint)node.Index >= (uint)_nodes.Count || _nodes[node.Index].Channels != node.Channels)
        {
            throw new ArgumentException($"Node {node.Index} is not a node of this builder: pass a node one of its methods returned.", name);
        }
    }

    private void Grey(TextureNode node, string name)
    {
        Check(node, name);
        if (node.Channels != 1)
        {
            throw new ArgumentException($"{name} needs a grey (1-channel) node, but node {node.Index} has {node.Channels} channels.", name);
        }
    }

    private void Colour(TextureNode node, string name)
    {
        Check(node, name);
        if (node.Channels != 3)
        {
            throw new ArgumentException($"{name} needs a 3-channel node (from Map or HeightToNormal), but node {node.Index} has {node.Channels}.", name);
        }
    }
}
