# Asset import toolchain (M2 slice 1c)

2026-12-12. Legend: [V] = read at the source or measured this session; [S] = secondary; [M] = memory or judgement, re-verify. Not legal advice. Extends [asset-import.md](asset-import.md) and [asset-import-streaming.md](asset-import-streaming.md#7-toolchain-spike-slice-1c); decisions in [assets.md](../design/assets.md). Spike code: branch `spike/m2-import` (never merged).

## 1. libktx

- KTX-Software v4.4.2 (2025-10-04) ships a Windows x64 installer (.exe, no zip), Linux x86_64 .tar.bz2, .deb and .rpm, and pyktx wheels. vcpkg (`ktx` 4.4.2) and ConanCenter (4.4.2) have ports. [V] https://api.github.com/repos/KhronosGroup/KTX-Software/releases/latest ; https://conan.io/center/recipes/ktx
- Repo licence: Apache-2.0 for its own files, REUSE texts for the rest. `external/etcdec/etcdec.cxx` is under an Ericsson licence that is not open source; the CMake option `LIBKTX_FEATURE_ETC_UNPACK=NO` leaves it out. [V] https://raw.githubusercontent.com/KhronosGroup/KTX-Software/main/LICENSE.md
- **BRUTAL.Ktx.Native 2026.10.2** ships `Ktx.dll` (win-x64, 1.9 MB), `libKtx.so` (linux-x64, 2.9 MB) and osx-arm64. It is built from KTX-Software 4.4.0-28-g60cf5413 with Basis Universal 1.16, zstd 1.5.5, astc-encoder 5.3.0, dfdutils and Vulkan-Headers. The notice lists no etcdec, and neither binary contains the string. [V] package files. BRUTAL.Ktx (managed, net10.0) binds `ktxTexture2_CompressBasisEx`, `TranscodeBasis`, `DeflateZstd` and `KtxBasisParams` with every UASTC field. [V]
- `ktxTexture2_TranscodeBasis(…, KTX_TTF_BC7_RGBA)` after `CompressBasisEx` with `uastc = true` gives UASTC then BC7. UASTC levels run from 0 (fastest) to 4 (very slow). Only RDO with `uastcRDONoMultithreading` is documented as deterministic. [V] https://github.khronos.org/KTX-Software/libktx/structktxBasisParams.html
- BC5 from UASTC takes the R and A channels, so a normal map needs the input swizzle `rrrg`. [V] measured: without the swizzle G is constant (8.9 dB).

## 2. bc7enc_rdo

- Licence: you may choose MIT (Richard Geldreich, Jr., 2020-2021) or the Unlicense for every file except two. `bc7e.ispc` is Apache-2.0 (Binomial), and LodePNG has its own zlib-style licence. The README asks for attribution but does not require it. [V] https://raw.githubusercontent.com/richgel999/bc7enc_rdo/master/LICENSE
- Commit b9438627 (2026-07-30). `bc7enc.cpp` is the scalar BC7 encoder, using modes 1, 5, 6 and 7 only; `-u0`–`-u4` set its level. The ISPC `bc7e` (all modes) needs Intel ISPC, which the repository ships as an `.exe`; the spike did not run that `.exe`. `rgbcx` does BC1–BC5. The CLI prints PSNR and writes the decoded PNG unless `-g` is given. OpenMP is on, and `-zt` makes RDO single-threaded. [V] source
- Builds with CMake on MSVC 18 as it is (CMake 4 needs `-DCMAKE_POLICY_VERSION_MINIMUM=3.5`). GCC 13 rejects `ert.h`, which lacks `<cstdint>`; `-include cstdint` fixes it. [V] measured
- Basis Universal now carries `basisu_bc7e_scalar` (Apache-2.0), a plain C++ port of bc7e. [V] https://github.com/BinomialLLC/basis_universal/tree/master/encoder

## 3. BC7 and BC5 measured

Poly Haven 1k PNGs of the sample's textures, Windows, 16 threads, mean of three textures. PSNR is measured by our `bc7psnr`: it decodes with bc7enc_rdo's `bc7decomp` or `rgbcx` and compares against the PNG, so both encoders get the same metric. Time is the encode only, except that bc7enc_rdo's time includes starting its process. [V]

| Map | Encoder | Settings | ms | PSNR dB | zstd-19 KiB of 1024 |
| --- | --- | --- | ---: | ---: | ---: |
| Colour, BC7 (RGB) | libktx | UASTC L2 | ~400 | 44.8 | 818 |
| Colour, BC7 (RGB) | libktx | UASTC L4 | ~16,000 | 45.0 | 818 |
| Colour, BC7 (RGB) | libktx | UASTC L2, RDO 1.0 | ~2,200 | 43.7 | 790 |
| Colour, BC7 (RGB) | bc7enc_rdo | `-u4` | ~250 | 46.5 | 864 |
| Colour, BC7 (RGB) | bc7enc_rdo | `-u4 -z1.0` | ~600 | 41.2 | 803 |
| Normal, BC5 (RG) | libktx | UASTC L2 to BC5, `rrrg` | ~700 | 34.8 | 868 |
| Normal, BC5 (RG) | bc7enc_rdo | `-5` (rgbcx) | ~470 | 43.0 | 1010 |
| Normal, BC7 (RG) | libktx | UASTC L2 | ~450 | 35.4 | 877 |
| Normal, BC7 (RG) | bc7enc_rdo | `-u4` | ~370 | 33.2 | 952 |

- UASTC is a lossy intermediate, so BC7 from it trails a direct BC7 encode on colour, and BC5 from it trails by about 8 dB. UASTC level 4 costs 40× the time for 0.2 dB.
- bc7enc_rdo's RDO trades 5 dB for 7% smaller zstd output, against libktx's 1 dB for 3%. A smaller pack is not worth that much quality.
- Repeat runs gave the same bytes for both encoders without RDO. libktx RDO was repeatable only with `uastcRDONoMultithreading`. [V]
- Cross-OS, from a GitHub Linux runner (4-core EPYC 7763, GCC) against Windows (MSVC). [V]
  - libktx without RDO and rgbcx BC5 gave identical bytes.
  - libktx RDO differed on four of six maps.
  - bc7enc.cpp BC7 differed at identical PSNR: GCC fuses multiply-adds by default. Built with `-ffp-contract=off`, all six maps matched MSVC byte for byte.

## 4. Ogg Vorbis and zstd under NativeAOT

- NVorbis 0.10.5 (MIT, netstandard2.0, 2022-10-16) has no `IsAotCompatible` and needs none. A NativeAOT publish of the probe gave 0 AOT, trim and build warnings on Windows and Linux. The decoded PCM hashed the same on both OSes and matched ffmpeg to 3e-7. [V] measured; https://github.com/NVorbis/NVorbis
- **ShyRed.NVorbis 0.10.5-nogc.3** (MIT, nuget.org, a fork of the v0.10.5 tag) makes packet and page reading, and decoding, free of allocations, and fixes seeks inside one-page streams and the first and last page. Measured on a second decode of a 1 s file: upstream allocates 356,856 bytes, the fork 0. On the one-page `click_002.ogg`, a seek to 0 then a full read returns 442 of 442 frames with the fork, against 384 upstream. The fork also gives the same 0 warnings and the same PCM. [V] https://github.com/ShyRed/NVorbis/tree/fix/no-garbage-per-packet ; measured
- Both decode 448 frames past the last granule position of `scroll_003.ogg`, the trailing silence that ffmpeg trims. After `SamplePosition = 0`, a full read returns 43,200 frames instead of 44,101. A decoder must trim to the granule length. [V] measured
- No stb_vorbis fallback was needed.
- The .NET 11 BCL zstd links `libzstd_static` into `System.IO.Compression.Native`, with a `.Aot` static library for NativeAOT. [V] https://github.com/dotnet/runtime/blob/main/src/native/libs/System.IO.Compression.Native/CMakeLists.txt. These all round-tripped under NativeAOT on both OSes, with nothing beside the executable:
  - `ZstandardEncoder.TryCompress`;
  - `ZstandardDecoder.TryDecompress` and `Decompress`, which returns `OperationStatus.Done`;
  - `ZstandardStream`.

  [V] measured. API: https://learn.microsoft.com/en-us/dotnet/api/system.io.compression.zstandarddecoder?view=net-11.0

## 5. CC0 sources and how they state it

- **Poly Haven**: "Our assets are all licensed as CC0". No credit is needed. Site text, logos and renders are not CC0. The API gives each asset's authors and each file's MD5. [V] https://polyhaven.com/license ; https://api.polyhaven.com/info/rock_face. Its 1k PNGs are 1.7 to 6.6 MB a map (16-bit), and its 1k JPEGs 0.5 to 1.1 MB.
- **ambientCG**: everything is CC0 1.0, credit is optional, and there is no author per asset. The 1k zips are 8 to 19 MB, and a 1k PNG normal map alone is about 6 MB. [V] https://docs.ambientcg.com/license/
- **Kenney**: the pack's `License.txt` says "License: (Creative Commons Zero, CC0)", and credit is not mandatory. OpenGameArt mirrors Interface Sounds 1.0 (834,536 bytes, 100 Ogg files). [V] https://kenney.nl/assets/interface-sounds ; https://opengameart.org/content/interface-sounds
- **Khronos glTF-Sample-Assets**: each model has a `LICENSE.md` and `metadata.json`. Avocado: "CC0-1.0", artist Microsoft, 2017, owner Public; metadata is CC BY 4.0. `Avocado.glb` is 8,110,040 bytes, about 8 MB of it PNG textures. Smaller CC0 models (NormalTangentTest 1.8 MB, TextureCoordinateTest 14 KB) are test objects. [V] https://github.com/KhronosGroup/glTF-Sample-Assets/tree/e124e8d8d7330a5372bc2b4d00d39a4a9d7997ea/Models/Avocado

## Consequences

- `Cook` encodes BC7 and BC5 with bc7enc_rdo, at `-u4` with no RDO, through our own native build for win-x64 and linux-x64 from pinned source with the `<cstdint>` fix. It is never shipped. libktx stays for `KHR_texture_basisu` sources only. Slice 9 picks a BC6H encoder (bc7enc_rdo has none) and decides whether to try `basisu_bc7e_scalar` for more BC7 quality.
- Build bc7enc_rdo with `-ffp-contract=off` (GCC) and `/fp:precise` (MSVC, the default), and never with RDO. Cooked bytes are then the same on both OSes, so importer goldens can be hashes.
- Ogg: NVorbis is AOT-safe. `Cook` validates with it; M6 plays with ShyRed.NVorbis (zero allocation) once it trims to the granule length.
- Pack zstd: the BCL, nothing extra to ship.
