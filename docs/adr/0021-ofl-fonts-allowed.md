---
status: accepted
---

# SIL OFL 1.1 is allowed for fonts

The licence line in [assets.md](../design/assets.md#provenance-and-licences) allowed own work, CC0, CC BY and MIT/BSD/zlib-style licences. It ruled out share-alike licences. Fonts may now also be under the **SIL Open Font License 1.1**, and only fonts. The default Skin font is Noto Sans Regular v2.015 under OFL 1.1.

## Constraints

- Body text must be readable at 18 to 52 px in Latin, Greek and Cyrillic, with tabular digits and proportional shapes ([ui-kit.md](../design/ui-kit.md#fonts-and-scale)).
- Games built on the engine must ship commercially, and the licence must never reach engine or game code.
- Every shipped file has Provenance, and a test checks the licence ([ADR 0019](0019-engine-assets-are-embedded-resources.md)).

## Options

| Option | Fits? |
| --- | --- |
| A. A font under a licence we already allow | No candidate. ProggyClean (MIT) is a 13 px pixel font, and Hack (MIT) is monospace. No MIT, BSD, zlib, CC0 or CC BY face with proportional Latin, Greek and Cyrillic was found. |
| B. Allow OFL 1.1 for fonts, ship Noto Sans | Yes. Maintained, broad coverage, no Reserved Font Name. |
| C. Allow Apache 2.0, ship Roboto Classic v2.138 | Works, but needs an ADR just the same, and its repository is archived. Kept as the fallback. |

Sources: [research/ui-fonts.md](../research/ui-fonts.md) sections 1 to 3.

## Why OFL is safe for us

- The OFL lets a font be bundled and sold with software. It only forbids selling the font by itself (conditions 1 and 2), and its FAQ names games as a use it permits.
- Its copyleft covers the font file only. Condition 5 exempts any "document created using the Font Software", and FAQ 1.3 and 1.13 say the program around it keeps its own licence. Our ban on share-alike protects us from having to relicense our own content, and OFL never asks for that.
- Most open fonts with wide script coverage are OFL. Banning OFL would leave the engine with no CJK or other fallback font later.

## Conditions

1. An OFL font ships only inside an engine or game package, never on its own.
2. Each one has a Provenance entry with `kind: font`, the copyright line and the full licence text. The licence text ships next to the font, and Credits shows it (slice 11).
3. Fonts with no Reserved Font Name are preferred. A subset or converted font with a Reserved Font Name is renamed.
4. The licence test accepts `OFL-1.1` only for entries whose `kind` is `font` or the licence file of one.

## Consequences

- `CaelithasEngine.UI` embeds `engine/fonts/notosans-regular.ttf` (431,364 bytes) and `engine/fonts/notosans-ofl.txt`. Both are recorded in `src/CaelithasEngine.UI/assets/provenance.json`.
- Glyphs are rasterised by Dear ImGui's built-in stb_truetype, so no FreeType natives ship ([research/ui-fonts.md](../research/ui-fonts.md) section 4). FreeType is one `SetFontLoader` call away if small text needs hinting.
- A game replaces the font through a Skin with `SkinFont.FromBytes`, and is responsible for that font's licence. `SkinFont.Default` reads the embedded file directly, so a loose file of the same name does not override it yet.
