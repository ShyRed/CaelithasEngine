# M2 plan: A world to stand on

Status: done; all slices (1a to 20) done; the HDR checklist's dawn scene still needs a person at an HDR panel · The slice plan for milestone M2 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M2 generates a Universe and puts the player on one of its bodies. It covers exact positions and time, Rails, a generated Star System and Galaxy, and a terrain Surface on a cube-sphere. It adds an Atmosphere, a sun, a moon and stars, rendered relative to the camera. Imported and streamed Assets are part of it. Physics, flora and Scatter are not.

**Exit criterion:** In `CaelithasKingdoms.Game`, Play puts the player on the generated home body before dawn. The camera walks the ground. The moon rises in the east, the stars fade, and then the sun rises. Measured as:

- **Scripted Run on lavapipe.** A Scripted Run in the nightly `gpu-tests` job, on lavapipe under Xvfb:
  - starts at a place and time found by the rise search;
  - warps Universe Time through moonrise and sunrise;
  - walks a few metres;
  - takes screenshots at night, at moonrise and after sunrise, compared with `llvmpipe` goldens;
  - exits with code 0 and zero validation errors.
- **Deterministic Generators.** Golden hashes match on Windows and Linux in PR CI for:
  - the `DetMath` functions;
  - Kepler positions;
  - a Galaxy Sector;
  - the Star System;
  - the Atmosphere tables;
  - Surface Chunks.

  The home-with-moon constraints hold for at least 95% of 10,000 seeds, for a physical Recipe and for the sample's pinned one (a `Slow` test).
- **Precision.** Positions are held in the nearest Reference Frame, with the frame's origin within 1e9 m of the camera. At camera-to-object distances from 1 m to 1 AU, the camera-relative transform is off by at most 0.01 px against a 128-bit oracle. A frame round trip loses less than 1 µm.
- **No allocations.** A steady-state Frame on the ground allocates zero bytes, and so does building one Surface Chunk (allocation tests). The sample still publishes as NativeAOT on both OSes with zero warnings.
- **Asset import.** `Cook --check` passes on the sample's Assets in CI, and `Cook` packs them into a `.cpack`. The Assets are:
  - CC0 ground textures;
  - one glTF model;
  - one Ogg file, for import coverage only: nothing plays it until M6.

  Each has its Provenance recorded. Importer goldens cover glTF, KTX2, PNG and Ogg. Nightly fuzzing covers the glTF, GLB, KTX2 and Ogg-header parsers.
- **Local GPU budget.** On the local GPU at 2560 × 1440, a dawn Frame stays within 4 ms GPU and 4 ms CPU. The terrain Surface stays within 1 ms GPU and the Atmosphere within 0.3 ms GPU. Slice 20 measures this and its note records it.

## What CI can and cannot check

Headless PR CI checks every Generator, every maths function, the Rails, frame conversions, Detail Level selection, the importers and the CPU reference of the Atmosphere. These are pure functions with golden hashes on both OSes. That is where determinism is proven.

The nightly runs on lavapipe:
- the Scripted Runs;
- GPU Atmosphere tables against the CPU reference;
- depth-precision readbacks;
- screenshots compared only with `llvmpipe` goldens.

Timing bars are Bench numbers recorded in the slice note, not test asserts. Tests over 1 s carry the `Slow` trait.

CI never sees real GPU timings, real HDR output, the look of the sky on a real panel, or driver differences. Those are checked on the local GPU and recorded in the slice note. The HDR checklist gains a dawn scene.

## Research

Each slice starts from these write-ups. Its "Research first" line names what is still open. The slice session researches that with the `research` skill before coding and adds the answer to the same file.

| Write-up | Feeds slices |
| --- | --- |
| [precision-and-rebasing.md](../research/precision-and-rebasing.md) | 1a, 3, 12 |
| [jolt-rebasing.md](../research/jolt-rebasing.md) | 1b |
| [orbits-and-star-systems.md](../research/orbits-and-star-systems.md) | 2, 3, 4, 5, 6, 19 |
| [cube-sphere-terrain.md](../research/cube-sphere-terrain.md) | 13, 14, 15 |
| [atmosphere.md](../research/atmosphere.md) | 16, 17, 18, 19 |
| [asset-import.md](../research/asset-import.md) and [asset-import-streaming.md](../research/asset-import-streaming.md) | 1c, 7, 8a, 8b, 9, 10, 11 |
| [large-worlds.md](../research/large-worlds.md) | 3, 6, 13 |

Where research shows a better approach than a design doc, the slice named here updates that doc in its pull request:

- **roadmap.md** (this plan). The Generator core moves from M3 to M2: Seeds, `Generator<TRecipe,TOutput>`, Recipe hashing and `DetMath`. Packs and `Cook` also move to M2, as assets.md already said. M3 keeps GPU noise with its parity probe, texture, material, flora and rock Generators, and Impostors.
- **universe.md, Rails** (slices 3, 4):
  - Universe Time becomes `long` microseconds, because double seconds lose precision over long runs.
  - The Kepler solve becomes Danby's method, capped at 12 iterations and with a bisection fallback. The current Newton from `E = M` with 8 iterations fails at `e ≥ 0.99`.
  - Orbits with `0.999 < e < 1.001` are rejected.
- **universe.md, Star Systems and Galaxy** (slices 5, 6):
  - The IMF needs lifetime weighting, giants, a bolometric correction and extinction. Without them it gives about 42,000 naked-eye stars instead of about 9,100.
  - A physical home moon looks 2°–4° across at most.
    - Larger moons sit near the Roche limit.
    - Past the synchronous orbit they circle faster than the body spins, and rise in the west. That threshold depends on the moon's size and the day length: about 4.7° for a moon of lunar radius and a 24 h day.
  - [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) decides how the engine serves both a physical sky and the sample's fantasy one. Physics derives every value by default, and a Recipe can pin any of them. Realism constraints become checks that report a pinned value broke them, not walls.
  - The sample pins a large moon (about 5°, tuned by eye in slice 20) with our moon's sidereal period of 27.3 days, so it rises in the east and crosses the sky like ours.
  - The scene is a pre-dawn moonrise, not a moonrise after sunrise. [sample-game.md](../design/sample-game.md) changes "at dawn" to match.
  - `GalaxySky.Query` returns log flux at the observer, not absolute magnitude.
  - `DetMath` adds `Asin`, `Atan2`, `Sinh` and `Cosh` to the exact functions in [procedural.md](../design/procedural.md).
  - The `CE0003` code fix ships with `DetMath` in M2, not M3 ([api-guidelines.md](../design/api-guidelines.md)).
  - Dole's accrete is not ported, because its licence chain is unclear.
- **universe.md and rendering.md, Surfaces** (slices 13, 15):
  - The mapping is S2's quadratic, in direction space, because it uses only exact arithmetic.
  - Neighbour levels are kept within 1 by a balancing rule inside selection: a Node splits only if its four same-level neighbours exist.
  - Collision is a mesh shape built from the render vertices, because a cube-sphere lattice is not a height-field grid.
- **rendering.md, depth** (slices 1a, 12): a single depth range is enough. The sky draws with `GREATER_OR_EQUAL` or no depth test, because stars at infinity land on the clear value 0. Log depth and the two-layer split are dropped.
- **rendering.md and universe.md, Atmosphere** (slices 16, 17; slice 17 also adds 3D and storage targets to [render-graph.md](../design/render-graph.md)):
  - Only the transmittance and multi-scatter tables are shared per body; sky-view and aerial perspective are per View.
  - `AtmosphereDesc` gains Mie absorption, the phase g, the absorber layer shape and the ground albedo.
  - Exposure is applied as pre-exposure into the Scene Target, which [hdr-output.md](../design/hdr-output.md) is silent on.
  - Ray-marching from space waits for M9.
- **assets.md, formats** (slices 1c, 8a, 9, 10):
  - glTF uses our own reader with source-generated JSON, because BRUTAL.Gltf's README says it uses reflection and blocks NativeAOT.
  - KTX2 uses our own reader for cooked files, not BRUTAL's Ktx/Gli. libktx runs only inside `Cook`.
  - Basis is transcoded to BC7 at import, never at load.
  - zstd comes from the BCL's `ZstandardDecoder`.
  - BRUTAL.Stb has no `stb_vorbis`. `Cook` validates Ogg with NVorbis, or with the fallback slice 1c picks. The run-time decoder waits for M6.
  - ImageSharp is rejected for its licence.
- **physics.md** (slice 1b): Jolt has no origin-shift API. "O(bodies) is fine" is unmeasured and leaves out the broadphase rebuild. The spike measures both.

## Slices

| # | Slice | Delivers | Depends on |
| --- | --- | --- | --- |
| 1a | Spike: precision budget | Pixel error and depth from 1 m to 1 AU; the sky depth test | — |
| 1b | Spike: Jolt rebasing | Shift cost and options; is BRUTAL's Jolt a double build | — |
| 1c | Spike: import toolchain | The sample's CC0 Assets; BC7 encoder choice; NVorbis and BCL zstd under NativeAOT | — |
| 2 | Generator core | `Seed`, `Generator`, `GenContext`, Recipe hashing, `DetMath`, the `CE0003` fix | — |
| 3 | Positions, time and frames | `UniverseTime`, `UniversePosition`, the frame chain, Zones; `Universe.Tests` | 2 |
| 4 | Rails | Kepler solver, physical or pinned orbits, rotation and tilt, local sun and moon, rise search | 3 |
| 5 | Star System generation | Stellar population, `StarSystemGenerator`, `SystemBrief` with pins, constraint checks | 4 |
| 6 | Galaxy and sky query | Sectors, the density model, `GalaxySky.Query`, star colours | 5 |
| 7 | Streaming core | Priorities, cancellation, back-pressure on the `Streaming` threads | — |
| 8a | Packs and KTX2 | `.cpack` and its source, the KTX2 reader, the nightly `Fuzz` job | 1c, 7 |
| 8b | Cook | `tools/CaelithasEngine.Cook`, importer cache keys, `--check` in PR CI | 8a |
| 9 | Texture and Ogg import | PNG and JPEG to BC KTX2 with mips, Basis to BC7, Ogg kept as is | 8b |
| 10 | glTF import | Our glTF and GLB reader, meshopt, mesh cooking, fuzz targets | 8b |
| 11 | GPU upload and residency | Staging ring, upload budget, VMA budget eviction, mesh and texture loaders | 9, 10, 12 |
| 12 | Views and depth | Camera, View, camera-relative transforms, reversed-Z depth, mesh drawing | 1a, 3 |
| 13 | Cube-sphere and Detail Levels | `ISurface`, S2 mapping, `NodeId`, neighbours, CDLOD selection and balancing | 3 |
| 14 | Terrain Surface | CPU noise, heights and normals, Surface Chunks, the generation scheduler | 7, 13, 16 |
| 15 | Terrain rendering | Shared grid, tile pool, morph, Surface Chunk streaming, ground camera | 12, 14 |
| 16 | Atmosphere model | `AtmosphereDesc` from a Recipe, clamps, CPU reference tables, units; `Procedural.Tests` | 2 |
| 17 | Sky rendering | Pre-exposure, 3D targets in the graph, GPU tables, sky composite on a test scene | 12, 16 |
| 18 | Sky Objects | Sun disc, the moon with phase and earthshine, stars, the galaxy glow, brightness multipliers | 4, 6, 17 |
| 19 | Exposure and dawn | Aerial perspective on the terrain Surface, histogram auto exposure, the HDR dawn scene | 15, 17, 18 |
| 20 | Dawn sample | Play to the home body and back; the exit criterion's Scripted Run and budget | 5, 11, 19 |

**Run in parallel:**
- Slices 1a, 1b, 1c, 2 and 7 touch no shared code and start together.
- Three chains run beside each other: Universe (3 to 6), Assets (8a to 11), and the Atmosphere model then the terrain Surface (16, 13 and 14).
- Slice 3 creates `CaelithasEngine.Universe.Tests` and slice 16 creates `CaelithasEngine.Procedural.Tests`. Later slices in those packages add to them.
- Parallel slices that both add a test project to `CaelithasEngine.slnx` merge one at a time.
- The spikes' local GPU runs share one machine and take turns.

**Slice details:**
- [m2-slices.md](m2-slices.md): slices 1a to 2.
- [m2-slices-universe.md](m2-slices-universe.md): slices 3 to 6.
- [m2-slices-assets.md](m2-slices-assets.md): slices 7 to 8b.
- [m2-slices-import.md](m2-slices-import.md): slices 9 to 11.
- [m2-slices-rendering.md](m2-slices-rendering.md): slices 12 to 16.
- [m2-slices-sky.md](m2-slices-sky.md): slices 17 to 20.

## Not in M2

- **Physics:** Jolt in Zones, characters and collision meshes wait for M4. The ground camera follows `ISurface.Sample`.
- **Debug Views** of nodes, Zones and frames are registered when their slices need them, but are seen only in the Editor (M8).
- **Waiting for M3:**
  - GPU-driven culling, Hi-Z, render-target aliasing, async compute and a second queue;
  - flora, rocks, Scatter, Impostors;
  - GPU noise and its parity probe;
  - the `Preview` tool.
- **Later terrain Surface stages:** plate tectonics, erosion, rivers, lakes and biomes; water; clouds.
- **Later milestones:** the Atmosphere seen from space (M9), sound playback (M6), sparse textures, the Editor (M8).
