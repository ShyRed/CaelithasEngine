# B8: a person, clips and blending, a camera behind them

Status: **accepted** on 2026-12-30, begun · Slice B8 of [M4](m4-bodies-in-motion.md). Design: [humans.md](../design/humans.md), [animation.md](../design/animation.md). Research: [human-movement-and-dress.md](../research/human-movement-and-dress.md). [M] measured, [calc] reckoned, [A] judgement.

**At the end:** the player sees themselves from behind: a traveller in tunic and hood who stands, walks, runs, turns, stops, leaps, falls and wades, with a burning torch in the hand. A guard in a helm stands by the tower. One key goes back to the eyes.

## Decisions of the maintainer (2026-12-30)

"Yes to all, start with the real human", on these recommendations:

| Question | Decision |
| --- | --- |
| A plain body of our own first, or the real human? | The real one: the first stage of [ADR 0026](../adr/0026-human-generator.md)'s Generator. MakeHuman's free data is the base of all our Humans, and [ADR 0027](../adr/0027-human-content-rule.md) holds |
| Clips from outside? | Quaternius' Universal Animation Library, Standard (CC0): about 10 of its 43 |
| What does one see from the front? | The player: a scarf over mouth and nose, real eyes above it. The guard: a closed helm |
| Photographs? | Yes, 12 |

Said and not objected to: the game starts behind the person, and a long cloak comes with the horse (B9), whose mane has to swing too.

**Why not a plain body first:** about 11 of its 13 days are needed either way. But its body would be thrown away and the clothes fitted twice, about 20 days in all against 17 to 18 [A].

## The systems, and unlike uses

| System | In the sample | Unlike use |
| --- | --- | --- |
| The human Generator and its Garments | Traveller, guard | A scarecrow: tunic and hood on two sticks, never posed |
| Clips, blending, layers with masks | The torch arm over a run | A Stone Walker that carries a torch |
| Gaits by speed, for any number of legs | The player's run | The herd that flees (B6) |
| A camera that follows | Behind the player | A boat, a glider |

## Movement

**One clock:** the gait says when a foot lands and where it stands. A clip is played by that stride, not by time, and gives hips, back, shoulders and arms. The feet are set last, on the real ground. So nothing slides at any speed, slope or gravity, and without a clip the gait does it alone.

| | By our code | From the clip set |
| --- | --- | --- |
| Stand, walk | Legs, shifting of the weight | Upper body |
| Run | A second gait: a foot down 34% of the stride, 0.11 s in the air at each step | Upper body |
| Turn, stop, sideways, back | All | – |
| Leap, fall, land | Legs drawn up, knees give by the landing's speed | Take-off, air, landing |
| Wade | Shorter stride, knees higher, arms up from the waist on | – |
| Swim | Upright | Two clips |
| Torch | One pose of the arm, over any movement | Standing |

## Parts

| # | What | Days [A] | Waits for |
| --- | --- | --- | --- |
| 1 | **The camera:** a ball cast in `PhysicsScene`, a Follow Camera, settings. Off in the sample until the person is there | 2 | – |
| 2 | **Trial, thrown away:** MakeHuman's body on our bones, walking, in a rough hood, beside photographs. The maintainer decides whether it stands. If not: a plain body of our own | 1 | The files |
| 3 | **Clips, blending, layers,** bones by name; clips written in code | 1.5 | – |
| 4 | **Gaits** that run, go sideways, leap, land, wade; feet set on top of any pose | 2.5 | The gait's lifting rule and the rolling foot (B5) |
| 5 | **The base data:** import, licence check, packed Asset | 1.5 | 2 |
| 6 | **The human Generator:** sliders, Skeleton, Bone Weights, Detail Levels, head, eyes, hands | 3 | 5 |
| 7 | **Garments:** traveller, guard, scarecrow; a sheet beside photographs. Anime's closed outlines, which M4 promised for figures | 3.5 | 6, the shape tools' Profiles |
| 8 | **The clip set:** glTF movements in Cook, fitted to our bones | 1.5 | 3 |
| 9 | **In the sample:** the traveller as the player, the torch in the hand, the guard, Low's path | 1 | all |

**Order since the trial (2026-12-30):** the body (parts 5 and 6, with tight clothes), the tunic, hood and cape, the torch in the hand, walking downhill, then the rest.

**17 to 18 days,** 15 to 23 possible. Uncertain: shoulders and armpits on 48 bones, clothes there, a face at coarse levels.

## The guard (2026-12-31)

| Piece | System | In the sample | Unlike use |
| --- | --- | --- | --- |
| Helm | `HelmRecipe` ([helms.md](../design/helms.md)), a mesh of its own on the head's bone | Closed, of steel, on the guard | A black iron hat with an open face, on the bench by the fire |
| Under it | `HumanLook.Helm`: what lies inside isn't built | No head | Under a hat the face stays |
| Standing | `RestPlan` with a breath and a weight ([standing.md](../design/standing.md)) | Breathes, shifts the weight, looks round and at the player from 7 m on | A restless small person, a Stone Walker (tests) |
| Clothes | Garments with other colours, a collar of the game's own | Red wool, quilted linen, leather | – |
| Spear | `StaffRecipe` ([staffs.md](../design/staffs.md)), a mesh of its own that stands on the ground; the hand keeps to it by `Reach` | A foot soldier's of the 15th century, in the right hand | A winged spear, a glaive, a paddle, a crooked stick (tests) |
| Place | `HomeGuard`, `--guard` | Beside the tower's door, off the way to the fire | – |

The ground there slopes by 17%, and nowhere near is it level. The gait puts the feet on it, and standing keeps them there.

## Budget

| | Low, AMD integrated GPU | High and Ultra |
| --- | --- | --- |
| Triangles near | 8,000 | 20,000 |
| GPU | 0.2 to 0.3 ms [calc]; a plain body took 0.19 [M] | Under 0.15 ms on the RTX 5090 [calc]; a plain body 0.08 [M] |
| Memory a person, cloth for all | 0.8 and 4 MB [calc] | 2.3 and 16 MB [calc] |

The outline, clothes and movement are the same everywhere. A second player in the same picture costs the same again on the GPU, and 1.2 MB in the same clothes.

## Risks

| Risk | Seen | Way out |
| --- | --- | --- |
| It looks like a shop-window dummy | Part 2 | More cloth, fewer bare parts; or the plain body |
| The gait looks wooden: eyes forgive a stone, not a human | Part 2 | Upper body, hips and back from the clip set |
| The tunic cuts through the thigh in a run | Part 7's test | A wider skirt, more skirt bones |
| The camera is restless in the forest | Part 1's clip | It waits longer behind thin trunks |

**Kept open, not built:** clothes made in Blender with MakeHuman's MakeClothes ([humans.md](../design/humans.md#next-to-makeclothes)). Part 7 may test its fit on one ready-made CC0 tunic beside our own.

**Left out on purpose:** open faces, hair, each finger by itself, cloth simulation, long cloaks, fighting, sitting, climbing, a second player over the network.
