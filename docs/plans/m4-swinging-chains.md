# B12: swinging chains, for hair, cloaks, tails and banners

Status: **accepted** on 2026-12-30; chains, the air at a place, the rope, linked chains, the banner, and a deer's tail and ears built ([swinging-chains.md](../design/swinging-chains.md)): part 1 is done. Part 2, the shapes to bump against and the [cloak](../design/cloaks.md), is built but for its measured cost · Slice B12 of [M4](m4-bodies-in-motion.md), needed by B9. [M] measured, [S] from a source's summary, [calc] reckoned, [A] judgement.

**At the end:** what hangs swings: a banner on the tower in the wind, the deer's tail and ears, the horse's mane, a cloak.

## Decisions of the maintainer (2026-12-30)

"Yes to all", on these recommendations:

- **A small first part before the horse:** banner, deer's tail and ears. Never before the person's trial, its camera and the feet of the gait.
- **The first cloak reaches to the knee.** To the calf it lies under whoever rides.
- **No real cloth now.** It is looked at again once a cloak on chains has been seen.

Changed while building part 1 (orchestrator, 2026-12-30):

- **The air follows the gusts over the grass,** not the trees' formula, as those are the only gusts that have a place.
- **The threads between chains come with the banner,** not with the cloak: four loose chains in one wind open like a curtain. Shapes to bump against stay with the cloak.

## The system

**A chain** is bones that hang one on another. Each lags behind what it hangs on, falls, takes the wind, is pulled back towards its place in the pose, and is pushed out of balls and capsules on the body. **Linked chains** are several side by side, with threads across from joint to joint that may slacken but not stretch, so a cloak stays one piece.

| Use | Made of | What it proves |
| --- | --- | --- |
| Rope, a lantern on a belt | One chain, a weight at its end | No Skeleton, no pull back |
| Banner on the tower | 4 chains of 6, fixed along the top | No body at all, wind alone |
| Deer's tail and ears | A chain of 3, and single bones | An animal, a strong pull back |
| Cloak | 5 chains of 5 | Linked chains that bump against legs and back |

Later: ponytail, beard, mane, a hood's tail, a long skirt. **What a game sets** is data (a `ChainPlan`): the bones by name (`BoneNames`), for each joint its pull back, drag, weight, how much air it takes and its radius; the shapes it bumps against, on bones; the bone its motion counts from; whether the chains are linked (`IsLinked`). Optional: no Feature, nothing in `UseGameDefaults()`, and who makes none pays nothing.

## Where it runs

- **In `CaelithasEngine.Animation`,** headless, once a Frame on the client. It is look: no Tick, no Gameplay and no network reads it.
- **Order:** gait, then [Pose Layers](../design/animation.md), then the feet, then chains, then bending on the GPU. With a Skeleton it changes the `Pose`; without one it gives bones of its own to `MeshInstance.SetPose` ([posed-meshes.md](../design/posed-meshes.md)).
- **Fixed steps of 1/120 s;** what is drawn lies between the last two. Many small steps hold a chain together better than many passes in few (Macklin 2019 [S]). VRM's reference method scales the pull by a Frame's time but not the momentum, so its hair swings differently at 30 and at 240 Frames a second. Ours may not.

| Case | What happens |
| --- | --- |
| A long Frame | At most 8 steps, the rest is dropped; what it hangs on moves along evenly in between |
| Paused | No time, no step |
| More than 2 m or a quarter turn in one step | It goes along stiffly, as it was |
| A small planet | The game gives the pull at the body's place each Frame |
| Far from the origin | Places count from the body's own (`Pose.Origin`), in single precision; its way since the last step in double |
| A ship under way | It swings against the ship. A hard turn is felt only if the game adds it to the pull |

- **Allocation-free** once made, one owner thread.
- **Near VRM:** `VRMC_springBone`'s stiffness, gravity, drag, radius, collider groups and centre each have a place in the plan's data, so a reader for VRM characters may fill it later. Write it from the description; the licence of its text is unclear ([research](../research/humanoid-rig-standards.md)).

## Wind

Today `Renderer.Wind` is one direction, speed and gusts for the whole picture, and only the foliage shader works out the gusts (its twin on the processor: `FoliageWind`). So the first part brings the air at a place (`Renderer.WindAt`), or the banner blows against the grass. It follows the gusts that travel over the grass, not the trees': those have a phase drawn by lot for each tree and know no place. Linked chains take air by how squarely they face it, and flutter by our noise. M4's weather core later gives `IAtmosphere.Wind(position, altitude, time)`, handed in the same way.

## Parts

| # | What | You see | Tests | Days [A] | When |
| --- | --- | --- | --- | --- | --- |
| 1 | Chains, the air at a place; rope, banner, deer's tail and ears | The banner blows with the grass; the deer's tail swings | A rope of 1 m swings once in 1.67 s [calc], within 5%, at 30, 60 and 240 Frames a second; pause, teleport, long Frame; never longer than it is; no allocation | 2.5 | After the person's camera is on main; the deer's half once its skin is |
| 2 | Linked chains, shapes to bump against, the cloak | The player from behind in a cloak: walk, run, turn, stop, in wind, beside photographs | No point inside a leg in any pose of the gait. Threads stretch by 5% at most, but for a moment where a shape pushes them ([limit](../design/swinging-chains.md#known-limits)) | 2.5 | With B9 |
| 3 | Mane and tail | The horse | The same, on its Skeleton | 1 | With B9 |
| 4 | Fewer steps by distance, Low's path | A clip at Low and High | Nothing snaps where it changes; cost on both GPUs | 1 | With B6 or after 2 |

**To start part 1:** read `PoseLayers` for how a pose is changed after the gait, `GaitDriver.Advance` for what a Frame hands over, `PosedShape` and `MotionTests` for a mesh that bends without a Skeleton, `HomeTower` for the banner's place. A swaying banner needs photographs first ([Reference Sets](../research/README.md#reference-sets)); ask the maintainer for them. Glossary: Chain, Linked Chains, Chain Plan. The cloth's mesh is a Sheet of the shape tools. A design document of its own, `swinging-chains.md`.

## Cost

A joint takes 0.06 to 0.11 µs a step without shapes to bump against ([measured](../design/swinging-chains.md#cost)); with five of them about 0.1 µs was assumed [A]: measure again in part 2. At 30 Frames a second a cloak with a hood's tail (30 joints) then takes 0.01 ms, and 20 of them 0.24; a deer's ears and tail 0.002 [calc].

**The dear part is the shadow:** what moves has its shadow drawn anew. One moving body cost 0.19 ms at Low on the AMD integrated GPU [M], and a banner in the wind never rests.

Full up to 10 m, half the steps to 25 m, stiff beyond, eased over 0.3 s; at Low half of these distances, and a banner's shadow stays still [A]. A person with a cloak has 73 bones, so `Skeleton.MaxBones` is 128, not 64 any more.

## What it can't do

Folds other than modelled ones, cloth on cloth, a cloak one sits or treads on, bumping against walls and ground, twisting. **Real cloth** would be a net of 1,000 to 3,000 points on the GPU that doesn't pass through itself, with its own shadows and motion and these chains as its fallback: weeks of work, not planned.

**Risks:** a cloak that sticks to the legs in a run (more shapes, or thighs that push it early); jitter between two shapes (fewer, larger ones); it looks like ropes (more chains across).

## Sources

[VRMC_springBone 1.0](https://github.com/vrm-c/vrm-specification/blob/master/specification/VRMC_springBone-1.0/README.md) and [Godot's SpringBoneSimulator3D](https://docs.godotengine.org/en/stable/classes/class_springbonesimulator3d.html), both read; [Unreal's AnimDynamics](https://dev.epicgames.com/documentation/en-us/unreal-engine/animation-blueprint-animdynamics-in-unreal-engine) [S]; [Macklin and others, Small Steps in Physics Simulation](https://mmacklin.com/smallsteps.pdf) [S].
