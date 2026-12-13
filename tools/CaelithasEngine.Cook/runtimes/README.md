# caelithas_texenc binaries

Cook's native block encoders, built from `../native/` (its README lists the vendored sources and their licences:
MIT for all three). Cook copies the one for its OS beside itself. Never shipped with a game, so they add nothing to
the Credits.

Provenance: built on 2026-12-13 by `.github/workflows/texenc.yml` from `../native/` as this commit holds it,
`caelithas_texenc` version 1: the DLL in run 49102617965, the first with MSVC's `/Brepro`, and the shared object in
run 49099624661, which that run rebuilt byte for byte. Both builds are reproducible: the workflow fails unless a fresh
build is the committed file, and a local build with the same MSVC gave the same DLL. Cook's tests, goldens included,
passed on each fresh build.

| File | Runner | Compiler | Bytes | SHA-256 |
| --- | --- | --- | ---: | --- |
| `win-x64/native/caelithas_texenc.dll` | `windows-latest` | MSVC 19.52.37029, static runtime | 455,168 | `a2fb35b8ca78f357e1e0aac18bf6cde89ae8f6a9f8836d7d1a8734daa5785ce2` |
| `linux-x64/native/libcaelithas_texenc.so` | `ubuntu-latest` | GCC 15.2.0, static `libstdc++` | 419,648 | `fc518126964698b8b0cd4f5bd444206f68d091b4d824374c909b392dbc45a1ab` |

The Linux binary needs the C library of the runner image it was built on or newer. To replace them, run the workflow
(it runs on any change to `../native/` or here), download its two artifacts, commit them here and update this table.
