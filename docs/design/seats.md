# Seats

Status: built (piece 5 of [m4-horse.md](../plans/m4-horse.md#the-seat), M4 slice B9) · Package: `CaelithasEngine.Animation` · Code: `Seat`, `Seated` · Part of [animation.md](animation.md) · Research: [sitting-down.md](../research/sitting-down.md)

How a body sits down on something, sits there and gets up again: a bench by a fire, a chair, a boat's thwart, a horse's back. A **Seat** is data: a place on a thing or on a bone of another body. `Seated` puts one body on it.

```csharp
var bench = new Seat(new Vector3(0, 0.036f, 0)) { Exits = [SeatExit.Ahead, new SeatExit(new Vector3(0.9f, 0, 0), Vector3.UnitX)] };
var seated = new Seated(human.Skeleton, human.Names, bench);
var (place, heading) = seated.Stand(0, benchAt, benchAxes, ground);   // the game walks them there and turns them
seated.SitDown();
// Each Frame, after the gait, which stands at that place:
seated.Apply(driver.Pose, benchAt, benchAxes, seconds, ground);
// Later. Without room anywhere they stay seated, and it says so.
var isUp = seated.GetUp((at, way) => scene.HasRoom(new UniversePosition(frame, at)));
```

A saddle's Seat comes out of its [Tack](tack.md): `Seat.Of(tack)`.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Data, no rule | Who may sit where, what they may do there, and who says so over the network is the game's | A Seat in a farming game and one in a warship have the same hips |
| Worked out, no clip | The hips go straight from where they stand to the seat, and trunk, knees and arms follow | A clip fits one height and stands still. This fits any height, a child and a giant, and a seat that moves meanwhile |
| Over a standing pose | Like a `Reach`: the gait goes on standing at the exit, and `Seated` changes what it left | Nobody hands a body over and back, feet that stood never move, and breath and glance of who stands are there for who sits. A body that stands is the same to the bit |
| Where one stands | `SeatExit.Ahead` works it out from the legs and the seat's height: knees at a right angle | A place for a grown person would have a child sit down on air |
| Feet | Stay where they stand if one can sit so. Else they step to the ground before the seat, and hang where a leg doesn't reach it. Or they go where the Seat says: stirrups, a footrest | No foot slides |
| On the seat | The hips are where the seat is in that very Frame; only how it tips comes with a share and a delay for each axis | Hips that lag hover over a horse's back |
| The back | Takes up what the pelvis tips: a third of it is left at the chest and nothing at the head | Riders' heads are the calmest part of them |
| Hands | On the thighs; or on what the Seat names, such as reins; or by the Seat's own clip of back and arms | |
| Off | `GetUp` asks the game for each exit whether there is room, the one they came by first. None: false, and they stay | Nobody gets up into a wall |
| A change of mind | Half way down `GetUp` turns back, and `SitDown` half way up: from where the hips are, and the speed they have dies out over half a second | Waiting until the way is over feels stuck; turned at once, hips would jerk |
| The seat is gone | `Release`: from how they were, and as fast as they moved, into the poses the game gives from then on, of who stands or falls | A bench may be taken away, a horse may throw its rider |
| What the hands carry | Wins: a layer or a `Reach` that holds a torch or a spear goes on after `Seated`. The other hand lies on its thigh | The Seat needs to know nothing of what is carried |
| Rest | The body's own `RestPlan`, before `Seated`: breath, a trunk that shifts now and then, glances. Its `Weight` is for who stands | One system for who stands and who sits |

## Order in a Frame

The gait at the exit, `RestMovements`, what the seat is on (a horse's whole pose, a boat), `Seated.Apply`, then layers of an arm that carries something, an arm's `Reach`, and what swings.

## Numbers

A game sets them on `Seat` and `SeatMoves`; lengths go with the body's size. Down 1.9 s and up 1.8 s; lean 34 degrees down and 43 up on a seat as high as the knees, up to 11 more on a lower one; pelvis back by 17, chest ahead by 11 [measured on people](../research/sitting-down.md#what-follows-for-the-seat). Set by eye: the hips' joints are 9 cm over the seat, hands lie at 0.72 of the thigh, the head goes along with 0.3 of the lean.

## Tests

`SeatedTests`: a grown person on a low bench, a tall one on a lower one, a child on a chair and on a stool too high for its feet, a Stone Walker without hands: hips within 1 cm of the seat, feet that don't slide by 4 mm, no jerk, the same pose as before afterwards. A thwart that rolls, pitches and heaves, with oars and a footrest, and a walking hind's back with stirrups: hips and feet within 1 cm, the head upright to a degree. A taken exit, no exit at all. A change of mind at three moments, a seat that is gone half way and later, onto the ground and into a fall: no jump, and it always ends. The trunk stays off the thighs.

## Limits

- **Getting onto a horse** is more than this way: a leg goes over its back. The game brings the body there by a movement of its own and calls `Put`. That is the ride's piece of the plan.
- **Up and down** the head goes with the hips: a back takes up what tips, not what heaves.
- **What hangs on a body** lies on a seat only where the game says so, by [things beside the body](swinging-chains.md#things-beside-the-body).
- **A seat much higher than the hips** is hopped onto: the feet leave the ground before the hips are up, and nothing pushes.
- **Nobody walks there by themselves.** `Stand` says where to.
- **Not replicated.** Which Seat, which exit and when it began say it all; a game sends those, and calls `Put` for who is late.
