using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>An animal's Recipe file: which of the engine's plans and coats, and the numbers of <see cref="AnimalRecipe"/>.</summary>
/// <param name="Kind">One of <see cref="AnimalPreview.Kinds"/>.</param>
/// <param name="Height">At the shoulder, in metres; 0 for the kind's own.</param>
/// <param name="Girth">How fat, as a factor from 0.7 to 1.4.</param>
/// <param name="Varies">Whether single ones differ, by the Seed.</param>
/// <param name="Fineness">How much finer than usual its mesh is, from 1 to 2.5.</param>
internal sealed record AnimalFile(string Kind = "hind", double Height = 0, double Girth = 1, bool Varies = true, double Fineness = 1);

/// <summary><see cref="AnimalMeshGenerator"/> in the tool.</summary>
internal sealed class AnimalPreview : PreviewGenerator<AnimalFile>
{
    private static readonly AnimalMeshGenerator Generator = new();
    private static readonly JsonTypeInfo<AnimalFile> File = new AnimalFileJson(PreviewJson.RecipeOptions()).AnimalFile;

    /// <summary>The plans and coats it knows by name, each with its usual height.</summary>
    public static IReadOnlyDictionary<string, (AnimalPlan Plan, AnimalCoat Coat, float Height)> Kinds { get; } = new Dictionary<string, (AnimalPlan, AnimalCoat, float)>(StringComparer.Ordinal)
    {
        ["hind"] = (AnimalPlan.RedDeerHind, AnimalCoat.RedDeerSummer, 1.05f),
        ["horse"] = (AnimalPlan.BlackForestHorse, AnimalCoat.ChestnutDarkLegs, 1.5f),
        ["horse, pale legs"] = (AnimalPlan.BlackForestHorse, AnimalCoat.ChestnutPaleLegs, 1.5f),
    };

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """an animal in its coat: {"kind": "horse", "height": 1.5, "girth": 1, "varies": true, "fineness": 1}; kinds are hind, horse, "horse, pale legs" """;

    protected override JsonTypeInfo<AnimalFile> FileType => File;

    protected override PreviewRecipe Prepare(AnimalFile file)
    {
        if (!Kinds.ContainsKey(file.Kind))
        {
            throw new RecipeException($"There is no animal \"{file.Kind}\". These exist: {string.Join("; ", Kinds.Keys)}.");
        }

        return new Recipe(file);
    }

    private sealed class Recipe(AnimalFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            try
            {
                var mesh = Generator.Generate(For(seed), new GenContext(scratch));
                return MeshPaint.Output(mesh, () => mesh);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new RecipeException(exception.Message, exception);
            }
        }

        private AnimalMeshRecipe For(ulong seed)
        {
            var (plan, coat, height) = Kinds[file.Kind];
            var animal = AnimalRecipe.From(plan, file.Height > 0 ? (float)file.Height : height, Seed.From(seed)) with { Girth = (float)file.Girth };
            return new AnimalMeshRecipe(file.Varies ? animal : animal with { Variety = 0, GirthVariety = 0 }, coat) { Fineness = (float)file.Fineness };
        }
    }
}

[JsonSerializable(typeof(AnimalFile))]
internal sealed partial class AnimalFileJson : JsonSerializerContext
{
}
