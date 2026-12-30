using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A banner's Recipe file.</summary>
/// <param name="Pattern">Which of the starting patterns: <c>lined</c>, <c>footed</c>, <c>pointed</c> or <c>pennant</c>.</param>
/// <param name="Folds">How deep its folds are.</param>
/// <param name="Wear">How long it has hung outside, 0 to 1.</param>
internal sealed record BannerFile(string Pattern = "lined", double Folds = 0.055, double Wear = 0.5);

/// <summary><see cref="BannerGenerator"/> in the tool: the starting patterns at rest, before any wind.</summary>
internal sealed class BannerPreview : PreviewGenerator<BannerFile>
{
    private static readonly BannerGenerator Generator = new();
    private static readonly JsonTypeInfo<BannerFile> File = new BannerFileJson(PreviewJson.RecipeOptions()).BannerFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a banner or pennant at rest: {"pattern": "lined|footed|pointed|pennant", "folds": 0.055, "wear": 0.5}""";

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
        public static BannerRecipe For(BannerFile file, ulong seed) => (file.Pattern switch
        {
            "lined" => Banners.Lined(Seed.From(seed)),
            "footed" => Banners.Footed(Seed.From(seed)),
            "pointed" => Banners.Pointed(Seed.From(seed)),
            "pennant" => Banners.Pennant(Seed.From(seed)),
            _ => throw new ArgumentException($"There is no pattern \"{file.Pattern}\"; write \"lined\", \"footed\", \"pointed\" or \"pennant\"."),
        }) with { Folds = file.Folds, Wear = file.Wear };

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
