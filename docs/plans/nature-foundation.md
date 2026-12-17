# Nature foundation: a proposed phase between M3 and M4

Status: **proposed**, not accepted. The maintainer decides whether it runs and how it changes the [roadmap](../design/roadmap.md). Research: [visual-foundation.md](../research/visual-foundation.md) and its parts. Determinism: proposed [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md).

## Why

M3's forest works, but it looks dated and misses its budget: about 4.3 ms p95 against 2.5 ms on the RTX 5090 at 1080p. The research finds two kinds of cause:

- **Foundation:**
  - no temporal anti-aliasing (TAA), motion vectors or Render Scale;
  - no depth pre-pass;
  - a determinism rule that makes every art change expensive;
  - a budget with no visual target.

  M4's skinned bodies and Vehicles build on the first two. The third is cheaper to change before M4's creature Generators exist.
- **Content and polish:** grass that is too sparse, leaves without real-world detail, no far meadow colour, no clouds, and shadows that redraw too much. These need no change before M4, but they are what the maintainer sees.

## Exit criterion (proposed)

The scripted walk from the meadow into the forest, Photoreal, **High at a 67% Render Scale to 1080p output**, meets both halves of one pair ([visual-foundation-budget.md](../research/visual-foundation-budget.md)):

- **Look:** a dense meadow with flowers to 100 m and its colour continuing to the horizon; full crowns with scanned-quality leaves; distant forest as continuous canopy; contact shadows; cumulus clouds; no visible aliasing or shimmer in motion. Three scene goldens at the walk's camera stops are approved by the maintainer.
- **Cost:** a GPU Frame of at most 2.3 ms p95 on the RTX 5090, as a tripwire. On a 3060-class GPU, the calibration run meets the World share of 11.5 ms.

## Slices, in priority order

Effort counts focused working days for one agent-assisted developer.

| # | Slice | Class | Effort | Depends on | Unblocks |
| --- | --- | --- | --- | --- | --- |
| N1 | Depth and motion pre-pass | F | 6 to 8 days | – | N2, N8; GTAO and contact shadows on this Frame's depth |
| N2 | TAA with a Render Scale (TAAU) | F | 10 to 15 days | N1 | N4, N6, N8, N9; an upscaler plug-in; M4's motion vectors |
| N3 | The determinism boundary (ADR 0029) | F | 4 to 6 days | – | Cheap art iteration in N5 to N7; M4's creature Generators |
| N4 | Budget baseline and scene goldens | F | 3 to 4 days | N2 | Honest per-pass numbers for every later slice |
| N5 | Authored surfaces: input atlases | F seam, P content | 8 to 10 days | N3 | N6's blade and flower atlases; sharper leaves |
| N6 | Grass system | P | 10 to 15 days | N2, N3, N5 | N7's far colour; M4's grass bending |
| N7 | Terrain look and far field | P | 8 to 10 days | N6 | The horizon half of the look |
| N8 | Shadow casters, cache and contact shadows | P | 6 to 8 days | N1, N2 | The tripwire; grass and leaf contact |
| N9 | Clouds | P | 8 to 10 days | N2 | The sky half of the look |
| N10 | The exit run | – | 2 to 3 days | all | M4 |

**F work** is N1 to N4 and N5's seam: about 6 weeks. **P work** is about 9 weeks. A short variant runs only the F work before M4 and lets N6 to N9 run alongside M4, since they touch other files. The full phase is recommended, because M4's sample rides through this same landscape.

### N1. Depth and motion pre-pass (F)

- **Goal:** shade each pixel once, and give every later pass this Frame's depth and motion.
- **What:**
  - **Pre-pass:** a depth-only draw of solid and cut-out instances, terrain and Impostors. It writes a motion target from the camera's last Frame, each instance's previous transform, wind at the previous clock time (`wind.slang` is a pure function of time), and terrain's previous morph.
  - **Shading:** the shading draws use depth `EQUAL`, with no `discard`.
  - **Prerequisites:** the instance pool keeps a previous transform for MeshInstances. The pre-pass also fixes `rendering.md`, which claims a pre-pass that is not built.
- **Done when:**
  - the foliage draw's GPU time falls at equal content;
  - GTAO reads this Frame's depth;
  - motion is checked against a CPU mirror on lavapipe, with a property test that a still scene has zero motion.
- **Absorbs:** slice 18's "depth pre-pass for Impostors" lever.

### N2. TAA with a Render Scale (F)

- **Goal:** alias-free, stable foliage, and a frame that renders below output resolution.
- **What:**
  - **Jitter and history:** Halton jitter; an RGBA16F history; variance clipping in YCoCg; disocclusion rejection; resets on cuts and Zone changes; a reactive mask; mip bias.
  - **Dither:** made temporal under TAA, and thresholded at one sample without it.
  - **GTAO:** accumulated temporally.
  - **Render Scale:** `RenderingSettings.RenderScale` from 50 to 100%, sizing every target before the resolve.
  - **Pass order:** bloom, Glare, exposure and the UI after the resolve.
  - **Upscalers:** an upscaler seam whose inputs match FSR's.
- **Done when:**
  - the shimmer seen in slice 23's walk is gone by eye on the three camera stops;
  - goldens on lavapipe use a fixed jitter phase;
  - the cost is at most 0.1 ms on the 5090 at 1080p output.
- **Absorbs:** the forest review's (b) TAA item and its single-sample threshold; the MSAA-off foliage aliasing recorded as a known gap.
- **Follow-ups, not in the phase:**
  - FSR 3.1 (MIT) as a plug-in, about a week;
  - DLSS and XeSS as opt-in packages with their notices.

### N3. The determinism boundary (F)

- **Goal:** an art change costs a Look Revision and one `preview --update`, not a hash round trip.
- **What:** ADR 0029 as accepted by the maintainer:
  - `LookRevision` on `Generator<,>`;
  - visual stage hashes replaced by the existing property tests;
  - FLIP (BSD-3) drift checks for Contact Sheets;
  - renderer goldens moved to fixture content;
  - an architecture test that Gameplay types read no Visual Output;
  - `GLOSSARY.md` and `procedural.md` updated.
- **Done when:** changing the leaf atlas colour touches one integer and the regenerated sheets.

### N4. Budget baseline and scene goldens (F)

- **Goal:** a visual target and a budget measured together.
- **What:**
  - the preset table from the budget research;
  - per-pass tripwires in the measuring run;
  - one calibration run on a 3060-class GPU (borrowed or rented), which replaces the 5.0 ratio;
  - three scene goldens at the walk's camera stops, compared by FLIP.
- **Done when:** the results doc shows per-pass numbers at High 67%, and the calibration factor is recorded.

### N5. Authored surfaces (F seam, P content)

- **Goal:** leaves, bark, blades and flowers with real-world detail.
- **What:**
  - `MaterialRecipe` may name an imported texture set (base colour, normal, translucency, opacity) instead of a procedural template.
  - The first atlases come from CC0 scans (Poly Haven, ambientCG) or the maintainer's own photographs, laid out and baked in Blender as a tool, with Provenance.
  - The procedural templates stay for tests and Anime.
  - First, a one-day side-by-side: today's leaf atlas against a scanned one, with TAA on, which separates content from renderer as the cause of blurry leaves.
- **Absorbs:** the "sharper leaves at close range" card.
- **Later:** authored trees through glTF with Wind Words and Detail Levels.

### N6. Grass system (P)

- **Goal:** the meadow.
- **What:**
  - **Grass Field:** per Surface Chunk, from terrain layers and the CPU Scatter's trees and clearances, so grass thins under crowns as the Canopy map darkens them. Built only from Gameplay Output, never from a View, it is Gameplay-safe, and M7's concealment reads it.
  - **Blades:** per-tile compute generation into an indirect draw, as Bézier blades of 15 or 7 vertices, with Voronoi clumps owning colour and facing.
  - **Varieties:** flower and debris kinds.
  - **Distance:** halved count and doubled width per distance doubling, handing over to the ground's grass colour.
  - **Wind and shading:** travelling gusts from a scrolling texture, and root darkening.
- **Done when:**
  - near density is several hundred blades/m²;
  - the hand-over to ground colour is invisible from the walk's stops;
  - the cost is within N4's grass share.
- **Absorbs:** the forest review's (b) root darkening and grass-coloured ground. Interim, before N6: the sample's grass spacing goes to 0.2 m, as slice 23 found.

### N7. Terrain look and far field (P)

- **What:**
  - **Macro colour** per Surface Chunk, from the Grass Field and the Canopy map, blended in past the grass and Impostor ranges.
  - **Tiling:** stochastic tiling for grass, soil and moss layers.
  - **Biplanar mapping:** measured against the current triplanar.
  - **Variation:** low-frequency tint and roughness.
  - **Distant canopy:** a shell past 1 to 2 km, if the Impostors' cost at range calls for it.
  - **Slope-aware sinks,** from the forest review (b).
- **Not here:** per-Node terrain error ([terrain-detail.md](../design/terrain-detail.md)). Measure it after N2 and N4, because the Render Scale changes the pixel error. It stays a performance follow-up.

### N8. Shadow casters, cache and contact shadows (P)

- **What:**
  - opaque, still caster levels for cascade 1;
  - scrolling reuse of the static part;
  - screen-space sun contact shadows on N1's depth, stabilised by N2.
- **Absorbs:** the forest review's (b) contact shadows.

### N9. Clouds (P)

- **What:**
  - cumulus with a temporal update (a fraction of pixels a Frame, reprojected);
  - a cloud shadow map that dims the sun on terrain and in the sky ambient;
  - a flat layer for Low and Medium.

## What this phase absorbs

| Item | Where |
| --- | --- |
| "Sharper leaves at close range" card | N5 (content) and N2 (dither) |
| Forest review (b): TAA with wind motion vectors | N1, N2 |
| Forest review (b): sun contact shadows | N8 |
| Forest review (b): single-sample threshold | N2 |
| Forest review (b): grass root darkening, grass-coloured ground | N6, N7 |
| Forest review (b): thin grass under the canopy | N6 (the Grass Field reads the trees' crowns) |
| Forest review (b): slope-aware sinks | N7 |
| Per-Node terrain error | A follow-up after N4, measured |
| M3 plan's "later rendering": TAA | N2 |

## Proposed roadmap change (R)

For the maintainer to accept or change. Nothing in the roadmap is edited by this proposal.

1. **Close M3** on slice 23's measured numbers as an interim baseline: about 4.3 ms p95, native 1080p, MSAA off, with its known gaps. Do not cut more content to reach 2.5 ms.
2. **Add a phase "Nature foundation"** between M3 and M4. It delivers N1 to N10. Its sample slice is the same walk, meeting the High pair. Its spike first is the N5 side-by-side and the mid-range calibration run.
3. **Carried over table:** add the forest review's (b) items as rows for this phase, not M4. Add rows for FSR, DLSS and XeSS plug-ins, and for per-Node terrain error, as later work.
4. **M7:** add probe GI for interiors and villages. **A later rendering milestone:** meshlets, a visibility buffer, geometry foliage and virtual shadow maps, each when a measured budget needs it.
5. **ADR 0029** decided before N3 and before M4's creature Generators.
