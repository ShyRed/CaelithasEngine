# Worlds results: young mountains

What the heights of W5h of the [Worlds phase](worlds.md) built and measured: `Landforms.YoungRanges`. The rules are in [body-ranges.md](../design/body-ranges.md#young-ranges), the measurements of real ground in [fine-ground.md](../research/fine-ground.md).

**Why:** Giant Mountains had relief on its map and none before the player. The maintainer: "all screenshots do not really show a giant mountain - it is too soft". 2026-12-29.

## Against the Alps

Squares of 10.2 km in the mountains of Giant Mountains, heights every 40 m, as real land was measured. The Alps' heights are smoothed by their own grid of 30 m, so a real crest is sharper still:

| | Before | Built | Alps |
| --- | --- | --- | --- |
| Over 30°, 35°, 45°, 50° | 13, 6, 0.8, 0.2% | 57, 46, 21, 10% | 44, 29, 8, 4% |
| Relief, half under | 1,007 m | 1,971 m | 1,689 m |
| Mean slope over 2,560, 640, 160 and 40 m | 11, 22, 29, 33% | 33, 54, 62, 67% | 25, 42, 52, 56% |
| A crest's fall within 100 m and 500 m to both sides, half of them under | 19, 127 m | 30, 166 m | 35, 172 m |
| A rib along a wall every | – | 965 m, before round five | 1,185 m |

**Bodies without them keep every bit:** no pinned hash moved. The coarse map's keys don't know of them, so changing the amount bakes nothing.

**No shore and no river moved:** of 400,000 places on each of three planets none changed between land and sea, and of 65,033 under water none fell dry. Counted again on Giant Mountains with the small rivers of the [River Network](worlds-results-small-rivers.md), which run up between the walls: of 64,259 none.

**Small rivers leave the walls as they are,** though each holds the ground beside it down: over 30°, 35°, 45° and 50° lie 56, 45, 21 and 11% with them, and 57, 45, 20 and 10% measured the same way without. Three of the four landings looked at moved, as the search finds other places.

**No jumps:** none in 400,000 pairs of places on each of three planets at the amount 1.

## Five rounds

1. **Noise folded into ridges** gave crests that end after a kilometre and slopes with bumps on them.
2. **Lines where a noise passes nought** join as crests do. The walls between were smooth as tents.
3. **Ribs from the hills' gullies** differ on both sides of a crest, so crests had saw teeth. Ribs even on both sides mend it.
4. **Ribs that fork,** each size following the slope of the one before, curled like wax and ran into spikes. The finest two follow a calmer slope now.
5. **Domes for summits,** once the game drew them: the crest's height was a wave. Folded, summits are points, and crests are round over 12 m instead of 35.

Three faults that only tests and counts found: a deep sea floor counted as mountains, jumps of 67 m where the mountains end, and a cliff along every valley where a river's reach ends. Two more that only a second reader found: worn ranges and young lava got walls all the same, and a Recipe without river valleys got rivers.

## Rock beside photographs

Boxes on walls, linear light, in the game's own pictures of three landings and in two photographs: [Arrigetch](https://commons.wikimedia.org/wiki/File:A_Lake_in_Arrigetch_Valley_(50325083631).jpg) (National Park Service, Eric Tidwell, CC BY 2.0) and the Eiger (Leonhard Lenz, CC0), whose walls have new snow on them. Variation is compared at equal angles, less a blur over about four times as much.

| | Arrigetch | Eiger | High | Low |
| --- | --- | --- | --- | --- |
| Brightness, far grass is 1 | 0.38 to 1.00 | 0.19 to 0.93 | 0.39 to 0.83 | 0.37 to 0.84 |
| Colour, red green blue | 0.83 0.88 1.00 | 0.58 0.67 1.00 | 0.77 0.88 0.98 | 0.79 0.89 0.98 |
| Varies by, in boxes of 0.13° | 16 to 35% | 40 to 72% | 8 to 20% | 7 to 18% |
| The same, 0.5° | 15 to 41% | 37 to 85% | 13 to 34% | 12 to 25% |

- **The first rock was half as bright again,** 0.67 to 1.36 of the grass, and one plain colour. Pale rock looks right on its own and too bright beside grass.
- **Weathering (`RockWeathering`) at 0.55 of its strength.** At 0.8, with streaks 25 m wide, the numbers came nearer to the photographs and the walls looked like fur.
- **Loose stone** is a quarter brighter than the walls and half as weathered.
- **Ending the far patches of brightness on bare ground was tried and left out.** On plain rock they lay over a wall like paint. Since the rock is weathered nobody sees them: with and without, at most 0.04% of the picture differs by more than 12 of 255, and on High Desert a far hillside turned plainer without them.

## Teeth beside rivers

For some hours on 2026-12-30 rows of rock teeth stood along the middle line of rivers' courses, the first one seen 1.6 m high, where one can walk. The widest ribs run along the way from the river, which turns round there, and they stood on the line itself. They fade out within 160 m of a river now, as gullies always did.

Jumps within 5 cm, across the middle of every river in four regions each, among hills over 150 m, and with the mend none:

| | Middles | Over 0.1 m | Over 1 m | Highest |
| --- | --- | --- | --- | --- |
| Giant Mountains, large and small rivers | 813 and 20,322 | 26 and 2,521 | 1 and 60 | 1.2 and 6.7 m |
| A random planet | 315 and 11,913 | 14 and 3,081 | 5 and 221 | 2.6 and 6.0 m |

Along 5,750 km of lines anywhere in their mountains there were 67 and 171. One is left on Giant Mountains, 0.14 m high, which is there without young ranges too.

**Why no check found it:** the test for jumps took places beside rivers and never this line. The search that found it halved the way between two points twelve times and told only what was left within 0.2 mm, at most 18 cm. The jump goes over some centimetres, so all of it has to be measured across at least 5 cm.

## Slots of the Tile Pool

The sample's 2,048 run out in the valleys, so far ground is drawn a little coarser there. More would mend it and isn't seen: [terrain-streaming.md](../design/terrain-streaming.md#a-larger-pool-and-refining-sooner-tried-and-left-out). With an error no point exceeds it was 11.7 to 12.9 px at Low, and with what 1 point in 1,000 exceeds it stays at the 8 px asked for, in the three places measured below.

## Cost

Giant Mountains at Low on an AMD integrated GPU (RDNA 2), 1280x720, reached through the menu, 6 s a place. Main, mountains, mountains, main, 2026-12-30; two launches of one build differ by 0.2 ms at most. The same places on both, so another view: before, there were meadows and sky where walls stand now.

| | Main, p50 and p95 | Mountains, p50 and p95 | Nodes, main and mountains |
| --- | --- | --- | --- |
| The first landing | 20.0 and 21.3 ms | 18.9 and 19.4 ms | 882 and 1,344 |
| A valley between walls | 15.0 and 15.7 ms | 22.3 and 23.0 ms | 819 and 1,221 |
| Before a wall | 16.5 and 17.9 ms | 20.5 and 21.2 ms | 762 and 1,017 |

All stay under the 33.3 ms of Low. Shadows take 0.1 to 0.4 ms more, the rest is ground: most likely because more of the picture is rock, which is textured from three sides and weathered. That was not measured apart. The main thread takes 0.2 to 0.3 ms more a Frame.

**To make,** with other work beside it: a Surface Chunk takes 4.7 to 5.2 ms among walls, one after another on one thread, and 2.7 to 3.2 ms on the same places without them. Exact ground is there as fast, in 0.3 to 0.9 s, as solves know nothing of walls. The way down from orbit takes 20 s, some 1,160 Frames, and has Chunks still to come in 621 to 876 of them at High, where main has 260 to 450. At touchdown all is there: stills then, 1 s and 5 s later are the settled one, at the landing that loaded longest. Put at a place at once, without the way down, all of it is there after 4 to 27 s, 1.2 to 1.5 times as long as without walls.

## Weak spots

- **Rock varies less than real rock** within a wall, by about half within 0.13°.
- **Steep in more places than the Alps,** on purpose.
- **Walls look soft from 200 to about 1,000 m,** before their foot most of all. The rock's texture fades out from 200 to 800 m (`ClassPlain` in `terrain.slang`), so that its repeat draws no grid, and what is left are streaks of weathering 60 m wide.
- **Loose stone fades into the grass** without an edge.
- **No foot:** a wall ends on the valley's floor. Loose stone lies there as a Surface Class of the planet's own, up to 200 m from the wall and thinning out, on the ground as it is. In a real valley ([Arrigetch](https://commons.wikimedia.org/wiki/File:A_Lake_in_Arrigetch_Valley_(50325083631).jpg), Alaska) it heaps up to long aprons that reach well up the walls.
- **Far snowy crests look dotted** when enlarged: snow lies on one point of the ground and not on the next. A wider blend by slope hid the rock and drew a line where Nodes of two sizes meet.
- **Ribs don't gather into streams.** They are a formula's and not water's.
- **Low draws crests coarser** where the pool is full.

**Left for later:** aprons of loose stone with a shape of their own; the islands' crests and ribs change over to these in a change of their own. Random planets have them since #638 (the maintainer, 2026-12-30).
