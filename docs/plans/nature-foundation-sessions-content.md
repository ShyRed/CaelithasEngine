# Nature foundation sessions: determinism, leaves and grass

Status: **accepted**, none started · Session briefs N3a to N6c, the first half of the content lane of the [nature foundation](nature-foundation.md). What each N builds, in full: [nature-foundation-slices.md](nature-foundation-slices.md). Rules every session follows: [nature-foundation-sessions.md](nature-foundation-sessions.md). **GPU:** M measures on the local GPU and never overlaps another M slice; C takes it briefly for captures; – needs none.

## N3. The determinism boundary

Starts after decision D1 ([the acceptance step](nature-foundation-sessions.md#adr-0029s-acceptance-step)).

### N3a. Look Revision and the output split

- **Goal:** `Generator<,>` gains `LookRevision`; the Generator cache key hashes it with `Version`; the Session handshake keeps `Version` only. Gameplay Output and Visual Output types are marked, and an architecture test stops Gameplay types reading Visual Output. `CE0003` honours an opt-out attribute on Visual-only code.
- **Scope:** `Core/Generation/Generator.cs` and the cache key; `CaelithasEngine.Generators` (`DeterminismAnalyzer.cs`, `AnalyzerReleases.Unshipped.md`); `tests/CaelithasEngine.Architecture.Tests`; `tests/CaelithasEngine.Generators.Tests`. Docs: ADR 0029 to `accepted`, `GLOSSARY.md` (Gameplay Output, Visual Output, Look Revision), `procedural.md`.
- **Research first:** none beyond [visual-foundation-determinism.md](../research/visual-foundation-determinism.md); check how Unreal PCG and Bevy mark runtime-only output.
- **Done when:** a Look Revision change alters the cache key and nothing else; the analyzer test shows `CE0003` silent inside the opt-out and firing outside it.
- **Tests:** a cache-key property; analyzer tests; the architecture test.
- **Goldens:** none.
- **Depends on:** D1 · **GPU:** – · **Effort:** 2 to 3 days.

### N3b. Test migration and FLIP drift checks

- **Goal:** the visual stages of Tree, Bush, Grass, Rock, Material, Atmosphere-table and Glare Generators replace their hashes with the property tests they already have. `preview --check` compares Contact Sheets by FLIP and fails past the bound without a Look Revision change. The encoder's cross-OS hash moves to an encoder test.
- **Scope:** FLIP (BSD-3) as a C# comparer in `CaelithasEngine.Testing`, with its notice; `tools/CaelithasEngine.Preview` (`LockRunner.cs`); Procedural and Preview tests; `samples/CaelithasKingdoms/preview/preview.lock.json`. Docs: `testing-and-ci.md`, `editor-and-tools.md`.
- **Research first:** port FLIP or write it from the paper; FLIP's mean and percentile on lavapipe sheets from Intel and AMD runners.
- **Done when:** the leaf atlas colour changes with one Look Revision bump and `preview --update`, and nothing else; every Gameplay Output hash is untouched.
- **Tests:** one FLIP test on a known image pair; migrated Generator tests keep their property rows. One commit per Generator.
- **Goldens:** none.
- **Depends on:** N3a · **GPU:** – · **Effort:** 3 to 4 days.

### N3c. Renderer goldens on fixture content

- **Goal:** renderer goldens draw fixture content (a fixed tree mesh and atlas under `tests/`, flat materials), so art changes stop moving them. Scene goldens of sample content compare by FLIP.
- **Scope:** `tests/CaelithasEngine.Rendering.Tests` (`FoliageTests`, `ImpostorTests`, `GpuScatterTests`, `Goldens/`); `tests/CaelithasKingdoms.Tests` (the `morning-*` and slice 23's forest goldens); the golden comparer. Docs: `testing-and-ci.md`.
- **Research first:** none.
- **Done when:** a Generator's Look Revision bump moves no renderer golden.
- **Tests:** existing golden tests, re-pointed.
- **Goldens:** `foliage-*`, `impostor-trees*` and `scatter-grass` recaptured on fixtures.
- **Depends on:** N3b · **GPU:** – (CI capture) · **Effort:** 2 days.

## N5. Generated leaves, twigs and bark

Each Generator here is Visual Output under ADR 0029: a Look Revision, property tests and Contact Sheets, no stage hashes. Its Recipe names the reference statistics from N0a, and Preview prints the Generator's numbers beside them.

### N5a. Leaf Generator

- **Goal:** a leaf per species: a contour with lobes, serration count and depth, and aspect; hierarchical venation, open or closed by species; maps for base colour (vein contrast, petiole-to-tip gradient, front and back albedo, per-leaf hue, age and blemish), normal (veins and blade undulation), thickness and translucency masked by the veins, and roughness. It also makes the single-leaf atlas for bushes.
- **Scope:** `Procedural`: a new `Leaves/` folder (`LeafGenerator`, `LeafRecipe`); `Textures/MaterialTemplates.cs`; Preview's Generator list. Docs: `flora-generators.md`, `materials.md`, `GLOSSARY.md` for any new term.
- **Research first:** Runions et al. 2005 (venation), Bilsborough et al. 2011 (serration), Wang et al. 2005 and Habel et al. 2007 (front, back and transmitted albedo, measured ranges), with N0a's statistics ([visual-foundation-generators.md](../research/visual-foundation-generators.md#2-leaves-and-leaf-clusters)).
- **Done when:** Preview's statistics fall within each species' targets; eight Seeds show visible variety; the maintainer approves the leaf sheet beside N0a's references.
- **Tests:** properties across Seeds: the contour is closed and inside its cell; the vein tree is connected and reaches the margin; albedo and translucency stay in the measured ranges; generation stays within its time budget.
- **Goldens:** Contact Sheets only.
- **Depends on:** N3a, N0a · **GPU:** – · **Effort:** 3 to 4 days.

### N5b. Twig Generator and the baked Leaf Cluster atlas

- **Goal:** twig geometry grown from the species Recipe (petioles, phyllotaxis, leaf droop and twist) with N5a's leaves, baked orthographically into the Leaf Cluster atlas: albedo with coverage, unified normals with slight per-leaf variance, thickness and translucency. Occluded leaves are dropped, and mips keep coverage. The baked atlas replaces today's splatted `MaterialTemplate.Twig`.
- **Scope:** `Procedural/Trees` (a new `TwigGenerator`, `TreeRecipe.cs`), the bake. Docs: `flora-generators.md`, `foliage.md`.
- **Research first:** SpeedTree's cluster workflow; whether to bake on a CPU rasteriser in `Procedural` (pure, headless, testable) or through the Impostor baker's GPU path, measured by the time to bake one species.
- **Done when:** the atlas shows overlap shading and petiole structure; mean coverage per mip stays within 5% of Level 0's; M3's start-up bars (20 s cold, 2 s warm) still hold.
- **Tests:** coverage per mip and the bake's time as properties; the start-up bar in the sample's existing test.
- **Goldens:** Contact Sheets; scene goldens if N4b has landed.
- **Depends on:** N5a · **GPU:** – (C if the GPU bake wins) · **Effort:** 3 to 4 days.

### N5c. Bark Generator

- **Goal:** fracture bark: furrows and plates that open across the trunk's radial growth from a weakness map, interlacing cracks, plate height, micro-noise, and moss and lichen masks by height and aspect. Species set stiffness, weakness scale and age; a thick old trunk gets wide plates and a young limb smooth bark. Resolution matches the near cards.
- **Scope:** `Procedural/Textures` (a bark Generator beside `MaterialGenerator`), `Trees/TreeMesher.cs` if bark UVs change. Docs: `materials.md`, `flora-generators.md`.
- **Research first:** Lefebvre and Neyret 2002; layered bark in production tools; N0a's furrow spacing and plate size.
- **Done when:** furrow spacing and plate size meet each species' targets; the maps tile; the maintainer approves the bark sheet.
- **Tests:** properties: seamless tiling, furrow statistics, map ranges.
- **Goldens:** Contact Sheets only.
- **Depends on:** N3a, N0a · **GPU:** – · **Effort:** 3 days. Runs beside N5a and N5b.

### N5d. The sample's species and the Close-stop approval

- **Goal:** the sample's three species take N5a to N5c, and the look is approved at the Close and Edge stops with TAA on.
- **Scope:** `samples/CaelithasKingdoms` (the forest Recipe and species); Preview's report; a new `nature-results-content.md`.
- **Done when:** the maintainer approves the Close and Edge sheets; the foliage draw's change in GPU time is recorded against its N4a share.
- **Tests:** the sample's existing forest tests; nothing new unless a behaviour changes.
- **Goldens:** the scene goldens, with the art.
- **Depends on:** N5b, N5c, N2b, N4a · **GPU:** C, plus one measuring run · **Effort:** 2 days.

## N6. Grass system

### N6a. Grass Field

- **Goal:** a Grass Field per Surface Chunk: density, height, species weights and flower drifts from the terrain layers, the CPU Scatter's trees and clearances, and the crowns' shade. It is built only from Gameplay Output, never from a View, so it is Gameplay Output itself (pending D1): exact hashes, `DetMath`, and M7's concealment can read it.
- **Scope:** `Procedural` (a new `Grass/GrassField.cs`, `Scatter/ScatterChunk.cs`). Docs: `procedural-content.md`, `GLOSSARY.md` (Grass Field).
- **Research first:** Deussen et al. 1998 (self-thinning, wet and dry ground); flowers in drifts; Ghost of Tsushima's field inputs.
- **Done when:** the field thins under crowns and is zero under trunks and rocks; its cost per Surface Chunk on a Generation thread is recorded.
- **Tests:** a golden hash on Windows and Linux; a property that density falls with shade.
- **Goldens:** none.
- **Depends on:** N3a · **GPU:** – · **Effort:** 3 days.

### N6b. Blades

- **Goal:** per-tile compute generation from the Grass Field into a counted indirect draw: Bézier blades of 15 or 7 vertices; Voronoi Clumps owning colour and facing; per-species width profile, tip curl and twist; N5a's venation and translucency maps; half the count at twice the width per distance doubling; travelling gusts from a scrolling texture; motion vectors from the first day.
- **Scope:** `Views/GpuScatter.cs`, `scatter.slang`, a new `grass.slang`, `wind.slang`, `Procedural/Grass/GrassGenerator.cs`. Docs: `foliage.md`, `procedural-content.md`.
- **Research first:** Ghost of Tsushima's blades (shape, normals, specular anti-aliasing from the Clump normal); [grass-rendering.md](../research/grass-rendering.md) and [visual-foundation-content.md](../research/visual-foundation-content.md#1-grass).
- **Done when:** near density is several hundred blades/m², measured; grass fits its N4a share at High 67%; the walk stays allocation-free.
- **Tests:** blade placement for one tile against a CPU twin on lavapipe (a diagnostic, not a gate); the nightly's counts.
- **Goldens:** `scatter-grass` (fixture); scene goldens.
- **Approval:** Meadow sheet and capture.
- **Depends on:** N6a, N5a, N2b, N4a · **GPU:** M · **Effort:** 4 days.

### N6c. Flowers, debris and the hand-over

- **Goal:** flower kinds whose heads come from N5a (petals are leaves with another contour), grouped in drifts; debris kinds; root darkening; grass-coloured ground under and past the blades, so the hand-over is invisible.
- **Scope:** `Procedural/Grass`, `terrain.slang`, the sample's forest Recipe. Docs: `terrain-materials.md`, `foliage.md`.
- **Done when:** the hand-over is invisible from the Meadow and Edge stops; the grass total stays within its share.
- **Goldens:** scene goldens; `terrain-*` if the ground colour term reaches them.
- **Approval:** Meadow and Edge sheets and a capture of the walk.
- **Depends on:** N6b · **GPU:** M · **Effort:** 3 days.
