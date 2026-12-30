using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The mesh of an <see cref="AnimalRecipe"/>'s animal: one closed mesh that bends on the bones of the <see cref="AnimalGenerator"/>'s, in
/// four Detail Levels (docs/design/creatures.md). It takes two or three seconds of a worker. Visual Output: nothing of it decides a game's rules.
/// </summary>
/// <remarks>Which bones a place on the skin hangs on follows from which part made it and where along it that is, so no weights are painted.</remarks>
[Deterministic]
public sealed class AnimalMeshGenerator : Generator<AnimalRecipe, MeshBundle>
{
    // A cell of the grid it is meshed on, as a share of the height: a lower leg is four across.
    private const double Cell = 0.0095;

    // How far from a joint, in sections, the skin bends.
    private const double Bend = 0.8;

    // How far from the middle, as a share of the height, a left limb still has a say on the right, and the other way round.
    private const double Middle = 0.03;

    /// <summary>The most triangles of an animal's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(8_000, 3_000, 1_000, 400);

    /// <inheritdoc/>
    public override string Id => "animal-mesh";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The plan is broken, or a part is too thin to mesh.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The height, the girth, the variety or gravity is out of range.</exception>
    public override MeshBundle Generate(in AnimalRecipe recipe, in GenContext context)
    {
        var plan = recipe.Plan;
        var layout = new AnimalLayout(plan);
        var body = ShapeOf(recipe, layout);
        var (height, _) = recipe.Own();
        var level0 = body.ToMesh(new ShapeMeshing { Cell = (float)(Cell * height), MaxTriangles = Budgets.Of(0) }, context);
        Span<PartShare> shares = stackalloc PartShare[ShapeDraft.MaxParts];
        Span<double> weights = stackalloc double[Skeleton.MaxBones];
        Span<(int Bone, float Weight)> carried = stackalloc (int Bone, float Weight)[Skeleton.MaxBones];
        for (var v = 0; v < level0.VertexCount; v++)
        {
            weights.Clear();
            var at = level0.Vertices[v].Position;
            var given = shares[..body.At(at, shares)];
            Split(layout, given, at.X / (2 * Middle * height));
            Weigh(plan, layout, given, weights);
            var count = 0;
            for (var bone = 0; bone < weights.Length; bone++)
            {
                if (weights[bone] > 0)
                {
                    carried[count++] = (bone, (float)weights[bone]);
                }
            }

            level0.Weigh(v, BoneWeights.Of(carried[..count]));
        }

        var skeleton = new AnimalGenerator().Generate(recipe, context).Skeleton;
        return SolidMesh.Levels(ref level0, Budgets, PhysicsDescription.None, context, joints: skeleton.Joints);
    }

    // The animal as a Shape, one part a limb and in their order.
    internal static ShapeDraft ShapeOf(in AnimalRecipe recipe, AnimalLayout layout)
    {
        var plan = recipe.Plan;
        var (height, girth) = recipe.Own();
        var body = new ShapeDraft();
        foreach (var limb in layout.Limbs)
        {
            var part = plan.Parts[limb.Part];
            var stations = new Station[part.Sections.Length];
            for (var s = 0; s < stations.Length; s++)
            {
                var section = part.Sections[s];
                var (ahead, up) = ((double)section.UpperAhead - section.LowerAhead, (double)section.UpperUp - section.LowerUp);
                var tall = Math.Sqrt((ahead * ahead) + (up * up));
                var centre = new Vector3(
                    (float)(limb.Side * section.Side * height), (float)((section.UpperUp + section.LowerUp) * height / 2), (float)((section.UpperAhead + section.LowerAhead) * height / 2));
                var half = (float)(tall * height / 2);
                stations[s] = new Station(centre, new Vector3(0, (float)(up / tall), (float)(ahead / tall)), half, half, (float)(section.Wide * height * (limb.Part == 0 ? girth : 1)), 0.25f);
            }

            var loft = new Loft(stations, part.EndsFlat ? LoftEnds.Flat : LoftEnds.Round);
            _ = body.Add(loft, limb.Onto, (float)(part.Blend * height), (float)(part.Reach * height));
        }

        return body;
    }

    // Where the trunk is near, both legs of a pair have a say, on the shank of either too. So each loses its own across the middle.
    private static void Split(AnimalLayout layout, Span<PartShare> shares, double left)
    {
        for (var i = 0; i < shares.Length; i++)
        {
            var limb = layout.Limbs[shares[i].Part];
            if (limb.IsPaired)
            {
                shares[i] = shares[i] with { Share = (float)(shares[i].Share * Smooth(0.5 + (limb.Side * left))) };
            }
        }
    }

    private static void Weigh(AnimalPlan plan, AnimalLayout layout, ReadOnlySpan<PartShare> shares, Span<double> weights)
    {
        foreach (var share in shares)
        {
            // Under a thigh lies the trunk, a hand's breadth below the skin. It would hold half of the thigh back, so it gives way to
            // what grows from it, the more so the further along that is.
            double own = share.Share;
            foreach (var other in shares)
            {
                if (layout.Limbs[other.Part].Onto == share.Part)
                {
                    own *= 1 - (Smooth(other.Along / 2.0) * Smooth(1.4 * other.Share / (other.Share + share.Share)));
                }
            }

            var limb = layout.Limbs[share.Part];
            var joints = plan.Parts[limb.Part].Joints;
            var bone = limb.Parent;
            foreach (var joint in joints)
            {
                var past = Smooth((share.Along - joint.Along + Bend) / (2 * Bend));
                if (bone >= 0)
                {
                    weights[bone] += own * (1 - past);
                    own *= past;
                }

                bone = bone < limb.FirstBone ? limb.FirstBone : bone + 1;
            }

            weights[bone] += own;
        }
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
