// The native harness for caelithas_fsr (docs/design/testing-and-ci.md, "Native code"): calls the exported entry points
// directly, as FsrNative.cs does through LibraryImport, without a GPU. It checks the versions, and that every entry
// point refuses what it cannot use without touching it: no device, a device whose loader gives no functions, no
// context. AddressSanitizer catches a leak or a stray access on those paths.
#include <cstdint>
#include <cstdio>

#include <vulkan/vulkan.h>

#include "caelithas_fsr.h"

#if defined(CAELITHAS_NATIVE_SANITIZE) && !defined(__SANITIZE_ADDRESS__)
#if !defined(__has_feature)
#error "CAELITHAS_NATIVE_SANITIZE is on, but this compiler did not turn AddressSanitizer on"
#elif !__has_feature(address_sanitizer)
#error "CAELITHAS_NATIVE_SANITIZE is on, but this compiler did not turn AddressSanitizer on"
#endif
#endif

namespace
{
    int failures = 0;

    void Check(bool condition, const char* what)
    {
        if (!condition)
        {
            std::printf("FAIL: %s\n", what);
            failures++;
        }
    }

    // A vkGetInstanceProcAddr whose loader has nothing: every function is missing.
    VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL NoFunction(VkInstance /*instance*/, const char* /*name*/)
    {
        return nullptr;
    }
} // namespace

int main()
{
    Check(caelithas_fsr_version() == CAELITHAS_FSR_VERSION, "the interface version");
    Check(caelithas_fsr_effect_version() == 30104, "FSR 3.1.4");

    const CaelithasFsrContextDescription description{1920, 1080, 1920, 1080};
    uint64_t context = 1;
    Check(caelithas_fsr_create(nullptr, &description, &context) != 0, "create refuses no device");
    Check(context == 0, "a refused create leaves no context");
    const CaelithasFsrDevice empty{};
    context = 1;
    Check(caelithas_fsr_create(&empty, &description, &context) != 0, "create refuses a device without a loader");
    Check(context == 0, "a create without a loader leaves no context");

    const CaelithasFsrDevice bare{1, 2, 3, reinterpret_cast<uint64_t>(&NoFunction)};
    context = 1;
    Check(caelithas_fsr_create(&bare, &description, &context) != 0, "create refuses a loader with no functions");
    Check(context == 0, "a refused create leaves no context");
    Check(caelithas_fsr_create(&bare, &description, nullptr) != 0, "create refuses nowhere to put the context");

    const CaelithasFsrDispatch dispatch{};
    Check(caelithas_fsr_dispatch(0, &dispatch) != 0, "dispatch refuses no context");
    Check(caelithas_fsr_dispatch(0, nullptr) != 0, "dispatch refuses no description");
    caelithas_fsr_destroy(0);

    std::printf("%s: %d failure(s)\n", failures == 0 ? "PASS" : "FAIL", failures);
    return failures == 0 ? 0 : 1;
}
