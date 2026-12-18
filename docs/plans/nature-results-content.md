# Nature foundation results: determinism and leaves

What the content sessions of the [nature foundation](nature-foundation.md) built and measured, N3 and N5 ([briefs](nature-foundation-sessions-content.md)).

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
