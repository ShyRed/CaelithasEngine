using System.Globalization;
using System.Text;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace CaelithasEngine.Rendering.Devices;

/// <summary>What the driver says of a device loss (<c>VK_EXT_device_fault</c>): its own words, the addresses and its codes.</summary>
/// <remarks>
/// The driver writes the text, and a player may pass the report on. So each text is cut to <see cref="MaxText"/>
/// characters, and anything that looks like a path or names the user or the computer is left out. The vendor's binary dump
/// is never asked for: nobody but the vendor can tell what is in it.
/// </remarks>
internal static unsafe class GpuFault
{
    /// <summary>The most characters kept of one of the driver's texts.</summary>
    public const int MaxText = 160;

    private const int MaxAddresses = 4;
    private const int MaxVendorCodes = 4;

    /// <summary>Asks the driver; empty when it has nothing to say. Only for a lost device, which the extension asks for.</summary>
    public static string Read(Device device)
    {
        var addresses = stackalloc VkDeviceFaultAddressInfoKHR[MaxAddresses];
        var vendor = stackalloc VkDeviceFaultVendorInfoKHR[MaxVendorCodes];
        new Span<VkDeviceFaultAddressInfoKHR>(addresses, MaxAddresses).Clear();
        new Span<VkDeviceFaultVendorInfoKHR>(vendor, MaxVendorCodes).Clear();

        // No first call for the counts: more than fits is cut, which the driver answers with VK_INCOMPLETE.
        var counts = new VkDeviceFaultCountsEXT { AddressInfoCount = MaxAddresses, VendorInfoCount = MaxVendorCodes };
        var info = new VkDeviceFaultInfoEXT { AddressInfos = addresses, VendorInfos = vendor };
        info.Description[0] = 0;
        var result = device.PInvoke.vkGetDeviceFaultInfoEXT.Invoke(device.Handle, &counts, &info);
        if (result is not (VkResult.Success or VkResult.Incomplete))
        {
            return $"the driver gave no fault data ({result})";
        }

        var text = new StringBuilder(Clean(info.Description));
        for (var i = 0; i < Math.Clamp(counts.AddressInfoCount, 0, MaxAddresses); i++)
        {
            if (Kind(addresses[i].AddressType) is { } kind)
            {
                Add(text, string.Create(
                    CultureInfo.InvariantCulture, $"{kind} 0x{Bits(addresses[i].ReportedAddress):X12}, to {addresses[i].AddressPrecision.Value} bytes"));
            }
        }

        for (var i = 0; i < Math.Clamp(counts.VendorInfoCount, 0, MaxVendorCodes); i++)
        {
            Add(text, string.Create(
                CultureInfo.InvariantCulture, $"{Clean(vendor[i].Description)} (code 0x{vendor[i].VendorFaultCode:X}, data 0x{vendor[i].VendorFaultData:X})").TrimStart());
        }

        return text.ToString();
    }

    private static ulong Bits(VkDeviceAddress address) => System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address);

    private static void Add(StringBuilder text, string part) => text.Append(text.Length == 0 ? "" : "; ").Append(part);

    private static string? Kind(VkDeviceFaultAddressTypeKHR type) => type switch
    {
        VkDeviceFaultAddressTypeKHR.ReadInvalidKHR => "invalid read at",
        VkDeviceFaultAddressTypeKHR.WriteInvalidKHR => "invalid write at",
        VkDeviceFaultAddressTypeKHR.ExecuteInvalidKHR => "invalid execution at",
        VkDeviceFaultAddressTypeKHR.InstructionPointerUnknownKHR => "a shader was at",
        VkDeviceFaultAddressTypeKHR.InstructionPointerInvalidKHR => "an invalid instruction at",
        VkDeviceFaultAddressTypeKHR.InstructionPointerFaultKHR => "the fault came from the instruction at",
        _ => null,
    };

    // One line of the driver's text, without what could name a person or their folders.
    private static string Clean(byte* description)
    {
        var bytes = new ReadOnlySpan<byte>(description, 256);
        var end = bytes.IndexOf((byte)0);
        var words = Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
        var (user, machine) = (Environment.UserName, Environment.MachineName);

        // The longer first: one may hold the other, and what is left of it would still tell.
        foreach (var name in (ReadOnlySpan<string>)(user.Length > machine.Length ? [user, machine] : [machine, user]))
        {
            if (name.Length > 0)
            {
                words = words.Replace(name, "…", StringComparison.OrdinalIgnoreCase);
            }
        }

        var text = new StringBuilder();
        foreach (var word in words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var path = word.Contains('\\', StringComparison.Ordinal) || word.StartsWith('/') || word.AsSpan().Count('/') > 1 || word.Contains(":/", StringComparison.Ordinal);
            text.Append(text.Length == 0 ? "" : " ").Append(path ? "…" : word);
        }

        return text.Length <= MaxText ? text.ToString() : text.ToString(0, MaxText) + "…";
    }
}
