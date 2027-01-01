# Gaits

Status: built (M4 slices B2, B4 and B6) · Packages: `CaelithasEngine.Animation` (`GaitDriver`), `CaelithasEngine.Procedural` (`Gait`) · Part of [animation.md](animation.md)

How a body on two to eight legs walks, trots and runs without a clip, from its Generator's numbers. How a creature is made is in [creatures.md](creatures.md#the-walk), which also has the walk step by step.

The creature Generator returns a `Gait` ([procedural.md](procedural.md#creatures-vehicles-buildings)): cycle time at a reference speed, stride length from leg length, a phase offset per leg (so 2, 4, 6, 8 or more legs all work; a trot, a walk and a gallop are different offset tables), duty factor (stance fraction), body bob and sway amplitude, and speed thresholds between gaits. The `Gait` is bit-exact with the Recipe.

At runtime a `GaitDriver` keeps one phase per entity and advances it by distance, so feet do not slide: stance feet move back at body speed, swing feet follow an arc scaled by stride, legs solved in closed form (`TwoBoneIk`, `ThreeBoneIk`) and snapped to the Surface. Body bob and roll come from the same phase. The physics side stays a capsule driven by speed and turn ([physics.md](physics.md#vehicles-mounts-and-the-seat-model)); leg motion is visual only.

## From one gait into another

A `GaitDriver` takes one gait or several, slowest first: a walk and a trot. Each says from which speed the next takes over (`Gait.Until`) and below which it goes back (`Gait.Least`).

- **All numbers are mixed** over about three strides, by the way walked and not by time, with a spring: who turns back half way does it softly.
- **A foot that stands is never moved.** When a foot lands slides from the one gait's time to the other's only while it is in the air. If that slid while it stands, it would stand too long and hold the body back.
- **Up and down fades from one into the other.** With a duty below a half there are moments with no foot on the ground, and the body is lowest over the feet that stand; in a walk it is lowest as one lands. To turn the one into the other jerked.
- **A stride grows only as far as the legs reach** (`Gait.Longest`), then the steps get quicker. The hind's walk at 2 m/s pulled her body down by 17 cm at a third more, and by 3 cm now.
- **Tested where it is hardest:** at speeds that waver around the change for eight seconds, on two, four and six legs, no body moves more suddenly than its own steady gaits do by themselves, but for a quarter.
- **One gait alone** gives the poses it always gave, to the bit.

## A body that goes over its standing leg

By itself a body stays as low all the time as its longest step needs. That suits a deer or a stone; a person looked as if crouching, with 39 to 55 degrees of bend in the knee that carries. Each is a number of the `Gait`, off by default, and then the poses are as before to the bit:

- **`Upright`:** the body goes as high as the leg that stands allows, and is down in time for the one that lands. Its heel stays down until then.
- **`Trail`:** how much farther behind the hip than ahead of it a foot stands. A runner lands nearly under the body.
- **`Leans`:** how much of that comes from the slope. With 1 the body goes down as far at 15 degrees downhill as on the level [calc]. Not shorter strides: at a steady speed runners' are hardly shorter downhill, about 4% at 10 degrees ([review in a 2026 study](https://pmc.ncbi.nlm.nih.gov/articles/PMC13635875/)) [S].

There is no calculated run for people. One was built (#670) and had the right numbers, but recorded strides look better, so it went again. Without clips a person walks faster.

| A person, on the level | Published | Walk, 1.4 m/s [M] |
| --- | --- | --- |
| Knee at landing | 5 to 11 degrees ([1](https://pmc.ncbi.nlm.nih.gov/articles/PMC13429743/)) [S] | 13 |
| Knee that carries | about 20 as it takes the weight ([2](https://bmclab.pesquisa.ufabc.edu.br/wp-content/uploads/2023/07/Campos-2022-Kinematics-predictors-of-spatiotemporal-parameters-during-gait-differ-by-age-in-healthy-individuals.pdf)) [S] | 25, then 14 to 18 |
| Knee in the swing | about 60 [S] | 55 |
| Hips up and down | 4.4 to 4.8 cm, the body's middle ([3](https://www.rehab.research.va.gov/jour/04/41/6/orendurff.html)) [S] | 5.0 |

It is what a game without clips gets, and what a person falls back to, so arms, shoulders and hands are left plain.

**Both bones of a leg turn about the leg's own axis,** in one of two segments as in one of three. A shin that comes up past level behind goes past the pole its knee bends to; turned by that, it went half round about its own length in one Frame and wrung the skin at knee and ankle to a point.

**What hangs on a foot follows it.** Toes were left behind where the leg would hang straight, up to half a metre away, and drew the boots out.

## Going by clips

```csharp
var strides = new StrideClips(human.Skeleton, human.Names).Add(1.4f, walk).Add(3.0f, run);
var driver = new GaitDriver(human.Skeleton, strides);
```

A body with named bones goes by recorded strides ([clip-import.md](clip-import.md)): one clip each at a speed of its own. The gait stays the clock and says where feet stand on the real ground. Hips, back, arms and a leg's way through the air are the clips'. A body without clips moves as before, to the bit. Tested on people of four builds and a Stone Walker on two legs, on slopes up to 12 degrees and round corners, and on a horse and a hind by the horse's walk, trot and canter.

- **The clip is put on the body first,** and stride, time on the ground, landing places and hips are read off that. Laid under the gait's own plan of where feet go, feet landed 11 cm too far ahead and pulled the hips down at every step, 9 cm where 3 were recorded [M].
- **Between two speeds** the way on the ground and the time in the air are mixed, not stride and share. Those two asked for a longer way half way between than legs reach [M]. A body that stays between two speeds stays a mix.
- **Bigger bodies are slower at it:** a stride takes longer by the root of how much longer the legs are, as a longer pendulum swings slower. The natural speed of a clip goes up by the same root.
- **What a recording can't be right about is evened out** as it is put on: hips measured a few degrees out of level, one foot that stands some hundredths longer than the other, a middle that goes on evenly though the person slowed down and sped up within the stride. Each was 1 to 5 cm at a foot.
- **The clip's hips lead,** and legs are as straight as the clip's. While a heel is up, its foot rolls by a few degrees more or less for that: a leg that is nearly straight turns 0.1 m/s along it into about 36 degrees a second at the thigh [calc], and at the ankle nobody sees the difference.
- **A leg that is still too short** lifts its heel, by 2 cm at most, once the body is over it. Only the rest lowers the body, over a spring of about a stride. A foot in the air asks only for what its landing needs. A body too short in the leg for a clip at all, as a stone may be, goes with its hips that much lower from the start.
- **A foot is fitted, too.** Whoever was recorded has another heel and other toes. Turned up as far, ours held the ankle 1 to 3 cm too high as it lands and lifts, and bent the knee for it. No foot rolls past where its ankle is highest.
- **From lifting to landing** a foot goes over from where it stood to where it will stand, softly in place and speed, and lifts and lands between Frames.
- **Who turns** faces the new way only a moment after going there. So feet land where the body goes, also sideways, and one that is left out of reach then lifts, but never on the way straight on. Before that a runner who turned back crouched by 31 cm; now by 4 [M]. Recorded runners dip by 9 to 18 cm in a corner of 90 degrees [M].
- **Legs take turns, whatever happens.** A foot that lifts out of turn swings until its own time to land comes, or takes one quick step before that. When it just took a step, it landed too early, stood too long, was out of reach and lifted too early again: a runner who had turned once limped on for good, and one who ran down 12 degrees hopped on both legs, with every other number fine [M].
- **On a slope feet stand under the hips on average,** as somebody who keeps a steady pace has to. They make up for only a third of what the slope takes from a leg (`Gait.Leans` 0.35). With all of it, as for calculated gaits, the hips stay higher, but a runner's foot lands 6 cm ahead of the hips downhill, where it is 17 on the level, and they seem to fall [M].
- **What a viewer sees as abrupt** is not in the feet. So tests hold hips, thighs and the landing knee against the recording (`StrideClipsTests`): hips within 1 cm, pushes and changes of a thigh's speed no more than 1.5 times as hard, the knee within 10 degrees, for people of four builds, each at its own pace for the clip.
- **The trunk leans against the slope** by 0.7 of its angle, where a calculated walk has 0.35: a runner is recorded leaning 11 degrees ahead, and down 12 degrees he now leans some 5 [calc], 8 with the walk's share [M]. At 1.05 a walker tipped back.
- **On hooves** three things differ. The pastern goes as far as the clip's, without what evens out a person's heel: held to that, it stopped at 32 degrees and then turned by 22 in one Frame of 1/120 s. Of the many ways a leg of three bones reaches its foot it takes the clip's, so knee and hock open as traced, and what the ground asks of it besides each joint gives as far as it is bent: shared out alike, the straight knee a horse stands on trembled by 14 degrees. And a shoulder blade that the clip moves isn't turned by the gait as well.
- **Gaits whose feet land in another order** (walk, trot, canter) go over within a few strides: each leg moves its landing only while it is in the air. Moved while it stands too, going from trot to canter pushed the horse down by 3.1 g, now by 1.1, as its trot does by itself [M]. A hoof that is left behind meanwhile lifts early, and its leg bends to the side it does at rest. One that has just landed ahead, where a steep slope falls away, doesn't, or it would step twice.
- **On a slope,** on more than two legs, feet stand farther up it by 0.7 of what it takes from a leg, as the trunk lies along the slope. On the level a hoof that stands moves by 0.7 cm at most, and by 1.3 while the gait changes. Up and down 15 degrees it slides and hangs by less than 1 cm once the gait goes steadily, by less than 2 at 25 [M].
- **The body keeps up with a slope.** Its height follows its feet by a spring, which trails whatever rises or falls steadily: a horse cantering down 15 degrees rode 23 cm too high, more than it can sink, so its forelegs hung and slid, and a runner went up with his hips 13 cm too low [M]. So the height aims ahead by as much as it trails, and a foot in the air reckons with the way the body goes down or up until it lands. On a slope the body also stays a little lower all the time rather than come down at every step. Level ground is the same to the bit, and so is a body without clips.
- **Downhill neither shorter steps nor a lower chest** were built in: trotting horses take about 5% fewer strides downhill than uphill and brake twice as hard ([study](https://www.researchgate.net/publication/289934622_Kinetics_of_the_Forelimb_in_Horses_Trotting_an_Uphill_and_Downhill_Slope)) [S]; nothing measured was found on trunk or head.
- **Every leg stands equally long,** as a gait has one share for all (`Gait.Duty`). A horse's hind hooves stand for less of a walk than its fore ones, 0.57 and 0.65, and each is played as 0.61. Where a clip's legs differ by more, its longest leg is stretched: a leg close to straight then opens a knee that already folds.
- **Known limits:** faster than a fifth above the fastest clip it gets hard, at 5 m/s by a run made for 3 the hips are pushed by 2 g; list a faster one. A horse that trots over the top of a slope of 15 degrees is pushed by 1.4 g, where its trot on the level has 0.8 [M]. A hind told to canter down 25 degrees still hangs by 4 cm. No leaning into curves: that takes clips of their own.
- **Choose recordings of people built like the body.** One with other legs goes crouched by them.

## Sliding

On ice a body goes on without its legs: `CreatureMotion.Slides` takes its feet along as they stand ([ground-friction.md](ground-friction.md#a-slide-looks-like-one)).

## On what is no Surface

A gait takes its ground from an `ISurface`. A wall, a rock, a cart or a floor is none, so whoever stood there was drawn with their feet on the ground below. `RaisedGround` gives a gait, or `FeetOnGround`, the plane a body stands on instead, for as long as something carries it:

```csharp
var ground = new RaisedGround(surface);
driver.Advance(ground.Under(new FootPlace(body.ViewPosition.Offset, body.GroundNormal, body.Footing == Footing.Ground), seconds), motion, seconds);
```

- **From 15 cm over the Surface on** (`LeastHeight`): lower than that it is a step, and a body stands some centimetres off a steep Surface itself.
- **Tilted by the contact's normal,** eased, or a wall's rough stones would make it flicker. Steeper than 32 degrees (`MostTilt`) it is an edge the body touches, and the plane stays level.
- **Feet are set anew** as somebody gets onto such a thing and off it. Those of somebody who lands and stands still would stay below.
- **Known limit:** the plane goes on beside a top that is narrower than the body's stance, so one foot may stand in the air there.

## A knee that folds more than the elbow

A leg of three segments folds at both joints together (`ThreeBoneIk`). A hind leg does so evenly; a deer's foreleg folds more at the knee as it swings. `Leg.Fold` says how much more, 1 by default. Folded unevenly some limbs get longer again on their way: the joints stop there, and a share by which a leg would get longer as soon as it folds from rest is held short of that (the hind's forelegs would be at 2.9). It rises until 0.4 of the swing and is gone by 0.7: a leg that stands bends evenly, and one share for all of the swing opened the knee faster than an animal's. Held against Muybridge's elk (plate 692):

| Foreleg as it swings, in a trot | Elk | Even | The hind's, 2.25 |
| --- | --- | --- | --- |
| Knee at its most folded | 78 to 90 degrees | 118 | 98 [calc] |
| Fastest turn of a bone, a Frame at 60 | about 0.35 rad [calc] | 0.30 [M] | 0.34 [M] |

The rest is in when: the elk's knee is most folded at a third of the swing, hers in its middle, where the leg is shortest.

## A hoof under its pastern

A horse stands on a hoof that turns against the bone above it (`Leg.Hoof`); a deer in the sample is drawn with both as one. With a hoof the sole is the hoof's, and the driver sets it as it sets any foot. The pastern then stands on it:

- **Down under the weight** (`Leg.Gives`), most in the middle of the stand and not at all as the hoof lands and lifts. It goes by where the foot is under the body and by how much the body moves, so one that stands still stands as its Skeleton does.
- **Tucked in the air** (`Leg.Tucks`), at its most when the leg is folded most (`Leg.Fold`).
- **It rolls later:** a hoof lies flat until the body is 0.4 of the way behind it, not 0.3.

**A body tilts about the point over its feet,** not about its first bone, if it has more than two legs. For the hind that is the same place. A horse's first bone is its pelvis: on a slope of 12 degrees its chest would be lifted 8 cm too far off its forelegs [calc].

## A stride longer than the legs reach

A walk needs more than two straight legs, too: a deer's body would sink by a third of a metre at every step if its feet stayed flat and its trunk stiff. What real ones do keeps it up, together:

- **The foot rolls over its toe** (`Gait.Roll`, `Leg.Toe`): the heel rises about a toe that keeps its place, and the ankle comes along.
- **It lands on its heel** (`Gait.Strike`, `Leg.Heel`), toes up, and goes flat as the body comes over it: the same for the leg ahead. A person's, not a deer's, which walks on its toes.
- **The shoulder blade swings with its foot** (`Leg.Blade`) and carries the shoulder along.

All go by how far the body is ahead of the foot, not by the phase as arms do (`Gait.Swings`): a foot stands for more than half the stride, so a blade that swung by the phase would be on its way ahead again when the foot needs it furthest back. It also means that a creature that stops stands square by itself. All are off by default: a stone lies flat until it lifts.
