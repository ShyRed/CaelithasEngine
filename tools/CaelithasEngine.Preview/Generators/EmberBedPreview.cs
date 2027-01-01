using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasEngine.Preview.Generators;

/// <summary>An ember bed's Recipe file.</summary>
/// <param name="Width">Metres.</param>
/// <param name="Height">The ash's in the middle, metres.</param>
/// <param name="Coals">How many.</param>
/// <param name="Core">How far out they lie, as a share of the width.</param>
/// <param name="CoalSize">How thick on the mean, metres.</param>
/// <param name="Ash">How much lies on the coals, 0 to 1.</param>
/// <param name="Ragged">How ragged the rim is, 0 to 1.</param>
internal sealed record EmberBedFile(double Width = 1.1, double Height = 0.05, int Coals = 70, double Core = 0.55, double CoalSize = 0.045, double Ash = 0.5, double Ragged = 0.8);

/// <summary><see cref="EmberBedGenerator"/> in the tool: ash, coals and glow in plain colours.</summary>
internal sealed class EmberBedPreview : PreviewGenerator<EmberBedFile>
{
    private static readonly EmberBedGenerator Generator = new();
    private static readonly JsonTypeInfo<EmberBedFile> File = new EmberBedFileJson(PreviewJson.RecipeOptions()).EmberBedFile;

    // Linear RGB, by EmberBedMaterials' order.
    private static readonly (uint R, uint G, uint B)[] Colours = [(92, 89, 85), (5, 5, 5), (50, 48, 46), (230, 40, 4)];

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """what lies under a fire: {"width": 1.1, "height": 0.05, "coals": 70, "core": 0.55, "coalSize": 0.045, "ash": 0.5, "ragged": 0.8}""";

    protected override JsonTypeInfo<EmberBedFile> FileType => File;

    protected override PreviewRecipe Prepare(EmberBedFile file)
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

    private sealed class Recipe(EmberBedFile file) : PreviewRecipe
    {
        public static EmberBedRecipe For(EmberBedFile file, ulong seed) => new(Seed.From(seed))
        {
            Width = file.Width, Height = file.Height, Coals = file.Coals, Core = file.Core, CoalSize = file.CoalSize, Ash = file.Ash, Ragged = file.Ragged,
        };

        public override UInt128 Key(ulong seed) => Generator.Key(For(file, seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(file, seed), new GenContext(scratch));
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, (slot, vertex) => WoodPreview.Paint(Colours[slot], vertex.Color), _ => false));
        }
    }
}

[JsonSerializable(typeof(EmberBedFile))]
internal sealed partial class EmberBedFileJson : JsonSerializerContext
{
}
