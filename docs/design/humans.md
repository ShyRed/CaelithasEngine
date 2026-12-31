# Humans

Status: body, Skeleton, tight and loose Garments and Detail Levels built, a traveller in tunic and hood seen from behind and a guard in a helm in the sample ([ADR 0026](../adr/0026-human-generator.md), [ADR 0027](../adr/0027-human-content-rule.md)); the first stage is M4's slice B8 ([plan](../plans/m4-person.md)) · Packages: `CaelithasEngine.Procedural`, the import in `tools/CaelithasEngine.Cook`

A **Human** is a person from the human **Generator**: a real body from sliders, on a Skeleton, dressed in Garments. How it moves is [animation.md](animation.md)'s, how it bends [posed-meshes.md](posed-meshes.md)'s, what stops it [characters.md](characters.md)'s.

## Content notice

The engine has no opinion on nudity, body shape, gore or age ratings. **What a game shows, whether it is legal where it is sold and how it is rated is that game's own responsibility.** The engine ships no sexual content, and one rule is fixed: such content, once a game adds it, is never bound to a body below the adult age ([ADR 0027](../adr/0027-human-content-rule.md)).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Base | MakeHuman's mesh and shapes, CC0. No code of theirs, which is AGPL and GPL | The only free data with a whole body, sliders and weights that a game may sell |
| Proportions | By the joints: height, legs, arms, shoulders, hips, head | Movements fit by bone lengths, and nothing is stored |
| Flesh | By MakeHuman's shapes: female to male, muscle, weight | What joints can't do |
| Skeleton | Our own, with VRM's names, 48 bones at first; later ones are added at the end | Clips, masks and Garments bind by name, and an old clip fits a later body |
| Base data | Packed at import into one Asset with the Provenance of each source file | A Generator reads no text files, and no licence is lost |
| Clothes | Garments, in layers; what they cover isn't built | Nothing pokes through, and hidden triangles cost nothing |

## Data

- **In the package:** `engine/humans/body.bin`, 0.46 MB inside `CaelithasEngine.Procedural`, read the first time somebody makes a Human. Packed by `Cook --human-base <MakeHuman's data> --source <address and commit> --out <assets folder>`; the same files give the same bytes. `provenance-human-body.json` beside it lists all 27 with hash, licence and owners, and ships with the notices.
- **Taken in the first stage:** the base mesh, 24 shapes of grown-ups (6 for the base forms, 18 for muscle and weight), the default skeleton and its Bone Weights. Each names CC0 in the file itself.
- **The import takes files by a list of names,** and looks for the licence in each. A folder that holds a genital, bulge or pregnancy shape, or a child's, is refused by the file's name, and the mesh's hidden helper for genitals is dropped.
- **Hidden helpers it keeps:** a skirt and tights that follow every slider, for Garments, the eyes, and the marks the joints are worked out from. Hair, teeth, tongue and lashes are left out until a face is open.
- **Weights** stay those of MakeHuman's 163 bones. The Generator adds them up onto ours, so more bones of ours need no new import.
- **Whole numbers:** places in tenths of a millimetre, weights in thousandths. All that is made from them can be the same on every machine.
- **Ancestries** are an even mix of the three MakeHuman has, made at import, with no slider. One needs a neutral name first (ADR 0026).
- **Age:** about 25 years only.

## The Generators

```csharp
var recipe = HumanRecipe.From(height: 1.85f, Seed.From(3)) with { Male = 1, Muscle = 0.8f, Shoulders = 1.06f };
Human guard = new HumanGenerator().Generate(recipe, context);
MeshBundle mesh = new HumanMeshGenerator().Generate(new HumanMeshRecipe(recipe, HumanLook.Traveller), context);
```

- **Two, as for animals:** `HumanGenerator` makes bones, names and gait in milliseconds. They are Gameplay Output, exact, with golden hashes. A person has one calculated gait, a walk ([gaits.md](gaits.md#a-body-that-goes-over-its-standing-leg)); a run comes from recorded strides ([gaits.md](gaits.md#going-by-clips)). `HumanMeshGenerator` makes the Posed Mesh in four Detail Levels, look only, so an Authority never waits for it.
- **What a game sets:** height, female to male, muscle, weight, length of legs and arms, width of shoulders and hips, size of the head, gravity, and how much people with the same numbers differ. No number does nothing: there is no age, as everybody is about 25.
- **46 bones** with VRM's names, plus two lids for each eye. Middle, ring and little finger share three. More are added at the end.
- **At rest the arms hang down.** MakeHuman's stand out; they are turned down about its own 163 bones, and so are fingers and legs.
- **20,000 triangles, then 8,000, 2,500 and 900.** Low starts at 8,000 and goes on to 2,500 from about 3 m, as it takes coarser levels earlier everywhere. Eyes and brows would be lost there, so that level borrows them from the finer one: some 100 triangles, laid 2 mm in front of its own face. What a border between two Garments, an iris or a brow is worth to the simplifier is said in the vertices' alpha ([posed-meshes.md](posed-meshes.md#decisions)); the eyes are a part and a material of their own, or their few triangles would go first.

## Garments

- **Everybody is dressed.** Where nothing worn covers hips or chest, the Generator puts plain underwear on. There is no switch for it.

- **Loose ones** (`LooseGarment`: a tunic with its belt, a scarf, a hood with its cape, or a game's own coat) are sewn of pieces. Each (`GarmentWrap`) is a sheet round a line of bones, at the skin's distance and some room, with folds that a game sets along it. The pieces are pushed into one another and not joined. Loose ones lie over all tight ones.
- **How a piece finds the skin:** ring by ring it takes the outline that a string pulled round the body would have, evened out from ring to ring, so it spans the armpit, the small of the back and the gap between the legs by itself.
- **Folds come in kinds a game sets apart:** long folds, gathers as a belt draws them, creases round an arm on the side where it bends (`Creased`), and folds that run out from a place that holds the cloth, such as an armpit (`GarmentPull`). They stand out in the shape, and it is darker between them. What is narrower than 3 cm belongs in the material.
- **Hollows along it** are spanned on demand (`Spanning`): a scarf hangs from the nose over the chin to the collar, so no mouth shows.
- **What moves it** is what moves the six nearest points of the skin, which need no list by hand and fit every body.
- **What loose cloth hides isn't built:** a point of the body that lies well under it is dropped after the body was reduced as a whole. Cloth is laid first in every Detail Level and counted, and the body gets the rest of the budget.
- **Tight ones** (`Garment`: shirt, hose, boots, gloves, cap, or a game's own, such as a bandage) are the body's own skin, moved out by their thickness. A Garment names stretches of bones; its edge is cut there through the triangles and gets a hem, so the whole stays one closed mesh. Each lies on what is under it.
- **Bridging** says how wide a hollow a tight one spans. Without it a boot shows every toe. A hollow is drawn onto its rim, and the rest evened out over that width, as if a ball of that size had rolled over it.
- **Worn over others** (`LooseGarment.IsOuter`): a cape or a coat lies on the loose clothes before it, and what it hides of them isn't built. A scarf and a tunic aren't: they are pushed into each other at the neck.
- **A hood** is a wrap with an opening in front (`Opening`) and a peak drawn back (`Peak`), over the same cape that can be worn alone (`Garment.Hood`, `Garment.Cape`). Close to limbs a cape gives way to them, so an arm that swings back takes its edge along. The two coarsest levels have a row halfway from peak to brow: without it the cloth cut through the round of the head, and the cap showed over the brow at Low.
- **What moves out from under a Garment is built all the same** (`Bared`): the arms under a cape, and whatever lies under a part of it that they move.
- **A helm** is no Garment but a stiff mesh of its own on the head's bone ([helms.md](helms.md)). `HumanLook.Helm` says which one, and nothing inside it is built.
- **What a Garment is made of** (`Garment.Material`, or a piece's own) is a material slot: cloth, leather, or a game's own from 3 on. All of one material is one draw, so a traveller takes three: cloth, leather with the skin, eyes. The colour comes with the mesh, and the textures are grey (`MaterialTemplate.Wool`, `MaterialTemplate.Leather`), so any number of people in clothes of any colour share them. The sample's guard wears a quilted collar in slot 3 (`MaterialTemplate.Quilted`): tubes 3 cm wide belong in the material, as the coarse levels would lose them in the shape.
- **The threads follow the cloth:** a loose Garment's texture runs round it and along it, a tight one's is laid from six sides, as a tight one has no way of its own.
- **A skirt** hangs on the hips and both thighs, each side on its own by up to 0.82, and has no bones of its own. Cloth isn't simulated. A [cloak](cloaks.md) hangs on bones of its own. A skirt that swings later would need some too, added at the end of the Skeleton, moved by [swinging chains](swinging-chains.md) that keep off the thighs.
- **A loose Garment asks only for points on a skin and what each hangs on** (`GarmentForm`), so one without a body works too: a scarecrow of two sticks wears the same tunic.

### Next to MakeClothes

[MakeClothes](../research/human-movement-and-dress.md#makeclothes-and-its-garments) is the tool people make MakeHuman's clothes with, in Blender. Its code is GPL and stays unread; its method is public.

- **What our fitting takes over:** the thought that cloth moves as the nearest points of the body do, and that the body's faces under it are left out.
- **What is ours:** the shape comes from a Recipe, not from a modelled mesh, tight clothes are the body's own skin, and what is hidden is found, not listed.
- **A finished Garment is data of the same kind:** its points, three points of the body and an offset for each, what sizes the offsets, the faces it hides, its layer, its triangles and texture coordinates. Beyond that ours holds the Bone Weights and the Detail Levels, which `.mhclo` has no place for.
- **So an importer for `.mhclo` files can be a small optional part of Cook later,** for games whose artists make clothes in Blender. It would have to work out Detail Levels, and take the material from glTF rules or the game. Not planned; the format above is only kept open for it.

## Cost

One person seen from 3 m behind, walking through the meadow at Low on an AMD integrated GPU (RDNA 2), 1280 × 720, with against without in one launch (2026-12-30): +0.17, −0.17 and +0.16 ms of GPU a Frame on 26.2, shadow included [M]. That is no more than the rounds differ by themselves. At that distance Low most likely drew the level of 2,500 triangles, not that of 8,000. The shadow pass took +0.10, −0.02 and +0.05 ms, the shading of solid things 0.01 to 0.04 more and that of grass, which the person hides, 0.04 less. Making the first person's bones takes about 0.1 s, as the base body is unpacked, and 1.5 ms after that; the mesh takes 1.5 to 2.5 s of a worker. So ask for both on a worker. That was without loose clothes. Measured again with them, in the same place and way (2026-12-31, three rounds each): in the tunic −0.10, +0.05 and +0.07 ms, in wool and leather −0.05, 0.00 and +0.10, with hood and cape +0.14, +0.24 and +0.25 on 25.7 [M]. Clothes add no triangles, as the budget is for all together; the mesh with them takes 2.3 to 3.7 s.

**The guard, who stands** (helm, collar of its own material, and the iron hat on the bench), on the same machine and at the same size, with against without in one launch, three rounds (2026-12-31): +0.08, +0.11 and +0.13 ms of GPU a Frame on 19.8 from 3 m, and +0.21, +0.29 and +0.25 ms on 18.6 from 1.5 m, shadow included [M]. The main thread's time doesn't differ by more than the rounds do.

## Known limits

- **A skirt doesn't lag or swing,** and its folds stay where they are while it moves.
- **A wide foot's boot** has a small notch at the toe tip.
- **Shoulders** have been looked at with the arms down, swinging and one raised for a torch. A raised arm leaves a small fold standing on top of the shoulder.
- **From far away** (the coarsest level) a thin line of the shirt shows between trunk and sleeve.

## Stages

| Stage | What |
| --- | --- |
| 1 | A dressed grown-up with real hands, and a head whose eyes look and blink over a scarf, or in a helm |
| 2 | The open face: skin, hair, brows, face sliders |
| 3 | Ages, more sliders, fantasy peoples, crowds of unlike people |
| 4 | Expressions and speech |
| 5 | An editor, saved characters ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)) |

Stages 2 to 5 have no date. A face with unfinished skin looks worse than none, so the first stage covers it.
