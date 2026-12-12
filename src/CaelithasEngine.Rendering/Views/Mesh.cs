using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Rendering.Devices;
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
/// Create one with <see cref="Renderer.CreateMesh"/> and draw it with <see cref="Renderer.AddMesh"/>. The buffers are
/// written once, from the CPU, into memory the GPU reads directly; streamed meshes and a shared mega-buffer come later.
/// Front faces wind counter-clockwise as glTF's do; back faces are culled.
/// </para>
/// <para>Owned by the main thread. Disposing waits for the GPU to go idle, so do it outside the Frame, rarely.</para>
/// </remarks>
public sealed unsafe class Mesh : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly VmaAllocation _vertexMemory;
    private readonly VmaAllocation _indexMemory;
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
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        (Vertices, _vertexMemory) = Upload(gpu, MemoryMarshal.AsBytes(vertices), VkBufferUsageFlags.VertexBufferBit);
        try
        {
            (Indices, _indexMemory) = Upload(gpu, MemoryMarshal.AsBytes(indices), VkBufferUsageFlags.IndexBufferBit);
        }
        catch
        {
            gpu.Allocator.DestroyBuffer(Vertices, _vertexMemory);
            throw;
        }
    }

    /// <summary>How many vertices it has.</summary>
    public int VertexCount { get; }

    /// <summary>How many indices it has: three per triangle.</summary>
    public int IndexCount { get; }

    internal VkBuffer Vertices { get; }

    internal VkBuffer Indices { get; }

    /// <summary>Waits for the GPU to go idle, then frees the buffers. Remove its <see cref="MeshInstance"/>s first.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gpu.Device.WaitIdle();
        _gpu.Allocator.DestroyBuffer(Vertices, _vertexMemory);
        _gpu.Allocator.DestroyBuffer(Indices, _indexMemory);
    }

    internal bool IsDisposed => _disposed;

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static (VkBuffer Buffer, VmaAllocation Memory) Upload(GpuDevice gpu, ReadOnlySpan<byte> bytes, VkBufferUsageFlags usage)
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
/// Add one with <see cref="Renderer.AddMesh"/>. Owned by the main thread: set its position each Frame to move it. Its
/// <see cref="Position"/>'s frame needs a path to each camera's frame through <see cref="Renderer.Frames"/>, unless the
/// two are the same frame.
/// </remarks>
public sealed class MeshInstance
{
    internal MeshInstance(Mesh mesh, UniversePosition position)
    {
        Mesh = mesh;
        Position = position;
    }

    /// <summary>The mesh it draws.</summary>
    public Mesh Mesh { get; }

    /// <summary>Its origin: where the mesh's own (0, 0, 0) is.</summary>
    public UniversePosition Position { get; set; }

    /// <summary>The turn from the mesh's axes into its frame's axes.</summary>
    public doubleQuat Rotation { get; set; } = doubleQuat.Identity;

    /// <summary>Its uniform scale.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>Its colour: the fraction of light it reflects per channel, 0 to 1.</summary>
    public float3 Albedo { get; set; } = new(0.8f, 0.8f, 0.8f);
}
