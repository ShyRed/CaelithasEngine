---
status: accepted
---

# Notices ship as files beside the game, and a test gates their licences

A game ships third-party code from about fifty NuGet packages, the engine's own Assets, and BRUTAL. Each licence asks for its notice to travel with the binaries. The BRUTAL License v1.0 also asks for its logo before gameplay, its copyright in the Credits and `NOTICE.txt` beside the game ([ADR 0001](0001-build-on-brutal.md)). This ADR decides how the notices reach a published game, how the engine keeps them complete, which licences code may carry, and how the splash meets 2.2.

## Constraints

- Notices must be complete in every build and publish, NativeAOT included, with no step a game developer can forget.
- A new dependency without a notice must fail a test, as Chromium's `licenses.py` does ([research/third-party-notices.md](../research/third-party-notices.md) section 4).
- Licence texts are reproduced verbatim: MIT, BSD and Apache ask for "this permission notice" itself, not a summary.
- No reflection, and nothing a trimmer can drop ([ADR 0009](0009-aot-and-trimming-first.md)).

## Options

| Option | Fits? |
| --- | --- |
| A. One merged notice file, generated at build | One file to read, but rewriting texts risks dropping a clause, and the merge needs a build task |
| B. Each package's licence files copied verbatim into `notices/<package id>/`, plus a Credits manifest per engine package | Yes. Plain MSBuild, the texts stay byte-identical to their sources, and a test can compare bytes |
| C. Licence texts embedded in the engine assemblies | Credits work without files, but `NOTICE.txt` must be a file anyway (2.3), and texts for packages the engine doesn't know stay missing |

## Decision

**B.** Core's `buildTransitive` targets (`CaelithasEngine.Core.Notices.targets`) run for every app. For each package in the build's copy-local items, they copy its root licence files and its `LICENSES/` folder to `notices/<id>/`. BRUTAL's `NOTICE.txt` goes to the output root. Each engine package carries `notices/notices.json`, its **Credits** manifest: title, SPDX licence, copyright, source, the packages it covers and their licence files. It also carries vendored texts for packages that ship none, and its Assets' Provenance. All of it lands in `notices/<package>/`. `Credits.Load()` reads that folder at run time, and `CreditsScreen` shows it. Folders that no manifest names, such as a game's own dependencies, show under their package id.

**The gate.** `NoticeTests` (Architecture tests) fail when:

- a shipped package has no Credits entry at its version;
- a licence file in a package folder is listed by no entry;
- a licence the package bundles for third-party code (`LICENSES/`, third-party notices) is listed by no entry that names the package exactly, so a wildcard entry such as BRUTAL's (`Ahwoo.BRUTAL.*`) credits only a package's own licence and notice;
- an entry's licence is off the allow-list;
- an engine Asset has no Provenance.

A package ships when it has `lib/` or `runtimes/`, or `build/` content beyond MSBuild files, or targets that copy to the output. The nightly `aot-publish` job runs the same check on the published samples, Asset bytes in the NativeAOT executable included, and on a game outside the repository that gets the engine from a freshly packed feed.

**Allowed for code.** Permissive licences (MIT, BSD, zlib, Apache-2.0, ISC, BSL-1.0, Unlicense, CC0, libpng, HPND, NCSA, MIT-Khronos-old), CC-BY-4.0 for specification text, and the BRUTAL License. Each `LicenseRef-*` notice was read in full in the BRUTAL packages' `LICENSES/` files. All of them are permissive: HIDAPI's original licence, XSETTINGS, the Khronos specification copyright, NVIDIA's glslang preprocessor terms, JsonCpp, MT19937, DR_SHA1 and PFFFT. Three are allowed only as follows:

- LGPL only for a library the game loads as its own shared file, which `"dynamicLibrary": true` marks. This is OpenAL Soft, as [ADR 0008](0008-openal-and-engine-side-acoustics.md) already accepts.
- GPL-3.0-or-later only `WITH Bison-exception-2.2`, which frees Bison-generated parsers inside glslang.
- Apache-2.0 `WITH LLVM-exception`.

Assets keep their own list ([assets.md](../design/assets.md#provenance-and-licences), [ADR 0021](0021-ofl-fonts-allowed.md)), plus `LicenseRef-BRUTAL-1.0` for BRUTAL's logo only.

**The splash.** `UseImGui()` shows BRUTAL's logo on every launch, before any Screen. Its timing is in [research/brutal-splash.md](../research/brutal-splash.md): about 3 s, and a press skips it only after 1.5 s at full opacity. Both official PNGs are embedded unaltered, and the kit picks the variant that stands out from the Skin. `UiOptions.BrutalSplashPermission` leaves the splash out. It takes the written permission's reference, which the log prints at start. The Dedicated Server shows no graphics and needs no splash. So that no game misses the splash, `UseRendering()` fails `Build()` without a `BrutalSplashFeature`, which `UseImGui()` is, and the message names both `UseImGui()` and the permission option. Engine tests that render but are never distributed set `RenderingOptions.NoBrutalSplash` to say why.

## Consequences

- Every app that gets Core has `notices/` and `NOTICE.txt` beside it, in build and publish output alike, test projects included.
- A dependency bump that changes a licence file fails `NoticeTests` until its Credits entry lists the new file.
- `notices/` is large: the Slang and .NET notices alone are several hundred KB of text. That is small next to the native libraries they describe.
- The allow-list lives in `tests/CaelithasEngine.Architecture.Tests/LicencePolicy.cs`. Widening it needs an ADR.
- NativeAOT keeps embedded resources once code uses the assembly, which answers [ADR 0019](0019-engine-assets-are-embedded-resources.md)'s open question.
