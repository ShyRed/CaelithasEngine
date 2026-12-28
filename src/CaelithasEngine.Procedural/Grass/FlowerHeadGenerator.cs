using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>
/// One kind of flower head: petals from a Leaf Generator Recipe, turned about a disc. Sizes are in metres.
/// </summary>
/// <param name="Petals">How many petals, 3 to 64.</param>
/// <param name="Diameter">The head's diameter, 5 to 100 mm.</param>
/// <param name="Petal">The petal: a Leaf Generator Recipe whose outline and front colour the petals take.</param>
/// <param name="Disc">The disc's radius as a share of the head's, 0 to 0.6: daisy's yellow, buttercup's stamens.</param>
/// <param name="DiscColour">The disc's linear colour.</param>
/// <param name="Notch">How deep a notch cuts each petal's tip, as a share of its length, 0 (none) to 0.5: red campion's.</param>
/// <param name="Overlap">Whether the petals overlap into a closed ring, as a buttercup's or a dandelion's florets do;
/// each is widened by <see cref="FlowerHeadGenerator.OverlapBreadth"/>.</param>
[VisualOutput]
public readonly record struct FlowerHead(int Petals, double Diameter, LeafRecipe Petal, double Disc, double3 DiscColour, double Notch, bool Overlap)
{
    /// <summary>Writes every field, in declaration order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Petals);
        writer.Write(Diameter);
        Petal.Write(ref writer);
        WriteRest(ref writer);
    }

    // Every field but the petal's Seed and size, which an atlas gives: for a texture graph's key.
    internal void WriteShape(ref RecipeWriter writer)
    {
        writer.Write(Petals);
        writer.Write(Diameter);
        Petal.WriteShape(ref writer);
        WriteRest(ref writer);
    }

    private void WriteRest(ref RecipeWriter writer)
    {
        writer.Write(Disc);
        writer.Write(DiscColour.X);
        writer.Write(DiscColour.Y);
        writer.Write(DiscColour.Z);
        writer.Write(Notch);
        writer.Write(Overlap);
    }
}

/// <summary>How far a drawn flower head has opened; a meadow shows all three at once.</summary>
public enum FlowerHeadState
{
    /// <summary>In full flower.</summary>
    Open,

    /// <summary>Its petals still standing up around the disc: narrower and in each other's shade.</summary>
    HalfOpen,

    /// <summary>Closed in its green sepals, the petals' colour showing at the tip.</summary>
    Bud,
}

/// <summary>
/// The input of a <see cref="FlowerHeadGenerator"/>: the heads of a meadow's flower kinds and the fallen leaves of its
/// trees, one atlas cell each, and two more cells for each head half open and in bud.
/// </summary>
/// <example>
/// <code>
/// FlowerHeadAtlas atlas = new FlowerHeadGenerator().Generate(new FlowerHeadRecipe { Seed = Seed.From(1) }, context);
/// </code>
/// </example>
[VisualOutput]
public readonly record struct FlowerHeadRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: daisy, buttercup, red campion and dandelion, and a broadleaf's and a
    /// birch's fallen leaf.</summary>
    public FlowerHeadRecipe()
    {
    }

    /// <summary>Picks each petal's and leaf's own variation.</summary>
    public Seed Seed { get; init; }

    /// <summary>Texels along a cell's side, a power of two from 32 to 512.</summary>
    public int CellSize { get; init; } = 128;

    /// <summary>The heads, in the Grass Field's flower kind order; 1 to 4 (<see cref="GrassFieldTexel.FlowerKinds"/>).</summary>
    public ImmutableArray<FlowerHead> Heads { get; init; } = DefaultHeads;

    /// <summary>The fallen leaves, Leaf Generator Recipes, 0 to 4.</summary>
    public ImmutableArray<LeafRecipe> Litter { get; init; } = DefaultLitter;

    /// <summary>Oxeye daisy, meadow buttercup, red campion and dandelion, at the floras' sizes
    /// (docs/research/nature-meadow-ground.md).</summary>
    public static ImmutableArray<FlowerHead> DefaultHeads { get; } =
    [
        new(22, 0.040, Petal(aspect: 5, widestAt: 0.55, new double3(0.78, 0.78, 0.72)), 0.32, new double3(0.62, 0.42, 0.03), 0, Overlap: false),
        new(5, 0.024, Petal(aspect: 1.25, widestAt: 0.5, new double3(0.687, 0.479, 0.021)) with { TipShoulder = 2 }, 0.26, new double3(0.17, 0.18, 0.02), 0, Overlap: true),
        new(5, 0.022, Petal(aspect: 1.3, widestAt: 0.75, new double3(0.74, 0.18, 0.36)), 0.12, new double3(0.50, 0.12, 0.22), 0.3, Overlap: false),
        new(36, 0.032, Petal(aspect: 6, widestAt: 0.6, new double3(0.70, 0.45, 0.02)), 0.10, new double3(0.60, 0.36, 0.02), 0, Overlap: true),
    ];

    /// <summary>A broadleaf's and a birch's leaf, freshly fallen and dry: a beech's tan and a birch's yellow, lighter
    /// than the litter's shaded brown beneath them, at their full age.</summary>
    public static ImmutableArray<LeafRecipe> DefaultLitter { get; } =
    [
        Fallen(LeafSpecies.Broadleaf(default), new double3(0.40, 0.25, 0.11)),
        Fallen(LeafSpecies.Birch(default), new double3(0.52, 0.42, 0.14)),
    ];

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(CellSize);
        WriteShape(ref writer);
    }

    // Every field but the Seed and the cell size, which a texture graph's run gives: for its key.
    internal void WriteShape(ref RecipeWriter writer)
    {
        var heads = Heads.IsDefault ? [] : Heads;
        writer.Write(heads.Length);
        foreach (var head in heads)
        {
            head.WriteShape(ref writer);
        }

        var litter = Litter.IsDefault ? [] : Litter;
        writer.Write(litter.Length);
        foreach (var leaf in litter)
        {
            leaf.WriteShape(ref writer);
        }
    }

    /// <summary>
    /// The atlas's cells: the open heads, then the fallen leaves, then each head half open and in bud, head by head.
    /// </summary>
    internal static int CellsFor(int heads, int litter) => (3 * heads) + litter;

    /// <summary>Cells along each side of the square atlas for this many cells, heads in every state and leaves: the least power of two whose
    /// square holds them.</summary>
    public static int SideFor(int cells)
    {
        var side = 1;
        while (side * side < cells)
        {
            side *= 2;
        }

        return side;
    }

    // A petal: a smooth blade without teeth, lobes, holes or secondary veins, in one colour on both faces.
    private static LeafRecipe Petal(double aspect, double widestAt, double3 colour) => new()
    {
        Aspect = (aspect, aspect * 1.1),
        WidestAt = widestAt,
        BaseRoundness = 1,
        TipShoulder = 2.5,
        TipAcumen = 0.8,
        TipPoint = 0,
        Petiole = (0, 0),
        Asymmetry = 0.02,
        SecondaryPairs = (0, 0),
        Tertiaries = 0,
        ToothDepth = 0,
        LobeDepth = 0,
        Undulation = 0.01,
        Front = colour,
        Back = colour,
        Vein = colour * 0.92,
        Stalk = colour,
        Transmittance = colour * 0.5,
        Variation = 0.05,
        Age = 0,
        Blemishes = 0,
        Holes = 0,
    };

    // A leaf fallen and dried: colour on its front, a little lighter behind and on its veins, aged to the full, without
    // holes.
    private static LeafRecipe Fallen(LeafRecipe leaf, double3 colour) => leaf with
    {
        Front = colour,
        Back = colour * 1.1,
        Vein = colour * 1.15,
        Stalk = colour * 0.75,
        Transmittance = colour * 0.5,
        Age = 1,
        Holes = 0,
    };
}

/// <summary>Flower head atlases as material Recipes, for the grass's flowers and fallen leaves.</summary>
public static class FlowerHeadMaterials
{
    /// <summary>
    /// The atlas of <paramref name="heads"/> as a <see cref="MaterialRecipe"/> with coverage alpha, <paramref name="size"/>
    /// texels a side: the heads and leaves the <see cref="FlowerHeadGenerator"/> draws for that Recipe, its cells
    /// <paramref name="size"/> over <see cref="FlowerHeadRecipe.SideFor"/> texels each.
    /// </summary>
    /// <example>
    /// <code>
    /// var material = FlowerHeadMaterials.Atlas(new FlowerHeadRecipe { Seed = Seed.From(5) }, 512);
    /// </code>
    /// </example>
    public static MaterialRecipe Atlas(in FlowerHeadRecipe heads, int size) => new(heads.Seed, MaterialTemplates.FlowerHeads(heads), size);
}

/// <summary>Where one head or fallen leaf lies in a <see cref="FlowerHeadAtlas"/> and at what scale.</summary>
/// <param name="Column">Its cell's column.</param>
/// <param name="Row">Its cell's row.</param>
/// <param name="MetresPerTexel">Metres per texel of its cell.</param>
/// <param name="Petals">Its petals; 0 for a fallen leaf.</param>
/// <param name="State">How far the head has opened; <see cref="FlowerHeadState.Open"/> for a fallen leaf.</param>
[VisualOutput]
public readonly record struct FlowerHeadCell(int Column, int Row, double MetresPerTexel, int Petals, FlowerHeadState State = FlowerHeadState.Open);

/// <summary>
/// Flower heads and fallen leaves, one per square cell of <see cref="CellSize"/> texels, open heads first, then the leaves,
/// then every head half open and in bud, row by row, in a square atlas of a power of two of cells a side (<see cref="FlowerHeadRecipe.SideFor"/>); cells past the last are empty.
/// </summary>
/// <param name="Columns">Cells along a row.</param>
/// <param name="Rows">Rows of cells.</param>
/// <param name="CellSize">Texels along a cell's side.</param>
/// <param name="Albedo">Linear RGB and coverage alpha, 4 floats per texel, row by row from the top of the atlas; colours
/// outside every head and leaf are dilated from the nearest, so mips do not bleed.</param>
/// <param name="Cells">Each cell's head or leaf, in the atlas's order, heads and leaves in the Recipe's.</param>
[VisualOutput]
public sealed record FlowerHeadAtlas(int Columns, int Rows, int CellSize, float[] Albedo, IReadOnlyList<FlowerHeadCell> Cells);

/// <summary>
/// Makes a <see cref="FlowerHeadAtlas"/>: each head's petals are a Leaf Generator petal turned about the head's centre,
/// over its disc; each fallen leaf is a Leaf Generator leaf as it lies.
/// </summary>
/// <remarks>
/// Visual Output (ADR 0029): a change in what it draws bumps <see cref="LookRevision"/>, which carries the Leaf
/// Generator's too. Worker work, not a hot path.
/// </remarks>
[VisualOutput]
public sealed class FlowerHeadGenerator : Generator<FlowerHeadRecipe, FlowerHeadAtlas>
{
    /// <summary>How much wider an overlapping head's petals are drawn than the Leaf Generator outline.</summary>
    public const double OverlapBreadth = 1.5;

    // This Generator's Version and own Look Revision, which texture graphs that draw its atlas write into their keys.
    internal const int CurrentVersion = 1;
    internal const int OwnLookRevision = 3;

    // Petals start this share of the head's radius out from its centre, under the disc.
    private const double PetalStart = 0.08;

    // The most a petal is shorter than the head's radius, and turned from its even place, as shares.
    private const double LengthJitter = 0.08;
    private const double AngleJitter = 0.15;

    // Steps along a petal at which its centre line and width are measured.
    private const int ProfileSteps = 64;

    // A notch's half-width at the tip, as a share of the petal's half-width there.
    private const double NotchWidth = 0.35;

    // Each cell's head fills this share of it.
    private const double Fill = 0.9;

    // A half-open head or a bud fills less of its own (grass.slang's ClosedRadius2): heads all of one size share their edge
    // texels' coverage in the coarse mips, where compression then tips them over the cut-off together.
    private const double ClosedFill = 0.7;

    // A petal's side margins and its root lie in shade, so petals read apart where they overlap and the head reads as a cup:
    // the light left at the margin, how far in from it the shade reaches, as a share of the half-width, and the light left
    // at the root.
    private const double MarginLight = 0.35;
    private const double MarginReach = 0.5;
    private const double RootLight = 0.4;

    // A half-open head and a bud against the open head's diameter (grass.slang's StateSizes).
    private const double HalfOpenSize = 0.62;
    private const double BudSize = 0.36;

    // A half-open head's petals stand side by side: broader for their drawn length, and darker.
    private const double HalfOpenBreadth = 1.35;
    private const double HalfOpenLight = 0.8;

    // A bud's sepals, linear.
    private static readonly double3 Sepals = new(0.13, 0.19, 0.05);

    /// <inheritdoc/>
    public override string Id => "flower-head";

    /// <inheritdoc/>
    public override int Version => CurrentVersion;

    /// <inheritdoc/>
    public override int LookRevision => (OwnLookRevision * 1000) + LeafGenerator.CurrentLookRevision;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is outside its documented range; the message names it.</exception>
    public override FlowerHeadAtlas Generate(in FlowerHeadRecipe recipe, in GenContext context)
    {
        Check(recipe);
        var heads = recipe.Heads;
        var litter = recipe.Litter.IsDefault ? [] : recipe.Litter;
        var count = FlowerHeadRecipe.CellsFor(heads.Length, litter.Length);
        var columns = FlowerHeadRecipe.SideFor(count);
        var rows = columns;
        var size = recipe.CellSize;
        var width = columns * size;
        var albedo = new float[width * rows * size * 4];
        var cells = new FlowerHeadCell[count];
        var leaves = new LeafGenerator();
        for (var c = 0; c < count; c++)
        {
            context.ThrowIfCancelled();
            var column = c % columns;
            var row = c / columns;
            if (c < heads.Length)
            {
                var head = heads[c];
                var metres = head.Diameter / (Fill * size);
                var petal = leaves.Generate(head.Petal with { Seed = recipe.Seed.Derive($"petal-{c}"), Size = size, Cells = 1 }, context);
                var seed = recipe.Seed.Derive($"head-{c}");
                Compose(head, petal, seed, FlowerHeadState.Open, albedo, width, column * size, row * size, size);
                cells[c] = new FlowerHeadCell(column, row, metres, head.Petals);

                var closed = heads.Length + litter.Length + (2 * c);
                Compose(head, petal, seed, FlowerHeadState.HalfOpen, albedo, width, closed % columns * size, closed / columns * size, size);
                cells[closed] = new FlowerHeadCell(closed % columns, closed / columns, metres * HalfOpenSize * (Fill / ClosedFill), head.Petals, FlowerHeadState.HalfOpen);
                closed++;
                ComposeBud(head, seed, albedo, width, closed % columns * size, closed / columns * size, size);
                cells[closed] = new FlowerHeadCell(closed % columns, closed / columns, metres * BudSize * (Fill / ClosedFill), head.Petals, FlowerHeadState.Bud);
            }
            else if (c < heads.Length + litter.Length)
            {
                var leaf = leaves.Generate(litter[c - heads.Length] with { Seed = recipe.Seed.Derive($"litter-{c}"), Size = size, Cells = 1 }, context);
                Copy(leaf, albedo, width, column * size, row * size, size);
                cells[c] = new FlowerHeadCell(column, row, leaf.Leaves[0].MetresPerUnit / size, 0);
            }
        }

        Dilate(albedo, width, rows * size);
        return new FlowerHeadAtlas(columns, rows, size, albedo, cells);
    }

    // One head into its cell: each petal's texels mapped back into the petal's own cell and sampled there, drawn over
    // the last, then the disc over them all.
    private static void Compose(in FlowerHead head, LeafBundle petal, Seed seed, FlowerHeadState state, float[] albedo, int width, int left, int top, int size)
    {
        var closing = state == FlowerHeadState.HalfOpen;
        var shape = petal.Leaves[0];
        var (baseX, baseY) = Root(shape, size);
        // The midrib's far end sets the petal's axis; its length to the outline's farthest point along that axis.
        var veins = shape.Veins;
        var tipX = baseX;
        var tipY = baseY;
        var far = 0.0;
        for (var i = 0; i < veins.Points.Length; i++)
        {
            var px = veins.Points[i].X * size;
            var py = veins.Points[i].Y * size;
            var d = ((px - baseX) * (px - baseX)) + ((py - baseY) * (py - baseY));
            if (veins.Order[i] == 1 && d > far)
            {
                far = d;
                tipX = px;
                tipY = py;
            }
        }

        var midrib = Math.Sqrt(far);
        var axisX = (tipX - baseX) / midrib;
        var axisY = (tipY - baseY) / midrib;
        var reach = 0.0;
        foreach (var point in shape.Contour)
        {
            reach = Math.Max(reach, (((point.X * size) - baseX) * axisX) + (((point.Y * size) - baseY) * axisY));
        }


        // The petal's centre line and half-width along its axis, from its coverage, so a petal whose midline bends draws
        // straight and its notch falls in its middle.
        Span<double> middle = stackalloc double[ProfileSteps];
        Span<double> half = stackalloc double[ProfileSteps];
        Profile(petal.Albedo, size, baseX, baseY, axisX, axisY, reach, middle, half);

        var radius = (closing ? ClosedFill : Fill) * size / 2;
        var centre = (size - 1) / 2.0;
        var breadth = (head.Overlap ? OverlapBreadth : 1) * (closing ? HalfOpenBreadth : 1);
        var discRadius = head.Disc * radius * (closing ? 0.6 : 1);
        Span<double> angles = stackalloc double[head.Petals];
        Span<double> lengths = stackalloc double[head.Petals];
        for (var i = 0; i < head.Petals; i++)
        {
            angles[i] = (2 * Math.PI * (i + (AngleJitter * (seed.At((ulong)(2 * i)).ToUnitDouble() - 0.5)))) / head.Petals;
            lengths[i] = radius * (1 - PetalStart) * (1 - (LengthJitter * seed.At((ulong)((2 * i) + 1)).ToUnitDouble()));
        }

        var start = radius * PetalStart;
        var grains = seed.Derive("disc");
        var (plain, shaded) = (0.0, 0.0);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var vx = x - centre;
                var vy = y - centre;
                float r = 0, g = 0, b = 0, a = 0;
                for (var i = 0; i < head.Petals; i++)
                {
                    var (sin, cos) = Math.SinCos(angles[i]);
                    var along = (vx * cos) + (vy * sin);
                    var across = (-vx * sin) + (vy * cos);
                    var s = (along - start) / lengths[i];
                    if (s is < 0 or > 1)
                    {
                        continue;
                    }

                    // Into the petal's cell: along its midrib from the root, across it scaled as the petal is.
                    var scale = reach / lengths[i];
                    var leafAcross = across * scale / breadth;
                    var step = Math.Min((int)(s * (ProfileSteps - 1)), ProfileSteps - 1);
                    if (head.Notch > 0 && s > 1 - head.Notch && Math.Abs(leafAcross) < NotchWidth * half[step] * (s - (1 - head.Notch)) / head.Notch)
                    {
                        continue;
                    }

                    var offset = middle[step] + leafAcross;
                    var lx = baseX + (axisX * s * reach) - (axisY * offset);
                    var ly = baseY + (axisY * s * reach) + (axisX * offset);
                    var texel = Sample(petal.Albedo, size, lx, ly);
                    var over = texel.W * (1 - a);
                    var margin = Math.Clamp((1 - (Math.Abs(leafAcross) / Math.Max(half[step], 1))) / MarginReach, 0, 1);
                    var light = (float)((MarginLight + ((1 - MarginLight) * margin)) * (RootLight + ((1 - RootLight) * Math.Min(1, 1.4 * s))) * (closing ? HalfOpenLight : 1));
                    r += texel.X * light * over;
                    g += texel.Y * light * over;
                    b += texel.Z * light * over;
                    plain += over * (closing ? HalfOpenLight : 1);
                    shaded += over * light;
                    a += over;
                }

                // Broad petals' corners would reach past the head's round outline: clipped to it, a texel soft.
                var distance = Math.Sqrt((vx * vx) + (vy * vy));
                a *= (float)Math.Clamp(radius - distance + 0.5, 0, 1);
                var disc = (float)Math.Clamp(discRadius - distance + 0.5, 0, 1);

                // The disc's florets or stamens: a grain of two texels, in shade at its rim, where it stands over the petals.
                var grain = 0.7 + (0.45 * grains.At((ulong)((y / 2 * size) + (x / 2))).ToUnitDouble());
                var raised = grain * (1 - (0.35 * Math.Clamp((distance / Math.Max(discRadius, 1)) - 0.5, 0, 0.5) * 2));
                var t = (((top + y) * width) + left + x) * 4;
                var keep = a > 0 ? 1 / a : 0;
                albedo[t] = (float)((r * keep * (1 - disc)) + (head.DiscColour.X * raised * disc));
                albedo[t + 1] = (float)((g * keep * (1 - disc)) + (head.DiscColour.Y * raised * disc));
                albedo[t + 2] = (float)((b * keep * (1 - disc)) + (head.DiscColour.Z * raised * disc));
                albedo[t + 3] = Math.Max(a, disc);
            }
        }

        // The shade moves the petals' light about and takes none: a head's mean colour stays its petals', as the flat colour
        // that stands in for it far off.
        var gain = (float)(plain / Math.Max(shaded, 1e-6));
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var (vx, vy) = (x - centre, y - centre);
                if ((vx * vx) + (vy * vy) > discRadius * discRadius)
                {
                    var t = (((top + y) * width) + left + x) * 4;
                    (albedo[t], albedo[t + 1], albedo[t + 2]) = (Math.Min(1, albedo[t] * gain), Math.Min(1, albedo[t + 1] * gain), Math.Min(1, albedo[t + 2] * gain));
                }
            }
        }
    }

    // One bud into its cell, from above: a ball of five sepals, darker between them and towards its rim, with the petals'
    // colour at its tip.
    private static void ComposeBud(in FlowerHead head, Seed seed, float[] albedo, int width, int left, int top, int size)
    {
        var radius = ClosedFill * size / 2;
        var centre = (size - 1) / 2.0;
        var own = seed.Derive("bud");
        var turn = 2 * Math.PI * own.At(0).ToUnitDouble();
        var (aside, along) = Math.SinCos(2 * Math.PI * own.At(1).ToUnitDouble());
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                // Off its cell's middle and bulging at its sepals, each bud its own way.
                var (vx, vy) = (x - centre - (0.03 * radius * along), y - centre - (0.03 * radius * aside));
                var ridge = 0.5 + (0.5 * Math.Cos((5 * Math.Atan2(vy, vx)) + turn));
                var rim = radius * (0.9 + (0.07 * ridge));
                var distance = Math.Sqrt((vx * vx) + (vy * vy)) / rim;
                var light = (1 - (0.5 * distance * distance)) * (0.7 + (0.3 * ridge));
                var tip = Math.Clamp((0.3 + (0.12 * (1 - ridge)) - distance) * 8, 0, 1);
                var t = (((top + y) * width) + left + x) * 4;
                albedo[t] = (float)(light * ((Sepals.X * (1 - tip)) + (head.Petal.Front.X * tip)));
                albedo[t + 1] = (float)(light * ((Sepals.Y * (1 - tip)) + (head.Petal.Front.Y * tip)));
                albedo[t + 2] = (float)(light * ((Sepals.Z * (1 - tip)) + (head.Petal.Front.Z * tip)));
                albedo[t + 3] = (float)Math.Clamp((rim * (1 - distance)) + 0.5, 0, 1);
            }
        }
    }

    // Along the petal's axis in ProfileSteps steps: the middle of its coverage across, and half its width.
    private static void Profile(float[] albedo, int size, double baseX, double baseY, double axisX, double axisY, double reach, Span<double> middle, Span<double> half)
    {
        for (var k = 0; k < middle.Length; k++)
        {
            var along = reach * (k + 0.5) / middle.Length;
            double low = double.MaxValue, high = double.MinValue;
            for (var c = -size; c <= size; c++)
            {
                var across = c * 0.5;
                var x = baseX + (axisX * along) - (axisY * across);
                var y = baseY + (axisY * along) + (axisX * across);
                if (Sample(albedo, size, x, y).W > 0.5f)
                {
                    low = Math.Min(low, across);
                    high = Math.Max(high, across);
                }
            }

            (middle[k], half[k]) = low <= high ? ((low + high) / 2, (high - low) / 2) : (0, 0);
        }
    }

    // A fallen leaf into its cell as the Leaf Generator drew it.
    private static void Copy(LeafBundle leaf, float[] albedo, int width, int left, int top, int size)
    {
        for (var y = 0; y < size; y++)
        {
            Array.Copy(leaf.Albedo, y * size * 4, albedo, (((top + y) * width) + left) * 4, size * 4);
        }
    }

    // The petal's root, the midrib's first point, in its cell's texels.
    private static (double X, double Y) Root(LeafShape shape, int size)
    {
        var veins = shape.Veins;
        for (var i = 0; i < veins.Parent.Length; i++)
        {
            if (veins.Parent[i] < 0)
            {
                return (veins.Points[i].X * size, veins.Points[i].Y * size);
            }
        }

        return (shape.Contour[0].X * size, shape.Contour[0].Y * size);
    }

    // Bilinear RGBA of a size × size map at texel coordinates, 0 outside.
    private static float4 Sample(float[] map, int size, double x, double y)
    {
        var fx = x - 0.5;
        var fy = y - 0.5;
        var x0 = (int)Math.Floor(fx);
        var y0 = (int)Math.Floor(fy);
        var tx = (float)(fx - x0);
        var ty = (float)(fy - y0);
        return (Texel(map, size, x0, y0) * (1 - tx) * (1 - ty)) + (Texel(map, size, x0 + 1, y0) * tx * (1 - ty))
            + (Texel(map, size, x0, y0 + 1) * (1 - tx) * ty) + (Texel(map, size, x0 + 1, y0 + 1) * tx * ty);
    }

    private static float4 Texel(float[] map, int size, int x, int y)
    {
        if ((uint)x >= (uint)size || (uint)y >= (uint)size)
        {
            return default;
        }

        var t = ((y * size) + x) * 4;
        return new float4(map[t], map[t + 1], map[t + 2], map[t + 3]);
    }

    // Uncovered texels take the colour of the nearest covered one, a ring at a time, so mips do not bleed.
    private static void Dilate(float[] albedo, int width, int height)
    {
        var filled = new bool[width * height];
        for (var t = 0; t < filled.Length; t++)
        {
            filled[t] = albedo[(t * 4) + 3] > 0;
        }

        var next = new bool[filled.Length];
        for (var pass = 0; pass < 8; pass++)
        {
            Array.Copy(filled, next, filled.Length);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var t = (y * width) + x;
                    if (filled[t])
                    {
                        continue;
                    }

                    float r = 0, g = 0, b = 0;
                    var n = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var u = x + dx;
                            var v = y + dy;
                            if ((uint)u < (uint)width && (uint)v < (uint)height && filled[(v * width) + u])
                            {
                                var s = ((v * width) + u) * 4;
                                r += albedo[s];
                                g += albedo[s + 1];
                                b += albedo[s + 2];
                                n++;
                            }
                        }
                    }

                    if (n > 0)
                    {
                        albedo[t * 4] = r / n;
                        albedo[(t * 4) + 1] = g / n;
                        albedo[(t * 4) + 2] = b / n;
                        next[t] = true;
                    }
                }
            }

            Array.Copy(next, filled, filled.Length);
        }
    }

    private static void Check(in FlowerHeadRecipe recipe)
    {
        if (recipe.CellSize is < 32 or > 512 || (recipe.CellSize & (recipe.CellSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.CellSize, "CellSize is a power of two from 32 to 512, such as 128.");
        }

        var heads = recipe.Heads;
        if (heads.IsDefaultOrEmpty || heads.Length > GrassFieldTexel.FlowerKinds)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), heads.IsDefault ? 0 : heads.Length, $"Expected 1 to {GrassFieldTexel.FlowerKinds} heads.");
        }

        foreach (var head in heads)
        {
            if (!(head.Petals is >= 3 and <= 64 && head.Diameter is >= 0.005 and <= 0.1 && head.Disc is >= 0 and <= 0.6 && head.Notch is >= 0 and <= 0.5
                && head.DiscColour.X is >= 0 and <= 1 && head.DiscColour.Y is >= 0 and <= 1 && head.DiscColour.Z is >= 0 and <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), head, "Expected a head of 3 to 64 petals, 5 to 100 mm across, its disc 0 to 0.6 of its radius in a colour from 0 to 1, and its notch 0 to 0.5.");
            }
        }

        if (!recipe.Litter.IsDefault && recipe.Litter.Length > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Litter.Length, "Expected 0 to 4 fallen leaves.");
        }
    }
}
