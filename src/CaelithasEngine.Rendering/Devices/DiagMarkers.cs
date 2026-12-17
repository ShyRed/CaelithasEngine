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
    }

    public static void BeginFrame(long frame) => s_frame = (int)frame;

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
