using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview;

/// <summary>A Generator as the tool runs it: reads its Recipe file, makes the Recipe for a Seed, and presents the output.</summary>
internal abstract class PreviewGenerator
{
    /// <summary>The Generator's <see cref="Generator{TRecipe,TOutput}.Id"/>: the name on the command line.</summary>
    public abstract string Id { get; }

    /// <summary>The Generator's Version, which the lock file records.</summary>
    public abstract int Version { get; }

    /// <summary>The Generator's Look Revision, which the lock file records beside its pictures (ADR 0029).</summary>
    public virtual int LookRevision => 0;

    /// <summary>
    /// True for a Generator whose output is all Gameplay Output, such as terrain: its pictures must match the lock
    /// exactly, with no Drift Bound (ADR 0029).
    /// </summary>
    public virtual bool ExactPictures => false;

    /// <summary>One line for <c>--list</c>: what it makes and its Recipe file's fields.</summary>
    public abstract string Summary { get; }

    /// <summary>Reads a Recipe file.</summary>
    /// <exception cref="RecipeException">The file does not parse or a field is out of range.</exception>
    public abstract PreviewRecipe Parse(ReadOnlySpan<byte> json);
}

/// <summary>A parsed Recipe file, without its Seed: the Seed comes from the command line.</summary>
internal abstract class PreviewRecipe
{
    /// <summary>
    /// The Generator key of the Recipe at <paramref name="seed"/>: equal keys mean equal output. It covers the Look
    /// Revision of every Generator the picture draws with, so a look change elsewhere, such as a tree's leaf atlas,
    /// shows as a new key (<see cref="WithLookRevision"/>).
    /// </summary>
    public abstract UInt128 Key(ulong seed);

    /// <summary>Runs the Generator at <paramref name="seed"/>.</summary>
    /// <exception cref="ArgumentException">The Generator rejected the Recipe; a Detail Level over its budget names <c>levels</c>.</exception>
    /// <exception cref="InvalidOperationException">The Generator failed.</exception>
    public abstract PreviewOutput Generate(ulong seed, GenScratch scratch);

    /// <summary>
    /// Folds the Look Revision of a Generator a picture also draws with into <paramref name="key"/>. A Look Revision of
    /// 0 adds nothing, as in the Generator key, so keys recorded before it was folded in still hold.
    /// </summary>
    protected static UInt128 WithLookRevision(UInt128 key, int lookRevision)
    {
        if (lookRevision == 0)
        {
            return key;
        }

        var writer = new RecipeWriter(stackalloc byte[64]);
        try
        {
            writer.Write(key);
            writer.Write("#look");
            writer.Write(lookRevision);
            return writer.Hash();
        }
        finally
        {
            writer.Dispose();
        }
    }
}

/// <summary>What one Seed produced: an image or a mesh, a hash of the Generator's exact output, and its metrics.</summary>
internal sealed class PreviewOutput
{
    /// <summary>An image Generator's picture, such as a material's maps.</summary>
    public RgbaImage? Image { get; init; }

    private readonly MeshBundle? _mesh;
    private readonly Lazy<MeshBundle>? _painted;

    /// <summary>A mesh Generator's Detail Levels as drawn and written to a GLB: their vertex colours are colours.</summary>
    public MeshBundle? Mesh
    {
        get => _mesh ?? _painted?.Value;
        init => _mesh = value;
    }

    /// <summary>
    /// Makes <see cref="Mesh"/> when it is first drawn, for a Generator whose vertex colours are data, such as the Wind
    /// Word or a rock's masks (<see cref="Generators.MeshPaint"/>); it is not timed with the Generator.
    /// </summary>
    public Func<MeshBundle> Painted
    {
        init => _painted = new Lazy<MeshBundle>(value);
    }

    /// <summary>A mesh's material, embedded in its GLB.</summary>
    public MaterialBundle? Material { get; init; }

    /// <summary>An alpha-tested slot the mesh's pictures cut out, such as a tree's leaf clusters.</summary>
    public Cutout? Cutout { get; init; }

    /// <summary>The content hash of the Generator's own output, before any picture is drawn.</summary>
    public required string Hash { get; init; }

    /// <summary>Exact counts and sizes, by name; never timings.</summary>
    public required IReadOnlyList<Metric> Metrics { get; init; }
}

/// <summary>One exact number about an output, such as <c>triangles.0</c>.</summary>
internal readonly record struct Metric(string Name, double Value);

/// <summary>A Recipe file that does not parse, or a field out of range: exit code 4.</summary>
internal sealed class RecipeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The common shape of an adapter: a source-generated Recipe file type and a Generator.</summary>
/// <typeparam name="TFile">The Recipe file's JSON shape, source-generated.</typeparam>
internal abstract class PreviewGenerator<TFile> : PreviewGenerator
    where TFile : class
{
    protected abstract JsonTypeInfo<TFile> FileType { get; }

    public sealed override PreviewRecipe Parse(ReadOnlySpan<byte> json)
    {
        TFile? file;
        try
        {
            file = JsonSerializer.Deserialize(json, FileType);
        }
        catch (JsonException exception)
        {
            throw new RecipeException($"The Recipe file is not a valid '{Id}' Recipe: {exception.Message}", exception);
        }

        var recipe = Prepare(file ?? throw new RecipeException($"The Recipe file is empty; a '{Id}' Recipe is a JSON object."));
        recipe.Key(0); // a field the Recipe cannot write shows up now, as a Recipe error
        return recipe;
    }

    /// <summary>Checks the fields and makes the Recipe.</summary>
    /// <exception cref="RecipeException">A field is missing or out of range.</exception>
    protected abstract PreviewRecipe Prepare(TFile file);
}
