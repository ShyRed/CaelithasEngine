# M4: bodies in motion, and the first structures

Status: **accepted**, runs beside the [Worlds phase](worlds.md) · The plan of milestone M4 in the [roadmap](../design/roadmap.md). Research: [index-m4.md](../research/index-m4.md), [index-humans.md](../research/index-humans.md). Design: [physics.md](../design/physics.md), [animation.md](../design/animation.md), [procedural.md](../design/procedural.md#creatures-vehicles-buildings). [M] marks measured numbers, [calc] reckoned ones, [A] judgement.

## Goal

**The world gets inhabitants and things somebody built.** So far everything is landscape. M4 brings what moves and what stands: Creatures and a person from Generators, the physics under them, and first structures, which come forward from M7.

**What the player sees at the end:** a wall across the meadow and a ruined tower; walkers of stone and a herd of deer; their own figure, which trees and rocks stop; a horse to ride. In the second half they ride to the river, take a boat, and fly a glider.

## Decisions of the maintainer

Decided on 2026-12-28: "yes with an exception for 2: nothing moves back", where "yes" stood for the recommendation in each row.

| # | Question | Decision |
| --- | --- | --- |
| 1 | When? | Now, beside the Worlds phase, in lanes of its own |
| 2 | What moves behind the end of Worlds for it? | **Nothing.** Craters, airless ground and cooking stay where they are; the price is time, spread over everything |
| 3 | What comes first? | A dry stone wall, and a walker made of stones |
| 4 | First animal, first person? | A deer, then a horse. A person in helm or hood; since 2026-12-30 with the human Generator's real body ([m4-person.md](m4-person.md)) |
| 5 | One milestone or two halves? | Two: living things first, then boat, glider, cart and weather |
| 6 | Bodies that fall limp? (2026-12-29) | "Yes, plan it": an optional building block after B8, as B11 |

## Where the code stood

Read at f8060c93:

- **Physics** was one type of plain data, `PhysicsDescription`; **Animation** and **Gameplay** were empty.
- **The sample's game had no entity,** and nothing carried state from a Tick to a Frame.
- **A rigid mesh that moves worked,** with motion vectors and shadows that redraw only its own patch.
- **Trees and rocks had colliders** that nothing met. The walker was a camera.
- **Rocks had no texture.** Only the terrain's shader was triplanar.

## The slices

Days are nominal [A]. **Look:** Ref needs a Reference Set, OK the maintainer's approval.

| # | Slice | Packages | Days | Needs | Look |
| --- | --- | --- | --- | --- | --- |
| B1 | A dry stone wall | Procedural, sample | 5 | spike 2 | Ref, OK |
| B2 | A walker of stones: the first entity, gait and foot IK | Core, Animation, Procedural, sample | 6 | spike 1 | OK |
| B3 | A body for the player: Jolt, character, colliders, mouse look | Physics, Universe, sample | 6 | spike 3; B1's colliders | OK |
| B4 | Bodies that bend: skinning, their motion and shadows | Rendering, Animation | 5 | B2, spike 4 | – |
| B5 | Red deer: the first animal Generator, coat without strands | Procedural, sample | 6 | B4, spike 5 | Ref, OK |
| B6 | [A herd](m4-herd.md), optional: grazing, keeping together, fleeing | Gameplay, Animation, sample | 8 | B5 | OK |
| B7 | A ruined tower: openings, mortar, stepped footing, trees kept away. In two parts: the [Generator for stone buildings](../design/structures.md#stone-buildings), whole or as ruins, then the [tower in the sample](../design/structures.md#in-the-sample) | Procedural, sample | 5 | B1 | Ref, OK |
| B8 | A person in hood or helm, a real Human; clips and blending; a camera behind them: [m4-person.md](m4-person.md) | several | 17 to 18 | B3, B4 | Ref, OK |
| B9 | Horse, Seat, riding: [m4-horse.md](m4-horse.md) | Procedural, Animation, Physics, sample | 16 | B5, B8, B12 | Ref, OK |
| B12 | [Swinging chains](m4-swinging-chains.md): tails, mane, cloak, banner | Animation, sample | 7 | B8's camera | Ref, OK |
| B11 | Bodies that [fall limp](../design/animation.md#bodies-that-fall-limp), and get up again: optional | Physics, Animation, sample | 5 | B5, B8 | OK |
| B10 | The second half: weather core and wind, Gameplay waves, the transparent pass and clear water, boat, glider, cart, [cut into pieces](m4-weather.md) | several | about 33 | B3, W6a | Ref, OK |

- **Two lanes:** structures (B1, B7) and bodies (the others). Each session merges by the loop of [nature-foundation-sessions.md](nature-foundation-sessions.md).
- **Torch and campfire** come beside B7 and before B8 (maintainer, 2026-12-28), in a lane of their own ([local-lights.md](local-lights.md)): light on ground and plants, its shadows, mist, Low's path. The flame is a Recipe of the general effect system, not of this lane. So B7 leaves a place for a campfire and is judged in its light too, and B8's figure has a place for the torch at its hand. L3 (the fire's shadows) and B4 both change `ViewPass.Shadows.cs`: their sessions agree who goes first.
- **A house to go into** stays in M7: it needs indoor light and level ground.
- **Files shared with Worlds,** one at a time: the sample's `DawnScene.cs` (B1, B2, B3); `Procedural/Grass` (B1, before W7b to W7d); `Procedural/Rocks` (B1, W5h); the Scatter (B7 and W7d, in one Version if they meet).

### B1. A dry stone wall

Built: [structures.md](../design/structures.md). The far wall is Detail Level 3 of the same layout, not a shell of its own, and colliders are a box about every metre. A `WallRecipe` (line, height, batter, stone size, ruin) and its Generator lay a field wall stone by stone: courses with crossed joints, through stones, a cope, a dark core, a gap and a tumbled end. Near, the stones are geometry; far off a shell made from the same layout stands for them. The wall follows the ground and reaches 0.3 m below it, and no ground is changed. Its line is found by a rule, on gentle ground clear of rocks and shrubs, so the Scatter's placement stays as it is and the wall moves with the home in W8b. Grass keeps off a strip. Colliders come with it, one per stretch. Measuring runs and Camera Stops can go without it. **Done when** the maintainer approves it at 2, 10 and 60 m at Low and High beside photographs. **Tests:** the [measured numbers](../research/structure-generators.md#dry-stone-field-wall) as properties over Seeds; a golden hash; triangles per level.

### B2. A walker of stones

The game hosts an Authority. Its Creatures reach the picture as a snapshot of movement state, blended between two Ticks; [ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)'s loopback Transport later carries the same rows. Animation gets its first code: skeleton, pose, a gait by distance walked, two-bone IK. A Recipe gives a walker 2, 4 or 6 legs and 12 to 20 stones from the rock Generator. Authority Ticks follow a recording's clock ([#238](https://github.com/ShyRed/CaelithasEngine/issues/238)). **Done when** the maintainer approves clips of each on a slope. **Tests:** a foot that stands doesn't slide, for each number of legs over Seeds; a golden hash of bones and gait; no allocation.

### B3. A body for the player

Built, in five parts: the headless [scene, ground and Character](../design/characters.md), what stands on the ground, the Scatter's trees and rocks, mouse look, and [the sample](../design/sample-player.md). One Jolt scene per Zone, a `MeshShape` for each Surface Chunk around a character from exact ground, and trunks, rocks and walls as static bodies. The character has a slope limit, steps, jump and slide, steps at 60 Hz on the client itself, and wades; in deep water it floats on top, as today. Tree and rock colliders exist before their meshes do (PC3). Mouse look, with settings for turning and field of view. The measuring walk keeps going through trees, or old and new numbers wouldn't compare. **Done when** the maintainer has walked with it at home, on another planet and around a small body. **Tests:** no stop or hop across Surface Chunks; a trunk stops; ground that isn't there yet drops nobody; Jolt's callbacks under NativeAOT.

## Spikes

Throwaway trials before code, never merged.

**1. Moving stones: cheap enough.** Walkers of 17 of our boulders each roamed 7 to 16 m before the player at the sample's `meadow`, as moved `MeshInstance`s, in windows of 8 s, two of each kind and three of the base within one launch [M]. GPU ms p50 / p95 and main thread p50:

| | Low, AMD integrated GPU, 1280 × 720 | High, RTX 5090, 1920 × 1080 |
| --- | --- | --- |
| None | 19.1 to 19.4 / 19.7 to 20.4, main 0.65 to 0.69 | 2.9 / 3.3, main 1.42 to 1.47 |
| 3 standing | 19.4 to 19.5 / 19.8 to 20.0, main 0.68 to 0.71 | 3.0 / 3.4, main 1.45 to 1.48 |
| 3 walking | 20.0 to 20.1 / 20.3 to 20.6, main 0.99 to 1.05 | 3.0 / 3.6 to 3.7, main 1.76 to 1.93 |
| 6 walking | 20.3 / 20.6 to 20.7, main 1.12 to 1.19 | 3.0 / 3.4 to 3.5, main 1.92 to 2.04 |

So motion costs, not the stones: about 0.7 ms on the integrated GPU for three and 1.0 for six, of which 0.5 and 0.6 are the shadow maps, redrawn where they move, and 0.3 to 0.5 ms of the main thread, the trial's own posing included. **Not measured:** the forest, where trees are redrawn with their shadows. The second High window with six had its GPU at another clock and is left out of the p50.

**2. The wall: yes.** Ten metres were built two ways and looked at from 2, 10 and 60 m in low sun, then stood in the sample's meadow.

| | Stones fitted into courses | Stones carved from Voronoi cells |
| --- | --- | --- |
| Reads as | A field wall, near and far | Crazy paving |
| Stones | 40 rocks of the unchanged rock Generator, scaled to fit 521 places | 501, each meshed on its own |
| Triangles, time for 10 m | 328,000, 0.7 s | 1,970,000, 5.6 s |

B1 takes the first. The Rock material's net of cracks, made for cliffs, spoils stones at arm's length, so B1 brings a calmer one.

**3. Characters over the seams of Surface Chunks: no catching.** A capsule walked with Jolt's `CharacterVirtual` over the home's real ground, flat, at 12 to 20 and at 26 to 36 degrees, and round a body of 1 km radius, at 1.4, 3 and 6 m/s, 12 ways each.

- **No stop** at any seam, 63 to 71 crossed in each run at home and 45 on the small body. Chunks as separate bodies do as well as one compound shape and as Jolt's extra edge removal, so B3 takes separate bodies.
- **At 6 m/s** 7 of 33,000 steps were in the air on the steep slope, and on the small body up to 16 hopped about 3 cm, nearly all away from seams.
- **The check itself** was proven with steps built in at the seams: 20 cm are flagged at every speed, 5 cm only at 6 m/s. So smaller hops than that may have been missed.
- **Cost** [M], on the desktop's processor: 5 to 7 µs a character and step, 0.6 ms for 100. The collision mesh of a Surface Chunk takes 3.0 ms and 125 KiB. Trunks and rocks weren't in it.

**4. Bodies that bend: cheap enough in the meadow; in the forest their shadows are dear.** Plain four-legged bodies on 18 bones, 5 to 40 m before the player, each with a new pose every Frame, bent by a compute pass (`posing`). At Low on the AMD integrated GPU, 1280 × 720, ms added over the same launch without bodies, p50, mean of three rounds of 8 s [M]:

| Bodies | GPU | of it posing / shadows / Views | Main thread |
| --- | --- | --- | --- |
| 20 / 100, meadow | 0.82 / 2.43 | 0.02 / 0.65 / 0.11 and 0.10 / 1.63 / 0.61 | 0.23 / 0.59 |
| 20 / 100, standing in the forest | 1.57 / 3.24 | 0.02 / 1.46 / 0.01 and 0.10 / 2.59 / 0.47 | 0.25 / 0.58 |
| 20 / 100, walking there | 1.60 / 3.26 | 0.04 / 1.44 / 0.01 and 0.14 / 2.61 / 0.42 | 0.27 / 0.62 |

- **Corrected on 2026-12-29:** the first numbers, 0.75 for 20 and 2.2 for 100 in the meadow (0.19 for one, 1.32 for 50), were of bodies that by mistake stood in one dense line and shared their shadow patches. These are spread as a herd is.
- **Room:** 100 bodies bring the meadow from 18.8 to 21.2 ms and the forest walk from 25.7 to 29.0, its p95 from 27.8 to 31.7. So 20 take half of what is left there: the aim is 0.9 ms. A hundred would take all of it, and are no goal in the forest at Low.
- **Why the forest:** what moves has its place in the shadow maps drawn anew, with every tree over it. From 20 bodies on all 16 patches a Frame may have are in use; they cover 16% of the nearest map, and 38% with 100.
- **A vertex** costs about 2.4 ns to bend. Most of these bodies bend only 390 [calc]; a hundred that each held 5,000 would take 1.2 ms.
- **High on the RTX 5090:** 0.10 for 20 and 0.23 for 100 at most, still of the line in the meadow.
- **The vertex shader** instead of compute was to be compared and wasn't: the trial's build lost the integrated GPU seven times. The compute way ran the same scenes without a loss.

**The losses, for whoever sees that address again** (AMD Windows driver 26.12.1, RDNA 2 integrated GPU; cause not found):

- **Reported** both times the driver said anything: an invalid read of 4,096 bytes at `0x00B000000000`, Frames 182 and 186, with TAA's resolve or sharpening, exposure and glare unfinished. The other five were in tests, which keep no such report.
- **Where:** the `meadow` at Low with 20 bodies, bent by compute and in the vertex shader, and five of eleven `MotionTests` scenes: a moving cube, a swaying tree, a walking body, a camera sliding along x and along y. All but one of those five have no bones.
- **The build:** a mix of an older main and a fourth vertex kind with its pipelines and buckets (24 for 18). Which of the two did it isn't known. This slice's build and a newer main ran those scenes clean.
- **Ruled out:** registers spilled to scratch memory in the pipelines of `ViewPass`, and a wrong address in the read of the last Frame's vertex, by the driver's machine code. GPU-assisted validation on the RTX 5090 found nothing in the `meadow`, but wasn't proven to catch such a read.
- **Not looked at:** the machine code of TAA, exposure and glare.

**5** comes before B5: whether plain volumes already read as a deer.

## Budgets

GPU ms a Frame [calc], right within a factor of three; assumptions in [skeletal-animation.md](../research/skeletal-animation.md#7-cost-for-this-engine) and [structure-generators.md](../research/structure-generators.md#7-cost-of-a-small-group). Characters count their vertices and shadows, not the trees drawn again where their shadows move.

| | Low, AMD integrated GPU, 720p from 50% | High, laptop RTX 3070, 1080p from 67% | Ultra, RTX 5090, 1440p |
| --- | --- | --- | --- |
| 1 / 20 / 100 characters | 0.1 / 1.4 / 4.0 | under 0.1 / 0.3 / 0.7 | under 0.1 / 0.2 / 0.4 |
| 100 m of wall and six small ruins | 2 to 5 | 1.3 | 0.6 |
| Processor, all workers, 1 / 20 / 100 | 0.05 / 0.6 / 1.4 | 0.03 / 0.3 / 0.7 | 0.02 / 0.2 / 0.6 |
| Memory of 1 / 20 / 100 bodies | 0.2 / 2 / 6 MB | 0.6 / 6 / 14 MB | 1.3 / 10 / 25 MB |
| **Room** | [14.5 in the meadow, 3.3 on the forest walk](nature-results-igpu-final.md) [M] | 5.2 for M4 to M7 | [3.6 for M4 to M7](../research/nature-ultra-budget.md) |

High and Ultra have room for a hundred characters and a hamlet. The integrated GPU has room in the meadow and hardly any in the forest, so Low gets a path of its own: shells for walls, few bodies that bend, still pictures beyond. No look is toned down for it.

## Risks

| Risk | Signal | Way out |
| --- | --- | --- |
| A body that moves leaves a ghost over grass, as TAA keeps the history of what was still ([known limit](../design/temporal-aa.md)) | Seen in a trial's stills; B2's clip | A mark for moved bodies in the resolve, before B4 |
| Moving shadows cost too much | Spike 1 (above) | Low: movers cast into the nearest map only |
| Characters catch on seams | They didn't (spike 3) | Several Surface Chunks in one compound shape |
| Skinning is too dear on the integrated GPU; no published number exists | It isn't (spike 4); in the forest the shadows of a herd are | [Still Maps](../design/still-maps.md) |
| The deer doesn't read as a deer | Spike 5, before B5: plain volumes beside photographs | Another animal |
| An Authority takes threads from the planets' generation | B2 measures the waits again | Another split of the workers |

## What the roadmap carried over to M4

Walking camera and PC3: B3. Contacts in the grass: B2. Motion of bodies that bend: B4. Anime's hulls for characters: B8. Wind, clear water: B10. The Time Warp's readout: B10. PC4: with W8c, which is its first half.
