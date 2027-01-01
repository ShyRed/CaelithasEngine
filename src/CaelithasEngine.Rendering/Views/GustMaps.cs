using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// Each View's gusts on the GPU: a buffer that the processor writes and shaders read by its address (gust-map.slang), a header for each Frame in
// flight with the last Frame's beside it, and then the texels. Nothing is made before a game hands in its air. The texels are one for all Frames in flight, as GustMap doesn't write one
// that a Frame before could read, but for a camera near 2 km/s; just after a jump one may show a gust of the place left behind.
//
// Every write is flushed: VMA may give memory that isn't coherent, though none of the GPUs we test on does. On coherent memory a flush does nothing.
internal sealed unsafe class GustMaps(GpuDevice gpu) : IDisposable
{
    // Texels worked out a Frame at most, for all Views together: some 40 µs. All a View needs after a jump takes about 40 Frames.
    public const int Budget = 256;

    // Metres above the ground at which the map is read: what bends lies near it.
    private const double Altitude = 5;

    private static readonly int HeadersBytes = 2 * Swapchain.FramesInFlight * sizeof(GustHeader);

    private readonly List<ViewGusts> _views = [];
    private IGustSource? _source;

    public static int BytesPerView => HeadersBytes + (GustMap.Texels * sizeof(ulong));

    // How many Views have one.
    public int Count => _views.Count;

    public GustMap MapOf(int view) => _views[view].Map;

    // Where a View's header of a Frame's slot, followed by the last Frame's, and its texels are, or 0 for none.
    [HotPath]
    public (ulong Header, ulong Texels) AddressOf(int view, int slot) => view < _views.Count
        ? (_views[view].Address + (ulong)(2 * slot * sizeof(GustHeader)), _views[view].Address + (ulong)HeadersBytes)
        : default;

    // The mean wind and the gust at a place in the air's frame, metres from the body's centre.
    [HotPath]
    public static double3 WindAt(in AirField air, double3 metres, double altitude)
    {
        var length = Math.Sqrt(double3.Dot(metres, metres));
        if (!(length > 1))
        {
            return default;
        }

        var up = metres * (1 / length);
        var gusts = air.Source.GustsAt(up, altitude, air.Time);
        return gusts.OldShare + gusts.NewShare > 0 ? gusts.Mean + gusts.At(up, metres) : gusts.Mean;
    }

    // In Prepare: every View's map follows its camera.
    [HotPath]
    public void Update(ViewContent content)
    {
        if (content.Air is not { } air)
        {
            return;
        }

        if (!ReferenceEquals(_source, air.Source))
        {
            _source = air.Source;
            foreach (var view in _views)
            {
                view.Map.Forget();
            }
        }

        while (_views.Count < content.Views.Count)
        {
            Add();
        }

        for (var v = 0; v < content.Views.Count; v++)
        {
            var camera = new CameraView(content.Views[v].Camera, 1);
            var metres = content.ToCamera(camera.Frame, air.Frame).Apply(camera.Origin);
            var length = Math.Sqrt(double3.Dot(metres, metres));
            var view = _views[v];
            var header = default(GustHeader);
            if (length > 1)
            {
                var up = metres * (1 / length);
                var gusts = air.Source.GustsAt(up, Altitude, air.Time);
                header = view.Map.Update(gusts, up, metres, content.ToCamera(air.Frame, camera.Frame), new Span<ulong>(view.Mapped + HeadersBytes, GustMap.Texels), Math.Max(1, Budget / content.Views.Count));
            }

            view.Header = header;
            var (first, last) = view.Map.Written;
            if (first <= last)
            {
                Flush(view, HeadersBytes + (first * sizeof(ulong)), (last - first + 1) * sizeof(ulong));
            }
        }
    }

    // While recording, once the Frame's slot is free again. follows: whether each View goes on from its last Frame; else it moves by none.
    [HotPath]
    public void Write(int slot, ReadOnlySpan<bool> follows)
    {
        for (var v = 0; v < _views.Count; v++)
        {
            var view = _views[v];
            // The last Frame's lies beside it: in its own slot the next Frame could write over it while this one is drawn.
            var headers = (GustHeader*)view.Mapped + (2 * slot);
            headers[0] = view.Header;
            headers[1] = v < follows.Length && follows[v] && view.HasLast ? view.Last : view.Header;
            (view.Last, view.HasLast) = (view.Header, true);
            Flush(view, 2 * slot * sizeof(GustHeader), 2 * sizeof(GustHeader));
        }
    }

    public void Dispose()
    {
        foreach (var view in _views)
        {
            gpu.Allocator.DestroyBuffer(view.Buffer, view.Memory);
        }

        _views.Clear();
    }

    [HotPath]
    private void Flush(ViewGusts view, int from, int bytes) =>
        GpuDevice.Check(gpu.Allocator.FlushAllocation(view.Memory, (Brutal.ByteSize)(nuint)from, (Brutal.ByteSize)(nuint)bytes), "vmaFlushAllocation");

    private void Add()
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)BytesPerView,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = gpu.Device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        var mapped = (byte*)allocated.PMappedData;
        NativeMemory.Clear(mapped, (nuint)BytesPerView);
        var view = new ViewGusts(buffer, memory, mapped, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address));
        Flush(view, 0, BytesPerView);
        _views.Add(view);
    }

    private sealed class ViewGusts(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address)
    {
        public readonly VkBuffer Buffer = buffer;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly ulong Address = address;
        public readonly GustMap Map = new();
        public GustHeader Header;
        public GustHeader Last;
        public bool HasLast;
    }
}
