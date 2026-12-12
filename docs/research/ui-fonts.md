# Research: default UI body font and the font licence

Date: 2026-12-12. Tags: [V] = fetched and checked this session; [M] = from memory, re-verify.

## 1. Is there a good body font under a licence we already allow?

**Findings**

- `docs/design/assets.md` allows own work, CC0, CC BY 3.0/4.0 and MIT/BSD/zlib-style licences. Apache 2.0 and OFL are not listed. [V]
- Dear ImGui's own bundled fonts: ProggyClean (MIT), Roboto-Medium and DroidSans (Apache 2.0), Cousine (OFL 1.1). ProggyClean is a 13 px pixel font that "does not scale smoothly". [V] https://github.com/ocornut/imgui/blob/v1.92.2/docs/FONTS.md
- Hack is MIT, but it is a monospace code face, wrong for body text. [V] https://github.com/source-foundry/Hack/blob/master/LICENSE.md
- DejaVu and Bitstream Vera: the Vera licence is not MIT-style. It bars selling the font alone and forces a rename of any modified copy (no "Bitstream" or "Vera" in the name). It is no better than OFL for our policy. [V] https://github.com/dejavu-fonts/dejavu-fonts/blob/master/LICENSE
- Roboto Classic v2.138 (2017) is Apache 2.0 (`LICENSE` at the tag; name-table field 13 says so). Regular is 349,400 bytes, covers Basic Latin, Latin-1 and Cyrillic fully, Greek 84% of its block, and all ten digits advance 1151/2048. That makes it tabular by default. The repo is archived. [V] https://github.com/googlefonts/roboto/releases/tag/v2.138
- No MIT, BSD, zlib, CC0 or CC BY face with Latin, Greek, Cyrillic, regular weight and proportional shapes turned up. ProggyClean is the only MIT one and it is a pixel font. [V for the above; the absence is a search result, not a proof.]

**Recommendation**

- Option A has no candidate that passes today. Its best candidate, Roboto Classic, needs Apache 2.0 added to the allowed list, so it needs an ADR just like OFL. It is the fallback if OFL is refused: same ADR effort, older and unmaintained source, but equally good at 18-26 px.

## 2. SIL OFL 1.1 for a commercial game

**Findings** (text: https://github.com/notofonts/latin-greek-cyrillic/blob/NotoSans-v2.015/OFL.txt [V]; FAQ: https://openfontlicense.org/ofl-faq/ [V])

- Permission: "use, study, copy, merge, embed, modify, redistribute, and sell modified and unmodified copies" of the font. Condition 1: the font may not be sold by itself. Condition 2: it may be "bundled, redistributed and/or sold with any software" if each copy contains the copyright notice and the licence text. They may be stand-alone text files, human-readable headers, or machine-readable metadata fields "as long as those fields can be easily viewed by the user".
- FAQ 1.4 names "games and entertainment software" as allowed commercial bundling. FAQ 1.10: the licence text need not accompany the font only when it is "embedded in a document or bundled within a program". Even then the notice rule of condition 2 holds, so we ship it anyway.
- A TTF as an embedded resource in a DLL is bundling in a program. The font stays whole and unaltered. The notice goes in a credits screen entry plus a notice file in the package, generated from `assets/provenance.json`. The font's own name table already carries the copyright and a licence pointer.
- Copyleft scope: condition 5 says the font, modified or not, must stay entirely under OFL, and the rule "does not apply to any document created using the Font Software". FAQ 1.3: only the portions based on the font must be OFL; software may be restricted. FAQ 1.13: embedding does not change the licence of the document. So the OFL does not reach engine or game code. It is copyleft for the font file only, not share-alike in the sense our policy excludes (that is about content we would have to relicense).
- Modified Version: "adding to, deleting, or substituting ... by changing formats or by porting the Font Software to a new environment". So subsetting (deleting glyphs) and format conversion both count. FAQ 2.6 and 2.2 say the same for webfonts. A Modified Version may not use a Reserved Font Name (condition 3, primary font name only) without written permission. It must still ship the notice and stay under OFL. We ship the file unmodified, so this does not arise.
- Condition 4: do not use the author's name to promote a modified version. Termination: a breach voids the licence.
- Reserved Font Names are "any names specified as such after the copyright statement". Noto Sans' OFL.txt lists none: the copyright line is followed directly by the licence. [V]

**Recommendation**

- Adding OFL 1.1 is sound. Write an ADR that supersedes the licence line in `assets.md`. Conditions to record: (1) the font is only ever bundled inside the engine DLL and never sold alone; (2) every OFL font has a Provenance entry with the full OFL text and copyright line, shown in the credits screen and a notice file; (3) prefer fonts with no RFN; (4) ship unmodified, or if subsetted or converted, rename if there is an RFN and keep the notice and OFL; (5) the OFL covers the font file only, never engine or game code; (6) the licence test accepts `OFL-1.1` only for `kind: font`.

## 3. The body font

**Findings**

- Pick: Noto Sans Regular, static TTF, from notofonts/latin-greek-cyrillic release `NotoSans-v2.015` (published 2024-11-20, tag object commit c4a321e). It is the unhinted build. We use stb_truetype, which does not hint, so the hinted files only add size. [V]
- File: `NotoSans/unhinted/ttf/NotoSans-Regular.ttf`, 431,364 bytes. Alternatives in the same zip: hinted 621,572, "full" 825,628 (more scripts). [V]
- Parsed from the file (`glyf` outlines, no `fvar`): weight class 400, units per em 1000, x-height 536, cap height 714, 3,884 glyphs. Basic Latin and Latin-1 100%, Cyrillic block 100%, Greek block 84%. All ten digits advance 572, so digits are tabular by default and need no OpenType feature. [V]
- Copyright line: "Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic)". No Reserved Font Name. Licence: SIL OFL 1.1, https://scripts.sil.org/OFL. [V]
- stb_truetype in Dear ImGui v1.92.2 reads TrueType and CFF-flavoured OpenType (`OTTO`, CID fonts) but has no `fvar`/`gvar` code, so variable fonts would render only their default instance. A static TTF is the safe input. [V] https://github.com/ocornut/imgui/blob/v1.92.2/imstb_truetype.h
- Regular weight with an x-height of 0.536 em suits 18-26 px body text and passes the "not thin" check from `ui-accessibility.md` section 2. [M for the legibility judgement; the metrics are V.]
- Not chosen: Inter has proportional digits by default and needs the `tnum` feature, which ImGui cannot select [M]. Atkinson Hyperlegible was not evaluated.
- Bold or SemiBold: not needed for M1. Emphasis can use colour and size. Add Noto Sans SemiBold later if headings need it, with its own Provenance entry.

**Recommendation**

- Use Noto Sans Regular v2.015 unhinted TTF as the default Skin font, embedded unmodified (ADR 0019). Record it in `assets/provenance.json` with the data below. Greek has 16% of its block unused; fine for M1. CJK and other scripts come from lazy fallback fonts later.

Provenance record:

| Field | Value |
| --- | --- |
| Source URL | https://github.com/notofonts/latin-greek-cyrillic/releases/download/NotoSans-v2.015/NotoSans-v2.015.zip (zip SHA-256 0c34df072a3fa7efbb7cbf34950e1f971a4447cffe365d3a359e2d4089b958f5, 117,491,253 bytes) |
| Entry in zip | `NotoSans/unhinted/ttf/NotoSans-Regular.ttf` |
| File | 431,364 bytes |
| SHA-256 | f3961a9cde016d41a4879aecda1474d3a36d6bf54fa0e4643de029cc2248b0e8 |
| OFL.txt SHA-256 | cee9892f9f0cc8fe882c9e9537ee6a89621d86ee7ceaf70b02e2b2b1c25c061a (identical to the file in the repo at the tag) |
| Licence | SIL OFL 1.1, no RFN |

## 4. Rasterizer under NativeAOT

A spike in a scratch project (not committed): a NativeAOT console app on .NET 11 SDK 11.0.100 that loads a TTF with each loader and bakes six sizes. Packages from nuget.org, read after restore.

**Findings**

- Packages: `Ahwoo.BRUTAL.ImGui.FreeType` 2026.10.3 binds Dear ImGui's FreeType loader and pulls in `Ahwoo.BRUTAL.ImGui.FreeType.Native` (`imgui_freetype` for win-x64, linux-x64, osx-arm64). That pulls in `Ahwoo.BRUTAL.FreeType` 2026.10.2, which carries FreeType 2.14.3 and libpng natives and no C# binding. FreeType is in none of the ImGui packages themselves. [V, package notices]
- API: `io.Fonts.SetFontLoader(ImGuiFreeType.GetFontLoader())` before adding fonts; `io.Fonts.FontLoaderName` reads "FreeType" or "stb_truetype". [V, ran it]
- win-x64: `dotnet publish -c Release -r win-x64` with `PublishAot` gave no IL2xxx or IL3xxx warnings. The native executable ran and printed the same as the JIT run. [V, ran it]
- Cost: one Frame baking ASCII 32-126 at six sizes (18 to 40 px) took 2.37 ms with FreeType and 2.00 ms with stb_truetype (AOT, one cold run each, so the gap is noise). Text widths differ by about a pixel. [V, measured]
- Size: FreeType adds about 1 MB beside the executable on Windows (`freetype.dll` 684 KB, `png18.dll` 210 KB, `imgui_freetype.dll` 17 KB). [V]
- linux-x64, inspected only (no WSL here): `libimgui_freetype.so` needs `libfreetype.so.6`; the package's own `libfreetype.so.6` (2.14.3) needs `libpng18` and `libzlib`, all with RUNPATH `$ORIGIN`, so the bundled copy loads, not the system one. Outside the package they need only glibc, `libstdc++` and `libgcc_s`. Not run; the glibc floor is unknown. [V, ELF dynamic sections]
- Licence: FreeType is dual FTL or GPLv2, shipped under the FTL. The FTL asks for a credit in the documentation ("Portions of this software are copyright (c) <year> The FreeType Project (https://freetype.org). All rights reserved.") and its text in the notices. [V, `FTL.txt` in the package]
- stb_truetype does no hinting, which mostly matters below about 14 px. FreeType's light hinting sharpens small text [V, imgui-backends.md section 6]. Our body text is never under 18 px (rule 7).

**Recommendation**

- Use ImGui's built-in stb_truetype for M1. FreeType works under NativeAOT on Windows, but at 18 px and up it buys little. Against that: 1 MB of natives per platform, an FTL credit, and a Linux load that is still unverified.
- Switching later is one call before the font is added (`SetFontLoader`) plus the package reference. Revisit when the gallery shows blurry small text, colour emoji are wanted, or a Skin needs text under 18 px (the Editor).
