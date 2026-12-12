# Precision budget and Jolt rebasing research (M2 spikes)

Date: 2026-12-12. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory or proposed, re-verify; "calc" = computed from IEEE-754 (float32 24-bit significand, double 53-bit).

Extends [large-worlds.md](large-worlds.md) sections 1, 2 and 6. Feeds the two M2 spikes in [roadmap.md](../design/roadmap.md).

## 1. ULP and worst-case error (calc)

ULP = spacing of representable values at that distance; worst-case error = 0.5 ULP. Fixed point errs by half a unit.

| Distance | float32 ULP | float32 error | double ULP | double error | int64 1/1024 m error | int64 1/65536 m error |
| --- | --- | --- | --- | --- | --- | --- |
| 1 m | 0.12 µm | 0.06 µm | 0.22 fm | 0.11 fm | 0.49 mm | 7.6 µm |
| 10 km | 0.98 mm | 0.49 mm | 1.8 pm | 0.9 pm | 0.49 mm | 7.6 µm |
| 6,400 km | 0.5 m | 0.25 m | 0.93 nm | 0.47 nm | 0.49 mm | 7.6 µm |
| 384,000 km | 32 m | 16 m | 60 nm | 30 nm | 0.49 mm | 7.6 µm |
| 1 AU | 16.4 km | 8.2 km | 30.5 µm | 15 µm | 0.49 mm | 7.6 µm |
| 100 kly | 7.0e13 m | 3.5e13 m | 131 km | 65 km | out of range | out of range |

- **int64 range**: 2^63 units is 9.0e15 m (0.95 ly) at 1/1024 m and 1.4e14 m (940 AU) at 1/65536 m. Fixed point is exact but cannot span a nearby star system at sub-mm. It needs Sectors anyway, so adds nothing over `long3` Sector + `double3` ([universe.md](../design/universe.md) line 36). Keep doubles; use `Int128` only as the test oracle.
- **Double at 100 kly**: 131 km ULP, so Sectors are required. Inside a Sector (8 ly edge, 7.6e16 m) the double ULP is 16 m, error 8 m (universe.md line 36).
- large-worlds.md figures (0.06 mm at 1 km, 30 µm at 1 AU, 64 m at 1e6 km) recompute correctly.

**On screen.** A pixel at 0.1 m spans `2·tan(30°)/H · 0.1 m` for a 60° vertical FOV: 0.107 mm at 1080p, 0.053 mm at 4K (calc). Absolute float32 error at 0.1 m, in pixels:

| Camera at | float32 error | 1080p | 4K |
| --- | --- | --- | --- |
| 1 m | 0.06 µm | 0.0006 px | 0.001 px |
| 10 km | 0.49 mm | 4.6 px | 9.1 px |
| 6,400 km | 0.25 m | 2,300 px | 4,700 px |
| 1 AU | 8.2 km | 7.7e7 px | 1.5e8 px |

Double stays below 0.15 px at 1 AU (15 µm), enough for the CPU frame chain. Float stays sub-pixel only to ~1 km (0.06 mm is 0.28 px at 1080p). Rule: subtract in double, narrow after (universe.md line 32).

**Camera-relative float is enough at any range.** After subtraction a float has relative error ~6e-8 of the distance. A pixel subtends 1.07e-3 rad at 1080p, so the error is ~6e-5 px at any distance: the moon at 384,000 km shifts 16 m, which is 4e-5 px (calc). The failure mode is a large mesh whose float vertex offset adds to a large camera offset. Keep vertices relative to a Zone or Surface Chunk origin (rendering.md line 58 does).

## 2. How shipped engines handle it

- **Unreal 5 LWC**: core types in double; default `WORLD_MAX` 88 million km (UE4: 21 km). GPU work is camera-relative ("Translated World Space"); uniform buffers carry float offsets plus a shared tile, or emulated High/Low float pairs ("DoubleFloat"). [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-in-unreal-engine-5 , https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5
- **Godot 4**: `precision=double` build, engine math in double, shaders emulate double on single GPUs; costs speed and memory; server and clients need the same build. [V] https://docs.godotengine.org/en/stable/tutorials/physics/large_world_coordinates.html
- **Outerra**: log and reversed float depth (section 3) [V] https://outerra.blogspot.com/2012/11/maximizing-depth-buffer-range-and.html ; local space from a quadtree level down [S] https://www.gamedev.net/forums/topic/541645-large-scale-of-planetary-rendering/
- **Star Citizen**: ~8 months to a 64-bit world space, camera-relative rendering last; a patent subtracts the double camera position per object. [S] https://starcitizen.tools/Star_Engine , https://robertsspaceindustries.com/en/comm-link/transmission/14839-Letter-From-The-Chairman
- **KSP**: floating origin plus Krakensbane (its velocity counterpart); no thresholds in the dev blog (6 km and 750 m/s are [M]). [S] https://kerbaldevteam.tumblr.com/page/37 .
- **Space Engine**: no primary source, only https://en.wikipedia.org/wiki/SpaceEngine [S].
- **Virtual globes**: compose ModelView in double, cast after ("render relative to eye"). [S] https://virtualglobebook.com/3DEngineDesignForVirtualGlobesAllSamples.pdf

## 3. Camera-relative rendering and depth in Vulkan

**Transform.** Build view and per-object offset in double, then cast; keep the projection separate, never premultiplied into the view in float (Reed, citing Upchurch and Desbrun) [V] https://www.reedbeta.com/blog/depth-precision-visualized/.

**Reversed-Z, infinite far, D32_SFLOAT.**
- Reed: with a float buffer, reversed-Z showed 0% indistinguishable and 0% swapped depths; far plane choice barely mattered [V] (same URL). Outerra: reversed float32 slightly beats 24-bit log across 9 decades [V].
- Depth value `z = near/d`. Relative error in `d` is constant (half ULP over z is 3.5e-8 to 6e-8, calc), so resolvable separation is ~`6e-8·d`:

| Distance d (near 0.1 m) | z | depth resolution (half ULP) |
| --- | --- | --- |
| 1 m | 0.1 | 37 nm |
| 1 km | 1e-4 | 36 µm |
| 10 km | 1e-5 | 0.46 mm |
| 1,000 km | 1e-7 | 3.6 cm |
| 384,000 km (moon) | 2.6e-10 | 20 m |

   Float32 holds `z` to 1e-38, so one range covers 0.1 m to ~1e36 m (calc).
- **Stars at infinity** project to `z = 0`, the clear value, and fail the GREATER test of rendering.md line 58. Draw the sky with GREATER_OR_EQUAL, or with depth test and writes off (spike decides).

**Logarithmic depth.**
- Exact log depth needs a `gl_FragDepth` write (vertex-only log interpolates wrongly), which disables early-Z and costs bandwidth. Outerra measured ~10% (GTX 460) and 8% (AMD 7850) slower on a high-coverage scene, nothing on a low-coverage one, and limits the write to coarsely tessellated objects [V] (URL in section 2).
- Conservative depth (`depth_less` / `depth_greater` in GLSL, `DepthLess` / `DepthGreater` in SPIR-V) restores early-Z only if the written depth moves one way. The Vulkan spec makes `DepthLess` early-test compatible only with GREATER or GREATER_OR_EQUAL; an inconsistent value is undefined [V excerpt] https://docs.vulkan.org/spec/latest/chapters/fragops.html , https://docs.vulkan.org/guide/latest/depth.html .
- Skip log depth (as large-worlds.md section 2).

**One range or several?** One range suffices (table above). Only non-depth limits justify a split: (a) clustered forward needs a finite exponential slice range: cap it (say 100 m to 20 km), shade farther surfaces otherwise; (b) atmosphere and planet at orbital distance need a compositing order; (c) shadow cascades. So rendering.md line 188 needs no split for precision.

## 4. Jolt

- **`JPH_DOUBLE_PRECISION`**: positions use `RVec3`, transforms `RMat44`; docs say "if all simulation takes place within roughly 5 km from the origin, floating point precision is accurate enough"; the double build is accurate thousands of km out; "make sure your base offset is not kilometers away from the collision result"; **the broadphase uses floats internally, so at very large distances its resolution drops to 1 m, which hurts performance but not accuracy** [V] https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md . Rouwe puts the double cost at 5-10% (Dec 2022), worthwhile only "if you have extremely large worlds" [V] https://github.com/jrouwe/JoltPhysics/issues/94 . A `JPH_VERSION_FEATURES` bit makes a mismatched build detectable [V] `Jolt/Core/Core.h`.
- **Space**: "keep objects in each PhysicsSystem close to the origin and with low velocities"; several `PhysicsSystem`s may run if they share no bodies or constraints [V] Architecture.md. Issue 94: one system per planet plus one for outer space [V].
- **No origin-shift API**: `BodyInterface` has per-body `SetPosition`, `SetPositionAndRotation`, `SetPositionAndRotationWhenChanged` and batch `RemoveBodies` / `AddBodiesPrepare` / `AddBodiesFinalize`; `BodyManager` has none [V] `Jolt/Physics/Body/BodyInterface.h`, `BodyManager.h`. One-at-a-time adds give "a really inefficient broadphase" until `OptimizeBroadPhase` or an `Update` rebuilds the tree [V]. No mass-shift measurement is published; per-body cost and the rebuild are [M], for the spike.
- **Shift options**: (A) `SetPosition` on every body with `DontActivate`, then `OptimizeBroadPhase`; (B) `RemoveBodies`, batch re-add; (C) new `PhysicsSystem` at the new origin, move dynamic bodies, rebuild static Surface Chunk bodies from the generator (`ISurface`); (D) double build, body-centred origin, no shift inside a Zone, accepting the 1 m broadphase quantisation.

## 5. Spike designs (proposed [M]; thresholds are starting values)

### Spike P: `spikes/m2-precision`

Build: (1) a headless sweep at the six distances, truth from `Int128` fixed point (2^-20 m) in a Sector, comparing absolute float, double-subtract-then-float and double-view-then-cast in pixels (1080p, 4K, 60°, object 0.1 m away); (2) a float32 reversed-Z swap simulation (separate and premultiplied matrices) at relative separation 1e-5 to 1e-8; (3) a Vulkan scene on D32_SFLOAT, reversed-Z, infinite far: a hand at 0.1 m, terrain at 1 km, a moon at 384,000 km, stars at infinity, two coplanar quads, and a camera orbiting 1 AU out in 1 mm steps. Variants: one range, two-layer split, `gl_FragDepth` log depth (to price early-Z).

Pass: double-subtract at most 0.01 px at every distance while absolute float fails from 10 km; zero swapped pairs at separation 1e-5 or more and under 1% at 1e-6; GPU jitter at most 0.05 px; stars pass with the chosen compare op; no artefact a split fixes. Reopen log depth only if early-Z cost is under 3%.

### Spike J: `spikes/m2-jolt-rebase`

Build: a console harness over BRUTAL's Jolt binding. Step 0: report double build and `OptimizeBroadPhase` exposure. Scene: 500 awake dynamic bodies, 200 static mesh Surface Chunk bodies, one `CharacterVirtual`, a resting stack. Run single, and double if available or buildable.

Measure (median and p99 over 100 runs, Release and AOT): ms to shift by A, B, C at 100, 500 and 2,000 bodies; the first step and next 10 after a shift; step cost single versus double at 500 bodies; resting-box drift and character stability at 10 km, 100 km and 6,400 km without a shift (D); allocations per shift.

Pass: A or B shifts 500 dynamic plus 200 static bodies in at most 1 ms (2 ms ceiling, against a 16.7 ms step); first step at most 2x median; bodies stay asleep; poses match to 1e-4 m after removing the offset; velocities unchanged; zero allocations. If A and B fail, use C. D passes only if drift stays under 1 mm over 10 s at 6,400 km and step cost is within 20% of single; else keep the 1 km rebase.

## Consequences for M2

**Recommendations**
1. Keep `long3` Sector plus `double3` frames, narrowing to float after the double subtraction. Reject int64 fixed point (range, section 1).
2. Keep reversed-Z, D32_SFLOAT, infinite far, near 0.1 m, one depth range. Skip log depth and the two-layer split; cap the clustered-forward range; add the sky rule (GREATER_OR_EQUAL or no test at `z = 0`).
3. Write the camera path as a pure function (double Universe Positions in, float offsets and matrices out) in a headless package, tested against the spike P oracle.
4. Check first if BRUTAL's Jolt is a double build; it gates option D and the build-mismatch check in physics.md line 105. Pick A, B, C or D from spike J before locking physics.md.
5. Assert that no absolute float position above 5 km reaches Jolt or the GPU.

**Design statements**
- Confirmed: rendering.md:16 and :58 (reversed-Z, D32_SFLOAT, infinite far, double camera offsets, rotation-only view); universe.md:32 and :36-41 (table recomputes; "sub-µm at 10,000 km" is ~2 nm); universe.md:56 (1 km rebase, inside Jolt's 5 km); physics.md:12 and :33 (`PhysicsSystem` per Zone); physics.md:101 (no shift API); large-worlds.md:70-78 (5-10%).
- Refined: rendering.md:58 "clear 0, GREATER" fails for stars and sky at `z = 0`; rendering.md:188 closes as no split; physics.md:33 ("O(bodies) is fine") is unmeasured and omits the broadphase rebuild.
- Answered: physics.md:119 (a double build lets Zones grow; broadphase drops to 1 m at distance, a performance cost [V]); physics.md:120 (shift versus rebuild static Surface Chunks) is A or B versus C.
- Contradicted: none.

**CI split**
- Headless PR suite: pixel-error oracle, depth swap simulation, frame-chain round trip, shift pose-invariance. Timing thresholds go in the Bench tool ([testing-and-ci.md](../design/testing-and-ci.md) line 17).
- Nightly `Gpu` on lavapipe (testing-and-ci.md line 80): reversed-Z readback, star depth rule, orbit jitter, coplanar quads ([M] lavapipe offers D32_SFLOAT readback). Early-Z and split timings need a real GPU, run by a person.
