using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>A mesh vertex: a position and a unit normal, in the mesh's own axes, in metres.</summary>
/// <param name="Position">The position.</param>
/// <param name="Normal">The unit normal.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshVertex(float3 Position, float3 Normal);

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
    private MeshBuffer? _buffer;
    private bool _disposed;

    internal Mesh(MeshBuffer buffer, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshDetailLevel> levels)
    {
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

        _levels = CheckLevels(levels, indices.Length);
        Name = default;
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        Sphere = SphereAround(vertices);
        _buffer = buffer;
        buffer.Create(this, MemoryMarshal.AsBytes(vertices), MemoryMarshal.AsBytes(indices));
    }

    // A cooked mesh, loaded on a Streaming worker: not resident until GpuStreaming uploads data, its vertices then its
    // indices, and the mesh buffer takes it.
    internal Mesh(AssetName name, AssetReader reader, int vertexCount, int indexCount, float4 sphere, byte[] data)
    {
        Name = name;
        Reader = reader;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        Sphere = sphere;
        _levels = [new MeshDetailLevel(0, indexCount, 0)];
        Pending = data;
        IsStreamed = true;
        Work = new MeshWork(this);
        Upload = new MeshUpload(this);
    }

    /// <summary>The Asset name of a loaded mesh; empty for a created one.</summary>
    public AssetName Name { get; }

    /// <summary>How many vertices it has.</summary>
    public int VertexCount { get; }

    /// <summary>How many indices it has: three per triangle, over all its Detail Levels.</summary>
    public int IndexCount { get; }

    /// <summary>Its Detail Levels, finest first: one for a loaded mesh or one created without levels.</summary>
    public ReadOnlySpan<MeshDetailLevel> DetailLevels => _levels;

    /// <summary>Whether it is in the GPU's mesh buffer, so Views draw it: from the next Frame for a created mesh, while streamed in for a loaded one.</summary>
    /// <remarks>Views draw the loader's fallback, a unit cube, for a mesh that is not resident.</remarks>
    public bool IsResident => Placement.Exists;

    // A sphere around every vertex, in the mesh's axes: xyz centre, w radius.
    internal float4 Sphere { get; }

    // Where it lies in the mesh buffer, in vertex-sized units: its vertices, then its indices.
    internal MeshPlacement Placement;

    // Its row in the mesh table, -1 until the mesh buffer registered it on the main thread.
    internal int Row = -1;

    // The bytes vertices and indices take together.
    internal long DataBytes => ((long)VertexCount * sizeof(MeshVertex)) + ((long)IndexCount * sizeof(uint));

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

    /// <summary>Waits for the GPU to go idle, then frees its part of the mesh buffer. Remove its <see cref="MeshInstance"/>s first.</summary>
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
        _buffer!.Gpu.Device.WaitIdle();
        _buffer.Delete(this);
        _buffer = null;
    }

    /// <inheritdoc/>
    public override string ToString() => IsStreamed ? $"{Name} ({IndexCount / 3} triangles, {(IsResident ? "resident" : "not resident")})" : $"{IndexCount / 3} triangles";

    internal bool IsDisposed => _disposed;

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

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
// rounded up to whole units. Its draws start at vertex Start and at index (Start + VertexCount) * 6.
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

    /// <summary>Its colour: the fraction of light it reflects per channel, 0 to 1, drawn to 10 bits.</summary>
    public float3 Albedo { get; set; } = new(0.8f, 0.8f, 0.8f);

    // Its slot in the instance pool while it is drawn, and the record last written there: its own Instance Group of
    // one, at the group's origin, so its transform keeps the precision of a lone draw.
    internal long Slot = -1;
    internal InstanceRecord Written;
}
