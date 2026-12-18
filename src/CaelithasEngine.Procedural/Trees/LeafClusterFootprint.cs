using System.Collections.Immutable;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Where a leaf-cluster atlas's leaves are: the share of each of a cell's 4 × 4 blocks they cover, in twentieths, bottom
/// row (the stem's) first, for its one-twig cells together and for its dense cell. A tree's leaf cards count from it,
/// so they carry the leaf area index, and its coarser Detail Levels hold Level 0's silhouette by it.
/// </summary>
/// <remarks>
/// A texel counts as covered where its alpha reaches the renderer's cut-off of 0.5. <see cref="Splatted"/> is
/// <see cref="Textures.MaterialTemplate.Twig"/>'s and <see cref="Textures.MaterialTemplate.Needles"/>'s; each
/// <see cref="TreeSpecies"/> preset carries its own baked atlas's, as <see cref="TreeSpecies.BeechFootprint"/>, and
/// <see cref="Measure"/> reads any other baked atlas's.
/// </remarks>
/// <param name="Twig">16 blocks of the one-twig cells, 0 to 20 each, bottom row first.</param>
/// <param name="Dense">16 blocks of the dense cell, which merged cards show, 0 to 20 each, bottom row first.</param>
/// <example>
/// <code>
/// var twigs = TwigSpecies.Birch(Seed.From(5));
/// var footprint = LeafClusterFootprint.Measure(new TwigGenerator().Generate(twigs, context));
/// var birch = TreeSpecies.Birch(seed) with { Leaves = TwigMaterials.Atlas(twigs), LeafClusterFootprint = footprint };
/// </code>
/// </example>
public sealed record LeafClusterFootprint(ImmutableArray<byte> Twig, ImmutableArray<byte> Dense) : IRecipe
{
    /// <summary>Blocks along each side of a cell.</summary>
    public const int Blocks = 4;

    /// <summary>
    /// The splatted atlases', <see cref="Textures.MaterialTemplate.Twig"/> and <see cref="Textures.MaterialTemplate.Needles"/>:
    /// solid along the stem and empty in the corners, 0.4 of a one-twig cell; the dense fan fills all but the top, 0.6.
    /// </summary>
    public static LeafClusterFootprint Splatted { get; } = new(
        [2, 12, 12, 2, 6, 18, 18, 6, 3, 17, 17, 3, 0, 6, 6, 0],
        [11, 17, 17, 11, 15, 20, 20, 15, 13, 17, 17, 13, 1, 3, 3, 1]);

    /// <summary>The share of a one-twig cell the leaves cover, 0 to 1: the mean of <see cref="Twig"/>.</summary>
    public float Coverage => Mean(Twig);

    /// <summary>The share of the dense cell the leaves cover, 0 to 1: the mean of <see cref="Dense"/>.</summary>
    public float DenseCoverage => Mean(Dense);

    /// <summary>
    /// Reads a baked atlas's footprint: each block's covered share, rounded to the nearest twentieth, over cells 0 to 2
    /// together for <see cref="Twig"/> and over cell 3 for <see cref="Dense"/>.
    /// </summary>
    /// <param name="atlas">The atlas, at any size of 8 texels or more.</param>
    /// <returns>Its footprint.</returns>
    public static LeafClusterFootprint Measure(TwigBundle atlas)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        ArgumentOutOfRangeException.ThrowIfLessThan(atlas.Size, 2 * Blocks);
        var twig = new byte[Blocks * Blocks];
        var dense = new byte[Blocks * Blocks];
        Read(atlas, cells: [0, 1, 2], twig);
        Read(atlas, cells: [3], dense);
        return new LeafClusterFootprint(ImmutableArray.Create(twig), ImmutableArray.Create(dense));
    }

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Twig.AsSpan());
        writer.Write(Dense.AsSpan());
    }

    /// <inheritdoc />
    public bool Equals(LeafClusterFootprint? other) =>
        other is not null && Twig.AsSpan().SequenceEqual(other.Twig.AsSpan()) && Dense.AsSpan().SequenceEqual(other.Dense.AsSpan());

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.AddBytes(Twig.AsSpan());
        hash.AddBytes(Dense.AsSpan());
        return hash.ToHashCode();
    }

    /// <summary>Whether both tables hold 16 blocks of 0 to 20 and both cover something.</summary>
    internal bool IsValid => Valid(Twig) && Valid(Dense) && Coverage > 0 && DenseCoverage > 0;

    private static bool Valid(ImmutableArray<byte> blocks)
    {
        if (blocks.IsDefault || blocks.Length != Blocks * Blocks)
        {
            return false;
        }

        foreach (var block in blocks)
        {
            if (block > 20)
            {
                return false;
            }
        }

        return true;
    }

    private static float Mean(ImmutableArray<byte> blocks)
    {
        var sum = 0;
        foreach (var block in blocks.AsSpan())
        {
            sum += block;
        }

        return blocks.IsDefaultOrEmpty ? 0 : sum / (20f * blocks.Length);
    }

    private static void Read(TwigBundle atlas, ReadOnlySpan<int> cells, Span<byte> blocks)
    {
        var size = atlas.Size;
        var cell = size / 2;
        for (var by = 0; by < Blocks; by++)
        {
            // The block's texel rows and columns, the bottom row first: the atlas's rows run from the top.
            var (y0, y1) = ((Blocks - 1 - by) * cell / Blocks, (Blocks - by) * cell / Blocks);
            for (var bx = 0; bx < Blocks; bx++)
            {
                var (x0, x1) = (bx * cell / Blocks, (bx + 1) * cell / Blocks);
                var (covered, texels) = (0, 0);
                foreach (var c in cells)
                {
                    var (ox, oy) = ((c % 2) * cell, (c / 2) * cell);
                    for (var y = y0; y < y1; y++)
                    {
                        for (var x = x0; x < x1; x++)
                        {
                            covered += atlas.Albedo[((((oy + y) * size) + ox + x) * 4) + 3] >= 0.5f ? 1 : 0;
                            texels++;
                        }
                    }
                }

                blocks[(by * Blocks) + bx] = (byte)((((long)covered * 40) + texels) / (2L * texels));
            }
        }
    }
}
