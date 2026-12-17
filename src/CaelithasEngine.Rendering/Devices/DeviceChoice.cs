using System.Text;

namespace CaelithasEngine.Rendering.Devices;

/// <summary>Chooses the Vulkan device to render with, and says why a device cannot be used.</summary>
/// <remarks>
/// Pure functions over <see cref="DeviceInfo"/>, so they are tested without a GPU. A device is acceptable when it has
/// Vulkan 1.3, can present to the main window and offers every <see cref="Required"/> feature. Among acceptable devices
/// the player's choice wins; otherwise discrete beats integrated, virtual and CPU devices, then the most device-local
/// memory wins, then the first listed.
/// </remarks>
/// <example>
/// <code>
/// var chosen = DeviceChoice.Choose(devices, preferred: settings.Device);
/// if (chosen &lt; 0) foreach (var device in devices) logger.LogError("{Device}: {Gap}", device.Name, DeviceChoice.Gap(device));
/// </code>
/// </example>
public static class DeviceChoice
{
    /// <summary>The features a device must offer: the required list in rendering.md.</summary>
    public const DeviceFeatures Required =
        DeviceFeatures.DynamicRendering | DeviceFeatures.Synchronization2 | DeviceFeatures.TimelineSemaphore |
        DeviceFeatures.BufferDeviceAddress | DeviceFeatures.RuntimeDescriptorArray |
        DeviceFeatures.DescriptorBindingPartiallyBound | DeviceFeatures.UpdateAfterBind | DeviceFeatures.DrawIndirectCount |
        DeviceFeatures.DrawIndirectFirstInstance | DeviceFeatures.NonUniformSampledImageIndexing | DeviceFeatures.MultiDrawIndirect | DeviceFeatures.ShaderDrawParameters | DeviceFeatures.SamplerAnisotropy |
        DeviceFeatures.ShaderInt64 | DeviceFeatures.Multiview | DeviceFeatures.MemoryBudget | DeviceFeatures.Swapchain;

    /// <summary>The lowest Vulkan version a device must support.</summary>
    public static Version MinimumApiVersion { get; } = new(1, 3);

    /// <summary>What <paramref name="device"/> lacks, such as "needs Vulkan 1.3 (has 1.2), synchronization2"; <see langword="null"/> when it is acceptable.</summary>
    public static string? Gap(in DeviceInfo device)
    {
        var text = new StringBuilder();
        if (device.ApiVersion < MinimumApiVersion)
        {
            Add(text, $"Vulkan {MinimumApiVersion.ToString(2)} (has {device.ApiVersion.ToString(2)})");
        }

        if (!device.CanPresent)
        {
            Add(text, "presenting to the window");
        }

        var missing = Required & ~device.Features;
        for (var bit = 0; bit < 32; bit++)
        {
            var feature = (DeviceFeatures)(1L << bit);
            if ((missing & feature) != 0)
            {
                Add(text, VulkanName(feature));
            }
        }

        return text.Length == 0 ? null : text.Insert(0, "needs ").ToString();
    }

    /// <summary>The index of the first acceptable device whose name contains <paramref name="name"/>, ignoring case, or -1 when none does.</summary>
    /// <param name="devices">Every Vulkan device, in the order the driver lists them.</param>
    /// <param name="name">Part of a device's name, such as "Radeon".</param>
    public static int Find(IReadOnlyList<DeviceInfo> devices, string name)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentException.ThrowIfNullOrEmpty(name);
        for (var i = 0; i < devices.Count; i++)
        {
            if (Gap(devices[i]) is null && devices[i].Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The index of the device to render with, or -1 when none is acceptable.</summary>
    /// <param name="devices">Every Vulkan device, in the order the driver lists them.</param>
    /// <param name="preferred">Part of the name of the device the player chose, ignoring case; empty for none.</param>
    public static int Choose(IReadOnlyList<DeviceInfo> devices, string? preferred = null)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var best = -1;
        for (var i = 0; i < devices.Count; i++)
        {
            if (Gap(devices[i]) is not null)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(preferred) && devices[i].Name.Contains(preferred, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }

            if (best < 0 || Beats(devices[i], devices[best]))
            {
                best = i;
            }
        }

        return best;
    }

    private static bool Beats(in DeviceInfo a, in DeviceInfo b) =>
        Rank(a.Kind) != Rank(b.Kind) ? Rank(a.Kind) > Rank(b.Kind) : a.DeviceLocalBytes > b.DeviceLocalBytes;

    private static int Rank(DeviceKind kind) => kind switch
    {
        DeviceKind.Discrete => 4,
        DeviceKind.Integrated => 3,
        DeviceKind.Virtual => 2,
        DeviceKind.Cpu => 1,
        _ => 0,
    };

    private static void Add(StringBuilder text, string gap) => text.Append(text.Length == 0 ? "" : ", ").Append(gap);

    private static string VulkanName(DeviceFeatures feature) => feature switch
    {
        DeviceFeatures.DynamicRendering => "dynamicRendering",
        DeviceFeatures.Synchronization2 => "synchronization2",
        DeviceFeatures.TimelineSemaphore => "timelineSemaphore",
        DeviceFeatures.BufferDeviceAddress => "bufferDeviceAddress",
        DeviceFeatures.RuntimeDescriptorArray => "runtimeDescriptorArray",
        DeviceFeatures.DescriptorBindingPartiallyBound => "descriptorBindingPartiallyBound",
        DeviceFeatures.UpdateAfterBind => "update-after-bind for sampled images, storage images and storage buffers",
        DeviceFeatures.DrawIndirectCount => "drawIndirectCount",
        DeviceFeatures.DrawIndirectFirstInstance => "drawIndirectFirstInstance",
        DeviceFeatures.NonUniformSampledImageIndexing => "shaderSampledImageArrayNonUniformIndexing",
        DeviceFeatures.MultiDrawIndirect => "multiDrawIndirect",
        DeviceFeatures.ShaderDrawParameters => "shaderDrawParameters",
        DeviceFeatures.SamplerAnisotropy => "samplerAnisotropy",
        DeviceFeatures.ShaderInt64 => "shaderInt64",
        DeviceFeatures.Multiview => "multiview",
        DeviceFeatures.MemoryBudget => "VK_EXT_memory_budget",
        DeviceFeatures.Swapchain => "VK_KHR_swapchain",
        _ => feature.ToString(),
    };
}
