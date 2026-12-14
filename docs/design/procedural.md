# Procedural content

Status: Generator core built (M2), the rest designed · Packages: `CaelithasEngine.Procedural` (headless; depends on Universe and Core; built-in Generators, noise, Scatter, Surface implementations), consumed by `Rendering`, `Audio`, `Gameplay`; tool `tools/CaelithasEngine.Preview`

The engine ships **Generators** for scenery and entities: terrain, trees, rocks, textures, materials, sounds, music, creatures, vehicles and buildings. Each is a pure function of a **Recipe**. Each mesh Generator also produces every **Detail Level**, down to an **Impostor** request. Output is batching-friendly and cached by Recipe hash.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Framework | `Generator<TRecipe, TOutput>`, Recipe, Seed and exact maths (`DetMath`) live in **Core**; Procedural holds building blocks and built-in Generators | Universe and AI use the same contract without depending on Procedural |
| Purity | Output depends only on Recipe + Generator version ([ADR 0006](../adr/0006-pure-deterministic-generators.md)) | Cache, any-thread, regenerate instead of save, send Recipe not result |
| Recipe | A readonly record struct per Generator. JSON via source generators, or built in C#. Cache key = SHA-256 of canonical bytes, truncated to 128 bits | One value to save, send, diff, preview and key a cache |
| Seeds | Child Seed = keyed hash of (parent Seed, string key). Hot per-instance seeds use SplitMix64 mixing of (Seed, index) | No shared random source |
| Arithmetic | `+ - * /`, compares, floor/ceil/abs/min/max/clamp, sqrt. No FMA. Exact `DetMath` from Core: sin, cos, exp, log, pow, asin, atan, atan2, sinh, cosh | Transcendentals differ across CPU/OS/runtime |
| Detail Levels | Every mesh Generator returns N levels (default 4) plus an Impostor request, within per-level budgets | Renderer never has to simplify at run time |
| Impostors | Generator describes, Renderer bakes on GPU (octahedral), result cached | Baking needs a GPU; Procedural stays headless |
| Output | Immutable, unmanaged-memory blobs in renderer-ready layouts, one vertex format per kind | Batching, no conversion on upload |
| Caching | Asset Cache, content-addressed by Recipe hash ([assets.md](assets.md)) | Same key means same bytes |
| Execution | `Generation` scheduler, nearest-first, budgeted, cancellable | Never starves the tick ([architecture.md](architecture.md)) |
| Preview | `tools/CaelithasEngine.Preview` and the Editor call the same Generator code | What you preview is what ships |

## Goals and non-goals

- A game with no authored art can still show a forest, a village, a creature and its footsteps.
- Same Recipe, same bytes, on every supported machine.
- Not a node-graph authoring tool: graphs are C# and data Recipes.
- Not AI content: Generators are algorithms ([ADR 0006](../adr/0006-pure-deterministic-generators.md)).

## Design

### Generator and Recipe
Core defines one small contract, `Generator<TRecipe, TOutput>`, with `Id`, `Version` and `Generate(in TRecipe, in GenContext)`. `GenContext` carries a cancellation token and a `GenScratch` (zeroed scratch memory, sized to the memory budget); it never carries a clock, a random source or global state. A Generator holds no state between calls and may run on any thread in any order.

- **Version** is an integer bumped in the same change that alters any output. Golden Tests (`GoldenTest.Check` in Testing) pin output hashes for fixed Recipes per Generator and per stage (skeleton, mesh, each level, each map); a failing golden without a version bump fails CI.
- **Recipe** holds the Seed plus parameters. Parameters that are other content are referenced by Recipe (nested) or by Asset hash, never by object identity. `IRecipe.Write` writes canonical bytes (declaration order, floats as raw bits, text as length plus UTF-8), so the key never depends on JSON formatting.
- The cache key, `generator.Key(recipe)`, is 128 bits of SHA-256 over Id, Version and the Recipe bytes (input Asset hashes included). Never hash pointers or timestamps.

### Seeds and determinism
Child Seeds come from `seed.Derive("trunk")` (keyed hash, per Recipe, so a name is stable across versions) and `seed.At(index)` (SplitMix64-style mix, allocation-free, per instance). Order-independent: asking for instance 900 never needs instances 0-899. `ToUnitDouble()` turns a Seed into [0, 1).

Arithmetic rules apply to everything that shapes gameplay-relevant output: geometry that becomes colliders, placements, creature body plans, gait and handling numbers. Core's `DetMath` ports fdlibm, within an ulp of the exact result ([research](../research/deterministic-maths.md)); the `CE0003` fix rewrites `Math.Sin` and its kin to it. Sin, cos, exp and log cost 4–6 ns (up to 1.8× `Math`), pow 24 ns, so per-sample noise on a 4k texture needs no table variant (Bench `DetMath.*`). Purely visual output (colour variation, wind weights) may still use the rules, because it is cheap to comply; GPU-only detail noise may use normal maths ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). Other rules:

- Fixed iteration order; parallel work splits and merges by index; no `Dictionary` order, no `Parallel.For` reductions.
- `[module: SkipLocalsInit]` is on, so `stackalloc` memory is cleared or written before it is read.
- A cross-platform CI job runs every golden test on Windows and Linux.

### Building blocks
- **Noise** (`CaelithasEngine.Procedural.Noise`): gradient noise with its analytic gradient and fBm are built ([terrain.md](terrain.md#noise)); value, simplex, cellular (Worley, F1/F2), ridged and domain warp are planned. 2D/3D/4D, all counter-based (`f(seed, x, y, z)`), exact maths. A shader copy of each function shares constants with the C# side; a test reads both, and a run-time parity probe compares GPU and CPU ([rendering.md](rendering.md)).
- **SDF and mesh ops**: primitives, smooth union/subtract, surface nets to mesh, plus the pure ops of `MeshDraft` in Generator scratch memory: weld, normals, tangents (meshoptimizer's MikkTSpace-compatible generator), UVs, merge, bend and twist, simplify (meshoptimizer, absolute error). They allocate nothing and give the same bytes on Windows and Linux ([mesh-ops.md](../research/mesh-ops.md)).
- **Trees**: space colonization for natural species and Weber-Penn for parameter-driven conifers and broadleaves, behind one tree Generator. L-systems for plants and rocks-with-moss. Output: skeleton, then branch tubes plus leaf cards, with wind weights (trunk bend, branch, flutter) in vertex data ([rendering.md](rendering.md) section 3).
- **Texture graph**: a small fixed set of tileable, pure ops over float tiles (noise, gradient, blend, warp, blur, levels, height-to-normal, curvature). Graphs are C# values.
- **Scatter**: see below.

### Scatter
Blue-noise placement by hash-priority thinning (Matern type II: each candidate has a hash priority and loses to any higher-priority neighbour within the radius), with density, slope and biome masks. It is order-independent and pulled: a tile reads only its neighbourhood's inputs and recomputes the neighbours' candidates, so nothing is persisted.

- **CPU Scatter is authoritative** for anything with collision or gameplay meaning (trees, rocks, bushes that block, harvestables). Rendering draws those instances from the CPU result, uploaded per Surface Chunk ([rendering.md](rendering.md)).
- **GPU Scatter is for visual-only instances** (grass, flowers, small debris, ground cover). It uses the same integer hash, so it is stable, but never feeds gameplay. Where it must match the CPU (grass suppressed under trees), a parity probe checks.

**Spike result (M3 slice 1b):** placement per Surface Chunk in compute with `Seed.At` in 64-bit integers and only `precise` float adds and multiplies gave its C# twin's bits for every candidate compared (RTX 5090, lavapipe), so the parity probe can demand equality and GPU grass can recompute the CPU's trees. On the 5090 it took 0.05 ms per 1M candidates; culling into indirect draws per species and Detail Level stayed under 0.03 ms at 10M. Instances take 16 B relative to their chunk, under a hi/lo chunk offset. Drawing dominates: a forest walk of 0.82M instances drew 11.3M proxy triangles in 0.78 ms, about 5.5 ms on an RTX 4060, without shadows, leaf cards or wind. Details: [gpu-scatter.md](../research/gpu-scatter.md#5-spike-results-run-2026-12-14).

### Terrain Generator
`TerrainSurface` is the rocky `ISurface`, made by `TerrainGenerator` from a `TerrainRecipe`. Its noise, heights, normals, bounds, Surface Chunks, Generation and the later stages (plates, erosion, rivers, biomes, the body map) are in [terrain.md](terrain.md).

### Detail Levels and Impostors
The contract every mesh Generator honours:

| Level | Purpose | Default budget, tree | Rock (1 m boulder) |
| --- | --- | --- | --- |
| 0 | Hero, close up, full leaf cards | 20 000 | 8 000 |
| 1 | Mid | 6 000 | 2 400 |
| 2 | Far mesh | 1 500 | 600 |
| 3 | Shadow and last mesh | 300 | 120 |
| Impostor | Request for the renderer to bake | 0 (two triangles per instance) | Only above about 2 m |

- A mesh Generator returns a **Mesh Bundle** (`MeshBundle`): four levels in the Cooked Mesh layout with Submeshes and Meshlets, so generated and imported meshes share the GPU path; one box and sphere around all levels; per level its triangles, its error and a switch hint as a share of screen height; an `ImpostorRequest`; and a `PhysicsDescription`. Levels come from one skeleton or SDF, so silhouettes agree. The budgets are defaults per kind, in the Recipe as `DetailBudgets`, and `MeshBundle.Create` refuses a level over its budget.
- Simplified levels each come from Level 0 with an absolute error in metres, never from the level before, so errors do not add up. When the error stops short of the budget, the budget wins.
- A **low-poly variant** (`DetailBudgets.LowPoly`) moves each budget down one level, Level 3 to a quarter, and the Generator flat-shades.
- Hand-off: the `ImpostorRequest` defaults to spike 1a's choice (`impostors.md` in research): hemi-octahedral 12x12 views in a 2048 atlas, albedo with coverage and normal with depth (AO optional), and a pivot; it frames the bundle's bounds, and Level 3 hands over at about 100 px of height at 1080p. The renderer bakes it on the GPU on first use and stores the atlas in the Asset Cache keyed by the bundle hash ([rendering.md](rendering.md), [assets.md](assets.md)). Missing impostors fall back to Level 3.
- Dithered cross-fade between levels is the renderer's job; the Generator only guarantees overlap-safe bounds.

### Materials and textures
A material Generator emits PBR maps: albedo, normal, roughness, metallic, AO and height (for parallax occlusion mapping), at a resolution Detail Level (default 1024, 512, 256, 64), tileable. Maps are authored linear and block-compressed outside the Generator, so output hashes stay exact: at cook time with BC7/BC5 (BasisU only for cooked Assets), and for textures generated at run time by a GPU compute BC7/BC5 encoder (to verify; quality and licence), its output cached in the Asset Cache. Materials are shading-preset neutral ([rendering.md](rendering.md)). 

### Sounds and music
Sound Generators are CPU producers of PCM consumed by `Audio`; `Procedural` has no audio device.

- A **synth recipe** is a small graph (oscillators, noise, envelopes, filters, mixers) rendered deterministically with exact maths and SplitMix64 noise. Variants per Seed (footsteps, impacts, wind, creature calls, UI).
- **Audits** run over seed ranges and reject silent, clipped or too-bright variants and out-of-range loudness (default target about -23 LUFS, to tune). The pinned render hash is a golden test.
- **Music**: a pattern Generator emits a tempo map, key, and bar-aligned stems/patterns with layer metadata for the adaptive director in `Audio`; the director is the only run-time logic. Rendering to PCM stems is a producer, so cacheable.

### Creatures, vehicles, buildings
- **Creature** Generator: body plan (limb count, spine, proportions) from the Seed, then mesh via SDF/skeleton, a **rig** (bones, skin weights, IK targets), colliders, mass and a **gait** (cycle, phase offsets, stride from leg length) as physics and animation data ([animation.md](animation.md)). Detail Levels apply to mesh and rig (fewer bones far away).
- **Vehicle** Generator: kind (cart, boat, plane, ship) to hull mesh, colliders, centre of mass, handling parameters (wheel or float points, thrust, drag) and Seat positions.
- **Building/structure** Generators: modular grammar (footprint, floors, roof, details) emitting mesh per Detail Level, colliders and interior-visibility hints.
- **Surface** Generators (`TerrainSurface`, `VoxelSurface`, `GasSurface`) implement Universe's `ISurface` and produce Surface Chunk payloads; they share the noise and Scatter blocks and are not cached when cheaper to recompute.
- Physics and gameplay values (collider shapes, gait, handling) are bit-exact on every machine so Replication can send a Recipe instead of the result.

### Execution
Generator calls run on the `Generation` scheduler (below normal, nearest-first). Jobs carry a priority from distance and screen size, a cancellation token, and a per-frame result-integration budget (default 1 ms, applied on the owner thread). A request no longer needed is cancelled; a cancelled Generator returns at stage boundaries and publishes nothing. Duplicate requests merge. Cheap Generators run inline; anything over about 0.5 ms goes to a worker. Asset Cache hits skip generation.

### Preview tool
`tools/CaelithasEngine.Preview` is headless: `preview tree --recipe oak.json --seed 5 --out oak.png|oak.glb|oak.wav`, or `--seeds 0..999 --stats` for triangle counts, timings, size, audit failures and output hashes. It writes PNG (textures, software-raster turntables), glTF and WAV. The Editor's preview panel calls the same Generators and exporters. `--check` fails if checked-in outputs are stale.

## API sketch

```csharp
var oak = new TreeRecipe(Seed: 5, Species: TreeSpecies.Oak, Height: 12f,
                         Details: DetailBudgets.Default);          // or Recipe.FromJson(...)
Hash128 key = oak.Hash();                                          // Asset Cache key

TreeBundle tree = game.Generate(oak);       // cache hit or Generation scheduler; returns handle that fills in
var forest = Scatter.Over(surface, density: 0.02f, minSpacing: 3f, seed: Seed.From(7).Derive("oaks"));
// tree.Levels[0..3], tree.Impostor (ImpostorRequest), tree.Colliders, tree.WindWeights

var creature = new CreatureRecipe(Seed: 9, Plan: BodyPlan.Quadruped, Size: 1.2f);
// Output: Mesh levels, Rig, Colliders, Gait, Mass
Pcm step = new SoundRecipe(SoundKind.Footstep, Seed: 3, Material: "gravel").Render();
```

## Gotchas we design around

- Cross-platform float drift: `DetMath`, no FMA, golden runs on Windows and Linux CI.
- Uninitialised `stackalloc` data: clear or write before read; a test builds twice under different stack states.
- Impostor lighting: store normals and relight in the renderer; shadow casters use Level 3.

## Debug Views and tests

- Editor: Detail Level colouring and forced level, impostor atlas viewer, wireframe, collider and rig overlays, per-Generator cost (ms, bytes), cache hit rate, scheduler queue depth.
- Tests: golden hashes per Generator and stage; determinism across Windows/Linux; allocation tests on noise and Scatter; budget tests (triangles per level); sound audits over 100 seeds; Scatter spacing and order-independence (shuffled tile order gives equal output); CPU/GPU noise constant parity; cancellation leaves no partial cache entry.

## Open questions

- Does hemi-octahedral at 12x12 hold up for tall conifers, or does a billboard cloud beat it at mid range? (spike)
- Should texture graphs run on GPU compute for editor speed while CPU stays the reference? (parity cost)
- Body map resolution versus erosion cost per body, and how far GPU erosion detail can go before it disagrees visibly with collision.

## Sources

- [rendering.md](../research/rendering.md) section 3 (vegetation, impostors, trees); [rendering-materials-and-streaming.md](../research/rendering-materials-and-streaming.md) sections 5 (streaming) and 6 (caching)
- [audio-ai-tools.md](../research/audio-ai-tools.md) section 1 (procedural audio, adaptive music, licences)
- [large-worlds.md](../research/large-worlds.md) section 3 (Surface Generator interface)
- [ADR 0006](../adr/0006-pure-deterministic-generators.md), [ADR 0009](../adr/0009-aot-and-trimming-first.md), [ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)
- Weber and Penn 1995; Runions et al. 2007 (space colonization); Cigolle et al. JCGT 2014 (octahedral encoding)
