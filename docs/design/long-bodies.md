# Long bodies

Status: built (M4, B9 piece 4) · Packages: `CaelithasEngine.Physics` (`LongBody`) · Part of [physics.md](physics.md), beside [characters.md](characters.md) · Plan: [m4-horse.md](../plans/m4-horse.md)

A **Long Body** is something with a length and a heading that is steered: a horse with or without a rider, a hand cart, a hull. A [Character](characters.md) is an upright capsule, so a horse's head and rump would go through trunks.

```csharp
var horse = scene.AddLongBody(meadow, north, new LongBodySettings { Will = 0.7f });
var cart = scene.AddLongBody(yard, north, new LongBodySettings { Length = 2.4f, Radius = 0.55f, Height = 1.1f, StepHeight = 0.15f, Pivot = -0.3f });

horse.Input = new LongBodyInput { Way = whereTheRiderPoints, Speed = 3.3f };
cart.Input = new LongBodyInput { Way = cart.Heading, Speed = -1 };      // pulled backwards
scene.Advance(elapsed);
Show(horse.ViewPosition, horse.ViewRotation);
```

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Type | Its own, `LongBody`, not settings of a Character | Characters keep every bit, and neither pays for the other |
| Shape | One upright convex hull with round ends on Jolt's `CharacterVirtual`, from `StepHeight` above the ground to `Height` | It is simple: the horse's height at head and rump, no gap for a thin trunk to get into, one thing to ask about in a turn. Round ends slide off a trunk. Roots and stones pass below |
| Ground | Four feet are let down, fore and hind, left and right. They give height, tilt and steepness | A hull that lay on the ground itself would catch on every bump |
| Turning | Jolt is asked first, in parts of at most 10 cm at its ends | `CharacterVirtual.SetRotation` tests nothing |
| Steering | Data: which way, how fast (`LongBodyInput`) | A rider, an AI, a script and somebody who pushes a cart all say the same |
| Gaits | Not here: whoever steers names the speed. `Paces` in Gameplay picks one from a list (`PacePlan`), by taps, by a key that is held or by a stick's tilt, slows down for a sharp bend, and has the body stand while somebody gets on | A cart has one, and a horse's come with its clips |
| Will | A number, 0 to 1, and 0 at first | How much a mount thinks for itself is a game's taste |
| Exactness | As exact as the rest of the Physics Scene: the Authority corrects | Jolt isn't exact between machines ([physics.md](physics.md#decisions-at-a-glance)) |

**A compound would work too:** Jolt goes through its parts when it moves a character ([source](https://github.com/jrouwe/JoltPhysics/blob/e77f175595e64cb44218cc9d9d56fc365ad0e36a/Jolt/Physics/Character/CharacterVirtual.cpp), `sCorrectFractionForCharacterPadding`). It would be worth it for a body whose parts are of very unlike width or height, such as a neck that should reach over a fence, or a hull with a mast. The settings can take one later without a change for whoever steers.

## How it goes

- **Only the way it faces.** It gains and loses speed by `Acceleration` and `Braking`. What it rubs along pushes it aside, no faster than `Give`: head on into a trunk it stops and doesn't step round it.
- **Bends** have a radius of `LeastBend` at least, and of the speed's square over `SideGrip`: 2.5 m at a walk, 7 m at 4.5 m/s, 28 m at 9. It turns on the spot by `SpotTurn`, which fades until 1 m/s; with 0 it must roll to turn. From standing it turns first and then goes, if its way is more than about 30 degrees off.
- **On slippery ground** braking, gaining speed and bends have only what the ground holds ([ground-friction.md](ground-friction.md)), and a will looks as much farther ahead.
- **It turns about its `Pivot`:** a horse about its middle, a cart about its axle, a boat about a place ahead of its middle.
- **An end that would swing into a wall** pushes the whole body off that wall, as fast as `Give` allows. Without that, whoever stands along a wall could never leave it.
- **The hull tilts with the ground** under fore and hind feet, again only where there is room. On 30 degrees the ground at its front is more than half a metre above that under its middle. Beyond the feet its underside rises (`Rake`), or its nose would run into the far side of a hollow before its feet get there. So its front reaches over a low wall, as a horse's head does.
- **Slopes:** slower from `SlowSlope` on, down to `SteepPace` at `MaxSlope`, and no farther. It counts in every direction, along a hillside too. A step that would end on ground too steep, too deep (`WadeDepth`) or not there isn't taken. Who stands there already may leave for less steep or shallower ground, and who was put onto a steep slope may go down it.
- **It may turn anywhere there is room,** on bad ground too. At the top of a drop every turn puts a foot over it, and whoever may not turn there never gets away.
- **A ledge** between fore and hind feet is a slope like any other, so it walks down a low one and never off a high one. Put into the air it falls and lands.

## A will of its own

With a `Will` it looks ahead: at least 2.5 m, for 1.5 s, and half as far again as it needs to stop. It looks along the bend it would take, for things as wide as itself and a `Gap`, and for ground it can stand on.

- **It takes the open way nearest to the one it is told,** up to `Will` times 90 degrees off to either side, rather on the side it went round last. Once the way it is told is open again, it goes there.
- **Where none is open** it makes do with a fifth of its `Gap`. If that doesn't help, it goes as far as it can and stops softly before the end.
- **One way a step,** so a step costs the same in a thicket as in a meadow, and a decision takes at most half a second. Meanwhile it goes no faster than it can stop in what it knows is open.
- **It is no path search:** a dead end holds it, and so does a fence, until it is told another way.
- **Told to go round where it can't turn,** it steps back after half a second, by half its length and the way it came in, and tries again, until it is out of the lane. Backing off it doesn't look, it only stops at what it meets. Without a will, or with a `BackSpeed` of 0, it waits to be backed.
- **A very small will** (0.001) brakes in time and never leaves its way.

`Steering` in Gameplay ([herds.md](herds.md#steering)) does the like for many that walk without a Physics Scene, on a map of how much room there is, with exact arithmetic. It has no length, and turns on the spot.

## What is a game's own

| Wish | How |
| --- | --- |
| It is in a Character's way | A `MovingBody` where it is, on a layer that it doesn't collide with itself |
| The rider's head counts | A greater `Height` |
| It tires, shies or refuses | Another `Speed`, `Way` or `Will`, at any time |
| It swims | Not built: `WadeDepth` ends its way |

**Two that meet** go through each other today, as Characters do: none is a body to the others. A `MovingBody` for each, on a layer that the others collide with and it doesn't itself, keeps ten horses apart now, at a layer for each. Jolt has a hook for characters that meet (`SetCharacterVsCharacterCollision`), which would do it without layers. A `Will` would then have to look for others too, by where they go.

## Cost

A step of a sixtieth of a second, on one desktop processor, ten at a time at up to 4.5 m/s among the bench's trees with a new way every few seconds (`Physics.LongBodyInForest`, 2026-12-31) [M]:

| | A body a step | From the heap |
| --- | --- | --- |
| A Character, for comparison | 3.7 µs | none |
| A Long Body without a will | 10 µs | none |
| With a will | 32 µs | none |

On 2027-01-02, since it steps back, the same took 14 and 39 µs. Not all of that is stepping back: the body without a will does nothing new and took longer too.

Most of a will's part is the balls it sends ahead, about ten pairs in each step. A herd of ten under riders would take 0.3 ms.

## Tests

`LongBodyTests`, headless, for a horse, a hand cart that turns about its axle and is pushed and pulled, and a hull that must go to turn:

- **Two minutes among trunks, ramps, ledges and walls** by random words: nothing is ever inside them, they go only the way they face, and every ten seconds some word gets them away from wherever they are.
- **Out of a heap** of overlapping hulls that is added round it ([characters.md](characters.md#what-stands-on-the-ground)).
- **By its will** round a trunk at each of a horse's paces, softly up to it, or into it. In a corner; at a table's edge; pushed by a gate.
- **Slopes** up, down and across; over a crest and through a hollow of 28 degrees; over hills and the seams of Surface Chunks on a small body; into water.
- **The same ride at 30 and 240 Frames a second** ends within a centimetre, among trunks too: steps are the same sixtieths of a second at either rate.

`PhysicsAllocationTests` has three of them beside its Characters.
