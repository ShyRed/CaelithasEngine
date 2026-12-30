using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>
/// The mesh of a <see cref="HumanMeshRecipe"/>'s person: body, eyes and tight Garments as one closed mesh that bends on the bones of the
/// <see cref="HumanGenerator"/>'s, in four Detail Levels (docs/design/humans.md). Visual Output: nothing of it decides a game's rules.
/// </summary>
/// <remarks>Everybody is dressed: where nothing of the look covers hips or chest, plain underwear does (ADR 0027).</remarks>
[Deterministic]
public sealed class HumanMeshGenerator : Generator<HumanMeshRecipe, MeshBundle>
{
    // Vertices nearer to each other than this are one, in metres; and how many more there may be where surfaces that came to touch are parted again.
    private const float Apart = 0.00025f;
    private const int Spare = 1_000;

    /// <summary>The material slot of the body and what it wears.</summary>
    public const uint Body = 0;

    /// <summary>The material slot of the eyes.</summary>
    public const uint Eyes = 1;

    /// <summary>The most triangles of a person's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(20_000, 8_000, 2_500, 900);

    /// <inheritdoc/>
    public override string Id => "human-mesh";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A Garment covers nothing, or a bone nobody has.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the person or of a Garment is out of range.</exception>
    public override MeshBundle Generate(in HumanMeshRecipe recipe, in GenContext context)
    {
        var body = HumanBody.Of(recipe.Human);
        var figure = new HumanFigure(body, recipe.Look, recipe.Human.Seed);
        var whole = MeshDraft.Take(context.Scratch, figure.Vertices.Count + Spare, figure.Indices.Count);
        foreach (var (at, normal, colour, weights) in figure.Vertices)
        {
            whole.Weigh(whole.AddVertex(new MeshFileVertex { Position = at, Normal = normal, Color = colour }), weights);
        }

        var same = Welded(figure);
        whole.StartPart(Body);
        for (var i = 0; i < figure.Indices.Count; i += 3)
        {
            // On their own, as a simplifier that weighs all by its size leaves nothing of them on a whole body.
            if (i == figure.FirstEye)
            {
                whole.StartPart(Eyes);
            }

            var (a, b, c) = (same[figure.Indices[i]], same[figure.Indices[i + 1]], same[figure.Indices[i + 2]]);
            if (a != b && b != c && c != a)
            {
                whole.AddTriangle(a, b, c);
            }
        }

        whole.DropFolds();
        SurfaceMesher.Unpinch(ref whole, context);
        var level0 = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        _ = SolidMesh.Reduce(whole, ref level0, Budgets.Of(0), context);
        // Alpha has done its work: it kept the borders between what is worn through the levels.
        return SolidMesh.Levels(ref level0, Budgets, PhysicsDescription.None, context, joints: [.. body.Joints.Select(static joint => new Vector3((float)joint.X, (float)joint.Y, (float)joint.Z))], touchesItself: true)
            .Recolour(static vertex => vertex.Color | 0xFF000000);
    }

    // Which vertex stands for each: those that lie on one another along an edge, as where the hollow of a mouth was drawn together, are one.
    private static int[] Welded(HumanFigure figure)
    {
        var same = Enumerable.Range(0, figure.Vertices.Count).ToArray();
        for (var i = 0; i < figure.Indices.Count; i++)
        {
            var (a, b) = (Root(figure.Indices[i]), Root(figure.Indices[i % 3 == 2 ? i - 2 : i + 1]));
            if (a != b && Vector3.DistanceSquared(figure.Vertices[a].At, figure.Vertices[b].At) < Apart * Apart)
            {
                same[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        for (var i = 0; i < same.Length; i++)
        {
            same[i] = Root(i);
        }

        return same;

        int Root(int vertex)
        {
            while (same[vertex] != vertex)
            {
                vertex = same[vertex] = same[same[vertex]];
            }

            return vertex;
        }
    }
}
