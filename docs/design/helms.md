# Helms

Status: closed helms, open ones and hats with a brim built (2026-12-31), a guard's and an iron hat by the ruined tower in the sample · Package: `CaelithasEngine.Procedural` (`Helms/`) · Code: `HelmRecipe`, `HelmGenerator`, `HumanLook.Helm`; the sample's `HomeGuard`

What a smith beats out of a sheet of metal for a head: thin, hollow, with rolled edges. `HelmRecipe.Guard` and `KettleHat` are starting points, and a game changes their numbers or begins with its own.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Its own mesh | A rigid mesh with a metal material, carried by the head's bone, not a Garment | Sharp edges, and the same helm can lie on a bench, hang on a post or come off |
| Made with | A [Sheet](shapes.md#sheets) laid on rings round an upright axis, with openings; rolls along its edges; turned rivets | A grid would need millions of cells for 1.8 mm of metal |
| Heights | Count from the wearer's eyes | The slit is right on every head. `Fitting` takes the size from how far the eyes are apart, `On` says where it goes |
| What lies under it | Isn't built: a point of body or cloth inside the metal is hidden, and so is what stands up to 3 cm outside it, as thick cloth does that a real helm presses in | Nothing pokes through, and the triangles go to what one sees |
| Open faces | What lies behind an open face, or below a hat's rim, is built as ever | One rule for every helm; nobody lists bones |
| Colour | What the metal reflects, in the vertices; one grey map, `MaterialTemplate.Metal`, for scratches, pits and dull patches, whose oxide is no bare metal | Steel, black iron and bronze share the map |
| Collider | One convex hull and the mass of the metal, exact | It may lie about and be picked up later |

## What a game sets

Width, depth, height above and below the eyes, how much lower it ends behind, how far it draws in at the neck and runs out at the chin, crown (round to a pointed arch), ridge, how closed the face is, slit (width, height, bridge over the nose, how far it falls to the sides), columns of breathing holes, brim and how it falls, thickness of the metal and of its rolled edges, rivets, how uneven it is beaten, metal and stains.

```csharp
var helm = HelmRecipe.Guard(seed).Fitting(human.Skeleton, human.Names);
var look = HumanLook.InTunic with { Helm = helm };          // no head is built under it
var (bone, offset) = helm.On(human.Skeleton, human.Names);
// Each Frame:
(instance.Position, instance.Rotation) = pose.Place(bone, offset, Quaternion.Identity);
```

## The look

Outline, neck, rolled edge and rivets are after an Italian barbute of about 1470 (Metropolitan Museum of Art, 14.25.580, CC0): 27.9 cm high, 21 cm wide, 27.9 cm deep and 2.6 kg. Ours is 26.6 cm high, 22.2 wide and 26.7 deep and weighs 2.4 kg at 1.8 mm: it ends higher behind, clear of the shoulders. The original's face is open; ours is closed below the brow, as the sample's guard shows no face (M4's plan), with a slit in two and holes to breathe through: that part is our own design. The hat is after a photograph of a kettle hat from behind.

## Levels

9,000, 3,400, 1,700 and 480 triangles at most, laid anew for each level with rows and columns in the same places along every opening, so one looks out of the coarsest too. Rivets take what the budget has left; breathing holes end with the second level, rivets and rolled edges with the third.

## Tests

`HelmGeneratorTests`: a guard's helm, one with an open face and a hat are closed metal in every level, as heavy as real ones, and both eyes see out; nothing of a slim, a broad or a middling person comes through, and a hat leaves the face. `HomeGuardTests`: the sample's hat lies on the bench.

## Limits

- No visor that opens, no plume, no crest, no chain mail below it.
- Where cloth stands out from under the rim, one triangle of it may reach up to 4.5 cm above.
- By day it looks bluer than under a real sky with clouds: what the renderer reflects on meshes is the clear sky ([sky-ambient.md](sky-ambient.md)).
- At Low a standing fire casts a person's shadow with the coarsest level, whose collar stands further off, so a dark patch may lie on the collar.
- Behind the slit it is dark: there are no eyes in a closed helm.
