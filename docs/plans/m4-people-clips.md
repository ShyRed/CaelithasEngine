# Plan: people move by clips, on the gait's clock (2026-12-30)

Status: **accepted** on 2026-12-30, begun · Part of slice B8 of [M4](m4-bodies-in-motion.md). Research and trial: not in the repository. The maintainer: "Yes to all" on building the tool before single movements, in this order; full motion matching only if it is needed later. [M] measured in the trial, [A] judgement. Replaces parts 3, 4 and 8 of `m4-person.md` where they differ.

**The system:** a body with named bones moves by clips that follow its stride. The gait leads time and places the feet; clips give everything else. A body without clips stays as it is, to the bit, and pays nothing.

## Pieces, one pull request each

| # | Piece | What a game gets | Unlike use that proves it | Days [A] |
| --- | --- | --- | --- | --- |
| 1 | **Clips through Cook** | Movements from .glb and .bvh, taken over from rest pose to rest pose. A bone map is data: Unreal's, VRM's and Mixamo's names and the two BVH sets built in, a game's own beside them. Provenance is asked for | A game's own .glb in the tests, with other bone names and arms held out | 3 |
| 2 | **Feet under a given pose** (`FeetOnGround`) | Any pose in, feet on the real ground out | A hind and a six-legged stone on hills, in a pose that knows nothing of them | 2 |
| 3 | **Blend by speed** | A list of clips, each at its speed | A Stone Walker on two legs by a person's walk | 2 |
| 4 | **States** ([body-states.md](../design/body-states.md)) | On the ground, in the air, landing, seated, a whole-body clip | A crane or door: two states, no legs | 1.5 |
| 5 | **The traveller by clips** in the sample; the torch arm stays a layer over the right arm, with its own fist | | | 1 |

9.5 days. Later, each by itself: starts, stops and turns with a small search at changes; back and sideways.

## What a game writes [sketch]

```csharp
var walks = new StrideClips(human.Skeleton, human.Names)
    .Add(1.4f, clips["walk"])
    .Add(3.0f, clips["run"]);
var driver = new GaitDriver(human.Skeleton, walks);        // stride and time on the ground come from the clips
driver.Advance(ground, motion, seconds);
```

## Decisions

- **A cooked clip carries** turns (30 a second), way of the root, speed, turning, when each foot lands and lifts, share of the stride, tags. It plays from any Frame, so a search can come later without cooking anew. It is bound to no body: fitting to tall or short happens when a body is made.
- **Landings from real recordings:** by speed over the ground and height, never by height alone. The trial's first rule was made for hand-animated feet and failed on the first recording [M].
- **The mix:** the way while a foot is down and the time in the air. Each by itself, stride and share asked for 1.2 m on the ground, and the hips bobbed by 21 cm [M].
- **Time bends smoothly,** local rate about 0.8 to 1.25, and only for legs. A bend of straight pieces was the stutter: 5.5 times faster from one Frame to the next [M]. Cook warns of a clip that needs more.
- **The clip is put on the body first,** bones and all. Where feet land, how they swing, how far a stride goes and how high the hips are is read off that. With the gait's own foot plan under a clip the feet landed 11 cm too far ahead and pulled the hips down at every step: 9.4 cm up and down where 2.9 were recorded, pushed seven times as hard [M].
- **The clip's hips lead.** A leg that doesn't quite reach lifts its heel first, by up to 2 cm. Only slopes and uneven ground move the hips beyond the clip, by a spring over about a stride.
- **The stride is what this body's feet go back while they stand,** not a ratio of heights: people differ in legs, feet and hips.
- **Choose recordings from people built like the body.** One whose legs differ much runs crouched on it, however good the recording [M].
- **A body between two listed speeds stays a mix.** Planned was that nobody stays half way; the mix of way and time in the air keeps feet and hips good there, so nothing has to be crossed quickly.
- **Outside the listed speeds:** slower than the slowest clip mixes towards standing. Faster than the fastest keeps its clip, and stride and rate grow within the limits; from there on the gait takes the rest. Never a stutter.
- **Changes of state** are inertialized, under 0.4 s, and enter a clip where the feet are the same.
- **Provenance:** Cook refuses a clip without source and licence. A game gets a ready credit line for each clip it ships that asks for one, so nobody forgets it.
- **`animation.md`:** the reason against motion matching becomes "the gait leads time and places the feet".

## Piece 2: the seam in `GaitDriver`

Between trunk and legs in `Write`: blades, `Sink` without `Vault`, `Bend`, what hangs on the feet. Whoever gives the pose gives the tilt, so `Footing` becomes readable, as do the share of the stride and which gaits are mixed. One roll of the foot, about a point that stands still. A straight knee keeps its last good direction.

## What of the calculated run goes again

Once the traveller goes by clips (piece 5), nobody uses these parts of #670. Stone walkers and hinds have none of them, so they come out in piece 5's pull request, with their tests:

- **`Gait.Upright`** with `GaitDriver.Vault` and its seven constants, and the later roll of the heel that goes with it.
- **`Gait.Kick`, `Gait.Late`** and what turns the sole up with a kick, **`GaitSwing.Held`**, the way up and down of a gait with moments in the air (`Flies`), unless a faster gait of an animal needs it by then.
- **`Human.Faster`**, the run's numbers and the arms' swings in `HumanGenerator`.

What stays: several gaits and the way from one to the next, `Trail` and `Leans` (where feet stand on a slope, which clips use too), a leg that turns about its own axis. A person's plain walk stays as well, for a game that ships no clips: calculated, without the parts above.

## What goes on top

Order: gait, state and clips, layers such as the torch arm, `Reach` that moves the hips, feet on the ground, looking and `Reach` by an arm, then what swings: cloak, hair. Once a run is chosen, the cloak is tested on the clips' most extreme arm poses, and the skirt is cut for the highest thigh.

## Tests

- **To the bit without clips:** `GaitDump` and `PoseDump` before and after, for stone walkers, hind and person. No golden hash sees a pose.
- **The hips against the clip,** on level ground: within 1 cm all along the stride, as many tops, no push harder than 1.5 times the clip's. This is what a viewer saw as abrupt while every other number was fine.
- **Behaviours, about one a piece:** a foot that stands moves less than 1 cm at any speed between two clips; no bone turns by more than 0.35 rad a Frame; the way on the ground never leaves the range of its two clips; a cooked clip gives the same bytes; a tall and a short body by one clip keep their feet on a slope.
- **Slopes:** on 12 degrees up and down the hips go up and down by no more than the gait's own by a set share, and the back leans no more than on the level plus the slope's part. In the trial it was 10 cm against 6, and hunched uphill [M].
- **Fuzzing** of the BVH reader beside the glTF one: files are strangers' bytes.
- **Films** for the maintainer at pieces 3 and 5, each with its curves: recorded against played, looked at before the film. Slow parts are recorded with as many pictures as they show.

## Cost

Under 5 microseconds a person a Frame [to measure], nothing allocated, about 20 KB a clip. Nothing on the GPU.

## Not in it

Motion matching, a general graph, events in clips, stairs, faces, fingers of their own.

## Open, for the maintainer

- **Which clips for starts, stops and turns.** The walk and run are chosen: Riglet and others 2024, CC0 (2026-12-30). A set that has the others is CC BY, which asks every game for a credit.
