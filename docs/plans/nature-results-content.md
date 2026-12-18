# Nature foundation results: determinism and leaves

What the content sessions of the [nature foundation](nature-foundation.md) built and measured, N3 and N5 ([briefs](nature-foundation-sessions-content.md)).

## N5d. The sample's species and the Close-stop approval

**Result:** Built ([flora-generators.md](../design/flora-generators.md), [flora-surfaces.md](../design/flora-surfaces.md), [sample-game.md](../design/sample-game.md#the-forest-m3)). **Maintainer's verdict, 2026-12-18:** approved, on the Close and Edge sheets.

- **Cards from the measured footprint:** `TreeRecipe.LeafClusterFootprint` carries where an atlas's leaves are, its one-twig cells' and dense cell's 4 × 4 blocks in twentieths, measured where alpha passes the cut-off (`LeafClusterFootprint.Measure`). Level 0 counts its cards by its coverage, and the coarser levels match Level 0's silhouette by its blocks. `LeafClusterFootprint.Splatted` holds the old tables, so a splatted atlas's tree is unchanged.
- **The species** (`TreeSpecies`) wear N5b's baked atlases of N5a's leaves and N5c's bark tiles at 1,024, square on the trunk. Their footprints, measured on their own atlases at 1,024, are pinned by a `Slow` test, and a PR-tier test fails when the Twig Generator's output moves.
- **Leaf area kept:** at the measured coverage the crowns carry their leaf area index, as Preview's tree report shows (`leaf-area-index`):

| Species | Coverage, one twig / dense | Level 0 cards, before → after |
| --- | --- | --- |
| Beech | 0.29 / 0.46 | about 1,400 → 1,928 |
| Spruce | 0.36 / 0.44 | about 2,100 → 2,362 |
| Birch | 0.22 / 0.42 | about 1,700 → 3,213; Level 1 now merges cards to stay within 6,000 triangles |

- **The sample:** the species' bark draws at a `TextureScale` of (1, 1) instead of the old template's 4:1, and the leaves stay fully rough: with their atlas's roughness and occlusion map, sky sheen turned the canopy blue-grey at the Close stop, away from the photographs' greens (the Close sheet shows both). Bark relief shows through normals and occlusion only: a tree is a Foliage mesh, which takes no parallax. The shrub is unchanged.
- **Skeletons are unchanged** (Gameplay Output); the levels are Visual Output, so `TreeGenerator`'s Look Revision went to 1 and the three tree Contact Sheets were refreshed.

**Measured** on a laptop RTX 3070 (115 W): slice 23's walk from the Edge still, High at 67%, Photoreal, TAA, uncapped; one 3,000-Frame window per launch after a 600-Frame warm-up, before on main and after on this branch. One run a side: the laptop's walks spread about 1% (N4a), and a second after-launch, with the leaves' roughness map, came within 1.3% on every row. Times are ms, p50 / p95.

| | Before | After | Change |
| --- | --- | --- | --- |
| GPU Frame | 11.50 / 18.02 | 12.64 / 19.43 | +9.9% / +7.8% |
| Foliage draw (pre-pass) | 1.86 / 2.15 | 1.99 / 2.38 | +7.0% / +10.7% |
| Foliage shading | 2.10 / 2.78 | 2.23 / 2.95 | +6.2% / +6.1% |
| Foliage group (tripwire's) | – / 5.06 | – / 5.50 | +8.7% at p95 |
| `shadows` | 3.76 / 10.28 | 4.54 / 11.26 | +21% / +9.5% |
| Triangles (Views) | 8.11M | 8.35M | +3.0% |

- **Against the foliage share** (0.70 ms at p95 on the RTX 5090): N4a measured the foliage group at 1.43 ms there, a factor of 3.8 to the laptop. By that factor the new cards add about 0.12 ms on the 5090, to about 1.55 ms. The group was already over its share; N5d adds 9% to it.
- **Shadows pay most:** the extra cards cast in every cascade, so `shadows` rose 0.8 ms at p50, more than the foliage. N9a's Caster Levels and shadow cache are the lever, as for the rest of the shadow tail.
- **Start-up, cold:** the forest's Assets took 10.3 s against 6.1 s, as the three twig bakes and bark tiles replace the splatted maps; whole start-up 46.0 s against 41.4 s. N5b's estimate was 7.4 s on the desktop's faster CPU; the bar is 20 s. A warm start reads them from the Asset Cache.

**Reference Set:** the sheets use photographs already in the library from N0a, N5a to N5c and the forest slices, all CC0 or public domain, never committed: beech twigs (Quer, [Buche12](https://commons.wikimedia.org/wiki/File:Buche12.JPG); AnRo0002, [20170819Fagus_sylvativa03](https://commons.wikimedia.org/wiki/File:20170819Fagus_sylvativa03.jpg)), a birch stem in leaf (AnRo0002, [20120918Betula_pendula6](https://commons.wikimedia.org/wiki/File:20120918Betula_pendula6.jpg)), spruce sprays (Ted Moravec, [Needles](https://commons.wikimedia.org/wiki/File:Needles_-_Flickr_-_Ted_Moravec.jpg)), beech bark (Jugrü, public domain, [Bark of Fagus sylvatica](https://commons.wikimedia.org/wiki/File:Bark_of_Fagus_sylvatica_with_white_spots.jpg)), a birch trunk (W.carter, [Norrkila](https://commons.wikimedia.org/wiki/File:Birch_trunk_with_bark_in_Norrkila.jpg)), a meadow edge (Jebulon, [Champs sur Marne](https://commons.wikimedia.org/wiki/File:Prairie_et_for%C3%AAt_parc_Champs_sur_Marne.jpg)), beech, spruce and birch stands (Gerda Arendt, [Ehrenbach](https://commons.wikimedia.org/wiki/File:Beech_forest,_Ehrenbach,_foliage_against_sun.jpg); AnRo0002, [Reilinger Eck](https://commons.wikimedia.org/wiki/File:20130113Picea_abies_Reilinger_Eck1.jpg); W.carter, [Sunlight among birches](https://commons.wikimedia.org/wiki/File:Sunlight_among_birches.jpg)).

**Changed from the plan:**
- **No scene goldens:** N4b, which adds them, has not landed; the renderer's goldens draw Fixture Content (N3c), which N5d does not change.
- **Bushes keep their leaves:** the shrub stays on `MaterialTemplate.Leaf` and `Bark`; switching it to N5a's leaves is not this slice's three species.

**Follow-ups:**
- **Bark parallax on trees:** a tree is a Foliage mesh, which never takes parallax, so the tiles' relief (`BarkMaterials.DepthMetres`) is unused.
- **The birch's black base** (`BarkSpecies.BirchBase`) needs a second bark material up the trunk, as N5c noted for moss by height.
- **Thickness and transmittance** stay in the twig bundle until the foliage shading reads them (N5b).

## N3c. Renderer goldens on fixture content

**Result:** Built ([testing-and-ci.md](../design/testing-and-ci.md#screenshot-goldens)).
- **Fixtures:** renderer goldens draw Fixture Content, 1.0 MB in 22 files under `tests/CaelithasEngine.Rendering.Tests/Fixtures/`, with their Provenance:
  - the broadleaf tree's Levels 0 and 3 (851 KB and 36 KB);
  - two grass clumps (46 KB);
  - a 128-texel twig atlas (28 KB);
  - `materials-spheres`' 64-texel maps (54 KB).
- **Flat materials:** bark and grass draw flat colours.
- **Recaptured** from run 50266357381: ten goldens (`foliage-*`, `impostor-trees*`, `scatter-grass`, `taa-foliage*`). `materials-spheres` matched its golden as it was.
- **New API:** `DetailLevel.FromMeshFile` reads a frozen level back. `FlipBound.Drift` names the Drift Bound for Preview and goldens. `Goldens.AssertLooksLike` compares scene goldens of sample content by FLIP, for N4b.

**Measured** (look changes, each with its Look Revision bump: the Material Generator's albedo red ×0.8, the tree mesher's leaf-cluster coverage 0.4 → 0.5, grass blades 20% wider on average):
- **On this branch** (run 50268367471, every Gpu test across the five shards): only `materials-parallax` and `terrain-corner(-anime)` moved. They are the named exceptions ([#162](https://github.com/ShyRed/CaelithasEngine/issues/162)).
- **The same change on main** (run 50268376267, the five re-pointed classes): it moved `foliage-*` (5), `impostor-trees-level-3`, `taa-foliage*` (2), `scatter-grass`, `materials-spheres*` (2) and `materials-parallax`.
- **Done when:** a Look Revision bump of the Tree, Grass, Leaf, Bark or Twig Generator moves no renderer golden. A bump of the Material Texture Generator moves only #162's three goldens.

**Changed from the plan:**
- `materials-spheres` was frozen too: its maps are bark and leaf, which the nature slices change.
- The tree fixture keeps Levels 0 and 3 only, since no golden draws Levels 1 and 2.

**Follow-ups:**
- #162: freeze the maps of `materials-parallax` and `terrain-corner*`.
- The sun's glare PSF comes from the Glare Generator inside `GlarePass`, so a Glare look change moves every golden with a sun in the sky. That is renderer, not art.

## N3b. Test migration and FLIP drift checks

**Result:** Built ([generator-contract.md](../design/generator-contract.md#checking-generator-output); research [nature-flip-drift.md](../research/nature-flip-drift.md)).
- The visual stages of eight Generators give up their hashes for `GoldenTest.CheckPure` and the property tests they had: Tree and Bush levels and wind words, Grass, Rock levels, Material maps, Material Texture blocks, Atmosphere Tables and the Glare PSF. The glare test gained the PSF's documented properties, since a luminance sum was its only one.
- Every Gameplay Output hash is untouched: tree and bush skeletons with colliders, rock physics, the Atmosphere Generator, Scatter, terrain, Star Systems and galaxies.
- The Leaf and Bark Generators (N5a, N5c) never pinned a hash.
- The texture encoder's cross-OS hash moved from the Material Texture golden to `BlockEncoderTests`.
- `Flip` (LDR-FLIP, BSD-3-Clause notice) is in CaelithasEngine.Testing. `preview --check` holds a moved picture to the Drift Bound, the lock records Look Revisions, and a tree picture's key folds in its leaf atlas's Look Revision.

**Measured** (GitHub Actions runs 50134390504 and 50138700798):
- Preview's 27 sheets are bit-identical on Linux and Windows runners with Intel Xeon Platinum 8573C and AMD EPYC 9V45, 9V74 and 7763 CPUs, so their FLIP is 0. FLIP's own numbers are the same on all six runners.
- Float-sized mesh drift (1e-6 of the radius on every vertex) reaches a FLIP mean of 0.00009, a 99th percentile of 0.0017 and a 99.9th of 0.017.
- Leaves 4% darker reach 0.0008–0.0045, 0.038–0.066 and 0.051–0.070. The bound sits between: a mean of 0.003, a 99th percentile of 0.02 and a 99.9th of 0.05.
- `--update` refuses a look change without its bump; with the bump it rewrites the three leaf sheets and the lock, and the CI test set passes (1,647 tests).
- `--check` takes 13–21 s, and up to 43 s when every sheet drifts.
- **Done when:** the leaf colour change fails `--check`. One Look Revision bump and `--update` then rewrite the three leaf sheets and the lock, and nothing else.

**Changed from the plan:**
- Contact Sheets come from Preview's CPU rasteriser, not lavapipe, so FLIP was measured on CI runner CPUs. Lavapipe screenshots are N3c's.
- `procedural.md` was split: the Generator contract, determinism, output checks and Preview moved to `generator-contract.md`.

**Follow-ups:**
- **Mark visual-only code `[VisualOutput]`:** of the Generators migrated here, none is marked, so they still run under `CE0003`; the Grass Field Generator (N6a) is the first marked. A look slice that wants float maths marks its code then. It never marks the rock's Level 0 path, which builds the hull.
- **Tree Skeleton hashes cover the wind levers:** `TreeNode.Lever` and `TreeLimb.Phase` are wind, Visual Output inside a Gameplay hash. A wind change still moves the skeleton hash until they move out of the skeleton (N3a's note).
- **The bound's blind spot:** a change on under about 0.1% of a picture's pixels can pass the bound, such as a 16-pixel square on a 4 × 4 sheet.
- **Pictures for the rest:** the Atmosphere Tables, Glare and Material Texture Generators have no Preview picture, so no drift check holds them.
- **GLBs with maps:** a GLB must match byte for byte. Once a material's maps use float maths, a GLB needs a bound of its own.
