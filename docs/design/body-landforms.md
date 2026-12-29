# Landforms as building blocks of a body

Status: the rules are **decided** by the maintainer (2026-12-26); volcano chains, steep volcanoes, old ranges, archipelagos and pins of all are built (W3b, [results](../plans/worlds-results-stamps.md)) · Packages: `CaelithasEngine.Procedural` (Recipe, stages), `CaelithasEngine.UI` (`BodyScreen`), the sample

What a developer can put on a generated body, how a new kind joins without moving anything that is there, and when each comes. How a Stamp works is in [planet-bake.md](planet-bake.md#landforms), what a Recipe can set in [body-recipes.md](body-recipes.md).

## The rules

The maintainer: "I want all features available as building blocks / recipies for orbital bodies so the devs / engine user can cook up their own planets. The features should all be displayed in the demo game, too. [...] I want to prevent "locking in final facts" way too early."

1. **Every kind is an optional part of `BodyRecipe`.** A developer says how much of it there is, from none to far more than on Earth, and can place single ones by hand. What is set wins ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
2. **A new kind moves no body that doesn't ask for it, to the bit.** A Recipe that names none writes nothing of it into its bytes [A], so keys, golden hashes and approved pictures stay. A kind that shares a stage with others is held to that by a test.
3. **It is done when the sample shows it:** as a row in `BodyScreen`, and on an example body that can be picked there. A kind only code can reach isn't finished.
4. **None is dropped for good.** One that doesn't fit now gets a named place in the table below.
5. **Nothing is final before a game depends on it.** The sample's home is a Recipe and a place found by rules, so both can be chosen again ([W5f](../plans/worlds-slices-later.md#rivers-and-lakes)). Until a game saves places on generated ground, a Generator Version may still move that ground.

**A body from a Seed alone** has none of them for now: giving it volcanoes would move every golden hash and every approved picture. `Landforms.Natural` asks for every kind "as the body would have it", from its Seed and mass, and `BodyReport.Landforms` says how much that is. The menu's random planets use it (the maintainer, 2026-12-27: "I go with your recommendations"), so each number gives another planet than before. **Open:** when, before the first release, it becomes the default.

## The kinds

| Kind | How it is made | Where it stands |
| --- | --- | --- |
| Continents, mountain belts, trenches, shelves, island arcs | Plates | Built (W3a) |
| Valleys, ridges, worn mountains | Erosion | Built (W5b, W5c) |
| Seas, deserts, ice worlds | Climate and ocean share | Built as ground; their look comes with W6 and W7 |
| Rivers, waterfalls | River Network | W5d, W5e, drawn in W6 |
| Lakes, salt flats | Drainage | W5g |
| **Volcanoes, island chains** | Stamps | Built (W3b) |
| **Old worn ranges** | Stamps | Built (W3b) |
| **Small volcanic cones, calderas** | Stamps per Node | **W3b**, after W5e's first part |
| **Steep volcanoes** such as Fuji, 6 to 25 km in radius | Stamps: their mean in the coarse map, the rest on the ground | Built (W3b) |
| **Small islands:** archipelagos of drowned hills | Hills on the ground, where a layer of the map says so | Built (W3b) |
| **Craters,** from large basins to small bowls | Stamps on the ground | Built (W3c, first part). Rows on the planet screen and a moon in the menu come next, then large ones in the coarse map for bodies with rain or a sea, then terraces |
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

## Volcanoes

`BodyRecipe.Landforms`, from [measured numbers](../research/volcanoes-and-old-ranges.md). `VolcanoChains` is an amount in times Earth's, `VolcanoHeight` a factor, and `Pins` place single volcanoes and whole chains.

| Decision | Why |
| --- | --- |
| 0, the default, is none; null is "as the body would have it" | Null means that everywhere in the Recipe. Only the default differs, so no body made before moves |
| They are raised inside `HeightStage`, before the sea's level is counted | The share of sea stays exact, and rain, rivers and valleys follow. A stage of their own would change every body's key |
| The highest volcano at a place counts, not their sum | Any order gives the same bits, and a row of them doesn't pile up. So they need no sorting by age |
| Each hotspot comes from its own number, not from a cell of a grid | There are a few dozen, and more of them only add |
| A chain follows its plate's own turn and ends at the plate's border | So it bends as real ones do. Without plates one large volcano stays over each hotspot, as on Mars |
| In the sea they sink with age, first to a flat top at its level, then below | Measured along Hawaii: at the sea's level from 7 to 28 million years |
| Each is made steeper than it should look, then its summit is brought to its height as it is read | The map is read smoothly, which takes a third of Mauna Loa. The ground is never lowered for it, so there is no ring around them |
| Layer `young` marks those that still grow, only in bodies that have volcanoes | Rivers wear them less and the fine noise is weaker there. Without it a shield of 4 km on rainy land was worn to 0.6 to 3.1 km, and all of them were heaps of crags |

**Limits**

- **They look large.** The coarse map holds nothing under some 60 km of radius, so the first of a chain has 60 to 110, while the middle of 13 of Earth's ocean shields is 33. They also stand 35 to 145 km apart instead of 30 to 41.
- **They show with the coarse map,** not in the first shape, whose cells are wider than a volcano.
- **No caldera** yet: it is narrower than a cell and comes with the cones.
- **An old pinned volcano on wet land is worn down** like any mountain: of 4 km little is left after 40 million years.
- **A pin's height can't always be met:** not on a body without land and not on a smooth ball. The report says so (`BodyConstraint.Landforms`).

## Steep volcanoes

`Landforms.SteepVolcanoes`, in times Earth's, and pins of kind `SteepVolcano`: single cones with a crater, 8 to 21 km from the middle to the foot. [Where Earth's stand](../research/volcanoes-and-old-ranges.md#steep-volcanoes-how-many-and-where).

| Decision | Why |
| --- | --- |
| The coarse map holds each one's mean over its cells; the ground takes that away again and adds the volcano itself (`SteepGround`) | One is smaller than a cell. Without its mean in the map a third of the large rivers would run over it [trial] |
| Layer `steep` says which one stands in a cell, only in bodies that ask for them; its number gives its place and size again | The ground finds each without a list that would have to be stored and kept in step |
| 24,000 places are tried for each times Earth's, and one stands where the ground suits it | So long trenches have many, a body without any has few, and more of them move none |
| Most stand 150 to 380 km behind a trench, on land up to 4,000 m high | Five in six of Earth's stand behind trenches, 166 ± 60 km from them. Here belts lie a little farther back. A cone reads well even in the middle of one [trial], but higher up all is snow |
| Each cell has one at most. Of two pinned ones in one cell the later is left out, and the body's check says so (`BodyConstraint.Landforms`) | Two that touch would need a rule for their sum, and would look like a mistake |
| They are as hard as young volcanoes | Rivers go round them |
| The land's own detail fades on the flank to a tenth, and is whole again at the foot (`MapShape.StrengthAt`) | Hills on it would hide its shape. Every kind of detail asks the same function |
| Hollow flanks of 2.3 to 3.1 as a power, gullies from the rim to the foot, a crater with a floor of one height (`SteepShape`) | [Measured on 23 of Earth's](../research/volcanoes-and-old-ranges.md). Gullies wander little and bend once or twice: with more they looked drawn (the maintainer's choice of three, 2026-12-28) |
| Its height and slope come from one formula, written once for the height alone and for both | The same bits either way, and a Surface Chunk on one costs under twice an ordinary one |
| A Node near one says a larger error (`ISurface.NodeError`) | A gully is narrower than any level's error knows of. A new Node asks up to 19 times, so it looks only at those near it (`NodeLists`), not at all of the body |
| On a coarse grid a gully is rounder and shallower, never narrower than the grid can hold; the crater's rim too, and small craters fill up (`SteepShape`, `FineGrid` to `RoundestEdge`) | Else narrow gullies show as teeth. A coarse grid now misses its own ground by a fifth of what it missed the exact one by. Grids of 15 m and less show the ground as it is. **Left:** a strip of rock on a steep wall still has fine teeth from the air, at High too, as the ground's materials go by the slope of far points; rounder gullies didn't help [tried to twice as much] |
| Nodes near one split as deep as before the gullies were rounded | Tried: with half and a quarter of the Node error High selects 726, 636, 534 Nodes from the air, 927, 846, 756 from 12 km and 1,275, 1,191, 1,089 from 5 km. The teeth come back and the gullies wash out from afar |
| The menu's random planets and "Everything as it comes" ask for none yet | Until the teeth above are gone; the maintainer decides then |
| Their steepness has an end: `VolcanoHeight` and the body's relief raise them by 1.35 at most | Rubble slides at some 35° |

**Limits:** none in the sea and none on an island narrower than the cone, though many of Earth's are islands. A body without plates has only those on quiet land, and none if the amount is left to it.

**Left for later:** a body should tell where its Landforms stand, such as the volcanoes near a place with their height and width. A game that wants a village at a volcano's foot has to read layer `steep` by its name now, as the sample does (`VolcanoViews`).

## Archipelagos

`Landforms.Archipelagos`, in times Earth's, and pins of kind `Archipelago`: stretches of shallow sea thick with small islands. `Landforms.Islands` (`IslandShape`) says what they are like, on its own: how much land, how high, how far apart, how far they draw together, how unlike they are in size, how unlike their heights are, and how high cliffs stand. `Clumps`, `Even`, `HighAmongLow` and `Skerries` are starting points.

| Decision | Why |
| --- | --- |
| One is **drowned hill country,** not a list of stamps: hills of a fractal whose floor lies under the sea | A group of 20,000 km² has hundreds of islands over 1 km². Inlets, shoals and rocks come along, and sizes follow Earth's law by themselves |
| Layer `drowned` says how far a cell belongs to one, only in bodies that have them; the map stays sea there | Rain, rivers and regions see the sea, so none of them had to learn of islands. No river runs on one: they are too small for any worth drawing |
| The hills' numbers are in no stage's key | Another shape changes the ground and bakes nothing again |
| The ground goes over from the map to the hills where the map lies 8 to 40 m under the sea | The mainland and its rivers' mouths stay as they are |
| `Land` is the share that stands above the water, whatever else is set: the level is found by counting over 4,096 places | Else each other value would also drown or raise islands. Height multiplies depths too, so low stretches are shallow and high ones deep, and both have as much land |
| The hills of 2 km to 250 m are ridges: crests where the noise passes 0 | They run out into headlands with bays between. Plain noise gave cushions |
| The floor swells over 64 to 8 km (`SizeSpread`), and sinks towards an archipelago's edge | Without swells all islands are about one size, and from orbit it looks like confetti. Earth's law, few large and ever more small ones, needs hills of all sizes. Real ones thin out too |
| Tops steep, floors broad: the noise to the power of about 1.5 | An evenly rough noise gave as many islands on the map and hardly any in sight from a beach |
| From 0 to 80 m up the islands get small hills and gullies of their own, never larger ones | At the water they have none: it would break `Land`. At the rim, those of mountains beside it made pillars |
| Cliffs are the ground's own first metres over the water, made steep in stretches of some 3 km | They begin at 0, so no shore moves, and gentle shores lie between |
| 1 is a twentieth of a body's shelves, more only adds | Our own reckoning of Earth's archipelagos, not a source's |
| A Node in one says a larger error (`ISurface.NodeError`) | The hills are as rough as mountains, on shelves that are smooth otherwise. Other places pay nothing |
| `Landforms.Natural`, the menu's random planets and "Everything as it comes" ask for none yet | They would change every body made with them. The maintainer decides |

**One system for ribs and crests:** W5h builds it for mountains. Once it is in, the islands' high ground asks it, in a change of its own by the islands' slice; the crests that draw the coastline stay here, as they have to be known before the level is counted. It must add nothing at the sea's level, or shores would move.

**Limits:** none on a body without a sea or all of sea, and none on the first shape but pinned ones: they come with the coarse map. A pinned one can lie in the deep sea; what of it lies on land stays land. The sea's share stays as asked by the map's cells, so truly it loses the islands' own area. Large islands, up to some 2,000 km², have no rivers: the map would have to call their cells land before the Climate, and its cells of 39 km hold only the largest. Towers of karst, long islands side by side and rings of coral are other shapes, not built. The same hills on a plain would be hill country; that needs rivers that go round them. At High a steep bank can show dark teeth at its foot, from the shadows' coarser grid; the full one only moves them ([counts](../plans/worlds-results-stamps.md#fifth-part-archipelagos)).

## Craters

`Landforms.ResurfacingAge`, `Landforms.Craters` and pins of kind `Crater`: a page of their own, [body-craters.md](body-craters.md).

## Old ranges

`Landforms.OldRanges`, in times Earth's, and pins of kind `OldRange`: long, broad, low ranges inside continents, where plates met long ago.

| Decision | Why |
| --- | --- |
| They are raised before rivers, as volcanoes are, and volcanoes stand on them | Erosion wears them down and makes the valleys. What is left has the height and width of real ones |
| Each looks for the longest way over low, quiet land: no young belt, no high upland | On an upland nobody would see one |
| Each keeps 550 km from those before it, which never move for it | Two that cross look like a mistake, and more still only add |
| Layer `core` makes the rock along their crests harder, only in bodies that have them | Without it rivers cut each into separate hills |
| Folds of 135 km run along them, and the crest swells and thins | Worn ranges such as the Appalachians lie in long, even ridges |

**Limits:** a body with little land gets fewer than asked, or none, and the report doesn't say so. A pinned one goes where it is put, across a belt or through the sea. Folds finer than three cells of the coarse map can't be shown. They come with the coarse map, not in the first shape: they look for their places on the ground, and the shape's is a little different, so they would wander.
