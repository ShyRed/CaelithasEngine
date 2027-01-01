# Long hair

Status: built for animals: a horse's mane, forelock, tail and fetlocks, a donkey's upright mane (M4 slice B9, piece 3) · Packages: `CaelithasEngine.Procedural` (`Creatures/`: `HairPlan`, `HairGenerator`; `MaterialTemplate.Hair`), `CaelithasEngine.Animation` (`ChainPlan.Of`)

A **Hair Plan** says where long hair grows on an animal, how it lies and how it swings. A Generator lays strips of it over the animal's skin, as a mesh of its own. The short coat is the [Coat's](animals.md) and its texture's.

## What a game does

```csharp
HairBundle hair = new HairGenerator().Generate(new HairRecipe(horse, HairPlan.BlackForestHorse, coat), context);
MeshBundle body = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(horse, coat) { Hair = HairPlan.BlackForestHorse }, context);
var driver = new GaitDriver(hair.Skeleton, strides);
var swings = new SwingingChains(hair.Skeleton, hair.Names, ChainPlan.Of(animal, hair)!, seed);

// Each Frame, last of all; the body takes its own bones, which are the first.
swings.Apply(driver.Pose, gravity, wind, seconds);
bodyMesh.SetPose(driver.Pose.Bones[..animal.Skeleton.Bones.Length]);
hairMesh.SetPose(driver.Pose.Bones);
```

The material is a cut-out of `MaterialTemplate.Hair`, `DoubleSided` and `Foliage`, so that light comes through from behind.

- **A game sets,** tuft by tuft (`HairTuft`): the part it grows on, where along and around it, length at both ends and in the middle, how it thins out, how steeply it stands and how soon it falls, to which side, locks, waves, colour at root and tip, and the chains it swings by.
- **Unlike uses:** the horse's mane of 0.6 m that falls to one side and swings; the donkey's of 8 cm that stands on end and has no bones, with a brush at the tail's end alone (`TestAnimals`). A lion's mane or a cow's tail are other numbers.
- **Optional:** an animal without a Hair Plan is what it was, to the bit, and pays nothing.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| A mesh beside the body | With the animal's bones first and unchanged, its own after them, as a [cloak's](cloaks.md) | Bones and gait are Gameplay Output, hair is look only |
| Laid by falling | A strip leaves its root, gives way to its weight step by step and slides along the skin | It fits any plan without a painted place |
| Roofed | What grows higher up lies over what begins below it | In any other order roots showed on top of other hair as small rectangles |
| Strips run side by side | All strips of a tuft have their rows as far from where the hair parts, closer together at the root, and lie off the skin by metres, not by a share of their length | Straight pieces of unlike length cut through each other on a round neck and showed as torn steps. It also takes a tenth fewer triangles |
| Nothing is lifted | A strip that an ear or a horn would lift isn't grown | It lay over the ear like a ribbon |
| What falls to one side grows on that side | Not across the whole crest | From the far side it climbed over the crest in loops |
| Lit as the shape it lies on | Normals mix the strip's own with the skin's | Each strip lit as a card, a mane looks like a stack of paper |
| Core | What the plan already shapes as hair, a tail or a cropped mane, is drawn thinner beneath (`HairTuft.Core`) | It closes the gaps between strips |
| Short tufts begin in the coat | `FromCoat`: the root takes the coat's colour at that place | A fringe over a hoof looked like a cuff |
| Strands | One tile, 0.2 m wide; only its upper half is hair | A tile repeats: what thins out over all of it comes back to the root |

## How it swings

By the same chains as everything else ([swinging-chains.md](swinging-chains.md)), each strip on the two nearest ones; the farther from its root, the more.

- **A tail** has bones by the animal's plan. With long hair it takes the wind (`LooseHair`).
- **A chain is as long as the longest hair on it.** What reached past the end of a shorter one went through the neck.
- **A bone keeps off the body by as much as the hair about it is thick,** 2 cm for a mane and what nine tenths of a tail's strips reach, **but no farther than it hangs at rest** (`HairChain.Radii`). Thinner, wind from behind pressed the tail 7 cm into the thighs and a side wind of 14 m/s a tenth of the mane into the neck. Thicker than its place at rest, it was pushed all the time: the crest broke into steps, and the tail hung in an S.
- **Held firmly at the root** (`PullBack` 4.4 for the mane). At 1.5 the chain beside the ear slipped over the crest as she turned her head in a storm, stayed on the other side, and what hung between it and the next went through the neck.
- **A chain falls as finely as its strips** and has its bones along that way. Laid in as many steps as it has bones, hair that falls soon went straight through the neck.
- **Bones as short as the skin is curved.** With two for a forelock the straight bone cut through the brow, was pushed out, and the forelock stood up like a crest. Four do.
- **Capsules fill the flat sections** of all parts the chains can reach, each as thick as fits inside the body. Too thick, they lift hair that lies on the skin; too thin, hair sinks in.
- **Strays that fall to the other side** go with the skin: a chain on this side would pull them through the neck.

## Quality

A horse's hair has 6,900, 2,600, 770 and 230 triangles in its four Detail Levels, with fewer and wider strips from level to level. Low draws the coarser ones from nearer by, with the same chains. For Ultra `HairRecipe.Fineness` gives up to twice as many strips, each half as wide.

## Cost

On the RTX 5090 at 2560 × 1440, standing in the meadow in a wind of 7 m/s, with and without hair by turns, two rounds in one launch [M, 2026-12-31]:

| | GPU: shadows, posing, views, culling | Main thread, p50 |
| --- | --- | --- |
| One horse, High / Ultra / Low | +0.03 / +0.05 / +0.11 ms | +0.14 / +0.18 / +0.12 ms |
| Ten horses, High / Ultra / Low | +0.05 / +0.06 ms / no fair pair | +0.8 / +1.1 / +0.6 ms |

The card's clock wandered between windows, so these are the passes that hair touches, and at Low the ten horses can't be compared at all. On an integrated GPU it isn't measured. **Swinging is what costs,** and it is open: M4 has 0.05 ms of the main thread for horse and rider together ([m4-horse.md](../plans/m4-horse.md#budget)), and hair alone takes three times that.

- **Where it goes, best guess:** the exact tests of bones against capsules. Hair lies on the body, so nearly every bone is close to several, in both rounds of both steps. The same joints without shapes would take about 0.01 ms [calc, [swinging-chains.md](swinging-chains.md#cost)]. Halving the capsules hardly helped, as it is the near ones that count. Nobody has profiled it yet.
- **The way out, a step of its own:** let only near bodies swing, and give the chains of several bodies to the workers side by side. A cloak gains by it too.
- Until then a game lets only the near ones swing: without `Apply`, hair goes with the bones it hangs on.

## Known limits

- **Pressed on by a storm, some still sinks in:** in a side wind of 14 m/s some 0.6% of a mane goes 1 to 3 cm into the neck, and single strips of the tail up to 7 cm into the legs. In gaits and usual wind it is under half a percent.
- **Strips don't push each other,** and hair doesn't meet a saddle or a rider yet.

- **A dark, grainy edge under moving hair:** [contact shadows](contact-shadows.md) take a strand for 30 cm thick and shade the skin close behind it in full. Without them it is gone; the render scale and the shadow map have no part in it.

## Tests

`HairTests` (`Slow`): the horse's real strips against her real skin, standing in the wind and in three gaits, and the donkey's mane. `HairGeneratorTests`: the same bits twice, lighter from level to level, a part that is missing is refused.
