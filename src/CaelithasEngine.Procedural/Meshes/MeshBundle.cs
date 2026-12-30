using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>
/// What every mesh Generator returns: four Detail Levels, bounds that hold all of them, an optional
/// <see cref="ImpostorRequest"/> and the colliders (docs/design/procedural.md, "Detail Levels and Impostors").
/// </summary>
/// <remarks>
/// Each level is in the Cooked Mesh layout, with Meshlets, so a generated mesh and an imported one take the same GPU
/// path. The bounds are one box and sphere around every level, so a renderer fading between two levels culls both
/// alike. Build the levels with <see cref="MeshDraft"/>.
/// </remarks>
/// <example>
/// <code>
/// var levels = new DetailLevel[4];
/// var mesh = MeshDraft.Take(context.Scratch, maxVertices: 30_000, maxIndices: 60_000);
/// // ... add triangles, then Weld, Normals and Tangents ...
/// levels[0] = mesh.ToDetailLevel(switchScreenHeight: 0.5f);
/// // ... Levels 1 to 3, such as mesh.Simplify(ref coarser, budgets.Of(1), maxError: 0.01f) ...
/// return MeshBundle.Create(levels, recipe.Details, physics, ImpostorRequest.For(Vector3.Zero));
/// </code>
/// </example>
public sealed class MeshBundle
{
    /// <summary>How many Detail Levels a bundle has.</summary>
    public const int LevelCount = 4;

    private readonly DetailLevel[] _levels;

    private MeshBundle(DetailLevel[] levels, Vector3 boundsMin, Vector3 boundsMax, Vector4 sphere, ImpostorRequest? impostor, PhysicsDescription physics, DetailLevel? caster, ImmutableArray<Vector3> joints)
    {
        _levels = levels;
        Joints = joints;
        Caster = caster;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Sphere = sphere;
        Impostor = impostor;
        Physics = physics;
    }

    /// <summary>Levels 0 to 3, finest first.</summary>
    public ReadOnlySpan<DetailLevel> Levels => _levels;

    /// <summary>The least corner of a box around every level.</summary>
    public Vector3 BoundsMin { get; }

    /// <summary>The greatest corner of a box around every level.</summary>
    public Vector3 BoundsMax { get; }

    /// <summary>A sphere around every level: centre in xyz, radius in w.</summary>
    public Vector4 Sphere { get; }

    /// <summary>The Impostor to bake after Level 3, or none: then Level 3 is the last.</summary>
    public ImpostorRequest? Impostor { get; }

    /// <summary>Mass and colliders.</summary>
    public PhysicsDescription Physics { get; }

    /// <summary>
    /// The Caster Level, or none: a level only the sun's cached shadow cascades draw, opaque and still, so it casts
    /// with no alpha test and no wind (docs/design/sun-shadows.md, "Casters"). It keeps Level 0's silhouette within
    /// Level 3's budget; the Views never pick it.
    /// </summary>
    public DetailLevel? Caster { get; }

    /// <summary>
    /// For a mesh that bends, such as an animal or a rope, each bone's joint at rest, about which it turns; empty for any other.
    /// <see cref="DetailLevel.Weights"/> says what each vertex hangs on.
    /// </summary>
    public ImmutableArray<Vector3> Joints { get; }

    /// <summary>
    /// A copy whose vertices take their colour word from <paramref name="colour"/>, everything else shared: for a game
    /// that turns a Generator's mask colours, such as a rock's moss, cavity and strata, into the colours a renderer
    /// multiplies its material by.
    /// </summary>
    /// <param name="colour">A vertex's new colour word, linear RGBA8 with R in the low byte, from the vertex.</param>
    /// <returns>The copy, with the same bounds, Impostor request and colliders.</returns>
    /// <example>
    /// <code>
    /// var painted = boulder.Recolour(v => (v.Color &amp; 0xFF) > 128 ? Moss : Stone);
    /// </code>
    /// </example>
    public MeshBundle Recolour(Func<MeshFileVertex, uint> colour)
    {
        ArgumentNullException.ThrowIfNull(colour);
        var levels = new DetailLevel[_levels.Length];
        for (var l = 0; l < levels.Length; l++)
        {
            levels[l] = _levels[l].Recolour(colour);
        }

        return new MeshBundle(levels, BoundsMin, BoundsMax, Sphere, Impostor, Physics, Caster?.Recolour(colour), Joints);
    }

    /// <summary>
    /// A copy with texture coordinates and tangents, for a mesh that has none, such as a rock's: each triangle takes the
    /// texture from the side of a box it faces most, so a tiling material with a normal map fits any shape without smearing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pattern breaks where two sides meet: fine for stone or bark, wrong for bricks. Shape, normals, colours, bounds,
    /// error and colliders stay as they are; a vertex on such an edge is split, so the copy has some more vertices.
    /// </para>
    /// <para>It builds every level's Meshlets again, which takes milliseconds: call it on a worker, beside the Generator.</para>
    /// </remarks>
    /// <param name="metresPerTile">The size of one tile of the texture, in metres.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="metresPerTile"/> is not positive and finite.</exception>
    /// <example>
    /// <code>
    /// var boulder = generator.Generate(recipe, context).WithBoxUvs(metresPerTile: 1.5f);
    /// </code>
    /// </example>
    public MeshBundle WithBoxUvs(float metresPerTile) => WithUvs(new BoxCharts(Tile(metresPerTile)));

    /// <summary>
    /// A copy with texture coordinates and tangents that run along the parts of the Shape it was made from: u from each <see cref="Loft"/>'s
    /// first Station to its last, v around it. So hair, scales, bark or the threads of a sleeve follow a limb, whichever way it lies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both start at the part's upper side and run down either side of it, mirrored, so there is no seam along a part. Where two parts meet the
    /// pattern breaks and turns from one's way to the other's. A part that is no Loft is covered as by <see cref="WithBoxUvs"/>.
    /// </para>
    /// <para>Shape, normals, colours, bones, bounds and colliders stay as they are; some vertices are split.</para>
    /// </remarks>
    /// <param name="shape">The Shape, as it was meshed.</param>
    /// <param name="metresPerTile">The size of one tile of the texture, in metres.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="metresPerTile"/> is not positive and finite.</exception>
    /// <example>
    /// <code>
    /// var sleeve = SolidMesh.Levels(ref mesh, budgets, physics, context).WithUvsAlong(shape, metresPerTile: 0.06f);
    /// </code>
    /// </example>
    public MeshBundle WithUvsAlong(ShapeDraft shape, float metresPerTile)
    {
        ArgumentNullException.ThrowIfNull(shape);
        return WithUvs(new PartCharts(shape, Tile(metresPerTile)));
    }

    private MeshBundle WithUvs<TCharts>(TCharts charts)
        where TCharts : IUvCharts
    {
        var most = Caster?.Indices.Length ?? 0;
        foreach (var level in _levels)
        {
            most = Math.Max(most, level.Indices.Length);
        }

        // A draft takes about 100 bytes an index and 75 a vertex, and here every index may need a vertex of its own.
        var scratch = new GenScratch((most * 200) + 65_536);
        var levels = new DetailLevel[_levels.Length];
        for (var l = 0; l < levels.Length; l++)
        {
            levels[l] = _levels[l].WithUvs(scratch, charts);
        }

        return new MeshBundle(levels, BoundsMin, BoundsMax, Sphere, Impostor, Physics, Caster?.WithUvs(scratch, charts), Joints);
    }

    private static float Tile(float metresPerTile) => float.IsFinite(metresPerTile) && metresPerTile > 0
        ? metresPerTile
        : throw new ArgumentOutOfRangeException(nameof(metresPerTile), metresPerTile, "A tile must be a positive, finite size.");

    /// <summary>
    /// A copy that ends where it is this small on screen, without an Impostor: for many small things, such as stones, whose reach
    /// then follows their size and every Quality can choose its own.
    /// </summary>
    /// <param name="screenHeight">The share of the screen's height below which nothing is drawn, as
    /// <see cref="DetailLevel.SwitchScreenHeight"/>; above 0. Levels that would hand over below it do so here.</param>
    /// <returns>The copy, with the same bounds and colliders.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="screenHeight"/> is not above 0, or not finite.</exception>
    public MeshBundle EndingAt(float screenHeight)
    {
        if (!(screenHeight > 0 && float.IsFinite(screenHeight)))
        {
            throw new ArgumentOutOfRangeException(nameof(screenHeight), screenHeight, "Expected a finite share of the screen's height above 0.");
        }

        var levels = new DetailLevel[_levels.Length];
        for (var l = 0; l < levels.Length; l++)
        {
            levels[l] = _levels[l].WithSwitchScreenHeight(l == levels.Length - 1 ? screenHeight : Math.Max(_levels[l].SwitchScreenHeight, screenHeight));
        }

        return new MeshBundle(levels, BoundsMin, BoundsMax, Sphere, null, Physics, Caster, Joints);
    }

    /// <summary>Checks the levels against their budgets and makes the bundle.</summary>
    /// <param name="levels">Four levels, finest first, with <see cref="DetailLevel.SwitchScreenHeight"/> falling from level to level.</param>
    /// <param name="budgets">The Recipe's budgets; every level must keep to its own.</param>
    /// <param name="physics">Mass and colliders.</param>
    /// <param name="impostor">The Impostor to bake after Level 3, or none.</param>
    /// <param name="caster">The Caster Level, or none: held to Level 3's budget and inside the levels' bounds.</param>
    /// <param name="joints">
    /// Where a mesh that bends has its bones at rest, such as <c>Skeleton.Joints</c>: then every level's vertices hang on them
    /// (<see cref="MeshDraft.Weigh"/>). It has neither Impostor nor Caster Level, which show a mesh at rest.
    /// </param>
    /// <returns>The bundle.</returns>
    /// <exception cref="ArgumentException">
    /// Not four levels, a level or the Caster Level over its budget, switch heights that rise, or a Caster Level outside the levels'
    /// box; or bones without weights, weights without or past the bones, or bones beside an Impostor or a Caster Level.
    /// </exception>
    public static MeshBundle Create(ReadOnlySpan<DetailLevel> levels, in DetailBudgets budgets, PhysicsDescription physics, ImpostorRequest? impostor = null, DetailLevel? caster = null, ImmutableArray<Vector3> joints = default)
    {
        ArgumentNullException.ThrowIfNull(physics);
        if (levels.Length != LevelCount)
        {
            throw new ArgumentException($"A mesh bundle has {LevelCount} Detail Levels, not {levels.Length}.", nameof(levels));
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < levels.Length; i++)
        {
            var level = levels[i] ?? throw new ArgumentException($"Detail Level {i} is missing.", nameof(levels));
            if (level.Triangles > budgets.Of(i))
            {
                throw new ArgumentException($"Detail Level {i} has {level.Triangles} triangles, over its budget of {budgets.Of(i)}.", nameof(levels));
            }

            if (i > 0 && level.SwitchScreenHeight > levels[i - 1].SwitchScreenHeight)
            {
                throw new ArgumentException(
                    $"Detail Level {i} switches at {level.SwitchScreenHeight} of the screen's height, above Level {i - 1}'s {levels[i - 1].SwitchScreenHeight}: each level must hand over at a smaller size than the one before.",
                    nameof(levels));
            }

            min = new Vector3(Math.Min(min.X, level.BoundsMin.X), Math.Min(min.Y, level.BoundsMin.Y), Math.Min(min.Z, level.BoundsMin.Z));
            max = new Vector3(Math.Max(max.X, level.BoundsMax.X), Math.Max(max.Y, level.BoundsMax.Y), Math.Max(max.Z, level.BoundsMax.Z));
        }

        if (caster is not null)
        {
            if (caster.Triangles > budgets.Of(LevelCount - 1))
            {
                throw new ArgumentException($"The Caster Level has {caster.Triangles} triangles, over Level {LevelCount - 1}'s budget of {budgets.Of(LevelCount - 1)}.", nameof(caster));
            }

            // Inside the levels' box, so the sphere the Views pick levels by and the wind's height stay the levels' own.
            if (caster.BoundsMin.X < min.X || caster.BoundsMin.Y < min.Y || caster.BoundsMin.Z < min.Z || caster.BoundsMax.X > max.X || caster.BoundsMax.Y > max.Y || caster.BoundsMax.Z > max.Z)
            {
                throw new ArgumentException("The Caster Level reaches outside the box around Levels 0 to 3.", nameof(caster));
            }
        }

        joints = joints.IsDefault ? [] : joints;
        if (!joints.IsEmpty && (impostor is not null || caster is not null))
        {
            throw new ArgumentException("A mesh with bones has no Impostor and no Caster Level: both show it at rest, however it bends.", nameof(joints));
        }

        for (var i = 0; i < levels.Length; i++)
        {
            var weights = levels[i].Weights;
            if (weights.IsEmpty != joints.IsEmpty)
            {
                throw new ArgumentException(joints.IsEmpty
                    ? $"Detail Level {i}'s vertices hang on bones: give the bundle their joints."
                    : $"Detail Level {i}'s vertices hang on no bones: give each its BoneWeights with MeshDraft.Weigh.", nameof(joints));
            }

            if (!joints.IsEmpty)
            {
                // Throws for a bone that isn't there.
                _ = new MeshBones(joints, [.. weights]);
            }
        }

        // The sphere around the box: looser than the tightest, but it holds every level and costs nothing to fade.
        var half = new Vector3((max.X - min.X) * 0.5f, (max.Y - min.Y) * 0.5f, (max.Z - min.Z) * 0.5f);
        var radius = MathF.Sqrt((half.X * half.X) + (half.Y * half.Y) + (half.Z * half.Z));
        var sphere = new Vector4(min.X + half.X, min.Y + half.Y, min.Z + half.Z, radius);
        return new MeshBundle(levels.ToArray(), min, max, sphere, impostor, physics, caster, joints);
    }
}

/// <summary>
/// One Detail Level of a <see cref="MeshBundle"/>: a mesh in the Cooked Mesh layout, with Submeshes and Meshlets, its
/// cost, its error and when to switch to the next level. Made by <see cref="MeshDraft.ToDetailLevel"/>.
/// </summary>
[VisualOutput]
public sealed class DetailLevel
{
    private readonly MeshFileVertex[] _vertices;
    private readonly uint[] _indices;
    private readonly MeshFileSubmesh[] _submeshes;
    private readonly MeshFileMeshlet[] _meshlets;
    private readonly uint[] _meshletVertices;
    private readonly byte[] _meshletTriangles;
    private readonly BoneWeights[] _weights;

    internal DetailLevel(
        MeshFileVertex[] vertices,
        uint[] indices,
        MeshFileSubmesh[] submeshes,
        MeshFileMeshlet[] meshlets,
        uint[] meshletVertices,
        byte[] meshletTriangles,
        Vector3 boundsMin,
        Vector3 boundsMax,
        Vector4 sphere,
        float error,
        float switchScreenHeight,
        BoneWeights[]? weights = null)
    {
        _vertices = vertices;
        _weights = weights ?? [];
        _indices = indices;
        _submeshes = submeshes;
        _meshlets = meshlets;
        _meshletVertices = meshletVertices;
        _meshletTriangles = meshletTriangles;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Sphere = sphere;
        Error = error;
        SwitchScreenHeight = switchScreenHeight;
    }

    /// <summary>The vertices, in the Cooked Mesh layout.</summary>
    public ReadOnlySpan<MeshFileVertex> Vertices => _vertices;

    /// <summary>For a mesh that bends, which of <see cref="MeshBundle.Joints"/> each vertex hangs on; empty for any other.</summary>
    public ReadOnlySpan<BoneWeights> Weights => _weights;

    /// <summary>Three per triangle.</summary>
    public ReadOnlySpan<uint> Indices => _indices;

    /// <summary>The draws, one per material slot; <see cref="MeshFileSubmesh.Material"/> is the Generator's slot.</summary>
    public ReadOnlySpan<MeshFileSubmesh> Submeshes => _submeshes;

    /// <summary>The Meshlets.</summary>
    public ReadOnlySpan<MeshFileMeshlet> Meshlets => _meshlets;

    /// <summary>The Meshlets' vertex numbers.</summary>
    public ReadOnlySpan<uint> MeshletVertices => _meshletVertices;

    /// <summary>The Meshlets' triangles, three local vertex numbers each, padded to four bytes per Meshlet.</summary>
    public ReadOnlySpan<byte> MeshletTriangles => _meshletTriangles;

    /// <summary>The least corner of its box.</summary>
    public Vector3 BoundsMin { get; }

    /// <summary>The greatest corner of its box.</summary>
    public Vector3 BoundsMax { get; }

    /// <summary>Its bounding sphere: centre in xyz, radius in w.</summary>
    public Vector4 Sphere { get; }

    /// <summary>Its cost: the triangles it draws.</summary>
    public int Triangles => _indices.Length / 3;

    /// <summary>How far, in metres, it strays from Level 0, as the simplifier measured it; zero for Level 0 and for levels built by rule.</summary>
    public float Error { get; }

    /// <summary>
    /// The switch-distance hint: this level is drawn while the bundle's sphere spans at least this share of the
    /// viewport's height, and the next level (or the Impostor, after Level 3) below it. Zero: never switch away.
    /// </summary>
    /// <remarks>
    /// A share rather than a distance, so it holds for any field of view and resolution. For a next level that strays
    /// by <c>e</c> metres from a bundle <c>d</c> metres across to stay under <c>p</c> pixels on a screen <c>h</c>
    /// pixels tall, switch at <c>p · d / (e · h)</c>.
    /// </remarks>
    public float SwitchScreenHeight { get; }

    /// <summary>The same level with another switch hint, sharing its arrays: for a Generator that learns the next level's error later.</summary>
    internal DetailLevel WithSwitchScreenHeight(float switchScreenHeight) => new(
        _vertices, _indices, _submeshes, _meshlets, _meshletVertices, _meshletTriangles, BoundsMin, BoundsMax, Sphere, Error, switchScreenHeight, _weights);

    // The same level with each vertex's colour from colour, sharing every other array.
    internal DetailLevel Recolour(Func<MeshFileVertex, uint> colour)
    {
        var vertices = new MeshFileVertex[_vertices.Length];
        for (var v = 0; v < vertices.Length; v++)
        {
            vertices[v] = _vertices[v] with { Color = colour(_vertices[v]) };
        }

        return new(vertices, _indices, _submeshes, _meshlets, _meshletVertices, _meshletTriangles, BoundsMin, BoundsMax, Sphere, Error, SwitchScreenHeight, _weights);
    }

    // The same level with texture coordinates from charts: each triangle picks one, and a vertex that triangles of several charts share is
    // split.
    internal DetailLevel WithUvs<TCharts>(GenScratch scratch, TCharts charts)
        where TCharts : IUvCharts
    {
        scratch.Reset();
        var draft = MeshDraft.Take(scratch, _indices.Length, _indices.Length, Math.Max(1, _submeshes.Length));

        // Which vertex of the draft an old one is on each chart; -1 for none yet.
        var count = charts.Count;
        var split = new int[_vertices.Length * count];
        Array.Fill(split, -1);
        foreach (var submesh in _submeshes)
        {
            draft.StartPart(submesh.Material);
            for (var i = (int)submesh.FirstIndex; i < submesh.FirstIndex + submesh.IndexCount; i += 3)
            {
                var chart = charts.Of(_vertices[_indices[i]].Position, _vertices[_indices[i + 1]].Position, _vertices[_indices[i + 2]].Position);
                draft.AddTriangle(Corner(ref draft, i), Corner(ref draft, i + 1), Corner(ref draft, i + 2));

                int Corner(ref MeshDraft mesh, int index)
                {
                    var old = (int)_indices[index];
                    ref var at = ref split[(old * count) + chart];
                    if (at < 0)
                    {
                        ref readonly var vertex = ref _vertices[old];
                        var (uv, tangent) = charts.At(vertex.Position, vertex.Normal, chart);
                        at = mesh.AddVertex(vertex with { TexCoord0 = uv, Tangent = tangent });
                        if (_weights.Length > 0)
                        {
                            mesh.Weigh(at, _weights[old]);
                        }
                    }

                    return at;
                }
            }
        }

        var made = draft.ToDetailLevel(Error, SwitchScreenHeight);

        // The old bounds: a level may leave a buried foot out of its own.
        return new DetailLevel(made._vertices, made._indices, made._submeshes, made._meshlets, made._meshletVertices, made._meshletTriangles, BoundsMin, BoundsMax, Sphere, Error, SwitchScreenHeight, made._weights);
    }

    /// <summary>The level as a Cooked Mesh's content, to write with <see cref="MeshFile.Write"/>. The file has no place for <see cref="Weights"/>.</summary>
    /// <param name="materials">One material per slot its Submeshes name.</param>
    /// <returns>The content, which borrows this level's arrays.</returns>
    public MeshFileContent ToMeshFileContent(ReadOnlySpan<MeshFileMaterial> materials) => new(
        _vertices, _indices, _submeshes, _meshlets, _meshletVertices, _meshletTriangles, materials, [], [], BoundsMin, BoundsMax, Sphere);

    /// <summary>Reads a level back from a Cooked Mesh, such as one written from <see cref="ToMeshFileContent"/>.</summary>
    /// <remarks>
    /// The file's materials, textures and names are left out: its Submeshes' material numbers become the level's slots,
    /// so every Submesh must name one. The error and switch hint are not in the file, so they are given here. Written
    /// again with the same materials, the level gives the same bytes. For frozen content, such as a renderer test's.
    /// </remarks>
    /// <param name="file">The whole Cooked Mesh file.</param>
    /// <param name="error">How far it strays from Level 0, in metres; see <see cref="Error"/>.</param>
    /// <param name="switchScreenHeight">The switch-distance hint; see <see cref="SwitchScreenHeight"/>.</param>
    /// <returns>The level, with its own copies of the file's arrays.</returns>
    /// <exception cref="InvalidDataException">The file is not a valid Cooked Mesh of this <see cref="MeshFile.Version"/>, or a Submesh names no material.</exception>
    /// <example>
    /// <code>
    /// var level = DetailLevel.FromMeshFile(File.ReadAllBytes("tree-level-0.mesh"), switchScreenHeight: 0.5f);
    /// </code>
    /// </example>
    public static DetailLevel FromMeshFile(ReadOnlySpan<byte> file, float error = 0, float switchScreenHeight = 0)
    {
        if (!MeshFile.TryRead(file, out var header, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        foreach (var submesh in MeshFile.Submeshes(file, header))
        {
            if (submesh.Material == MeshFileSubmesh.NoMaterial)
            {
                throw new InvalidDataException("A Submesh of this Cooked Mesh names no material, so it has no slot in a Detail Level. Give every Submesh a material.");
            }
        }

        return new DetailLevel(
            MeshFile.Vertices(file, header).ToArray(),
            MeshFile.Indices(file, header).ToArray(),
            MeshFile.Submeshes(file, header).ToArray(),
            MeshFile.Meshlets(file, header).ToArray(),
            MeshFile.MeshletVertices(file, header).ToArray(),
            MeshFile.MeshletTriangles(file, header).ToArray(),
            header.BoundsMin,
            header.BoundsMax,
            header.Sphere,
            error,
            switchScreenHeight);
    }
}
