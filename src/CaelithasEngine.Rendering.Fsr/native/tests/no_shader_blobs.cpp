// Stands in for the FSR 3.1 upscaler's shader blobs (ffx_fsr3upscaler_shaderblobs.cpp) in the harness build, which
// configures from a plain checkout: the permutation headers it would compile in come only from the SDK's shader
// compiler, which runs on Windows (generate-shaders.sh). A context cannot be created without them; the harness never
// creates one.
#include <ffx_fsr3upscaler_shaderblobs.h>

FfxErrorCode fsr3UpscalerGetPermutationBlobByIndex(FfxFsr3UpscalerPass /*passId*/, uint32_t /*permutationOptions*/,
                                                   FfxShaderBlob* /*outBlob*/)
{
    return FFX_ERROR_INVALID_ARGUMENT;
}

FfxErrorCode fsr3UpscalerIsWave64(uint32_t /*permutationOptions*/, bool& isWave64)
{
    isWave64 = false;
    return FFX_ERROR_INVALID_ARGUMENT;
}
