# Generator contract, checks and Preview

Status: built (M2; Preview in M3 slice 6; the output split in N3a and N3b) · Split from [procedural.md](procedural.md) · Packages: `CaelithasEngine.Core` (`Generator<TRecipe, TOutput>`, Recipe, Seed, `DetMath`), `CaelithasEngine.Testing` (`GoldenTest`, `Flip`); tool `tools/CaelithasEngine.Preview`

What every **Generator** promises, how each kind of its output is tested, and the tool that shows it. [ADR 0006](../adr/0006-pure-deterministic-generators.md) as refined by [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) decides both.

## Generator and Recipe
Core defines one small contract, `Generator<TRecipe, TOutput>`, with `Id`, `Version`, `LookRevision` and `Generate(in TRecipe, in GenContext)`. `GenContext` carries a cancellation token and a `GenScratch` (zeroed scratch memory, as much as the call asks for up to its budget), and lends pooled, zeroed arrays that the bodies of a shared loop may capture (`GenContext.Rent`); it never carries a clock, a random source or global state. A long Generator lets more urgent work in at least every 0.5 s, never inside a lock: with `PausePoint` or `ThrowIfCancelled` between its parts ([threading.md](threading.md#where-a-run-pauses)), or with `GenContext.For`, which can also share a loop among several threads and whose chunks never depend on them ([threading.md](threading.md#runs-that-take-several-threads)). A Generator holds no state between calls and may run on any thread in any order.

- **Version** is an integer bumped in the same change that alters any **Gameplay Output**. Golden Tests pin its hashes ([below](#checking-generator-output)); a failing golden without a version bump fails CI. It alone pins a Session ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)).
- **Look Revision** is bumped when only **Visual Output** changes. It defaults to 0 and stays out of the handshake, so builds that differ only in looks play together. A look change bumps it and refreshes the Preview pictures with `preview --update`; no test hash moves. A Generator built on another, such as `MaterialTextureGenerator` on `MaterialGenerator`, adds the inner one's Look Revision to its own.
- Output types are marked `[GameplayOutput]` or `[VisualOutput]`; one holding both, such as a Mesh Bundle, carries neither. `OutputSplitTests` fails when a Gameplay type reads a Visual one.
- **Recipe** holds the Seed plus parameters. Parameters that are other content are referenced by Recipe (nested) or by Asset hash, never by object identity. `IRecipe.Write` writes canonical bytes (declaration order, floats as raw bits, text as length plus UTF-8), so the key never depends on JSON formatting.
- **A Recipe may carry finished output** of another Generator, so that it isn't made twice. It then writes that output's key instead: the key names the output exactly. The Bake's stages do this with the maps they read ([planet-bake.md](planet-bake.md#how-the-stages-run)).
- The cache key, `generator.Key(recipe)`, is 128 bits of SHA-256 over Id, Version, Look Revision and the Recipe bytes (input Asset hashes included). A Look Revision of 0 adds nothing, so older keys hold. Never hash pointers or timestamps.

### Progressive arrival

No feature waits for a whole set of a Generator's output ([ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)). A Generator's design doc therefore names four things, or says why it needs none:

- its **Ladder**, the Recipes coarse to fine;
- its **Stand-in** while the output is missing;
- its Gameplay stage, the exact part the Authority may wait for;
- what each **Readiness** step (Placed, Visible, Settled) means for it.

Every kind so far is listed in [progressive-content-kinds.md](progressive-content-kinds.md). A rung is an ordinary Recipe with its own key. Nothing made from a Stand-in or a coarse rung is cached as a finer one.

## Seeds and determinism
Child Seeds come from `seed.Derive("trunk")` (keyed hash, per Recipe, so a name is stable across versions) and `seed.At(index)` (SplitMix64-style mix, allocation-free, per instance). Order-independent: asking for instance 900 never needs instances 0-899. `ToUnitDouble()` turns a Seed into [0, 1).

Arithmetic rules apply to everything that shapes gameplay-relevant output: geometry that becomes colliders, placements, creature body plans, gait and handling numbers. Core's `DetMath` ports fdlibm, within an ulp of the exact result ([research](../research/deterministic-maths.md)); the `CE0003` fix rewrites `Math.Sin` and its kin to it. Sin, cos, exp and log cost 4–6 ns (up to 1.8× `Math`), pow 24 ns, so per-sample noise on a 4k texture needs no table variant (Bench `DetMath.*`). Visual Output may use normal float maths and the GPU: `[VisualOutput]` on a method or type silences `CE0003` there, even inside a `[Deterministic]` Generator, and the nearest mark wins ([CE0003](../analyzers/CE0003.md)). It stays pure on one machine and build, so it caches. Other rules:

- Fixed iteration order; parallel work splits and merges by index; no `Dictionary` order, no `Parallel.For` reductions.
- `[module: SkipLocalsInit]` is on, so `stackalloc` memory is cleared or written before it is read.
- A cross-platform CI job runs every golden test on Windows and Linux.

## Checking Generator output

| Output | Checked by | A change in it |
| --- | --- | --- |
| **Gameplay Output**: skeletons with their colliders, rock hulls and mass, Scatter placements, ground, Star Systems, the atmosphere's description | `GoldenTest.Check`: exact hashes per stage for fixed Recipes, on Windows and Linux | Bumps `Version` and pins the new hashes in the same change |
| **Visual Output**: Detail Level meshes, wind words, leaf cards and atlases, material maps and blocks, grass, atmosphere and glare tables | `GoldenTest.CheckPure` (the same output twice, the second on a dirty stack), the Generator's property tests (budgets, silhouette, closedness, tiling, coverage, wind, energy), and the Preview drift bound on its pictures | Bumps `LookRevision` and runs `preview --update` |
| The texture encoder, `caelithas_texenc` | `BlockEncoderTests` pins its BC7, BC5 and BC6H blocks for one fixed picture on every OS | Bumps `Texenc.ExpectedVersion`, which `MaterialTextureGenerator.Version` carries |

- A Generator with both kinds tests each stage as its kind: a tree's skeleton is pinned and its levels are pure. A rock's hull comes from Level 0's draft, so that path stays exact and is never marked `[VisualOutput]`, though the drawn Level 0 is tested as Visual: `CE0003` does not follow calls.
- N3b moved the Tree, Bush, Grass, Rock, Material, Material Texture, Atmosphere Tables and Glare Generators to this split. The Leaf and Bark Generators were written under ADR 0029 and never pinned a hash. The wholly visual ones, Grass Field, Grass, Leaf, Twig, Bark and Atmosphere Tables, are marked `[VisualOutput]` with their helpers, so `CE0003` skips them; the Tree, Bush, Rock, Scatter and Terrain Generators keep `[Deterministic]` for their Gameplay stages.
- The Atmosphere Tables, Glare and Material Texture Generators have no Preview picture, so only their purity and properties hold them: a look change there without a Look Revision passes CI. A Preview adapter would close that.

## Preview tool
`tools/CaelithasEngine.Preview` is headless and NativeAOT-safe ([research](../research/preview-tool.md)): `preview <generator> --recipe oak.json --seed 5 --out oak.png|oak.glb`, `--seeds 0..999 --stats` for a JSON report (per metric min, median, p95, max and MAD; outliers above 5 MAD; budget failures; output hashes; timings for information only), and `--sheet 6x6` for a **Contact Sheet**. The Editor's preview panel calls the same Generators and exporters. WAV comes with the sound Generators (M6).

- **Pictures:** maps as PNG, and meshes as turntables from a CPU rasteriser that is integer after one quantisation, so pixels hash the same on every OS. A sheet has at most 6 x 6 cells of 256 px with the Seed in a built-in 5 x 7 digit font. PNGs come from Core's shared `Png` writer.
- **GLB:** a node and mesh per Detail Level, maps embedded as stored PNGs, so the file's bytes are its content; Cook's glTF reader reads it back, and Khronos glTF-Validator checks it in the nightly.
- **`preview.lock.json`** records what made each checked-in preview: the Generator's Version and Look Revision (absent at 0), the Recipe key, and the content hash, pixels for a PNG (zlib output varies by runtime) and bytes for a GLB. A picture's key also folds in the Look Revision of any Generator it draws with, such as a tree's leaf atlas.
- **`--check`** regenerates and compares, writing nothing. A preview is stale when its Version or Look Revision moved, its key changed, or the checked-in file is not the locked one. A picture whose content hash moved is compared with the checked-in file by FLIP (`Flip` in Testing): within the **Drift Bound**, a FLIP mean of at most 0.003, a 99th percentile of at most 0.02 and a 99.9th of at most 0.05, it is fresh; past it, it is stale, as a look change without a Look Revision. The bound passes what float maths moves on another machine and fails a look change over more than a few pixels ([research](../research/nature-flip-drift.md)). A GLB, and a picture of a Generator whose output is all Gameplay Output (terrain), have no bound: they must match.
- **`--update`** rewrites what moved and the lock, and keeps a picture that drifted within the bound. It refuses a preview whose content moved without a Version, Look Revision or Recipe change, past the bound or with its file missing or edited, so a look change reaches the lock only with its bump. `--redraw` lets a picture through when Preview's own drawing changed, never a GLB or an all-Gameplay picture: only a new recording (`--out` with `--lock`) replaces those. PR CI runs `--check` on the sample's previews.
- A GLB embeds a material's maps, so once those use float maths a GLB can differ between machines; it then needs a bound of its own.
- **Exit codes:** 0 done, 1 stale or over budget, 2 bad usage, 3 failure, 4 a Recipe that does not parse.
- A Generator registers with one adapter file and one line in `PreviewCatalog`.
