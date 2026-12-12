# Jolt rebasing research (M2 slice 1b)

Date: 2026-12-12. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory or proposed, re-verify; [V spike] measured by the slice 1b spike.

Split out of [precision-and-rebasing.md](precision-and-rebasing.md), whose sections 1 and 2 give the float error budget this builds on. Decisions are in [physics.md](../design/physics.md#scenes-zones-and-rebasing); the result note is in [m2-slices.md](../plans/m2-slices.md#1b-spike-jolt-rebasing).

## 1. Jolt

- **`JPH_DOUBLE_PRECISION`**: positions use `RVec3`, transforms `RMat44`; docs say "if all simulation takes place within roughly 5 km from the origin, floating point precision is accurate enough"; the double build is accurate thousands of km out; "make sure your base offset is not kilometers away from the collision result"; **the broadphase uses floats internally, so at very large distances its resolution drops to 1 m, which hurts performance but not accuracy** [V] https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md . Rouwe puts the double cost at 5-10% (Dec 2022), worthwhile only "if you have extremely large worlds" [V] https://github.com/jrouwe/JoltPhysics/issues/94 . A `JPH_VERSION_FEATURES` bit makes a mismatched build detectable [V] `Jolt/Core/Core.h`.
- **Space**: "keep objects in each PhysicsSystem close to the origin and with low velocities"; several `PhysicsSystem`s may run if they share no bodies or constraints [V] Architecture.md. Issue 94: one system per planet plus one for outer space [V].
- **No origin-shift API**: `BodyInterface` has per-body `SetPosition`, `SetPositionAndRotation`, `SetPositionAndRotationWhenChanged` and batch `RemoveBodies` / `AddBodiesPrepare` / `AddBodiesFinalize`; `BodyManager` has none [V] `Jolt/Physics/Body/BodyInterface.h`, `BodyManager.h`. One-at-a-time adds give "a really inefficient broadphase" until `OptimizeBroadPhase` or an `Update` rebuilds the tree [V]. No mass-shift measurement is published; per-body cost and the rebuild are [M], for the spike.
- **Shift options**: (A) `SetPosition` on every body with `DontActivate`, then `OptimizeBroadPhase`; (B) `RemoveBodies`, batch re-add; (C) new `PhysicsSystem` at the new origin, move dynamic bodies, rebuild static Surface Chunk bodies from the generator (`ISurface`); (D) double build, body-centred origin, no shift inside a Zone, accepting the 1 m broadphase quantisation.
- **Broadphase after a mass move**: a moved body only enlarges its quad-tree ancestors and marks the tree dirty; each `Update` rebuilds one dirty tree, round-robin over layers [V] `Jolt/Physics/Collision/BroadPhase/QuadTree.cpp`, `BroadPhaseQuadTree.cpp`. `OptimizeBroadPhase` rebuilds every layer; call it once after a mass change, never per frame or during body changes [V] same; [S] https://github.com/jrouwe/JoltPhysics/discussions/139 .
- **`SetPosition`** locks the body, notifies the broadphase, and wakes it only with `Activate` [V] `Jolt/Physics/Body/BodyInterface.cpp`, https://github.com/jrouwe/JoltPhysics/discussions/1846 .
- **Rebasing**: no guidance beyond double precision or several `PhysicsSystem`s [V] issue 94, [S] https://github.com/jrouwe/JoltPhysics/discussions/1638 ; no published mass-move timing [V].
- **`JPH_CROSS_PLATFORM_DETERMINISTIC`**: same results across OSes and CPUs; about 8% slower; no FMA [V] Architecture.md. Without it one binary is still deterministic [V] Docs/ReleaseNotes.md (v5.7.0).

## 2. Spike J: `spikes/m2-jolt-rebase` (run 2026-12-12, slice 1b)

Design: 500 dynamic bodies (100 in sleeping stacks, 400 kept awake) on 200 static mesh Surface Chunks (512 triangles, vertices relative to the chunk origin); also 100 and 2,000. 100 shifts of about 1 km per option. Pass: A or B at most 1 ms, first step at most 2x median, poses to 1e-4 m, state kept, no allocations.

Result (Windows, Ryzen 7 9800X3D, NativeAOT, Jolt single-threaded). Linux and Windows CI runners gave the same verdicts at up to 1.8x the times. With a thread pool, A's first step fell to 1.4-1.5x, but its queries stayed slow:

| 500 + 200 bodies | Shift median | First step / median | Managed bytes | Queries right after |
| --- | --- | --- | --- | --- |
| A `SetPosition` | 0.09 ms | 2.19x (fail) | 0 | 9.8x slower |
| A + `OptimizeBroadPhase` | 0.15 ms | 1.21x | 0 | 1.0x |
| B remove, re-add | 0.17 ms | 1.30x | 160 | 1.5x |
| C new system, shapes kept | 0.59 ms | 2.17x | (harness) | 1.2x |
| C new system, shapes rebuilt | 23 ms | 2.55x | (harness) | 1.2x |

- Every option kept rotations, velocities and sleep states exactly; the pose error was 0.068 mm, the float rounding of the new coordinate (half an ULP under 2,048 m; 0.12 mm per axis from 2,048 to 4,096 m) [V spike].
- A's bloated tree survives one step (queries still 7x slower) and is rebuilt after about 10; at 2,000 bodies A's first step is 3.2x. A + optimize costs 0.70 ms at 2,200 bodies, so O(bodies) holds once the broadphase is counted [V spike].
- D is impossible: the binding takes `float3` positions and ships one build. Without a shift (stacks, a 1 m/s glider and a 0.05 m/s creeper, 10 s): 1 to 3 km lose 0.34% and 2.5%; 5 km 12% on the creeper; 10 km 17%; at 100 km a stack fell; at 6,400 km nothing moves [V spike].

## 3. Consequences for M2

- Rebase a Zone with `SetPosition(…, DontActivate)` on every body, static Surface Chunks included, then one `OptimizeBroadPhase`, between steps on the owner thread ([physics.md](../design/physics.md#scenes-zones-and-rebasing)).
- Keep the 1 km rebase and the 2 km core + 1 km margin ([universe-frames.md](../design/universe-frames.md#zones)); single precision gives no reason to grow Zones.
- Check the build on start: `Jolt.VerifyJoltVersionID`, and a configuration string that starts with "Single precision".
- Test rebase invariance to half an ULP of the new coordinate; time shifts in the Bench tool, not in PR tests.
