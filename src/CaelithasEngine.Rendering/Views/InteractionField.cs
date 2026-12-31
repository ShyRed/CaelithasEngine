using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The Interaction Field (engine/shaders/grass-interaction.slang, docs/design/grass-interaction.md): how far the grass
// around the first View's camera is pressed down and which way it lies, on the InteractionLattice, from the Frame's Grass
// Contacts. Two buffers of 8 bytes a texel, this field and the last, which the blades read for their motion; a pass of
// its own each Frame while anything is pressed, and none once the last contact's press has risen, when the blades read
// no field at all. Owned by the main thread: Prepare once a Frame, then Record if the Frame records.
internal sealed unsafe class InteractionField : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/grass-interaction.slang", "grassInteraction");

    // How pressed grass rises (Risen): the rate at the end, a second; how much slower it starts, 0 (as fast) to 1 (never);
    // and the press it rises past, so that it stands again after RiseSeconds instead of never.
    public const double RiseRate = 0.334;
    public const double Linger = 0.93;
    public const double Floor = 0.03;

    // How long a contact takes to press the grass most of the way, seconds, or this many radii of its way if that is
    // shorter: a wheel is over a blade for less.
    private const double PressSeconds = 0.08;
    private const double PressRadii = 0.3;

    // A contact lays the grass wholly along its way from this speed, m/s.
    private const double WaySpeed = 0.5;

    // A hitch presses at most this much of a contact's way back.
    private const double MaxSweepSeconds = 0.25;

    // How long one rectangle gathers contacts: a walker's strip is this much longer than the grass that is down.
    private const double TrodSeconds = 1;

    private const int Bytes = InteractionLattice.Side * InteractionLattice.Side * 8;

    // From flat to standing.
    public static readonly double RiseSeconds = Math.Log(Odds(1 + Floor) / Odds(Floor)) / RiseRate;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _pipeline;
    private readonly Buffer[] _fields = new Buffer[2];
    private readonly Buffer[] _contacts = new Buffer[Swapchain.FramesInFlight];
    private readonly ContactRecord[] _records = new ContactRecord[GrassContacts.Capacity];
    private InteractionLattice _lattice;
    private GrassLayer? _layer;
    private int _count;
    private int _current;

    // Whether the current field continues into the next one.
    private bool _continues;
    private int2 _move;
    private int2 _recordedPhase;
    private double _step;
    private long _preparedAt;
    private bool _ticking;

    // The last contact's distance from the layer's centre: the lattice keeps to the ground's height, where the grass is.
    private double _ground;

    // Where the grass may still be down, by when it was last pressed: a rectangle of the map per TrodSeconds, each with the
    // rise it has left. The pass writes only the rectangle around them, and none once none is left.
    private readonly Trod[] _trod = new Trod[(int)Math.Ceiling(RiseSeconds / TrodSeconds) + 2];
    private int _trodAt;
    private double _trodFor;

    // This Frame's contacts' rectangle: xy its first texel, zw past its last.
    private int4 _touched;
    private Buffer _probe;

    public InteractionField(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's grass interaction shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"grass-interaction.slang's push constants take {shader.Layout.PushConstantBytes} bytes and InteractionField.Push {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(_device.Handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(_device.Handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        // A module of one entry point names it "main", as Slang emits it.
        fixed (byte* name = "main\0"u8)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            _pipeline = pipeline;
        }

        for (var i = 0; i < _fields.Length; i++)
        {
            _fields[i] = CreateBuffer(Bytes, host: false);
        }

        for (var i = 0; i < _contacts.Length; i++)
        {
            _contacts[i] = CreateBuffer(GrassContacts.Capacity * sizeof(ContactRecord), host: true);
        }
    }

    // What the blades read this Frame, once Record has run: the fields' addresses, 0 for none, and the lattice's axes.
    public InteractionFrame Current { get; private set; }

    // The contacts within reach this Frame.
    public int Contacts => _count;

    // The passes recorded, for the test that it stops.
    public long Passes { get; private set; }

    public InteractionLattice Lattice => _lattice;

    /// <summary>
    /// How far grass pressed to <paramref name="press"/> still is after <paramref name="seconds"/>, the shader's twin: it
    /// lingers, then rises, and stands after <see cref="RiseSeconds"/> at the latest. Exact for any split of the time, so
    /// the Frame rate does not show.
    /// </summary>
    public static double Risen(double press, double seconds)
    {
        if (press <= 0)
        {
            return 0;
        }

        var odds = Odds(press + Floor) * Math.Exp(-RiseRate * seconds);
        return Math.Max((odds / (1 + (Linger * odds))) - Floor, 0);
    }

    // A logistic fall is an exponential one of g / (1 - Linger g).
    private static double Odds(double g) => g / (1 - (Linger * g));

    // Once a Frame on the main thread, before the grass's own Prepare: the lattice follows the first View's camera at
    // point, from layer's centre, and the contacts, from the layer's centre too, go onto the map. A Frame that then never
    // records leaves its move and time to the next.
    [HotPath]
    public void Prepare(double3 point, GrassLayer layer, long now, TimeProvider time)
    {
        _count = 0;
        _touched = default;
        if (layer.Centre != _layer?.Centre)
        {
            Forget();
        }

        _layer = layer;

        var step = _ticking ? time.GetElapsedTime(_preparedAt, now).TotalSeconds : 0;
        (_preparedAt, _ticking) = (now, true);
        _step += Math.Max(step, 0);
        var ground = _ground > 0 ? point * (_ground / Math.Sqrt(Dot(point, point))) : point;
        if (_lattice.Follow(ground) is { } move)
        {
            _move += move;
            _continues &= Math.Abs(_move.X) < InteractionLattice.Side && Math.Abs(_move.Y) < InteractionLattice.Side;
        }
        else
        {
            _continues = false;
        }
    }

    // A contact of this Frame, after Prepare: position from the layer's centre and velocity, both in its axes.
    [HotPath]
    public void Press(double3 position, double3 velocity, float radius, float weight)
    {
        var place = _lattice.PlaceOf(position);
        const double texel = InteractionLattice.Texel;
        var size = radius / texel;
        var way = new double2(Dot(velocity, _lattice.East), Dot(velocity, _lattice.North));
        var speed = Math.Sqrt((way.X * way.X) + (way.Y * way.Y));
        var swept = Math.Min(_step, MaxSweepSeconds) / texel;
        var from = place - (way * swept);
        var reach = (size * 2) + 1;
        const int side = InteractionLattice.Side;
        weight = Math.Clamp(weight, 0, 1);
        if (weight == 0 || !(Math.Max(place.X, from.X) > -reach && Math.Min(place.X, from.X) < side + reach && Math.Max(place.Y, from.Y) > -reach && Math.Min(place.Y, from.Y) < side + reach))
        {
            return;
        }

        var seconds = speed > 0 ? Math.Min(PressSeconds, PressRadii * radius / speed) : PressSeconds;
        var walks = speed > 0 ? Math.Min(speed / WaySpeed, 1) / speed : 0;
        _records[_count++] = new ContactRecord
        {
            Path = new float4((float)place.X, (float)place.Y, (float)from.X, (float)from.Y),
            Press = new float4((float)size, weight, (float)(1 - Math.Exp(-_step / seconds)), (float)(1 / size)),
            Way = new float4((float)(way.X * walks), (float)(way.Y * walks), 0, 0),
        };
        _touched = Around(_touched, new int4(
            (int)Math.Floor(Math.Min(place.X, from.X) - reach), (int)Math.Floor(Math.Min(place.Y, from.Y) - reach),
            (int)Math.Ceiling(Math.Max(place.X, from.X) + reach), (int)Math.Ceiling(Math.Max(place.Y, from.Y) + reach)));
        _ground = Math.Sqrt(Dot(position, position));
    }

    // No grass, or another body's: what was pressed is forgotten.
    public void Forget()
    {
        (_layer, _count, _continues, _ticking, _step, _ground) = (null, 0, false, false, 0, 0);
        _lattice = default;
        _move = default;
    }

    // In its own pass, grass interaction, before the Views: the next field from the current, while any grass is pressed.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        var live = Live();
        if (IsEmpty(live))
        {
            // All the grass stands, so the blades read no field, and the next contact starts from none.
            (Current, _continues, _move, _step) = (default, false, default, 0);
            return;
        }

        var table = _contacts[slot];
        _records.AsSpan(0, _count).CopyTo(new Span<ContactRecord>(table.Mapped, GrassContacts.Capacity));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(table.Memory, default, (Brutal.ByteSize)(nuint)table.Bytes), "vmaFlushAllocation");
        var next = 1 - _current;
        var push = new Push
        {
            // Its rectangle, LastLive, is empty where there is none.
            Last = _fields[_current].Address,
            Next = _fields[next].Address,
            Contacts = table.Address,
            Phase = _lattice.Phase,
            LastPhase = _recordedPhase,
            Move = _move,
            Count = (uint)_count,
            Side = InteractionLattice.Side,
            Origin = new int2(live.X, live.Y),
            LastLive = _continues ? Current.Live : default,
            Rise = new float4((float)Math.Exp(-RiseRate * _step), (float)Linger, (float)Floor, 0),
        };

        // The last Frame's pass wrote the current field and its blades read both: earlier compute on this queue.
        const VkAccessFlags2 both = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit;
        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.CopyBit, VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.ComputeShaderBit, both);
        ref var vk = ref _device.PInvoke;
        vk.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        _gpu.CheckAddresses(push);
        vk.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        vk.vkCmdDispatch.Invoke(commands, (live.Z - live.X) / 8, (live.W - live.Y) / 8, 1);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.CopyBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.TransferReadBit);

        Current = new InteractionFrame(
            _fields[next].Address, push.Last, _continues, Narrow(_lattice.East, 1 / InteractionLattice.Texel), Narrow(_lattice.North, 1 / InteractionLattice.Texel),
            new int4(_lattice.Phase.X, _lattice.Phase.Y, _move.X, _move.Y), live, push.LastLive);
        (_current, _recordedPhase, _continues, _move, _step) = (next, _lattice.Phase, true, default, 0);
        Passes++;
        if (Probing)
        {
            CopyProbe(commands);
        }
    }

    // The rectangle of the map where grass may be down after this Frame, in whole groups of 8 texels: what is left of the
    // earlier ones, moved with the map and cut to it, as grass that left it is forgotten, with this Frame's contacts.
    private int4 Live()
    {
        if (!_continues)
        {
            _trod.AsSpan().Clear();
        }

        _trodFor += _step;
        if (_trodFor >= TrodSeconds)
        {
            // The oldest rectangle: its grass has risen since.
            _trodAt = (_trodAt + 1) % _trod.Length;
            _trodFor = 0;
            _trod[_trodAt] = default;
        }

        int4 live = default;
        for (var i = 0; i < _trod.Length; i++)
        {
            ref var trod = ref _trod[i];
            trod.Left -= _step;
            trod.Area = trod.Left > 0 ? OnMap(new int4(trod.Area.X - _move.X, trod.Area.Y - _move.Y, trod.Area.Z - _move.X, trod.Area.W - _move.Y)) : default;
            if (i == _trodAt && _count > 0)
            {
                trod.Area = Around(trod.Area, OnMap(_touched));
                trod.Left = RiseSeconds;
            }

            live = Around(live, trod.Area);
        }

        return new int4(live.X & ~7, live.Y & ~7, (live.Z + 7) & ~7, (live.W + 7) & ~7);
    }

    private static bool IsEmpty(int4 area) => area.Z <= area.X || area.W <= area.Y;

    private static int4 Around(int4 a, int4 b) =>
        IsEmpty(a) ? b : IsEmpty(b) ? a : new int4(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.Z, b.Z), Math.Max(a.W, b.W));

    private static int4 OnMap(int4 a)
    {
        const int side = InteractionLattice.Side;
        var cut = new int4(Math.Max(a.X, 0), Math.Max(a.Y, 0), Math.Min(a.Z, side), Math.Min(a.W, side));
        return IsEmpty(cut) ? default : cut;
    }

    // A Node's origin on the map, texels from its corner, or far off it on another body.
    public float2 PlaceOf(GrassLayer? layer, double3 origin)
    {
        if (layer is null || _layer is null || layer.Centre != _layer.Centre)
        {
            return new float2(-1e9f, -1e9f);
        }

        var place = _lattice.PlaceOf(origin);
        return new float2((float)place.X, (float)place.Y);
    }

    // For tests: each pass copies its field to the host.
    internal bool Probing { get; set; }

    // The probed field once the GPU has finished: the press and the lay, east and north, at a point from the layer's
    // centre, from its texel; standing outside what the last pass wrote, as the blades read it.
    internal (float Press, float2 Lay) ReadProbe(double3 point)
    {
        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_probe.Memory, default, (Brutal.ByteSize)(nuint)_probe.Bytes), "vmaInvalidateAllocation");
        var place = _lattice.PlaceOf(point);
        var at = new int2((int)Math.Floor(place.X), (int)Math.Floor(place.Y));
        var live = Current.Live;
        if (at.X < live.X || at.Y < live.Y || at.X >= live.Z || at.Y >= live.W)
        {
            return default;
        }

        var word = ((uint2*)_probe.Mapped)[_lattice.IndexOf(at)];
        return (BitConverter.UInt32BitsToSingle(word.Y), new float2((short)(word.X & 0xFFFF) / 32767f, (short)(word.X >> 16) / 32767f));
    }

    private void CopyProbe(VkCommandBuffer commands)
    {
        if (_probe.Handle.IsNull())
        {
            _probe = CreateBuffer(Bytes, host: true, random: true);
        }

        // After the last Frame's copy into it.
        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit);
        var region = new VkBufferCopy { Size = (Brutal.ByteSize64)Bytes };
        _device.PInvoke.vkCmdCopyBuffer.Invoke(commands, _fields[_current].Handle, _probe.Handle, 1, &region);
        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
    }

    public void Dispose()
    {
        foreach (var buffer in (ReadOnlySpan<Buffer>)[.. _fields, .. _contacts, _probe])
        {
            if (!buffer.Handle.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(buffer.Handle, buffer.Memory);
            }
        }

        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _pipeline, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _module, null);
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float4 Narrow(double3 v, double w) => new((float)v.X, (float)v.Y, (float)v.Z, (float)w);

    private Buffer CreateBuffer(int bytes, bool host, bool random = false)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = host
            ? new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = (random ? VmaAllocationCreateFlags.HostAccessRandomBit : VmaAllocationCreateFlags.HostAccessSequentialWriteBit) | VmaAllocationCreateFlags.MappedBit,
            }
            : new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, ulong address, int bytes)
    {
        public readonly VkBuffer Handle = handle;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly ulong Address = address;
        public readonly int Bytes = bytes;
    }

    // grass-interaction.slang's Contact.
    [StructLayout(LayoutKind.Sequential)]
    private struct ContactRecord
    {
        public float4 Path;
        public float4 Press;
        public float4 Way;
    }

    // grass-interaction.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong Last;
        public ulong Next;
        public ulong Contacts;
        public int2 Phase;
        public int2 LastPhase;
        public int2 Move;
        public uint Count;
        public uint Side;
        public int2 Origin;
        public int4 LastLive;
        public float4 Rise;

        public readonly string? NullAddress =>
            Last == 0 ? nameof(Last) :
            Next == 0 ? nameof(Next) :
            Contacts == 0 ? nameof(Contacts) : null;
    }

    private struct Trod
    {
        public int4 Area;
        public double Left;
    }
}

// What grass.slang reads of the Interaction Field: this field and the last, the lattice's axes in body-fixed axes with
// texels a metre in w, its phase with the centre's move since the last field, and the rectangle of its map each field was
// written in (xy its first texel, zw past its last), outside which the grass stands.
internal readonly record struct InteractionFrame(ulong Now, ulong Before, bool HasBefore, float4 East, float4 North, int4 Shift, int4 Live, int4 LiveBefore);
