# A character on a planet: Jolt, collision ground, walking numbers

Date: 2026-12-27. Question: what does M4 need to put a character on a generated **Orbital Body** of real size: the physics library, the controller, the ground to collide with, human movement numbers, water and a third-person camera?

Tags: [V] read at the source this session, through a fetch tool's extraction; [S] a secondary source or a search summary; [M] from memory; [C] calculated; [A] our assumption.

See: [physics.md](../design/physics.md), [jolt-rebasing.md](jolt-rebasing.md), [ADR 0015](../adr/0015-jolt-without-a-physics-seam.md), [exact-ground.md](../design/exact-ground.md), [terrain-detail.md](../design/terrain-detail.md), capsule sizes in [hitboxes-and-body-shape.md](hitboxes-and-body-shape.md).

## Answer in short

- **Stay with Jolt through `Ahwoo.BRUTAL.Jolt`.** The fallback is JoltPhysicsSharp, the same engine under another binding. BepuPhysics v2 is not a better fit.
- **Use `CharacterVirtual` with `ExtendedUpdate`,** up set each step, one owner thread per **Zone**. Nobody publishes its cost per character, so measure it first.
- **Collide with a `MeshShape` per Surface Chunk** at one fixed level (the contact level), from exact ground only, with the drawn diagonal. Not a `HeightFieldShape`.
- **Treat triangle and chunk seams as the main risk,** and spike them before the controller's feel.
- **Take speeds from measured human data,** and scale gait changes and jumps with gravity.
- **Keep swimming and wading in our own velocity code.** A `CharacterVirtual` is not a Jolt body.
- **Camera: a sphere cast on an arm.** Leaves fade; only solid things push it.

## C# physics libraries

| | BRUTAL's Jolt (in use) | [JoltPhysicsSharp](https://github.com/amerkoleci/JoltPhysicsSharp) | [BepuPhysics v2][bepu] |
| --- | --- | --- | --- |
| Licence | Jolt is [MIT](https://github.com/jrouwe/JoltPhysics/blob/master/LICENSE) [V] | MIT [V] | Apache-2.0 [V] |
| Upkeep | Follows the BRUTAL train; 2026.10.4 names Jolt 5.6.0's commit in its API docs [V] | [2.30.0](https://www.nuget.org/packages/JoltPhysicsSharp), 2026-11-29; .NET 10 and 11 [V] | Stable [2.4.0 is from 2022-02](https://www.nuget.org/packages/BepuPhysics); 2.5.0-beta.33 from 2026-10-11 [V] |
| NativeAOT | Proven, with the `Managed*` callback trap ([physics.md](../design/physics.md#gotchas-we-design-around)) | [`LibraryImport` and function pointers](https://github.com/amerkoleci/JoltPhysicsSharp/blob/main/src/JoltPhysicsSharp/JoltApi.cs) [V]; not tried [A] | Pure C#; its [Q&A names NativeAOT][bepu-qa] in passing [V] |
| Double precision | No ([spike](../plans/m2-slices.md#1b-spike-jolt-rebasing)) | Yes, a `joltc_double` library [V] | None that we know of [M] |
| Across machines | Not deterministic | Depends on the build [A] | [Not guaranteed][bepu-qa] [V] |
| Character | `CharacterVirtual`, `Character` | Same | [A demo][bepu], not a library feature [V] |

Jolt releases ([dates](https://github.com/jrouwe/JoltPhysics/releases), [notes](https://github.com/jrouwe/JoltPhysics/blob/master/Docs/ReleaseNotes.md)) [V]: 5.6 (2026-07) and 5.7 (2026-11, latest) fixed `CharacterVirtual` faults on steep slopes, along low walls, with padding and on top of another character. More fixes are unreleased (ground impulses, NaN velocities, flat height fields).

**Staying is sound** [A]: free licence, active upstream, and another binding would not change the behaviour. Log the binding's Jolt version at start, so we know which fixes we have.

## Determinism and precision

- One binary repeats its results, given the same calls in the same order. `CROSS_PLATFORM_DETERMINISTIC` extends that across OSes and CPUs for [about 8 % speed][jolt-doc] [V]. Broad-phase query order and listener callbacks stay unordered [V].
- An **Authority** that corrects its clients does not need cross-machine bits. It needs small errors and a client that replays inputs ([physics.md](../design/physics.md#prediction-and-fixed-step)). Lockstep would need them.
- `CharacterVirtual` is [not part of `PhysicsSystem::SaveState`][cv-h] [V]. Prediction must save and restore its state itself.
- Single precision is enough inside a Zone.

## Character controller

| | `Character` | `CharacterVirtual` |
| --- | --- | --- |
| What it is | A rigid body that only translates; `PostSimulation` after each update | Not a body; moves only when updated, by collision queries |
| Seen by other bodies | Yes | Only with an inner body (`mInnerBodyShape`) |
| Stairs, stick to floor | No [M] | `ExtendedUpdate` |

From [Jolt's docs][jolt-doc] [V] unless tagged.

Defaults ([header][cv-h], [base](https://github.com/jrouwe/JoltPhysics/blob/master/Jolt/Physics/Character/CharacterBase.h)) [V]:

| Setting | Default |
| --- | --- |
| Max slope angle | 50° |
| Step up, stick-to-floor step down | 0.4 m, 0.5 m |
| Padding, predictive contact distance | 0.02 m, 0.1 m |
| Mass, push strength | 70 kg, 100 N |
| Enhanced internal edge removal | off; dearer, smoother over meshes |

- **Up** is a property of the character, set each step. The step-down and step-up vectors are vectors too, so they must turn with it [C].
- **Heading** on a sphere: keep it as a tangent vector and re-project it on the new up each step, not as a yaw against a fixed north [A].
- **Threads:** separate characters [can update concurrently][jolt-doc] [V]. The shipped character-against-character check is brute force and [not thread safe][cv-h] [V]. So: one Zone's characters on its owner thread, in a fixed order.
- **Cost:** no published time per character was found. Budget by measuring 1, 10 and 100 on chunk meshes. Far or idle creatures may need a cheaper mover that only samples `ISurface` [A].
- **Rays** miss a `CharacterVirtual` unless it has an inner body [V]. Hit tests and sensors need one.

## How others walk on planets

Unreal takes a [per-character gravity direction](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/UCharacterMovementComponent/SetGravityDirection) that the game keeps in step on client and server [V]. Godot's [`up_direction`](https://docs.godotengine.org/en/stable/classes/class_characterbody3d.html) decides what counts as floor [V]. Kerbal Space Program [moves the physics origin with the active craft](https://wiki.kerbalspaceprogram.com/wiki/Kraken_Drive), and Star Citizen uses [local physics grids](https://starcitizen.tools/Star_Engine) [S]. Zones already give us such local frames.

## Ground for collision

| Option | For | Against |
| --- | --- | --- |
| Sample `ISurface` height and normal, no Jolt mesh | Nothing to build or stream; pure; the Walking Camera does a form of it | No trunks, rocks, walls, vehicles or stairs; we would write our own sweep, slide and step |
| `HeightFieldShape` | [Smaller in memory](https://github.com/jrouwe/JoltPhysics/discussions/523), mainly from about 256² samples; its author expects little gain at 65² and no large speed gap [V] | Needs a regular square grid; a cube-sphere chunk under radial heights is not one [C]. Resampling would part collision from drawing |
| `MeshShape` | Takes the chunk's own points; statics shift well ([spike](jolt-rebasing.md#2-spike-j-spikesm2-jolt-rebase-run-2026-12-12-slice-1b)) | More memory; build time |

**Recommendation: `MeshShape`,** from the points the terrain draws, split on the same diagonal as [`ISurface.LevelError`](../../src/CaelithasEngine.Universe/Surfaces/ISurface.cs) describes.

At the contact level (17) on a body of 6,000 km radius, a chunk is 72 m wide with 1.12 m between points and 8,192 triangles [C]. Building one takes about 2 ms: the spike rebuilt 200 meshes of 512 triangles in 23 ms [C], scaled by triangles [A]. Its memory was not found.

Rules that follow:

- Build shapes on workers and add them on the Zone's owner thread [A].
- The level is fixed per body, never chosen by **Graphics Quality**.
- A Surface that [`IsForLookingOnly`](../design/exact-ground.md#what-is-drawn-meanwhile) gets no collision. A character waits until its chunks are exact and built.

**Seams.**

- A ghost collision is [a hit on an inner edge][jolt-doc] that returns a wrong normal. Jolt marks edges flatter than 5° as inactive by default [V].
- Its runtime edge removal works only for edges [shared inside one shape][jolt-doc] [V]. A chunk border is an edge between two bodies.
- A height field's [outer edges stay active](https://github.com/jrouwe/JoltPhysics/blob/master/Jolt/Physics/Collision/Shape/HeightFieldShape.cpp) [V]. A mesh border, with one triangle on the edge, is likely the same [A].
- Remedies to try, in order: see whether a walking capsule notices at all; `mEnhancedInternalEdgeRemoval` on the character; the chunks around a character as one body with a `StaticCompoundShape`, which Jolt's docs [name for this case][jolt-doc] [V]. That body is made anew whenever a chunk comes or goes, at a cost to measure.
- Jolt's removal needs whole shared edges: where a small triangle meets the middle of a larger one's edge, ghosts stay [V]. One fixed level per body avoids that.

**First walker:** `MeshShape` chunks around the character, with `ISurface.Sample` as a floor under it, so a missing chunk never drops anybody [A]. **With trees and rocks:** Gameplay colliders (PC3 in the [roadmap](../design/roadmap.md)) as static bodies. **Later:** sample-only movers for far creatures.

## Walking numbers

Tobler's function gives hiking speed in km/h as `6·exp(−3.5·|S + 0.05|)`, with S the rise over run ([source](https://en.wikipedia.org/wiki/Tobler%27s_hiking_function)) [V].

| Slope | 0° | 10° | 20° | 30° |
| --- | --- | --- | --- | --- |
| Uphill, m/s | 1.40 | 0.76 | 0.39 | 0.19 |
| Downhill, m/s | 1.40 | 1.07 | 0.56 | 0.26 |

[C] from that formula. A game may scale the curve and keep its shape.

| Quantity | Measured | Starting target [A] |
| --- | --- | --- |
| Walk | [Adult group means 0.94 to 1.43 m/s](https://pubmed.ncbi.nlm.nih.gov/21820535/) [V] | 1.4 m/s, slope curve above |
| Walk to run | [About 2.0 m/s](https://en.wikipedia.org/wiki/Transition_from_walking_to_running), Froude `v²/(gL)` ≈ 0.5 [V] | Gait by Froude number |
| Run, sprint | 3 to 4, 6 to 8 m/s [M] | 3.5, 6 m/s |
| Energy on slopes | [Walking cheapest at −10 %](https://pubmed.ncbi.nlm.nih.gov/12183501/); 1.64 J/kg/m level, 17.3 at +45 % [S] | For stamina, if a game has it |
| Step without jumping | Stair risers [at most 178 mm](https://datadrivenaec.com/insights/stair-design-requirements-ibc) in the IBC [S] | 0.4 m (Jolt's default); slower above 0.2 m |
| Standing jump, rise of the body | [About 0.2 to 0.55 m](https://metraperformance.com/norms), by age, sex and method [S] | 0.4 m, 2.8 m/s take-off [C] |
| Walkable slope | No study found | Full control to 35°, slow to 45° |
| Slide | Loose scree rests at [30 to 37°](https://en.wikipedia.org/wiki/Angle_of_repose) [S] | Slide above 45°; earlier on scree or ice by material |

Under other gravity [C], with a 0.9 m leg, walking turns to running at 2.1 m/s at 9.81 m/s², 1.3 at 3.7 and 0.85 at 1.62. A 2.8 m/s take-off jumps 0.4, 1.1 and 2.4 m. The Froude rule [holds in reduced gravity on a treadmill rig](https://journals.biologists.com/jeb/article/200/4/821/7425/Effect-of-Reduced-Gravity-on-The-Preferred-Walk) [V]; in real lunar gravity people switched [later, near 1.4 m/s](https://journals.biologists.com/jeb/article/217/18/3200/12423/The-preferred-walk-to-run-transition-speed-in) [S].

## Water

| Depth over the feet | Behaviour [A] | Evidence |
| --- | --- | --- |
| under 0.2 m | Walk, splashes | |
| 0.2 to 0.9 m | Wade, slower with depth | Pace [about halved by 0.5 m][wading] in one lab study [S] |
| 0.9 to 1.3 m | Slow wade, no jump | |
| over 1.3 m | Swim | Chest height of an adult [A] |

- **Current:** Australian flood classes call water [unsafe for children and the old past depth × speed 0.6 m²/s](https://knowledge.aidr.org.au/media/1891/guideline-7-3-technical-flood-risk-management.pdf) [S]. Use depth × flow speed to push and topple.
- **Swim speed:** about 2.1 m/s for elite sprinters [S]. Target 1 m/s at ease, 1.5 sprinting [A].
- **Buoyancy:** a body is [near 985 kg/m³](https://veillette.github.io/physics-book/contents/ch11ArchimedesPrinciple.html), so it barely floats in fresh water [S].

A swimming character needs the water height (`ISurface.SampleLiquid` plus the Gameplay wave sum, as for boats), a submerged fraction of its capsule, buoyancy, drag and flow in its velocity, and a swim state with hysteresis that switches off stick-to-floor and stair steps [A].

## Third-person camera

- **Arm with a probe.** A [sphere swept from the character to the camera](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Runtime/Engine/USpringArmComponent) pulls it in, with optional position and rotation lag [V].
- **Known failures** are listed in [Nesky's GDC 2014 talk](https://gdcvault.com/play/1020460/50-Camera) (talk page [V]): the near plane cutting the character, thin posts, obstacles snapping the camera, fighting forces [S].
- **Here** [A]: pull in fast and ease out slowly; probe only trunks, rocks, ground and structures; dither away leaves and grass near the lens; keep the camera above `ISurface.Sample`; smooth the radial up so steps don't roll the view. It runs per **Frame** on the client and never affects the **Tick**.

## Open, for a spike

- A capsule over chunk seams and triangle edges at walk and run speed, on flat, convex and steep ground: stops, hops, wrong ground state.
- `CharacterVirtual` cost for 1, 10 and 100 characters, with and without an inner body.
- `MeshShape` build time and bytes (`Shape::GetStats`), and the chunks needed around each character.
- Up turning on a body of 1 to 10 km radius: step vectors, camera, heading.
- Through the binding under NativeAOT: `CharacterVirtual` state save and restore, and `CharacterContactListener`.

## Not found

- Times per `CharacterVirtual`; memory and build times of `MeshShape` against `HeightFieldShape`.
- How Jolt classifies a mesh's border edges, or a fix for seams between chunk bodies.
- A primary source for how Outer Wilds moves its player.
- A measured steepest walkable slope, or the step height above which people use their hands.
- The Minetti and wading papers: their pages did not open.

[jolt-doc]: https://jrouwe.github.io/JoltPhysics/
[cv-h]: https://github.com/jrouwe/JoltPhysics/blob/master/Jolt/Physics/Character/CharacterVirtual.h
[bepu]: https://github.com/bepu/bepuphysics2
[bepu-qa]: https://github.com/bepu/bepuphysics2/blob/master/Documentation/QuestionsAndAnswers.md
[wading]: https://www.sciencedirect.com/science/article/abs/pii/S2212420921001588
