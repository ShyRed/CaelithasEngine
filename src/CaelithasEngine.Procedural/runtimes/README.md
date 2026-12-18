# caelithas_texenc binaries

The native block encoders of Cook and the material Generators, built from `../native/` (its README lists the vendored
sources and their licences: MIT for all three). Every app that uses `CaelithasEngine.Procedural` gets the one for its
OS beside itself, so the three licences are in `../notices/` and the Credits. Moved here from
`tools/CaelithasEngine.Cook/runtimes/` unchanged.

Provenance: built on 2026-12-13 by `.github/workflows/texenc.yml` from `../native/` as this commit holds it,
`caelithas_texenc` version 1: the DLL in run 49102617965, the first with MSVC's `/Brepro`, and the shared object in
run 49099624661, which that run rebuilt byte for byte. Both builds are reproducible: the workflow fails unless a fresh
build is the committed file, and a local build with the same MSVC gave the same DLL. Cook's tests, goldens included,
passed on each fresh build.

| File | Runner | Compiler | Bytes | SHA-256 |
| --- | --- | --- | ---: | --- |
| `win-x64/native/caelithas_texenc.dll` | `windows-latest`; since 2026-12-18 `windows-2025-vs2026` with Build Tools 18.12.1 installed | MSVC 19.52.37029, static runtime | 455,168 | `a2fb35b8ca78f357e1e0aac18bf6cde89ae8f6a9f8836d7d1a8734daa5785ce2` |
| `linux-x64/native/libcaelithas_texenc.so` | `ubuntu-latest`; since 2026-12-18 `ubuntu-26.04` | GCC 15.2.0 (`15.2.0-16ubuntu1`), GNU ld 2.46, static `libstdc++` | 419,648 | `fc518126964698b8b0cd4f5bd444206f68d091b4d824374c909b392dbc45a1ab` |

texenc.yml pins these compilers (`docs/design/native-code.md`, "Pinned compilers"): run 50322651323 rebuilt both files
byte for byte with the pins. The Linux binary needs the C library of the runner image it was built on or newer. To replace them, run the workflow
(it runs on any change to `../native/` or here), download its two artifacts, commit them here and update this table.
