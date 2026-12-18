// caelithas_fsr's exported entry points: a flat C interface over AMD's FidelityFX FSR 3.1 upscaler and its Vulkan
// backend, which ../Interop/FsrNative.cs imports and tests/fsr_tests.cpp calls. Every struct is blittable and every
// handle a 64-bit integer, so the managed side binds it with LibraryImport alone. Any change here bumps
// CAELITHAS_FSR_VERSION and FsrNative.ExpectedVersion together.
#pragma once
#include <cstdint>

#if defined(_WIN32) && defined(CAELITHAS_FSR_BUILD)
#define CAELITHAS_FSR_API extern "C" __declspec(dllexport)
#elif defined(_WIN32)
#define CAELITHAS_FSR_API extern "C" __declspec(dllimport)
#else
#define CAELITHAS_FSR_API extern "C" __attribute__((visibility("default")))
#endif

// The interface version caelithas_fsr_version returns.
constexpr int32_t CAELITHAS_FSR_VERSION = 2;

// The engine's Vulkan objects. The library loads every function it needs through GetInstanceProcAddr, device-level
// ones through the vkGetDeviceProcAddr that gives, so it never links the Vulkan loader itself.
struct CaelithasFsrDevice
{
    uint64_t Instance;            // VkInstance
    uint64_t PhysicalDevice;      // VkPhysicalDevice
    uint64_t Device;              // VkDevice
    uint64_t GetInstanceProcAddr; // PFN_vkGetInstanceProcAddr
};

// One image the upscaler reads or writes: its handle, its VkFormat, its full size and its VkImageUsageFlags.
struct CaelithasFsrImage
{
    uint64_t Image;
    int32_t Format;
    int32_t Width;
    int32_t Height;
    int32_t Usage;
};

// A context's fixed description: the largest render size and the output size it upscales to.
struct CaelithasFsrContextDescription
{
    int32_t MaxRenderWidth;
    int32_t MaxRenderHeight;
    int32_t OutputWidth;
    int32_t OutputHeight;
};

// One upscale, in FSR's terms (ffx_fsr3upscaler.h). Colour, depth and motion are in SHADER_READ_ONLY_OPTIMAL, the
// optional reactive mask too, and the output in GENERAL; every image is left in the layout it came in.
struct CaelithasFsrDispatch
{
    uint64_t CommandBuffer; // VkCommandBuffer
    CaelithasFsrImage Colour;
    CaelithasFsrImage Depth;
    CaelithasFsrImage Motion;
    CaelithasFsrImage Reactive; // Image 0: none
    CaelithasFsrImage Output;
    float JitterX;
    float JitterY;
    float MotionScaleX;
    float MotionScaleY;
    int32_t RenderWidth;
    int32_t RenderHeight;
    int32_t UpscaleWidth; // the View's area of the output, from its corner
    int32_t UpscaleHeight;
    float Sharpness; // FSR's RCAS sharpness, 0 to 1; negative turns it off
    float FrameTimeMilliseconds;
    float PreExposure;
    int32_t Reset;
    float Near;        // metres, with reversed-Z and an infinite far plane
    float VerticalFov; // radians
};

// The library's interface version: CAELITHAS_FSR_VERSION.
CAELITHAS_FSR_API int32_t caelithas_fsr_version();

// FSR's own version, major * 10000 + minor * 100 + patch (30104 for 3.1.4).
CAELITHAS_FSR_API int32_t caelithas_fsr_effect_version();

// Creates a context on the device: 0 with *context set, or FSR's FfxErrorCode with *context 0.
CAELITHAS_FSR_API int32_t caelithas_fsr_create(const CaelithasFsrDevice* device,
                                               const CaelithasFsrContextDescription* description, uint64_t* context);

// Records one upscale into the command buffer: 0, or FSR's FfxErrorCode.
CAELITHAS_FSR_API int32_t caelithas_fsr_dispatch(uint64_t context, const CaelithasFsrDispatch* dispatch);

// Destroys a context once the GPU has finished with it; 0 does nothing.
CAELITHAS_FSR_API void caelithas_fsr_destroy(uint64_t context);
