# Worlds results: plates

What W3a of the [Worlds phase](worlds.md) built and measured. The design is in [planet-plates.md](../design/planet-plates.md), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w3a-plates).

## Against the targets

100 Seeds (0 to 99) with the default Recipe, the coarse map of 256² a face, against the targets of [real-land.md](../research/real-land.md#targets-for-w3a). One tool measured Earth and the Seeds alike, on the same grid. It follows that document's methods, with small differences (sea at mid depth 12.5% against its 12.2%, shelf 82 km against 88, ratio 2.8 against 2.5), and a shorter one for D, in 54 fixed boxes.

| What | Earth | Target | Least, middle, most | Seeds that meet it |
| --- | --- | --- | --- | --- |
| Share of ocean, asked for 70% | – | within 1 point | 70.0% on all | 100 |
| Peak of the land's heights | 0 m | −100 to 300 m | 0, 100, 200 m | 100 |
| Peak of the sea floor's | −4.4 km | −3.5 to −5 km | −4.6, −4.6, −3.8 km | 100 |
| Sea 200 m to 3 km deep, of the surface | 12.5% | 8 to 18% | 9.9, 12.6, 14.9% | 100 |
| Largest land mass, of all land | 54% | 25 to 80% | 19, 37, 84% | **92** |
| Largest over smallest plate | about 100 [C] | 20 or more | 40, 64, 91 | 100 |
| Shelf, middle width | 82 km | 60 to 150 km | 61, 75, 93 km | 100 |
| Shelf on other coasts over that beside belts | 2.8 | 1.7 or more | 1.7, 2.3, 3.8 | 100 |
| Spread of D of the coasts | 0.44 | 0.3 or more | 0.22, 0.31, 0.71 | **69** |
| Shape tier, main machine, 4 threads | – | 1 s | 0.08 s | – |

- **Largest land mass:** six Seeds have 19 to 24%, two have 84%.
- **Spread of D misses on a third of the Seeds.** Making ragged coasts rougher, smooth ones smoother or the stretches longer moved it to 60 to 73% of 48 Seeds, no more than chance, and rougher coasts broke the shelf targets. Fjords and river mouths, which make Earth's roughest coasts, come with erosion, so it should be measured again after W5b.
- **Belts follow plate borders:** at 128², within 700 km of a border lies 98% of all uplift on the middle Seed and 90% on the worst.
- **No cube face shows:** heights step over a face's edge 0.93 times as much as beside it, and bend 1.05 times as much (12 Seeds).
- **No holes:** no cell lies more than 500 m below all four beside it, where these are land (128²). The review found single cells up to 2 km deep in the middle of continents; Earth has some 35 a map that are 300 m deep, and none over 1 km.
- **Two sizes agree:** 64² and 256² have 97% of the cells alike in land or sea and 98.5% on the same plate (12 Seeds).
- **Already now** 3.1 to 10.1% of the land has 1,500 m of relief within two cells, middle 6.5% (Earth 8.6 to 9.6%). It is W5b's to meet.

**What a game can reach** was tried on the home Seed: ocean 0, 20, 95 and 100%, one plate and 64 equal ones, one continent (`Drift` 0, `Scatter` 0), islands all over (`Scatter` 1), no belts and belts three times as high, no shelf and four times the width, smooth and ragged coasts. Each gave a sensible map, and the Seed corpus runs these corners on radii from 20 km to 1,000,000 km.

## Cost

On the main machine (the one with the RTX 5090), in the Bench, median of 20:

| What | 4 threads, as in play | 1 thread |
| --- | --- | --- |
| First shape, 64² | 0.08 s | – |
| Whole body, 64² and 256² | 0.38 s | 0.97 s |

Nothing else was running (noise under 2%). By stage, on 4 threads: `body-plates` 20 ms at 64² and 61 ms at 256², `body-height` 32 ms and 258 ms. **The laptop decides** and has not measured it yet ([what it owes](worlds-order.md#the-laptop)).

**Garbage ([#398](https://github.com/ShyRed/CaelithasEngine/issues/398)):** with lent memory a Bake allocates 6.1 MB, 3.8 MB of it the finished maps, and causes no full collection. The same stages on plain arrays allocate 45.8 MB, with a full collection every third Bake (0.08 ms of pause a Bake in an empty process; a game's larger heap pauses longer). Nothing of this was measured in the running game, which Bakes no body yet.

## The look

Maps of eight Seeds that nobody picked (from a commit's hash) and of the home Seed, beside Earth in the same colours. They read as worlds: continents of different size with matching coasts, belts at the front and wide shelves behind. Weak spots:

- Belts are single walls: Earth's ranges branch and have foothills and basins behind. Where continents meet fast, a short, wide plateau stands like a slab.
- Coasts that a plate's border cut run straight for some hundred km. The home Seed shows it most: its large middle continent is nearly a rectangle, straight on the left and the top. Bending the former plates' borders more (three settings, 32 Seeds) didn't change that and met the targets no better, so it needs another idea or another home Seed.
- Island arcs and their trenches look alike everywhere, and curl around small plates.
- The inside of continents is flat and soft until erosion (W5b), without worn old ranges (W3b).
- Most arcs are thin dotted ribbons; there is no Japan, a wide arc with its own mountains.

**The maintainer's yes:** "Yes, approved" (2026-12-25), on the eight Seeds, the home Seed and the sheet beside Earth.
