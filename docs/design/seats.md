# Seats

Status: built (piece 5 of [m4-horse.md](../plans/m4-horse.md#the-seat), M4 slice B9) · Package: `CaelithasEngine.Animation` · Code: `Seat`, `Seated`, `SeatWalk`, `Rider` · Part of [animation.md](animation.md) · Research: [sitting-down.md](../research/sitting-down.md)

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

A saddle's Seat comes out of its [Tack](tack.md), with the way onto it from either side: `Seat.Of(tack)`.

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
| Off | `GetUp` asks the game for each exit whether there is room, the one they came by first. None: false, and they stay. A game that would rather have them come down a little farther away asks `PhysicsScene.RoomNear`, and tells the `Rider` where (`EndAt`) | Nobody gets up into a wall, and nobody is held on a back by a stone below the stirrup |
| A change of mind | Half way down `GetUp` turns back, and `SitDown` half way up: from where the hips are, and the speed they have dies out over half a second | Waiting until the way is over feels stuck; turned at once, hips would jerk |
| The seat is gone | `Release`: from how they were, and as fast as they moved, into the poses the game gives from then on, of who stands or falls | A bench may be taken away, a horse may throw its rider |
| What the hands carry | Wins: a layer or a `Reach` that holds a torch or a spear goes on after `Seated`. The other hand lies on its thigh | The Seat needs to know nothing of what is carried |
| Rest | The body's own `RestPlan`, before `Seated`: breath, a trunk that shifts now and then, glances. Its `Weight` is for who stands | One system for who stands and who sits |

## Over a back

Who sits astride gets a leg over what is behind the seat. A `SeatExit` with an `Over` says so: how high and how wide the back is, and what the hands hold meanwhile. `Seat.Of(tack)` fills it in for both sides, the left first, as the Tack Generator measured it on skin and saddle. A machine's or a boat's is typed in.

The near foot goes where it will be on the seat, such as its iron, and the hands to mane and pommel. The hips spring up beside the back until that leg is straight. The other leg comes over with its knee first, bent by nearly a right angle, the shank folded after it; the shank unfolds over the croup, the foot last; and the leg slides down the far side as they sit. Its foot then feels for its iron. Off is the same way back.

| Topic | Decision | Why |
| --- | --- | --- |
| Worked out, no clip | Curves through a few places that come from the back, the iron and the body's own legs | The same lines carry a child onto a goat, a grown person onto a horse, and a second rider onto a dragon's neck |
| One way, both directions | `GetUp` and `SitDown` turn it round at any moment; its speed changes over about half a second | Nobody waits for a movement to end, and nothing jumps, however often a player changes their mind |
| Who can't reach | `Reaches` says so before they try: a foot gets up to about the hips' height. They need a block, a step or another exit | The iron of a horse of 1.5 m hangs at the hip of a person of 1.75 m. A leg that is stretched or a hop of a metre looks wrong |
| The mount stands | The game keeps it still while `IsActive` and not `IsSitting`, and says for how long it does | The Seat tells no body what to do. A mount that shifts its weight is no trouble: all is worked out anew in each Frame |
| Two legs | For more or fewer it is refused | |

## A rider lives

On a back that goes up and down and under reins that are pulled, a stiff body looks like a doll. Each part is data on the Seat and off without it; `Seat.Of(tack)` has them all.

| Part | What it does | Measured on the horse |
| --- | --- | --- |
| `SeatGive` | The trunk hangs on the seat as a weight on a soft spring. As it lags behind the pelvis rolls, and the hips leave their place by 8 mm at most. The chest leans against that, and against what pushes the seat ahead and back, by just so much that the head goes on evenly | At a trot the seat goes 6.1 cm up and down, the head 4.1. Ahead and back the head goes 1.3 cm at a walk, 0.3 at a trot, 1.8 at a canter |
| `SeatPull` | A hand goes along with what its rein is buckled to, by 0.7 of its way, ahead and up. Not across: that drew the rein through the neck | Hand and mouth keep their distance to 1.6 cm at a walk, not 3.6 |
| `Seat.Ball` | The ball of the foot is in the stirrup, 6 cm before the sole's middle | |
| `HandPose.Rein` | A fist round something thin that comes in at its lower edge | |

**`Rider` puts it together** for whoever sits on [Tack](tack.md): it stands the body at its exit, seats it, closes the fists, and tells the tack's lines who holds them. It takes an iron once the foot is in it and a rein once the hand is there, and lays them down again. It takes up a twentieth of a rein behind the fist. As the mount's head turns aside the outer rein slips, as it has to go round the neck, and the inner one is shortened. The shoulder kicked a slack rein with up to 194 m/s²; now it is 57, in every gait. `OneHand` has all reins in one hand, for a torch, a spear or a wave in the other.

**A head that nods gives it away.** With pelvis and chest rolling against each other by a fixed share it went 4.7 to 9.3 cm ahead and back, and the maintainer saw a pigeon at once (2027-01-01). A stiff back isn't the way out: the saddle itself goes 2.7 cm ahead and back at a walk and 4.1 at a canter.

It knows neither horse nor game: who rides what, and where that goes, is said elsewhere.

## Order in a Frame

The gait at the exit, `RestMovements`, what the seat is on (a horse's whole pose, a boat), `Seated.Apply`, then layers of an arm that carries something, an arm's `Reach`, and what swings.

## Numbers

A game sets them on `Seat` and `SeatMoves`; lengths go with the body's size. Down 1.9 s and up 1.8 s; lean 34 degrees down and 43 up on a seat as high as the knees, up to 11 more on a lower one; pelvis back by 17, chest ahead by 11 [measured on people](../research/sitting-down.md#what-follows-for-the-seat). Set by eye: the hips' joints are 9 cm over the seat, hands lie at 0.72 of the thigh, the head goes along with 0.3 of the lean. Over a back, `SeatClimb`: 0.75 s until the foot is in its iron, 0.65 to spring up, 0.5 for the leg over the back, 0.35 down, 0.8 for the other foot, and how far the knee bends; read off [a film of riders](../research/riding.md#3-getting-on-and-hands-that-follow-2027-01-01). Off in 2.8 s, by eye.

## Tests

`SeatedTests`: a grown person on a low bench, a tall one on a lower one, a child on a chair and on a stool too high for its feet, a Stone Walker without hands: hips within 1 cm of the seat, feet that don't slide by 4 mm, no jerk, the same pose as before afterwards. A thwart that rolls, pitches and heaves, with oars and a footrest, and a walking hind's back with stirrups: hips and feet within 1 cm, the head upright to a degree. A taken exit, no exit at all. A change of mind at three moments, a seat that is gone half way and later, onto the ground and into a fall: no jump, and it always ends. The trunk stays off the thighs.

A seat that heaves as at a trot, at 30 and at 240 Frames a second: the head stays calmer by a fifth or more, and it is the same ride. On the horse, in each gait: how far the head nods.

`TackTests`, over a back: a horse from either side, a goat with a child, the rear saddle of a dragon from a block, each shifting a little. They turn back in the middle of the spring and go on after all, and get off by the other side as theirs is taken. No leg is further inside the skin than the thighs are on the seat, by a centimetre [measured: 7 mm on the horse]; the foot stays in its iron to 0.1 mm; hips and head are pushed by at most 1.2 g.

## Limits

- **Over a back without a place for the feet,** bareback, isn't built: one would hop, or be lifted. Nobody climbs either: a rope or a wing as a ladder is the game's, which then calls `Put`.
- **Somebody else behind** on the same back isn't seen: the leg goes through them. The front one gets on first.
- **Nobody rises to the trot:** they sit it out. In a gallop one would stand in the irons; neither is built.
- **What hangs on a body** lies on a seat only where the game says so, by [things beside the body](swinging-chains.md#things-beside-the-body).
- **A seat much higher than the hips** is hopped onto: the feet leave the ground before the hips are up, and nothing pushes.
- **`SeatWalk` takes somebody there,** to the nearest exit they can get on by: it says which way to go and to face, and sits them down once they stand still. It goes straight and round nothing, and gives up after 5 s.
- **Not replicated.** Which Seat, which exit and when it began say it all; a game sends those, and calls `Put` for who is late.
