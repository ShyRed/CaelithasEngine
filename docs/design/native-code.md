# Native code

Status: decided 2026-12-18 · Packages: every package with a `native/` folder (today `CaelithasEngine.Procedural`'s `caelithas_texenc` and `CaelithasEngine.Rendering.Fsr`'s `caelithas_fsr`) · Gates: `cmake/CaelithasNative.cmake`, `.clang-format`, `.clang-tidy`, `ci.yml`'s `native-lint` and `native-test`, `codeql.yml`

The engine is C#. Native C or C++ ships only where a proven third-party library has no managed equal, such as the block encoders. This doc holds the rules for that code, the gates it passes, and the third-party native code we build. What CI runs is in [ci-pipeline.md](ci-pipeline.md#ci-and-cd), and the test policy in [testing-and-ci.md](testing-and-ci.md#native-code).

## Rules

- **Our own native code stays a thin shim:** a flat C ABI (`extern "C"`, plain pointers, counts and status codes) that adapts one third-party library to what the C# side calls through `LibraryImport`. Logic belongs in C#. A shim exports a version that the C# side checks before first use.
- **Third-party native code is built from pinned upstream sources:** copied unchanged into the package's `native/vendor/<project>/` with its `LICENSE`, or fetched in CI at a pinned commit into `artifacts/`. Never edit it in place; adapt it from our shim, or from a stand-in header under `native/shim/`. Its row in the [table below](#third-party-native-code) names the commit and licence, and its licence must allow shipping games commercially.
- **We ship only binaries CI built from those sources.** They are committed under the package's `runtimes/<rid>/native/` with a Provenance table, and the package's workflow fails unless a fresh build is the committed file byte for byte. A tool that only builds them, such as a shader compiler, may be an upstream release pinned by version or hash; nothing it is made of ships.
- **The compilers that build a shipped binary are pinned** ([below](#pinned-compilers)), so a runner image update cannot change its bytes.
- **The shipped licences** go in the package's `notices/` and the Credits, as for Assets.

## First calls

**A process's first P/Invoke into a library whose import resolver returns a shared handle happens on one thread, before any other thread can call it.** Under NativeAOT (.NET 11.0.1, `InteropHelpers.FixupModuleCell`) each thread that races on that first call asks the resolver, and every loser frees its handle. A shared handle then drops to zero and the library unloads while in use (#317). Later calls use the bound handle and are safe from any thread. CoreCLR frees no resolver's handle, so no test under `dotnet test` fails on this.

| Library | Resolver | First call |
| --- | --- | --- |
| `Brutal.Slang` | One shared handle | `SlangWorker.BindLibrary`, under a lock |
| `Brutal.Sdl`, `Brutal.Vulkan` | One shared handle | The main thread, before any worker that uses them starts |
| `Brutal.OpenAl` (not used yet) | Loads again per call, so frees balance | Any thread |
| BRUTAL's other libraries, `caelithas_texenc`, `caelithas_fsr` | None: the runtime loads per thread, so frees balance | Any thread |

## Gates for every native package

A native package is a `src/<Package>/native/CMakeLists.txt`. The CI jobs find every one, so a new package is gated the day it lands, as long as it:

1. **Includes `cmake/CaelithasNative.cmake`** and calls `caelithas_native_own_sources` on its own sources (`/W4 /WX` on MSVC, `-Wall -Wextra -Werror` on GCC and Clang), `caelithas_native_third_party_includes` on third-party header folders (system headers, so their warnings stay out), and `caelithas_native_sanitize` on each target. Third-party sources keep their own warning flags. Warning flags change no bytes: `texenc`'s DLL is identical with or without them.
2. **Has a CTest harness behind `CAELITHAS_NATIVE_TESTS`** that calls the exported entry points directly on exact-size buffers ([testing-and-ci.md](testing-and-ci.md#native-code)). `ctest --no-tests=error` fails a package with none.
3. **Configures with CMake alone on Linux (GCC and Clang) and Windows (MSVC)**, after a plain checkout. Sources it fetches, it fetches in its configure step at a pinned commit into the build tree. If its full build needs more, such as generated shaders, `CAELITHAS_NATIVE_TESTS` builds what does not: the shim and the harness.
4. **Passes clang-format and clang-tidy** with the repository's `.clang-format` and `.clang-tidy`. A `vendor/` folder carries a `.clang-format` that turns formatting off. clang-tidy checks a header through our sources that include it, so a stand-in header only vendored code includes (`DirectXTexP.h`) gets clang-format alone.

Suppressing a finding needs a reason next to it: `NOLINT(check)` with a comment for clang-tidy, a dismissal reason on the alert for CodeQL. Today's suppressions are the SAL stand-in's reserved names, the rounding in `texenc_decode_bc7` (a decoder for tests and PSNR), and `texenc.cpp`'s int32 block offsets (safe for arrays `Texenc.cs` can pass; they widen at the next `TexencVersion`).

## Pinned compilers

Decided 2026-12-18, after `windows-latest` moved from MSVC 19.52.37029 to 19.52.37032 within one toolset folder (`14.52.37025`) and `texenc`'s DLL stopped matching the committed one. A toolset version (`-T version=`, `-vcvars_ver=`) names that folder, not the build inside it, and the image services it in place, so it cannot pin a build.

- **Windows:** the package's workflow installs Visual Studio Build Tools from Microsoft's fixed-version bootstrapper for one release ([release history](https://learn.microsoft.com/en-us/visualstudio/releases/2026/release-history)), checks the bootstrapper's SHA-256, adds only the MSVC and Windows SDK components, and builds with that instance (`CMAKE_GENERATOR_INSTANCE`). That costs a few minutes a run, so it is for the workflows that build shipped binaries, not the PR tier's native jobs.
- **Linux:** the workflow names its runner image (`ubuntu-26.04`, never `-latest`) and uses the image's GCC and binutils.
- **Both:** the job fails before building unless the compiler reports the pinned version string. A pin and the binary's Provenance row name the same compiler.
- **Moving a pin** is its own change: update the pin, rebuild, and show that the encoded output is unchanged (for `texenc`: `BlockEncoderTests`' pinned BC7, BC5 and BC6H blocks, and the cook and preview locks), then commit the new binaries with new Provenance. Unchanged output needs no `TexencVersion` or Generator Version bump; changed output stops for a decision.

## CodeQL

`codeql.yml`, in advanced setup since 2026-12-18 (default setup ran `actions` and `csharp` until then), analyses GitHub Actions and C# without a build, as before, and C and C++ from a manual CMake build of every native package with its harness: GitHub rates that build mode's accuracy best ([GitHub docs](https://docs.github.com/en/code-security/code-scanning/creating-an-advanced-setup-for-code-scanning/codeql-code-scanning-for-compiled-languages)). For built languages CodeQL analyses all the code the build compiles, and `paths-ignore` applies only to analysis without a build ([GitHub docs](https://docs.github.com/en/code-security/code-scanning/creating-an-advanced-setup-for-code-scanning/customizing-your-advanced-setup-for-code-scanning)). So `codeql.yml` compiles third-party sources, which keeps data flow through them, and drops results located in `vendor/`, under `artifacts/` or outside the repository before upload. The default query suite and threat model are unchanged. Alerts never block a merge; a new one in our code is fixed, or dismissed with its reason.

## Third-party native code

Every library is pinned to an upstream commit. Each vendored file and `LICENSE` was checked byte for byte against upstream at that commit on 2026-12-18, as was each shipped notice against its `LICENSE`.

| Library | Used by | Pinned at | Kept as | Licence | Notice |
| --- | --- | --- | --- | --- | --- |
| [richgel999/bc7enc_rdo](https://github.com/richgel999/bc7enc_rdo) | `caelithas_texenc` (BC7, BC5) | `b9438627eef73a1157e84201b6fa6eb2ffd6d9f0` | 5 files in `Procedural/native/vendor/bc7enc_rdo/` | MIT or Unlicense; we take MIT | `Procedural/notices/bc7enc_rdo-LICENSE.txt` |
| [microsoft/DirectXTex](https://github.com/microsoft/DirectXTex) | `caelithas_texenc` (BC6H) | `ff64b719055b2a7fba3940f20e8e2ea330c05fc4` | `BC6HBC7.cpp`, `BC.h` in `Procedural/native/vendor/DirectXTex/` | MIT | `Procedural/notices/DirectXTex-LICENSE.txt` |
| [microsoft/DirectXMath](https://github.com/microsoft/DirectXMath) | `caelithas_texenc` (DirectXTex's maths) | `df93130cf34b844ade7edd47998ed57884369176` | 7 headers in `Procedural/native/vendor/DirectXMath/` | MIT | `Procedural/notices/DirectXMath-LICENSE.txt` |
| [GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK) v1.1.4 | `caelithas_fsr` (FSR 3.1.4's upscaler and Vulkan backend) | `c6efa6bf7f2027b3ec94f28578bb5965eabb9e55` | Fetched at configure: `sdk/include`, `sdk/src/shared`, `sdk/src/backends/shared`, `sdk/src/backends/vk`, `sdk/src/components/fsr3upscaler`. Its `FidelityFX_SC.exe` and `glslangValidator.exe` only build the shaders | MIT | `Rendering.Fsr/notices/FidelityFX-SDK-LICENSE.txt` |
| [KhronosGroup/Vulkan-Headers](https://github.com/KhronosGroup/Vulkan-Headers) `vulkan-sdk-1.4.363.0` | `caelithas_fsr` (Vulkan's types) | `6802bb4733b63ed5efd3adb308a6c885ef180ea1` | Fetched at configure: `include/` | Apache-2.0 OR MIT; we take MIT | `Rendering.Fsr/notices/Vulkan-Headers-LICENSE.txt` |

A package that adds native code adds its rows here in the same change. The build tools (CMake, the runner's compilers, clang-format and clang-tidy pinned in `.github/native-tools/requirements.txt`) ship nothing.

## Sources

[ci-pipeline.md](ci-pipeline.md) · [testing-and-ci.md](testing-and-ci.md) · [asset-cook.md](asset-cook.md) · `src/CaelithasEngine.Procedural/native/README.md` · [Clang UBSan](https://clang.llvm.org/docs/UndefinedBehaviorSanitizer.html) · [Clang ASan](https://clang.llvm.org/docs/AddressSanitizer.html)
