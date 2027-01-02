# B9: a horse, a Seat and riding

Status: **accepted** on 2026-12-31; the trial, the body (piece 1, [animals.md](../design/animals.md#a-horse-and-what-it-brought)), the clips (piece 2) and the long body (piece 4, [long-bodies.md](../design/long-bodies.md)) built · Slice B9 of [M4](m4-bodies-in-motion.md). Research, sources, photographs: [horse-and-riding.md](../research/horse-and-riding.md). [M] measured, [calc] reckoned, [A] judgement.

**At the end:** a sturdy chestnut horse with a light mane grazes by the tower. You get on, walk, trot and canter over the meadow, get off, and sit down on the bench by the fire.

## Decided

By the maintainer on 2026-12-31. Asked: "Shall the horse be built as planned?" Answered: "Yes, build it", as part of "Yes to all".

| # | Question | Decision |
| --- | --- | --- |
| 1 | How does it move? | **By clips we trace from Muybridge's plates of 1887** (public domain), on the gait's clock, as people do. We found no recording of a whole horse that a sold game may use. The trial (piece 0) holds: [what it showed](../research/horse-and-riding.md#3-recorded-movement) |
| 2 | Which horse? | Strong, about 1.5 m, like a Black Forest horse: one free series shows it standing and in every gait. Others are other numbers |
| 3 | Which gaits? | Walk, trot, canter, traced from the plates. The gallop is a fourth clip once they hold |
| 4 | Who steers? | The rider says where to and how fast; the horse goes round trees and stops before what it can't cross. How much will of its own it has is a number |
| 5 | Which rules in the sample? | Getting on and off, no more: no falling, tiring or taming |
| 6 | 16 days instead of 7? | Yes, in halves with a look at each: the horse (8), then Seat and riding (8). The 7 had no clips for four legs, no long body, no saddle |
| 7 | May photographs, films and data be fetched? | Yes. Photographs, films and one set of data are there; two small sets are missing, and nothing waits for them |

## The systems, and unlike uses

| System | In the sample | Unlike use |
| --- | --- | --- |
| `AnimalPlan` with other numbers | The horse | A donkey and a cow, in the tests |
| Clips for any body | Walk, trot, canter | The hind by the same trot |
| A long body in the Physics Scene | The horse under its rider | A hand cart |
| **Seat** | The saddle | The bench by the fire; a boat's thwart in B10 |

**New in the plan's data,** off by default:

- **A hoof that turns against the pastern;** today both are one piece.
- **The right leg's own landing.** It always comes half a stride after the left now, which allows walk and trot only.
- **A trunk of three bones.** A horse bends its back by about 9 degrees and tilts its pelvis by 15, so it needs no more.
- **Mane, tail and fetlock hair** as strips on chains; in the coat a blaze, dark legs, a light mane.

Back, neck and jaw are numbers it has already.

## The Seat

Data and no rule: a place on a bone or a thing. The glossary's Seat covers things such as a bench too since this plan, not Mounts and Vehicles alone.

```csharp
var saddle = new Seat("trunk 2", at, facing) { Pose = ride, Hands = [leftRein, rightRein], Feet = [leftStirrup, rightStirrup], Exits = [left, right] };
var seated = new Seated(rider.Skeleton, rider.Names, saddle);
seated.Apply(rider.Pose, horse.Pose, seconds);      // after the horse's own pose
```

- **The rider hangs on the horse's pose,** not beside it on a clock of their own. The hips follow the seat with a share and a delay for each axis; the back takes most of it up, so the head stays calm.
- **Hands and feet** go to places on the horse by `Reach`. It refuses legs today, as feet would leave the ground; for somebody seated it may not.
- **On and off** is a way worked out between an exit and the seat, not a clip, so that it fits every height, over a horse's back too ([built](../design/seats.md#over-a-back); a Montage of its own was planned and isn't needed). Off goes where `HasRoom` allows, else by another exit.
- **Who sits where** is the Authority's to say, one to a Seat. The Seat names what the input goes to; a bench names nothing. The rider's Character leaves the scene meanwhile, and `Herd.Lead` already takes a ridden member.

## The ride

- **Body:** a Character is an upright capsule, so head and rump would go through trunks. It gets a length and a heading, on Jolt's same `CharacterVirtual`. That turns without looking, so we ask first and turn as far as there is room.
- **Going:** no steps sideways, no stop at once. Speed follows the gaits: 1.5, 3.3 and 4.5 m/s, later 9. Bends are at least 2.5 m wide in radius and 7 m at a canter [calc].
- **Slopes:** the body lies on fore and hind feet; slower from 15 degrees, no further from 30 [A]. In water to the belly.
- **Camera:** the Follow Camera at the rider's eyes, 2.2 m up and 5 m behind [A]. It comes round behind the horse, softly, when nobody looks elsewhere.

## Pieces, one pull request each

| # | Piece | Tests | Days [A] |
| --- | --- | --- | --- |
| 0 | **Trial, thrown away,** done on 2026-12-31: a walk and a canter traced, on the hind's plan with a horse's lengths, beside the calculated gait and a real horse | The maintainer looks | 1.5 |
| 1 | **Body:** plan, hoof, trunk, coat | Weight within 15%; bones' lengths; golden hashes; the hind as before, to the bit | 3 |
| 2 | **Clips for any body:** stance and footfalls of four legs in Cook, uneven gaits, three clips | A hoof on the ground moves under 1 cm; hips within 1 cm of the clip; no jump between gaits | 2 |
| 3 | **Mane, tail and fetlock hair, and the head near by:** eyelids, open nostrils and ears, as at 2 m the head is what a rider sees; it grazes in the meadow | No hair inside the neck; no allocation; a sheet at 2 m | 2.5 |
| 4 | **A long body,** steered | Never a trunk inside it; the same at 30 and 240 Frames a second | 2 |
| 5 | **Seat,** proven on the bench; the engine's part built ([seats.md](../design/seats.md)) | Hips within 1 cm of the seat; off beside a wall | 2.5 |
| 6 | **Saddle, bridle, reins** that fit any plan, a goat's and a dragon's too ([tack.md](../design/tack.md)); chains held at both ends ([held-chains.md](../design/held-chains.md)); built | On horse, donkey, goat and dragon nothing cuts in, and riders are within 1 cm of saddle, irons and reins | 1.5 |
| 7 | **Riding in the sample,** camera, Low; built but for its measuring ([sample-player.md](../design/sample-player.md#on-the-horse)) | `LocalGpu` smoke run with a ride | 2 |

**Piece 2 also takes from the trial:** the head's nod in the walk (one lowering of 16 cm on the plate; the film of the led horse shows what is usual), sway and roll from plate 575, seen from front and rear, and the walk's hock, 17 degrees too bent. Built so, with the hock 10 degrees too bent and the trot shortened to an easy one: [what the clips are and aren't](../design/clip-import.md#in-the-sample).

17 days, 13 to 20 possible: the head near by was added to piece 3 after the first sheet. **Order:** 0, then 1 to 3. Pieces 4 and 5 can go beside them. What pieces 2 and 7 waited for is on main since 2026-12-31: gaits that go over into one another (#660), movements at rest (#665), an upright walk (#670), feet under any pose (#677), clips by stride, blended by speed (#682, [m4-people-clips.md](m4-people-clips.md)), and the traveller by clips (#688).

## Budget

Horse and rider together: at Low on the AMD integrated GPU 0.5 ms [calc], where one plain body took 0.19 [M]; at Ultra on the RTX 5090 under 0.25 ms [calc]; main thread 0.08 ms [A], for the own work of both, without the 0.06 ms that is paid once a Frame as soon as anything moves. The horse takes 0.046 of it: gait 0.011, hair that swings 0.035 [M, 2027-01-01]. Measured again in piece 7. The first number, 0.05, was from before anything was built. Near by 10,000 triangles at Low and 30,000 at Ultra, hair and saddle included.

**Open: the triangles' sum.** Near by the horse's body has 20,480, hair 7,540, eyes 2,900 and tack 4,500: 35,400 before a rider, where 30,000 were guessed before any of them was made. Milliseconds count, not triangles (orchestrator, 2027-01-01): piece 7 measures horse, tack and rider together and sets the sum, at Low with the coarser levels from nearer by.

**The world may cost more than the horse.** At 12 m/s instead of 3 the p95 Frame went from 11.5 to 16 ms on a laptop RTX 3070 [M] ([source](worlds-results-runtime.md#smooth-play)). On the integrated GPU nobody has measured it, as that chip is off for now; until it is, the gallop waits there.

**On the RTX 5090 it hardly costs more** [M]: the camera alone at the forest's edge, Ultra at 1080p, two windows of 12 s each by turns, over ground it had been over once before (2027-01-01).

| | 3 m/s | 9 m/s |
| --- | --- | --- |
| GPU, p50 and p95 | 3.85 and 4.5 to 4.8 ms | 4.1 and 4.7 to 4.8 ms |
| Main thread, p50 and p95 | 2.7 and 3.2 ms | 2.7 and 3.4 to 3.5 ms |
| Frames slower than 60 a second | 0 | 0 |

## Risks

| Risk | Way out |
| --- | --- |
| Traced clips jerk or look flat: 10 to 24 pictures a stride, mostly from one side | Smooth curves, the plates' other views; the maintainer films a real horse; else the calculated gait |
| It doesn't read as a horse near by; everybody knows one | A sheet at 2, 5 and 20 m after piece 1, before any riding |
| The mane looks like cardboard | A cropped mane first |
| Thighs or cloak cut into the horse | A wider pose; the cloak bumps against the rump |

**Not in it:** jumps, swimming, two riders, a cart it draws, NPC riders, riding over the network.
