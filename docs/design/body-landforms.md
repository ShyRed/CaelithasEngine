# Landforms as building blocks of a body

Status: the rules are **decided** by the maintainer (2026-12-26); no Stamp is built · Packages: `CaelithasEngine.Procedural` (Recipe, stages), `CaelithasEngine.UI` (`BodyScreen`), the sample

What a developer can put on a generated body, how a new kind joins without moving anything that is there, and when each comes. How a Stamp works is in [planet-bake.md](planet-bake.md#landforms), what a Recipe can set in [body-recipes.md](body-recipes.md).

## The rules

The maintainer: "I want all features available as building blocks / recipies for orbital bodies so the devs / engine user can cook up their own planets. The features should all be displayed in the demo game, too. [...] I want to prevent "locking in final facts" way too early."

1. **Every kind is an optional part of `BodyRecipe`.** A developer says how much of it there is, from none to far more than on Earth, and can place single ones by hand. What is set wins ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
2. **A new kind moves no body that doesn't ask for it, to the bit.** A Recipe that names none writes nothing of it into its bytes [A], so keys, golden hashes and approved pictures stay. A kind that shares a stage with others is held to that by a test.
3. **It is done when the sample shows it:** as a row in `BodyScreen`, and on an example body that can be picked there. A kind only code can reach isn't finished.
4. **None is dropped for good.** One that doesn't fit now gets a named place in the table below.
5. **Nothing is final before a game depends on it.** The sample's home is a Recipe and a place found by rules, so both can be chosen again ([W5f](../plans/worlds-slices-later.md#rivers-and-lakes)). Until a game saves places on generated ground, a Generator Version may still move that ground.

**Open:** how a body from a Seed alone gets such kinds, as a random world without a single volcano would be poor. Proposal [A]: each kind can also be asked for "as the body would have it", from Seed, age and plates, and random worlds in `BodyScreen` ask for all kinds that way. W3b decides it, before any API is public.

## The kinds

| Kind | How it is made | Where it stands |
| --- | --- | --- |
| Continents, mountain belts, trenches, shelves, island arcs | Plates | Built (W3a) |
| Valleys, ridges, worn mountains | Erosion | Built (W5b, W5c) |
| Seas, deserts, ice worlds | Climate and ocean share | Built as ground; their look comes with W6 and W7 |
| Rivers, waterfalls | River Network | W5d, W5e, drawn in W6 |
| Lakes, salt flats | Drainage | W5g |
| **Volcanoes, island chains, old worn ranges** | Stamps | **W3b**, after W5d |
| **Craters,** from large basins to small bowls | Stamps | **W3c**, after W7b: bare ground needs its own layers to look right |
| **Airless ground:** rays, regolith | Look | **W3d**, after W3c |
| Dunes | Pattern from wind and sand | After the phase: needs W7c's sand |
| Canyons, rifts, scarps | Stamps along a line | After the phase |
| Glacial valleys, ice caps | Erosion by ice; Climate | After the phase |
| Mesas, karst | Erosion in layered rock | After the phase |
| River deltas | River Network | After the phase |
| Lava seas, methane seas, gas bodies | `LiquidKind`; other Surfaces | M9 and later |

"After the phase" is a place in the queue and no promise of a date: once the Worlds phase ends, these are planned in this order, unless the maintainer picks another.

## How Stamps and water fit together

- **Large ones** go into the height before Climate and erosion. Rain, rivers and valleys then follow them by themselves: a volcano gets its rain shadow and its radial valleys. Whether a young one keeps its shape is its age, not a special case.
- **Small ones,** under a Body Map cell, come after the rivers. One that would lie on a held river, a lake or a shore isn't placed there [A], unless the Recipe pins it; then the check names what it broke. W3b settles the rule with its cone.
