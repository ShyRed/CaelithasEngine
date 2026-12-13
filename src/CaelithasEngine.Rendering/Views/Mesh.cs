using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>A mesh vertex: a position and a unit normal, in the mesh's own axes, in metres.</summary>
/// <param name="Position">The position.</param>
/// <param name="Normal">The unit normal.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshVertex(float3 Position, float3 Normal);

/// <summary>Triangles on the GPU: a vertex buffer and a 32-bit index buffer, wound counter-clockwise seen from the front.</summary>
/// <remarks>
/// <para>
/// Create one with <see cref="Renderer.CreateMesh"/>: its buffers are written once, from the CPU, into memory the GPU
/// reads directly. Or load a cooked mesh with <c>game.Assets.Load&lt;Mesh&gt;("props/barrel.mesh")</c>: it streams into
/// device-local memory through the Staging Ring, and the renderer owns it, evicts it when no View drew it and the mesh
/// budget runs short, and streams it in again when one draws it (<see cref="IsResident"/>). A cooked mesh has one
/// Detail Level, so a mesh that is drawn is never evicted. Draw either with <see cref="Renderer.AddMesh(Mesh, UniversePosition)"/>.
/// Front faces wind counter-clockwise as glTF's do; back faces are culled.
/// </para>
/// <para>Owned by the main thread. Disposing a created mesh waits for the GPU to go idle, so do it outside the Frame, rarely.</para>
/// </remarks>
public sealed unsafe class Mesh : IDisposable
{
    private readonly GpuDevice? _gpu;
    private readonly VmaAllocation _vertexMemory;
    private readonly VmaAllocation _indexMemory;
    private readonly VkBuffer _vertices;
    private readonly VkBuffer _indices;
    private bool _disposed;

    internal Mesh(GpuDevice gpu, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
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

        _gpu = gpu;
        Name = default;
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        (_vertices, _vertexMemory) = Write(gpu, MemoryMarshal.AsBytes(vertices), VkBufferUsageFlags.VertexBufferBit);
        try
        {
            (_indices, _indexMemory) = Write(gpu, MemoryMarshal.AsBytes(indices), VkBufferUsageFlags.IndexBufferBit);
        }
        catch
        {
            gpu.Allocator.DestroyBuffer(_vertices, _vertexMemory);
            throw;
        }
    }

    // A cooked mesh, loaded on a Streaming worker: not resident until GpuStreaming uploads data, its vertices then its
    // indices, into one buffer.
    internal Mesh(AssetName name, AssetReader reader, int vertexCount, int indexCount, byte[] data)
    {
        Name = name;
        Reader = reader;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        Pending = data;
        IsStreamed = true;
        Work = new MeshWork(this);
        Upload = new MeshUpload(this);
    }

    /// <summary>The Asset name of a loaded mesh; empty for a created one.</summary>
    public AssetName Name { get; }

    /// <summary>How many vertices it has.</summary>
    public int VertexCount { get; }

    /// <summary>How many indices it has: three per triangle.</summary>
    public int IndexCount { get; }

    /// <summary>Whether its buffers are on the GPU, so Views draw it: always for a created mesh, while streamed in for a loaded one.</summary>
    /// <remarks>Views draw the loader's fallback, a unit cube, for a loaded mesh that is not resident.</remarks>
    public bool IsResident => !IsStreamed || Buffer.Exists;

    internal VkBuffer Vertices => IsStreamed ? Buffer.Buffer : _vertices;

    internal VkBuffer Indices => IsStreamed ? Buffer.Buffer : _indices;

    // Where the indices start in Indices: after the vertices for a loaded mesh.
    internal ulong IndexOffset => IsStreamed ? (ulong)VertexCount * (ulong)sizeof(MeshVertex) : 0;

    // The bytes vertices and indices take together.
    internal long DataBytes => ((long)VertexCount * sizeof(MeshVertex)) + ((long)IndexCount * sizeof(uint));

    internal bool IsStreamed { get; }

    // GPU state of a loaded mesh, owned by the main thread through GpuStreaming.
    internal GpuBuffer Buffer;
    internal long WantedFrame = -1;
    internal bool Failed;

    // No new read before this Frame: set when the GPU had no memory for the last one.
    internal long RetryFrame;

    // The loader's data, uploaded first and then dropped; later uploads read the mesh again.
    internal byte[]? Pending;

    internal AssetReader? Reader { get; }

    internal MeshWork? Work { get; }

    internal MeshUpload? Upload { get; }

    /// <summary>Waits for the GPU to go idle, then frees the buffers. Remove its <see cref="MeshInstance"/>s first.</summary>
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
        _gpu!.Device.WaitIdle();
        _gpu.Allocator.DestroyBuffer(Vertices, _vertexMemory);
        _gpu.Allocator.DestroyBuffer(Indices, _indexMemory);
    }

    /// <inheritdoc/>
    public override string ToString() => IsStreamed ? $"{Name} ({IndexCount / 3} triangles, {(IsResident ? "resident" : "not resident")})" : $"{IndexCount / 3} triangles";

    internal bool IsDisposed => _disposed;

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static (VkBuffer Buffer, VmaAllocation Memory) Write(GpuDevice gpu, ReadOnlySpan<byte> bytes, VkBufferUsageFlags usage)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes.Length, Usage = usage, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        bytes.CopyTo(new Span<byte>(allocated.PMappedData, bytes.Length));

        // A no-op on coherent memory; the submit that first draws it makes host writes visible.
        GpuDevice.Check(gpu.Allocator.FlushAllocation(memory, default, (Brutal.ByteSize)bytes.Length), "vmaFlushAllocation");
        return (buffer, memory);
    }
}

/// <summary>A mesh placed in the Universe: drawn by every View until it is removed.</summary>
/// <remarks>
/// Add one with <see cref="Renderer.AddMesh(Mesh, UniversePosition)"/>, or with <see cref="Renderer.AddMesh(Handle{Mesh}, UniversePosition)"/>
/// to draw whatever a handle holds. Owned by the main thread: set its position each Frame to move it. Its
/// <see cref="Position"/>'s frame needs a path to each camera's frame through <see cref="Renderer.Frames"/>, unless the
/// two are the same frame.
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

    /// <summary>Its colour: the fraction of light it reflects per channel, 0 to 1.</summary>
    public float3 Albedo { get; set; } = new(0.8f, 0.8f, 0.8f);
}
