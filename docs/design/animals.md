# Animals

Status: a red deer hind and her coat (M4 slice B5) and a horse's body and strides (B9, pieces 1 and 2) are built; long hair and tack have pages of their own ([hair.md](hair.md), [tack.md](tack.md)) · Package: `CaelithasEngine.Procedural` (`Creatures`) · Part of [creatures.md](creatures.md)

How an animal's bones, skin and coat come from a Body Plan. How it walks is in [gaits.md](gaits.md), and what grazes together in [herds.md](herds.md).

## From a Body Plan

An `AnimalPlan` is one kind of animal as numbers alone: parts with their cross-sections as a side view shows them, joints, which parts are legs, mass and gait. Another kind is another plan, not other code: the tests hold a lean one on long legs (`AnimalPlan.RedDeerHind`), a horse (`AnimalPlan.BlackForestHorse`), a donkey and a barrel on short legs without shoulder blades to the same rules. All lengths are shares of the shoulder height, so a Recipe sets size, girth, how much single ones differ, and gravity.

- **What hangs loose** is a part's `Loose`: how fast it comes back to its place and how fast a swing dies out. The hind's tail and ears have it; by default a part is stiff. `ChainPlan.Of(animal)` makes a Chain Plan of it ([swinging-chains.md](swinging-chains.md)), which goes over the gait's pose last. For looks alone: bones, gait and colliders don't know of it.
- **Two Generators, one Recipe.** `AnimalGenerator` makes bones, names, gait and what others run into in microseconds: Gameplay Output, with golden hashes. `AnimalMeshGenerator` makes the Posed Mesh in four Detail Levels in 1.6 to 3 s of a worker: look only, so an Authority never waits for it.
- **The mesh** is one closed surface, a Loft a part, blended where they meet ([shapes.md](shapes.md)). Legs grow out of the trunk without a seam, which tubes pushed into one another don't.
- **Bone Weights are worked out, not painted:** which part made a place and how far along it that is say which bones it hangs on. Where a part grows out of another, the one below gives way, or the trunk would hold half of a thigh back. A part of a pair has no say beyond the middle of the body, or the trunk between two legs would join each to the other's bones.
- **A coat is data too** (`AnimalCoat`): one colour and zones on the plan's parts, each from where to where along and around it. It is look only, so it isn't in the `AnimalRecipe` but beside it, in the `AnimalMeshRecipe`. It becomes vertex colours, a few centimetres fine on a deer. What is finer comes from the material, a grey to multiply it by: `MaterialTemplate.Fur` for a deer's tufts, `MaterialTemplate.SleekFur` for a horse's or a cow's short, shining hair. A small thing with a colour of its own, such as an eye, is a part of the plan without a joint.
- **One differs from the next** by the Seed: height by up to 6% either way (`AnimalRecipe.Variety`), girth by 14% (`GirthVariety`), and the coat in brightness and between the coat's own colours and another end (`AnimalCoat.Other`), redder to greyer for a hind. That spreads their weights by 12 to 14% about the mean, as measured herds' ([Mesola, 76 kg, SD 10.5](https://www.tandfonline.com/doi/pdf/10.1080/11250003.2014.895432)) [S]; a test holds it.
- **Hair lies along each part:** the mesh's texture coordinates run from a part's first Station to its last and around it (`MeshBundle.WithUvsAlong`), so the fur's texture goes down the legs and along neck and back. At least nine tenths of the skin show it at half to twice its size, at the two finer Detail Levels. Where two parts meet it breaks off and turns within one triangle: not seen from 3 m, and there to be found from nearer. `AnimalCoat.MetresPerTile` sets the size, 0 leaves the coordinates out.
- **How fine it is** the `AnimalMeshRecipe` says (`Fineness`): 1 has 8,000 triangles near by, enough for a deer 10 m off. One stands beside a horse, so it has 1.6 and 20,000. The coarser Detail Levels grow along, the last one less.
- **The weight is checked:** without its coat, 2 cm on a deer and half a centimetre on a horse, a plan's body holds as many litres as it has kilograms, 15% less to 10% more. A side view alone doesn't show it: the first hind fitted three photographs and held 167 litres.

What to keep to in a plan:

- **End a trunk bluntly,** at nearly its full height, and let its round end close it. That end is as long as the trunk is thin there: the horse's rump and chest first reached 5 cm too far. A trunk that tapers to a point looks nearer to the neck around it than it is, and the blend swells to a collar there.
- **Begin a leg small and deep** inside the trunk. A leg ends flat at both ends, so a wide beginning shows as a shelf over the thigh.
- **Reach** is how far a joint pulls the surface around it along: 0.15 to 0.2 of the height at a hip, or the flank folds sharply before the thigh.

The red deer's summer coat is set by photographs, none of them calibrated, so only relations count: red : green : blue of the back 0.54 : 0.27 : 0.19 and 0.56 : 0.27 : 0.17, the neck 1.15 to 1.26 times as bright as the back and greyer, brightness within the back varying by 41 to 54%, and the back 0.6 and 0.95 times as bright as green grass beside it.

## A horse, and what it brought

All of it is data, off by default: the hind's and the barrel's bones, poses and meshes are what they were, to the bit.

- **A hoof is a bone of its own** (`AnimalLeg.Hoof`, `Leg.Hoof`). It lies flat while it carries, and the pastern over it goes down under the weight (`Gives`); in the air it is tucked under (`Tucks`). In one piece with the pastern it cost 4 to 5 cm at the fetlock when a horse's walk was traced ([gaits.md](gaits.md#a-hoof-under-its-pastern)).
- **The right foot lands when it says** (`AnimalLeg.Right`, `AnimalGait.Right`), for a canter, a gallop or a limp. Left out, half a stride after the left.
- **A trunk of several bones** is only more joints in the plan. The horse has pelvis, loins and chest, in this order: legs, neck and tail hang on whichever is nearest. Traced strides bend them ([gaits.md](gaits.md#going-by-clips)); its calculated gait doesn't.
- **A crest** (`AnimalPart.Crest`) is a part without bones that lies along another and bends with it: a cropped mane on a neck, spikes on a back.
- **Hollows** (`AnimalPart.Hollows`) are taken out of a part and all it grows on: ears that are open, nostrils. A coat colours what one sees in them (`CoatZone.IsInside`). Their walls have to be two cells of the mesh thick, so each says how fine a mesh it needs, and a coarser one is made without it.
- **Eyes near by** (`AnimalEyes`, `AnimalEyeGenerator`) are a mesh of their own on the head's bone, as an eyelid is finer than the skin's cells of 9 mm: a wet ball with iris and pupil, and two lids that run out into the skin. Nearly black, so what makes it alive is what it mirrors: the sky, the sun in one spot, and the wet line along the lower lid, which faces the middle of the eye all around. Three numbers place them on any plan: how far ahead, how high, how large. The dark bump that stands for an eye from farther off is sunk beneath, and the head gets a socket, or its coarser skin would stand before the ball (`AnimalMeshRecipe.Eyes`). The lids wear the coat's texture. 2,800 triangles near by, then 1,000, 300 and 160, in two materials, so two draws more than without. A game gives them to the animals near the camera; the bump does for the rest. The lids stand as `Above` and `Below` say; a blink would move them and isn't built.
- **How the skin bends at a joint** (`AnimalJoint.Bend`, `Later`): over how many sections, and how much later behind than in front. One number for all of them suited the hind, but left a dark crease behind the horse's thigh and crumpled skin under her breast. The side a joint folds towards gives way later: behind at a stifle, in front at an elbow. A wide bend has a price, as it thins the limb: at 1.5 sections the forearm lost a third.

**The hollow under the breast is a horse's own.** On the plates it is 11 to 13 cm deep where a raised foreleg begins; here it is 5 to 14. Still off: the point of the shoulder travels 14 cm ahead on the chest, as blade and upper arm carry the whole step, so the breast stands out like a ball. A lower pivot for the blade moves it up instead of ahead.

**Pasterns are as flat as they should be.** They look so, but fetlocks lie within 3 cm and 3 degrees of the plates' while a horse walks, and bones are as long as there. Standing, the fore fetlock is 2 cm lower than in one photograph; the hair at the fetlock fills that place.

**How a horse is told from a deer in numbers** ([research](../research/horse-and-riding.md)): the lower legs are shorter and thicker, the chest is about half of the height, the head hangs steeper, and the croup is a little higher than the withers. The outline is read off side photographs of a Black Forest horse, and the leg's bones are within 5% of measured ones, which a test holds. The breed weighs 500 to 600 kg at 1.48 to 1.56 m ([Wikipedia](https://en.wikipedia.org/wiki/Black_Forest_Horse)) [S], so the plan has 150 kg at 1 m, about 500 at 1.5; the hind has 80.

**The foreleg decides whether it can walk.** It is nearly straight at rest, so a blade that turned about its top, as the hind's does, lifted the shoulder as the leg reached ahead, and the body sank by 8 cm at every step. A blade turns about a point in its upper third. With that, and the elbow further back, it is under 3 cm.

**Two coats,** as the breed has both: `AnimalCoat.ChestnutPaleLegs`, which the maintainer chose for the sample (2026-12-31), and `AnimalCoat.ChestnutDarkLegs`. The mane's and the tail's shapes are plain ones for an animal without a [Hair Plan](hair.md).
