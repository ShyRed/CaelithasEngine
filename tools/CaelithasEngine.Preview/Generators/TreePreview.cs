using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using System.Collections.Concurrent;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A tree's Recipe file: one of the sample's species, optionally low-poly or grown in a stand.</summary>
/// <param name="Species">broadleaf, conifer or birch.</param>
/// <param name="LowPoly">The low-poly variant: budgets one level down, flat-shaded.</param>
/// <param name="StandShade">The Recipe's <see cref="TreeRecipe.StandShade"/>: 0 in the open, 1 in a closed stand.</param>
internal sealed record TreeFile(string Species = "broadleaf", bool LowPoly = false, float StandShade = 0);

/// <summary>
/// <see cref="TreeGenerator"/> in the tool: turntables, GLBs and sheets, bark brown and leaves green, lighter where they
/// sway, each leaf card cut out by its leaf atlas's alpha at 128 texels, as the renderer cuts it at a distance.
/// </summary>
internal sealed class TreePreview : PreviewGenerator<TreeFile>
{
    private static readonly TreeGenerator Generator = new();
    private static readonly JsonTypeInfo<TreeFile> File = new TreeFileJson(PreviewJson.RecipeOptions()).TreeFile;
    private static readonly MaterialGenerator Atlas = new();
    private static readonly ConcurrentDictionary<UInt128, Lazy<Cutout>> Cutouts = new();
    private const int CutoutSize = 128;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a tree of one of the sample's species: {"species": "broadleaf|conifer|birch", "lowPoly": false, "standShade": 0}""";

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
        // The cut-out comes from the Material Generator, so its Look Revision is part of the picture's key.
        public override UInt128 Key(ulong seed) => WithLookRevision(Generator.Key(For(seed)), Atlas.LookRevision);

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var recipe = For(seed);
            var mesh = Generator.Generate(recipe, new GenContext(scratch)).Mesh;
            return MeshPaint.Output(mesh, () => Paint(mesh), Leaves(recipe.Leaves));
        }

        // The leaf atlas's alpha, made once per leaf Recipe: species share it across Seeds.
        private static Cutout Leaves(MaterialRecipe leaves)
        {
            var small = leaves with { Size = CutoutSize };
            return Cutouts.GetOrAdd(Atlas.Key(small), _ => new Lazy<Cutout>(() =>
            {
                var maps = Atlas.Generate(small, new GenContext(new GenScratch(1 << 20)));
                var mask = new bool[CutoutSize * CutoutSize];
                for (var t = 0; t < mask.Length; t++)
                {
                    mask[t] = maps.Albedo[(t * 4) + 3] > 0.5f;
                }

                return new Cutout(TreeGenerator.LeafSlot, CutoutSize, mask);
            })).Value;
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
            recipe = recipe with { StandShade = file.StandShade };
            return file.LowPoly ? recipe with { Details = recipe.Details with { LowPoly = true } } : recipe;
        }
    }
}

[JsonSerializable(typeof(TreeFile))]
internal sealed partial class TreeFileJson : JsonSerializerContext
{
}
