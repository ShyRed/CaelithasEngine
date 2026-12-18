// caelithas_texenc's exported entry points: what Texenc.cs imports and tests/texenc_tests.cpp calls. Each encoder takes
// `blocks` 4 x 4 blocks laid out block after block: 64 bytes (RGBA8) or 64 floats (RGBA float) of texels a block in,
// 16 bytes a block out. The decoders go the other way.
#pragma once
#include <cstdint>

#if defined(_WIN32) && defined(TEXENC_BUILD)
#define TEXENC_API extern "C" __declspec(dllexport)
#elif defined(_WIN32)
#define TEXENC_API extern "C" __declspec(dllimport)
#else
#define TEXENC_API extern "C" __attribute__((visibility("default")))
#endif

TEXENC_API int32_t texenc_version();
TEXENC_API void texenc_init();
TEXENC_API void texenc_bc7(const uint8_t* texels, int32_t blocks, uint8_t* output);
TEXENC_API void texenc_bc5(const uint8_t* texels, int32_t blocks, uint8_t* output);
TEXENC_API void texenc_bc6h(const float* texels, int32_t blocks, uint8_t* output);
TEXENC_API void texenc_decode_bc6h(const uint8_t* input, int32_t blocks, float* texels);
TEXENC_API void texenc_decode_bc7(const uint8_t* input, int32_t blocks, uint8_t* texels);
TEXENC_API void texenc_decode_bc5(const uint8_t* input, int32_t blocks, uint8_t* texels);
