# caelithas_texenc binaries

Cook's native block encoders, built from `../native/` (its README lists the vendored sources and their licences:
MIT for all three). Cook copies the one for its OS beside itself. Never shipped with a game, so they add nothing to
the Credits.

Provenance: built on 2026-12-13 by `.github/workflows/texenc.yml` (run 49099624661) from `../native/` as this
commit holds it, `caelithas_texenc` version 1. Cook's tests, goldens included, passed on each fresh build in that run.

| File | Runner | Compiler | Bytes | SHA-256 |
| --- | --- | --- | ---: | --- |
| `win-x64/native/caelithas_texenc.dll` | `windows-latest` | MSVC 19.52.37029, static runtime | 454,656 | `68c4ba5cfc0f517d96732eef838e18bd9d77fcd59bb236edccfd7abc35530ff7` |
| `linux-x64/native/libcaelithas_texenc.so` | `ubuntu-latest` | GCC 15.2.0, static `libstdc++` | 419,648 | `fc518126964698b8b0cd4f5bd444206f68d091b4d824374c909b392dbc45a1ab` |

The Linux binary needs the C library of the runner image it was built on or newer. To replace them, run the workflow
(it runs on any change to `../native/`), download its two artifacts, commit them here and update this table.
