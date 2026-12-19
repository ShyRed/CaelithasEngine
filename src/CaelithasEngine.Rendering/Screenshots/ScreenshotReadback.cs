using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Screenshots;

// A window's capture pass (RenderPhase.Capture): copies the encoded output image (the swapchain image, or the output
// target under an output size) into a host-visible buffer of the frame slot, created on the first request and kept.
// When the slot comes round again its fence has signalled, so the bytes are copied out and a Streaming worker encodes
// the PNG; the Frame never waits. A recording copies every Frame the same way, into buffers grown when it starts, and
// takes the slots from screenshots until it ends. Owned by the main thread, except the encoding, which gets an
// immutable Screenshot (or a Recording's pooled array) and finishes its request.
internal sealed unsafe class ScreenshotReadback : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly GraphResource _image;
    private readonly AssetLibrary _files;
    private readonly Queue<ScreenshotRequest> _waiting = new();
    private readonly Slot[] _slots = new Slot[Swapchain.FramesInFlight];
    private Recording? _recording;
    private int _lastSlot;
    private bool _disposed;

    public ScreenshotReadback(GpuDevice gpu, GraphResource image, AssetLibrary files)
    {
        _gpu = gpu;
        _image = image;
        _files = files;
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i] = new Slot();
        }
    }

    // What the output image holds this Frame; the renderer sets it before executing the plan.
    public SurfaceFormatChoice Format { get; set; }

    // Whether a recording still copies Frames.
    public bool IsRecording => _recording is not null;

    // Starts a recording with the GPU idle: what earlier Frames copied is handed on, and every slot's buffer grows to a
    // Frame of the recording now, so its Frames allocate nothing.
    public void Start(Recording recording)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_recording is { } running)
        {
            throw new InvalidOperationException($"The renderer already records into {running.Folder}. Wait for that recording to finish.");
        }

        HandOldestFirst();
        foreach (var slot in _slots)
        {
            if (slot.Capacity < recording.Bytes)
            {
                Grow(slot, recording.Bytes);
            }
        }

        _recording = recording;
    }

    // Asks for the next Frame's output image as a PNG at path.
    public ScreenshotHandle Take(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var request = new ScreenshotRequest(path);
        _waiting.Enqueue(request);
        return new ScreenshotHandle(request);
    }

    [HotPath]
    public static void Record(in PassContext pass)
    {
        var readback = (ScreenshotReadback)pass.State!;
        readback._lastSlot = pass.Slot;
        var slot = readback._slots[pass.Slot];
        if (slot.Pending is not null || slot.Recorded is not null)
        {
            return;
        }

        if (readback._recording is { } recording)
        {
            readback.CopyFrame(pass, slot, recording);
        }
        else if (readback._waiting.Count > 0)
        {
            readback.Copy(pass, slot);
        }
    }

    // After the slot's fence: hands a finished copy to a worker.
    [HotPath]
    public void Collect(int slot) => Hand(_slots[slot]);

    // The GPU is idle: queues the encoding of what was copied and fails what was not. The Streaming workers write the
    // files before the Asset library, disposed after the renderer, returns from its Dispose.
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        HandOldestFirst();
        foreach (var slot in _slots)
        {
            if (slot.Capacity > 0)
            {
                _gpu.Allocator.DestroyBuffer(slot.Buffer, slot.Memory);
            }
        }

        if (_recording is { } recording)
        {
            recording.Fail($"The renderer closed after {recording.Requested} of {recording.Frames} Frames of the recording {recording.Folder}. Keep Frames running until it finishes.");
            _recording = null;
        }

        while (_waiting.TryDequeue(out var request))
        {
            request.Fail($"The renderer closed before it drew a Frame for the screenshot {request.Path}. Take screenshots while Frames run.");
        }
    }

    private void Copy(in PassContext pass, Slot slot)
    {
        var size = pass.Images.Size(_image);
        var format = Format;
        var request = _waiting.Dequeue();
        long bytes;
        try
        {
            // Fails the request, not the Frame, for a format a PNG can't hold.
            bytes = (long)size.X * size.Y * Screenshot.BytesPerPixel(format.Format, format.Encoding);
        }
        catch (ArgumentException exception)
        {
            request.Fail(exception.Message);
            return;
        }

        if (slot.Capacity < bytes)
        {
            Grow(slot, bytes);
        }

        CopyImage(pass, slot, size);
        (slot.Pending, slot.Size, slot.Format, slot.Bytes) = (request, size, format, bytes);
    }

    // One Frame of the recording, into the buffer Start grew; a change of size or format ends it.
    [HotPath]
    private void CopyFrame(in PassContext pass, Slot slot, Recording recording)
    {
        var size = pass.Images.Size(_image);
        if (recording.Failure is not null)
        {
            _recording = null;
            return;
        }

        if (size != recording.Size || Format != recording.Format)
        {
            Changed(recording, size, Format);
            _recording = null;
            return;
        }

        CopyImage(pass, slot, size);
        slot.Recorded = recording;
        if (!recording.Request())
        {
            _recording = null;
        }
    }

    // Ends a recording whose output changed: once, off the hot path's budget.
    private static void Changed(Recording recording, int2 size, SurfaceFormatChoice format) =>
        recording.Fail(
            $"The output changed from {recording.Size.X}x{recording.Size.Y} {recording.Format.Format} to {size.X}x{size.Y} {format.Format} " +
            "while recording. Pin its size with --output-size (Renderer.OutputSize).");

    // Copies the output image into the slot's buffer, made visible to the host once the slot's fence signals.
    private void CopyImage(in PassContext pass, Slot slot, int2 size)
    {
        ref var table = ref pass.Device!.PInvoke;
        var region = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
            ImageExtent = new VkExtent3D(size.X, size.Y, 1),
        };
        table.vkCmdCopyImageToBuffer.Invoke(pass.Commands, pass.Images.Image(_image), VkImageLayout.TransferSrcOptimal, slot.Buffer, 1, &region);

        // A fence makes device writes available to the device only: the host read needs its own barrier.
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
    }

    // With the GPU idle: hands every slot's copy on, the oldest Frame's first, so a recording's files keep Frame order.
    private void HandOldestFirst()
    {
        for (var i = 1; i <= _slots.Length; i++)
        {
            Hand(_slots[(_lastSlot + i) % _slots.Length]);
        }
    }

    // After the slot's fence: hands what its buffer holds to a worker, a screenshot or a recording's Frame.
    private void Hand(Slot slot)
    {
        if (slot.Pending is not null)
        {
            Encode(slot);
        }

        if (slot.Recorded is { } recording)
        {
            slot.Recorded = null;
            if (recording.Failure is null)
            {
                GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(slot.Memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)recording.Bytes), "vmaInvalidateAllocation");
                recording.Take(slot.Mapped);
            }
        }
    }

    private void Grow(Slot slot, long bytes)
    {
        if (slot.Capacity > 0)
        {
            // The slot's fence signalled and nothing pending reads it: safe to free.
            _gpu.Allocator.DestroyBuffer(slot.Buffer, slot.Memory);
        }

        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        (slot.Buffer, slot.Memory, slot.Capacity) = (buffer, memory, bytes);
        slot.Mapped = (byte*)allocated.PMappedData;
    }

    private void Encode(Slot slot)
    {
        var request = slot.Pending!;
        slot.Pending = null;
        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(slot.Memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)slot.Bytes), "vmaInvalidateAllocation");
        var pixels = GC.AllocateUninitializedArray<byte>(checked((int)slot.Bytes));
        new ReadOnlySpan<byte>(slot.Mapped, pixels.Length).CopyTo(pixels);
        var screenshot = Screenshot.Adopt(slot.Size, slot.Format.Format, slot.Format.Encoding, pixels);
        _files.QueueFileWork(new Encoding(screenshot, request).Write);
    }

    // One encode for a Streaming worker: immutable inputs in, the request finished out.
    private sealed class Encoding(Screenshot screenshot, ScreenshotRequest request)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Any failure belongs to the request, which its caller polls; one escaping a Streaming worker would end the process.")]
        public void Write()
        {
            try
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(request.Path));
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                using (var file = File.Create(request.Path))
                {
                    screenshot.WritePng(file);
                }

                request.Written();
            }
            catch (Exception exception)
            {
                request.Fail(exception.Message);
            }
        }
    }

    // One frame slot's buffer and the copy waiting in it.
    private sealed class Slot
    {
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public long Capacity;
        public ScreenshotRequest? Pending;
        public Recording? Recorded;
        public int2 Size;
        public SurfaceFormatChoice Format;
        public long Bytes;
    }
}
