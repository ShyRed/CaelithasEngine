using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The Tile Pool: one device-local storage buffer of slots, each one Surface Chunk's 67 x 67 TileSamples (each ground
// point encoded on its own by TerrainPosition, its packed normal and its classes, SurfaceChunk.Classes), 24 bytes each, which terrain.slang reads by
// device address: every slot's 16-byte halves (whole units, normal) first, then every slot's 8-byte fractions, so the
// shader makes one aligned 16-byte and one 8-byte load per sample. A terrain that may have liquid keeps each slot's
// liquid depths after those, 4 bytes a sample, which water.slang reads. Owned by the main thread.
// Integration packs each chunk into a CPU staging array (Prepare runs before the Frame's slot is known); recording copies
// that into the frame slot's host-visible staging buffer and records buffer copies into the pool between two barriers:
// earlier Frames' vertex reads before the copy (a slot may be evicted and rewritten), the copy before this Frame's.
// Not the Staging Ring: it hands each upload to a fresh resource through a queue-family ownership transfer, while the
// pool is one buffer updated in place under Frames that read its other slots. Moving it needs slot retirement first.
internal sealed unsafe class TilePool : ITileUploads, IDisposable
{
    public const int Samples = SurfaceChunk.Stride * SurfaceChunk.Stride;
    public const int HighBytes = Samples * 16;
    public const int LowBytes = Samples * 8;
    public const int SlotBytes = HighBytes + LowBytes;

    // More a slot of a terrain that can change (TerrainOptions.CanChange): by how many metres each point is higher than before
    // the step, and its normal before, a uint2 each.
    public const int ChangeBytes = Samples * 8;

    // More a slot of a terrain that may have liquid.
    public const int DepthBytes = Samples * sizeof(float);

    // And as many for how each sample lies to its river (SurfaceChunk.RiverLines), in a block of their own after all depths.
    public const int LineBytes = Samples * sizeof(uint);

    // A slot in so many can hold a third line a sample (SurfaceChunk.ThirdLines): few Nodes have two rivers of one kind near each other. They lie after
    // all lines, behind a uint for each slot that says how many uints after the table's start its own begin, 0 for
    // none.
    private const int SlotsPerThird = 8;

    private readonly GpuDevice _gpu;
    private readonly int _slots;
    private readonly VkBuffer _pool;
    private readonly VmaAllocation _poolMemory;
    private readonly Staging[] _staging = new Staging[Swapchain.FramesInFlight];
    private readonly double _unit;
    private readonly High[] _pendingHigh;
    private readonly ulong[] _pendingLow;
    private readonly float[] _pendingDepths;
    private readonly uint[] _pendingLines;
    private readonly ulong[] _pendingChanges;
    private readonly bool[] _pendingStep;
    private readonly bool _canChange;
    private readonly int _slotBytes;
    private readonly int[] _pendingSlots;
    private readonly bool[] _pendingWet;
    private readonly uint[] _pendingThirds;
    private readonly int[] _pendingThird;
    private readonly int[] _thirdOf;
    private readonly bool[] _hasRiver;
    private readonly int[] _freeThirds;
    private readonly int[] _moved;
    private int _freeThirdCount;
    private int _movedCount;
    private int _pendingCount;
    private bool _disposed;

    public TilePool(GpuDevice gpu, int slots, int maxIntegrations, double radius, bool liquid, bool canChange = false)
    {
        _gpu = gpu;
        _slots = slots;
        _unit = TerrainPosition.Unit(radius);
        _pendingHigh = new High[maxIntegrations * Samples];
        _pendingLow = new ulong[maxIntegrations * Samples];
        _pendingDepths = new float[liquid ? maxIntegrations * Samples : 0];
        _pendingLines = new uint[_pendingDepths.Length];
        _pendingChanges = new ulong[canChange ? maxIntegrations * Samples : 0];
        _pendingStep = new bool[maxIntegrations];
        _canChange = canChange;
        _slotBytes = SlotBytes + (canChange ? ChangeBytes : 0);
        _pendingSlots = new int[maxIntegrations];
        _pendingWet = new bool[maxIntegrations];
        _pendingThirds = new uint[_pendingDepths.Length];
        _pendingThird = new int[maxIntegrations];
        _moved = new int[2 * maxIntegrations];
        _hasRiver = new bool[slots];
        _thirdOf = new int[slots];
        Array.Fill(_thirdOf, -1);
        _freeThirds = new int[liquid ? Math.Max(slots / SlotsPerThird, 1) : 0];
        for (; _freeThirdCount < _freeThirds.Length; _freeThirdCount++)
        {
            _freeThirds[_freeThirdCount] = _freeThirds.Length - 1 - _freeThirdCount;
        }

        Bytes = (long)slots * (_slotBytes + (liquid ? DepthBytes + LineBytes : 0)) + (liquid ? (slots * (long)sizeof(uint)) + (_freeThirds.Length * (long)LineBytes) : 0);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)Bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out _pool, out _poolMemory, out _), "vmaCreateBuffer");
        Address = Unsafe(gpu.Device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = _pool }));
        LowAddress = Address + ((ulong)slots * HighBytes);
        DepthAddress = liquid ? Address + ((ulong)slots * (ulong)_slotBytes) : 0;
        try
        {
            for (var i = 0; i < _staging.Length; i++)
            {
                _staging[i] = CreateStaging(maxIntegrations * (_slotBytes + (liquid ? DepthBytes + (2 * LineBytes) + (2 * sizeof(uint)) : 0)));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The pool's device address, for terrain.slang: the slots' whole units and normals.
    public ulong Address { get; }

    // Where the slots' fractions start.
    public ulong LowAddress { get; }

    // How many samples after a sample's fractions its change lies, for terrain-nodes.slang; never 0.
    public uint ChangesAfter => (uint)(_slots * Samples);

    // Where the slots' liquid depths start; 0 for a terrain that can have none.
    public ulong DepthAddress { get; }

    // Where their lines start, likewise.
    public ulong LineAddress => DepthAddress == 0 ? 0 : DepthAddress + ((ulong)_slots * DepthBytes);

    // Where the table of third lines starts, likewise.
    public ulong ThirdAddress => DepthAddress == 0 ? 0 : LineAddress + ((ulong)_slots * LineBytes);

    // Whether any sample of a slot knows a river (SurfaceChunk.RiverLines).
    public bool HasRiver(int slot) => _hasRiver[slot];

    // Whether a slot has third lines.
    public bool HasThird(int slot) => _thirdOf[slot] >= 0;

    // The unit TerrainPosition encodes this terrain's points and eye in.
    public double Unit => _unit;

    // Chunks packed for the next recorded Frame's upload.
    public int PendingCount => _pendingCount;

    public long Bytes { get; }

    [HotPath]
    public void Write(int slot, SurfaceChunk chunk, ReadOnlySpan<byte> classes, ReadOnlySpan<long> drawn, long frame)
    {
        if (_pendingCount == _pendingSlots.Length)
        {
            ThrowFull(_pendingSlots.Length);
        }

        var high = _pendingHigh.AsSpan(_pendingCount * Samples, Samples);
        var low = _pendingLow.AsSpan(_pendingCount * Samples, Samples);
        var points = chunk.Points;
        var normals = chunk.Normals;
        var covers = chunk.Classes;
        for (var i = 0; i < high.Length; i++)
        {
            var sample = TerrainPosition.Sample(points[i], normals[i], _unit);
            high[i] = new High(sample.High, sample.Normal);
            low[i] = sample.LowXY | ((ulong)sample.LowZ << 32);
        }

        for (var i = 0; i < covers.Length; i++)
        {
            low[i] |= (ulong)TerrainClasses.Of(classes, covers[i]) << 48;
        }

        _pendingStep[_pendingCount] = _canChange && chunk.IsStep;
        if (_pendingStep[_pendingCount])
        {
            var changes = _pendingChanges.AsSpan(_pendingCount * Samples, Samples);
            var higher = chunk.Higher;
            var before = chunk.NormalsBefore;
            for (var i = 0; i < changes.Length; i++)
            {
                changes[i] = BitConverter.SingleToUInt32Bits(higher[i]) | ((ulong)before[i] << 32);
            }
        }

        var depths = DepthAddress == 0 ? [] : chunk.LiquidDepths;
        depths.CopyTo(_pendingDepths.AsSpan(DepthAddress == 0 ? 0 : _pendingCount * Samples));
        var lines = DepthAddress == 0 ? [] : chunk.RiverLines;
        lines.CopyTo(_pendingLines.AsSpan(DepthAddress == 0 ? 0 : _pendingCount * Samples));
        _hasRiver[slot] = lines.ContainsAnyExcept(0u);
        _pendingWet[_pendingCount] = depths.Length > 0;
        TakeThird(slot, DepthAddress == 0 ? [] : chunk.ThirdLines, drawn, frame);
        _pendingSlots[_pendingCount++] = slot;
    }

    // Gives a slot room for its third lines, or takes it back. With none left, the slot least lately drawn gives up its own, but never one drawn in this
    // Frame: with more of those than there is room for, the last built are drawn with two lines a sample, and stay so. Earlier Frames may still read what
    // is overwritten: the copy waits for them, as for the rest of the slot.
    private void TakeThird(int slot, ReadOnlySpan<uint> thirds, ReadOnlySpan<long> drawn, long frame)
    {
        ref var third = ref _thirdOf[slot];
        if (thirds.Length == 0)
        {
            if (third >= 0)
            {
                _freeThirds[_freeThirdCount++] = third;
                third = -1;
            }
        }
        else if (third < 0)
        {
            third = _freeThirdCount > 0 ? _freeThirds[--_freeThirdCount] : TakeOldestThird(drawn, frame);
        }

        _pendingThird[_pendingCount] = third;
        if (thirds.Length > 0)
        {
            Move(slot);
            thirds.CopyTo(_pendingThirds.AsSpan(_pendingCount * Samples));
        }
    }

    private int TakeOldestThird(ReadOnlySpan<long> drawn, long frame)
    {
        var (oldest, last) = (-1, frame);
        for (var slot = 0; slot < _slots; slot++)
        {
            // One that this Frame uploads has its lines on their way there.
            if (_thirdOf[slot] >= 0 && drawn[slot] < last && !_pendingSlots.AsSpan(0, _pendingCount).Contains(slot))
            {
                (oldest, last) = (slot, drawn[slot]);
            }
        }

        if (oldest < 0)
        {
            return -1;
        }

        var third = _thirdOf[oldest];
        _thirdOf[oldest] = -1;
        Move(oldest);
        return third;
    }

    // The table's entry of a slot changes: once an upload, however often it does.
    private void Move(int slot)
    {
        if (!_moved.AsSpan(0, _movedCount).Contains(slot))
        {
            _moved[_movedCount++] = slot;
        }
    }

    // Before the Views pass's rendering scope: copies what Prepare integrated into the pool.
    [HotPath]
    public void Record(VkCommandBuffer commands, int frameSlot)
    {
        if (_pendingCount == 0)
        {
            return;
        }

        ref var table = ref _gpu.Device.PInvoke;
        // Staging holds the halves of every pending chunk, then their fractions, after the pool's fashion.
        var staging = _staging[frameSlot];
        var lows = _pendingSlots.Length * HighBytes;
        MemoryMarshal.AsBytes(_pendingHigh.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped, _pendingCount * HighBytes));
        MemoryMarshal.AsBytes(_pendingLow.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped + lows, _pendingCount * LowBytes));
        var changes = _pendingSlots.Length * SlotBytes;
        if (_pendingStep.AsSpan(0, _pendingCount).Contains(true))
        {
            MemoryMarshal.AsBytes(_pendingChanges.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped + changes, _pendingCount * ChangeBytes));
        }

        var depths = _pendingSlots.Length * _slotBytes;
        var lines = depths + (_pendingSlots.Length * DepthBytes);
        if (DepthAddress != 0)
        {
            MemoryMarshal.AsBytes(_pendingLines.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped + lines, _pendingCount * LineBytes));
            MemoryMarshal.AsBytes(_pendingDepths.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped + depths, _pendingCount * DepthBytes));
        }

        var thirds = lines + (_pendingSlots.Length * LineBytes);
        var starts = thirds + (_pendingSlots.Length * LineBytes);
        if (DepthAddress != 0)
        {
            MemoryMarshal.AsBytes(_pendingThirds.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped + thirds, _pendingCount * LineBytes));
            for (var i = 0; i < _movedCount; i++)
            {
                var third = _thirdOf[_moved[i]];
                ((uint*)(staging.Mapped + starts))[i] = third < 0 ? 0 : (uint)(_slots + (third * Samples));
            }
        }

        var end = DepthAddress != 0 ? starts + (_movedCount * sizeof(uint)) : _canChange ? changes + (_pendingCount * ChangeBytes) : lows + (_pendingCount * LowBytes);
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(staging.Memory, default, (Brutal.ByteSize)end), "vmaFlushAllocation");

        // Write after read: earlier Frames may still draw the slots being rewritten.
        var barrier = new VkBufferMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.VertexShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Buffer = _pool,
            Size = (Brutal.ByteSize64)Bytes,
        };
        Barrier(commands, barrier);

        var regions = stackalloc VkBufferCopy[(6 * _pendingCount) + _movedCount];
        var count = 2 * _pendingCount;
        var highs = (long)_slots * HighBytes;
        var firstThird = (long)_slots * (_slotBytes + DepthBytes + LineBytes);
        for (var i = 0; i < _pendingCount; i++)
        {
            var slot = (long)_pendingSlots[i];
            regions[2 * i] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)((long)i * HighBytes),
                DstOffset = (Brutal.ByteSize64)(slot * HighBytes),
                Size = (Brutal.ByteSize64)HighBytes,
            };
            regions[(2 * i) + 1] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)(lows + ((long)i * LowBytes)),
                DstOffset = (Brutal.ByteSize64)(highs + (slot * LowBytes)),
                Size = (Brutal.ByteSize64)LowBytes,
            };
            if (_pendingStep[i])
            {
                regions[count++] = new VkBufferCopy
                {
                    SrcOffset = (Brutal.ByteSize64)(changes + ((long)i * ChangeBytes)),
                    DstOffset = (Brutal.ByteSize64)(((long)_slots * SlotBytes) + (slot * ChangeBytes)),
                    Size = (Brutal.ByteSize64)ChangeBytes,
                };
            }

            if (_pendingWet[i])
            {
                regions[count++] = new VkBufferCopy
                {
                    SrcOffset = (Brutal.ByteSize64)(depths + ((long)i * DepthBytes)),
                    DstOffset = (Brutal.ByteSize64)(((long)_slots * _slotBytes) + (slot * DepthBytes)),
                    Size = (Brutal.ByteSize64)DepthBytes,
                };
                regions[count++] = new VkBufferCopy
                {
                    SrcOffset = (Brutal.ByteSize64)(lines + ((long)i * LineBytes)),
                    DstOffset = (Brutal.ByteSize64)(((long)_slots * (_slotBytes + DepthBytes)) + (slot * LineBytes)),
                    Size = (Brutal.ByteSize64)LineBytes,
                };
                if (_pendingThird[i] >= 0)
                {
                    regions[count++] = new VkBufferCopy
                    {
                        SrcOffset = (Brutal.ByteSize64)(thirds + ((long)i * LineBytes)),
                        DstOffset = (Brutal.ByteSize64)(firstThird + ((long)_slots * sizeof(uint)) + ((long)_pendingThird[i] * LineBytes)),
                        Size = (Brutal.ByteSize64)LineBytes,
                    };
                }
            }
        }

        for (var i = 0; i < _movedCount; i++)
        {
            regions[count++] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)(starts + ((long)i * sizeof(uint))),
                DstOffset = (Brutal.ByteSize64)(firstThird + ((long)_moved[i] * sizeof(uint))),
                Size = (Brutal.ByteSize64)sizeof(uint),
            };
        }

        table.vkCmdCopyBuffer.Invoke(commands, staging.Buffer, _pool, count, regions);
        Barrier(commands, barrier with
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.VertexShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit,
        });
        (_pendingCount, _movedCount) = (0, 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var staging in _staging)
        {
            if (!staging.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(staging.Buffer, staging.Memory);
            }
        }

        _gpu.Allocator.DestroyBuffer(_pool, _poolMemory);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowFull(int most) =>
        throw new InvalidOperationException($"Only {most} Surface Chunks upload per Frame; integrate no more than that.");

    private static ulong Unsafe(VkDeviceAddress address) => System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address);

    private void Barrier(VkCommandBuffer commands, in VkBufferMemoryBarrier2 barrier)
    {
        fixed (VkBufferMemoryBarrier2* pointer = &barrier)
        {
            var dependency = new VkDependencyInfo { BufferMemoryBarrierCount = 1, BufferMemoryBarriers = pointer };
            _gpu.Device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        }
    }

    private Staging CreateStaging(int bytes)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferSrcBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Staging(buffer, memory, (byte*)allocated.PMappedData);
    }

    // terrain.slang's uint4 per sample: the whole units' float bits, then the packed normal.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct High(float3 units, uint normal)
    {
        public readonly float3 Units = units;
        public readonly uint Normal = normal;
    }

    private readonly struct Staging(VkBuffer buffer, VmaAllocation memory, byte* mapped)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;
    }
}
