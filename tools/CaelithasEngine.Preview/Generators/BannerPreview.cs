using System.Numerics;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A banner's Recipe file.</summary>
/// <param name="Edge">Which edge is fixed.</param>
/// <param name="Width">Metres.</param>
/// <param name="Length">Metres.</param>
/// <param name="Taper">How wide it is at its far end.</param>
/// <param name="Tails">How many points it ends in.</param>
/// <param name="TailLength">How far they reach beyond the cloth between them.</param>
/// <param name="Folds">How deep its folds are.</param>
/// <param name="Banded">Whether it has a pale band with waves.</param>
internal sealed record BannerFile(
    BannerEdge Edge = BannerEdge.Top, double Width = 0.95, double Length = 2.3, double Taper = 1, int Tails = 2, double TailLength = 0.2, double Folds = 0.035, bool Banded = true);

/// <summary><see cref="BannerGenerator"/> in the tool: red cloth at rest, before any wind.</summary>
internal sealed class BannerPreview : PreviewGenerator<BannerFile>
{
    private static readonly BannerGenerator Generator = new();
    private static readonly JsonTypeInfo<BannerFile> File = new BannerFileJson(PreviewJson.RecipeOptions()).BannerFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a banner, flag or pennant at rest: {"edge": "top|side", "width": 0.95, "length": 2.3, "taper": 1, "tails": 2, "tailLength": 0.2, "folds": 0.035, "banded": true}""";

    protected override JsonTypeInfo<BannerFile> FileType => File;

    protected override PreviewRecipe Prepare(BannerFile file)
    {
        try
        {
            Recipe.For(file, 0).Validate();
        }
        catch (ArgumentException e)
        {
            throw new RecipeException(e.Message);
        }

        return new Recipe(file);
    }

    private sealed class Recipe(BannerFile file) : PreviewRecipe
    {
        public static BannerRecipe For(BannerFile file, ulong seed) => new(Seed.From(seed))
        {
            Edge = file.Edge, Width = file.Width, Length = file.Length, Taper = file.Taper, Tails = file.Tails, TailLength = file.TailLength, Folds = file.Folds,
            Colour = new Vector3(0.36f, 0.035f, 0.025f), Bands = file.Banded ? [new BannerBand(0.3, 0.42, new Vector3(0.72f, 0.6f, 0.36f), Wave: 0.02)] : [],
        };

        public override UInt128 Key(ulong seed) => Generator.Key(For(file, seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(file, seed), new GenContext(scratch)).Mesh;
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, static (_, vertex) => vertex.Color, static _ => true));
        }
    }
}

[JsonSerializable(typeof(BannerFile))]
internal sealed partial class BannerFileJson : JsonSerializerContext
{
}
