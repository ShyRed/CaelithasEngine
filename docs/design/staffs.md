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

The sample's `StaffHand` sets a staff on the ground beside somebody who stands, and a [`Reach`](herds.md#grazing-and-other-reaches) brings the fist to it: **the staff stands still and the hand keeps to it**, while the body breathes and shifts its weight ([standing.md](standing.md)). The other way round its foot would slide over the ground. The fist slides neither along it nor round it: by the few degrees the arm turns, the staff turns along.

**How it is held** is read off two halberdiers in a photograph of 1930 (Josef B. Malina, public domain), as far as cloth and metal show it, to about 10° [M]:

| Seen from the front | Right-hand guard | Left-hand guard | First try | Now |
| --- | --- | --- | --- | --- |
| Wrist bent | 17° | 38° | 65° | 4° |
| Forearm rises | 71° | 53° | 64° | 73° |
| Forearm to shaft | 12° | 26° | 23° | 10° |
| Hand to shaft | 5° | 12° | 88° | 14° |
| Shaft off upright | 7° | 11° | 3° | 7° |
| Hand over the shoulder | 11 cm | 4 cm | -9 cm | 6 cm |

- **The shaft lies slantwise in the hand,** from between thumb and index finger down across the palm. So wrist and forearm stay in one line while the shaft stands upright beside them. Square across the palm, as in the first try, the wrist takes the whole angle, 47° in space, and that looks awkward at once. Now it is 6 to 11° through a minute of breathing and shifting the weight [M].
- **The slant is the grip's own** (`HandPose.Slant`, `HandPose.Pole`), for anybody who holds a pole. Fingers turn along by three fifths of it, and the index finger, which reaches it further up, has bends of its own. At 0, as for the torch, nothing changes.
- **`HandPose.Pole` is fitted to the skin** of the gloved hand by a search: palm, fingertips and thumb lie on the wood, and nothing goes deeper into it than about 3.5 mm, as leather gives way. The search also counts **which way round** each finger goes: all four one way, by some 120°, and the thumb over it the other way, by 75°. By distance alone it had put the shaft between index and middle finger. The torch's grip went 18 mm into it [M].
- **The arm is worked out, not set by hand:** a fist round a shaft may still turn about it, and the elbow about the line from shoulder to wrist. Of all those arms `StaffHand` takes the one with the straightest wrist and the steepest forearm. The place of the hand counts from the shoulder in lengths of the arm, so it fits any build.

His free hand is `HandPose.Relaxed`.

## Levels

4,000, 1,500, 600 and 300 triangles at most; the spear has 2,196, 1,056, 248 and 172. A blade keeps the points of its outline that say most. Nails end with the second level.

## Tests

`StaffGeneratorTests`: a spear, a winged one, a glaive, a paddle and a stick are closed in every level, as long as asked, and as heavy as real ones. `TorchHandTests`: for a small slim person and a tall broad one the fist stays within 2 mm of a staff for a minute, thin or thick, with a straight wrist and a steep forearm, and slides neither along nor round it. `HomeGuardTests`: the guard's spear stands on the ground by their boot, the glove's skin lies on it, the fingers go round it one way and the thumb the other. `HandPoseTests`: the fingers turn along with a slant.

## Limits

- No axe blade or hook that stands out to one side and comes back, as a halberd's: an outline has one width to each side at each height.
- Ring and little finger have no bones of their own and go with the middle one. Where fingertips bend far, the end of the little one crumples, so `HandPose.Pole` bends them by half a radian only.
- Nobody walks with one yet, and nobody takes it into the other hand.
- One walks through the guard's spear: only the guard is solid.
- By day its blade stands out little against a pale wall: what the renderer reflects on meshes is the clear sky ([sky-ambient.md](sky-ambient.md)).
