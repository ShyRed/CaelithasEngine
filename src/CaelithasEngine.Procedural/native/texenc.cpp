// caelithas_texenc: the block encoders Cook's texture importer calls (docs/design/asset-cook.md). Each function encodes
// a run of 4 x 4 blocks whose texels the caller lays out contiguously, block after block, so the caller chooses the
// threading and every block's bytes depend only on its texels.
#include <cstdint>
#include <cstring>
#include "bc7enc.h"
#include "rgbcx.h"
#if !defined(_MSC_VER)
#include <sal.h>
#endif
#include <DirectXMath.h>
#include "BC.h"
#include "texenc.h"

// Bump with any change to these sources, their flags or the parameters below that changes the built binaries
// (texenc.yml fails its fresh-equals-committed check): Cook's texture importer checks it.
static const int32_t TexencVersion = 1;

TEXENC_API int32_t texenc_version() { return TexencVersion; }

// Builds the encoders' tables. Call once before encoding; calling again is harmless.
TEXENC_API void texenc_init()
{
    static bool done = false;
    if (!done)
    {
        bc7enc_compress_block_init();
        rgbcx::init(rgbcx::bc1_approx_mode::cBC1Ideal);
        done = true;
    }
}

// Block offsets multiply in int32_t. Texenc.cs passes managed arrays, which hold at most int.MaxValue elements, so
// blocks * 64 always fits. Widening them changes the binaries, so it waits for the next TexencVersion (README.md).
// NOLINTBEGIN(bugprone-implicit-widening-of-multiplication-result)

// BC7 from RGBA8 with bc7enc at uber level 4, all 64 partitions, linear channel weights and no RDO, as slice 1c
// measured.
TEXENC_API void texenc_bc7(const uint8_t* texels, int32_t blocks, uint8_t* output)
{
    bc7enc_compress_block_params params;
    bc7enc_compress_block_params_init(&params);
    bc7enc_compress_block_params_init_linear_weights(&params);
    params.m_uber_level = 4;
    params.m_max_partitions = BC7ENC_MAX_PARTITIONS;
    for (int32_t i = 0; i < blocks; i++)
    {
        bc7enc_compress_block(output + (i * 16), texels + (i * 64), &params);
    }
}

// BC5 from the R and G channels of RGBA8 with rgbcx's high-quality BC4 search (radius 5, all modes).
TEXENC_API void texenc_bc5(const uint8_t* texels, int32_t blocks, uint8_t* output)
{
    for (int32_t i = 0; i < blocks; i++)
    {
        rgbcx::encode_bc5_hq(output + (i * 16), texels + (i * 64), 0, 1, 4, rgbcx::BC4_DEFAULT_SEARCH_RAD,
                             rgbcx::BC4_USE_ALL_MODES);
    }
}

// BC6H unsigned from linear RGBA float (alpha ignored) with DirectXTex's encoder, built without SIMD intrinsics.
TEXENC_API void texenc_bc6h(const float* texels, int32_t blocks, uint8_t* output)
{
    DirectX::XMVECTOR colours[NUM_PIXELS_PER_BLOCK];
    for (int32_t i = 0; i < blocks; i++)
    {
        const float* block = texels + (i * 64);
        for (int t = 0; t < NUM_PIXELS_PER_BLOCK; t++)
        {
            colours[t] = DirectX::XMVectorSet(block[t * 4], block[(t * 4) + 1], block[(t * 4) + 2], 1.0f);
        }

        DirectX::D3DXEncodeBC6HU(output + (i * 16), colours, DirectX::BC_FLAGS_NONE);
    }
}

// Decoders for tests and PSNR: BC7 and BC5 to RGBA8 (BC5 gives R, G, 0, 255), BC6H to RGBA float.
TEXENC_API void texenc_decode_bc6h(const uint8_t* input, int32_t blocks, float* texels)
{
    DirectX::XMVECTOR colours[NUM_PIXELS_PER_BLOCK];
    for (int32_t i = 0; i < blocks; i++)
    {
        DirectX::D3DXDecodeBC6HU(colours, input + (i * 16));
        for (int t = 0; t < NUM_PIXELS_PER_BLOCK; t++)
        {
            DirectX::XMStoreFloat4(reinterpret_cast<DirectX::XMFLOAT4*>(texels + (i * 64) + (t * 4)), colours[t]);
        }
    }
}

TEXENC_API void texenc_decode_bc7(const uint8_t* input, int32_t blocks, uint8_t* texels)
{
    DirectX::XMVECTOR colours[NUM_PIXELS_PER_BLOCK];
    for (int32_t i = 0; i < blocks; i++)
    {
        DirectX::D3DXDecodeBC7(colours, input + (i * 16));
        for (int t = 0; t < NUM_PIXELS_PER_BLOCK; t++)
        {
            DirectX::XMFLOAT4 c;
            DirectX::XMStoreFloat4(&c, colours[t]);
            uint8_t* o = texels + (i * 64) + (t * 4);
            // Rounds half up: right for the decoder's channels, which are in [0, 1].
            // NOLINTBEGIN(bugprone-incorrect-roundings)
            o[0] = static_cast<uint8_t>((c.x * 255.0f) + 0.5f);
            o[1] = static_cast<uint8_t>((c.y * 255.0f) + 0.5f);
            o[2] = static_cast<uint8_t>((c.z * 255.0f) + 0.5f);
            o[3] = static_cast<uint8_t>((c.w * 255.0f) + 0.5f);
            // NOLINTEND(bugprone-incorrect-roundings)
        }
    }
}

TEXENC_API void texenc_decode_bc5(const uint8_t* input, int32_t blocks, uint8_t* texels)
{
    for (int32_t i = 0; i < blocks; i++)
    {
        uint8_t* o = texels + (i * 64);
        std::memset(o, 0, 64);
        rgbcx::unpack_bc5(input + (i * 16), o, 0, 1, 4);
        for (int t = 0; t < NUM_PIXELS_PER_BLOCK; t++)
        {
            o[(t * 4) + 3] = 255;
        }
    }
}

// NOLINTEND(bugprone-implicit-widening-of-multiplication-result)
