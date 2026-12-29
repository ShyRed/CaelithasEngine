using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>
/// The rock Generator: meshes a <see cref="RockRecipe"/>'s signed distance field by surface nets and returns a
/// <see cref="MeshBundle"/> of four Detail Levels simplified from Level 0, with one convex hull and a mass
/// (docs/design/procedural-content.md, "Rocks").
/// </summary>
/// <remarks>
/// <para>
/// Stages: sample the field on a grid sized so the raw mesh has about 1.3 times Level 0's budget; mesh it with
/// surface nets, keeping the largest piece, and mesh a shifted grid again if a handle thinner than a cell left it
/// non-manifold; simplify it to Level 0; move Level 0's vertices onto the surface by two Newton steps along the field's
/// gradient, and take normals and masks there; simplify Levels 1 to 3 from Level 0 with a growing absolute error, so
/// errors do not add up. After each simplification, folds (two triangles on the same vertices) are dropped and the
/// level is checked closed; one that is not is simplified again to 90% and 80% of its budget, then replaced by a convex
/// hull of Level 0 within its budget. So every level is closed and manifold.
/// </para>
/// <para>
/// No UVs: rocks are shaded triplanar. The vertex colour holds masks: R faces up (moss), G is cavity, B is the strata
/// band and A is 255. <see cref="DetailBudgets.LowPoly"/> flat-shades every level. The collider is one convex hull of
/// at most <see cref="PhysicsDescription.MaxHullPoints"/> points that holds every level; the mass is Level 0's
/// volume times <see cref="RockRecipe.Density"/>. Rocks over 2 m ask for an Impostor.
/// </para>
/// <para>
/// Scratch: up to about 13 MiB for <see cref="RockShape.CliffChunk"/>'s default budgets, 7 MiB for a boulder. Output
/// depends on meshoptimizer's version (<see cref="MeshDraft"/>).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// MeshBundle boulder = new RockGenerator().Generate(RockRecipe.From(RockShape.Boulder, Seed.From(3)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class RockGenerator : Generator<RockRecipe, MeshBundle>
{
    /// <summary>The size above which a rock asks for an Impostor after Level 3, in metres.</summary>
    public const float ImpostorSize = 2f;

    // Raw surface-net triangles per triangle of Level 0's budget, and quads per unit of area per cell² (the mean of
    // |nx| + |ny| + |nz| over directions).
    private const double RawShare = 1.3;
    private const double MaxRawShare = 1.4;
    private const double QuadsPerArea = 1.5;
    private const int MinCells = 4;
    private const int MaxCells = 96;

    // Each level's error bound as a share of the rock's largest extent; the budget wins when the bound stops short.
    private static ReadOnlySpan<float> Errors => [0.001f, 0.005f, 0.02f, 0.06f];

    // The collider's and the mass's, whoever makes them (RockColliderGenerator).
    internal const int GameplayVersion = 2;

    /// <inheritdoc/>
    public override string Id => "rock";

    /// <inheritdoc/>
    public override int Version => GameplayVersion;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A parameter is outside its range.</exception>
    public override MeshBundle Generate(in RockRecipe recipe, in GenContext context)
    {
        Make(recipe, context, isMeshWanted: true, out var mesh);
        return mesh!;
    }

    // The rock, or only its Gameplay stage (ADR 0029): the collider and the mass, which come from Level 0's surface.
    internal static PhysicsDescription Make(in RockRecipe recipe, in GenContext context, bool isMeshWanted, out MeshBundle? mesh)
    {
        mesh = null;
        Validate(recipe);
        var scratch = context.Scratch;
        var field = new RockField(recipe);
        var budgets = recipe.Details;

        // The grid: a cell size that gives about RawShare times Level 0's budget, padded so the outermost samples lie
        // outside the surface.
        var (hx, hy, hz) = field.HalfExtents;
        var area = 8 * ((hx * hy) + (hy * hz) + (hz * hx)) * (1 - (0.48 * recipe.Roundness));
        var cell = Math.Sqrt(QuadsPerArea * area / (RawShare * budgets.Of(0) / 2));
        var pad = field.Reach0;
        cell = Math.Max(cell, 2 * (Math.Max(Math.Max(hx, hy), hz) + pad) / (MaxCells - 6));
        cell = Math.Min(cell, 2 * Math.Min(Math.Min(hx, hy), hz) / MinCells);

        // A rough rock has more surface than its box suggests: past MaxRawShare times Level 0's budget, the cells grow to fit. From
        // the third grid on the field is calmed, as detail finer than the cells is what leaves handles as thin as a cell.
        var meshed = SurfaceMesher.Mesh<RockSource, RockField>(
            new RockSource(recipe, field), new SurfaceMesher.Reach(hx + pad, hy + pad, hz + pad), cell, RawShare * budgets.Of(0), MaxRawShare * budgets.Of(0), context,
            out var positions, out var indices, out var corners);
        var skin = new RockSkin(meshed.Field, meshed.Cell);

        // Flat shading unwelds a level, so it needs a vertex per index.
        var flat = budgets.LowPoly ? 3 : 0;
        var rough = MeshDraft.Take(scratch, Math.Max(positions.Length, flat * budgets.Of(1)), indices.Length);
        foreach (var position in positions)
        {
            rough.AddVertex(new MeshFileVertex { Position = position, Color = uint.MaxValue });
        }

        for (var t = 0; t < indices.Length; t += 3)
        {
            rough.AddTriangle(indices[t], indices[t + 1], indices[t + 2]);
        }

        rough.Normals();
        context.ThrowIfCancelled();

        // Level 0, on the surface; then the collider and mass from it. They are Gameplay Output, so this path (the field,
        // Reduce, Surface) stays exact and is never marked [VisualOutput]: CE0003 does not follow calls (ADR 0029).
        var size = 2 * (float)field.Largest;
        var level0 = MeshDraft.Take(scratch, Math.Max(positions.Length, flat * budgets.Of(0)), 3 * Math.Min(budgets.Of(0), rough.Triangles));
        var errors = (stackalloc float[MeshBundle.LevelCount]);
        errors[0] = SurfaceMesher.Reduce(rough, ref level0, budgets.Of(0), Errors[0] * size, corners, scratch, skin);
        skin.Dress(ref level0, snap: true);
        context.ThrowIfCancelled();

        var points = SurfaceMesher.Positions(level0, scratch);
        var hull = scratch.Take<Vector3>(PhysicsDescription.MaxHullPoints);
        hull = hull[..ConvexHull.Build(points, hull, scratch).Vertices];
        var (volume, centre) = SurfaceMesher.Volume(level0);
        var physics = new PhysicsDescription((float)(volume * recipe.Density), centre, hulls: [new HullCollider(hull)]);
        if (!isMeshWanted)
        {
            return physics;
        }

        // Levels 1 to 3 from Level 0, into the rough draft's memory; Level 0 last, as flat shading unwelds it.
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var n = 1; n < MeshBundle.LevelCount; n++)
        {
            errors[n] = SurfaceMesher.Reduce(level0, ref rough, budgets.Of(n), Errors[n] * size, corners, scratch, skin);
            Shade(ref rough, budgets.LowPoly);
            levels[n] = rough.ToDetailLevel(errors[n]);
            context.ThrowIfCancelled();
        }

        Shade(ref level0, budgets.LowPoly);
        levels[0] = level0.ToDetailLevel(errors[0]);

        // Each level hands over where the next one's error grows to a pixel at 1080p; Level 3 to the Impostor, if any.
        var impostor = size > ImpostorSize ? ImpostorRequest.For(new Vector3(0, -(float)hy, 0)) : (ImpostorRequest?)null;
        var switches = (stackalloc float[MeshBundle.LevelCount]);
        for (var n = 0; n < MeshBundle.LevelCount - 1; n++)
        {
            var share = size / (Math.Max(errors[n + 1], size * 1e-4f) * 1080f);
            switches[n] = n == 0 ? share : Math.Min(share, switches[n - 1]);
        }

        switches[3] = impostor is null ? 0 : Math.Min(ImpostorRequest.DefaultSwitchScreenHeight, switches[2]);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            levels[n] = levels[n].WithSwitchScreenHeight(switches[n]);
        }

        mesh = MeshBundle.Create(levels, budgets, physics, impostor);
        return physics;
    }

    private static void Validate(in RockRecipe recipe)
    {
        if (!(InRange(recipe.Size.X, 0.01f, 64) && InRange(recipe.Size.Y, 0.01f, 64) && InRange(recipe.Size.Z, 0.01f, 64)))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Size, "Size is the rock's extents in metres, each from 0.01 to 64; start from RockRecipe.From.");
        }

        if (!InRange(recipe.Roundness, 0, 1) || !InRange(recipe.Roughness, 0, 1) || !InRange(recipe.StrataTilt, 0, 1))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "Roundness, Roughness and StrataTilt are each from 0 to 1.");
        }

        if (recipe.Fractures is < 0 or > 8 || recipe.Strata is < 0 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "Fractures are 0 to 8 and Strata 0 to 32.");
        }

        if (!(float.IsFinite(recipe.Density) && recipe.Density >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Density, "Density is kilograms per cubic metre, finite and not negative.");
        }

        if (recipe.Details.Of(3) < 4)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Details, "A closed rock needs at least 4 triangles at Level 3.");
        }

        static bool InRange(float value, float low, float high) => value >= low && value <= high;
    }

    // Two Newton steps onto the surface along the gradient, each at most half a cell, then the gradient's normal and the
    // masks there. Central differences half a cell apart smooth the normal and the curvature.
    private static void Surface(RockField field, ref MeshDraft mesh, double cell, bool snap)
    {
        var h = cell * 0.5;
        var reach = field.Smallest * 0.5;
        var vertices = mesh.Vertices;
        for (var v = 0; v < vertices.Length; v++)
        {
            var p = vertices[v].Position;
            var (x, y, z) = ((double)p.X, (double)p.Y, (double)p.Z);
            if (snap)
            {
                (x, y, z) = SurfaceMesher.Onto(field, x, y, z, h);
            }

            var (_, nx, ny, nz, laplacian) = SurfaceMesher.Probe(field, x, y, z, h);
            var norm = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
            var normal = norm > 0 ? new Vector3((float)(nx / norm), (float)(ny / norm), (float)(nz / norm)) : Vector3.UnitY;
            var up = Byte(normal.Y);
            var cavity = Byte(-laplacian * reach * 0.5);
            var color = up | (cavity << 8) | ((uint)field.Layer(x, y, z) << 16) | (0xFFu << 24);
            vertices[v] = vertices[v] with { Position = new Vector3((float)x, (float)y, (float)z), Normal = normal, Color = color };
        }
    }

    private static uint Byte(double value) => (uint)Math.Floor((Math.Clamp(value, 0, 1) * 255) + 0.5);

    private static void Shade(ref MeshDraft mesh, bool flat)
    {
        if (flat)
        {
            mesh.Unweld();
            mesh.Normals(NormalSmoothing.PerVertex);
        }
    }

    // The Recipe's field, calmed from the third try on.
    private readonly struct RockSource(RockRecipe recipe, RockField field) : IShapeSource<RockField>
    {
        public RockField At(int attempt) => attempt < 2 ? field : new RockField(recipe, calm: attempt - 1);

        public override string ToString() => $"Rock {recipe.Seed}";
    }

    private readonly struct RockSkin(RockField field, double cell) : IMeshSkin
    {
        public void Dress(ref MeshDraft mesh, bool snap) => Surface(field, ref mesh, cell, snap);
    }
}
