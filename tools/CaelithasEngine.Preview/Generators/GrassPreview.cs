using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A grass clump's Recipe file: one of the sample's kinds.</summary>
/// <param name="Species">meadow, flowers or ground-cover.</param>
internal sealed record GrassFile(string Species = "meadow");

/// <summary><see cref="GrassGenerator"/> in the tool: blades green, lighter towards the tip, petals yellow, both from both sides.</summary>
internal sealed class GrassPreview : PreviewGenerator<GrassFile>
{
    private static readonly GrassGenerator Generator = new();
    private static readonly JsonTypeInfo<GrassFile> File = new GrassFileJson(PreviewJson.RecipeOptions()).GrassFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a clump of grass, flowers or ground cover: {"species": "meadow|flowers|ground-cover"}""";

    protected override JsonTypeInfo<GrassFile> FileType => File;

    protected override PreviewRecipe Prepare(GrassFile file) => file.Species switch
    {
        "meadow" or "flowers" or "ground-cover" => new Recipe(file),
        _ => throw new RecipeException($"'{file.Species}' is not a grass species: use meadow, flowers or ground-cover."),
    };

    private sealed class Recipe(GrassFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(seed), new GenContext(scratch));
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(
                mesh,
                (slot, vertex) => MeshPaint.Swaying(slot == GrassGenerator.HeadSlot ? MeshPaint.Petal : MeshPaint.Blade, vertex.Color),
                _ => true));
        }

        private GrassRecipe For(ulong seed) => file.Species switch
        {
            "flowers" => GrassSpecies.Flowers(Seed.From(seed)),
            "ground-cover" => GrassSpecies.GroundCover(Seed.From(seed)),
            _ => GrassSpecies.Meadow(Seed.From(seed)),
        };
    }
}

[JsonSerializable(typeof(GrassFile))]
internal sealed partial class GrassFileJson : JsonSerializerContext
{
}
