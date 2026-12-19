# Nature foundation slices

Status: **accepted** · What each part of the [nature foundation](nature-foundation.md) phase builds, N1 to N10, in priority order. The plan splits each N into sessions (N1a, N1b, …), with their briefs in [nature-foundation-sessions.md](nature-foundation-sessions.md) and the files it links. Where a brief and this file differ, the brief wins.

## Foundation

### N1. Thin G-buffer pre-pass (F)

- **Goal:** shade each pixel once, and give every later pass this Frame's depth, normal, roughness and motion. Why this and not deferred or a visibility buffer: [visual-foundation-pipeline.md](../research/visual-foundation-pipeline.md).
- **What:**
  - **Pre-pass:** a draw of solid and cut-out instances, terrain and Impostors. Cut-outs run only their alpha fetch. It writes:
    - depth;
    - octahedral normal (RG16);
    - roughness and a material and preset byte (RG8);
    - motion (RG16F).
  - **Motion sources:** the camera's last Frame, each instance's previous transform, wind at the previous clock time (`wind.slang` is a pure function of time), and terrain's previous morph.
  - **Shading:** the shading draws use depth `EQUAL`, with no `discard`. Under MSAA, the pre-pass shares the sample count.
  - **Readers:** GTAO reads the normal target instead of rebuilding normals from depth. Anime's lines may read it for creases.
  - **Prerequisites:** the instance pool keeps a previous transform for MeshInstances. The slice also fixes `rendering.md`, which claims a pre-pass that is not built.
- **Done when:**
  - the foliage draw's GPU time falls at equal content;
  - GTAO reads this Frame's depth and normals;
  - motion is checked against a CPU mirror on lavapipe, with a property test that a still scene has zero motion.
- **Rule for M4 and later:** every vertex path writes motion and normals. Every screen-space effect reads the pre-pass ([visual-foundation-features.md](../research/visual-foundation-features.md)).
- **Absorbs:** slice 18's "depth pre-pass for Impostors" lever.
- **Then measure:** if the cut-out pre-pass dominates, a visibility pass for foliage alone is the follow-up, not a new frame.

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
  - DLSS and XeSS as opt-in packages with their notices. FSR 3.1 (MIT) as a plug-in is now inside the phase, as session N2d.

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

### N4. Budget baseline and camera stops (F)

- **Goal:** a visual target and a budget measured together.
- **What:**
  - the preset table from the budget research;
  - per-pass tripwires in the measuring run;
  - calibration on a laptop RTX 3070 (115 W) (mid-range) and an AMD integrated GPU (RDNA, low-spec), both measured, which replaces the 5.0 ratio (N0b);
  - the walk's camera stops as named poses, for the sheets and the measuring run (no scene goldens, the maintainer, 2026-12-19).
- **Done when:** the results doc shows per-pass numbers at High 67%, the laptop's per-pass factors, and Low on the integrated GPU.

## Look

### N5. Generated leaves, twigs and bark (P)

- **Goal:** generated surfaces that come as close to real leaves and bark as Generators can. Research: [visual-foundation-generators.md](../research/visual-foundation-generators.md).
- **Spike first (1 day):** a Preview comparison sheet that puts today's leaf atlas, rendered with TAA on, beside a CC0 reference photograph that is not committed. This separates content from renderer as the cause of the blurry leaves, and gives the slice its yardstick.
- **What:**
  - **Leaf Generator:** a blade contour with lobes, margin serration and aspect from the Recipe; hierarchical venation; and maps for base colour, normal, translucency, thickness and roughness. Colour carries vein contrast, a petiole-to-tip gradient, and per-leaf hue, age and blemish variation.
  - **Twig Generator:** real twig geometry (petioles, phyllotaxis, leaf droop and twist) grown from the species Recipe. The engine bakes it into the Leaf Cluster atlas, as SpeedTree bakes its leaf maps, reusing the Impostor baker's raster path.
  - **Bark Generator:** furrows and plates that follow the trunk's radial growth (fracture-style), plus lichen and moss masks by height and aspect, at a resolution matched to the near cards.
  - **Targets:** each species Recipe names reference statistics, such as leaf length, aspect, serration count and furrow spacing. Preview reports the Generator's numbers beside them.
- **Done when:** the maintainer approves the comparison sheets at the walk's close camera stop, and the Contact Sheets show variety across Seeds.
- **Absorbs:** the "sharper leaves at close range" card.
- **Option for games, not the engine's path:** a material may name imported textures, and a tree may come in through glTF with Wind Words and Detail Levels. That is a later P item.

### N6. Grass system (P)

- **Goal:** the meadow.
- **What:**
  - **Grass Field:** per Surface Chunk, from terrain layers and the CPU Scatter's trees and clearances, so grass thins under crowns as the Canopy map darkens them. Built only from Gameplay Output, never from a View, it is still Visual Output ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)); if M7's concealment needs grass, it reads a coarse Gameplay field of its own.
  - **Interaction:** blades bend and flatten under characters and Vehicles from an interaction field written from their replicated contacts (session N6d).
  - **Blades:** per-tile compute generation into an indirect draw, as Bézier blades of 15 or 7 vertices, with Voronoi clumps owning colour and facing.
  - **Varieties:** flower and debris kinds, with flower heads from N5's leaf Generator (petals are leaves with another contour).
  - **Blade shape:** per-species width profile, tip curl and twist, and the same venation and translucency maps as N5's leaves, so close blades are not flat strips.
  - **Distance:** halved count and doubled width per distance doubling, handing over to the ground's grass colour.
  - **Wind and shading:** travelling gusts from a scrolling texture, and root darkening.
- **Done when:**
  - near density is several hundred blades/m²;
  - the hand-over to ground colour is invisible from the walk's stops;
  - the cost is within N4's grass share.
- **Absorbs:** the forest review's (b) root darkening and grass-coloured ground. Interim, before N6: the sample's grass spacing goes to 0.2 m, as slice 23 found.

### N7. Tree growth and species architecture (P)

- **Goal:** trees that read as their species, not as a generic algorithm.
- **What:**
  - **Growth:** a self-organising growth model in place of plain space colonisation. Buds compete for light through a shadow grid, and resources split by apical control, so crowns thin inside and shed shaded limbs.
  - **Response:** gravitropism and phototropism.
  - **Species:** an architecture per species (monopodial or sympodial, rhythmic or continuous branching, branch angle by order, reiteration) from the Recipe.
  - **Context:** a forest-interior or forest-edge variant. The Recipe takes a coarse light context (open, edge, interior), never the actual neighbours, so trees stay instanced and cached.
- **Determinism:** the skeleton and colliders stay Gameplay Output with exact hashes ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Their Version bumps once, in this slice.
- **Done when:** silhouettes and branch statistics of each species match the reference targets the Recipe names, and the Contact Sheets show the species apart at Level 0 and as Impostors.

### N8. Terrain look and far field (P)

- **What:**
  - **Macro colour** per Surface Chunk, from the Grass Field and the Canopy map, blended in past the grass and Impostor ranges.
  - **Tiling:** stochastic tiling for grass, soil and moss layers.
  - **Biplanar mapping:** measured against the current triplanar.
  - **Variation:** low-frequency tint and roughness.
  - **Distant canopy:** a shell past 1 to 2 km, if the Impostors' cost at range calls for it.
  - **Slope-aware sinks,** from the forest review (b).
- **Not here:** per-Node terrain error ([terrain-detail.md](../design/terrain-detail.md)). Measure it after N2 and N4, because the Render Scale changes the pixel error. It stays a performance follow-up.

### N9. Shadow casters, cache and contact shadows (P)

- **What:**
  - opaque, still caster levels for cascade 1;
  - scrolling reuse of the static part;
  - screen-space sun contact shadows on N1's depth, stabilised by N2.
- **Absorbs:** the forest review's (b) contact shadows.

### N9c. Forest-interior light and exposure (P)

- **What:**
  - the canopy's sky light calibrated to measured understory light under closed stands, outside GTAO's multi-bounce;
  - auto exposure that keeps a dark scene dark against the open light; local exposure checked for sunflecks;
  - aerial perspective checked at forest range.
- **Absorbs:** the maintainer's 2026-12-18 note that the forest interior is pale and flat.

### N10. Clouds (P)

- **What:**
  - cumulus with a temporal update (a fraction of pixels a Frame, reprojected through the clouds' own history, not TAA's); coverage from a Recipe now and from the Weather Map once weather exists; clouds cost at most 1.0 ms on the laptop at High and all weather 0.5 ms on the integrated GPU at Low ([clouds-and-weather-look.md](../design/clouds-and-weather-look.md));
  - a cloud shadow map that dims the sun on terrain and in the sky ambient;
  - a flat layer for Low and Medium.
