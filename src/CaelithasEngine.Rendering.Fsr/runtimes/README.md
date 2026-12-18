# caelithas_fsr binaries

AMD's FSR 3.1 upscaler and Vulkan backend behind `CaelithasEngine.Rendering.Fsr`'s interface, built from `../native/`
and the FidelityFX SDK v1.1.4 at commit `c6efa6bf7f2027b3ec94f28578bb5965eabb9e55` (its README lists the sources and
their licences: MIT for both). Every app that uses the package gets the one for its OS beside itself, so the licences
are in `../notices/` and the Credits.

Provenance: built on 2026-12-18 by `.github/workflows/fsr.yml` in run 50335601589 from `../native/` as this commit
holds it, `caelithas_fsr` interface version 2, FSR 3.1.4, with the pinned compilers (`docs/design/native-code.md`,
"Pinned compilers"). Its shader headers (SHA-256 of their sorted hashes
`58ee2acc3853094db1bf1df79ef579556928d0ed429ec1d39a42e3bace7831c9`) came from the SDK's own `FidelityFX_SC.exe` and
`glslangValidator.exe` at that commit, on one thread, the same in every run since. Both builds are reproducible: the
workflow fails unless a fresh build is the committed file, and both reproduced byte for byte across runs before
this one. The plug-in's headless tests passed on each fresh build.

| File | Runner | Compiler | Bytes | SHA-256 |
| --- | --- | --- | ---: | --- |
| `win-x64/native/caelithas_fsr.dll` | `windows-2025-vs2026` | MSVC 19.52.37029 (Build Tools 18.12.1), static runtime | 3,600,896 | `a29381bd1457f98538eb5e22257e9f7e253273a4f2c722398dc1c69960c5586d` |
| `linux-x64/native/libcaelithas_fsr.so` | `ubuntu-26.04` | GCC 15.2.0 (binutils 2.46), static `libstdc++` | 5,280,648 | `061e96f973acbaa926eb50b471bb7fe6cfa687b2067b6da67de8c948d6edb636` |

The Linux binary needs the C library of the runner image it was built on or newer. To replace them, run the workflow
(it runs on any change to `../native/` or here), download its two `fsr-*` artifacts, commit them here and update this
table.
