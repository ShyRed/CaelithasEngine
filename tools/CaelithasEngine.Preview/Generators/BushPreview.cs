using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A bush's Recipe file: the sample's shrub, with its height, stems and spread open to change.</summary>
/// <param name="Height">In metres, 0.1 to 10.</param>
/// <param name="Stems">Stems from the root, 2 to 32.</param>
/// <param name="Spread">The crown's radius over the height, 0.1 to 2.</param>
/// <param name="LowPoly">The low-poly variant: budgets one level down, flat-shaded.</param>
internal sealed record BushFile(double Height = 1.4, int Stems = 7, double Spread = 0.5, bool LowPoly = false);

/// <summary><see cref="BushGenerator"/> in the tool, painted as trees are.</summary>
internal sealed class BushPreview : PreviewGenerator<BushFile>
{
    private static readonly BushGenerator Generator = new();
    private static readonly JsonTypeInfo<BushFile> File = new BushFileJson(PreviewJson.RecipeOptions()).BushFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a bush grown on the tree code: {"height": 1.4, "stems": 7, "spread": 0.5, "lowPoly": false}""";

    protected override JsonTypeInfo<BushFile> FileType => File;

    protected override PreviewRecipe Prepare(BushFile file)
    {
        if (file.Height is < 0.1 or > 10 || file.Stems is < 2 or > 32 || file.Spread is < 0.1 or > 2 || double.IsNaN(file.Height) || double.IsNaN(file.Spread))
        {
            throw new RecipeException(string.Create(CultureInfo.InvariantCulture,
                $"A bush is 0.1 to 10 m tall with 2 to 32 stems and a spread of 0.1 to 2, not {file.Height}, {file.Stems} and {file.Spread}."));
        }

        return new Recipe(file);
    }

    private sealed class Recipe(BushFile file) : PreviewRecipe
    {
        public static BushRecipe For(BushFile file, ulong seed)
        {
            var recipe = BushSpecies.Shrub(Seed.From(seed)) with { Height = (float)file.Height, Stems = file.Stems, Spread = (float)file.Spread };
            return file.LowPoly ? recipe with { Details = recipe.Details with { LowPoly = true } } : recipe;
        }

        public override UInt128 Key(ulong seed) => Generator.Key(For(file, seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(file, seed), new GenContext(scratch)).Mesh;
            return MeshPaint.Output(mesh, () => TreePreview.Paint(mesh));
        }
    }
}

[JsonSerializable(typeof(BushFile))]
internal sealed partial class BushFileJson : JsonSerializerContext
{
}
