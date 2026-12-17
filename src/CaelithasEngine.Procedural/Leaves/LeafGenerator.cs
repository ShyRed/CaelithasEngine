using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>
/// The Leaf Generator: an atlas of one species' leaves, each with its own contour, margin, veins and colour, as the
/// maps a leaf card or a baked Leaf Cluster needs (docs/design/flora-generators.md).
/// </summary>
/// <remarks>
/// <para>
/// Per cell it builds a <c>LeafOutline</c>, grows a <c>LeafVenation</c> whose secondaries place the margin's teeth,
/// then draws both texel by texel (<c>LeafRaster</c>). The gaps between leaves get the colours of the nearest leaf, as
/// <see cref="Textures.MaterialGenerator"/>'s cut-outs do, so mips do not bleed.
/// </para>
/// <para>
/// All of it is Visual Output (ADR 0029): nothing in the simulation reads a leaf. It still uses only exact arithmetic,
/// so Preview's checked-in previews match on every OS. Cost grows with <c>size²</c>: a 2 × 2 atlas at 1024² takes 0.6 to
/// 0.7 s on one core, an eighth to a sixth of it growing the veins (<c>Leaf.*</c> in the Bench).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var atlas = new LeafGenerator().Generate(LeafSpecies.Birch(Seed.From(3)) with { Cells = 2, Size = 1024 }, context);
/// var aspect = atlas.Leaves[0].Aspect;
/// </code>
/// </example>
[Deterministic]
public sealed class LeafGenerator : Generator<LeafRecipe, LeafBundle>
{
    /// <summary><see cref="Version"/> as a constant, which a leaf material's key carries.</summary>
    internal const int CurrentVersion = 1;

    /// <summary><see cref="LookRevision"/> as a constant, which a leaf material's key carries.</summary>
    internal const int CurrentLookRevision = 0;

    /// <inheritdoc/>
    public override string Id => "leaf";

    /// <inheritdoc/>
    /// <remarks>Leaves are all Visual Output, so only a change in what the Recipe means bumps it.</remarks>
    public override int Version => CurrentVersion;

    /// <inheritdoc/>
    public override int LookRevision => CurrentLookRevision;

    /// <inheritdoc/>
    public override LeafBundle Generate(in LeafRecipe recipe, in GenContext context)
    {
        Check(recipe);
        var size = recipe.Size;
        var cells = recipe.Cells;
        var maps = new LeafMaps(size);
        var leaves = new LeafShape[cells * cells];
        for (var cell = 0; cell < leaves.Length; cell++)
        {
            context.ThrowIfCancelled();
            var seed = recipe.Seed.At((ulong)cell);
            var outline = new LeafOutline(recipe, seed.At(0));
            var veins = new LeafVenation(recipe, outline, seed.At(1));
            var raster = new LeafRaster(recipe, outline, veins, seed.At(2), size, cells, cell);
            raster.Draw(maps, cells, cell, context);
            var length = LeafOutline.Between(recipe.Length.Min, recipe.Length.Max, seed.At(3));
            leaves[cell] = Shape(outline, veins, raster, length);
        }

        context.ThrowIfCancelled();
        Dilate(maps);
        return new LeafBundle(size, cells, maps.Albedo, maps.Back, maps.Normal, maps.Height, maps.Thickness, maps.Transmittance, maps.Roughness, leaves);
    }

    // The leaf's outline and veins in atlas coordinates, and its measurements.
    private static LeafShape Shape(LeafOutline outline, LeafVenation veins, LeafRaster raster, double length)
    {
        // Every fourth point of the outline, closed by repeating the first.
        var outlinePoints = outline.Contour;
        var contour = new List<double2>(outlinePoints.Length / 4 + 2);
        for (var k = 0; k < outlinePoints.Length; k++)
        {
            if (k % 4 == 0 || k == outlinePoints.Length - 1 || outlinePoints[k].X == 0)
            {
                contour.Add(raster.ToAtlas(outlinePoints[k].X, outlinePoints[k].Y));
            }
        }

        contour.Add(contour[0]);

        var count = veins.Count;
        var points = new double2[count];
        var parent = new int[count];
        var order = new byte[count];
        var radius = new double[count];
        var scale = raster.ToAtlas(0, 1).Y - raster.ToAtlas(0, 0).Y;
        for (var i = 0; i < count; i++)
        {
            points[i] = raster.ToAtlas(veins.X(i), veins.Y(i));
            parent[i] = veins.Parent(i);
            order[i] = veins.Order(i);
            radius[i] = veins.Radius(i) * Math.Abs(scale);
        }

        // A tooth counts when its sinus is at least 1% of the half-width deep.
        var least = 0.01 * outline.HalfWidth;
        var teeth = 0.5 * (outline.Teeth(true, least) + outline.Teeth(false, least));
        return new LeafShape(
            [.. contour], new LeafVeins(points, parent, order, radius, [.. veins.Joins]), raster.MetresPerUnit(length), length,
            outline.Width() * length, outline.Petiole * length, veins.SecondaryPairs, teeth);
    }

    // Gives the texels outside every leaf the mean colour of their covered neighbours, pass by pass, as far as a gutter,
    // and the rest the mean covered colour, as MaterialGenerator's cut-outs do.
    private static void Dilate(LeafMaps maps)
    {
        var size = maps.Size;
        var texels = size * size;
        var filled = new bool[texels];
        for (var t = 0; t < texels; t++)
        {
            filled[t] = maps.Albedo[(t * 4) + 3] > 0;
        }

        var next = (bool[])filled.Clone();
        var passes = Math.Max(2, size / 64);
        Span<int> around = stackalloc int[4];
        for (var pass = 0; pass < passes; pass++)
        {
            var changed = false;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var t = (y * size) + x;
                    if (filled[t])
                    {
                        continue;
                    }

                    var count = 0;
                    around[0] = (y * size) + ((x + size - 1) % size);
                    around[1] = (y * size) + ((x + 1) % size);
                    around[2] = (((y + size - 1) % size) * size) + x;
                    around[3] = (((y + 1) % size) * size) + x;
                    foreach (var o in around)
                    {
                        count += filled[o] ? 1 : 0;
                    }

                    if (count == 0)
                    {
                        continue;
                    }

                    Average(maps.Albedo, 4, 3, t, around, filled, count);
                    Average(maps.Back, 3, 3, t, around, filled, count);
                    Average(maps.Transmittance, 3, 3, t, around, filled, count);
                    Average(maps.Roughness, 2, 2, t, around, filled, count);
                    next[t] = true;
                    changed = true;
                }
            }

            next.CopyTo(filled, 0);
            if (!changed)
            {
                break;
            }
        }

        Fill(maps.Albedo, 4, 3, filled);
        Fill(maps.Back, 3, 3, filled);
        Fill(maps.Transmittance, 3, 3, filled);
        Fill(maps.Roughness, 2, 2, filled);
    }

    // The mean of the filled texels, for every texel still empty.
    private static void Fill(float[] map, int stride, int channels, bool[] filled)
    {
        Span<double> mean = stackalloc double[4];
        mean.Clear();
        var count = 0;
        for (var t = 0; t < filled.Length; t++)
        {
            if (filled[t])
            {
                count++;
                for (var c = 0; c < channels; c++)
                {
                    mean[c] += map[(t * stride) + c];
                }
            }
        }

        if (count == 0)
        {
            return;
        }

        for (var t = 0; t < filled.Length; t++)
        {
            if (!filled[t])
            {
                for (var c = 0; c < channels; c++)
                {
                    map[(t * stride) + c] = (float)(mean[c] / count);
                }
            }
        }
    }

    private static void Average(float[] map, int stride, int channels, int texel, ReadOnlySpan<int> around, bool[] filled, int count)
    {
        for (var c = 0; c < channels; c++)
        {
            var sum = 0.0;
            foreach (var o in around)
            {
                if (filled[o])
                {
                    sum += map[(o * stride) + c];
                }
            }

            map[(texel * stride) + c] = (float)(sum / count);
        }
    }

    /// <summary>Refuses a Recipe out of range, naming the field.</summary>
    internal static void Check(in LeafRecipe r)
    {
        if (r.Cells is not (1 or 2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Cells, "Cells is the leaves along a side of the atlas: 1, 2 or 4.");
        }

        if (r.Size is < 16 or > 4096 || (r.Size & (r.Size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Size, "Size is the texels along a side, a power of two from 16 to 4096, such as 512.");
        }


        if (r.Size / r.Cells < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Size, "Each cell needs at least 16 texels: raise Size or lower Cells.");
        }

        Range(r.Length.Min, 0.001, 1, nameof(LeafRecipe.Length));
        Range(r.Length.Max, r.Length.Min, 1, nameof(LeafRecipe.Length));
        Range(r.Aspect.Min, 1, 30, nameof(LeafRecipe.Aspect));
        Range(r.Aspect.Max, r.Aspect.Min, 30, nameof(LeafRecipe.Aspect));
        Range(r.WidestAt, 0.15, 0.85, nameof(LeafRecipe.WidestAt));
        Range(r.BaseRoundness, 0.5, 8, nameof(LeafRecipe.BaseRoundness));
        Range(r.TipShoulder, 0.5, 8, nameof(LeafRecipe.TipShoulder));
        Range(r.TipAcumen, 0.5, 4, nameof(LeafRecipe.TipAcumen));
        Range(r.TipPoint, 0, 4, nameof(LeafRecipe.TipPoint));
        Range(r.Petiole.Min, 0, 2, nameof(LeafRecipe.Petiole));
        Range(r.Petiole.Max, r.Petiole.Min, 2, nameof(LeafRecipe.Petiole));
        Range(r.Asymmetry, 0, 0.2, nameof(LeafRecipe.Asymmetry));
        Range(r.SecondaryPairs.Min, 0, 16, nameof(LeafRecipe.SecondaryPairs));
        Range(r.SecondaryPairs.Max, r.SecondaryPairs.Min, 16, nameof(LeafRecipe.SecondaryPairs));
        Range(r.SecondaryAngle, 0.2, 1.4, nameof(LeafRecipe.SecondaryAngle));
        Range(r.SecondaryArch, 0, 2, nameof(LeafRecipe.SecondaryArch));
        Range(r.Tertiaries, 0, 12, nameof(LeafRecipe.Tertiaries));
        Range(r.VeinletSpacing, 0.005, 0.1, nameof(LeafRecipe.VeinletSpacing));
        Range(r.ToothDepth, 0, 0.3, nameof(LeafRecipe.ToothDepth));
        Range(r.MinorTeeth, 0, 4, nameof(LeafRecipe.MinorTeeth));
        Range(r.MinorDepth, 0, 1, nameof(LeafRecipe.MinorDepth));
        Range(r.LobeDepth, 0, 0.8, nameof(LeafRecipe.LobeDepth));
        Range(r.Undulation, 0, 0.1, nameof(LeafRecipe.Undulation));
        Range(r.VeinRelief, 0, 2, nameof(LeafRecipe.VeinRelief));
        foreach (var colour in (ReadOnlySpan<double3>)[r.Front, r.Back, r.Vein, r.Stalk, r.Transmittance])
        {
            Range(Math.Min(colour.X, Math.Min(colour.Y, colour.Z)), 0, 1, "a colour");
            Range(Math.Max(colour.X, Math.Max(colour.Y, colour.Z)), 0, 1, "a colour");
        }

        if (!Enum.IsDefined(r.Secondaries) || !Enum.IsDefined(r.Veinlets))
        {
            throw new ArgumentOutOfRangeException(nameof(r), "Secondaries and Veinlets must be one of their enums' values.");
        }

        Range(r.FrontRoughness, 0, 1, nameof(LeafRecipe.FrontRoughness));
        Range(r.BackRoughness, 0, 1, nameof(LeafRecipe.BackRoughness));
        Range(r.Variation, 0, 0.3, nameof(LeafRecipe.Variation));
        Range(r.Age, 0, 1, nameof(LeafRecipe.Age));
        Range(r.Blemishes, 0, 8, nameof(LeafRecipe.Blemishes));
        Range(r.Holes, 0, 1, nameof(LeafRecipe.Holes));
    }

    private static void Range(double value, double min, double max, string name)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be from {min} to {max}.");
        }
    }
}
