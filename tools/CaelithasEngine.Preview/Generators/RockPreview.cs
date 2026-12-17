using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A rock's Recipe file: a Shape Class with its defaults, optionally low-poly.</summary>
/// <param name="Shape">boulder, slab, pebble or cliff-chunk.</param>
/// <param name="LowPoly">The low-poly variant: budgets one level down, flat-shaded.</param>
internal sealed record RockFile(string Shape = "boulder", bool LowPoly = false);

/// <summary><see cref="RockGenerator"/> in the tool: its masks painted as stone, moss where it faces up, cavities and strata.</summary>
internal sealed class RockPreview : PreviewGenerator<RockFile>
{
    private static readonly RockGenerator Generator = new();
    private static readonly JsonTypeInfo<RockFile> File = new RockFileJson(PreviewJson.RecipeOptions()).RockFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a rock of one Shape Class: {"shape": "boulder|slab|pebble|cliff-chunk", "lowPoly": false}""";

    protected override JsonTypeInfo<RockFile> FileType => File;

    protected override PreviewRecipe Prepare(RockFile file) => file.Shape switch
    {
        "boulder" or "slab" or "pebble" or "cliff-chunk" => new Recipe(file),
        _ => throw new RecipeException($"'{file.Shape}' is not a rock Shape Class: use boulder, slab, pebble or cliff-chunk."),
    };

    private sealed class Recipe(RockFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(seed), new GenContext(scratch));
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, (_, vertex) => MeshPaint.Rock(vertex.Color), _ => false));
        }

        private RockRecipe For(ulong seed)
        {
            var shape = file.Shape switch
            {
                "slab" => RockShape.Slab,
                "pebble" => RockShape.Pebble,
                "cliff-chunk" => RockShape.CliffChunk,
                _ => RockShape.Boulder,
            };
            var recipe = RockRecipe.From(shape, Seed.From(seed));
            return file.LowPoly ? recipe with { Details = recipe.Details with { LowPoly = true } } : recipe;
        }
    }
}

[JsonSerializable(typeof(RockFile))]
internal sealed partial class RockFileJson : JsonSerializerContext
{
}
