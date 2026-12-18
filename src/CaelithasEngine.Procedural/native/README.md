# caelithas_texenc

The native block encoders of Cook and the material Generators: `texenc.cpp` exposes BC7, BC5 and BC6H encoders (and
decoders for tests) over the vendored sources below. `CaelithasEngine.Procedural` loads it with `LibraryImport`
(`../Textures/Texenc.cs`) and ships it beside every game, so its licences are in `../notices/`. Why these encoders and
these flags: `docs/research/texture-import.md` and `docs/research/asset-import-toolchain.md`; why a shared library and
not linked into NativeAOT binaries: `docs/research/material-generators.md` section 9.

## Building

`.github/workflows/texenc.yml` builds it with pinned compilers: MSVC 19.52.37029 from Visual Studio Build Tools 18.12.1
on `windows-2025-vs2026` (`/fp:precise`), and GCC 15.2.0 on `ubuntu-26.04` (`-ffp-contract=off`, `libstdc++` linked
statically), with DirectXMath's SIMD paths off (`_XM_NO_INTRINSICS_`), then
runs Cook's and Procedural's tests on the fresh build. The binaries it uploads are committed in `../runtimes/`, whose
README records their Provenance. To build locally: `cmake -S . -B ../../../artifacts/texenc && cmake --build
../../../artifacts/texenc --config Release`.

`texenc.cpp`, `texenc.h`, `shim/` and `tests/` are ours and pass the native gates (`docs/design/native-code.md`):
`/W4 /WX` or `-Wall -Wextra -Werror`, clang-format, clang-tidy, CodeQL, and the CTest harness in `tests/`, which
`ci.yml` runs under ASan and UBSan. To run it: add `-DCAELITHAS_NATIVE_TESTS=ON` (and, with GCC or Clang,
`-DCAELITHAS_NATIVE_SANITIZE=ON`) to the configure step, then `ctest --test-dir ../../../artifacts/texenc -C Release`.

Any change that changes the built binaries (`texenc.yml` fails its fresh-equals-committed check) bumps `TexencVersion`
in `texenc.cpp` and `Texenc.ExpectedVersion`, and, if the output changes, the texture importer's and the material
Generators' versions and goldens. Waiting for the next bump: widen the block offsets in `texenc.cpp` to `ptrdiff_t`
(clang-tidy's suppressed `bugprone-implicit-widening-of-multiplication-result`).

## Vendored sources

Copied unchanged; `shim/` stands in for the headers they need that we do not vendor.

| Folder | Project | Commit | Files | Licence |
| --- | --- | --- | --- | --- |
| `vendor/bc7enc_rdo` | [richgel999/bc7enc_rdo](https://github.com/richgel999/bc7enc_rdo) | `b9438627eef73a1157e84201b6fa6eb2ffd6d9f0` (2026-07-30) | `bc7enc.cpp`, `bc7enc.h`, `rgbcx.cpp`, `rgbcx.h`, `rgbcx_table4.h` | MIT or Unlicense, at our choice: MIT (`LICENSE`) |
| `vendor/DirectXTex` | [microsoft/DirectXTex](https://github.com/microsoft/DirectXTex) | `ff64b719055b2a7fba3940f20e8e2ea330c05fc4` (2026-12-10) | `DirectXTex/BC6HBC7.cpp`, `DirectXTex/BC.h` | MIT (`LICENSE`) |
| `vendor/DirectXMath` | [microsoft/DirectXMath](https://github.com/microsoft/DirectXMath) | `df93130cf34b844ade7edd47998ed57884369176` (2026-12-01) | `Inc/DirectXMath*.h`, `Inc/DirectXMath*.inl`, `Inc/DirectXPackedVector.*` | MIT (`LICENSE`) |
