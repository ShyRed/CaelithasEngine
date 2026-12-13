# Texture import: mips, normal maps, BC6H (M2 slice 9)

2026-12-13. Legend: [V] = read at the source or measured this session; [S] = secondary; [M] = memory or judgement, re-verify. Not legal advice. Extends [asset-import-toolchain.md](asset-import-toolchain.md); decisions in [assets.md](../design/assets.md).

## 1. sRGB-correct mips, box against Kaiser

- The sRGB decode is `c/12.92` for `c <= 0.04045`, else `((c+0.055)/1.055)^2.4`. Alpha is not converted. [V] https://registry.khronos.org/OpenGL/extensions/EXT/EXT_texture_sRGB.txt
- That spec says the RGB components are converted to linear "as part of filtering", and that converting each sample before filtering is the ideal. Converting after filtering is allowed but inferior. [V] same URL
- So a mip chain must average in linear light, or the chain disagrees with what the GPU does for a magnified or trilinear sample. The reason is plain: sRGB is a curve, and the mean of two encoded values is darker than the encoding of the mean of their light. [M]
- DirectXTex: filter flags are POINT, LINEAR, CUBIC, BOX, FANT and TRIANGLE. FANT has the same value as BOX. The header says the default for `GenerateMipMaps` is Fant, equal to box. `TEX_FILTER_SRGB_IN` is on by default when the input format is sRGB. [V] https://raw.githubusercontent.com/microsoft/DirectXTex/main/DirectXTex/DirectXTex.h
- DirectXTex source: sRGB data is kept off the WIC path ("Use non-WIC code paths for sRGB correct filtering"), and the box paths average values read with `LoadScanlineLinear`. We did not read the conversion inside that helper. [V] https://raw.githubusercontent.com/microsoft/DirectXTex/main/DirectXTex/DirectXTexMipmaps.cpp (first 100,000 characters)
- The DirectXTex wiki page does not name the default filter and contradicts itself on which sRGB inputs use WIC. Trust the source, not the page. [V] https://github.com/microsoft/DirectXTex/wiki/GenerateMipMaps
- NVTT: `setMipmapFilter` takes box, triangle or Kaiser. Box is the default, called a polyphase box filter, much faster than the others. Kaiser is a windowed sinc. Defaults are width 3, alpha 4, stretch 1. [S] https://github.com/castano/nvidia-texture-tools/wiki/ApiDocumentation (via search summary; the header `nvtt.h` was not read)
- The NVTT mipmap page, read in full: windowed sinc filters of radius above 3 ring too much. Box does a great job in most cases. Triangle is slightly better. Lanczos and Kaiser are indistinguishable. Gamma correction is more correct but can sometimes strengthen ringing. [V] https://github.com/castano/nvidia-texture-tools/wiki/MipmapGeneration
- Unity defaults to Box (Kaiser sharpens) with an sRGB flag and a "Preserve Coverage" option. Unreal defaults to a 2x2 average. [S] https://docs.unity3d.com/2023.2/Documentation/Manual/texture-type-default.html ; https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-properties?application_version=4.27 (search summaries)
- Trade-off: a 2x2 box has no negative lobes, so no ringing, and it is cheap. It aliases a little and blurs a little. Kaiser keeps more detail but rings near hard edges and costs a wide kernel. [M]
- stb_image_resize2 defaults and sRGB handling were not verified: the raw URL returned 404 this session. [M] https://github.com/nothings/stb
- Alpha for blending: average premultiplied, or weight colour by alpha, or fringes of the transparent colour bleed in. [M]
- Alpha for cutout: a plain average makes foliage thin out in the distance. The fix is to pick a per-mip scale so the share of texels above the cutoff stays equal to level 0, found by bisection. NVTT does this. [V] http://the-witness.net/news/2010/09/computing-alpha-mipmaps/

## 2. Normal-map mips that keep vector length

- The average of unit vectors has length 1 only if they agree. The more they spread, the shorter the mean. [M]
- Toksvig's NVIDIA brief: without renormalising, the filtered length falls as the variance of the normals grows. A "Toksvig factor" from that length lowers the specular exponent. The brief also covers free gloss maps from the shortened normals. [S] https://developer.download.nvidia.com/whitepapers/2006/Mipmapping_Normal_Maps.pdf (search summary; the PDF is compressed and could not be read as text)
- Practical form, from Stephen Hill's write-up and Call of Duty: WWII: turn the length into extra roughness at bake time and combine it with the roughness map. [S] https://blog.selfshadow.com/2011/07/22/specular-showdown/ ; https://www.activision.com/cdn/research/siggraph_2018_opt.pdf (search summaries)
- The same summary says the length trick fails for two-component normals (3Dc, BC5), because the third component is rebuilt to give a unit vector, so the length is gone. [S] Toksvig URL above
- So for BC5: average in float, take the length `l`, store normalised XY, and write the lost length into a roughness channel (or a separate map) before encoding. Z is rebuilt as `sqrt(1 - x^2 - y^2)`. [M]
- LEAN and CLEAN mapping keep more than length (a second-moment term per texel, so anisotropy survives). They were not read this session and are out of scope for a first slice. [M]
- Normal maps are linear data: never apply the sRGB curve to them. [M]

## 3. BC6H encoders and licences

- **DirectXTex** `BC6HBC7.cpp`: "Licensed under the MIT License", Copyright Microsoft. Has `D3DX_BC6H::Encode(bSigned, ...)`. Uses DirectXMath types (`XMVECTOR`, `XMStoreHalf4`, `XMConvertHalfToFloat`) and no `_mm_*` calls of its own. Error search is float maths. Repo LICENSE is MIT. [V] https://raw.githubusercontent.com/microsoft/DirectXTex/main/DirectXTex/BC6HBC7.cpp ; https://raw.githubusercontent.com/microsoft/DirectXTex/main/LICENSE
- **AMD Compressonator**, `cmp_core/shaders/bc6_encode_kernel.cpp` exists (listed). `corelicense.txt` is MIT-type, Advanced Micro Devices, 2024. The repo's root licence file was not found. [V] https://raw.githubusercontent.com/GPUOpen-Tools/compressonator/master/license/corelicense.txt ; https://api.github.com/repos/GPUOpen-Tools/compressonator/contents/cmp_core/shaders
- `cmp_core/CMakeLists.txt`: `_LINUX` and `ASPM_GPU` are defined on `if (UNIX)` only, PRIVATE to `CMP_Core`. SSE gets `-march=nehalem` on UNIX. AVX gets `/arch:AVX2` on Windows and `-march=haswell` elsewhere. AVX-512 gets `/arch:AVX-512` and `-march=knl`. All three are linked into `CMP_Core`. [V] https://raw.githubusercontent.com/GPUOpen-Tools/compressonator/master/cmp_core/CMakeLists.txt
- `cmp_core.cpp`: `GetEnabledSIMDExtension()` picks AVX-512, then AVX2, then SSE4 from CPU feature bits at run time. The code read dispatches only BC1. We did not find how BC6H is dispatched. [V] https://raw.githubusercontent.com/GPUOpen-Tools/compressonator/master/cmp_core/source/cmp_core.cpp
- Consequence: a build that differs by OS in defines, and that picks a kernel by CPU, is a poor base for byte-identical output. [M]
- **Intel ISPC Texture Compressor**: MIT, Copyright Intel 2017-2023. Supports BC6H (FP16 input). Needs the ispc compiler v1.9.2, obtained separately. Repo archived. [V] https://github.com/GameTechDev/ISPCTextureCompressor ; https://raw.githubusercontent.com/GameTechDev/ISPCTextureCompressor/master/license.txt
- **NVIDIA Texture Tools 2**: MIT. Archived 2020-12-31, read-only. `CompressorDX11.cpp` calls `ZOH::compress` for BC6H, Copyright Castaño and NVIDIA, MIT-style header. [V] https://github.com/castano/nvidia-texture-tools ; https://raw.githubusercontent.com/castano/nvidia-texture-tools/master/src/nvtt/CompressorDX11.cpp
- **betsy**: MIT (`LICENSE.md`, which also lists third-party code under other licences). BC6H unsigned only, GLSL compute, "does not support CPU encoding". A GLSL port of GPURealTimeBC6H. [V] https://github.com/darksylinc/betsy ; https://raw.githubusercontent.com/darksylinc/betsy/master/LICENSE.md
- **Narkowicz GPURealTimeBC6H**: "dual-licensed under either public domain or MIT". GPU. Its Quality preset beats DirectXTex in its five scenes. [V] https://github.com/knarkowicz/GPURealTimeBC6H
- **Basis Universal**: Apache-2.0, Binomial 2016-2026. UASTC HDR 4x4 and 6x6 intermediate data transcode to unsigned BC6H. Third-party parts keep their own licences. [V] https://github.com/BinomialLLC/basis_universal
- **bc7enc_rdo**: the readme lists BC1-BC7 and does not name BC6H. [V] https://github.com/richgel999/bc7enc_rdo

## 4. Building and shipping a native encoder

- GitHub's `-latest` labels today: `windows-latest` is `windows-2025-vs2026`, `ubuntu-latest` is Ubuntu 24.04. [V] https://docs.github.com/en/actions/reference/runners/github-hosted-runners
- Ubuntu 24.04 image 20261129.29.1: CMake 3.31.6, GCC and G++ 13.2.0 (12.4, 13.3 and 14.2 also installed), Clang 16 to 18, Ninja 1.13.2. [V] https://raw.githubusercontent.com/actions/runner-images/main/images/ubuntu/Ubuntu2404-Readme.md
- Windows 2025 VS2026 image 20261129.326.1: CMake 4.5.0, Visual Studio Enterprise 2026 18.12, Ninja 1.13.2, GCC 15.2.0. The default MSVC toolset was not stated (component `VC.14.44.17.14` is listed). The plain Windows 2025 image has CMake 3.31.6 and VS 2022 17.14. [V] https://raw.githubusercontent.com/actions/runner-images/main/images/windows/Windows2025-VS2026-Readme.md ; https://raw.githubusercontent.com/actions/runner-images/main/images/windows/Windows2025-Readme.md
- CMake differs across the two runners (4.5 against 3.31), so pin `cmake_minimum_required` and pass `-DCMAKE_POLICY_VERSION_MINIMUM=3.5` if a vendored project needs it. [M] (see the slice 1c note)
- GCC: `-ffp-contract` is `fast` by default "otherwise" and `off` for C in standards-compliant mode (`-std=c11`). The doc names C only, so for C++ pass `-ffp-contract=off` explicitly. [V] https://gcc.gnu.org/onlinedocs/gcc/Optimize-Options.html (first 100,000 characters)
- MSVC: `/fp:precise` is the default. From Visual Studio 2022, it does not generate contractions by default. Earlier versions could. `/fp:fast` enables `/fp:contract`. [V] https://learn.microsoft.com/en-us/cpp/build/reference/fp-specify-floating-point-behavior?view=msvc-170
- DirectXMath: with `_XM_NO_INTRINSICS_` the SSE and NEON headers are skipped, `XMVECTOR` is a plain struct, and FMA3 is not enabled. [V] https://raw.githubusercontent.com/microsoft/DirectXMath/main/Inc/DirectXMath.h (first 100,000 characters). The DirectXMath README does not mention the macro. [V] https://raw.githubusercontent.com/microsoft/DirectXMath/main/README.md
- `LibraryImport` generates the marshalling at compile time. The runtime IL stub of `DllImport` is "not available for ahead-of-time (AOT) compiler or IL trimming scenarios". The project needs `AllowUnsafeBlocks`. [V] https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation
- Options [M]: (A) build vendored source on every CI run, no binary in git but a toolchain on every build; (C) NuGet `runtimes/<rid>/native`, right for a shipped dependency, wrong for an offline tool.
- Option B, binaries committed after a workflow builds them: contributors need no toolchain, and the bytes are reviewable by hash. Cost: binary churn in git. [M]

## 5. Measured in slice 9

- With these flags, MSVC 19.52 on `windows-latest` and GCC 15.2 on `ubuntu-latest` give byte-identical KTX2 output for BC7, BC5 and BC6H, and stb_image decodes the JPEG fixture to the same bytes on both. Five golden hashes pass on both builds. [V] measured, texenc workflow run 49099624661
- On a 16-thread Windows machine, BC6H from DirectXTex takes about 20 s per megapixel, against about 0.3 s for bc7enc_rdo's BC7. [V] measured

## Consequences

- Colour mips: 2x2 box in linear light (decode sRGB, average, encode), alpha averaged unconverted and premultiplied for blending, coverage-scaled for cutouts. The sources support it (NVTT calls box good in most cases; DirectXTex defaults to its box-equal Fant). Kaiser stays a later option. Its gain is sharpness; its costs are ringing and a wider float kernel.
- Normal maps: average in float, then renormalise, as the sources assume. Keep the lost length as extra roughness before BC5, since BC5 cannot carry it. LEAN and CLEAN are deferred and unread.
- BC6H: DirectXTex `BC6HBC7.cpp` (MIT), built with `_XM_NO_INTRINSICS_`, `-ffp-contract=off` on GCC and `/fp:precise` on MSVC. Compressonator is rejected for now (OS-specific defines, run-time SIMD choice, BC6H dispatch not understood). ISPC TC and NVTT are archived. GPU encoders cannot run in `Cook` tests. Basis Universal would add a second format step.
- Native build: vendored sources built by a CI workflow on `windows-latest` and `ubuntu-latest`, binaries committed beside `Cook` with their Provenance and never shipped with a game. Pin the CMake policy because the runners differ.
- Not verified: the Khronos Data Format 13.3 text, stb_image_resize2, the NVTT header and Castaño's blog, the Toksvig PDF text, LEAN and CLEAN, and Compressonator's root licence and BC6H dispatch.
