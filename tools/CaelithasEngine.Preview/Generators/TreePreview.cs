using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using System.Collections.Concurrent;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A tree's Recipe file: one of the sample's species, optionally low-poly or in another light.</summary>
/// <param name="Species">broadleaf, conifer or birch.</param>
/// <param name="LowPoly">The low-poly variant: budgets one level down, flat-shaded.</param>
/// <param name="Light">The Recipe's <see cref="TreeRecipe.Light"/>: open, edge or interior.</param>
internal sealed record TreeFile(string Species = "broadleaf", bool LowPoly = false, string Light = "open");

/// <summary>
/// <see cref="TreeGenerator"/> in the tool: turntables, GLBs and sheets, bark brown and leaves green, lighter where they
/// sway, each leaf card cut out by its leaf atlas's alpha at 128 texels, as the renderer cuts it at a distance. Its
/// flora report adds the skeleton's branch statistics by order beside the species' targets (<c>target.*</c>), and Level
/// 0's leaf cards with the leaf area index they carry at the atlas's measured coverage.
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

    public override string Summary => """a tree of one of the sample's species: {"species": "broadleaf|conifer|birch", "lowPoly": false, "light": "open|edge|interior"}""";

    protected override JsonTypeInfo<TreeFile> FileType => File;

    protected override PreviewRecipe Prepare(TreeFile file) => (file.Species, file.Light) switch
    {
        ("broadleaf" or "conifer" or "birch", "open" or "edge" or "interior") => new Recipe(file),
        ("broadleaf" or "conifer" or "birch", _) => throw new RecipeException($"'{file.Light}' is not a tree's light: use open, edge or interior."),
        _ => throw new RecipeException($"'{file.Species}' is not a tree species: use broadleaf, conifer or birch."),
    };

    /// <summary>The skeleton's branch statistics for orders 1 and 2, and the species' targets.</summary>
    public static IReadOnlyList<Metric> Branching(TreeSkeleton skeleton, in TreeRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        var metrics = new List<Metric>();
        var t = recipe.Targets;
        for (var order = 1; order <= 2; order++)
        {
            var b = skeleton.Branching(order);
            var (angle, length, width) = order == 1
                ? (t.Angle.Order1, t.LengthRatio.Order1, t.WidthRatio.Order1)
                : (t.Angle.Order2, t.LengthRatio.Order2, t.WidthRatio.Order2);
            var o = order.ToString(System.Globalization.CultureInfo.InvariantCulture);
            metrics.Add(new($"order{o}.count", b.Count));
            metrics.Add(new($"order{o}.angle-deg", Math.Round(b.Angle, 1)));
            metrics.Add(new($"order{o}.length-m", Math.Round(b.Length, 2)));
            metrics.Add(new($"order{o}.length-ratio", Math.Round(b.LengthRatio, 3)));
            metrics.Add(new($"order{o}.width-ratio", Math.Round(b.WidthRatio, 3)));
            metrics.Add(new($"target.order{o}.angle-deg.min", angle.Min));
            metrics.Add(new($"target.order{o}.angle-deg.max", angle.Max));
            metrics.Add(new($"target.order{o}.length-ratio.min", length.Min));
            metrics.Add(new($"target.order{o}.length-ratio.max", length.Max));
            metrics.Add(new($"target.order{o}.width-ratio.min", width.Min));
            metrics.Add(new($"target.order{o}.width-ratio.max", width.Max));
        }

        return metrics;
    }

    /// <summary>
    /// Level 0's leaf cards and the leaf area index they carry: their triangles' area at the atlas's measured coverage
    /// (<see cref="TreeRecipe.LeafClusterFootprint"/>) over the crown's ground area, beside the Recipe's.
    /// </summary>
    public static IReadOnlyList<Metric> LeafArea(MeshBundle mesh, in TreeRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var level = mesh.Levels[0];
        var vertices = level.Vertices;
        var indices = level.Indices;
        var (cards, area) = (0L, 0.0);
        foreach (var submesh in level.Submeshes)
        {
            if (submesh.Material != TreeGenerator.LeafSlot)
            {
                continue;
            }

            cards += submesh.IndexCount / 6;
            for (var t = (int)submesh.FirstIndex; t < submesh.FirstIndex + submesh.IndexCount; t += 3)
            {
                var (a, b, c) = (vertices[(int)indices[t]].Position, vertices[(int)indices[t + 1]].Position, vertices[(int)indices[t + 2]].Position);
                area += 0.5 * System.Numerics.Vector3.Cross(b - a, c - a).Length();
            }
        }

        var crown = recipe.CrownRadius * recipe.Height;
        area *= recipe.LeafClusterFootprint.Coverage;
        return recipe.LeafCluster <= 0 ? [] :
        [
            new("leaf-cards.0", cards),
            new("leaf-coverage", Math.Round(recipe.LeafClusterFootprint.Coverage, 3)),
            new("leaf-area-index", Math.Round(area / (Math.PI * crown * crown), 2)),
            new("target.leaf-area-index", recipe.LeafAreaIndex),
        ];
    }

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
            var tree = Generator.Generate(recipe, new GenContext(scratch));
            var mesh = tree.Mesh;
            return MeshPaint.Output(mesh, () => Paint(mesh), Leaves(recipe.Leaves), [.. Branching(tree.Skeleton, recipe), .. LeafArea(mesh, recipe)]);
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
            recipe = recipe with
            {
                Light = file.Light switch { "edge" => TreeLight.Edge, "interior" => TreeLight.Interior, _ => TreeLight.Open },
            };
            return file.LowPoly ? recipe with { Details = recipe.Details with { LowPoly = true } } : recipe;
        }
    }
}

[JsonSerializable(typeof(TreeFile))]
internal sealed partial class TreeFileJson : JsonSerializerContext
{
}
