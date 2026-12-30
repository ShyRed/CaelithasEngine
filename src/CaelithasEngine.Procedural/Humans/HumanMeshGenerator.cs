using System.Collections.Immutable;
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
    public override int LookRevision => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A Garment covers nothing, or a bone nobody has, or the loose ones leave too few triangles for the body.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the person or of a Garment is out of range.</exception>
    public override MeshBundle Generate(in HumanMeshRecipe recipe, in GenContext context)
    {
        var body = HumanBody.Of(recipe.Human);
        var figure = new HumanFigure(body, recipe.Look, recipe.Human.Seed);
        var whole = MeshDraft.Take(context.Scratch, figure.Vertices.Count + Spare, figure.Indices.Count);
        foreach (var (at, normal, colour, weights, isHidden) in figure.Vertices)
        {
            whole.Weigh(whole.AddVertex(new MeshFileVertex { Position = at, Normal = normal, Color = colour, Tangent = new Vector4(isHidden ? 1 : 0, 0, 0, 0) }), weights);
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
        ImmutableArray<Vector3> joints = [.. body.Joints.Select(static joint => new Vector3((float)joint.X, (float)joint.Y, (float)joint.Z))];
        if (figure.Loose.Count > 0)
        {
            return Hung(figure, whole, joints, context);
        }

        var level0 = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        _ = SolidMesh.Reduce(whole, ref level0, Budgets.Of(0), context);

        // Alpha has done its work: it kept the borders between what is worn through the levels.
        return SolidMesh.Levels(ref level0, Budgets, PhysicsDescription.None, context, joints: joints, touchesItself: true).Recolour(static vertex => vertex.Color | 0xFF000000);
    }

    // With loose Garments each level is the body reduced as a closed whole, without what they hide, and their own rows and columns.
    private static MeshBundle Hung(HumanFigure figure, in MeshDraft whole, ImmutableArray<Vector3> joints, in GenContext context)
    {
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var least = float.MaxValue;
        var reduced = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        var level = MeshDraft.Take(context.Scratch, 3 * Budgets.Of(0), 3 * Budgets.Of(0));
        for (var n = 0; n < levels.Length; n++)
        {
            level.Clear();
            level.StartPart(Body);
            foreach (var tailor in figure.Loose)
            {
                tailor.Lay(ref level, n);
            }

            // What is left is the body's, as far as it shows.
            var room = Budgets.Of(n) - level.Triangles;
            if (room < Budgets.Of(n) / 4)
            {
                throw new ArgumentException(
                    $"The loose clothes take {level.Triangles} of the {Budgets.Of(n)} triangles of Detail Level {n}, which leaves too few for the body: give their wraps a smaller {nameof(GarmentWrap.Grid)}.", nameof(figure));
            }

            var (aim, error) = (Math.Min(room * 3 / 2, whole.Triangles), 0f);
            for (var time = 0; ; time++)
            {
                error = SolidMesh.Reduce(whole, ref reduced, aim, context);
                var shown = Shown(reduced);
                if ((shown <= room && (shown > room * 9 / 10 || time > 3 || aim == whole.Triangles)) || time > 12)
                {
                    break;
                }

                aim = Math.Min((int)((long)aim * room * 19 / 20 / Math.Max(shown, 1)), whole.Triangles);
            }

            AddShown(reduced, ref level, n);

            // A level hands over where the next one's error grows to a pixel at 1080p, as SolidMesh has it.
            levels[n] = level.ToDetailLevel(error);
            if (n > 0)
            {
                least = Math.Min(least, 1 / (Math.Max(error / levels[0].Sphere.W / 2, 1e-4f) * 1080));
                levels[n - 1] = levels[n - 1].WithSwitchScreenHeight(least);
            }

            context.ThrowIfCancelled();
        }

        return MeshBundle.Create(levels, Budgets, PhysicsDescription.None, joints: joints).Recolour(static vertex => vertex.Color | 0xFF000000);
    }

    // How far, by level, in metres.
    private static ReadOnlySpan<float> Sinks => [0, 0.006f, 0.015f, 0.02f];

    // A triangle goes only when all of it is hidden, which the tangents say here: these meshes have none.
    private static bool IsShown(in MeshDraft mesh, int triangle) =>
        mesh.Vertices[(int)mesh.Indices[triangle]].Tangent.X + mesh.Vertices[(int)mesh.Indices[triangle + 1]].Tangent.X + mesh.Vertices[(int)mesh.Indices[triangle + 2]].Tangent.X < 3;

    private static int Shown(in MeshDraft mesh)
    {
        var shown = 0;
        for (var i = 0; i < mesh.IndexCount; i += 3)
        {
            shown += IsShown(mesh, i) ? 1 : 0;
        }

        return shown;
    }

    // What is hidden and stays, as its triangle shows elsewhere, sinks in the coarse levels: their triangles are as long as a shoulder and would cut through the cloth.
    private static void AddShown(in MeshDraft from, ref MeshDraft to, int level)
    {
        var number = new int[from.VertexCount];
        for (var part = Body; part <= Eyes; part++)
        {
            to.StartPart(part);
            for (var i = 0; i < from.IndexCount; i += 3)
            {
                var (a, b, c) = ((int)from.Indices[i], (int)from.Indices[i + 1], (int)from.Indices[i + 2]);
                if (from.MaterialOf(i) == part && IsShown(from, i))
                {
                    to.AddTriangle(Take(from, ref to, a), Take(from, ref to, b), Take(from, ref to, c));
                }
            }
        }

        int Take(in MeshDraft from, ref MeshDraft to, int vertex)
        {
            if (number[vertex] == 0)
            {
                var own = from.Vertices[vertex];
                number[vertex] = to.AddVertex(own with { Position = own.Position - (own.Normal * (own.Tangent.X * Sinks[level])), Tangent = default }) + 1;
                to.Weigh(number[vertex] - 1, from.WeightsOf(vertex));
            }

            return number[vertex] - 1;
        }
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
