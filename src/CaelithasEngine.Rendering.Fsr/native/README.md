# caelithas_fsr

AMD's FidelityFX Super Resolution 3.1 upscaler and its Vulkan backend behind four flat C functions
(`caelithas_fsr.h`: version, create, dispatch, destroy). `CaelithasEngine.Rendering.Fsr` loads it with `LibraryImport`
(`../Interop/FsrNative.cs`) and ships it beside every game that uses the package, so its licences are in `../notices/`.
Why and how: `docs/design/fsr-upscaler.md` and `docs/research/nature-fsr-plugin.md`.

## What it builds from

Nothing is vendored here: `CMakeLists.txt` fetches both sources at their pinned commits into the build tree when it
configures (a shallow, blobless, sparse checkout), unless `FFX_SDK_DIR` and `VULKAN_HEADERS_DIR` name a checkout.

| Source | Repository | Commit | What the build uses | Licence |
| --- | --- | --- | --- | --- |
| FidelityFX SDK v1.1.4 (FSR 3.1.4) | [GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK) | `c6efa6bf7f2027b3ec94f28578bb5965eabb9e55` | `sdk/include`, `sdk/src/shared`, `sdk/src/backends/shared`, `sdk/src/backends/vk`, `sdk/src/components/fsr3upscaler`; and, run only, `sdk/tools/binary_store/FidelityFX_SC.exe` with its `glslangValidator.exe` | MIT |
| Vulkan-Headers, tag `vulkan-sdk-1.4.363.0` | [KhronosGroup/Vulkan-Headers](https://github.com/KhronosGroup/Vulkan-Headers) | `6802bb4733b63ed5efd3adb308a6c885ef180ea1` | `include/` | Apache-2.0 OR MIT, used under MIT |

No SDK file is changed. Ours:

- `caelithas_fsr.cpp`: the interface, FSR's three shared targets made through the backend, and the Vulkan prototypes the backend calls, forwarded through the engine's `vkGetInstanceProcAddr`. It reports no device extensions, so FSR takes its baseline paths, and stubs frame generation's swapchain hook.
- `compat/gcc/caelithas_fsr_compat.h`: force-included on GCC and Clang, the MSVC string functions the SDK calls unguarded, and a larger opaque context for Linux's 4-byte `wchar_t`. GCC builds the SDK without vectorising: its backend packs arrays at 4-byte alignment, which Linux's sizes leave off 16 bytes.
- `generate-shaders.sh`: the SDK's own shader build for the upscaler's ten passes, with the same arguments, on one
  thread so the headers come out the same every run.
- `tests/fsr_tests.cpp`: the native harness (`CAELITHAS_NATIVE_TESTS`, `docs/design/native-code.md`): the versions, and
  every entry point refusing what it cannot use. That build needs no shaders: `tests/no_shader_blobs.cpp` stands in for
  them, so it configures from a plain checkout on any OS.

## Building

`fsr.yml` generates the shader headers on `windows-latest`, then builds the DLL there with MSVC (`/Brepro`, static runtime) and the shared object on `ubuntu-latest` with GCC (`libstdc++` linked statically, `-Wl,--no-undefined`), runs the plug-in's headless tests on each fresh build and fails unless it is byte for byte the committed binary. The binaries it uploads are committed in `../runtimes/`, whose README records their Provenance.

To build locally, with the headers from a run's `fsr-shaders` artifact outside the repository:

```bash
cmake -S . -B ../../../artifacts/fsr -DFFX_SHADER_DIR=<headers>
cmake --build ../../../artifacts/fsr --config Release
```

The harness alone: `cmake -S . -B ../../../artifacts/native-test/fsr -DCAELITHAS_NATIVE_TESTS=ON`, build, then `ctest`.

Any change to `caelithas_fsr.h` bumps `CAELITHAS_FSR_VERSION` and `FsrNative.ExpectedVersion` together.
