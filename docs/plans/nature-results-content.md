# Nature foundation results: determinism and leaves

What the content sessions of the [nature foundation](nature-foundation.md) built and measured, N3 and N5 ([briefs](nature-foundation-sessions-content.md)).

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
