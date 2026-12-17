using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>A material's float maps, tileable, linear, row by row from the top: the CPU result whose hash is exact.</summary>
/// <param name="Size">Texels along each side.</param>
/// <param name="Albedo">Linear RGB and coverage alpha (1 when opaque), 4 floats per texel. Where alpha is 0 the colour
/// is dilated from the nearest covered texels, so mips do not bleed.</param>
/// <param name="Normal">The tangent-space normal's X and Y (OpenGL style, +Y up), 2 floats per texel; Z is rebuilt.</param>
/// <param name="Height">Height for parallax, 0 to 1, 1 float per texel.</param>
/// <param name="OcclusionRoughnessMetallic">Ambient occlusion, roughness and metalness, 0 to 1, 3 floats per texel, in
/// glTF's ORM order.</param>
/// <param name="HasAlpha">Whether the albedo's alpha is coverage for an alpha-tested cut-out.</param>
[VisualOutput]
public sealed record MaterialBundle(int Size, float[] Albedo, float[] Normal, float[] Height, float[] OcclusionRoughnessMetallic, bool HasAlpha);

/// <summary>
/// The material Generator: runs a <see cref="MaterialRecipe"/>'s texture graph on the CPU and packs its outputs into a
/// <see cref="MaterialBundle"/> of four tileable float maps.
/// </summary>
/// <remarks>
/// <para>
/// The CPU is authoritative: golden hashes and cache keys cover these float maps (ADR 0006). Block compression is a
/// separate step on top, <see cref="MaterialTextureGenerator"/>. Values are clamped to [0, 1], normals renormalised.
/// </para>
/// <para>
/// A cut-out's colour is dilated into its transparent texels: <c>max(2, size / 64)</c> passes each give an uncovered
/// texel the mean of its covered neighbours, and the rest get the mean covered colour. Cost grows with
/// <c>size²</c> times the nodes; the Bench measures it. Tiles come from the shared array pool; the bundle's arrays are
/// its own (about 40 bytes a texel).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var maps = new MaterialGenerator().Generate(MaterialRecipe.From(MaterialTemplate.Rock, Seed.From(9), 512), context);
/// </code>
/// </example>
[Deterministic]
public sealed class MaterialGenerator : Generator<MaterialRecipe, MaterialBundle>
{
    /// <summary><see cref="Version"/> as a constant, which <see cref="MaterialTextureGenerator.Version"/> is built from.</summary>
    internal const int CurrentVersion = 1;

    /// <summary><see cref="LookRevision"/> as a constant, which <see cref="MaterialTextureGenerator.LookRevision"/> adds.</summary>
    internal const int CurrentLookRevision = 0;

    /// <inheritdoc/>
    public override string Id => "material";

    /// <inheritdoc/>
    public override int Version => CurrentVersion;

    /// <inheritdoc/>
    public override int LookRevision => CurrentLookRevision;

    /// <inheritdoc/>
    public override MaterialBundle Generate(in MaterialRecipe recipe, in GenContext context) => Generate(recipe, context, 0, 0);

    /// <summary>The maps with the tile starting <paramref name="originX"/> and <paramref name="originY"/> texels in:
    /// for a graph that tiles, the maps rolled by that much.</summary>
    internal MaterialBundle Generate(in MaterialRecipe recipe, in GenContext context, int originX, int originY)
    {
        ArgumentNullException.ThrowIfNull(recipe.Graph, nameof(recipe));
        var size = recipe.Size;
        if (size is < 4 or > 4096 || (size & (size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), size, "Size is the texels along a side, a power of two from 4 to 4096, such as 1024 or 256.");
        }

        var texels = size * size;
        var outputs = recipe.Graph.Outputs;
        using var run = TextureGraphRunner.Run(recipe.Graph, size, recipe.Seed, context, originX, originY);

        var albedo = new float[texels * 4];
        var colour = run.Tile(outputs.Albedo);
        var alpha = outputs.Alpha is { } a ? run.Tile(a) : default;
        for (var t = 0; t < texels; t++)
        {
            albedo[t * 4] = Clamp01(colour[t * 3]);
            albedo[(t * 4) + 1] = Clamp01(colour[(t * 3) + 1]);
            albedo[(t * 4) + 2] = Clamp01(colour[(t * 3) + 2]);
            albedo[(t * 4) + 3] = outputs.Alpha is null ? 1f : Clamp01(alpha[t]);
        }

        if (outputs.Alpha is not null)
        {
            context.ThrowIfCancelled();
            Dilate(albedo, size);
        }

        var normal = new float[texels * 2];
        var n = run.Tile(outputs.Normal);
        for (var t = 0; t < texels; t++)
        {
            double x = n[t * 3], y = n[(t * 3) + 1], z = n[(t * 3) + 2];
            var length = Math.Sqrt((x * x) + (y * y) + (z * z));
            if (length > 1e-12)
            {
                normal[t * 2] = (float)(x / length);
                normal[(t * 2) + 1] = (float)(y / length);
            }
        }

        var height = new float[texels];
        var h = run.Tile(outputs.Height);
        for (var t = 0; t < texels; t++)
        {
            height[t] = Clamp01(h[t]);
        }

        var orm = new float[texels * 3];
        var occlusion = run.Tile(outputs.Occlusion);
        var roughness = run.Tile(outputs.Roughness);
        var metallic = run.Tile(outputs.Metallic);
        for (var t = 0; t < texels; t++)
        {
            orm[t * 3] = Clamp01(occlusion[t]);
            orm[(t * 3) + 1] = Clamp01(roughness[t]);
            orm[(t * 3) + 2] = Clamp01(metallic[t]);
        }

        return new MaterialBundle(size, albedo, normal, height, orm, outputs.Alpha is not null);
    }

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    // Gives transparent texels the colour of the covered texels nearest them (wrapped), then the mean covered colour.
    private static void Dilate(float[] albedo, int size)
    {
        var texels = size * size;
        var filled = new bool[texels];
        var covered = 0;
        double r = 0, g = 0, b = 0;
        for (var t = 0; t < texels; t++)
        {
            if (albedo[(t * 4) + 3] > 0f)
            {
                filled[t] = true;
                covered++;
                r += albedo[t * 4];
                g += albedo[(t * 4) + 1];
                b += albedo[(t * 4) + 2];
            }
        }

        if (covered == 0 || covered == texels)
        {
            return;
        }

        var next = (bool[])filled.Clone();
        var passes = Math.Max(2, size / 64);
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

                    double sr = 0, sg = 0, sb = 0;
                    var count = 0;
                    foreach (var o in (ReadOnlySpan<int>)[
                        (y * size) + ((x + size - 1) % size), (y * size) + ((x + 1) % size),
                        (((y + size - 1) % size) * size) + x, (((y + 1) % size) * size) + x])
                    {
                        if (filled[o])
                        {
                            sr += albedo[o * 4];
                            sg += albedo[(o * 4) + 1];
                            sb += albedo[(o * 4) + 2];
                            count++;
                        }
                    }

                    if (count > 0)
                    {
                        albedo[t * 4] = (float)(sr / count);
                        albedo[(t * 4) + 1] = (float)(sg / count);
                        albedo[(t * 4) + 2] = (float)(sb / count);
                        next[t] = true;
                        changed = true;
                    }
                }
            }

            next.CopyTo(filled, 0);
            if (!changed)
            {
                break;
            }
        }

        for (var t = 0; t < texels; t++)
        {
            if (!filled[t])
            {
                albedo[t * 4] = (float)(r / covered);
                albedo[(t * 4) + 1] = (float)(g / covered);
                albedo[(t * 4) + 2] = (float)(b / covered);
            }
        }
    }
}
