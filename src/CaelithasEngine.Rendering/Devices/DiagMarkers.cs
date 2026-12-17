using System.Text;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Devices;

// THROWAWAY (#144 diagnosis, never committed to a PR): AMD buffer-marker breadcrumbs and VK_EXT_device_fault dump.
// Env: CAEL_DIAG_MARKERS=1, CAEL_DIAG_FAULT=1, CAEL_DIAG_ROBUST=1 (robustBufferAccess).
internal static unsafe class DiagMarkers
{
    public static readonly bool WantMarkers = Environment.GetEnvironmentVariable("CAEL_DIAG_MARKERS") == "1";
    public static readonly bool WantFault = Environment.GetEnvironmentVariable("CAEL_DIAG_FAULT") == "1";
    public static readonly bool WantRobust = Environment.GetEnvironmentVariable("CAEL_DIAG_ROBUST") == "1";

    public static bool MarkersOn;
    public static int Current;
    public static bool FaultOn;
    private static Device? s_device;
    private static VkBuffer s_buffer;
    private static VmaAllocation s_memory;
    private static uint* s_mapped;
    private static int s_frame;
    private static readonly string[] s_names = new string[256];
    private static readonly int[] s_namedFrame = new int[256];

    // Slots: 0 graphics top-of-pipe, 1 graphics all-commands done, 2 transfer top, 3 transfer done.
    public static void Init(GpuDevice gpu)
    {
        s_device = gpu.Device;
        if (!MarkersOn)
        {
            return;
        }

        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)256,
            Usage = VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.AutoPreferHost,
            Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            RequiredFlags = VkMemoryPropertyFlags.HostVisibleBit | VkMemoryPropertyFlags.HostCoherentBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out var handle, out s_memory, out var allocated), "vmaCreateBuffer");
        s_buffer = handle;
        s_mapped = (uint*)allocated.PMappedData;
        new Span<uint>(s_mapped, 64).Clear();
        Intercept(ref gpu.Device.PInvoke);
    }

    // Per-command breadcrumbs: every draw, dispatch, copy and fill is wrapped by a top-of-pipe and an all-commands marker
    // into slots 4/5 (graphics) or 6/7 (transfer), value (frame & 0xFFFF) << 16 | sequence. The host keeps per sequence
    // the pass and the command, in a ring of 4 Frames.
    public static VkCommandBuffer TransferCommands;
    private static int s_seq;
    private static readonly int[,] s_seqPass = new int[4, 65536];
    private static readonly byte[,] s_seqOp = new byte[4, 65536];
    private static readonly string[] s_ops = ["?", "dispatch", "draw", "drawIndexed", "drawIndexedIndirectCount", "copyBuffer", "copyBufferToImage", "fillBuffer"];
    private static VkCmdDispatch s_dispatch;
    private static VkCmdDraw s_draw;
    private static VkCmdDrawIndexed s_drawIndexed;
    private static VkCmdDrawIndexedIndirectCount s_drawCount;
    private static VkCmdCopyBuffer s_copyBuffer;
    private static VkCmdCopyBufferToImage s_copyToImage;
    private static VkCmdFillBuffer s_fill;

    private static void Intercept(ref VkDevice.FunctionTable table)
    {
        s_dispatch = table.vkCmdDispatch;
        s_draw = table.vkCmdDraw;
        s_drawIndexed = table.vkCmdDrawIndexed;
        s_drawCount = table.vkCmdDrawIndexedIndirectCount;
        s_copyBuffer = table.vkCmdCopyBuffer;
        s_copyToImage = table.vkCmdCopyBufferToImage;
        s_fill = table.vkCmdFillBuffer;
        table.vkCmdDispatch = new VkCmdDispatch(&Dispatch);
        table.vkCmdDraw = new VkCmdDraw(&Draw);
        table.vkCmdDrawIndexed = new VkCmdDrawIndexed(&DrawIndexed);
        table.vkCmdDrawIndexedIndirectCount = new VkCmdDrawIndexedIndirectCount(&DrawCount);
        table.vkCmdCopyBuffer = new VkCmdCopyBuffer(&CopyBuffer);
        table.vkCmdCopyBufferToImage = new VkCmdCopyBufferToImage(&CopyToImage);
        table.vkCmdFillBuffer = new VkCmdFillBuffer(&Fill);
    }

    private static int Begin(VkCommandBuffer commands, byte op)
    {
        var seq = ++s_seq & 0xFFFF;
        s_seqPass[s_frame & 3, seq] = Current;
        s_seqOp[s_frame & 3, seq] = op;
        var transfer = commands.Equals(TransferCommands);
        var value = ((s_frame & 0xFFFF) << 16) | seq;
        s_device!.PInvoke.vkCmdWriteBufferMarker2AMD.Invoke(commands, VkPipelineStageFlags2.TopOfPipeBit, s_buffer, (Brutal.ByteSize64)((transfer ? 6 : 4) * 4), value);
        return value;
    }

    private static void End(VkCommandBuffer commands, int value)
    {
        var transfer = commands.Equals(TransferCommands);
        s_device!.PInvoke.vkCmdWriteBufferMarker2AMD.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, s_buffer, (Brutal.ByteSize64)((transfer ? 7 : 5) * 4), value);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Dispatch(VkCommandBuffer c, int x, int y, int z)
    {
        var v = Begin(c, 1);
        s_dispatch.Invoke(c, x, y, z);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Draw(VkCommandBuffer c, int a, int b, int d, int e)
    {
        var v = Begin(c, 2);
        s_draw.Invoke(c, a, b, d, e);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void DrawIndexed(VkCommandBuffer c, int a, int b, int d, int e, int f)
    {
        var v = Begin(c, 3);
        s_drawIndexed.Invoke(c, a, b, d, e, f);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void DrawCount(VkCommandBuffer c, VkBuffer buffer, Brutal.ByteSize64 offset, VkBuffer count, Brutal.ByteSize64 countOffset, int max, int stride)
    {
        var v = Begin(c, 4);
        s_drawCount.Invoke(c, buffer, offset, count, countOffset, max, stride);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void CopyBuffer(VkCommandBuffer c, VkBuffer src, VkBuffer dst, int count, VkBufferCopy* regions)
    {
        var v = Begin(c, 5);
        s_copyBuffer.Invoke(c, src, dst, count, regions);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void CopyToImage(VkCommandBuffer c, VkBuffer src, VkImage dst, VkImageLayout layout, int count, VkBufferImageCopy* regions)
    {
        var v = Begin(c, 6);
        s_copyToImage.Invoke(c, src, dst, layout, count, regions);
        End(c, v);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Fill(VkCommandBuffer c, VkBuffer dst, Brutal.ByteSize64 offset, Brutal.ByteSize64 size, int data)
    {
        var v = Begin(c, 7);
        s_fill.Invoke(c, dst, offset, size, data);
        End(c, v);
    }

    private static void DumpCommands(StringBuilder text)
    {
        for (var slot = 4; slot < 8; slot++)
        {
            var v = s_mapped[slot];
            var frame = (int)(v >> 16);
            var seq = (int)(v & 0xFFFF);
            var pass = s_seqPass[frame & 3, seq];
            text.Append(slot switch { 4 => "CMD gfx started ", 5 => "CMD gfx done ", 6 => "CMD xfer started ", _ => "CMD xfer done " })
                .Append("frame ").Append(frame).Append(" seq ").Append(seq).Append(' ').Append(s_ops[s_seqOp[frame & 3, seq]])
                .Append(" in #").Append(pass).Append(' ').Append(s_names[pass & 255] ?? "?").Append("; ");
        }
    }

    public static void BeginFrame(long frame)
    {
        s_frame = (int)frame;
        s_seq = 0;
        Current = 253;
    }

    private static readonly double[] s_gpu = new double[16];
    private static double s_gpuMax;

    public static void Gpu(double ms)
    {
        s_gpu[s_frame & 15] = ms;
        s_gpuMax = Math.Max(s_gpuMax, ms);
    }

    public static void Name(int index, string name)
    {
        s_names[index & 255] = name;
        s_namedFrame[index & 255] = s_frame;
    }

    public static void Mark(VkCommandBuffer commands, int index, bool transfer, bool end)
    {
        if (!MarkersOn)
        {
            return;
        }

        var value = ((uint)s_frame << 8) | (uint)(index & 255);
        var slot = (transfer ? 2 : 0) + (end ? 1 : 0);
        var stage = end ? VkPipelineStageFlags2.AllCommandsBit : VkPipelineStageFlags2.TopOfPipeBit;
        s_device!.PInvoke.vkCmdWriteBufferMarker2AMD.Invoke(commands, stage, s_buffer, (Brutal.ByteSize64)(slot * 4), (int)value);
    }

    public static string Dump()
    {
        var text = new StringBuilder();
        if (MarkersOn && s_mapped is not null)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var v = s_mapped[slot];
                var index = (int)(v & 255);
                text.Append(slot switch { 0 => "gfx started ", 1 => "gfx done ", 2 => "xfer started ", _ => "xfer done " })
                    .Append("frame ").Append(v >> 8).Append(" #").Append(index).Append(' ').Append(s_names[index] ?? "?").Append("; ");
            }

            text.Append("(host frame ").Append(s_frame).Append(") ");
            DumpCommands(text);
        }

        text.Append("gpu ms max ").Append(s_gpuMax.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(", last 16:");
        for (var i = 1; i <= 16; i++)
        {
            text.Append(' ').Append(s_gpu[(s_frame - i) & 15].ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
        }

        text.Append("; ");
        {
        }

        if (FaultOn && s_device is not null)
        {
            var counts = new VkDeviceFaultCountsEXT();
            var result = s_device.PInvoke.vkGetDeviceFaultInfoEXT.Invoke(s_device.Handle, &counts, null);
            text.Append("fault counts ").Append(result).Append(" addresses ").Append(counts.AddressInfoCount)
                .Append(" vendor ").Append(counts.VendorInfoCount).Append(" binary ").Append((long)counts.VendorBinarySize).Append("; ");
            var addresses = new VkDeviceFaultAddressInfoKHR[Math.Max(1, (int)counts.AddressInfoCount)];
            var vendors = new VkDeviceFaultVendorInfoKHR[Math.Max(1, (int)counts.VendorInfoCount)];
            counts.VendorBinarySize = default;
            fixed (VkDeviceFaultAddressInfoKHR* a = addresses)
            fixed (VkDeviceFaultVendorInfoKHR* v = vendors)
            {
                var info = new VkDeviceFaultInfoEXT { AddressInfos = a, VendorInfos = v };
                result = s_device.PInvoke.vkGetDeviceFaultInfoEXT.Invoke(s_device.Handle, &counts, &info);
                text.Append("fault info ").Append(result).Append(": ").Append(Utf8(new ReadOnlySpan<byte>(info.Description, 256))).Append("; ");
                for (var i = 0; i < (int)counts.AddressInfoCount; i++)
                {
                    text.Append("addr ").Append(a[i].AddressType).Append(' ').Append(a[i].ReportedAddress.ToString()).Append(" ±").Append(a[i].AddressPrecision.ToString()).Append("; ");
                }

                for (var i = 0; i < (int)counts.VendorInfoCount; i++)
                {
                    text.Append("vendor ").Append(Utf8(new ReadOnlySpan<byte>(v[i].Description, 256))).Append(" code 0x").Append(((ulong)v[i].VendorFaultCode).ToString("X", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" data 0x").Append(((ulong)v[i].VendorFaultData).ToString("X", System.Globalization.CultureInfo.InvariantCulture)).Append("; ");
                }
            }
        }

        return text.ToString();
    }

    private static string Utf8(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }

#pragma warning disable CA1848
    public static void Log(ILogger logger)
    {
        var dump = Dump();
        logger.LogCritical("DIAG at device loss: {Dump}", dump);
        if (Environment.GetEnvironmentVariable("CAEL_DIAG_LOG") is { Length: > 0 } path)
        {
            File.AppendAllText(path, "DIAG " + dump + Environment.NewLine);
        }
    }
#pragma warning restore CA1848
}
