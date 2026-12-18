// caelithas_fsr: see caelithas_fsr.h. Wraps the FidelityFX SDK's FSR 3.1 upscaler (ffx_fsr3upscaler.h) and its Vulkan
// backend (ffx_vk.h), built from the pinned SDK checkout by CMakeLists.txt.
#include "caelithas_fsr.h"

#include <cfloat>
#include <cstring>
#include <mutex>
#include <new>

#include <vulkan/vulkan.h>

#include <FidelityFX/host/ffx_fsr3upscaler.h>
#include <FidelityFX/host/backends/vk/ffx_vk.h>

// Handles cross the C interface as 64-bit integers (caelithas_fsr.h), so turning them back into Vulkan handles and our
// context is the interface's design, not a lost optimisation. And the SDK's and Vulkan's C structs start zeroed, their
// documented empty state, enums included.
// NOLINTBEGIN(performance-no-int-to-ptr, bugprone-invalid-enum-default-initialization)

namespace
{
    // The instance-level functions the Vulkan backend calls by their prototypes, loaded from the engine's instance. The
    // backend runs on the engine's main thread only, and one engine has one instance, so one table serves every
    // context.
    struct InstanceFunctions
    {
        PFN_vkGetPhysicalDeviceProperties GetPhysicalDeviceProperties = nullptr;
        PFN_vkGetPhysicalDeviceProperties2 GetPhysicalDeviceProperties2 = nullptr;
        PFN_vkGetPhysicalDeviceFeatures GetPhysicalDeviceFeatures = nullptr;
        PFN_vkGetPhysicalDeviceFeatures2 GetPhysicalDeviceFeatures2 = nullptr;
        PFN_vkGetPhysicalDeviceMemoryProperties GetPhysicalDeviceMemoryProperties = nullptr;
        PFN_vkGetDeviceProcAddr GetDeviceProcAddr = nullptr;
    };

    InstanceFunctions g_instance;
    std::mutex g_gate;

    struct Context
    {
        VkDeviceContext device{};
        FfxInterface backend{};
        void* scratch = nullptr;
        FfxFsr3UpscalerContext fsr{};
        bool created = false;

        // The dilated depth, dilated motion and reconstructed previous depth FSR's dispatch takes from its caller, made
        // through the backend as the SDK's own ffx-api provider makes them (ffx_provider_fsr3upscale.cpp).
        FfxResourceInternal shared[3]{};
        int sharedCount = 0;
    };

    void DestroyShared(Context* context)
    {
        for (int i = 0; i < context->sharedCount; ++i)
        {
            context->backend.fpDestroyResource(&context->backend, context->shared[i], 0);
        }

        context->sharedCount = 0;
    }

    template <typename T> T Load(PFN_vkGetInstanceProcAddr get, VkInstance instance, const char* name)
    {
        return reinterpret_cast<T>(get(instance, name));
    }

    FfxResource Resource(const CaelithasFsrImage& image, const wchar_t* name, FfxResourceStates state)
    {
        if (image.Image == 0)
        {
            FfxResource none{};
            return none;
        }

        VkImageCreateInfo info{};
        info.sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO;
        info.imageType = VK_IMAGE_TYPE_2D;
        info.format = static_cast<VkFormat>(image.Format);
        info.extent = {static_cast<uint32_t>(image.Width), static_cast<uint32_t>(image.Height), 1};
        info.mipLevels = 1;
        info.arrayLayers = 1;
        info.usage = static_cast<VkImageUsageFlags>(image.Usage);
        auto vkImage = reinterpret_cast<VkImage>(image.Image);
        return ffxGetResourceVK(vkImage, ffxGetImageResourceDescriptionVK(vkImage, info), name, state);
    }
} // namespace

// The prototypes ffx_vk.cpp calls. Hidden from other libraries (CMAKE_CXX_VISIBILITY_PRESET hidden, -Bsymbolic).
extern "C"
{
    VKAPI_ATTR void VKAPI_CALL vkGetPhysicalDeviceProperties(VkPhysicalDevice physicalDevice,
                                                             VkPhysicalDeviceProperties* properties)
    {
        g_instance.GetPhysicalDeviceProperties(physicalDevice, properties);
    }

    VKAPI_ATTR void VKAPI_CALL vkGetPhysicalDeviceProperties2(VkPhysicalDevice physicalDevice,
                                                              VkPhysicalDeviceProperties2* properties)
    {
        g_instance.GetPhysicalDeviceProperties2(physicalDevice, properties);
    }

    VKAPI_ATTR void VKAPI_CALL vkGetPhysicalDeviceFeatures(VkPhysicalDevice physicalDevice,
                                                           VkPhysicalDeviceFeatures* features)
    {
        g_instance.GetPhysicalDeviceFeatures(physicalDevice, features);
    }

    VKAPI_ATTR void VKAPI_CALL vkGetPhysicalDeviceFeatures2(VkPhysicalDevice physicalDevice,
                                                            VkPhysicalDeviceFeatures2* features)
    {
        g_instance.GetPhysicalDeviceFeatures2(physicalDevice, features);
    }

    VKAPI_ATTR void VKAPI_CALL vkGetPhysicalDeviceMemoryProperties(VkPhysicalDevice physicalDevice,
                                                                   VkPhysicalDeviceMemoryProperties* properties)
    {
        g_instance.GetPhysicalDeviceMemoryProperties(physicalDevice, properties);
    }

    VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL vkGetDeviceProcAddr(VkDevice device, const char* name)
    {
        return g_instance.GetDeviceProcAddr(device, name);
    }

    // Called by the backend's breadcrumbs set-up, the one device function it does not load through its own table.
    VKAPI_ATTR VkResult VKAPI_CALL vkCreateBuffer(VkDevice device, const VkBufferCreateInfo* info,
                                                  const VkAllocationCallbacks* allocator, VkBuffer* buffer)
    {
        auto create = reinterpret_cast<PFN_vkCreateBuffer>(g_instance.GetDeviceProcAddr(device, "vkCreateBuffer"));
        return create(device, info, allocator, buffer);
    }

    // The backend's hook for frame generation's swapchain, which lives in sources this library leaves out: it never
    // generates Frames (docs/design/render-scale.md).
    FfxErrorCode ffxSetFrameGenerationConfigToSwapchainVK(FfxFrameGenerationConfig const*)
    {
        return FFX_ERROR_INVALID_ARGUMENT;
    }

    // The backend turns on wave64, FP16, synchronization2 and AMD-only paths for every extension the physical device
    // lists, whether or not the device was created with it. The engine enables none of those features, so the backend
    // sees no device extensions at all and takes its baseline paths: wave32, FP32 and plain barriers.
    VKAPI_ATTR VkResult VKAPI_CALL vkEnumerateDeviceExtensionProperties(VkPhysicalDevice, const char*, uint32_t* count,
                                                                        VkExtensionProperties*)
    {
        *count = 0;
        return VK_SUCCESS;
    }
}

CAELITHAS_FSR_API int32_t caelithas_fsr_version() { return CAELITHAS_FSR_VERSION; }

CAELITHAS_FSR_API int32_t caelithas_fsr_effect_version()
{
    return FFX_FSR3UPSCALER_VERSION_MAJOR * 10000 + FFX_FSR3UPSCALER_VERSION_MINOR * 100 +
           FFX_FSR3UPSCALER_VERSION_PATCH;
}

CAELITHAS_FSR_API int32_t caelithas_fsr_create(const CaelithasFsrDevice* device,
                                               const CaelithasFsrContextDescription* description, uint64_t* context)
{
    if (context != nullptr)
    {
        *context = 0;
    }

    if (device == nullptr || description == nullptr || context == nullptr || device->GetInstanceProcAddr == 0)
    {
        return FFX_ERROR_INVALID_POINTER;
    }

    // Loaded into a table of its own and kept only when complete: a failed create leaves a live context's intact.
    auto get = reinterpret_cast<PFN_vkGetInstanceProcAddr>(device->GetInstanceProcAddr);
    auto instance = reinterpret_cast<VkInstance>(device->Instance);
    InstanceFunctions loaded;
    loaded.GetPhysicalDeviceProperties =
        Load<PFN_vkGetPhysicalDeviceProperties>(get, instance, "vkGetPhysicalDeviceProperties");
    loaded.GetPhysicalDeviceProperties2 =
        Load<PFN_vkGetPhysicalDeviceProperties2>(get, instance, "vkGetPhysicalDeviceProperties2");
    loaded.GetPhysicalDeviceFeatures =
        Load<PFN_vkGetPhysicalDeviceFeatures>(get, instance, "vkGetPhysicalDeviceFeatures");
    loaded.GetPhysicalDeviceFeatures2 =
        Load<PFN_vkGetPhysicalDeviceFeatures2>(get, instance, "vkGetPhysicalDeviceFeatures2");
    loaded.GetPhysicalDeviceMemoryProperties =
        Load<PFN_vkGetPhysicalDeviceMemoryProperties>(get, instance, "vkGetPhysicalDeviceMemoryProperties");
    loaded.GetDeviceProcAddr = Load<PFN_vkGetDeviceProcAddr>(get, instance, "vkGetDeviceProcAddr");
    if (loaded.GetDeviceProcAddr == nullptr || loaded.GetPhysicalDeviceProperties == nullptr ||
        loaded.GetPhysicalDeviceProperties2 == nullptr || loaded.GetPhysicalDeviceFeatures == nullptr ||
        loaded.GetPhysicalDeviceFeatures2 == nullptr || loaded.GetPhysicalDeviceMemoryProperties == nullptr)
    {
        return FFX_ERROR_BACKEND_API_ERROR;
    }

    const std::scoped_lock lock(g_gate);
    g_instance = loaded;
    auto* created = new (std::nothrow) Context();
    if (created == nullptr)
    {
        return FFX_ERROR_OUT_OF_MEMORY;
    }

    created->device.vkDevice = reinterpret_cast<VkDevice>(device->Device);
    created->device.vkPhysicalDevice = reinterpret_cast<VkPhysicalDevice>(device->PhysicalDevice);
    created->device.vkDeviceProcAddr = g_instance.GetDeviceProcAddr;
    auto physical = created->device.vkPhysicalDevice;
    const auto scratchSize = ffxGetScratchMemorySizeVK(physical, FFX_FSR3UPSCALER_CONTEXT_COUNT);
    created->scratch = ::operator new(scratchSize, std::nothrow);
    if (created->scratch == nullptr)
    {
        delete created;
        return FFX_ERROR_OUT_OF_MEMORY;
    }

    std::memset(created->scratch, 0, scratchSize);
    auto result = ffxGetInterfaceVK(&created->backend, ffxGetDeviceVK(&created->device), created->scratch, scratchSize,
                                    FFX_FSR3UPSCALER_CONTEXT_COUNT);
    if (result == FFX_OK)
    {
        FfxFsr3UpscalerContextDescription fsr{};
        // HDR linear colour, motion at the render size and without jitter, reversed-Z with an infinite far plane
        // (docs/design/render-scale.md, "The seam"), and a Render Scale that changes at run time.
        fsr.flags = static_cast<uint32_t>(FFX_FSR3UPSCALER_ENABLE_HIGH_DYNAMIC_RANGE) |
                    static_cast<uint32_t>(FFX_FSR3UPSCALER_ENABLE_DEPTH_INVERTED) |
                    static_cast<uint32_t>(FFX_FSR3UPSCALER_ENABLE_DEPTH_INFINITE) |
                    static_cast<uint32_t>(FFX_FSR3UPSCALER_ENABLE_DYNAMIC_RESOLUTION);
        fsr.maxRenderSize = {static_cast<uint32_t>(description->MaxRenderWidth),
                             static_cast<uint32_t>(description->MaxRenderHeight)};
        fsr.maxUpscaleSize = {static_cast<uint32_t>(description->OutputWidth),
                              static_cast<uint32_t>(description->OutputHeight)};
        fsr.backendInterface = created->backend;
        result = ffxFsr3UpscalerContextCreate(&created->fsr, &fsr);
        created->created = result == FFX_OK;
    }

    if (result == FFX_OK)
    {
        FfxFsr3UpscalerSharedResourceDescriptions shared{};
        result = ffxFsr3UpscalerGetSharedResourceDescriptions(&created->fsr, &shared);
        const FfxCreateResourceDescription* descriptions[3] = {&shared.dilatedDepth, &shared.dilatedMotionVectors,
                                                               &shared.reconstructedPrevNearestDepth};
        for (int i = 0; i < 3 && result == FFX_OK; ++i)
        {
            result = created->backend.fpCreateResource(&created->backend, descriptions[i], 0, &created->shared[i]);
            if (result == FFX_OK)
            {
                created->sharedCount = i + 1;
            }
        }
    }

    if (result != FFX_OK)
    {
        DestroyShared(created);
        if (created->created)
        {
            ffxFsr3UpscalerContextDestroy(&created->fsr);
        }

        ::operator delete(created->scratch);
        delete created;
        return result;
    }

    *context = reinterpret_cast<uint64_t>(created);
    return FFX_OK;
}

CAELITHAS_FSR_API int32_t caelithas_fsr_dispatch(uint64_t context, const CaelithasFsrDispatch* dispatch)
{
    auto* fsr = reinterpret_cast<Context*>(context);
    if (fsr == nullptr || dispatch == nullptr || dispatch->CommandBuffer == 0)
    {
        return FFX_ERROR_INVALID_POINTER;
    }

    FfxFsr3UpscalerDispatchDescription d{};
    d.commandList = ffxGetCommandListVK(reinterpret_cast<VkCommandBuffer>(dispatch->CommandBuffer));
    d.color = Resource(dispatch->Colour, L"FSR3_InputColor", FFX_RESOURCE_STATE_COMPUTE_READ);
    d.depth = Resource(dispatch->Depth, L"FSR3_InputDepth", FFX_RESOURCE_STATE_COMPUTE_READ);
    d.motionVectors = Resource(dispatch->Motion, L"FSR3_InputMotionVectors", FFX_RESOURCE_STATE_COMPUTE_READ);
    d.reactive = Resource(dispatch->Reactive, L"FSR3_InputReactiveMap", FFX_RESOURCE_STATE_COMPUTE_READ);
    d.output = Resource(dispatch->Output, L"FSR3_UpscaledOutput", FFX_RESOURCE_STATE_UNORDERED_ACCESS);
    d.dilatedDepth = fsr->backend.fpGetResource(&fsr->backend, fsr->shared[0]);
    d.dilatedMotionVectors = fsr->backend.fpGetResource(&fsr->backend, fsr->shared[1]);
    d.reconstructedPrevNearestDepth = fsr->backend.fpGetResource(&fsr->backend, fsr->shared[2]);
    d.jitterOffset = {dispatch->JitterX, dispatch->JitterY};
    d.motionVectorScale = {dispatch->MotionScaleX, dispatch->MotionScaleY};
    d.renderSize = {static_cast<uint32_t>(dispatch->RenderWidth), static_cast<uint32_t>(dispatch->RenderHeight)};
    d.upscaleSize = {static_cast<uint32_t>(dispatch->UpscaleWidth), static_cast<uint32_t>(dispatch->UpscaleHeight)};
    d.enableSharpening = dispatch->Sharpness >= 0.0f;
    d.sharpness = dispatch->Sharpness >= 0.0f ? dispatch->Sharpness : 0.0f;
    d.frameTimeDelta = dispatch->FrameTimeMilliseconds;
    d.preExposure = dispatch->PreExposure;
    d.reset = dispatch->Reset != 0;
    // Reversed-Z with an infinite far plane: FSR takes the far plane as cameraNear (FLT_MAX) and the near one as
    // cameraFar.
    d.cameraNear = FLT_MAX;
    d.cameraFar = dispatch->Near;
    d.cameraFovAngleVertical = dispatch->VerticalFov;
    d.viewSpaceToMetersFactor = 1.0f;
    return ffxFsr3UpscalerContextDispatch(&fsr->fsr, &d);
}

CAELITHAS_FSR_API void caelithas_fsr_destroy(uint64_t context)
{
    auto* fsr = reinterpret_cast<Context*>(context);
    if (fsr == nullptr)
    {
        return;
    }

    DestroyShared(fsr);
    if (fsr->created)
    {
        ffxFsr3UpscalerContextDestroy(&fsr->fsr);
    }

    ::operator delete(fsr->scratch);
    delete fsr;
}

// NOLINTEND(performance-no-int-to-ptr, bugprone-invalid-enum-default-initialization)
