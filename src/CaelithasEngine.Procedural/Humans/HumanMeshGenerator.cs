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

    // The Detail Level that takes eyes and brows from the one before, and how far in front of its own coarser face they lie, in metres. What is left of its own brows
    // becomes skin.
    private const int Borrower = 2;
    private const float InFront = 0.002f;

    /// <summary>The material slot of cloth: what a Garment is made of unless it says otherwise (<see cref="Garment.Material"/>).</summary>
    public const uint Cloth = 0;

    /// <summary>The material slot of the eyes.</summary>
    public const uint Eyes = 1;

    /// <summary>The material slot of leather, and of skin.</summary>
    public const uint Leather = 2;

    /// <summary>How large one tile of a material's texture is on them, in metres.</summary>
    public const float TileMetres = 0.5f;

    /// <summary>The most triangles of a person's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(20_000, 8_000, 2_500, 900);

    /// <inheritdoc/>
    public override string Id => "human-mesh";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 7;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A Garment covers nothing, or a bone nobody has, or the loose ones leave too few triangles for the body.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the person or of a Garment is out of range.</exception>
    public override MeshBundle Generate(in HumanMeshRecipe recipe, in GenContext context)
    {
        var body = HumanBody.Of(recipe.Human);
        context.PausePoint();
        var figure = new HumanFigure(body, recipe.Look, recipe.Human.Seed, context);
        context.PausePoint();
        var whole = MeshDraft.Take(context.Scratch, figure.Vertices.Count + Spare, figure.Indices.Count);
        foreach (var (at, normal, colour, weights, isHidden) in figure.Vertices)
        {
            whole.Weigh(whole.AddVertex(new MeshFileVertex { Position = at, Normal = normal, Color = colour, Tangent = new Vector4(isHidden ? 1 : 0, 0, 0, 0) }), weights);
        }

        var same = Welded(figure);
        whole.StartPart(Cloth);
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
        return Levels(figure, whole, joints, context);
    }

    // Each level is the body reduced as a closed whole, without what loose Garments hide, and their own rows and columns. All of one material is one part.
    private static MeshBundle Levels(HumanFigure figure, in MeshDraft whole, ImmutableArray<Vector3> joints, in GenContext context)
    {
        uint[] materials = [.. figure.Materials.Concat(figure.Loose.SelectMany(static tailor => tailor.Materials)).Append(Eyes).Distinct().Order()];
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var least = float.MaxValue;

        // Each try at a body takes working memory that the call's own scratch would keep to its end.
        var tries = context.With(new GenScratch(8 << 20));

        // The coarser bodies are made from the finest.
        var finest = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        var finer = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        var reduced = MeshDraft.Take(context.Scratch, whole.VertexCount, whole.IndexCount);
        
        // A level has fewer vertices than triangles, even where a texture's seams split them.
        var cloth = MeshDraft.Take(context.Scratch, Budgets.Of(0), 3 * Budgets.Of(0));
        var level = MeshDraft.Take(context.Scratch, 3 * Budgets.Of(0) / 2, 3 * Budgets.Of(0), 3 * materials.Length);
        var sorted = MeshDraft.Take(context.Scratch, 3 * Budgets.Of(0) / 2, 3 * Budgets.Of(0), materials.Length);
        for (var n = 0; n < levels.Length; n++)
        {
            level.Clear();
            foreach (var material in materials)
            {
                level.StartPart(material);
                for (var i = 0; i < figure.Loose.Count; i++)
                {
                    context.PausePoint();
                    cloth.Clear();
                    figure.Loose[i].Lay(ref cloth, n, material);
                    AddOpen(figure, cloth, ref level, [.. figure.Loose.Skip(i + 1).Where(static tailor => tailor.IsOuter)]);
                }
            }

            // What is left is the body's, as far as it shows.
            var room = Budgets.Of(n) - level.Triangles;
            if (room < Budgets.Of(n) / 4)
            {
                throw new ArgumentException(
                    $"The loose clothes take {level.Triangles} of the {Budgets.Of(n)} triangles of Detail Level {n}, which leaves too few for the body: give their wraps a smaller {nameof(GarmentWrap.Grid)}.", nameof(figure));
            }

            // Eyes and brows are lost on Detail Level 2, which some see from 3 m: it borrows them.
            room -= n == Borrower ? Features(figure, finer) : 0;
            var most = n == 0 ? whole.Triangles : finest.Triangles;

            // More than that at first where some of it is hidden.
            var (aim, error) = (Math.Min(figure.Loose.Count > 0 ? room * 3 / 2 : room, most), 0f);
            for (var time = 0; ; time++)
            {
                tries.Scratch.Reset();
                error = n switch
                {
                    0 => SolidMesh.Reduce(whole, ref finest, aim, tries),
                    1 => SolidMesh.Reduce(finest, ref finer, aim, tries),
                    _ => SolidMesh.Reduce(finest, ref reduced, aim, tries),
                };
                var shown = Shown(n == 0 ? finest : n == 1 ? finer : reduced);
                if ((shown <= room && (shown > room * 9 / 10 || time > 3 || aim == most)) || time > 12)
                {
                    break;
                }

                aim = Math.Min((int)((long)aim * room * 19 / 20 / Math.Max(shown, 1)), most);
            }

            AddShown(figure, n == 0 ? finest : n == 1 ? finer : reduced, ref level, n, materials);
            if (n == Borrower)
            {
                AddShown(figure, finer, ref level, n, materials, isBorrowed: true);
            }

            Sort(level, ref sorted, materials);

            // A level hands over where the next one's error grows to a pixel at 1080p, as SolidMesh has it.
            levels[n] = sorted.ToDetailLevel(error);
            if (n > 0)
            {
                least = Math.Min(least, 1 / (Math.Max(error / levels[0].Sphere.W / 2, 1e-4f) * 1080));
                levels[n - 1] = levels[n - 1].WithSwitchScreenHeight(least);
            }

            context.ThrowIfCancelled();
        }

        // Alpha has done its work: it kept the borders between what is worn through the levels.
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
    // Which material a triangle is of says the layer that its alpha names; each side of a box it faces has its own piece of the texture.
    private static void AddShown(HumanFigure figure, in MeshDraft from, ref MeshDraft to, int level, uint[] materials, bool isBorrowed = false)
    {
        var box = new BoxCharts(TileMetres);
        var number = new int[from.VertexCount * box.Count];
        foreach (var material in materials)
        {
            to.StartPart(material);
            for (var i = 0; i < from.IndexCount; i += 3)
            {
                var (a, b, c) = ((int)from.Indices[i], (int)from.Indices[i + 1], (int)from.Indices[i + 2]);
                var own = from.MaterialOf(i) == Eyes ? Eyes : figure.MaterialOf(from.Vertices[a].Color);
                if (own == material && IsShown(from, i) && (isBorrowed ? IsFeature(figure, from, i) : own != Eyes || level != Borrower))
                {
                    var chart = box.Of(from.Vertices[a].Position, from.Vertices[b].Position, from.Vertices[c].Position);
                    to.AddTriangle(Take(from, ref to, a, chart), Take(from, ref to, b, chart), Take(from, ref to, c, chart));
                }
            }
        }

        int Take(in MeshDraft from, ref MeshDraft to, int vertex, int chart)
        {
            ref var at = ref number[(vertex * box.Count) + chart];
            if (at == 0)
            {
                var own = from.Vertices[vertex];
                var (uv, tangent) = box.At(own.Position, own.Normal, chart);
                at = to.AddVertex(own with { Color = !isBorrowed && level == Borrower && figure.IsBrow(own.Color) ? figure.Skin : own.Color, Position = own.Position - (own.Normal * (isBorrowed ? -InFront : own.Tangent.X * Sinks[level])), TexCoord0 = uv, Tangent = tangent }) + 1;
                to.Weigh(at - 1, from.WeightsOf(vertex));
            }

            return at - 1;
        }
    }

    private static bool IsUnder(GarmentTailor[] over, Vector3 at, BoneWeights weights)
    {
        foreach (var tailor in over)
        {
            if (tailor.Hides(at, weights))
            {
                return true;
            }
        }

        return false;
    }

    // Cloth without what outer Garments and a helm hide of it.
    private static void AddOpen(HumanFigure figure, in MeshDraft from, ref MeshDraft to, GarmentTailor[] over)
    {
        var (number, isHidden) = (new int[from.VertexCount], new bool[from.VertexCount]);
        for (var v = 0; v < number.Length; v++)
        {
            var (at, weights) = (from.Vertices[v].Position, from.WeightsOf(v));
            isHidden[v] = figure.IsUnderHelm(at) || IsUnder(over, at, weights);
        }

        for (var i = 0; i < from.IndexCount; i += 3)
        {
            var (a, b, c) = ((int)from.Indices[i], (int)from.Indices[i + 1], (int)from.Indices[i + 2]);
            if (!isHidden[a] || !isHidden[b] || !isHidden[c])
            {
                to.AddTriangle(Take(from, ref to, a), Take(from, ref to, b), Take(from, ref to, c));
            }
        }

        int Take(in MeshDraft from, ref MeshDraft to, int vertex)
        {
            if (number[vertex] == 0)
            {
                number[vertex] = to.AddVertex(from.Vertices[vertex]) + 1;
                to.Weigh(number[vertex] - 1, from.WeightsOf(vertex));
            }

            return number[vertex] - 1;
        }
    }

    // Whether a triangle is of an eye or a brow.
    private static bool IsFeature(HumanFigure figure, in MeshDraft mesh, int triangle) =>
        mesh.MaterialOf(triangle) == Eyes || figure.IsBrow(mesh.Vertices[(int)mesh.Indices[triangle]].Color);

    private static int Features(HumanFigure figure, in MeshDraft mesh)
    {
        var count = 0;
        for (var i = 0; i < mesh.IndexCount; i += 3)
        {
            count += IsFeature(figure, mesh, i) ? 1 : 0;
        }

        return count;
    }

    // The same with all triangles of one material in one part, so that each material is one draw.
    private static void Sort(in MeshDraft from, ref MeshDraft to, uint[] materials)
    {
        to.Clear();
        for (var v = 0; v < from.VertexCount; v++)
        {
            to.Weigh(to.AddVertex(from.Vertices[v]), from.WeightsOf(v));
        }

        foreach (var material in materials)
        {
            to.StartPart(material);
            for (var i = 0; i < from.IndexCount; i += 3)
            {
                if (from.MaterialOf(i) == material)
                {
                    to.AddTriangle((int)from.Indices[i], (int)from.Indices[i + 1], (int)from.Indices[i + 2]);
                }
            }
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
