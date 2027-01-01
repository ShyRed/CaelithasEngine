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

The material is a cut-out of `MaterialTemplate.Hair`, `DoubleSided`, `Foliage`, so that light comes through from behind, and `Thin`, so that a strand doesn't shade the neck behind it as a solid thing would ([contact-shadows.md](contact-shadows.md)).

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
| A mane that falls to one side has hair on the other | One tuft of very uneven strands, on chains that hang (`Hangs` 0.7). It begins under the mane beyond the crest | The smooth core beneath showed there as a grey ridge, and strips that began on this side as a row of roof tiles. In locks with gaps the strands stood out as a comb on a bent neck |
| Dense hair where the neck leaves the withers | A tuft of its own over both sides, without chains, 0.2 to 0.4 m long | The skin there is drawn out to four times its length as she grazes: a line of hair was left. Chains drew it under the skin, and shorter hair didn't get over the broad top |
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
- **It goes on hanging on a neck that goes down** (`HairSwing.Hangs`, `ChainJoint.Hangs`): chains swing about the pose, and a pose that only bends the neck would have the mane stand off it like a comb. 0.9 for the mane, which then hangs 9 to 15 degrees from plumb on most of the neck; on the photograph of a grazing horse it falls straight down, and at 0.6 it slanted back by 40. 1 for the forelock. With her head at the grass 0.9% of a horse's hair is over 1 cm inside her; without it 5%.
- **Strays that fall to the other side** (`HairTuft.Astray`) have no chains and go with the skin, as a chain on this side would pull them through the neck. On an animal that grazes they stood back into the foreleg, so the horse has none: what falls to her left has chains of its own.

## Quality

A horse's hair has 8,600, 3,100, 900 and 300 triangles in its four Detail Levels, with fewer and wider strips from level to level. Low draws the coarser ones from nearer by, with the same chains. For Ultra `HairRecipe.Fineness` gives up to twice as many strips, each half as wide.

## Cost

On the RTX 5090 at 2560 × 1440, standing in the meadow in a wind of 7 m/s, with and without hair by turns [M, 2026-12-31]: the GPU takes 0.03 ms more for one horse at High, 0.05 at Ultra and 0.11 at Low, and 0.05 to 0.06 for ten. These are the passes that hair touches, as the card's clock wandered. On an integrated GPU it isn't measured.

**The main thread,** walking horses at High in the same wind, each count between two measurements without any [M, 2027-01-01]:

| Above no horse | 1 | 4 | 16 | Each one more |
| --- | --- | --- | --- | --- |
| Without hair | 0.075 ms | 0.110 ms | 0.253 ms | 0.012 ms, nearly all of it the gait |
| With hair | 0.123 ms | 0.262 ms | 0.901 ms | 0.052 ms, of which swinging is 0.035 |

- **About 0.06 ms is paid once a Frame,** by whatever moves, and not by each body.
- **Where the swinging goes,** timed part by part in a tool, 0.037 ms a Frame of 1/60 s: two thirds are the capsules (looking for near ones 0.007, pushing out 0.010, and what follows from it), a quarter wind and weight (0.011).
- **Only near bodies swing** ([swinging-chains.md](swinging-chains.md#far-off)): with that, sixteen horses at 28 to 37 m take 0.35 ms instead of 0.87.
- An earlier figure of 0.14 ms for one horse's hair was too high: workers made meshes while it was measured.

## Known limits

- **Pressed on by a storm, some still sinks in:** in a side wind of 14 m/s some 1% of a mane goes 1 to 3 cm into the neck, and single strips of the tail up to 7 cm into the legs. In gaits and usual wind it is under half a percent.
- **Strips don't push each other,** and hair doesn't meet a saddle or a rider yet.


- **Fine notches along the top of the crest,** from about a metre away, where the strips begin that fall to the other side. Starting them farther over made it worse, as they then stood off the narrow crest. It needs another way for strips to begin.

## Tests

`HairTests` (`Slow`): the horse's real strips against her real skin, standing in the wind and in three gaits, and the donkey's mane. `HairGeneratorTests`: the same bits twice, lighter from level to level, a part that is missing is refused.
