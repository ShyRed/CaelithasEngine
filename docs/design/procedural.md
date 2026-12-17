# Procedural content

Status: Generator core built (M2), the Generation Scheduler (M3 slice 3) and the Preview tool (slice 6) built, the rest designed · Packages: `CaelithasEngine.Procedural` (headless; depends on Universe and Core; built-in Generators, noise, Scatter, Surface implementations), consumed by `Rendering`, `Audio`, `Gameplay`; tool `tools/CaelithasEngine.Preview`

The engine ships **Generators** for scenery and entities: terrain, trees, rocks, textures, materials, sounds, music, creatures, vehicles and buildings. Each is a pure function of a **Recipe**. Each mesh Generator also produces every **Detail Level**, down to an **Impostor** request. Output is batching-friendly and cached by Recipe hash.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Framework | `Generator<TRecipe, TOutput>`, Recipe, Seed and exact maths (`DetMath`) live in **Core**; Procedural holds building blocks and built-in Generators | Universe and AI use the same contract without depending on Procedural |
| Purity | Output depends only on Recipe + Generator version and Look Revision ([ADR 0006](../adr/0006-pure-deterministic-generators.md), [0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) | Cache, any-thread, regenerate instead of save, send Recipe not result |
| Recipe | A readonly record struct per Generator. JSON via source generators, or built in C#. Cache key = SHA-256 of canonical bytes, truncated to 128 bits | One value to save, send, diff, preview and key a cache |
| Seeds | Child Seed = keyed hash of (parent Seed, string key). Hot per-instance seeds use SplitMix64 mixing of (Seed, index) | No shared random source |
| Arithmetic | `+ - * /`, compares, floor/ceil/abs/min/max/clamp, sqrt. No FMA. Exact `DetMath` from Core: sin, cos, exp, log, pow, asin, atan, atan2, sinh, cosh | Transcendentals differ across CPU/OS/runtime |
| Detail Levels | Every mesh Generator returns N levels (default 4) plus an Impostor request, within per-level budgets | Renderer never has to simplify at run time |
| Impostors | Generator describes, Renderer bakes on GPU (octahedral), result cached | Baking needs a GPU; Procedural stays headless |
| Output | Immutable, unmanaged-memory blobs in renderer-ready layouts, one vertex format per kind | Batching, no conversion on upload |
| Caching | Asset Cache, content-addressed by Recipe hash ([assets.md](assets.md)) | Same key means same bytes |
| Execution | `GenerationScheduler`, best priority first, merged by Recipe key, budgeted, cancellable | Never starves the tick ([architecture.md](architecture.md)) |
| Preview | `tools/CaelithasEngine.Preview` and the Editor call the same Generator code | What you preview is what ships |

## Goals and non-goals

- A game with no authored art can still show a forest, a village, a creature and its footsteps.
- Same Recipe, same bytes, on every supported machine.
- Not a node-graph authoring tool: graphs are C# and data Recipes.
- Not AI content: Generators are algorithms ([ADR 0006](../adr/0006-pure-deterministic-generators.md)).

## Design

### Generator and Recipe
Core defines one small contract, `Generator<TRecipe, TOutput>`, with `Id`, `Version`, `LookRevision` and `Generate(in TRecipe, in GenContext)`. `GenContext` carries a cancellation token and a `GenScratch` (zeroed scratch memory, sized to the memory budget); it never carries a clock, a random source or global state. A Generator holds no state between calls and may run on any thread in any order.

- **Version** is an integer bumped in the same change that alters any **Gameplay Output** ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Golden Tests (`GoldenTest.Check` in Testing) pin its hashes for fixed Recipes per Generator and per stage (skeleton, colliders, placements); a failing golden without a version bump fails CI. It alone pins a Session ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)).
- **Look Revision** is bumped when only **Visual Output** changes. It defaults to 0 and stays out of the handshake, so builds that differ only in looks play together. Until N3b replaces the visual stage hashes, a look change still updates them.
- Output types are marked `[GameplayOutput]` or `[VisualOutput]`; one holding both, such as a Mesh Bundle, carries neither. `OutputSplitTests` fails when a Gameplay type reads a Visual one.
- **Recipe** holds the Seed plus parameters. Parameters that are other content are referenced by Recipe (nested) or by Asset hash, never by object identity. `IRecipe.Write` writes canonical bytes (declaration order, floats as raw bits, text as length plus UTF-8), so the key never depends on JSON formatting.
- The cache key, `generator.Key(recipe)`, is 128 bits of SHA-256 over Id, Version, Look Revision and the Recipe bytes (input Asset hashes included). A Look Revision of 0 adds nothing, so older keys hold. Never hash pointers or timestamps.

### Seeds and determinism
Child Seeds come from `seed.Derive("trunk")` (keyed hash, per Recipe, so a name is stable across versions) and `seed.At(index)` (SplitMix64-style mix, allocation-free, per instance). Order-independent: asking for instance 900 never needs instances 0-899. `ToUnitDouble()` turns a Seed into [0, 1).

Arithmetic rules apply to everything that shapes gameplay-relevant output: geometry that becomes colliders, placements, creature body plans, gait and handling numbers. Core's `DetMath` ports fdlibm, within an ulp of the exact result ([research](../research/deterministic-maths.md)); the `CE0003` fix rewrites `Math.Sin` and its kin to it. Sin, cos, exp and log cost 4–6 ns (up to 1.8× `Math`), pow 24 ns, so per-sample noise on a 4k texture needs no table variant (Bench `DetMath.*`). Visual Output may use normal float maths and the GPU: `[VisualOutput]` on a method or type silences `CE0003` there, even inside a `[Deterministic]` Generator, and the nearest mark wins ([CE0003](../analyzers/CE0003.md)). It stays pure on one machine and build, so it caches. Other rules:

- Fixed iteration order; parallel work splits and merges by index; no `Dictionary` order, no `Parallel.For` reductions.
- `[module: SkipLocalsInit]` is on, so `stackalloc` memory is cleared or written before it is read.
- A cross-platform CI job runs every golden test on Windows and Linux.

### Building blocks
- **Noise** (`CaelithasEngine.Procedural.Noise`): gradient noise with its analytic gradient, fBm, ridged, domain warp and Worley F1/F2, each also periodic, are built; simplex waits for a Recipe. Counter-based (`pcg3d`/`pcg4d`), exact maths. A Slang copy runs on the GPU, checked by the **Float Twin** and the **Parity Probe** ([terrain.md](terrain.md#noise)); a test compares its constants with `NoiseConstants` bit for bit.
- **SDF and mesh ops**: primitives, smooth union/subtract, surface nets to mesh, plus `MeshDraft`'s pure ops on meshoptimizer: weld, normals, tangents, UVs, merge, bend, twist, simplify, drop folds ([mesh-ops.md](../research/mesh-ops.md)). Rocks are built this way ([procedural-content.md](procedural-content.md#rocks)).
- **Trees** (`CaelithasEngine.Procedural.Trees`): space colonization for broadleaves and Weber-Penn for conifers, behind one `TreeGenerator`, are built. L-systems for plants and rocks-with-moss wait. Output: the Tree Skeleton, branch tubes plus leaf cards at four Detail Levels, a Wind Word per vertex and skeleton-fitted capsules ([flora-generators.md](flora-generators.md#trees)).
- **Texture graph**: a small fixed set of tileable, pure ops over float tiles (noise, Worley, gradient, splat, blend, warp, blur, levels, map, height-to-normal, curvature, height-to-AO). Graphs are C# values ([procedural-content.md](procedural-content.md#materials-and-textures)).
- **Scatter**: see below.

### Scatter
Blue-noise placement by hash-priority thinning; the CPU result is authoritative, the GPU places visual-only instances. Design and spike result: [procedural-content.md](procedural-content.md#scatter).

### Terrain Generator
`TerrainSurface` is the rocky `ISurface`, made by `TerrainGenerator` from a `TerrainRecipe`. Its noise, heights, normals, bounds, Surface Chunks, Generation and the later stages (plates, erosion, rivers, biomes, the body map) are in [terrain.md](terrain.md).

### Detail Levels and Impostors
Every mesh Generator returns a Mesh Bundle with four Detail Levels and an Impostor request. Budgets, hand-off and spike result: [procedural-content.md](procedural-content.md#detail-levels-and-impostors).

### Materials and textures
Material Generators emit tileable PBR maps at resolution Detail Levels: [procedural-content.md](procedural-content.md#materials-and-textures).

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
`GenerationScheduler` (Core) runs Generators on the `Generation` threads, below normal, best priority first (projected size: size over distance). Requests for one Recipe merge on its key into one run at the highest priority asked; the last requester to withdraw cancels it ([research](../research/generation-scheduler.md)). A run reads the Asset Cache first, on its thread; a hit skips generation. Output is cached only after the Generator returns and only if nobody withdrew it, so a cancelled run leaves no entry. Integration on the owner thread has a per-Frame budget (default 1 ms). Generators under about 0.5 ms may run inline, uncached. Surface Chunks keep `SurfaceChunkScheduler`: owner-held buffers, never cached.

### Preview tool
`tools/CaelithasEngine.Preview` is headless and NativeAOT-safe ([research](../research/preview-tool.md)): `preview <generator> --recipe oak.json --seed 5 --out oak.png|oak.glb`, `--seeds 0..999 --stats` for a JSON report (per metric min, median, p95, max and MAD; outliers above 5 MAD; budget failures; output hashes; timings for information only), and `--sheet 6x6` for a **Contact Sheet**. The Editor's preview panel calls the same Generators and exporters. WAV comes with the sound Generators (M6).

- **Pictures:** maps as PNG, and meshes as turntables from a CPU rasteriser that is integer after one quantisation, so pixels hash the same on every OS. A sheet has at most 6 x 6 cells of 256 px with the Seed in a built-in 5 x 7 digit font. PNGs come from Core's shared `Png` writer.
- **GLB:** a node and mesh per Detail Level, maps embedded as stored PNGs, so the file's bytes are its content; Cook's glTF reader reads it back, and Khronos glTF-Validator checks it in the nightly.
- **`preview.lock.json`** records what made each checked-in preview and its content hash: pixels for a PNG (zlib output varies by runtime), bytes for a GLB. `--check` regenerates and compares, writing nothing; `--update` rewrites. PR CI runs `--check` on the sample's previews.
- **Exit codes:** 0 done, 1 stale or over budget, 2 bad usage, 3 failure, 4 a Recipe that does not parse.
- A Generator registers with one adapter file and one line in `PreviewCatalog`.

## API sketch

```csharp
var oak = new TreeRecipe(Seed: 5, Species: TreeSpecies.Oak, Height: 12f,
                         Details: DetailBudgets.Default);          // or Recipe.FromJson(...)
Hash128 key = oak.Hash();                                          // Asset Cache key

TreeBundle tree = game.Generate(oak);       // cache hit or Generation scheduler; returns handle that fills in
var forest = new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), surface.Radius,
                 [new ScatterLayer("oaks", Spacing: 3) { MaxSlope = 35 }]), context);
forest.Place(ground, chunk);                // per Node: ground around it in, 16 B instances out
// tree.Levels[0..3], tree.Impostor (ImpostorRequest), tree.Colliders, tree.WindWeights

var creature = new CreatureRecipe(Seed: 9, Plan: BodyPlan.Quadruped, Size: 1.2f);
// Output: Mesh levels, Rig, Colliders, Gait, Mass
Pcm step = new SoundRecipe(SoundKind.Footstep, Seed: 3, Material: "gravel").Render();
```

## Gotchas we design around

- Cross-platform float drift: `DetMath`, no FMA, golden runs on Windows and Linux CI.
- Uninitialised `stackalloc` data: clear or write before read; a test builds twice under different stack states.
- Impostor lighting: store normals and relight in the renderer; shadow casters use Level 3.
- Level 3 casts every tree's and rock's shadow ([sun-shadows.md](sun-shadows.md#casters)), so it must keep the canopy's mass, not its holes: a Generator closes leaf cards into solid hulls there, or the forest's shadows go thin.

## Debug Views and tests

- Editor: Detail Level colouring and forced level, impostor atlas viewer, wireframe, collider and rig overlays, per-Generator cost (ms, bytes), cache hit rate, scheduler queue depth.
- Tests: golden hashes per Generator and stage; determinism across Windows/Linux; allocation tests on noise and Scatter; budget tests (triangles per level); sound audits over 100 seeds; Scatter spacing and order-independence (shuffled tile order gives equal output); CPU/GPU noise constant parity and the SPIR-V audit; cancellation leaves no partial cache entry.

## Open questions

- ~~Does hemi-octahedral at 12x12 hold up for tall conifers, or does a billboard cloud beat it at mid range?~~ It holds, so no billboard cloud: mesh Levels cover mid range (M3 slice 1a).
- ~~Should texture graphs run on GPU compute for editor speed while CPU stays the reference?~~ Only for an Editor preview, if ever: the CPU maps are authoritative and are what is hashed and cached (M3 slice 5).
- Body map resolution versus erosion cost per body, and how far GPU erosion detail can go before it disagrees visibly with collision.

## Sources

- [rendering.md](../research/rendering.md) section 3 (vegetation, impostors, trees); [rendering-materials-and-streaming.md](../research/rendering-materials-and-streaming.md) sections 5 (streaming) and 6 (caching)
- [audio-ai-tools.md](../research/audio-ai-tools.md) section 1 (procedural audio, adaptive music, licences)
- [large-worlds.md](../research/large-worlds.md) section 3 (Surface Generator interface)
- [ADR 0006](../adr/0006-pure-deterministic-generators.md), [ADR 0009](../adr/0009-aot-and-trimming-first.md), [ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)
- Weber and Penn 1995; Runions et al. 2007 (space colonization); Cigolle et al. JCGT 2014 (octahedral encoding)
