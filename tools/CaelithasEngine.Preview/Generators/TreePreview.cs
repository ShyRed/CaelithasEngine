using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A tree's Recipe file: one of the sample's species, optionally low-poly.</summary>
/// <param name="Species">broadleaf, conifer or birch.</param>
/// <param name="LowPoly">The low-poly variant: budgets one level down, flat-shaded.</param>
internal sealed record TreeFile(string Species = "broadleaf", bool LowPoly = false);

/// <summary><see cref="TreeGenerator"/> in the tool: turntables, GLBs and sheets, bark brown and leaves green, lighter where they sway.</summary>
internal sealed class TreePreview : PreviewGenerator<TreeFile>
{
    private static readonly TreeGenerator Generator = new();
    private static readonly JsonTypeInfo<TreeFile> File = new TreeFileJson(PreviewJson.RecipeOptions()).TreeFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override string Summary => """a tree of one of the sample's species: {"species": "broadleaf|conifer|birch", "lowPoly": false}""";

    protected override JsonTypeInfo<TreeFile> FileType => File;

    protected override PreviewRecipe Prepare(TreeFile file) => file.Species switch
    {
        "broadleaf" or "conifer" or "birch" => new Recipe(file),
        _ => throw new RecipeException($"'{file.Species}' is not a tree species: use broadleaf, conifer or birch."),
    };

    /// <summary>Bark brown and leaves green, each shaded by its sway; leaves seen from both sides.</summary>
    public static MeshBundle Paint(MeshBundle mesh) => MeshPaint.Repaint(
        mesh,
        (slot, vertex) => MeshPaint.Swaying(slot == TreeGenerator.LeafSlot ? MeshPaint.Leaf : MeshPaint.Bark, vertex.Color),
        slot => slot == TreeGenerator.LeafSlot);

    private sealed class Recipe(TreeFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(seed), new GenContext(scratch)).Mesh;
            return MeshPaint.Output(mesh, () => Paint(mesh));
        }

        private TreeRecipe For(ulong seed)
        {
            var s = Seed.From(seed);
            var recipe = file.Species switch
            {
                "conifer" => TreeSpecies.Conifer(s),
                "birch" => TreeSpecies.Birch(s),
                _ => TreeSpecies.Broadleaf(s),
            };
            return file.LowPoly ? recipe with { Details = recipe.Details with { LowPoly = true } } : recipe;
        }
    }
}

[JsonSerializable(typeof(TreeFile))]
internal sealed partial class TreeFileJson : JsonSerializerContext
{
}
