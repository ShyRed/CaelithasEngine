using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>A mesh vertex, in the mesh's own axes, in metres; packed to 32 bytes on the GPU.</summary>
/// <param name="Position">The position.</param>
/// <param name="Normal">The unit normal.</param>
/// <param name="Tangent">
/// The unit tangent along +u in xyz and the bitangent's sign in w, as glTF's: bitangent = cross(normal, tangent) * w. A
/// normal map needs it; all zero picks a tangent perpendicular to the normal.
/// </param>
/// <param name="TexCoord">The texture coordinates, (0, 0) at an image's top-left.</param>
/// <param name="Color">
/// For a <see cref="VertexKind.Static"/> mesh, the linear vertex colour as RGBA8 (R in the low byte), multiplying the
/// base colour; white by default. The Anime Shading Preset reads its alpha as the shadow threshold: 1 puts the
/// terminator where the surface turns from the light, 0 keeps the vertex in shade. For a <see cref="VertexKind.Foliage"/> mesh, its wind word: branch weight, phase,
/// flutter and size.
/// </param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshVertex(float3 Position, float3 Normal, float4 Tangent = default, float2 TexCoord = default, uint Color = uint.MaxValue);

/// <summary>What a mesh's vertices carry beside position, normal, tangent and texture coordinates: one pipeline each.</summary>
public enum VertexKind
{
    /// <summary>A vertex colour: props, rocks, buildings, imported meshes.</summary>
    Static = 0,

    /// <summary>A wind word instead of the colour, which the foliage pipeline animates by (M3 slice 17): trees, bushes, grass.</summary>
    Foliage = 1,
}

// mesh.slang's vertex input: 32 bytes. Normal and tangent are octahedral snorm16 pairs; the tangent's x keeps the
// bitangent's sign in its low bit (set: negative).
[StructLayout(LayoutKind.Sequential, Size = Bytes)]
internal readonly struct PackedVertex
{
    public const int Bytes = 32;

    public readonly float3 Position;
    public readonly uint Normal;
    public readonly uint Tangent;
    public readonly float2 TexCoord;
    public readonly uint Color;

    public PackedVertex(float3 position, float3 normal, float4 tangent, float2 texCoord, uint color)
    {
        Position = position;
        TexCoord = texCoord;
        Color = color;
        var n = Unit(normal, new float3(0, 0, 1));
        Normal = Octahedral(n);
        var t = new float3(tangent.X, tangent.Y, tangent.Z);
        t -= n * Dot(n, t);
        if (!(Dot(t, t) > 1e-12f))
        {
            // Any direction across the normal.
            t = MathF.Abs(n.X) < 0.9f ? new float3(1, 0, 0) : new float3(0, 1, 0);
            t -= n * Dot(n, t);
        }

        Tangent = (Octahedral(Unit(t, new float3(1, 0, 0))) & ~1u) | (tangent.W < 0 ? 1u : 0u);
    }

    // mesh.slang's octahedral decode of a packed pair, as the shader runs it.
    public static float3 Decode(uint packed)
    {
        var e = new float2(Math.Max((short)(ushort)packed / 32767f, -1f), Math.Max((short)(ushort)(packed >> 16) / 32767f, -1f));
        var v = new float3(e.X, e.Y, 1 - MathF.Abs(e.X) - MathF.Abs(e.Y));
        var t = Math.Clamp(-v.Z, 0f, 1f);
        v = new float3(v.X + (v.X >= 0 ? -t : t), v.Y + (v.Y >= 0 ? -t : t), v.Z);
        return Unit(v, new float3(0, 0, 1));
    }

    private static uint Octahedral(float3 n)
    {
        var sum = MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z);
        var x = n.X / sum;
        var y = n.Y / sum;
        if (n.Z < 0)
        {
            (x, y) = ((1 - MathF.Abs(y)) * (x >= 0 ? 1 : -1), (1 - MathF.Abs(x)) * (y >= 0 ? 1 : -1));
        }

        return Snorm16(x) | (Snorm16(y) << 16);
    }

    private static uint Snorm16(float value) => (uint)(ushort)(short)MathF.Round(Math.Clamp(value, -1f, 1f) * 32767f);

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float3 Unit(float3 v, float3 fallback)
    {
        var length2 = Dot(v, v);
        return length2 > 0 && float.IsFinite(length2) ? v * (1 / MathF.Sqrt(length2)) : fallback;
    }
}

/// <summary>One Detail Level of a mesh: a run of its indices, and the height on screen below which the next level takes over.</summary>
/// <param name="FirstIndex">Its first index, a multiple of 3.</param>
/// <param name="IndexCount">Its indices, three per triangle.</param>
/// <param name="SwitchScreenHeight">
/// The mesh's bounding sphere's height on screen, as a fraction of the screen's height, below which the next level
/// draws instead; below the last level's, the mesh is not drawn (an Impostor takes over there). Falls from level to level.
/// </param>
public readonly record struct MeshDetailLevel(int FirstIndex, int IndexCount, float SwitchScreenHeight);

/// <summary>Triangles on the GPU: vertices and 32-bit indices, wound counter-clockwise seen from the front, in one to four Detail Levels.</summary>
/// <remarks>
/// <para>
/// Create one with <see cref="Renderer.CreateMesh(ReadOnlySpan{MeshVertex}, ReadOnlySpan{uint})"/>: the next Frame
/// copies it into the renderer's one mesh buffer, which holds every mesh. Or load a cooked mesh with
/// <c>game.Assets.Load&lt;Mesh&gt;("props/barrel.mesh")</c>: it streams in through the Staging Ring, and the renderer
/// owns it, evicts it when no View drew it and the mesh budget runs short, and streams it in again when one draws it
/// (<see cref="IsResident"/>). A cooked mesh has one Detail Level, so a mesh that is drawn is never evicted. Draw
/// either with <see cref="Renderer.AddMesh(Mesh, UniversePosition)"/>. Front faces wind counter-clockwise as glTF's do;
/// back faces are culled.
/// </para>
/// <para>Owned by the main thread. Disposing a created mesh waits for the GPU to go idle, so do it outside the Frame, rarely.</para>
/// </remarks>
public sealed unsafe class Mesh : IDisposable
{
    private readonly MeshDetailLevel[] _levels;
    private readonly Material[] _materials;
    private System.Collections.ObjectModel.ReadOnlyCollection<Material>? _readOnlyMaterials;

    // Each Detail Level's run of each Submesh, level by level: (first index, index count), a count of 0 for a Submesh
    // a level lacks.
    private readonly (int First, int Count)[] _draws;

    // The Caster Level's run (MeshBundle.Caster), every Submesh of it at once as it draws depth only; a count of 0 for
    // none. Only the sun's cached cascades draw it.
    private readonly (int First, int Count) _caster;
    private MeshBuffer? _buffer;
    private bool _disposed;

    // Per Detail Level of a mesh with bones, the run of vertices that it and the coarser ones draw.
    private readonly (int First, int Count)[] _held = [];

    // The vertex kind of a PosedShape's mesh, which no caller names: Static's vertices, and each one's place in the last Frame
    // for the pre-pass (mesh.slang's KindPosed).
    internal const VertexKind Posed = (VertexKind)2;

    internal Mesh(MeshBuffer buffer, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshDetailLevel> levels, Material material, VertexKind kind, MeshBones? bones = null)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (kind is not (VertexKind.Static or VertexKind.Foliage))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A mesh's vertices are Static or Foliage.");
        }

        if (vertices.IsEmpty || indices.IsEmpty || indices.Length % 3 != 0)
        {
            throw new ArgumentException(
                $"A mesh needs vertices and whole triangles: {vertices.Length} vertices and {indices.Length} indices, which must be a multiple of 3.",
                nameof(indices));
        }

        foreach (var index in indices)
        {
            if (index >= (uint)vertices.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(indices), index, $"An index must name one of the {vertices.Length} vertices.");
            }
        }

        if (bones is not null && bones.Weights.Length != vertices.Length)
        {
            throw new ArgumentException($"A mesh with bones needs one BoneWeights a vertex: {bones.Weights.Length} for {vertices.Length} vertices.", nameof(bones));
        }

        _levels = CheckLevels(levels, indices.Length);
        _materials = [material];
        _draws = new (int, int)[_levels.Length];
        for (var i = 0; i < _levels.Length; i++)
        {
            _draws[i] = (_levels[i].FirstIndex, _levels[i].IndexCount);
        }

        Name = default;
        VertexKind = kind;
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        Sphere = SphereAround(vertices);
        _buffer = buffer;
        var packed = new PackedVertex[vertices.Length];
        var top = 0f;
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            packed[i] = new PackedVertex(v.Position, v.Normal, v.Tangent, v.TexCoord, v.Color);
            top = MathF.Max(top, v.Position.Y);
        }

        WindHeight = top;

        if (bones is not null)
        {
            Bones = bones;
            BoneSpheres = PosedShape.SpheresOf(bones, vertices);
            _held = HeldRuns(indices);
        }

        buffer.Create(
            this, MemoryMarshal.AsBytes(packed.AsSpan()), MemoryMarshal.AsBytes(indices),
            bones is not null ? MemoryMarshal.AsBytes(bones.Weights.AsSpan()) : HasRadii ? VertexRadii.Of(packed, indices) : []);
    }

    // The shape a pose gives a mesh with bones (PosedShape): its triangles, levels and materials, and vertices of its own.
    internal Mesh(Mesh source, MeshBuffer buffer, PosedShape shape)
    {
        Shape = shape;
        VertexKind = Posed;
        VertexCount = source.VertexCount;
        IndexCount = source.IndexCount;
        Sphere = source.Sphere;
        _levels = source._levels;
        _draws = source._draws;
        _materials = source._materials;
        _buffer = buffer;
        buffer.Register(this);
    }

    // A procedural mesh bundle: its Detail Levels one after another in one run of vertices and indices, each level's
    // Submeshes drawn with the material their slot names, and its Impostor, if it asks for one, baked on first use.
    // A run of levels that are the same object (a bush's far mesh is Levels 1 to 3) is one level, uploaded once and
    // switching at the run's last height, so it is never drawn twice across a Fade Band.
    // Levels before finestLevel are not uploaded: each keeps its number and its switch height, which far biases and shadow
    // casters go by, and draws the indices of the finest one that is there.
    internal Mesh(MeshBuffer buffer, MeshBundle bundle, ReadOnlySpan<Material> materials, VertexKind kind, int finestLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if ((uint)finestLevel >= MeshBundle.LevelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(finestLevel), finestLevel, $"A mesh bundle has Detail Levels 0 to {MeshBundle.LevelCount - 1}.");
        }

        if (kind is not (VertexKind.Static or VertexKind.Foliage))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A mesh's vertices are Static or Foliage.");
        }

        if (materials.IsEmpty)
        {
            throw new ArgumentException("A mesh bundle needs a material for each slot its Submeshes name.", nameof(materials));
        }

        foreach (var material in materials)
        {
            ArgumentNullException.ThrowIfNull(material, nameof(materials));
        }

        var bundleLevels = bundle.Levels;
        var finest = finestLevel;
        while (finest > 0 && ReferenceEquals(bundleLevels[finest], bundleLevels[finest - 1]))
        {
            finest--;
        }

        var vertexCount = 0;
        var indexCount = 0;
        var levelCount = 0;
        for (var l = 0; l < bundleLevels.Length; l++)
        {
            if (l > 0 && ReferenceEquals(bundleLevels[l], bundleLevels[l - 1]))
            {
                continue;
            }

            vertexCount += l < finest ? 0 : bundleLevels[l].Vertices.Length;
            indexCount += l < finest ? 0 : bundleLevels[l].Indices.Length;
            levelCount++;
        }

        var caster = bundle.Caster;
        if (caster is not null)
        {
            vertexCount += caster.Vertices.Length;
            indexCount += caster.Indices.Length;
        }

        var packed = new PackedVertex[vertexCount];
        var indices = new uint[indexCount];
        _levels = new MeshDetailLevel[levelCount];
        _materials = materials.ToArray();
        _draws = new (int, int)[levelCount * _materials.Length];
        var isBent = !bundle.Joints.IsEmpty;
        if (isBent && kind != VertexKind.Static)
        {
            throw new ArgumentException("A mesh that bends is Static: its bones move it, not the wind.", nameof(kind));
        }

        var rest = new MeshVertex[isBent ? vertexCount : 0];
        var weights = System.Collections.Immutable.ImmutableArray.CreateBuilder<BoneWeights>(isBent ? vertexCount : 0);
        var firstVertex = 0;
        var firstIndex = 0;
        var unique = -1;
        for (var l = 0; l < bundleLevels.Length; l++)
        {
            var level = bundleLevels[l];
            if (l > 0 && ReferenceEquals(level, bundleLevels[l - 1]))
            {
                _levels[unique] = _levels[unique] with { SwitchScreenHeight = level.SwitchScreenHeight };
                continue;
            }

            unique++;
            if (l < finest)
            {
                // The finest one there comes first in the buffer.
                _levels[unique] = new MeshDetailLevel(0, bundleLevels[finest].Indices.Length, level.SwitchScreenHeight);
                continue;
            }

            foreach (var v in level.Vertices)
            {
                packed[firstVertex++] = new PackedVertex(
                    new float3(v.Position.X, v.Position.Y, v.Position.Z), new float3(v.Normal.X, v.Normal.Y, v.Normal.Z),
                    new float4(v.Tangent.X, v.Tangent.Y, v.Tangent.Z, v.Tangent.W), new float2(v.TexCoord0.X, v.TexCoord0.Y), v.Color);
            }

            var levelVertices = level.Vertices.Length;
            var baseVertex = (uint)(firstVertex - levelVertices);
            weights.AddRange(level.Weights);
            for (var i = (int)baseVertex; i < rest.Length && i < firstVertex; i++)
            {
                rest[i] = new MeshVertex(packed[i].Position, default);
            }

            var levelIndices = level.Indices;
            for (var i = 0; i < levelIndices.Length; i++)
            {
                indices[firstIndex + i] = levelIndices[i] + baseVertex;
            }

            foreach (var submesh in level.Submeshes)
            {
                if (submesh.Material >= (uint)_materials.Length)
                {
                    throw new ArgumentException(
                        $"Level {l} has a Submesh in material slot {submesh.Material}, but {_materials.Length} materials were given.", nameof(materials));
                }

                ref var draw = ref _draws[(unique * _materials.Length) + (int)submesh.Material];
                if (draw.Count != 0)
                {
                    throw new ArgumentException($"Level {l} has two Submeshes in material slot {submesh.Material}.", nameof(bundle));
                }

                draw = (firstIndex + (int)submesh.FirstIndex, (int)submesh.IndexCount);
            }

            _levels[unique] = new MeshDetailLevel(firstIndex, levelIndices.Length, level.SwitchScreenHeight);
            firstIndex += levelIndices.Length;
            for (var before = 0; l == finest && before < unique; before++)
            {
                _draws.AsSpan(unique * _materials.Length, _materials.Length).CopyTo(_draws.AsSpan(before * _materials.Length));
            }
        }

        // The Caster Level after the levels, its runs apart: the Views never pick it.
        if (caster is not null)
        {
            var baseVertex = (uint)firstVertex;
            foreach (var v in caster.Vertices)
            {
                packed[firstVertex++] = new PackedVertex(
                    new float3(v.Position.X, v.Position.Y, v.Position.Z), new float3(v.Normal.X, v.Normal.Y, v.Normal.Z),
                    new float4(v.Tangent.X, v.Tangent.Y, v.Tangent.Z, v.Tangent.W), new float2(v.TexCoord0.X, v.TexCoord0.Y), v.Color);
            }

            var casterIndices = caster.Indices;
            for (var i = 0; i < casterIndices.Length; i++)
            {
                indices[firstIndex + i] = casterIndices[i] + baseVertex;
            }

            _caster = (firstIndex, casterIndices.Length);
            firstIndex += casterIndices.Length;
        }

        if (bundle.Impostor is { } request)
        {
            if (!Bakeable(request))
            {
                throw new ArgumentException(
                    $"The renderer bakes Impostors of 2 to {ImpostorFrames.MaxViews} views a side in a square atlas of 64 to 8192 texels, a power of two, " +
                    $"with at least 4 texels a view and albedo with coverage and normal with depth, not {request}.",
                    nameof(bundle));
            }

            Impostor = new MeshImpostor(request, bundleLevels[finest]);
        }

        Name = default;
        VertexKind = kind;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        Sphere = new float4(bundle.Sphere.X, bundle.Sphere.Y, bundle.Sphere.Z, bundle.Sphere.W);
        WindHeight = MathF.Max(bundle.BoundsMax.Y, 0);
        _buffer = buffer;
        if (isBent)
        {
            Bones = new MeshBones(bundle.Joints, weights.MoveToImmutable());
            BoneSpheres = PosedShape.SpheresOf(Bones, rest);
            _held = HeldRuns(indices);
        }

        // Without the Caster Level, which no View draws.
        buffer.Create(
            this, MemoryMarshal.AsBytes(packed.AsSpan()), MemoryMarshal.AsBytes(indices.AsSpan()),
            Bones is { } bones ? MemoryMarshal.AsBytes(bones.Weights.AsSpan()) : HasRadii ? VertexRadii.Of(packed, indices.AsSpan(0, indexCount - _caster.Count)) : []);
    }

    // A cooked mesh, loaded on a Streaming worker: not resident until GpuStreaming uploads data, its vertices then its
    // indices, and the mesh buffer takes it.
    // One Detail Level of one or more Submeshes, each drawn with Material.Default until the main thread resolves the
    // cooked materials into Materials (MaterialTable.Resolve).
    internal Mesh(AssetName name, AssetReader reader, int vertexCount, int indexCount, float4 sphere, byte[] data, (int First, int Count)[] submeshes, CookedMaterials? materials)
    {
        Name = name;
        Reader = reader;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        Sphere = sphere;
        _levels = [new MeshDetailLevel(0, indexCount, 0)];
        _draws = submeshes;
        _materials = new Material[submeshes.Length];
        Array.Fill(_materials, Material.Default);
        Cooked = materials;
        Pending = data;
        IsStreamed = true;
        Work = new MeshWork(this);
        Upload = new MeshUpload(this);
    }

    // A CPU Scatter variant slot's row (CpuScatterLayers): no data of its own. Its instances draw what ViewPass resolves
    // each Frame, its own mesh once that is resident, else a resident Stand-in, else nothing, fading over an arrival.
    internal Mesh(VertexKind kind)
    {
        IsProxy = true;
        VertexKind = kind;
        _levels = [];
        _draws = [];
        _materials = [];
    }

    /// <summary>The Asset name of a loaded mesh; empty for a created one.</summary>
    public AssetName Name { get; }

    /// <summary>How many vertices it has, its Caster Level's included.</summary>
    public int VertexCount { get; }

    /// <summary>How many indices it has: three per triangle, over all its Detail Levels and its Caster Level.</summary>
    public int IndexCount { get; }

    /// <summary>Its Detail Levels, finest first: one for a loaded mesh or one created without levels.</summary>
    public ReadOnlySpan<MeshDetailLevel> DetailLevels => _levels;

    /// <summary>What its vertices carry, which picks its pipeline: <see cref="VertexKind.Static"/> for a loaded mesh.</summary>
    public VertexKind VertexKind { get; }

    /// <summary>
    /// How stiff a <see cref="VertexKind.Foliage"/> mesh is in the <see cref="Wind"/>, as a tree Recipe's
    /// <c>WindStiffness</c>: 1 by default, higher sways less, under 0.1 sways as 0.1 does, and 0 or less does not move.
    /// A Static mesh never moves.
    /// </summary>
    public float WindStiffness { get; set; } = 1;

    // Its bones and weights, for a mesh that bends, and around what hangs on each bone a sphere at rest (PosedShape.SpheresOf).
    internal MeshBones? Bones { get; }

    internal float4[] BoneSpheres { get; } = [];

    /// <summary>How many bones it bends by: <see cref="MeshInstance.SetPose"/> takes as many. 0 for a mesh that doesn't bend.</summary>
    public int BoneCount => Bones?.Joints.Length ?? 0;

    // The shape it is of a mesh with bones; null for any other mesh.
    internal PosedShape? Shape { get; }

    // The run of vertices Detail Level level and the coarser ones draw.
    internal (int First, int Count) HeldFrom(int level) => _held[level];

    // What a draw adds to its indices, and where they start: a shape's are its source's.
    internal int VertexOffset => Shape?.VertexOffset ?? (int)Placement.Start;

    internal long IndexStart => ((Shape?.Source ?? this).Placement.Start + VertexCount) * (MeshBuffer.UnitBytes / sizeof(uint));

    // Its top above its origin in its own axes, at least 0: the trunk bends by a vertex's height over it.
    internal float WindHeight { get; }

    /// <summary>
    /// Each Submesh's material: one for a created mesh; for a loaded mesh, one per glTF primitive, <see cref="Material.Default"/>
    /// until the mesh is resident and its textures are named.
    /// </summary>
    public IReadOnlyList<Material> Materials => _readOnlyMaterials ??= Array.AsReadOnly(_materials);

    // Submeshes per Detail Level.
    internal int SubmeshCount => _materials.Length;

    // Detail Level level's run of Submesh submesh.
    internal (int First, int Count) Draw(int level, int submesh) => _draws[(level * _materials.Length) + submesh];

    internal Material[] MaterialSlots => _materials;

    // Whether it has a Caster Level (MeshBundle.Caster), and that level's run of indices, all its Submeshes.
    internal bool HasCaster => _caster.Count != 0;

    internal (int First, int Count) CasterDraw => _caster;

    /// <summary>
    /// Swaps every Submesh's material at once, from the next Frame: such as a Ladder's fine maps in place of its coarse
    /// rung (<see cref="Material.Coarse"/>), once the fine textures are resident (<see cref="Texture.IsResident"/>), so the
    /// swap shows the fine texture's tail, the same 64² as the coarse rung, and sharpens as its levels stream in.
    /// </summary>
    /// <remarks>Its Impostor bakes from the materials it has when its textures are whole and none is coarse; one whose
    /// bake already began bakes and keeps the materials it began with. While it waits, a small Impostor of the coarse
    /// materials draws in its place, which is never cached.</remarks>
    /// <param name="materials">One per Submesh, as many as <see cref="Materials"/> holds.</param>
    /// <exception cref="ArgumentException">Another count of materials, or a null one.</exception>
    /// <exception cref="ObjectDisposedException">The mesh was disposed of.</exception>
    public void SetMaterials(ReadOnlySpan<Material> materials)
    {
        ThrowIfDisposed();
        if (materials.Length != _materials.Length)
        {
            throw new ArgumentException($"The mesh has {_materials.Length} Submeshes and {materials.Length} materials were given.", nameof(materials));
        }

        foreach (var material in materials)
        {
            ArgumentNullException.ThrowIfNull(material, nameof(materials));
        }

        materials.CopyTo(_materials);
    }

    // A variant slot's row (CpuScatterLayers), never resident: what it draws is resolved each Frame (ViewPass.ResolveProxies).
    internal bool IsProxy { get; }

    // A slot's own mesh, once set, and the sibling of its species that stands in for it meanwhile.
    internal Mesh? Own;
    internal Mesh? StandIn;

    // What the slot draws this Frame, what it drew before the last change, the change's time (the content's clock), and
    // this Frame's arrival threshold (InstanceCull.ArrivalThreshold), 0 once the fade is over.
    internal Mesh? Target;
    internal Mesh? Previous;
    internal long ArrivedAt;
    internal byte Arrival;

    // How many placed instances name this slot's row: a change with none placed shows nobody a fade.
    internal long Placed;

    // The factor on the switch heights of its row: a PosedShape's and a BiasedRows' row's, by MeshInstance.DetailBias.
    internal float SwitchScale = 1;

    // How much a View wants its Impostor this Frame, for the bake order: its largest projected size, then its instances.
    internal long BakeFrame = -1;
    internal float WantedSize;
    internal int WantedCount;

    // Its Impostor, for a mesh bundle that asked for one: baked on first use, drawn past its last level once ready.
    internal MeshImpostor? Impostor { get; }

    /// <summary>
    /// Whether what draws past its last Detail Level is settled: true for a mesh that asked for no Impostor, once its
    /// Impostor's full bake is done and both textures are on the GPU, or when that bake failed and a quick Impostor or its
    /// last level draws instead; false while the full Impostor waits or bakes, even if a quick one draws meanwhile.
    /// </summary>
    public bool IsImpostorSettled => Impostor is null or { State: ImpostorState.Ready or ImpostorState.Failed };

    // A loaded mesh's glTF materials, until the main thread made Materials of them.
    internal CookedMaterials? Cooked;

    // The last Frame a View drew an instance of it: its materials want their textures.
    internal long UsedFrame = -1;

    /// <summary>Whether it is in the GPU's mesh buffer, so Views draw it: from the next Frame for a created mesh, while streamed in for a loaded one.</summary>
    /// <remarks>Views draw the loader's fallback, a unit cube, for a mesh that is not resident.</remarks>
    public bool IsResident => Placement.Exists && Shape is not { Source.IsResident: false };

    // A sphere around every vertex, in the mesh's axes: xyz centre, w radius. A shape's follows its pose.
    internal float4 Sphere { get; set; }

    // Where it lies in the mesh buffer, in vertex-sized units: its vertices, its indices, then its radii or Bone Weights, if it
    // has any. A shape's holds only vertices.
    internal MeshPlacement Placement;

    internal long IndexUnits => (((long)IndexCount * sizeof(uint)) + MeshBuffer.UnitBytes - 1) / MeshBuffer.UnitBytes;

    // Whether it carries a radius per vertex (VertexRadii), so its Anime outline goes by each branch's own thickness:
    // a created Foliage mesh, whose sphere says nothing of its branches. A loaded mesh is Static.
    internal bool HasRadii => VertexKind == VertexKind.Foliage && !IsProxy;

    // The first unit of its radii; 0, which is always a vertex, for none.
    internal long RadiiStart => HasRadii ? ExtraStart : 0;

    // What follows its indices, from a unit of its own on: a radius or a BoneWeights a vertex.
    internal long ExtraStart => Placement.Start + VertexCount + IndexUnits;

    internal long ExtraBytes => HasRadii ? VertexCount : Bones is not null ? (long)VertexCount * WeightBytes : 0;

    internal const int WeightBytes = 8;

    // Its row in the mesh table, -1 until the mesh buffer registered it on the main thread.
    internal int Row = -1;

    // The bytes vertices and indices take together.
    internal long DataBytes => ((long)VertexCount * PackedVertex.Bytes) + ((long)IndexCount * sizeof(uint));

    internal bool IsStreamed { get; }

    // GPU state of a loaded mesh, owned by the main thread through GpuStreaming: the bytes it counts against the mesh
    // budget while resident or uploading.
    internal long ResidentBytes;
    internal long WantedFrame = -1;
    internal bool Failed;

    // No new read before this Frame: set when the GPU had no memory for the last one.
    internal long RetryFrame;

    // The loader's data, uploaded first and then dropped; later uploads read the mesh again.
    internal byte[]? Pending;

    internal AssetReader? Reader { get; }

    internal MeshWork? Work { get; }

    internal MeshUpload? Upload { get; }

    /// <summary>Waits for the GPU to go idle, then frees its part of the mesh buffer and its Impostor's textures. Remove its <see cref="MeshInstance"/>s first.</summary>
    /// <remarks>Its materials stay, as other meshes may share them: give those back with <see cref="Renderer.RemoveMaterial"/>.</remarks>
    /// <exception cref="InvalidOperationException">The mesh was loaded: the renderer owns it.</exception>
    public void Dispose()
    {
        if (IsStreamed)
        {
            throw new InvalidOperationException($"The mesh '{Name}' was loaded as an Asset, so the renderer owns and frees it. Dispose only meshes from Renderer.CreateMesh.");
        }

        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _buffer!.Gpu.WaitIdle();
        _buffer.Delete(this);
        _buffer = null;
    }

    // A shape of its own for an instance, not posed yet.
    internal PosedShape NewShape()
    {
        ThrowIfDisposed();
        return new PosedShape(this, _buffer!);
    }

    // A slot's row given back, with no data to wait for: a Frame in flight reads its own copy of the mesh table.
    internal void ReleaseProxy(MeshBuffer buffer)
    {
        _disposed = true;
        Own = StandIn = Target = Previous = null;
        buffer.Delete(this);
    }

    /// <inheritdoc/>
    public override string ToString() => IsStreamed ? $"{Name} ({IndexCount / 3} triangles, {(IsResident ? "resident" : "not resident")})" : $"{IndexCount / 3} triangles";

    internal bool IsDisposed => _disposed;

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    // From the last level back: the least run of vertices that holds each level and those after it.
    private (int First, int Count)[] HeldRuns(ReadOnlySpan<uint> indices)
    {
        var runs = new (int First, int Count)[_levels.Length];
        var (least, most) = (int.MaxValue, 0);
        for (var level = _levels.Length - 1; level >= 0; level--)
        {
            foreach (var index in indices.Slice(_levels[level].FirstIndex, _levels[level].IndexCount))
            {
                (least, most) = (Math.Min(least, (int)index), Math.Max(most, (int)index));
            }

            runs[level] = (least, most - least + 1);
        }

        return runs;
    }

    private static MeshDetailLevel[] CheckLevels(ReadOnlySpan<MeshDetailLevel> levels, int indexCount)
    {
        if (levels.IsEmpty)
        {
            return [new MeshDetailLevel(0, indexCount, 0)];
        }

        if (levels.Length > InstanceCull.MaxLevels)
        {
            throw new ArgumentException($"A mesh has at most {InstanceCull.MaxLevels} Detail Levels, not {levels.Length}.", nameof(levels));
        }

        for (var i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            if (level.FirstIndex < 0 || level.IndexCount <= 0 || level.FirstIndex % 3 != 0 || level.IndexCount % 3 != 0 || level.FirstIndex + (long)level.IndexCount > indexCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(levels), level, $"Detail Level {i} must be whole triangles within the {indexCount} indices.");
            }

            if (!(level.SwitchScreenHeight >= 0) || (i > 0 && level.SwitchScreenHeight > levels[i - 1].SwitchScreenHeight))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(levels), level, $"Detail Level {i} switches at {level.SwitchScreenHeight}: switch heights are 0 or more and fall from level to level.");
            }
        }

        return levels.ToArray();
    }

    // Whether the renderer bakes this request: views a side that the mesh row's word holds, a power-of-two atlas with
    // at least 4 texels a view, and the two channels its shaders read.
    private static bool Bakeable(in ImpostorRequest request)
    {
        const ImpostorChannels Needed = ImpostorChannels.AlbedoCoverage | ImpostorChannels.NormalDepth;
        return request.Views is >= 2 and <= ImpostorFrames.MaxViews && request.AtlasSize is >= 64 and <= 8192 &&
            System.Numerics.BitOperations.IsPow2(request.AtlasSize) && request.AtlasSize / request.Views >= 4 &&
            (request.Channels & Needed) == Needed && Enum.IsDefined(request.Layout);
    }

    // The box's centre and the farthest vertex from it: looser than the tightest sphere, and the cull needs no more.
    private static float4 SphereAround(ReadOnlySpan<MeshVertex> vertices)
    {
        var min = vertices[0].Position;
        var max = min;
        foreach (var v in vertices)
        {
            min = new float3(Math.Min(min.X, v.Position.X), Math.Min(min.Y, v.Position.Y), Math.Min(min.Z, v.Position.Z));
            max = new float3(Math.Max(max.X, v.Position.X), Math.Max(max.Y, v.Position.Y), Math.Max(max.Z, v.Position.Z));
        }

        var centre = (min + max) * 0.5f;
        var radius2 = 0f;
        foreach (var v in vertices)
        {
            var d = v.Position - centre;
            radius2 = Math.Max(radius2, (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));
        }

        // A float step more, so rounding never leaves a vertex outside.
        return new float4(centre, MathF.BitIncrement(MathF.Sqrt(radius2)));
    }
}

// Where a mesh lies in the mesh buffer, in units of one vertex: VertexCount units of vertices, then its indices
// rounded up to whole units, then a Foliage mesh's radii or a bending mesh's Bone Weights, rounded up too. Its draws start at vertex Start and at index (Start + VertexCount) * 6.
internal readonly record struct MeshPlacement(long Start, long Units)
{
    public bool Exists => Units > 0;
}

/// <summary>A mesh placed in the Universe: drawn by every View until it is removed.</summary>
/// <remarks>
/// <para>
/// Each View culls it on the GPU against its frustum and draws it in the Detail Level its height on screen picks, with
/// every other instance of its mesh in one indirect draw. Its position, rotation and scale reach the GPU each Frame as
/// one camera-relative transform worked in double; its mesh and albedo only when they change.
/// </para>
/// <para>
/// Add one with <see cref="Renderer.AddMesh(Mesh, UniversePosition)"/>, or with <see cref="Renderer.AddMesh(Handle{Mesh}, UniversePosition)"/>
/// to draw whatever a handle holds. Owned by the main thread: set its position each Frame to move it. Its
/// <see cref="Position"/>'s frame needs a path to each camera's frame through <see cref="Renderer.Frames"/>, unless the
/// two are the same frame.
/// </para>
/// </remarks>
public sealed class MeshInstance
{
    private readonly Mesh? _mesh;
    private readonly Handle<Mesh> _handle;

    internal MeshInstance(Mesh mesh, UniversePosition position)
    {
        _mesh = mesh;
        Position = position;
    }

    internal MeshInstance(Handle<Mesh> handle, UniversePosition position)
    {
        _handle = handle;
        Position = position;
    }

    /// <summary>The mesh it draws: for an instance of a handle, what the handle holds now, its fallback until the mesh loaded.</summary>
    public Mesh Mesh => _mesh ?? _handle.Value;

    /// <summary>Its origin: where the mesh's own (0, 0, 0) is.</summary>
    public UniversePosition Position { get; set; }

    /// <summary>The turn from the mesh's axes into its frame's axes.</summary>
    public doubleQuat Rotation { get; set; } = doubleQuat.Identity;

    /// <summary>Its uniform scale.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>Its tint: multiplies its materials' base colour per channel, 0 to 1, drawn to 10 bits. White by default.</summary>
    public float3 Albedo { get; set; } = new(1, 1, 1);

    /// <summary>How much sooner it switches to coarser Detail Levels than the rest of the picture, on the scale of
    /// <see cref="RenderingSettings.DetailBias"/> and added to it: each step below 0 doubles the distance of all its switches, each
    /// above 0 halves it. 0 by default.</summary>
    /// <remarks>
    /// <para>For what a player looks at closely, such as their own figure, on a Graphics Quality that saves on everything else; or above 0 for what
    /// only fills the background. The sum of both counts from -4, sixteen times as far, to 3, an eighth.</para>
    /// <para>All its switches move alike, so they keep their order: the fades between its levels and where its Impostor begins follow. Its shadow
    /// doesn't, as a shadow map's Detail Level never goes by the size on screen.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value isn't finite.</exception>
    /// <example>
    /// <code>
    /// hero.DetailBias = -2;   // its finest level four times as far
    /// </code>
    /// </example>
    public float DetailBias
    {
        get;
        set => field = float.IsFinite(value) ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "A detail bias is a finite number of steps, such as -1 for twice as far.");
    }

    /// <summary>Bends its mesh into this pose, from the next Frame on until the next pose. Call it each Frame the pose changes, before the renderer's.</summary>
    /// <remarks>
    /// <para>
    /// The mesh is one with bones (<see cref="Renderer.CreateMesh(ReadOnlySpan{MeshVertex}, ReadOnlySpan{uint}, ReadOnlySpan{MeshDetailLevel}, Material, MeshBones)"/>).
    /// Until the first pose it draws at rest and costs what any mesh costs. Its shadow, its motion and its bounds follow the pose. The
    /// GPU bends it once a Frame, whatever the number of Views and shadow maps, and only the Detail Levels that may show; a pose
    /// that is the same as the last costs nothing. Allocates nothing after the first.
    /// </para>
    /// </remarks>
    /// <param name="bones">Where each bone is, in the mesh's own axes, such as a <c>Pose</c>'s <see cref="Pose.Bones"/>.</param>
    /// <exception cref="InvalidOperationException">The mesh has no bones.</exception>
    /// <exception cref="ArgumentException">The mesh has another number of bones, or one is nowhere.</exception>
    /// <example>
    /// <code>
    /// var snake = renderer.AddMesh(snakeMesh, position);
    /// snake.SetPose(pose.Bones);
    /// </code>
    /// </example>
    [HotPath]
    public void SetPose(ReadOnlySpan<BoneTransform> bones)
    {
        if (Shape is null)
        {
            var mesh = Mesh;
            if (mesh.Bones is null)
            {
                ThrowNoBones(mesh);
            }

            // Removed: nothing draws it.
            if (Slot < 0)
            {
                return;
            }

            Shape = mesh.NewShape();
        }

        Shape.SetPose(bones);
    }

    /// <summary>Says that it is somewhere else at once, as after a teleport: the next Frame shows it with no motion, neither of its move nor of its new pose.</summary>
    /// <remarks>Set its new position, rotation and pose in the same Frame. Without it, a jump counts as a move at great speed, which leaves a streak.</remarks>
    /// <example>
    /// <code>
    /// animal.Position = elsewhere;
    /// animal.SetPose(pose.Bones);
    /// animal.Cut();
    /// </code>
    /// </example>
    public void Cut() => IsCut = true;

    // Until the next Frame is prepared (ViewPass.PreparePosing).
    internal bool IsCut;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNoBones(Mesh mesh) => throw new InvalidOperationException(
        $"The mesh '{mesh}' has no bones, so no pose bends it. Give Renderer.CreateMesh its MeshBones.");

    // Its own bent shape, from its first pose on until it is removed; and what the Views draw for it.
    internal PosedShape? Shape;

    internal Mesh Drawn => Shape?.Mesh ?? Mesh;

    // What it last cast from: a stamp of its place (0: never), the Frame that last changed that or its pose, and whether it
    // moves (ViewPass.Moves).
    internal long CastPlace;
    internal long CastChanged = long.MinValue / 2;
    internal bool CastMoves;

    // Its slot in the instance pool while it is drawn, and the record last written there: its own Instance Group of
    // one, at the group's origin, so its transform keeps the precision of a lone draw.
    internal long Slot = -1;
    internal InstanceRecord Written;

    // Its transform as each View placed it in a Frame, for the pre-pass's motion (ViewPass.PreparePreviousGroups).
    internal SeenGroup[] Seen = new SeenGroup[4];
}

// A Cooked Mesh's materials as the file holds them, read on a Streaming worker: per Submesh its material, or -1 for
// the default, and every texture's Asset name.
internal sealed record CookedMaterials(MeshFileMaterial[] Materials, int[] SubmeshMaterials, string[] TextureNames);
