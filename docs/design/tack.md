# Tack

Status: built (piece 6 of [m4-horse.md](../plans/m4-horse.md), M4 slice B9) · Packages: `CaelithasEngine.Procedural` (`Creatures/`: `TackPlan`, `TackGenerator`), `CaelithasEngine.Animation` (`ChainPlan.Of`, `Seat.Of`) · Research: [horse-and-riding.md](../research/horse-and-riding.md#6-saddle-bridle-reins-2027-01-01)

**Tack** is what a body wears to be ridden, led or loaded: saddle, bridle, reins, a pack, a halter. A `TackPlan` says what there is and where it lies, and a Generator lays it on the body's own skin. It knows no horse: a goat's light saddle and a dragon's for two are the same building blocks with other numbers.

```csharp
var tack = new TackGenerator().Generate(new TackRecipe(horse, TackPlan.Riding) { Hair = hair }, context);
var (pose, lines) = (new Pose(tack.Skeleton), new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack)!));
var seated = new Seated(rider.Skeleton, rider.Names, Seat.Of(tack));
var saddle = horse.Names.IndexOf(tack.Seats[0].Bone);

// Each Frame, in this order, or a rein lags behind its hand:
driver.Advance(ground, motion, seconds);                 // the animal
seated.Apply(rider.Pose, driver.Pose, saddle, seconds);  // who sits on it, and a Reach of their arms, if any
pose.Follow(driver.Pose, horse.Skeleton.Bones.Length);   // the tack has the animal's bones first
lines.HoldAt(0, leftPalm);                               // in the order of tack.Lines: reins by the palms, irons by the soles
lines.Apply(pose, gravity, wind, seconds);
tackMesh.SetPose(pose.Bones);
```

## What a game sets

| Part | What it is | Without it |
| --- | --- | --- |
| `TackStrap` | A line in the side view, as an animal's sections are: over the nose and round, from the belly up, behind the ears and down to the mouth. Width, slack, a buckle, a ring with a bit or without | No bridle |
| `TackSaddle` | Pad, boards, two arches, seat, flaps, stirrups, where the hands are: each by itself. Any number of saddles | Bareback; for two; a pack saddle has pad, boards and arches |
| `TackLine` | What hangs from a place, on both sides or in the middle: reins, a lead rope. Where its other end lies as long as nobody holds it, and which saddle's rider does | An animal that runs free |

- **Places are names and shares:** a part of the plan, how far along it and how far down; 0 is its upper outline, 1 its lower one. Names stand in a plan alone. One the body hasn't is refused, and the message lists what it has.
- **Sizes are metres,** as people make them: a strap on a dragon of 3.5 m is no wider than one wants it.
- **A saddle follows its rider** (`TackSaddle.Rider`, their height): seat, flaps, stirrups and where the hands are grow with it, leather and wool stay as thick.
- **What sticks out of a back:** a saddle lies between spikes, a girth before, behind or beneath a wing, by their places. One that would run out along a leg, or along a wing that stands off, is refused, and says where.
- **Colour and material** are each part's own, of three slots in one mesh: leather (wood goes with it), wool, iron.
- **The Seat comes out of it:** `Seat.Of(tack, 1)` is the second rider's. Hips on the saddle, soles in the irons, hands at the reins, and the [way over the back](seats.md#over-a-back) from either side (`TackWayOn`): where one stands, how high cantle and croup are, how wide the side, where mane and pommel are. It is measured on the skin and the saddle as made, so a game types none of it in and changes what it likes.
- **Starting plan:** `TackPlan.Riding`, plain brown working leather on a wool pad, for a horse of 1.5 m.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| A mesh beside the body | On the animal's bones, first and unchanged, with the lines' own after them, as [hair](hair.md) has | Look only, put on and taken off at any time; hair and tack know nothing of each other |
| A pose of its own | `Pose.Follow` copies the animal's bones over | Hair's bones and tack's both come right after the animal's |
| What it stands on | Skin, bones and an outline from the side (`TackWearer`, internal), not an `AnimalPlan` | A belt on a person or a rope round a barrel is a second wearer, and no second system. Only animals have one so far |
| Hard and soft | Seat, boards, rings and arches sit on one bone; pad, flaps and straps go with the skin beneath them, each edge by itself | Under a saddle the skin moves by a centimetre against the bone, which the pad takes up; a hand further ahead it goes 4 to 10 cm with the forelegs |
| A strap is taut | Pulled straight over hollows, and off the skin all across its width | Followed down into each hollow it looks painted on |
| What hangs loose | Straps go past it, and its share of the skin counts for what carries it | One goes behind an ear, and doesn't flick with it |
| A mane | Where a crest carries [hair](hair.md) straps lie beneath it; over bare spikes they go | A headpiece over the mane stuck up behind the ears |
| Left and right | All is laid on the left and mirrored | The halves meet in the middle without a step |
| The iron hangs turned out | By a right angle, as on broad old leathers; a number (`Turn`) | A chain doesn't twist, and a foot goes in from the side |
| Reins as long as ridden | From the bit to the hand, not to the buckle behind it, with slack enough to go round the neck in a bend | The rest would lie in the hand. 10 cm shorter, the outer one went 10 cm into the neck as the horse turned her head |
| Laid down over the pommel | `ToOff` | Before the saddle they hung so low that the shoulder kicked them up by 12 cm in every stride; now it is 5 to 7 |
| Straps that cross | The later one lies higher, and only there | Higher all along, a noseband stood off the nose |

## Cost

One mesh in three draws: 4,500 triangles near by on a horse, then 2,100, 600 and 240; on the dragon, with two saddles, 7,900. One to two seconds of a worker, most of it asking the body's Shape how far away it is: about 0.6 s for the back under a saddle, less for a bridle's straps and a girth, and hardly any for the lines. The lines swing by 26 bones that bump against neck and trunk; what that costs, and the sum of horse, tack and rider, is for the ride to measure.

## Tests

`TackTests` (`Slow`): a horse, a donkey, a goat and a dragon with two riders in riding tack, and the donkey with a pack saddle and a halter, standing and in every gait they have, in turns and with the head turned, the real tack against the real bent skin. No upper side is under the skin by more than 3 thousandths of the animal's height (4.5 mm on the horse), and fewer than one place in 1,000 at all: a rein in a bend. Hips, soles and palms of each rider are within 1 cm of saddle, irons and reins, and so are the ends they hold; measured 0.0 mm. `TackGeneratorTests`: the same bits twice, lighter from level to level, the same on both sides, only what the plan has; what can't be laid is refused.

## Limits

- **What runs along the body** isn't there: a crupper, a breast strap, breeching. A strap's line may already run along a side; what is missing is one that crosses over at the front of a chest or behind a rump.
- **Behind the hands** no loop of rein hangs.
- **A shoulder bumps a slack rein** in a rider's hands once a stride, by up to 10 cm: hands that stay put can't take the slack up. Hands that go along with the head could hold it shorter.
- **Hair doesn't know of it:** reins lie over a mane by how far off the skin each is, and press nothing down.
- **A grazing head is out of reach** for reins that lie before the saddle: they go straight and stay short ([held-chains.md](held-chains.md)). Let go of them, or take them off.
- **A back steeper than about 20 degrees** isn't tried: a saddle stands level.
- **It is put on and taken off at once;** nobody saddles up, and no buckle opens.
