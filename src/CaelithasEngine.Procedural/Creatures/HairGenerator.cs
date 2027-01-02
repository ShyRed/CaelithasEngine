using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The Generator of long hair (docs/design/hair.md): strips laid over an animal's skin, on bones of their own where they swing. All of its output is for looks.</summary>
/// <remarks>
/// Each strip leaves its root, gives way to its weight and slides along the skin it meets, so it fits any plan without a painted place. The animal's own mesh and bones stay as they are; only what the plan
/// shapes as hair may be drawn thinner beneath (<see cref="AnimalMeshRecipe.Hair"/>).
/// </remarks>
/// <example>
/// <code>
/// var hair = new HairGenerator().Generate(new HairRecipe(horse, HairPlan.BlackForestHorse, coat), context);
/// var body = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(horse, coat) { Hair = HairPlan.BlackForestHorse }, context);
///
/// // One pose for both, over the hair's skeleton; the body takes its own bones, which are the first.
/// var driver = new GaitDriver(hair.Skeleton, strides);
/// var swings = new SwingingChains(hair.Skeleton, hair.Names, ChainPlan.Of(animal, hair));
/// </code>
/// </example>
[Deterministic]
public sealed class HairGenerator : Generator<HairRecipe, HairBundle>
{
    /// <summary>How much of the tile of <c>MaterialTemplate.Hair</c> a metre of hair's width takes.</summary>
    internal const float TilesPerMetre = 4.8f;

    // The share of the strips each Detail Level has, how much wider they are, and how many rows of quads one has.
    private static ReadOnlySpan<float> Share => [1, 0.5f, 0.2f, 0.08f];

    private static ReadOnlySpan<float> Wider => [1, 1.6f, 3, 5.5f];

    private static ReadOnlySpan<float> Rows => [1, 0.7f, 0.5f, 0.35f];

    private static ReadOnlySpan<float> Switches => [0.22f, 0.08f, 0.035f, 0];

    private static ReadOnlySpan<float> Errors => [0, 0.01f, 0.03f, 0.08f];

    /// <inheritdoc/>
    public override string Id => "hair";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 3;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The animal's plan is broken, or a tuft grows on a part it hasn't or has a number out of its range.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The fineness is out of its range.</exception>
    public override HairBundle Generate(in HairRecipe recipe, in GenContext context)
    {
        if (!(recipe.Fineness is >= 0.5f and <= 2))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Fineness, "Hair is 0.5 to 2 times as fine as usual.");
        }

        recipe.Hair.Validate(recipe.Animal.Plan);
        return Make(recipe, new AnimalGenerator().Generate(recipe.Animal, context), context);
    }

    [VisualOutput]
    private static HairBundle Make(in HairRecipe recipe, Animal animal, in GenContext context)
    {
        var lay = new HairLay(recipe, animal);
        var (bones, names) = (animal.Skeleton.Bones.ToBuilder(), animal.Names.All.ToBuilder());
        context.PausePoint();
        var chains = lay.Hang(bones, names);
        var body = lay.Body(bones);
        chains = [.. chains.Select(chain => chain with { Radii = lay.Clear(chain, bones, names, body) })];
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var most = new int[levels.Length];
        ImmutableArray<LooseHair> loose = [];
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            var fineness = level == 0 ? recipe.Fineness : 1;
            var (points, triangles) = lay.Lay(Share[level] * fineness, Wider[level] / fineness, Rows[level], context);
            context.PausePoint();
            loose = level == 0 ? lay.Loose(animal, points, body) : loose;

            // Tangents may part a vertex in two.
            var mesh = MeshDraft.Take(new GenScratch((512 * points.Count) + (1 << 20)), (2 * points.Count) + 8, (3 * triangles.Count) + 24);
            mesh.StartPart(0);
            foreach (var (vertex, weights) in points)
            {
                mesh.Weigh(mesh.AddVertex(vertex), weights);
            }

            foreach (var (a, b, c) in triangles)
            {
                mesh.AddTriangle(a, b, c);
            }

            mesh.Tangents();
            levels[level] = mesh.ToDetailLevel(Errors[level], Switches[level]);
            most[level] = levels[level].Triangles;
        }

        var skeleton = new Skeleton(bones.ToImmutable(), animal.Skeleton.Legs, animal.Skeleton.Head);
        return new HairBundle(MeshBundle.Create(levels, new DetailBudgets(most[0], most[1], most[2], most[3]), PhysicsDescription.None, joints: skeleton.Joints), skeleton, new BoneNames(names.ToImmutable()), chains, loose, body);
    }
}
