# Research: the BRUTAL splash and notices

Date: 2026-12-12. Tags: [V] = checked this session against a primary source; [M] = our judgement, re-verify. Not legal advice.

## 1. What the BRUTAL License v1.0 asks of a game

The licence ships as `LICENSE.txt` in every `Ahwoo.BRUTAL.*` NuGet package (identical in all of them, SHA-256 `7cbc60f8…`). [V]

- **2.1:** the copyright notice goes in the Credits screen, or its equivalent, of every copy. [V]
- **2.2:** the logo "available from ahwoo.com/brutal-branding" is shown before gameplay. It is "unaltered except for scaling", shown "long enough to be legible", and "no less prominent than logos for other parties". Two exemptions: written permission from Ahwoo Limited, or a product that can't show graphics. [V]
- **2.3:** `NOTICE.txt` is distributed alongside every copy. It is in every BRUTAL package (identical, SHA-256 `9b71447f…`). It holds the copyright line, one sentence on BRUTAL and the licence, and `www.ahwoo.com/brutal`. [V]
- **4.0:** third-party code BRUTAL redistributes keeps its own licences. They are in `LICENSES/BRUTAL-*-THIRD-PARTY-NOTICES.txt` inside the packages. [V]

So a game needs three things: the splash, the copyright in its Credits, and `NOTICE.txt` beside the executable. The Dedicated Server shows no graphics, so it needs no splash. It still ships `NOTICE.txt`. [M]

## 2. The official logo

- `https://ahwoo.com/brutal-branding` answers `301` to `https://github.com/ahwootech/brutal-branding`. [V]
- At commit `5d38373a24fed6f8afcc8bc803c96b6163ddf4b4` (2026-10-21, "Logos: replace with 4096px-wide versions (#3)") the repository holds three files. [V]
  - `LOGO_BRUTAL_BLK.png`: 41,853 bytes, 4096 × 896 RGBA. A black wordmark beside a yellow square, for light backgrounds. SHA-256 `e6ccd853…93f1`.
  - `LOGO_BRUTAL_WHT.png`: 40,466 bytes, 4096 × 896 RGBA. A white wordmark, for dark backgrounds. SHA-256 `59768c2a…5d0c`.
  - `NOTICE.txt`: the same file as in the packages.
- The repository has no README and no rules on minimum size, clear space, colours or animation. The licence is the only rule: unaltered except scaling, legible, and as prominent as other logos. [V]
- Both PNGs are therefore the files licence 2.2 names. The engine embeds them byte for byte and records their Provenance (`src/CaelithasEngine.UI/assets/provenance.json`). [V]

## 3. What "unaltered except for scaling" allows

- Scaling down needs filtering, or the thin cut-outs of the wordmark alias. A box filter over 2 × 2 blocks, weighted by alpha, changes no colour inside a shape. It only blends pixels at edges, which any scaled image does. [M]
- Choosing the variant that stands out from the background follows the branding repository's own split into a light and a dark version. Changing colours, adding effects or cropping would alter it. [M]
- A fade is a change of opacity over the whole logo, not a change to the logo. The full-opacity hold is what has to be legible. [M]

## 4. How long

- The licence asks only "long enough to be legible". No platform rule we know of fixes a splash length. [M]
- Our choice:
  - a 0.25 s fade in;
  - at least 1.5 s at full opacity, the time to read one word and a mark;
  - after that, any press skips it;
  - left alone, it holds 2.5 s and fades out in 0.25 s, about 3 s in all. [M]
- Ignoring presses during the first 1.5 s keeps a player who mashes Confirm at launch from skipping it before it is legible. [M]

## 5. Notices next to the executable

- NuGet puts licence files at the package root (`LICENSE*`, `NOTICE*`, `THIRD-PARTY-NOTICES*`, `License.md`, `ThirdPartyNotices.txt`). BRUTAL adds a `LICENSES/` folder. Some packages carry none: Arch, Arch.LowLevel and ZeroAllocJobScheduler ship only a licence expression in the nuspec. [V, by listing the package folders]
- The build's copy-local items (`RuntimeCopyLocalItems`, `NativeCopyLocalItems`, `RuntimeTargetsCopyLocalItems`) name exactly the packages whose files reach the output. Each item carries `NuGetPackageId` and `NuGetPackageVersion`. [V, by `dotnet msbuild -getItem`]
- NativeAOT keeps an assembly's embedded resources once code uses the assembly, even when the resource name is computed. With no reference to the assembly, its resources are gone with it. Measured with a scratch app on win-x64 and confirmed with the published Game. [V]

See [third-party-notices.md](third-party-notices.md) for how other engines lay notices out.
