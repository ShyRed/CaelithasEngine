using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>A node of a <see cref="TextureGraph"/>: an op's output tile, one channel or three (RGB, or a normal).</summary>
/// <param name="Index">Its place in the graph; inputs always come before the nodes that read them.</param>
/// <param name="Channels">1 for a grey tile, 3 for colour or a normal.</param>
public readonly record struct TextureNode(int Index, int Channels);

/// <summary>Which fractal sum a Noise op takes of periodic gradient noise.</summary>
public enum NoiseKind
{
    /// <summary>fBm, mapped to about [0, 1] around 0.5.</summary>
    Fbm,

    /// <summary>Ridged fBm: creases along the noise's zeros, about [0, 1].</summary>
    Ridged,
}

/// <summary>Which distance a Worley op returns, in lattice cells.</summary>
public enum WorleyKind
{
    /// <summary>To the nearest feature point: cells with dark centres.</summary>
    F1,

    /// <summary>To the second nearest.</summary>
    F2,

    /// <summary>F2 − F1: zero along the cell edges, for cracks and veins.</summary>
    Edge,

    /// <summary>How far the nearest edge is: for lines of one width. <see cref="Edge"/> widens where two feature points lie close together. Its cells aren't those
    /// of the other kinds.</summary>
    Border,
}

/// <summary>The shape of a Gradient op, wrapped so it tiles.</summary>
public enum GradientKind
{
    /// <summary>1 at the centre's column, falling to 0 at its scale's distance across.</summary>
    Horizontal,

    /// <summary>1 at the centre's row, falling to 0 at its scale's distance down.</summary>
    Vertical,

    /// <summary>1 at the centre, falling to 0 at an ellipse of its scale's radii.</summary>
    Radial,
}

/// <summary>The stamp a Splat op scatters.</summary>
public enum SplatShape
{
    /// <summary>A smooth dome, for pebbles and lumps.</summary>
    Disc,

    /// <summary>A pointed leaf along its length, 1 on the midrib falling to 0 at the edge and 0 outside it.</summary>
    Leaf,

    /// <summary>A grass blade tapering to its tip, 1 along its middle.</summary>
    Blade,

    /// <summary>
    /// A twig: a stem from the stamp's bottom edge with leaves set alternately along it and one at its tip, for a leaf
    /// leaf-cluster card. Leaves run from 0.25 at their edge to 1 on the midrib; the stem and leaf stalks are 0.12.
    /// </summary>
    Twig,

    /// <summary>
    /// A conifer spray: a stem from the stamp's bottom edge with side shoots, every shoot set with needles on both
    /// sides. Needles run from 0.25 at their tips to 1 at the shoot; the stems are 0.12.
    /// </summary>
    Spray,

    /// <summary>
    /// A broken stone: a flat, tilted top cut off by six sides, each at its own angle and distance (<see cref="SplatOptions.Rounded"/> wears them
    /// down). A smaller one is lower as well, so gravel lies on gravel.
    /// </summary>
    Stone,

    /// <summary>
    /// A lobe of something that crept and set, such as lava, mud or snow: it rises from its far end to a round, steep front, so that one lies over
    /// the next and its edge runs out behind. A smaller one is lower as well.
    /// </summary>
    Lobe,
}

/// <summary>What a Splat op writes where a stamp is the highest.</summary>
public enum SplatOutput
{
    /// <summary>Its height there.</summary>
    Height,

    /// <summary>A number from 0 to 1 of the stamp's own, the same all over it: a shade or a kind for each stone. 0 where none lies.</summary>
    Number,

    /// <summary>
    /// How far along the stamp, from its far end, in tile widths, bowed as the front of a <see cref="SplatShape.Lobe"/> is: with
    /// <see cref="TextureGraphBuilder.Waves"/> folds or growth rings of one width on stamps of any size. 0 where none lies.
    /// </summary>
    Along,
}

/// <summary>What a Pack op lays: stones of many sizes, one beside the other. Lengths are in tile widths.</summary>
/// <example>
/// <code>
/// // A pavement of flat stones, a tenth of the tile wide and less, that leaves a third of the ground free.
/// var options = new PackOptions { Largest = 0.1, Smallest = 0.02, Cover = 0.66, Rounded = 0.2 };
/// var height = graph.Pack(options);
/// var shade = graph.Pack(options with { Output = SplatOutput.Number });
/// </code>
/// </example>
public sealed record PackOptions
{
    /// <summary>The width of the largest, up to 0.25.</summary>
    public double Largest { get; init; } = 0.05;

    /// <summary>The width of the smallest, from 0.002.</summary>
    public double Smallest { get; init; } = 0.01;

    /// <summary>How much of the ground they cover, from 0 to 0.75. Near the end little more finds room, and it may stay a few hundredths under.</summary>
    public double Cover { get; init; } = 0.6;

    /// <summary>How fast large ones grow rare, from 0.2 to 5: of the ground covered, stones wider than a width have their share by the width to the power of minus this.</summary>
    public double Falloff { get; init; } = 1.5;

    /// <summary>How much longer than wide they are on average, from 1 to 3.</summary>
    public double Stretch { get; init; } = 1.35;

    /// <summary>How round they are worn, from 0, broken, to 1.</summary>
    public double Rounded { get; init; }

    /// <summary>How much lower the lowest is than the highest of its size, from 0, all alike, to 1: 0.3 by default. Stones that stand out alike have rims alike.</summary>
    public double HeightJitter { get; init; } = 0.3;

    /// <summary>How many may lie a little on others, leaning on them, from 0, none, to 1: 0.3 by default.</summary>
    public double Leaning { get; init; } = 0.3;

    /// <summary>Which child of the Recipe's Seed lays them.</summary>
    public uint Seed { get; init; }

    /// <summary>Their height, or a number of each one's own.</summary>
    public SplatOutput Output { get; init; }
}

/// <summary>What a Fractures op lays: cracks, one after another, each a line that wanders, branches and runs out. Lengths are in tile widths.</summary>
/// <example>
/// <code>
/// var net = graph.Fractures(new FractureOptions { Spacing = 0.06, Length = 0.2, Wander = 0.7, Branches = 1.5, Crossing = 0.2, Faint = 0.8 });   // uneven, in every direction
/// var large = graph.Fractures(new FractureOptions { Spacing = 0.5, Length = 1.5, Width = 0.006, Wander = 0, Crossing = 1 });                     // straight on over all others
/// </code>
/// </example>
public sealed record FractureOptions
{
    /// <summary>How far apart they lie on average, from 0.01 to 4: a line across the tile meets one after so much.</summary>
    public double Spacing { get; init; } = 0.2;

    /// <summary>How long most are without their branches, from 0.02 to 4. One longer than the tile goes on over its edge.</summary>
    public double Length { get; init; } = 0.5;

    /// <summary>How wide the strongest are in their middle, from 0.0005 to 0.05. They run out to both ends.</summary>
    public double Width { get; init; } = 0.004;

    /// <summary>How much they wander, from 0, straight, to 1, by which one may turn back on itself.</summary>
    public double Wander { get; init; } = 0.3;

    /// <summary>How many branches each has on average, from 0 to 6. They leave at a sharp angle and are shorter and weaker.</summary>
    public double Branches { get; init; }

    /// <summary>How many cross those that are there already, from 0, where every one ends at the first it meets, as in drying mud, to 1, as in ice.</summary>
    public double Crossing { get; init; } = 1;

    /// <summary>How much weaker the weakest is than the strongest, from 0, all alike, to 1. A weak one is narrower as well.</summary>
    public double Faint { get; init; } = 0.5;

    /// <summary>Which child of the Recipe's Seed lays them.</summary>
    public uint Seed { get; init; }
}

/// <summary>How a Blend op combines its inputs.</summary>
public enum BlendMode
{
    /// <summary>a + b.</summary>
    Add,

    /// <summary>a − b.</summary>
    Subtract,

    /// <summary>a · b.</summary>
    Multiply,

    /// <summary>The smaller.</summary>
    Min,

    /// <summary>The larger.</summary>
    Max,

    /// <summary>From a towards b by the mask.</summary>
    Lerp,
}

/// <summary>The curve a Levels op applies between its input range and output range.</summary>
public enum LevelsCurve
{
    /// <summary>Straight.</summary>
    Linear,

    /// <summary>Smoothstep: flat at both ends.</summary>
    Smooth,
}

/// <summary>One stop of a Map op's colour ramp: a position and a linear RGB colour.</summary>
/// <param name="Position">Where on the input, usually 0 to 1.</param>
/// <param name="R">Linear red.</param>
/// <param name="G">Linear green.</param>
/// <param name="B">Linear blue.</param>
public readonly record struct ColourStop(double Position, double R, double G, double B)
{
    /// <summary>A stop from an sRGB colour as an artist picks it, converted to linear light.</summary>
    public static ColourStop FromSrgb(double position, byte r, byte g, byte b) =>
        new(position, Srgb.ToLinear(r), Srgb.ToLinear(g), Srgb.ToLinear(b));
}

/// <summary>Which of a bark tile's maps a Bark op reads (<see cref="BarkGenerator"/>).</summary>
public enum BarkChannel
{
    /// <summary>The albedo, 3 channels.</summary>
    Albedo,

    /// <summary>The relief, 1 channel, 0 the deepest furrow and 1 the plates' tops.</summary>
    Height,

    /// <summary>The tangent-space normal, 3 channels.</summary>
    Normal,

    /// <summary>The roughness, 1 channel.</summary>
    Roughness,

    /// <summary>The moss cover, 1 channel: for a mask a material does not carry, such as a shader's moss by height.</summary>
    Moss,

    /// <summary>The lichen cover, 1 channel.</summary>
    Lichen,
}

/// <summary>Which of a leaf atlas's maps a Leaf op reads (<see cref="LeafGenerator"/>).</summary>
public enum LeafChannel
{
    /// <summary>The upper face's albedo, 3 channels.</summary>
    Albedo,

    /// <summary>Coverage, 1 channel: the alpha of a cut-out.</summary>
    Coverage,

    /// <summary>The upper face's relief, 1 channel, 0.5 flat.</summary>
    Height,

    /// <summary>The upper face's tangent-space normal, 3 channels.</summary>
    Normal,

    /// <summary>The upper face's roughness, 1 channel.</summary>
    Roughness,
}

/// <summary>Which of a baked Leaf Cluster atlas's maps a Twig op reads (<see cref="TwigGenerator"/>).</summary>
public enum TwigChannel
{
    /// <summary>The front's albedo, 3 channels.</summary>
    Albedo,

    /// <summary>Coverage, 1 channel: the alpha of a cut-out.</summary>
    Coverage,

    /// <summary>The relief, 1 channel, 0.5 at the card's plane.</summary>
    Height,

    /// <summary>The unified tangent-space normal, 3 channels.</summary>
    Normal,

    /// <summary>The roughness, 1 channel.</summary>
    Roughness,

    /// <summary>The occlusion where leaves overlap, 1 channel.</summary>
    Occlusion,
}

/// <summary>How a Splat op scatters its stamps over the tile. Sizes are in tile widths.</summary>
public sealed record SplatOptions
{
    /// <summary>The stamp.</summary>
    public SplatShape Shape { get; init; } = SplatShape.Disc;

    /// <summary>Stamps per tile, placed by hash; ignored when <see cref="Grid"/> is set.</summary>
    public int Count { get; init; } = 64;

    /// <summary>When above 0, one stamp at the centre of each cell of a <c>Grid × Grid</c> layout, as for a leaf atlas.</summary>
    public int Grid { get; init; }

    /// <summary>The stamp's radius across, in tile widths.</summary>
    public double Size { get; init; } = 0.05;

    /// <summary>The share of <see cref="Size"/> each stamp may shrink by, at random, from 0 to 1.</summary>
    public double SizeJitter { get; init; } = 0.5;

    /// <summary>The stamp's length over its width: 1 round, more for long stamps.</summary>
    public double Stretch { get; init; } = 1;

    /// <summary>The share of a full turn each stamp may turn by, at random, from 0 to 1.</summary>
    public double RotationJitter { get; init; } = 1;

    /// <summary>The share of its height each stamp may lose, at random, from 0 to 1.</summary>
    public double HeightJitter { get; init; } = 0.5;

    /// <summary>Which child of the Recipe's Seed places the stamps.</summary>
    public uint Seed { get; init; }

    /// <summary>What it writes: two ops alike in all but this one give the heights of the same stamps and a number for each.</summary>
    public SplatOutput Output { get; init; }

    /// <summary><see cref="SplatShape.Stone"/>: how round it is worn, from 0, broken a moment ago, to 1, out of a river. Other shapes ignore it.</summary>
    public double Rounded { get; init; }

    /// <summary>
    /// <see cref="SplatShape.Twig"/>: the most leaves on a twig, 2 to 16; each twig has from half of them to all.
    /// <see cref="SplatShape.Spray"/>: the side shoots. Other shapes ignore it.
    /// </summary>
    public int Leaves { get; init; } = 8;

    /// <summary>
    /// <see cref="SplatShape.Twig"/> and <see cref="SplatShape.Spray"/>: twigs fanned out from one base, 1 to 6, each
    /// smaller as there are more; more than 1 makes a dense Leaf Cluster. Other shapes ignore it.
    /// </summary>
    public int Fan { get; init; } = 1;
}

/// <summary>Which nodes of a <see cref="TextureGraph"/> become a material's maps.</summary>
/// <param name="Albedo">Linear RGB colour, 3 channels.</param>
/// <param name="Normal">A tangent-space normal, 3 channels, OpenGL style (+Y up), usually from <c>HeightToNormal</c>.</param>
/// <param name="Height">Height for parallax, 1 channel, 0 to 1.</param>
/// <param name="Roughness">Perceptual roughness, 1 channel, 0 to 1.</param>
/// <param name="Occlusion">Ambient occlusion, 1 channel: 1 open, 0 hidden.</param>
/// <param name="Metallic">Metalness, 1 channel, 0 to 1.</param>
/// <param name="Alpha">Coverage for alpha-tested cut-outs such as leaves, 1 channel; <c>null</c> for opaque.</param>
public readonly record struct MaterialChannels(
    TextureNode Albedo, TextureNode Normal, TextureNode Height, TextureNode Roughness, TextureNode Occlusion, TextureNode Metallic, TextureNode? Alpha = null);

/// <summary>
/// A texture graph: tileable, pure ops over float tiles, from noise to a material's maps. An immutable value, written
/// into its Recipe's canonical bytes, so changing any node changes the Recipe's key.
/// </summary>
/// <remarks>
/// <para>
/// Build one with <see cref="TextureGraphBuilder"/>. Every op tiles: noise and Worley repeat every whole number of
/// lattice cells per tile and wrap their cells before hashing; Splat wraps its stamps; Warp, Blur, Curvature,
/// Height-to-Normal and Height-to-AO read across the edges. Distances and radii are in tile widths, so one graph makes
/// the same pattern at every size, more finely sampled. Nodes run in the order they were added, which is topological
/// because an op reads only nodes made before it.
/// </para>
/// <para>
/// <see cref="MaterialGenerator"/> runs it (CPU, exact arithmetic: <c>+ − × ÷</c>, square roots and <c>DetMath</c>).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var graph = new TextureGraphBuilder();
/// var height = graph.Noise(NoiseKind.Fbm, cells: 4, octaves: 5);
/// var colour = graph.Map(height, [ColourStop.FromSrgb(0, 60, 50, 40), ColourStop.FromSrgb(1, 150, 140, 120)]);
/// var maps = new MaterialChannels(colour, graph.HeightToNormal(height, 0.02), height,
///     graph.Constant(0.8), graph.HeightToAO(height, 0.03, 0.02), graph.Constant(0));
/// var recipe = new MaterialRecipe(Seed.From(1), graph.Build(maps), 512);
/// </code>
/// </example>
public sealed class TextureGraph
{
    // Bump it when Blur comes out differently: only the graphs that blur get a new key.
    private const int BlurLookRevision = 1;

    private readonly GraphNode[] _nodes;
    private readonly ColourStop[] _stops;
    private readonly LeafRecipe[] _leaves;
    private readonly BarkRecipe[] _barks;
    private readonly TwigRecipe[] _twigs;
    private readonly FlowerHeadRecipe[] _flowers;

    internal TextureGraph(GraphNode[] nodes, ColourStop[] stops, LeafRecipe[] leaves, BarkRecipe[] barks, TwigRecipe[] twigs, FlowerHeadRecipe[] flowers, MaterialChannels outputs)
    {
        _flowers = flowers;
        _nodes = nodes;
        _stops = stops;
        _leaves = leaves;
        _barks = barks;
        _twigs = twigs;
        Outputs = outputs;
    }

    /// <summary>The nodes that become the material's maps.</summary>
    public MaterialChannels Outputs { get; }

    /// <summary>How many nodes the graph runs.</summary>
    public int NodeCount => _nodes.Length;

    internal ReadOnlySpan<GraphNode> Nodes => _nodes;

    // Whether a Splat op stamps Leaf Clusters, twigs or needle sprays, or a Twig op reads a baked Leaf Cluster atlas, so
    // the graph makes a leaf-cluster atlas.
    internal bool DrawsLeafClusters
    {
        get
        {
            foreach (var node in _nodes)
            {
                if (node.Op == TextureOp.Twig || (node.Op == TextureOp.Splat && (SplatShape)(node.I0 & 0xFF) is SplatShape.Twig or SplatShape.Spray))
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal ReadOnlySpan<ColourStop> Stops => _stops;

    // The leaf atlases Leaf ops draw, without their Seed and size: the run gives both.
    internal ReadOnlySpan<LeafRecipe> Leaves => _leaves;

    // The bark tiles Bark ops draw, without their Seed and size: the run gives both.
    internal ReadOnlySpan<BarkRecipe> Barks => _barks;

    // The Leaf Cluster atlases Twig ops bake, without their Seed and size: the run gives both.
    internal ReadOnlySpan<TwigRecipe> Twigs => _twigs;

    // The flower head atlases FlowerHead ops draw, without their Seed and cell size: the run gives both.
    internal ReadOnlySpan<FlowerHeadRecipe> Flowers => _flowers;

    /// <summary>Writes every node, its inputs and parameters, then the outputs, in node order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(_nodes.Length);
        foreach (var node in _nodes)
        {
            writer.Write((byte)node.Op);
            writer.Write(node.A);
            writer.Write(node.B);
            writer.Write(node.C);
            writer.Write(node.I0);
            writer.Write(node.I1);
            writer.Write(node.I2);
            writer.Write(node.P0);
            writer.Write(node.P1);
            writer.Write(node.P2);
            writer.Write(node.P3);
            writer.Write(node.P4);
            writer.Write(node.P5);
        }

        writer.Write(_stops.Length);
        foreach (var stop in _stops)
        {
            writer.Write(stop.Position);
            writer.Write(stop.R);
            writer.Write(stop.G);
            writer.Write(stop.B);
        }

        writer.Write(Outputs.Albedo.Index);
        writer.Write(Outputs.Normal.Index);
        writer.Write(Outputs.Height.Index);
        writer.Write(Outputs.Roughness.Index);
        writer.Write(Outputs.Occlusion.Index);
        writer.Write(Outputs.Metallic.Index);
        writer.Write(Outputs.Alpha?.Index ?? -1);

        // Only a graph that blurs writes how: until revision 1 rows and columns were blurred in turn, which depended on where the tile began.
        if (_nodes.Any(node => node.Op == TextureOp.Blur))
        {
            writer.Write(BlurLookRevision);
        }

        // Only a graph that draws leaves writes them, with the Leaf Generator's Version and Look Revision, so a change
        // in the leaves changes the material's key and every other graph keeps its key.
        if (_leaves.Length > 0)
        {
            writer.Write(LeafGenerator.CurrentVersion);
            writer.Write(LeafGenerator.CurrentLookRevision);
            writer.Write(_leaves.Length);
            foreach (var leaf in _leaves)
            {
                writer.Write(leaf.Cells);
                leaf.WriteShape(ref writer);
            }
        }

        // Only a graph that draws bark writes it, with the Bark Generator's Version and Look Revision, so a change in
        // the bark changes the material's key and every other graph keeps its key.
        if (_barks.Length > 0)
        {
            writer.Write(BarkGenerator.CurrentVersion);
            writer.Write(BarkGenerator.CurrentLookRevision);
            writer.Write(_barks.Length);
            foreach (var bark in _barks)
            {
                bark.WriteShape(ref writer);
            }
        }

        // Only a graph that bakes twigs writes them, with the Twig Generator's Version and Look Revision (and, inside
        // each, the Leaf Generator's), so a change in the twigs or their leaves changes the material's key.
        if (_twigs.Length > 0)
        {
            writer.Write(TwigGenerator.CurrentVersion);
            writer.Write(TwigGenerator.CurrentLookRevision);
            writer.Write(_twigs.Length);
            foreach (var twig in _twigs)
            {
                twig.WriteShape(ref writer);
            }
        }

        // Only a graph that draws flower heads writes them, with their Generator's Version and Look Revisions (its own
        // and the Leaf Generator's, whose petals it draws), so every other graph keeps its key.
        if (_flowers.Length > 0)
        {
            writer.Write(FlowerHeadGenerator.CurrentVersion);
            writer.Write(FlowerHeadGenerator.OwnLookRevision);
            writer.Write(LeafGenerator.CurrentLookRevision);
            writer.Write(_flowers.Length);
            foreach (var flower in _flowers)
            {
                flower.WriteShape(ref writer);
            }
        }
    }
}

/// <summary>The ops of a texture graph.</summary>
internal enum TextureOp : byte
{
    Constant,
    Noise,
    Worley,
    Gradient,
    Splat,
    Blend,
    Warp,
    Blur,
    Levels,
    Map,
    HeightToNormal,
    Curvature,
    HeightToAO,
    Leaf,
    Bark,
    Twig,
    FlowerHead,
    Waves,
    Ripples,
    Pack,
    Fractures,
}

/// <summary>One op with its inputs (A, B, C: node indices or −1) and parameters, as the graph stores it.</summary>
internal readonly record struct GraphNode(
    TextureOp Op, int Channels, int A, int B, int C, int I0, int I1, int I2, double P0, double P1, double P2, double P3, double P4, double P5);
