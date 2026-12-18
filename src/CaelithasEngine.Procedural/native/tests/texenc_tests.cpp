// The native harness for caelithas_texenc (docs/design/testing-and-ci.md, "Native code"): calls the exported entry
// points directly, as Texenc.cs does through LibraryImport, on buffers of exactly the size the contract in texenc.h
// gives, so AddressSanitizer catches any read or write past them. CTest runs it in the PR tier under ASan and UBSan.
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

#include "texenc.h"

#if defined(CAELITHAS_NATIVE_SANITIZE) && !defined(__SANITIZE_ADDRESS__)
#if !defined(__has_feature)
#error "CAELITHAS_NATIVE_SANITIZE is on, but this compiler did not turn AddressSanitizer on"
#elif !__has_feature(address_sanitizer)
#error "CAELITHAS_NATIVE_SANITIZE is on, but this compiler did not turn AddressSanitizer on"
#endif
#endif

namespace
{
    constexpr size_t TexelsPerBlock = 16;
    constexpr size_t BytesPerBlock = 16;

    int failures = 0;

    void Check(bool condition, const char* what, double value)
    {
        if (!condition)
        {
            std::printf("FAIL: %s (%g)\n", what, value);
            failures++;
        }
    }

    // A deterministic mix of blocks: horizontal and vertical ramps, a flat colour, black, white and noise.
    std::vector<uint8_t> Rgba8Blocks(int blocks)
    {
        std::vector<uint8_t> texels(static_cast<size_t>(blocks) * TexelsPerBlock * 4);
        uint32_t state = 12345;
        for (size_t i = 0; i < texels.size(); i++)
        {
            const size_t texel = (i / 4) % TexelsPerBlock;
            const auto column = static_cast<int>(texel % 4);
            const auto row = static_cast<int>(texel / 4);
            const auto channel = static_cast<int>(i % 4);
            state = (state * 1664525U) + 1013904223U;
            int value = 0;
            switch ((i / (TexelsPerBlock * 4)) % 6)
            {
            case 0: value = 32 + (column * 40) + (channel * 10); break;
            case 1: value = 200 - (row * 30) - (channel * 5); break;
            case 2: value = 90 + (channel * 30); break;
            case 3: value = 0; break;
            case 4: value = 255; break;
            default: value = static_cast<int>(state >> 24U); break;
            }
            texels[i] = static_cast<uint8_t>(value);
        }
        return texels;
    }

    // Peak signal-to-noise ratio, in dB, of the channels selected by mask (bit c for channel c), over the non-noise
    // blocks.
    double Psnr(const std::vector<uint8_t>& a, const std::vector<uint8_t>& b, unsigned mask)
    {
        double sum = 0.0;
        int count = 0;
        for (size_t i = 0; i < a.size(); i++)
        {
            const size_t block = i / (TexelsPerBlock * 4);
            if (block % 6 == 5 || (mask & (1U << (i % 4))) == 0)
            {
                continue;
            }
            const double d = static_cast<double>(a[i]) - static_cast<double>(b[i]);
            sum += d * d;
            count++;
        }
        if (sum == 0.0)
        {
            return 99.0;
        }
        return 10.0 * std::log10((255.0 * 255.0) / (sum / count));
    }

    // Every block's bytes depend on its texels only: encoding block i alone gives the bytes of block i in a run.
    template <typename Texel, typename Encode>
    bool BlocksAreIndependent(const std::vector<Texel>& texels, const std::vector<uint8_t>& run, int blocks,
                              Encode encode)
    {
        constexpr size_t PerBlock = TexelsPerBlock * 4;
        for (size_t b = 0; b < static_cast<size_t>(blocks); b++)
        {
            const std::vector<Texel> one(&texels[b * PerBlock], &texels[b * PerBlock] + PerBlock);
            std::vector<uint8_t> output(BytesPerBlock);
            encode(one.data(), 1, output.data());
            if (std::memcmp(output.data(), &run[b * BytesPerBlock], BytesPerBlock) != 0)
            {
                return false;
            }
        }
        return true;
    }

    void Bc7RoundTrips(int blocks)
    {
        const std::vector<uint8_t> texels = Rgba8Blocks(blocks);
        std::vector<uint8_t> encoded(static_cast<size_t>(blocks) * BytesPerBlock);
        texenc_bc7(texels.data(), blocks, encoded.data());
        std::vector<uint8_t> decoded(texels.size());
        texenc_decode_bc7(encoded.data(), blocks, decoded.data());

        Check(Psnr(texels, decoded, 0xFU) >= 48.0, "BC7 PSNR of RGBA ramps and flats >= 48 dB",
              Psnr(texels, decoded, 0xFU));
        Check(BlocksAreIndependent(texels, encoded, blocks, texenc_bc7), "BC7 blocks are independent", blocks);
    }

    void Bc5RoundTrips(int blocks)
    {
        const std::vector<uint8_t> texels = Rgba8Blocks(blocks);
        std::vector<uint8_t> encoded(static_cast<size_t>(blocks) * BytesPerBlock);
        texenc_bc5(texels.data(), blocks, encoded.data());
        std::vector<uint8_t> decoded(texels.size());
        texenc_decode_bc5(encoded.data(), blocks, decoded.data());

        Check(Psnr(texels, decoded, 0x3U) >= 35.0, "BC5 PSNR of R and G ramps and flats >= 35 dB",
              Psnr(texels, decoded, 0x3U));
        bool blueAndAlpha = true;
        for (size_t i = 0; i < decoded.size(); i += 4)
        {
            blueAndAlpha = blueAndAlpha && decoded[i + 2] == 0 && decoded[i + 3] == 255;
        }
        Check(blueAndAlpha, "BC5 decodes to blue 0 and alpha 255", blocks);
        Check(BlocksAreIndependent(texels, encoded, blocks, texenc_bc5), "BC5 blocks are independent", blocks);
    }

    void Bc6hRoundTrips(int blocks)
    {
        // Linear HDR radiance, one smooth patch a block at exposures from a dim 0.01 to a bright 1600, the range of sky
        // and sun Cook encodes.
        std::vector<float> texels(static_cast<size_t>(blocks) * TexelsPerBlock * 4);
        for (size_t i = 0; i < texels.size(); i++)
        {
            const size_t block = i / (TexelsPerBlock * 4);
            const size_t texel = (i / 4) % TexelsPerBlock;
            const size_t x = texel % 4;
            const size_t y = texel / 4;
            const auto column = static_cast<float>(x);
            const auto row = static_cast<float>(y);
            const float exposure = 0.01F * std::pow(4.0F, static_cast<float>(block % 10));
            texels[i] =
                exposure * (1.0F + (0.1F * column) + (0.05F * row)) * (1.0F + (0.1F * static_cast<float>(i % 4)));
        }
        std::vector<uint8_t> encoded(static_cast<size_t>(blocks) * BytesPerBlock);
        texenc_bc6h(texels.data(), blocks, encoded.data());
        std::vector<float> decoded(texels.size());
        texenc_decode_bc6h(encoded.data(), blocks, decoded.data());

        double worst = 0.0;
        for (size_t i = 0; i < texels.size(); i++)
        {
            if (i % 4 == 3)
            {
                Check(decoded[i] == 1.0F, "BC6H decodes alpha to 1", decoded[i]);
                continue;
            }
            const double error = std::fabs(decoded[i] - texels[i]) / texels[i];
            worst = error > worst ? error : worst;
        }
        Check(worst <= 0.05, "BC6H relative error of HDR patches <= 5%", worst);
        Check(BlocksAreIndependent(texels, encoded, blocks, texenc_bc6h), "BC6H blocks are independent", blocks);
    }

    void ZeroBlocksWriteNothing()
    {
        uint8_t output[BytesPerBlock];
        std::memset(output, 0xA5, sizeof(output));
        const uint8_t texels[TexelsPerBlock * 4] = {};
        const float hdr[TexelsPerBlock * 4] = {};
        texenc_bc7(texels, 0, output);
        texenc_bc5(texels, 0, output);
        texenc_bc6h(hdr, 0, output);
        bool untouched = true;
        for (const uint8_t value : output)
        {
            untouched = untouched && value == 0xA5;
        }
        Check(untouched, "zero blocks write nothing", 0);
    }
} // namespace

int main()
try
{
    texenc_init();
    texenc_init();

    // One block, and runs that cover every block kind in Rgba8Blocks more than once.
    for (const int blocks : {1, 7, 13})
    {
        Bc7RoundTrips(blocks);
        Bc5RoundTrips(blocks);
        Bc6hRoundTrips(blocks);
    }
    ZeroBlocksWriteNothing();

    std::printf("texenc_tests: %s (version %d)\n", failures == 0 ? "passed" : "FAILED", texenc_version());
    return failures == 0 ? 0 : 1;
}
catch (...)
{
    std::printf("texenc_tests: FAILED (exception)\n");
    return 1;
}
