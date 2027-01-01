# Chains held at both ends

Status: built (piece 6 of [m4-horse.md](../plans/m4-horse.md), M4 slice B9) · Package: `CaelithasEngine.Animation` · Code: `SwingingChains.HoldAt`, `HoldByPlan`, `LetGo`, `Missing`, `Chain.Hold` · Part of [swinging-chains.md](swinging-chains.md)

A [Chain](swinging-chains.md) hangs at its first bone. It may be held at its last one too: a rein between bit and hand, a stirrup leather with a foot in it, a mooring rope, a leash, a washing line.

```csharp
// On a bone of the same body, by the plan: a rein that lies on the withers.
new Chain(["rein", "rein 2", "rein 3"]) { Hold = new ChainHold("trunk 3", new Vector3(0, 0.3f, 0.1f)) }

// Or anywhere, each Frame before Apply: a hand of somebody else, a ring in a wall.
swinging.HoldAt(0, rider.Pose.Place(hand, palm, Quaternion.Identity).Position);
swinging.HoldByPlan(0);   // laid down again
swinging.LetGo(0);        // it falls
if (swinging.Missing(0) > 0.02f) { /* too short by that much: let the hand, or the head, give way */ }
```

- **Slack it hangs as a real rope does, taut it is straight, and it never stretches.** When its ends are further apart than it is long, its end stays short of the place, and `Missing` says by how much. Who gives way is the game's to say.
- **A tug is a number:** `Missing` is how far somebody pulls a rope beyond its length. A game may make a hand, a head or a boat feel it, or play a sound; the engine makes no rule of it.
- **Both ends are where they are held in the very Frame that is drawn,** at any rate of Frames, however fast either moves.
- **Taken or laid down,** its end goes there over a fifth of a second, and not at once (`fade`). From one held place to another far off, from a hand to a ring in the wall, a game calls `LetGo` before `HoldAt`: a place that moves is followed at once.
- **Optional:** a chain that nobody holds takes the same steps and gives the same bits as before.

## Order in a Frame

Last of all, after everything that moves either end, or the rope lags a Frame behind the hand:

1. the pose of what the chain hangs on: a horse's gait, a boat's place;
2. the pose of who holds it: their own gait, `Seated`, an arm's `Reach`. Who sits on the horse needs step 1 first;
3. `HoldAt` with the hand's place as that pose now has it;
4. `SwingingChains.Apply`, over the pose of step 1.

If the hand is to give way by what is `Missing`, that is known after step 4: it gives way in the next Frame, or the game asks for the distance itself before.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| One system | The chains there are, with an end more | Wind, weight, drag and shapes to bump against hold for a rein as for a tail |
| In a step | The lengths of all bones are solved at once, as for a free chain, but for the last point, which nothing moves; three rounds | Masses count, so it comes to rest as a real rope, a lantern in its middle or not. The first try, which only brought the free chain's end back, settled 8 cm off a catenary, or never |
| The last bit | One pull, the same for all bones, is added to their directions, and is found by Newton's steps on a convex function | Nearly straight, nobody can say which bone pulls how hard, and the solve above gives way a little. This doesn't: 0.01 mm off after two or three steps, about ten when a slack rope is pulled taut at once |
| A straight rope whose ends come nearer | Is given the sag it then has | One pull leaves a straight rope straight |
| What is drawn | The last bit once more, from where it hangs now to where it is held now | The steps lie up to a hundredth of a second back, in which a hand at a canter goes 4 cm |
| A body too small to see (`ChainPlan.SwitchScreenHeight`) | It stops to swing and keeps both its ends: in every Frame the shape its pose has, brought between them, without a step | Gone over to its pose alone a rein would come off bit and hand when the head nods |
| A single bone | Refused | It can't reach a place nearer than it is long |
| Linked chains | Refused | The threads between them would pull an end off its place; a hammock or a sail would need more |

## Tests

`HeldChainsTests`: a mooring rope between a boat that rolls, heaves and drifts and somebody who walks about with its end, slack and taut by turns, at 30 and at 240 Frames a second: both ends within 1 mm, every bone within 0.1 mm of its length, and let go it falls. Too small on the screen to swing, it still has both ends. Two posts of the same and of unlike height, and a lantern of 400 times the rope's weight: at rest every bone within 1 degree of where the forces balance. No allocation.

## Limits

- **It doesn't twist:** a bone turns the shortest way, so a strap held by a hand that turns over stays as it lay.
- **No friction where it lies:** a rein slides over a neck as on ice, slowed only by `Drag` and a shape's skin.
- **Held in the middle** it can't be: that is two chains.
