# FSR 3.1 as an upscaler plug-in

Status: built in N2d of the [nature foundation](../plans/nature-foundation.md) · Package: `CaelithasEngine.Rendering.Fsr` (`FsrUpscaler`, `FsrFeature`, `UseFsr()`; native `caelithas_fsr`)

AMD's FidelityFX Super Resolution 3.1 upscaler fills the [upscaler seam](render-scale.md#the-seam) as an optional plug-in. TAA's own upscale (TAAU) stays the default, and the fallback whenever the plug-in is absent, its native library is missing or fails to load, or the device lacks what it needs. No frame generation. Research: [nature-fsr-plugin.md](../research/nature-fsr-plugin.md). Measured: [nature-results-core-2.md](../plans/nature-results-core-2.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Source | The FidelityFX SDK's official repository at `v1.1.4` (`c6efa6bf7f2027b3ec94f28578bb5965eabb9e55`): FSR 3.1.4, the Vulkan backend, its GLSL shaders | The newest release with Vulkan source; v2 ships Vulkan only as signed DLLs |
| Licence | MIT (FidelityFX), MIT (Vulkan-Headers); both notices ship | Commercial shipping allowed |
| Package | `CaelithasEngine.Rendering.Fsr`, a plug-in at Rendering's seam that only an app references | The core keeps no native dependency (risk 10) |
| Turning it on | `builder.UseFsr()` adds it as `"fsr"`; `RenderingSettings.Upscaler = "fsr"` picks it while TAA is on | A player setting; the default stays TAA |
| Native build | `.github/workflows/fsr.yml`: shader permutations by the SDK's own compiler on Windows, then the library by the pinned MSVC (win-x64) and GCC (linux-x64), each a reproducible build committed with its Provenance (`runtimes/README.md`); the native gates of [native-code.md](native-code.md) with a harness that needs no shaders | As `texenc.yml` builds `caelithas_texenc`; Linux works without changing an SDK file |
| Interop | Four flat C functions over blittable structs (`native/caelithas_fsr.h`), bound by `LibraryImport` | NativeAOT and trim safe: no marshalling, no reflection |
| Vulkan | The engine's instance, physical device and device, and the loader's `vkGetInstanceProcAddr` (`UpscalerDevice`); no loader linked | One loader, one device |
| Device features | FSR sees no device extensions: wave32, FP32, plain barriers. It needs `separateDepthStencilLayouts`, which the engine enables where offered | FSR enables paths by what a device supports, not what the engine enabled |
| Views | The first View, when it starts at the corner of the inputs and the output, upscaled to its own area there; TAA's resolve takes every other | FSR's dispatch takes no offset, and one context holds one history |
| Context | Created at the output's size as the largest render size; recreated on a resize | A Render Scale change costs nothing (FSR's dynamic resolution) |
| Sky motion | Written by `upscaler inputs` where nothing drew | FSR needs motion on every pixel |
| Reactive mask | 0.5 on an Anime hull's line, as TAA's resolve, and the Fleeting Mask's share up to 0.9; no transparency-and-composition mask | What is blended over the Scene and has no motion of its own is in the Fleeting Mask |
| Sharpening | FSR's own RCAS, at `1 + log2(s) / 2` for TAA's strength s, so as strong as `taa sharpen`; `taa sharpen` skips FSR's View | One sharpening per View |
| Mip bias | −1 on top of `log2(render / output)` | AMD's recommendation |
| Fallback | Creation or first `Bind` throwing `InvalidOperationException`: one warning, TAA for the rest of the run | A missing library is no error |

## Lifecycle

1. `UseFsr()`'s Feature calls `Renderer.AddUpscaler("fsr", device => new FsrUpscaler(device))` at start. Nothing loads yet.
2. When the settings first pick `"fsr"` with TAA on, `UpscalerPlugins` creates it: the constructor loads `caelithas_fsr`, checks its interface version and the device's features, and throws `InvalidOperationException` with the reason otherwise.
3. The renderer adds `upscaler inputs` and the reactive target's use, idles the GPU and swaps the upscaler. At the next plan's `Bind` (GPU idle) FSR creates its context and its three shared targets; a failure there takes it out the same way.
4. Each Frame, `taa` records FSR's dispatch for the first View (reset whenever FSR did not upscale the Frame before), then TAA's resolve for the others, if any.
5. Switching back, or TAA off, idles the GPU and releases FSR's context; TAA's resolve is bound again. Frames before and after a switch allocate nothing.

## Known limits

- **One View:** an inset or a split screen's second View is TAA's; two FSR contexts and offset copies would cost a second history.
- **A failed context creation leaks:** when the device cannot run FSR (lavapipe), the SDK's backend has already made some Vulkan objects, and the SDK offers no teardown of a half-made context. It happens once a run, on the fallback path.
- **Dispatch errors are only counted:** `FsrUpscaler.LastError` holds the last; a dispatch fails only on arguments the plug-in builds itself.
- **The Linux build is undefined behaviour the compiler is kept from exploiting:** the backend's arrays sit off their types' alignment on Linux, and GCC builds it without vectorising. Real Linux GPUs are untested (risk 10).
- **Baseline paths only:** without the engine enabling FP16 and subgroup size control, FSR runs its wave32 FP32 shaders, slower on AMD's RDNA than AMD's own builds.
- **The library is 3.6 MB (Windows) and 5.3 MB (Linux):** every shader permutation FSR may pick is compiled in.
- **Not on lavapipe:** FSR's context creation there returns `FFX_ERROR_BACKEND_API_ERROR`, so its Gpu test is `LocalGpu`; on lavapipe the fallback runs instead, with its one warning.
- **The luma history's format is undefined behaviour:** the SDK's shaders declare `rw_luma_history` `rgba8`, over the `R16G16B16A16_SFLOAT` image the SDK makes for it, so the validation layer warns that its loads and stores are undefined. The bug is in AMD's pinned v1.1.4 code; fixing it means patching their shaders and rebuilding the committed binaries.
- **Linux on a real GPU is untested:** no Linux GPU is among the test machines. The shared object builds, loads and passes the headless tests on `ubuntu-26.04`.

## Tests

- `native/tests/fsr_tests.cpp` (CTest, `ci.yml`'s `native-test`, under ASan and UBSan): the versions, and each entry point refusing what it cannot use.
- `FsrUpscalerTests` (headless, run by `fsr.yml` on each fresh build): the library loads as FSR 3.1.4; a device without `separateDepthStencilLayouts` is refused; the sharpness mapping.
- `UpscalerPluginsTests` (headless): a plug-in that cannot load, or a name nobody added, leaves TAA with one warning.
- `TemporalAaTests` (`LocalGpu`): at 67% FSR upscales the still tree to within 0.025 of the 100% reference and closer than one Frame; switching upscalers at run time and Frames under either allocate nothing; an inset goes to TAA; no validation errors and no validation warnings except the luma history's.
