using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The mesh buffer: one device-local buffer holding every mesh's vertices and indices, created and loaded alike, so
// one indirect draw covers every mesh of a pipeline (docs/design/rendering.md#gpu-driven-pipeline). A mesh takes one
// run of 32-byte units, its vertices, then its indices, then for a Foliage mesh a byte a vertex, its radius there
// (VertexRadii), or for a mesh with bones its Bone Weights. A bent shape's run holds vertices alone, which the posing pass
// writes (PosedShape). Its data reaches the run by a copy on the graphics queue at the
// start of a Frame, from a host-visible buffer for a created mesh or from the buffer a loaded mesh streamed into, which
// is freed once that Frame finished: copies on the transfer queue into a buffer the graphics queue draws from would
// need it handed over whole. Also gives every mesh its row in the mesh table. Owned by the main thread.
internal sealed unsafe class MeshBuffer : IDisposable
{
    public const int UnitBytes = 32;

    // 4 MiB at first; it doubles when a mesh does not fit.
    private const long InitialUnits = (4L << 20) / UnitBytes;

    private readonly GpuArena _arena;
    private readonly List<Mesh?> _rows = [];
    private readonly Stack<int> _freeRows = new();
    private readonly List<Pending> _pending = [];
    private readonly List<(long Frame, VkBuffer Buffer, VmaAllocation Memory)> _sources = [];
    private long _frame;
    private bool _disposed;

    public MeshBuffer(GpuDevice gpu)
    {
        Gpu = gpu;
        _arena = new GpuArena(gpu, UnitBytes, InitialUnits, VkBufferUsageFlags.VertexBufferBit | VkBufferUsageFlags.IndexBufferBit | VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit);
    }

    public GpuDevice Gpu { get; }

    // The material table, which holds its meshes' Impostor atlases as materials.
    public MaterialTable? Materials { get; set; }

    // The buffer to bind as both vertex and index buffer; replaced, never moved, when it grows.
    public VkBuffer Buffer => _arena.Buffer;

    // Its device address, which changes with it: the Anime outline reads the radii through it.
    public ulong Address => _arena.Address;

    // Every mesh by its row; null where a row is free.
    public IReadOnlyList<Mesh?> Rows => _rows;

    // Gives a mesh its row in the mesh table, once, on the main thread.
    public void Register(Mesh mesh)
    {
        if (mesh.Row >= 0)
        {
            return;
        }

        if (_freeRows.TryPop(out var row))
        {
            _rows[row] = mesh;
        }
        else
        {
            row = _rows.Count;
            _rows.Add(mesh);
        }

        mesh.Row = row;
    }

    // A created mesh: its data into a host-visible buffer now, into its run at the next Frame's start.
    public void Create(Mesh mesh, ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices, ReadOnlySpan<byte> extra)
    {
        var bytes = vertices.Length + indices.Length + extra.Length;
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(Gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var mapped = new Span<byte>(allocated.PMappedData, bytes);
        vertices.CopyTo(mapped);
        indices.CopyTo(mapped[vertices.Length..]);
        extra.CopyTo(mapped[(vertices.Length + indices.Length)..]);

        // A no-op on coherent memory; the submit that copies it makes host writes visible.
        GpuDevice.Check(Gpu.Allocator.FlushAllocation(memory, default, (Brutal.ByteSize)mapped.Length), "vmaFlushAllocation");
        Register(mesh);
        Place(mesh, buffer, memory);
    }

    // A loaded mesh whose upload into source finished this Frame: the mesh buffer owns source from here.
    [HotPath]
    public void Place(Mesh mesh, in GpuBuffer source) => Place(mesh, source.Buffer, source.Memory);

    // A loaded mesh evicted: its run is free once the Frames that may draw it finished.
    [HotPath]
    public void Evict(Mesh mesh)
    {
        if (DropPending(mesh))
        {
            return;
        }

        _arena.Free(mesh.Placement.Start, mesh.Placement.Units);
        mesh.Placement = default;
    }

    // A bent shape's run: room for units vertices, which the posing pass fills before a draw reads them.
    [HotPath]
    public void PlaceRun(Mesh shape, long units) => shape.Placement = new MeshPlacement(_arena.Allocate(units), units);

    // Free once the Frames that may draw it finished.
    [HotPath]
    public void FreeRun(Mesh shape)
    {
        if (shape.Placement.Exists)
        {
            _arena.Free(shape.Placement.Start, shape.Placement.Units);
            shape.Placement = default;
        }
    }

    // A shape that nothing draws any more: its run once the GPU is done with it, its row at once, as a Frame in flight reads its
    // own copy of the mesh table.
    public void Release(Mesh shape)
    {
        FreeRun(shape);
        Delete(shape);
    }

    // A created mesh disposed, with the GPU idle: its run and its row are free at once.
    public void Delete(Mesh mesh)
    {
        if (!DropPending(mesh) && mesh.Placement.Exists)
        {
            _arena.FreeNow(mesh.Placement.Start, mesh.Placement.Units);
        }

        mesh.Placement = default;
        if (mesh.Row >= 0)
        {
            _rows[mesh.Row] = null;
            _freeRows.Push(mesh.Row);
            mesh.Row = -1;
        }

        if (Materials is { } materials)
        {
            mesh.Impostor?.LetGo(materials);
        }
    }

    // At the start of a Frame's commands, before any pass: grows the buffer if it must, then copies the meshes placed
    // since the last Frame into their runs, and makes them visible to index and vertex input, the vertex shader and the posing.
    [HotPath]
    public void Record(VkCommandBuffer commands)
    {
        _frame++;
        for (var i = _sources.Count - 1; i >= 0; i--)
        {
            if (_frame - _sources[i].Frame > Swapchain.FramesInFlight)
            {
                Gpu.Allocator.DestroyBuffer(_sources[i].Buffer, _sources[i].Memory);
                _sources.RemoveAt(i);
            }
        }

        // A growth copy carries its own barrier; a fresh run was read by no earlier Frame.
        _arena.Record(commands);
        if (_pending.Count == 0)
        {
            return;
        }

        ref var table = ref Gpu.Device.PInvoke;
        var buffer = _arena.Buffer;
        var regions = stackalloc VkBufferCopy[3];
        foreach (var pending in _pending)
        {
            var mesh = pending.Mesh;
            var vertexBytes = (ulong)mesh.VertexCount * UnitBytes;
            var start = (ulong)mesh.Placement.Start * UnitBytes;
            regions[0] = new VkBufferCopy { SrcOffset = default, DstOffset = (Brutal.ByteSize64)start, Size = (Brutal.ByteSize64)vertexBytes };
            regions[1] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)vertexBytes,
                DstOffset = (Brutal.ByteSize64)(start + vertexBytes),
                Size = (Brutal.ByteSize64)((ulong)mesh.IndexCount * sizeof(uint)),
            };
            regions[2] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)(vertexBytes + ((ulong)mesh.IndexCount * sizeof(uint))),
                DstOffset = (Brutal.ByteSize64)((ulong)mesh.ExtraStart * UnitBytes),
                Size = (Brutal.ByteSize64)(ulong)mesh.ExtraBytes,
            };
            table.vkCmdCopyBuffer.Invoke(commands, pending.Source, buffer, mesh.ExtraBytes > 0 ? 3 : 2, regions);
            _sources.Add((_frame, pending.Source, pending.Memory));
        }

        _pending.Clear();
        GpuArena.Barrier(
            Gpu.Device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.IndexInputBit | VkPipelineStageFlags2.VertexAttributeInputBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            VkAccessFlags2.IndexReadBit | VkAccessFlags2.VertexAttributeReadBit | VkAccessFlags2.ShaderStorageReadBit);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var pending in _pending)
        {
            Gpu.Allocator.DestroyBuffer(pending.Source, pending.Memory);
        }

        foreach (var (_, buffer, memory) in _sources)
        {
            Gpu.Allocator.DestroyBuffer(buffer, memory);
        }

        _arena.Dispose();
    }

    private void Place(Mesh mesh, VkBuffer source, VmaAllocation memory)
    {
        var units = mesh.VertexCount + mesh.IndexUnits + ((mesh.ExtraBytes + UnitBytes - 1) / UnitBytes);
        mesh.Placement = new MeshPlacement(_arena.Allocate(units), units);
        _pending.Add(new Pending(mesh, source, memory));
    }

    // Drops a placement whose copy is not recorded yet; its source may still be written by an earlier Frame's upload.
    private bool DropPending(Mesh mesh)
    {
        for (var i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].Mesh == mesh)
            {
                _sources.Add((_frame, _pending[i].Source, _pending[i].Memory));
                _arena.FreeNow(mesh.Placement.Start, mesh.Placement.Units);
                mesh.Placement = default;
                _pending.RemoveAt(i);
                return true;
            }
        }

        return false;
    }

    private readonly record struct Pending(Mesh Mesh, VkBuffer Source, VmaAllocation Memory);
}
