using System.Runtime.InteropServices;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace CaelithasEngine.Rendering.Devices;

// Reads what a physical device offers into a DeviceInfo, so that DeviceChoice can stay pure.
internal static unsafe class DeviceQuery
{
    public static DeviceInfo Read(PhysicalDevice physical, VkSurfaceKHR surface, out int presentFamily)
    {
        var properties = physical.GetProperties();
        var api = properties.ApiVersion;
        var version = new Version(Vulkan.ApiVersionMajor(api), Vulkan.ApiVersionMinor(api), Vulkan.ApiVersionPatch(api));

        ulong deviceLocal = 0;
        var memory = physical.GetMemoryProperties();
        for (var i = 0; i < memory.MemoryHeapCount; i++)
        {
            if ((memory.MemoryHeaps[i].Flags & VkMemoryHeapFlags.DeviceLocalBit) != 0)
            {
                deviceLocal += memory.MemoryHeaps[i].Size.Value;
            }
        }

        presentFamily = PresentFamily(physical, surface);
        var features = version >= DeviceChoice.MinimumApiVersion ? Features(physical) : DeviceFeatures.None;
        return new DeviceInfo(VulkanDeviceInfo.GetDeviceName(properties), Kind(properties.DeviceType), version, deviceLocal, features, presentFamily >= 0);
    }

    // The family uploads go through: one with transfer but neither graphics nor compute, the DMA engine on desktop GPUs,
    // whose minImageTransferGranularity has no zero (zero allows only whole mips, which could not keep to the upload
    // budget); -1 when there is none, and the graphics queue uploads. Its granularity height is in BC blocks.
    public static int TransferFamily(PhysicalDevice physical, int graphicsFamily, out int granularityHeight)
    {
        granularityHeight = 1;
        var count = physical.GetQueueFamilyProperties_Count();
        Span<VkQueueFamilyProperties> families = stackalloc VkQueueFamilyProperties[count];
        families.Clear();
        physical.GetQueueFamilyProperties_Write(families);
        for (var i = 0; i < count; i++)
        {
            var flags = families[i].QueueFlags;
            var granularity = families[i].MinImageTransferGranularity;
            if (i != graphicsFamily && (flags & VkQueueFlags.TransferBit) != 0 &&
                (flags & (VkQueueFlags.GraphicsBit | VkQueueFlags.ComputeBit)) == 0 &&
                families[i].QueueCount > 0 && granularity.Width > 0 && granularity.Height > 0 && granularity.Depth > 0)
            {
                granularityHeight = granularity.Height;
                return i;
            }
        }

        return -1;
    }

    // The driver's name and version as it gives them, such as "NVIDIA 610.47".
    public static string Driver(PhysicalDevice physical)
    {
        var driver = new VkPhysicalDeviceDriverProperties();
        var properties = new VkPhysicalDeviceProperties2 { Next = &driver };
        physical.PInvoke.vkGetPhysicalDeviceProperties2.Invoke(physical.Handle, &properties);
        return $"{Text(driver.DriverName)} {Text(driver.DriverInfo)}".Trim();
    }

    public static string Text(byte* nullTerminated) => Marshal.PtrToStringUTF8((nint)nullTerminated) ?? "";

    // The first queue family with graphics and compute that can present to the surface; -1 when none can. The one queue
    // runs the Atmosphere's compute passes too.
    private static int PresentFamily(PhysicalDevice physical, VkSurfaceKHR surface)
    {
        var count = physical.GetQueueFamilyProperties_Count();
        Span<VkQueueFamilyProperties> families = stackalloc VkQueueFamilyProperties[count];
        families.Clear();
        physical.GetQueueFamilyProperties_Write(families);
        for (var i = 0; i < count; i++)
        {
            const VkQueueFlags needed = VkQueueFlags.GraphicsBit | VkQueueFlags.ComputeBit;
            if ((families[i].QueueFlags & needed) == needed && physical.GetSurfaceSupportKHR(i, surface))
            {
                return i;
            }
        }

        return -1;
    }

    private static DeviceFeatures Features(PhysicalDevice physical)
    {
        var result = DeviceFeatures.None;
        var meshShader = physical.SupportsExtension("VK_EXT_mesh_shader"u8);
        var maintenance = physical.SupportsExtension("VK_KHR_swapchain_maintenance1"u8)
            || physical.SupportsExtension("VK_EXT_swapchain_maintenance1"u8);

        // Extension feature structures go in the chain only when the device offers the extension.
        var mesh = new VkPhysicalDeviceMeshShaderFeaturesEXT();
        var present = new VkPhysicalDeviceSwapchainMaintenance1FeaturesKHR();
        var deviceFault = physical.SupportsExtension("VK_EXT_device_fault"u8);
        var coherent = physical.SupportsExtension("VK_AMD_device_coherent_memory"u8);
        var fault = new VkPhysicalDeviceFaultFeaturesEXT();
        var uncached = new VkPhysicalDeviceCoherentMemoryFeaturesAMD();
        var v13 = new VkPhysicalDeviceVulkan13Features();
        void** tail = &v13.Next;
        if (meshShader)
        {
            *tail = &mesh;
            tail = &mesh.Next;
        }

        if (maintenance)
        {
            *tail = &present;
            tail = &present.Next;
        }

        if (deviceFault)
        {
            *tail = &fault;
            tail = &fault.Next;
        }

        if (coherent)
        {
            *tail = &uncached;
        }

        var v12 = new VkPhysicalDeviceVulkan12Features { Next = &v13 };
        var v11 = new VkPhysicalDeviceVulkan11Features { Next = &v12 };
        var all = new VkPhysicalDeviceFeatures2 { Next = &v11 };
        physical.PInvoke.vkGetPhysicalDeviceFeatures2.Invoke(physical.Handle, &all);

        Set(ref result, DeviceFeatures.DynamicRendering, v13.DynamicRendering);
        Set(ref result, DeviceFeatures.Synchronization2, v13.Synchronization2);
        Set(ref result, DeviceFeatures.TimelineSemaphore, v12.TimelineSemaphore);
        Set(ref result, DeviceFeatures.BufferDeviceAddress, v12.BufferDeviceAddress);
        Set(ref result, DeviceFeatures.RuntimeDescriptorArray, v12.RuntimeDescriptorArray);
        Set(ref result, DeviceFeatures.DescriptorBindingPartiallyBound, v12.DescriptorBindingPartiallyBound);
        Set(
            ref result, DeviceFeatures.UpdateAfterBind,
            v12.DescriptorBindingSampledImageUpdateAfterBind && v12.DescriptorBindingStorageImageUpdateAfterBind &&
            v12.DescriptorBindingStorageBufferUpdateAfterBind);
        Set(ref result, DeviceFeatures.DrawIndirectCount, v12.DrawIndirectCount);
        Set(ref result, DeviceFeatures.NonUniformSampledImageIndexing, v12.ShaderSampledImageArrayNonUniformIndexing);
        Set(ref result, DeviceFeatures.DrawIndirectFirstInstance, all.Features.DrawIndirectFirstInstance);
        Set(ref result, DeviceFeatures.MultiDrawIndirect, all.Features.MultiDrawIndirect);
        Set(ref result, DeviceFeatures.ShaderDrawParameters, v11.ShaderDrawParameters);
        Set(ref result, DeviceFeatures.SamplerAnisotropy, all.Features.SamplerAnisotropy);
        Set(ref result, DeviceFeatures.ShaderInt64, all.Features.ShaderInt64);
        Set(ref result, DeviceFeatures.FillModeNonSolid, all.Features.FillModeNonSolid);
        Set(ref result, DeviceFeatures.DepthClamp, all.Features.DepthClamp);
        Set(ref result, DeviceFeatures.DualSourceBlend, all.Features.DualSrcBlend);
        Set(ref result, DeviceFeatures.SeparateDepthStencilLayouts, v12.SeparateDepthStencilLayouts);
        Set(ref result, DeviceFeatures.Multiview, v11.Multiview);
        Set(ref result, DeviceFeatures.MemoryBudget, physical.SupportsExtension("VK_EXT_memory_budget"u8));
        Set(ref result, DeviceFeatures.Swapchain, physical.SupportsExtension("VK_KHR_swapchain"u8));
        Set(ref result, DeviceFeatures.MeshShader, meshShader && mesh.MeshShader && mesh.TaskShader);
        Set(ref result, DeviceFeatures.HdrMetadata, physical.SupportsExtension("VK_EXT_hdr_metadata"u8));
        Set(ref result, DeviceFeatures.SwapchainMaintenance1, maintenance && present.SwapchainMaintenance1);
        Set(ref result, DeviceFeatures.TextureCompressionBc, all.Features.TextureCompressionBC);
        Set(ref result, DeviceFeatures.ImageCubeArray, all.Features.ImageCubeArray);
        Set(ref result, DeviceFeatures.BufferMarkers, physical.SupportsExtension("VK_AMD_buffer_marker"u8));
        Set(ref result, DeviceFeatures.DeviceFault, deviceFault && fault.DeviceFault);
        Set(ref result, DeviceFeatures.DeviceCoherentMemory, coherent && uncached.DeviceCoherentMemory);
        return result;
    }

    private static void Set(ref DeviceFeatures features, DeviceFeatures feature, bool offered)
    {
        if (offered)
        {
            features |= feature;
        }
    }

    private static DeviceKind Kind(VkPhysicalDeviceType type) => type switch
    {
        VkPhysicalDeviceType.DiscreteGpu => DeviceKind.Discrete,
        VkPhysicalDeviceType.IntegratedGpu => DeviceKind.Integrated,
        VkPhysicalDeviceType.VirtualGpu => DeviceKind.Virtual,
        VkPhysicalDeviceType.Cpu => DeviceKind.Cpu,
        _ => DeviceKind.Other,
    };
}
