using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A piece of wood's Recipe file.</summary>
/// <param name="Length">Metres.</param>
/// <param name="Thickness">Metres.</param>
/// <param name="Split">Into how many wedges its trunk was split.</param>
/// <param name="From">The end at -X.</param>
/// <param name="To">The end at +X.</param>
/// <param name="Burnt">How much of it is charred, 0 to 1.</param>
/// <param name="BurntFrom">Where along it the fire is, 0 to 1.</param>
/// <param name="Crook">How far it bends, as a share of its length.</param>
internal sealed record WoodFile(
    double Length = 0.5, double Thickness = 0.12, int Split = 1, WoodEnd From = WoodEnd.Sawn, WoodEnd To = WoodEnd.Sawn, double Burnt = 0, double BurntFrom = 0, double Crook = 0.015);

/// <summary><see cref="WoodGenerator"/> in the tool: bark, split wood, sawn wood and char in plain colours, times the scorching.</summary>
internal sealed class WoodPreview : PreviewGenerator<WoodFile>
{
    private static readonly WoodGenerator Generator = new();
    private static readonly JsonTypeInfo<WoodFile> File = new WoodFileJson(PreviewJson.RecipeOptions()).WoodFile;

    // Linear RGB, by WoodMaterials' order.
    private static readonly (uint R, uint G, uint B)[] Colours = [(38, 32, 26), (150, 95, 42), (175, 122, 66), (5, 5, 5)];

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a log, post or stick: {"length": 0.5, "thickness": 0.12, "split": 1, "from": "sawn|chopped|broken", "to": "sawn", "burnt": 0, "burntFrom": 0, "crook": 0.015}""";

    protected override JsonTypeInfo<WoodFile> FileType => File;

    protected override PreviewRecipe Prepare(WoodFile file)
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

    private sealed class Recipe(WoodFile file) : PreviewRecipe
    {
        public static WoodRecipe For(WoodFile file, ulong seed) => new(Seed.From(seed))
        {
            Length = file.Length, Thickness = file.Thickness, Split = file.Split, From = file.From, To = file.To, Burnt = file.Burnt, BurntFrom = file.BurntFrom, Crook = file.Crook,
        };

        public override UInt128 Key(ulong seed) => Generator.Key(For(file, seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(file, seed), new GenContext(scratch));
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, (slot, vertex) => Paint(Colours[slot], vertex.Color), _ => false));
        }

        private static uint Paint((uint R, uint G, uint B) colour, uint by) =>
            (colour.R * (by & 0xFF) / 255) | ((colour.G * ((by >> 8) & 0xFF) / 255) << 8) | ((colour.B * ((by >> 16) & 0xFF) / 255) << 16) | 0xFF00_0000u;
    }
}

[JsonSerializable(typeof(WoodFile))]
internal sealed partial class WoodFileJson : JsonSerializerContext
{
}
