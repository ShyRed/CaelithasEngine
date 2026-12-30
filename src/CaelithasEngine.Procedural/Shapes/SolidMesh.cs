using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>What a closed mesh gives, whoever made it: its volume, a collider with its mass, and four Detail Levels that stay closed.</summary>
/// <remarks>
/// Closed means that each edge lies between two triangles that share both vertices. So use these before texture coordinates split the
/// vertices; <see cref="MeshBundle.WithBoxUvs"/> gives a finished bundle texture coordinates.
/// </remarks>
/// <example>
/// <code>
/// var level0 = shape.ToMesh(new ShapeMeshing { Cell = 0.01f, MaxTriangles = budgets.Of(0) }, context);
/// var physics = SolidMesh.Physics(level0, density: 2_000, context.Scratch);
/// return SolidMesh.Levels(ref level0, budgets, physics, context);
/// </code>
/// </example>
[Deterministic]
public static class SolidMesh
{
    // Each level's error bound as a share of the largest extent, as a rock's.
    private static ReadOnlySpan<float> Errors => [0.001f, 0.005f, 0.02f, 0.06f];

    /// <summary>The volume it encloses, in cubic metres.</summary>
    /// <param name="mesh">A closed mesh.</param>
    public static double Volume(in MeshDraft mesh) => SurfaceMesher.Volume(mesh).Volume;

    /// <summary>One convex hull that holds the mesh, and the mass of what it encloses.</summary>
    /// <remarks>
    /// The same bits on every machine if the mesh is, as one of a <see cref="ShapeDraft"/> is. Something with arms and legs is better served
    /// by capsules or boxes of the caller's own.
    /// </remarks>
    /// <param name="mesh">A closed mesh, Level 0.</param>
    /// <param name="density">Kilograms per cubic metre; 0 for a thing that never moves.</param>
    /// <param name="scratch">Working memory.</param>
    /// <exception cref="ArgumentOutOfRangeException">The density is negative or not finite.</exception>
    public static PhysicsDescription Physics(in MeshDraft mesh, double density, GenScratch scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        if (!(density >= 0 && double.IsFinite(density)))
        {
            throw new ArgumentOutOfRangeException(nameof(density), density, "Density is kilograms per cubic metre, finite and not negative.");
        }

        var hull = scratch.Take<Vector3>(PhysicsDescription.MaxHullPoints);
        hull = hull[..ConvexHull.Build(SurfaceMesher.Positions(mesh, scratch), hull, scratch).Vertices];
        var (volume, centre) = SurfaceMesher.Volume(mesh);
        return new PhysicsDescription((float)(volume * density), centre, hulls: [new HullCollider(hull)]);
    }

    /// <summary>Writes a closed copy with fewer triangles: for a mesh that has more than Level 0 may, before <see cref="Levels"/>. Colours and bones come along.</summary>
    /// <param name="mesh">A closed mesh.</param>
    /// <param name="destination">Another draft with room for it, emptied first.</param>
    /// <param name="maxTriangles">The most triangles the copy has.</param>
    /// <param name="context">The Generator call's.</param>
    /// <returns>How far it strays from the mesh, in metres, by the simplifier's estimate.</returns>
    /// <exception cref="ArgumentException">The mesh isn't closed.</exception>
    /// <exception cref="InvalidOperationException">It doesn't stay closed with so few triangles.</exception>
    public static float Reduce(in MeshDraft mesh, ref MeshDraft destination, int maxTriangles, in GenContext context)
    {
        var corners = context.Scratch.Take<SurfaceMesher.Corner>(mesh.IndexCount);
        if (!SurfaceMesher.IsClosed(mesh.Indices, corners))
        {
            throw new ArgumentException("The mesh isn't closed: each edge needs two triangles that share both its vertices.", nameof(mesh));
        }

        var error = SurfaceMesher.Reduce(mesh, ref destination, maxTriangles, float.MaxValue, corners, new AsItIs(FlipsAtOnce: true), context);
        return error >= 0 ? error : throw new InvalidOperationException($"The mesh doesn't stay closed at {maxTriangles} triangles or fewer: allow it more.");
    }

    /// <summary>
    /// A bundle of this mesh and three coarser ones, each reduced from it and closed. Colours and bones come along; low-poly budgets give
    /// every level flat faces.
    /// </summary>
    /// <param name="level0">The mesh, within Level 0's budget; one of <see cref="ShapeDraft.ToMesh"/> has room for flat faces.</param>
    /// <param name="budgets">The most triangles of each level.</param>
    /// <param name="physics">Its collider and mass.</param>
    /// <param name="context">The Generator call's.</param>
    /// <param name="impostor">What to draw past Level 3, if anything.</param>
    /// <param name="joints">Its bones' joints, if its vertices hang on bones.</param>
    /// <param name="touchesItself">
    /// Whether it touches itself in places, as cloth does that was drawn over a hollow. An edge that one sheet then has twice is flipped at once;
    /// else that comes last, after fewer and fewer triangles, so that a mesh that closes without keeps its shape.
    /// </param>
    /// <exception cref="ArgumentException">The mesh isn't closed, or is over its budget.</exception>
    /// <exception cref="InvalidOperationException">A level doesn't stay closed within its budget.</exception>
    public static MeshBundle Levels(
        ref MeshDraft level0, in DetailBudgets budgets, PhysicsDescription physics, in GenContext context, ImpostorRequest? impostor = null, ImmutableArray<Vector3> joints = default, bool touchesItself = false)
    {
        var corners = context.Scratch.Take<SurfaceMesher.Corner>(level0.IndexCount);
        if (!SurfaceMesher.IsClosed(level0.Indices, corners))
        {
            throw new ArgumentException("The mesh isn't closed: each edge needs two triangles that share both its vertices. Give texture coordinates afterwards.", nameof(level0));
        }

        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (ref readonly var vertex in level0.Vertices)
        {
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        }

        var size = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z));
        var spare = MeshDraft.Take(context.Scratch, Math.Max(level0.VertexCount, 3 * budgets.Of(1)), 3 * budgets.Of(1));
        var last = impostor is null ? 0 : ImpostorRequest.DefaultSwitchScreenHeight;
        var levels = SurfaceMesher.Levels(ref level0, ref spare, budgets, size, 0, Errors, last, corners, new AsItIs(touchesItself), context);
        return MeshBundle.Create(levels, budgets, physics, impostor, joints: joints);
    }

    // A reduced level's vertices are Level 0's own, so they are dressed already.
    private readonly record struct AsItIs(bool FlipsAtOnce) : IMeshSkin
    {
        public bool IsHullFine => false;

        public void Dress(ref MeshDraft mesh, bool snap)
        {
        }
    }
}
