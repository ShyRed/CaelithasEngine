# Staffs

Status: shafts with a head, a shoe and a wrap built (2026-12-31), a spear in the hand of the sample's guard · Packages: `CaelithasEngine.Procedural` (`Staffs/`), the hand in the sample · Code: `StaffRecipe`, `StaffGenerator`; the sample's `StaffHand`, `HomeGuard.Spear`

A long round shaft and what sits on it: a spear, a glaive, a paddle, a walking staff. `StaffRecipe.Spear` is a starting point, and a game changes its numbers or begins with a bare shaft.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| The head | An outline: how far it reaches to either side at each height, how thick it is, and how much of it slopes to its edges | One rule makes a leaf with a ridge, a blade with one edge and a flat paddle; no list of kinds of weapon |
| Made with | [Sheets](shapes.md#sheets) turned round the shaft's middle for shaft, shoe, socket and wrap; the blade in rows of corners, each face with vertices of its own | Round things stay smooth, ridge and edges stay sharp |
| Straight and crooked | The shaft strays by `Crook`, its two ends stay in line | A real shaft is never quite straight, and the head still sits on top |
| Origin | The foot, +Y up, edges to ±X | It stands on the ground without a sum |
| Materials | Two slots, metal and wood, by grey maps; colours in the vertices. The leather goes with the wood | Two draws instead of three. The map of worn wood, `MaterialTemplate.WornWood`, is so faint that dark leather may have it, and metal is a helm's |
| Collider | One convex hull, and the mass of iron, wood and leather, exact | It may lie about and be picked up later |
| No rules | It is a shape: no reach, no damage | Rules are a game's |

## What a game sets

Length, thickness at the foot and at the top, how crooked, the wood's colour; the shoe's length and metal; the head's outline, thickness, ridge, socket, metal or wood, and two lugs or wings under it; leather wound round the shaft, from where to where, with rows of nails.

```csharp
MeshBundle spear = new StaffGenerator().Generate(StaffRecipe.Spear(seed), context);
var stick = new StaffRecipe(seed) { Length = 1.35f, Radius = 0.014f, Crook = 0.012f };
```

## The spear

After a western European one of the 15th century (Metropolitan Museum of Art, 14.25.394, public domain): 233 cm long, its head 50.2 cm by 9.5 cm, 2.58 kg. The outline is read off the museum's photograph: 40 mm wide at the socket, 30 at the neck, 47 where it is widest, 6 mm a finger's width below the tip [M]. Ours weighs 2.6 kg. How thick the blade is no source says; 15 mm at the ridge is a judgement [A].

## In a hand

The sample's `StaffHand` sets a staff on the ground beside somebody who stands, and a [`Reach`](herds.md#grazing-and-other-reaches) brings the fist to it: **the staff stands still and the hand keeps to it**, while the body breathes and shifts its weight ([standing.md](standing.md)). The other way round its foot would slide over the ground.

Two halberdiers of 1930 (Josef B. Malina, public domain) show the arm: elbow out at the ribs, forearm steep, the shaft leaning a little off the head. They hold it at the chin. Ours holds it at the shoulder, 79% of the eyes' height: his fingers close square to the palm, so a higher hand bent the wrist by 90° instead of about 50° [M].

**The fist** is a `HandPose` of its own, fitted by a search on the skin of the gloved hand: the staff lies a little across the palm, further out of it at the little finger, and the thicker it is the less the fingers bend. Fingertips, thumb and palm lie on the wood, and nothing goes deeper into it than about 4 mm, as leather gives way. The torch's grip, made for bones and a thinner stick, went 18 mm into it [M]. His free hand is `HandPose.Relaxed`.

## Levels

4,000, 1,500, 600 and 300 triangles at most; the spear has 2,196, 1,056, 248 and 172. A blade keeps the points of its outline that say most. Nails end with the second level.

## Tests

`StaffGeneratorTests`: a spear, a winged one, a glaive, a paddle and a stick are closed in every level, as long as asked, and as heavy as real ones. `TorchHandTests`: for a small slim person and a tall broad one the fist stays within 2 mm of a staff for a minute, thin or thick, with fingers and thumb against it. `HomeGuardTests`: the guard's spear stands on the ground by their boot.

## Limits

- No axe blade or hook that stands out to one side and comes back, as a halberd's: an outline has one width to each side at each height.
- The end of the little finger is crumpled where it bends: ring and little finger have no bones of their own and go with the middle one.
- Nobody walks with one yet, and nobody takes it into the other hand.
- One walks through the guard's spear: only the guard is solid.
- By day its blade stands out little against a pale wall: what the renderer reflects on meshes is the clear sky ([sky-ambient.md](sky-ambient.md)).
