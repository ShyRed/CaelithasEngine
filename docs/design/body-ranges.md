# Mountain ranges of a body

Status: old ranges built (W3b, [results](../plans/worlds-results-stamps.md)), young ranges built (W5h, [results](../plans/worlds-results-mountains.md)) · Package: `CaelithasEngine.Procedural` (`Landforms`, `Bodies/OldRanges`, `Bodies/YoungRanges`)

Two of a body's Landforms, by the [rules](body-landforms.md#the-rules) all of them follow. Where plates raise mountains at all is in [planet-plates.md](planet-plates.md).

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

## Young ranges

`Landforms.YoungRanges`, 0 to 2: how far mountain land that still rises stands in walls and sharp crests. 1 is as high as the Alps and steeper, 0 leaves it to soft hills, as it was. [Measured on real ones](../research/fine-ground.md).

| Decision | Why |
| --- | --- |
| They are made with the ground, in `RiverField`'s hills, not in the Bake (`YoungRanges`) | A wall is a tenth of a map cell wide. Changing the amount bakes nothing again |
| A crest lies where a noise passes nought | Such lines join, as real crests do, and how far one is follows from the noise and its slope at the place alone |
| Along a crest the height is a folded noise, not a wave, and a crest is round over 12 m only | With a wave summits were domes. Folded, a summit is where another ridge crosses, and it is pointed |
| A wall falls from the crest and rises from the nearest river, whichever is lower | Rivers keep their floors, their levels and their beds |
| Only where hills are over 150 m high, in full from 600 m, and never where the smooth ground is at the sea's level or under it | Hills go to nothing towards the sea, so no shore moves |
| Ribs run down each wall in five sizes, 1,600 to 85 m, and are the same from both sides of a crest | They go on over it and make its teeth. With the hills' own gullies, which are not, crests and ravines had saw teeth |
| The two finest sizes follow the slope as it was before the last size | Following their own slope they forked into spikes |
| A river's hold on the ground ends gradually, from 500 m off to the end of its reach | Ending at once it left a cliff along every valley |
| They take the place of most of the hills and of all their gullies there | Two kinds of relief on each other were one of blobs, and cost twice |
| Worn ranges (layer `core`), steep volcanoes and young lava have none, and towards them walls sink onto the hills | They have a shape of their own |
| Bodies without rain have them too, on hills of noise, and so has a Recipe with `Valleys` 0, still without a river's bed | Their mountains rise the same way. What differs is the amount a game gives |
| `Landforms.Natural`, and so the menu's random planets and "Everything as it comes", asks for as much as a body would have by itself: 0.6 to 1.4 by its Seed where it has plates | The maintainer, 2026-12-30, by pictures of three random planets: "Yes" |
| A Recipe that says 0 or nothing keeps its ground to the bit | A planet a player has, or a game stored, was asked for without them. So only planets rolled from then on have them, and the worlds the build's commit picks (`HashedWorlds`) have none |

### The stated error

A Node's stated error says how far its ground may be off from what a finer Node draws. On soft hills it is what no point exceeds. **On walls it is what 1 point in 1,000 exceeds,** and the farthest lies at most 3 times as far while points stand over 1.2 m apart. On finer grids single points, about one in 140,000, lay up to 1.2 m off on ten random planets, whatever the grid. It was searched for at an amount of 1. Less of them is lower, but not as much gentler, so the error goes by how steep they are. A strict one is two to four times as large, for a few points on a few crests, and filled the Tile Pool with ground nobody can tell apart.

That is allowed because only the picture depends on it. Who reads `ISurface.LevelError` and `NodeError`:

| Reader | What a point farther off does |
| --- | --- |
| Selection: how far off a Node is split (`DetailView`, `RoughGround`) | A crest is drawn coarser for some metres of the way |
| Which Chunks leave the Tile Pool first (`TerrainStreamer`) | Another one leaves |
| The sphere around a Node's water, by its parent's error (`TerrainStreamer`) | Nothing: a Node and its parent have the same water at the points they share, to the bit, by test |
| Whether water drawn over drowned ground may take the coarse grid (`TerrainStreamer`) | Nothing: it asks for the level's error, which walls don't change |

Spheres around ground come from its real points, and what the horizon hides from `Bounds`, which no point leaves.

**Steeper than the Alps, on purpose:** at an amount of 1 about a tenth of the mountain land leans over 50°, and 4% in the Alps. The planet it was made for is called Giant Mountains. A game that wants the Alps' share asks for less, which also lowers the crests.

**Known fault:** the ground has a few low steps, sharp lines at most 18 cm high where they were found, also where one can walk. Two per 5.75 million metres on Giant Mountains, 10 and 27 on two random planets, none on High Desert, which has no rivers. Each lies on the middle line of a river's course: the way from the river turns round there, the widest ribs run along that way, and they stand on the line itself instead of ending beside the river as gullies do. A player steps over them. To be mended.

**Limits:** a crest loses 30 m within 100 m to both sides, and at least 35 m in the Alps. Walls end at the valley's floor without a skirt of scree of their own shape. Ribs are cut by a formula and not by water, so none leads into a stream.
