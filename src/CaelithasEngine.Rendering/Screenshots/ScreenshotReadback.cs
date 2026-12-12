using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Screenshots;

// The screenshot pass (RenderPhase.Capture): copies the encoded swapchain image into a host-visible buffer of the frame
// slot, created on the first request and kept. When the slot comes round again its fence has signalled, so the bytes
// are copied out and a worker encodes the PNG; the Frame never waits. Owned by the main thread, except the encoding.
internal sealed unsafe class ScreenshotReadback : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly GraphResource _image;
    private readonly Queue<Request> _waiting = new();
    private readonly Slot[] _slots = new Slot[Swapchain.FramesInFlight];
    private readonly List<Task> _encoding = [];
    private bool _disposed;

    public ScreenshotReadback(GpuDevice gpu, GraphResource image)
    {
        _gpu = gpu;
        _image = image;
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i] = new Slot();
        }
    }

    // What the swapchain holds this Frame; the renderer sets it before executing the plan.
    public SurfaceFormatChoice Format { get; set; }

    // Asks for the next Frame's output image as a PNG at path.
    public Task Take(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var request = new Request(path);
        _waiting.Enqueue(request);
        return request.Done.Task;
    }

    [HotPath]
    public static void Record(in PassContext pass)
    {
        var readback = (ScreenshotReadback)pass.State!;
        var slot = readback._slots[pass.Slot];
        if (readback._waiting.Count == 0 || slot.Pending is not null)
        {
            return;
        }

        readback.Copy(pass, slot);
    }

    // After the slot's fence: hands a finished copy to a worker.
    [HotPath]
    public void Collect(int slot)
    {
        if (_slots[slot].Pending is not null)
        {
            Encode(_slots[slot]);
        }
    }

    // The GPU is idle: encodes what was copied, fails what was not, and waits for the files.
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var slot in _slots)
        {
            if (slot.Pending is not null)
            {
                Encode(slot);
            }

            if (slot.Capacity > 0)
            {
                _gpu.Allocator.DestroyBuffer(slot.Buffer, slot.Memory);
            }
        }

        while (_waiting.TryDequeue(out var request))
        {
            request.Done.TrySetException(new InvalidOperationException(
                $"The renderer closed before it drew a Frame for the screenshot {request.Path}. Take screenshots while Frames run."));
        }

        Task.WaitAll([.. _encoding]);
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
            request.Done.TrySetException(exception);
            return;
        }

        if (slot.Capacity < bytes)
        {
            Grow(slot, bytes);
        }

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
        (slot.Pending, slot.Size, slot.Format, slot.Bytes) = (request, size, format, bytes);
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
        _encoding.RemoveAll(static task => task.IsCompleted);
        _encoding.Add(Task.Run(() => Write(screenshot, request)));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Any failure belongs to the request's task, which its caller reads.")]
    private static void Write(Screenshot screenshot, Request request)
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

            request.Done.TrySetResult();
        }
        catch (Exception exception)
        {
            request.Done.TrySetException(exception);
        }
    }

    private sealed class Request(string path)
    {
        public string Path { get; } = path;

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // One frame slot's buffer and the copy waiting in it.
    private sealed class Slot
    {
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public long Capacity;
        public Request? Pending;
        public int2 Size;
        public SurfaceFormatChoice Format;
        public long Bytes;
    }
}
