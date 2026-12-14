# Screenshots, image comparison and PNG encoding (CaelithasEngine) - 2026-12

Date: 2026-12-12, for M1 slice 12. Legend: [V] = fetched and read this session; [M] = search snippet only, re-verify; [A] = our analysis, not a source's claim.

Extends [gpu-timing.md](gpu-timing.md) sections 4 and 5, which left open "Mesa's new snapshot tool's tolerance rules" and "own PNG writer versus a vetted library". Mesa's GitLab (gitlab.freedesktop.org) sits behind a bot wall (Anubis) and answered 403, so piglit and Mesa CI scripts were read through docs, mirrors, release notes and crates.io instead. Gaps are marked.

## 1. How Mesa and the CTS decide two images match

**Findings**
- Mesa's trace CI is exact. A trace replays through Piglit's `replayer.py`, and the output is compared to an expected checksum kept per device in a YAML file. The docs mention no tolerance. [V] [Running traces on a local machine](https://docs.mesa3d.org/ci/local-traces.html)
- Mesa 26.2.0 (2026-08-05): "ci/llvmpipe" and "ci/lavapipe" "Use anholt's new GPU trace snapshot comparison tool". Related lines: "Build gpu-trace-perf", "update_traces_checksum: Parse gpu-trace-perf's format for hash changes", and radv-raven switched to `gpu-trace-replay.sh`. So the tool is `gpu-trace-perf`, and hashes still drive "did it change". [V] [Mesa 26.2.0 notes](https://docs.mesa3d.org/relnotes/26.2.0.html)
- `gpu-trace-perf` (MIT, Rust, by Eric Anholt) has "a snapshot (screenshot) capture and diffing mode" and writes an `index.html` that shows baseline against new. Its README states no tolerance. It depends on the `image-diff` crate. [V] [docs.rs README](https://docs.rs/crate/gpu-trace-perf/latest), [crates.io](https://crates.io/api/v1/crates/gpu-trace-perf). Source on gitlab.freedesktop.org/anholt/gpu-trace-perf was not readable, so its thresholds are unknown.
- Piglit probes take a tolerance, and `piglit_compute_probe_tolerance(format, tolerance)` derives it from the format. A 2014 patch says the default assumes "at least 7 bits" per channel, which is too loose for deep formats. The exact formula was not read. [M] [piglit-util-gl.h](https://cgit.freedesktop.org/piglit/tree/tests/util/piglit-util-gl.h), [patch](https://lists.freedesktop.org/archives/piglit/2014-October/012901.html)
- dEQP / VK-GL-CTS `tcuImageCompare.cpp`: `intThresholdCompare` and `floatThresholdCompare` take a per-channel threshold. A pixel passes if `abs(ref - result) <= threshold` in every channel, and the image passes if the maximum difference per channel is within it. [V] [tcuImageCompare.cpp](https://raw.githubusercontent.com/KhronosGroup/VK-GL-CTS/main/framework/common/tcuImageCompare.cpp)
- `fuzzyCompare` returns one scalar error and passes if `difference <= threshold`. The doc comment says valid images usually score under 0.01 and good thresholds are 0.02 to 0.05. [V] same file.
- The fuzzy metric blurs both images with a 3-tap kernel `{0.1, 0.8, 0.1}`, ignores per-channel differences up to 4 (`MIN_ERR_THRESHOLD = 4`), then looks for the nearest match in a 3x3 neighbourhood plus 32 random bilinear samples, in both directions. It tolerates sub-pixel shifts, which would hide real regressions in a UI golden. [V] [tcuFuzzyImageCompare.cpp](https://raw.githubusercontent.com/KhronosGroup/VK-GL-CTS/main/framework/common/tcuFuzzyImageCompare.cpp)

**Answer**: Mesa decides by exact hash for one renderer build, with a visual diff for humans. The CTS uses a per-channel absolute threshold when it cannot be exact. Neither uses a "percent of pixels" rule.
- Our rule for the pinned lavapipe set: keep the gpu-timing.md rule, as a tolerance on top of a hash fast path. Hash equal means pass. Otherwise fail if more than 0.1% of pixels differ by more than 2/255 in any channel, or any pixel differs by more than 16/255. [A]
- Why not exact only: llvmpipe JIT-compiles per CPU, so different SIMD paths on a CI runner could round differently. This is unverified, so measure it. [A]
- Why not CTS `fuzzyCompare`: neighbourhood search forgives one-pixel shifts. Layout bugs are what a UI golden must catch. [A]
- Tighten later: the report records the number of differing pixels and the maximum delta for every run. If the first month of nightlies shows zero on the pinned image, switch to exact match and keep the tolerance only for the Mesa-bump update. [A]
- Update flow follows Mesa: a golden change is a reviewed commit, and a Mesa bump regenerates goldens in one commit with the diff images attached.

## 2. PNG encoder: library or our own

**Findings**
- ImageSharp is under the Six Labors Split License 1.0: Apache 2.0 for open-source use, for transitive dependencies, and for direct use by for-profit companies under 1M USD annual gross revenue. "All other scenarios" need a paid commercial licence. [V] [LICENSE](https://github.com/SixLabors/ImageSharp/blob/main/LICENSE)
- StbImageWriteSharp: public domain, but it is the port of stb_image_write and points to StbImageNext as its replacement. [V] [repo](https://github.com/StbSharp/StbImageWriteSharp)
- `stb_image_write.h`: PNG output is 8-bit only (bit depth hard-coded to 8) and writes only IHDR, IDAT and IEND, with no colour chunks. Licence MIT or Unlicense. So it cannot give a 16-bit PQ PNG with cICP. [V] [stb_image_write.h](https://raw.githubusercontent.com/nothings/stb/master/stb_image_write.h)
- `ZLibStream` exists since .NET 6 and takes `CompressionLevel` or `ZLibCompressionOptions`. It is in the BCL, so it adds no dependency. [V] [ZLibStream](https://learn.microsoft.com/en-us/dotnet/api/system.io.compression.zlibstream)
- `System.IO.Hashing.Crc32` is "CRC-32 ... as used in ITU-T V.42 and IEEE 802.3". The PNG CRC is the same polynomial as GZIP, initialised to all ones, inverted at the end, stored MSB first, covering chunk type and data but not the length. It is a separate NuGet package (v11.0.0). The class writes little-endian, so read `GetCurrentHashAsUInt32()` or `HashToUInt32` and write it big-endian. [V] [Crc32](https://learn.microsoft.com/en-us/dotnet/api/system.io.hashing.crc32), [PNG 3 section 5.5](https://www.w3.org/TR/png-3/)
- SkiaSharp is native code, large, and a poor fit for the "no native dependency in headless packages" rule. BigGustave and similar were not checked for 16-bit or cICP. [A]
- Verification of our own writer: pngcheck lists chunks, colour type, bit depth and cICP/cLLI values. [V] [Lilley, cICP in PNG](https://svgees.us/blog/cICP.html). A round-trip test in our suite decodes with our own reader (inflate via `ZLibStream`, unfilter) and compares bytes. [A]

**Answer**: write our own, about 150 lines. No library gives 16-bit plus cICP plus a safe licence: ImageSharp's split licence breaks the "ships commercially" rule for a direct dependency of a revenue-earning studio, and stb is 8-bit and chunk-less. [A]
- Chunks: signature, IHDR, `cICP` (and `sRGB` or `mDCV`/`cLLI` where advised below), IDAT, IEND.
- Filter: use filter 0 (None) for the first version. Screenshots are tests and diagnostics, not a delivery format. Filter Up is a cheap later step if CI artefact size matters. [A]
- Compression: `CompressionLevel.Fastest` on the worker thread. Size is not a goal. [A]
- Tests: one golden test that encodes a small known image and compares bytes, one round trip. The ADR 0006 rule applies if we ever hash the PNG bytes: the zlib output may change with the .NET version, so goldens compare decoded pixels, never PNG bytes. [A]

## 3. cICP, mDCV, cLLI and the sRGB chunk

**Findings** (all from [PNG Third Edition](https://www.w3.org/TR/png-3/), W3C Recommendation, 2025) [V]
- `cICP` is four 1-byte unsigned integers: colour primaries, transfer function, matrix coefficients, video full range flag. Values follow ITU-T H.273.
- Matrix coefficients: "shall be set to 0" because RGB is the only colour model PNG supports. Full range flag 1 means full range, 0 narrow range.
- Order: before `PLTE` and `IDAT`, at most once. It is "the highest-precedence colour chunk": cICP beats iCCP, then sRGB, then gAMA/cHRM. A decoder that understands cICP ignores the rest.
- BT.2100 PQ is 9 (BT.2020 primaries), 16 (PQ), 0, 1. The PQ definition says only RGB, not ICtCp. Lilley's test image for it is 16 bits per channel, and he notes PQ code 16 covers 10 to 16 bit depths. [V] [svgees.us](https://svgees.us/blog/cICP.html)
- `mDCV`: three primaries (x,y pairs, 2 bytes each, unit 0.00002), white point (same unit), then max and min luminance (4 bytes each, unit 0.0001 cd/m2). Order R, G, B. A `cICP` must accompany it. Before `PLTE`/`IDAT`.
- `cLLI`: MaxCLL and MaxFALL, 4 bytes each, unit 0.0001 cd/m2. Zero means unknown. Before `PLTE`/`IDAT`.
- `sRGB`: one byte, rendering intent 0 to 3. Encoders are advised to also write gAMA 45455 and the sRGB cHRM values. The spec advises against sRGB together with iCCP.
- Sample scale for 16-bit PQ: the spec text read says nothing about bit depth under cICP. Full range 0..65535 maps to 0..1 of the transfer function's signal, which is H.273 full-range semantics. [A, from H.273; the spec section was not read for this]

**Answer**
- HDR PNG: 16-bit RGB(A), BT.2020 primaries, PQ, full range: `cICP` = 9, 16, 0, 1. Sample = round(PQ_signal * 65535), where the signal is the PQ encode of absolute nits / 10000. [A]
- Write `cLLI` for HDR with MaxCLL and MaxFALL measured on the image on the worker thread (cheap), in 0.0001 cd/m2 units: 1000 nits is 10,000,000. Write `mDCV` only if we know the real display; we do not, so skip it. Writing wrong mastering data is worse than none. [A]
- SDR PNG: write cICP 1, 13, 0, 1 (BT.709 primaries, sRGB transfer, RGB, full range). It is exact for sRGB content, and most tools read it. Add the `sRGB` chunk (intent 0) plus gAMA/cHRM as a fallback for older decoders; precedence makes this safe. [A]

## 4. Who honours cICP

**Findings**
- The cICP-in-PNG implementation report lists Chrome 137, Edge 137, Firefox 141, Safari TP 127 and Ladybird as passing. [M] [via search; Lilley](https://svgees.us/blog/cICP.html), [caniuse issue](https://github.com/Fyrd/caniuse/issues/7031), [Mozilla position](https://github.com/mozilla/standards-positions/issues/922)
- WebKit uses the platform's native cICP support on macOS 14+, iOS and iPadOS; Safari 26 is reported to show HDR PNG. Firefox's HDR image display is reported as limited. [M] [caniuse issue](https://github.com/Fyrd/caniuse/issues/7031)
- macOS Preview and Windows Photos were not found in any primary source. [A: unknown, test by hand]

**Answer**: for a human check, open the HDR PNG in current Chrome or Safari. For CI, never depend on a viewer: verify with pngcheck and our own decoder.

## Consequences for slice 12

What slice 12 built, and where it departs from the advice above:

- Own PNG writer (`Png`, in Rendering then, now public in Core and shared with Preview) on `ZLibStream`, filter 0, `CompressionLevel.Fastest`. The CRC is a 256-entry table (about 15 lines) rather than the `System.IO.Hashing` package, so no dependency is added. [A]
- SDR: 8-bit RGB, `cICP` 1/13/0/1 plus `sRGB`. gAMA and cHRM are left out: every decoder we checked reads `sRGB`. HDR: 16-bit RGB, `cICP` 9/16/0/1, `cLLI` measured, no `mDCV`. 10-bit SDR swapchains give 16-bit sRGB PNGs.
- Checked against outside decoders: ffprobe 9.0.1 reads our HDR10 output as `rgb48be`, `bt2020`, `smpte2084`, full range; Pillow 12.3 decodes both kinds. The test suite decodes with its own reader, which checks every CRC bit by bit and undoes all five filters.
- Goldens compare decoded pixels with the 0.1% / 2 / 16 rule, per renderer, `llvmpipe` required in CI. The test log records the count and the worst delta, so the rule can tighten to exact once nightlies show llvmpipe is bit-exact across runners.
- Not ported: CTS `fuzzyCompare`, since shift tolerance hides layout bugs.
- Still open: the `gpu-trace-perf` and piglit tolerance sources (behind the bot wall); whether llvmpipe is bit-exact between CI runners; macOS Preview and Windows Photos and cICP.
