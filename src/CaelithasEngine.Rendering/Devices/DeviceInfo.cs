namespace CaelithasEngine.Rendering.Devices;

/// <summary>What a Vulkan device offers the renderer: its kind, API version, memory, features and whether it can present.</summary>
/// <remarks>
/// Read once per device at start, from <c>vkGetPhysicalDeviceFeatures2</c> and the extension list, so that
/// <see cref="DeviceChoice"/> stays a pure function a test can feed by hand.
/// </remarks>
/// <param name="Name">The driver's name for the device, such as "NVIDIA GeForce RTX 5090" or "llvmpipe (LLVM 22.1.2, 256 bits)".</param>
/// <param name="Kind">Discrete, integrated, virtual or CPU.</param>
/// <param name="ApiVersion">The highest Vulkan version the device supports, such as 1.4.</param>
/// <param name="DeviceLocalBytes">The size of all device-local memory heaps together.</param>
/// <param name="Features">The required and optional features the device offers.</param>
/// <param name="CanPresent">Whether one of its graphics queue families can present to the main window's surface.</param>
public readonly record struct DeviceInfo(
    string Name, DeviceKind Kind, Version ApiVersion, ulong DeviceLocalBytes, DeviceFeatures Features, bool CanPresent);

/// <summary>The kind of a Vulkan device, as <c>VkPhysicalDeviceType</c> names it.</summary>
public enum DeviceKind
{
    /// <summary>None of the others.</summary>
    Other,

    /// <summary>A GPU that shares memory with the CPU.</summary>
    Integrated,

    /// <summary>A GPU with its own memory.</summary>
    Discrete,

    /// <summary>A GPU seen through a virtual machine.</summary>
    Virtual,

    /// <summary>A software renderer on the CPU, such as Mesa's lavapipe.</summary>
    Cpu,
}

/// <summary>Vulkan features and extensions the renderer needs or uses when present.</summary>
/// <remarks>
/// The low 32 bits are required: a device without one of them is rejected (<see cref="DeviceChoice.Required"/>). The high
/// bits are optional, each with a fallback. The device enables only what it offers.
/// </remarks>
[Flags]
public enum DeviceFeatures : long
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary><c>dynamicRendering</c> (Vulkan 1.3): passes without render pass objects.</summary>
    DynamicRendering = 1L << 0,

    /// <summary><c>synchronization2</c> (Vulkan 1.3): the barriers the render graph emits.</summary>
    Synchronization2 = 1L << 1,

    /// <summary><c>timelineSemaphore</c> (Vulkan 1.2).</summary>
    TimelineSemaphore = 1L << 2,

    /// <summary><c>bufferDeviceAddress</c> (Vulkan 1.2).</summary>
    BufferDeviceAddress = 1L << 3,

    /// <summary><c>runtimeDescriptorArray</c> (Vulkan 1.2), for the bindless set.</summary>
    RuntimeDescriptorArray = 1L << 4,

    /// <summary><c>descriptorBindingPartiallyBound</c> (Vulkan 1.2), for the bindless set.</summary>
    DescriptorBindingPartiallyBound = 1L << 5,

    /// <summary>Update-after-bind for sampled images, storage images and storage buffers (Vulkan 1.2).</summary>
    UpdateAfterBind = 1L << 6,

    /// <summary><c>drawIndirectCount</c> (Vulkan 1.2).</summary>
    DrawIndirectCount = 1L << 7,

    /// <summary><c>multiDrawIndirect</c> (Vulkan 1.0).</summary>
    MultiDrawIndirect = 1L << 8,

    /// <summary><c>shaderDrawParameters</c> (Vulkan 1.1).</summary>
    ShaderDrawParameters = 1L << 9,

    /// <summary><c>samplerAnisotropy</c> (Vulkan 1.0).</summary>
    SamplerAnisotropy = 1L << 10,

    /// <summary><c>multiview</c> (Vulkan 1.1), for VR eyes.</summary>
    Multiview = 1L << 11,

    /// <summary><c>VK_EXT_memory_budget</c>: how much memory the OS lets the app use.</summary>
    MemoryBudget = 1L << 12,

    /// <summary><c>VK_KHR_swapchain</c>.</summary>
    Swapchain = 1L << 13,

    /// <summary><c>drawIndirectFirstInstance</c> (Vulkan 1.0): indirect draws that start past instance 0, as culled instances do.</summary>
    DrawIndirectFirstInstance = 1L << 14,

    /// <summary><c>shaderSampledImageArrayNonUniformIndexing</c> (Vulkan 1.2): one draw's pixels reading different materials' textures from the bindless set.</summary>
    NonUniformSampledImageIndexing = 1L << 15,

    /// <summary><c>shaderInt64</c> (Vulkan 1.0): 64-bit integers in shaders, for the GPU Scatter's hash, which must match the CPU's.</summary>
    ShaderInt64 = 1L << 16,

    /// <summary><c>VK_EXT_mesh_shader</c>, with task and mesh shaders. Optional.</summary>
    MeshShader = 1L << 32,

    /// <summary><c>VK_EXT_hdr_metadata</c>: tells the display the content's peak and average. Optional.</summary>
    HdrMetadata = 1L << 33,

    /// <summary><c>VK_KHR_swapchain_maintenance1</c> or its EXT twin: present fences. Optional.</summary>
    SwapchainMaintenance1 = 1L << 34,

    /// <summary><c>textureCompressionBC</c>: sampling BC1 to BC7, the formats <c>Cook</c> writes. Optional: without it, textures stay unstreamed.</summary>
    TextureCompressionBc = 1L << 35,

    /// <summary><c>imageCubeArray</c>: views of several cubemaps at once. Optional: without it, a cube array texture stays unstreamed.</summary>
    ImageCubeArray = 1L << 36,

    /// <summary><c>fillModeNonSolid</c> (Vulkan 1.0): wireframe Debug Views. Optional.</summary>
    FillModeNonSolid = 1L << 37,

    /// <summary><c>depthClamp</c> (Vulkan 1.0): shadow casters between the sun and a cascade's near plane clamped onto it, not clipped. Optional: without it, they are clipped.</summary>
    DepthClamp = 1L << 38,

    /// <summary><c>separateDepthStencilLayouts</c> (Vulkan 1.2): barriers on a depth-stencil target's depth alone, as FSR 3.1's records. Optional: without it, an upscaler plug-in that needs it is unavailable.</summary>
    SeparateDepthStencilLayouts = 1L << 39,

    /// <summary><c>dualSrcBlend</c> (Vulkan 1.0): a blend that takes another share of what lies behind for each channel, for liquid one sees into (<see cref="ClearWater.Blended"/>). Optional: without it, such liquid is opaque.</summary>
    DualSourceBlend = 1L << 43,

    /// <summary><c>VK_AMD_buffer_marker</c>, which NVIDIA's drivers have too: the GPU notes which pass it is at, for a Crash Report. Optional.</summary>
    BufferMarkers = 1L << 40,

    /// <summary><c>VK_EXT_device_fault</c>: the driver's own word on a device loss, for a Crash Report. Optional.</summary>
    DeviceFault = 1L << 41,

    /// <summary><c>VK_AMD_device_coherent_memory</c>: memory the GPU writes past its caches, for <see cref="BufferMarkers"/> alone. Optional: without it, a mark may still be in a cache when the device is lost.</summary>
    DeviceCoherentMemory = 1L << 42,
}
