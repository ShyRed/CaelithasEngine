# Gaits

Status: built (M4 slices B2, B4 and B6) · Packages: `CaelithasEngine.Animation` (`GaitDriver`), `CaelithasEngine.Procedural` (`Gait`) · Part of [animation.md](animation.md)

How a body on two to eight legs walks, trots and runs without a clip, from its Generator's numbers. How a creature is made is in [creatures.md](creatures.md#the-walk), which also has the walk step by step.

The creature Generator returns a `Gait` ([procedural.md](procedural.md#creatures-vehicles-buildings)): cycle time at a reference speed, stride length from leg length, a phase offset per leg (so 2, 4, 6, 8 or more legs all work; a trot, a walk and a gallop are different offset tables), duty factor (stance fraction), body bob and sway amplitude, and speed thresholds between gaits. The `Gait` is bit-exact with the Recipe.

At runtime a `GaitDriver` keeps one phase per entity and advances it by distance, so feet do not slide: stance feet move back at body speed, swing feet follow an arc scaled by stride, legs solved in closed form (`TwoBoneIk`, `ThreeBoneIk`) and snapped to the Surface. Body bob and roll come from the same phase. The physics side stays a capsule driven by speed and turn ([physics.md](physics.md#vehicles-mounts-and-the-seat-model)); leg motion is visual only.

## From one gait into another

A `GaitDriver` takes one gait or several, slowest first: a walk and a trot, a walk and a run. Each says from which speed the next takes over (`Gait.Until`) and below which it goes back (`Gait.Least`).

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
- **`Kick` and `Late`:** a foot that comes up behind until the lower leg is level, and goes ahead late.
- **`Swing.Held`:** what a bone swings about: bent elbows, a trunk that leans.

| A person, on the level | Published | Walk, 1.4 m/s [M] | Run, 3 m/s [M] |
| --- | --- | --- | --- |
| Knee at landing | 5 to 11 degrees ([1](https://pmc.ncbi.nlm.nih.gov/articles/PMC13429743/)) [S]; run 13 | 13 | 14 |
| Knee that carries | about 20 as it takes the weight ([2](https://bmclab.pesquisa.ufabc.edu.br/wp-content/uploads/2023/07/Campos-2022-Kinematics-predictors-of-spatiotemporal-parameters-during-gait-differ-by-age-in-healthy-individuals.pdf)) [S]; run 43 to 46 | 25, then 14 to 18 | 33 |
| Knee in the swing | about 60; run 87 to 89 [S] | 55 | 94 |
| Hips up and down | 4.4 to 4.8 cm, the body's middle ([3](https://www.rehab.research.va.gov/jour/04/41/6/orendurff.html)) [S]; run 7.7 | 5.0 | 6.9 |

They are the base that ready-made clips are to ride on (maintainer, 2026-12-30), so arms, shoulders and hands are left plain.

**Both bones of a leg turn about the leg's own axis,** in one of two segments as in one of three. A shin that comes up past level behind goes past the pole its knee bends to; turned by that, it went half round about its own length in one Frame and wrung the skin at knee and ankle to a point.

**What hangs on a foot follows it.** Toes were left behind where the leg would hang straight, up to half a metre away, and drew the boots out.

## A knee that folds more than the elbow

A leg of three segments folds at both joints together (`ThreeBoneIk`). A hind leg does so evenly; a deer's foreleg folds more at the knee as it swings. `Leg.Fold` says how much more, 1 by default. Folded unevenly some limbs get longer again on their way: the joints stop there, and a share by which a leg would get longer as soon as it folds from rest is held short of that (the hind's forelegs would be at 2.9). It rises until 0.4 of the swing and is gone by 0.7: a leg that stands bends evenly, and one share for all of the swing opened the knee faster than an animal's. Held against Muybridge's elk (plate 692):

| Foreleg as it swings, in a trot | Elk | Even | The hind's, 2.25 |
| --- | --- | --- | --- |
| Knee at its most folded | 78 to 90 degrees | 118 | 98 [calc] |
| Fastest turn of a bone, a Frame at 60 | about 0.35 rad [calc] | 0.30 [M] | 0.34 [M] |

The rest is in when: the elk's knee is most folded at a third of the swing, hers in its middle, where the leg is shortest.

## A stride longer than the legs reach

A walk needs more than two straight legs, too: a deer's body would sink by a third of a metre at every step if its feet stayed flat and its trunk stiff. What real ones do keeps it up, together:

- **The foot rolls over its toe** (`Gait.Roll`, `Leg.Toe`): the heel rises about a toe that keeps its place, and the ankle comes along.
- **It lands on its heel** (`Gait.Strike`, `Leg.Heel`), toes up, and goes flat as the body comes over it: the same for the leg ahead. A person's, not a deer's, which walks on its toes.
- **The shoulder blade swings with its foot** (`Leg.Blade`) and carries the shoulder along.

All go by how far the body is ahead of the foot, not by the phase as arms do (`Gait.Swings`): a foot stands for more than half the stride, so a blade that swung by the phase would be on its way ahead again when the foot needs it furthest back. It also means that a creature that stops stands square by itself. All are off by default: a stone lies flat until it lifts.
