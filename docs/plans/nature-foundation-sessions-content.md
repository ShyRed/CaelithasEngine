# Nature foundation sessions: determinism, leaves and progressive content

Status: **accepted**, N3a to N3c done · Session briefs N3a to N5d, the start of the content lane, and PC1 and PC2 ([ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)) of the [nature foundation](nature-foundation.md). What each N builds, in full: [nature-foundation-slices.md](nature-foundation-slices.md). Rules every session follows: [nature-foundation-sessions.md](nature-foundation-sessions.md). **GPU:** M measures on the local GPU and never overlaps another M slice; L runs on the laptop queue; C takes the local GPU briefly for captures; – needs none.

## N3. The determinism boundary

[ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) is accepted ([the acceptance step](nature-foundation-sessions.md#adr-0029s-acceptance-step)); these sessions implement it.

### N3a. Look Revision and the output split

- **Goal:** `Generator<,>` gains `LookRevision`; the Generator cache key hashes it with `Version`; the Session handshake keeps `Version` only. Gameplay Output and Visual Output types are marked, and an architecture test stops Gameplay types reading Visual Output. `CE0003` honours an opt-out attribute on Visual-only code.
- **Scope:** `Core/Generation/Generator.cs` and the cache key; `CaelithasEngine.Generators` (`DeterminismAnalyzer.cs`, `AnalyzerReleases.Unshipped.md`); `tests/CaelithasEngine.Architecture.Tests`; `tests/CaelithasEngine.Generators.Tests`. Docs: `procedural.md`; the glossary terms already exist.
- **Research first:** none beyond [visual-foundation-determinism.md](../research/visual-foundation-determinism.md); check how Unreal PCG and Bevy mark runtime-only output.
- **Done when:** a Look Revision change alters the cache key and nothing else; the analyzer test shows `CE0003` silent inside the opt-out and firing outside it.
- **Tests:** a cache-key property; analyzer tests; the architecture test.
- **Goldens:** none.
- **Depends on:** nothing · **GPU:** – · **Effort:** 2 to 3 days.

### N3b. Test migration and FLIP drift checks

- **Goal:** the visual stages of Tree, Bush, Grass, Rock, Material, Atmosphere-table and Glare Generators replace their hashes with the property tests they already have. `preview --check` compares Contact Sheets by FLIP and fails past the bound without a Look Revision change. The encoder's cross-OS hash moves to an encoder test.
- **Scope:** FLIP (BSD-3) as a C# comparer in `CaelithasEngine.Testing`, with its notice; `tools/CaelithasEngine.Preview` (`LockRunner.cs`); Procedural and Preview tests; `samples/CaelithasKingdoms/preview/preview.lock.json`. Docs: `testing-and-ci.md`, `editor-and-tools.md`.
- **Research first:** port FLIP or write it from the paper; FLIP's mean and percentile on lavapipe sheets from Intel and AMD runners.
- **Done when:** the leaf atlas colour changes with one Look Revision bump and `preview --update`, and nothing else; every Gameplay Output hash is untouched.
- **Tests:** one FLIP test on a known image pair; migrated Generator tests keep their property rows. One commit per Generator.
- **Goldens:** none.
- **Depends on:** N3a · **GPU:** – · **Effort:** 3 to 4 days.

### N3c. Renderer goldens on fixture content

- **Goal:** renderer goldens draw fixture content (a fixed tree mesh and atlas under `tests/`, flat materials), so art changes stop moving them. Scene goldens of sample content, single-Frame fixed scenes, compare by FLIP.
- **Scope:** `tests/CaelithasEngine.Rendering.Tests` (`FoliageTests`, `ImpostorTests`, `GpuScatterTests`, `Goldens/`); the golden comparer (the walks' `morning-*` and forest goldens are already retired with the CI tiers). Docs: `testing-and-ci.md`.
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

- **Goal:** the sample's three species take N5a to N5c, and the look is approved at the Close and Edge stops with TAA on. From N5b: the baked atlases cover about 20 to 35% of a one-twig cell at true size, not the 40% the tree mesher counts cards by, so the cards count from the atlas's measured coverage and the silhouette tables from its footprint ([nature-twig-reference.md](../research/nature-twig-reference.md#generated)).
- **Scope:** `samples/CaelithasKingdoms` (the forest Recipe and species); Preview's report; a new `nature-results-content.md`.
- **Done when:** the maintainer approves the Close and Edge sheets; the foliage draw's change in GPU time is recorded against its N4a share.
- **Tests:** the sample's existing forest tests; nothing new unless a behaviour changes.
- **Goldens:** the scene goldens, with the art.
- **Depends on:** N5b, N5c, N2b, N4a, and N9c, so the sheets show calibrated forest light · **GPU:** C, plus one measuring run · **Effort:** 2 days.

## PC. Progressive content

Design: [progressive-content.md](../design/progressive-content.md). Research, done: [progressive-generation.md](../research/progressive-generation.md). Both measure a before and after on the laptop, not the desktop.

### PC1. One Generation pool and the throttle

- **Goal:** risk 12's terrain-streaming session, merged with the shared pool. Generators, Surface Chunks and the forest's Scatter Nodes run on one Generation pool with one priority scale, sized by the host's core split. While the Authority has catch-up Ticks pending, no new run starts. In menus and while paused, the pool takes every core but the owners'. Terrain chunks are requested nearest and in view first.
- **Scope:** `Core` (`GenerationScheduler`, `SurfaceChunkScheduler`, `WorkerOptions`, the Tick loop's lag), `Rendering` (`TerrainOptions`, the request order), the sample's `ForestStreamer` and `ForestAssets` threads. Docs: `threading.md`, `app-host.md`, `procedural.md`, `terrain-streaming.md`.
- **Measure first:** today's laptop start-up, cold and warm, plus catch-up Ticks and background threads.
- **Done when:** the laptop's warm terrain start-up is under 2 s and cold under 15 s (risk 12's bars); no catch-up Tick during start-up; Settled no worse than N4a's 41.3 s cold and 14.1 s warm; the thread count is recorded before and after.
- **Tests:** a run started while the Authority is behind completes, and none starts until the Ticks catch up (fake time); the shared pool runs a chunk and a Generator by one priority order. Extend `GenerationSchedulerTests` and `TerrainStreamingTests`.
- **Depends on:** N4a · **GPU:** L · **Effort:** 3 to 4 days.

### PC2. The sample's forest arrives progressively

- **Goal:** the forest draws as its Assets arrive, coarse first and nearest first. Materials are Ladders (64², then 1024²). `CpuScatterLayers` takes variant slots filled later, and an empty slot draws a ready sibling of its species. Arrivals and swaps fade over 0.25 s in every pass, shadows included. Impostors bake by projected size. The canopy's shape comes from the Recipes. `Forest.Readiness` reports Placed, Visible and Settled.
- **Scope:** `Core` (Ladder requests), `Rendering` (`CpuScatterLayers`, `Material` texture swaps, the cull's arrival fade, `ImpostorBaker`'s order), the sample's `ForestAssets` and `Forest`, `--measure 0:`. Docs: `progressive-content.md`, `gpu-culling.md`, `impostors.md`, `sample-measuring.md`.
- **Done when:** on the laptop, the first tree draws within 1 s cold and 0.5 s warm, and Visible arrives within 3 s cold (near trees only: the Nodes within the reach where trees draw as meshes, the maintainer's decision of 2026-12-19); Settled no worse than before; no Frame below 60 fps from Generation work; Bench `Material.*` at Size 64 records the coarse rung's cost; the maintainer sees a capture of the forest arriving, with no pop.
- **Tests:** the forest draws a Stand-in before its own variant exists; a coarse rung integrates before its fine one; an arrival fades over 0.25 s. Fake time and a Generator that finishes when told; extend `KingdomsTests` and `GenerationSchedulerTests`.
- **Goldens:** none change: goldens wait on Settled.
- **Depends on:** PC1, N5d · **GPU:** L, plus one capture · **Effort:** 3 to 4 days.
