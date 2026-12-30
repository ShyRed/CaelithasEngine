# Humans

Status: body, Skeleton, tight Garments and Detail Levels built, seen from behind in the sample; loose Garments designed ([ADR 0026](../adr/0026-human-generator.md), [ADR 0027](../adr/0027-human-content-rule.md)); the first stage is M4's slice B8 ([plan](../plans/m4-person.md)) · Packages: `CaelithasEngine.Procedural`, the import in `tools/CaelithasEngine.Cook`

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

- **Two, as for animals:** `HumanGenerator` makes bones, names and gait in milliseconds. They are Gameplay Output, exact, with golden hashes. `HumanMeshGenerator` makes the Posed Mesh in four Detail Levels, look only, so an Authority never waits for it.
- **What a game sets:** height, female to male, muscle, weight, length of legs and arms, width of shoulders and hips, size of the head, gravity, and how much people with the same numbers differ. No number does nothing: there is no age, as everybody is about 25.
- **46 bones** with VRM's names, plus two lids for each eye. Middle, ring and little finger share three. More are added at the end.
- **At rest the arms hang down.** MakeHuman's stand out; they are turned down about its own 163 bones, and so are fingers and legs.
- **20,000 triangles, then 8,000, 2,500 and 900.** Low starts at 8,000. What a border between two Garments, an iris or a brow is worth to the simplifier is said in the vertices' alpha ([posed-meshes.md](posed-meshes.md#decisions)); the eyes are a part and a material of their own, or their few triangles would go first.

## Garments

- **Everybody is dressed.** Where nothing worn covers hips or chest, the Generator puts plain underwear on. There is no switch for it.

- **Loose ones** (tunic, jacket, hood) are laid around the body as rings, at the skin's distance from the bone and some room. Where one bone's rings don't describe the skin (armpit, crotch, shoulder), a point is tied to the nearest three of the body.
- **Tight ones** (`Garment`: shirt, hose, boots, gloves, cap, scarf, or a game's own, such as a bandage) are the body's own skin, moved out by their thickness. A Garment names stretches of bones; its edge is cut there through the triangles and gets a hem, so the whole stays one closed mesh. Each lies on what is under it.
- **Bridging** says how wide a hollow a tight one spans. Without it a boot shows every toe, and a scarf the mouth. A hollow is drawn onto its rim, and the rest evened out over that width, as if a ball of that size had rolled over it.
- **A skirt** hangs on bones that follow the thighs. Cloth isn't simulated.
- **A Garment asks only how far the skin is from the bone,** so one without a body works too: a scarecrow.

### Next to MakeClothes

[MakeClothes](../research/human-movement-and-dress.md#makeclothes-and-its-garments) is the tool people make MakeHuman's clothes with, in Blender. Its code is GPL and stays unread; its method is public.

- **What our fitting takes over:** a point of a loose Garment is tied to three of the body, with an offset that grows and shrinks with that part of the body, and takes its Bone Weights from the three. The body's faces under a Garment are left out by a list.
- **What is ours:** the shape comes from a Recipe, not from a modelled mesh, tight clothes are the body's own skin, and a skirt has bones of its own instead of hanging on the thighs.
- **A finished Garment is data of the same kind:** its points, three points of the body and an offset for each, what sizes the offsets, the faces it hides, its layer, its triangles and texture coordinates. Beyond that ours holds the skirt's own Bone Weights and the Detail Levels, which `.mhclo` has no place for.
- **So an importer for `.mhclo` files can be a small optional part of Cook later,** for games whose artists make clothes in Blender. It would have to work out Detail Levels, and take the material from glTF rules or the game. Not planned; the format above is only kept open for it.

## Cost

One person seen from 3 m behind, walking through the meadow at Low on an AMD integrated GPU (RDNA 2), 1280 × 720, with against without in one launch (2026-12-30): +0.17, −0.17 and +0.16 ms of GPU a Frame on 26.2, shadow included [M]. That is no more than the rounds differ by themselves. The shadow pass took +0.10, −0.02 and +0.05 ms, the shading of solid things 0.01 to 0.04 more and that of grass, which the person hides, 0.04 less. Making the first person's bones takes about 0.1 s, as the base body is unpacked, and 1.5 ms after that; the mesh takes 1.5 to 2.5 s of a worker. So ask for both on a worker.

## Known limits

- **Cloth is plain:** one colour with a little variation, no weave and no material of its own yet. It comes with the tunic.
- **A scarf keeps a faint fold where the mouth is,** and a wide foot's boot a small notch at the toe tip.
- **A cap follows the skull,** so it looks a little pointed from behind.
- **Shoulders** have only been looked at with the arms down and swinging.

## Stages

| Stage | What |
| --- | --- |
| 1 | A dressed grown-up with real hands, and a head whose eyes look and blink over a scarf, or in a helm |
| 2 | The open face: skin, hair, brows, face sliders |
| 3 | Ages, more sliders, fantasy peoples, crowds of unlike people |
| 4 | Expressions and speech |
| 5 | An editor, saved characters ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)) |

Stages 2 to 5 have no date. A face with unfinished skin looks worse than none, so the first stage covers it.
