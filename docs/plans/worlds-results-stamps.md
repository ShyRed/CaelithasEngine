# Worlds results: Stamps

What W3b of the [Worlds phase](worlds.md) built and measured, part by part. The design is in [body-landforms.md](../design/body-landforms.md#volcanoes), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w3b-stamps), the Reference Set in [volcanoes-and-old-ranges.md](../research/volcanoes-and-old-ranges.md).

## First part: volcano chains and pinned volcanoes

The first [building block](../design/body-landforms.md) a body has only when it is asked for: `BodyRecipe.Landforms`, two rows on a new page of `BodyScreen`, and a `volcanoChains` in Preview's body files.

### Bodies without them

**Nothing moved.** Against `main` at 3f0d156b, 400 bodies at 64² and 40 at 256², drawn over the Recipe's range: the same Recipe keys, the same keys of all stages and the same bits in every layer. The pinned hashes stand, and a test holds the key of a Recipe without Landforms.

### Heights

Whole bodies at 256², `Temperate`, Seeds 7, 11 and 47, ground read as a game reads it, before erosion unless said.

| | Without sharpening [trial] | Built |
| --- | --- | --- |
| A young summit in deep sea, asked for at 4,000 m | 920 to 1,990 m | As asked, by test within 2% |
| The highest island of all chains | – | Up to 4.5 km |

**Young volcanoes on land keep their height.** Pinned at 4,000 m over the ground with a width of 220 km, on the wettest and the driest place inland, summits over the sea:

| | Asked for | Coarse map before erosion | After | A region, after its fine erosion |
| --- | --- | --- | --- | --- |
| Wet, 1.0 to 1.75 m of runoff a year | 4,141 to 5,206 m | 4,180 to 5,191 | 3,997 to 5,165 | 4,185 to 5,009 |
| Dry | 4,322 to 4,623 m | 4,264 to 4,409 | 4,164 to 4,238 | 4,127 to 4,507 |
| Wet, 40 million years old | 4,189 to 4,216 m | 1,601 to 1,909 | 317 to 458 | 384 to 621 |

**A region's fine erosion** needed no change: it reads hardness, and young ground is the hardest. It cuts gullies up to 395 to 672 m deep into the young ones' flanks.

**No ring, no false lakes.** The lowest change anywhere is the sea's rise. Within 330 km of the nine pins no cell of sea was added or lost. Lake cells went from 0 to 5 at one pin and from 31 to 7 at another, both in dry land, and stayed 0 at the other seven.

**The sea rises** by 3 to 6 m with `VolcanoChains` 1 and by some 10 m with 3, as its share stays as asked. So about 1,000 of 393,216 cells of coast go under, about as many as the volcanoes make.

### Corners

80 bodies from the Seed corpus's table, half of them with a relief of 3, among them 10 times all chains at 3 times the height with the highest pin, on the smallest and the largest body, without a sea and with only sea: finite, below half the radius, the sea's share as asked. Two faults were found this way: a pin could be 955 km high, so its summit was colder than nothing and the rain not a number (now 30 km at most), and on a small body that is all sea, volcanoes and sea level drove each other up.

### Cost

| | |
| --- | --- |
| `HeightStage` on one thread at 256², 660 ms without volcanoes | 39 to 48 ms more with `VolcanoChains` 1, 81 to 91 with 3, 134 to 137 with 5. A Bake takes some 4 to 5 s |
| Memory | One byte a cell of the coarse map, 0.4 MB, in bodies that have volcanoes; the memory budget counts it with the map |
| Level Error of coarse ground | At most 11% more on levels 0 to 2 on one of three bodies, 4% on levels 3 to 5 on another, else the same |
| `Bounds` of 5,000 Nodes on young volcanoes | 1.7 to 1.8 ms with 5 times the chains and without any |

**Nodes at the same places** on one planet with 80% sea, Seed 7, selected over the whole body before culling, coarse ground (calculated on the CPU; Seed 47 is alike). First 16 places anywhere on land, then 16 on what are young volcanoes with 5 times the chains:

| Height | Low, 720p at 50%, land: 0, 1, 5 times | Low, volcanoes | High, 1080p at 67%, land | High, volcanoes |
| --- | --- | --- | --- | --- |
| 2 m | 1,370, 1,370, 1,370 | 1,374, 1,375, 1,392 | 661, 661, 661 | 653, 653, 667 |
| 300 m | 1,274, 1,274, 1,274 | 1,277, 1,280, 1,293 | 603, 603, 603 | 594, 597, 608 |
| 5 km | 1,155, 1,155, 1,155 | 1,155, 1,156, 1,164 | 728, 728, 729 | 724, 725, 735 |
| 50 km | 885, 885, 886 | 888, 889, 890 | 662, 662, 662 | 667, 667, 668 |
| 400 km | 534, 534, 534 | 527, 527, 527 | 392, 392, 393 | 393, 393, 393 |

The most at any one place is 1,740 instead of 1,569 at Low and 843 instead of 723 at High.

**Frames on the AMD integrated GPU (RDNA 2) at Low,** 1280 × 720, one launch, GPU p50 and p95 in ms; 33.3 is the goal. Each planet lands where its own shores are best, so the places differ and only the ceiling compares:

| Chains | From orbit | On the way down | On the shore |
| --- | --- | --- | --- |
| 0, at the start and again at the end | 18.3, 18.5; 18.7, 18.9 | 17.9, 21.5; 18.2, 21.9 | 13.6, 14.0; 13.8, 14.4 |
| 1 | 20.3, 20.5 | 19.6, 24.6 | 15.1, 15.8 |
| 5 | 20.5, 20.7 | 19.4, 24.7 | 20.9, 21.2 |
| 1, on a shore below a volcano | 11.2, 11.4 | 15.9, 18.1 | 12.4, 12.9 |
| 5, on a shore below a volcano | 12.6, 13.0 | 16.0, 19.9 | 13.6, 13.9 |

**Not measured yet:** the Bake with play's threads.

### Weak spots

- From orbit a young volcano is a rather even shape with a large cap of snow.
- Seen from the shore a shield is a long, low line, as real ones are. The steep cones are the [fourth part](#fourth-part-steep-volcanoes).
- On a map of the whole body chains look like strings of dots, since the ridge between them lies under water.

## Second part: old ranges

Worn mountain ranges inside continents: `Landforms.OldRanges`, pins of kind `OldRange`, one row more on the menu's page, and `oldRanges` in Preview's body files. The [rules](../design/body-landforms.md#old-ranges).

**Bodies without them keep every bit,** and those with volcanoes alone too: the pinned hashes of both stand, and the 440 bodies of the first part are the same as on `main` at 3f0d156b.

**Measured as real ones were,** on the finished coarse map of `Temperate` with `OldRanges` 1, Seeds 1 to 12, 95 ranges of 96 asked for:

| | Earth, six ranges | 80% of these | Half under |
| --- | --- | --- | --- |
| Crest over foot, in the middle | 393 to 892 m | 501 to 1,078 m | 783 m |
| Width at half height | 100 to 254 km | 133 to 238 km | 175 km |
| Length | 1,400 km of the Urals measured | 840 to 2,160 km | 1,440 km |
| Highest tenth of the crest over the lowest | 1.6 to 2.5 times | 1.4 to 2.8 times | 1.9 |

**Rivers cut them into clumps at first:** the crest's highest tenth was 3.0 times its lowest in the middle, up to 5.9. Before erosion it was 1.3, so it was no matter of how they are raised. Real ones still stand because their rock is hard. So layer `core`, only in bodies that have ranges, makes the rock along the crest harder. With 0.7 of the way to the hardest they looked like welts, 1.4 times; 0.4 it is.

**They come with the coarse map, not in the first shape.** They look for their places on the ground, and the shape's differs a little: of 95 ranges 20 lay elsewhere there and would have wandered when the coarse map came.

**Corners:** the same 80 bodies as above, now also with 10 times all old ranges, and a pinned one across them: finite, below half the radius, the sea's share as asked.

**Cost:** `HeightStage` takes 19 to 45 ms more on one thread with `OldRanges` 1 and 63 to 132 with 5, on three Seeds. Nodes at the same places grow by at most 0.3%, at the places above and on the ranges themselves, and only below 50 km; they were counted before the crests became even and not again.

**Weak spots:** on a map of the whole body they are hard to see beside uplands from the plates' noise, which are as high; and those uplands have no direction, so a worn range is the only long line inland. From the ground one is rolling country and no more, as 700 m over 80 km are.

## Third part: rows that can be let go of, and random planets

The rows "Volcano chains" and "Old mountains" now have the same three states as every other row: none (0), an amount, or as many as the planet would have. `BodyReport.Landforms` says how many that is, by test the amount the ground is made with. The menu's **random planets** have them (the maintainer: "I go with your recommendations"), each kind between 0.3 and 2 times Earth's by its Seed.

**What changes for players:** a random planet's number gives another planet than before. "Everything as it comes" lets go of all rows, so it adds volcanoes and old ranges, and its help says so. The game's examples, the starting points and planets made in code without `Landforms` keep every bit, and their rows show 0 as set.

**Preview:** `"natural": true` in a body's file.

## Fourth part: steep volcanoes

`Landforms.SteepVolcanoes`, pins of kind `SteepVolcano`, one row more on the menu's page, and the example planet **Fire Islands**, where the player lands before one. The [rules](../design/body-landforms.md#steep-volcanoes).

**Bodies without them keep every bit:** no pinned hash moved. Random planets and "Everything as it comes" have none until the teeth named below are gone.

**Where they stand:** on `Temperate` with `SteepVolcanoes` 1, twelve Seeds, 81 a planet, 84% of them along belts.

**A Surface Chunk on one takes longer to make,** against the same ground without it:

| Where | Times as long |
| --- | --- |
| Near the top | 1.90 to 1.95 |
| On the flank | 1.74 to 1.80 |
| Far from any | 1.00 |

**With rivers too,** against ground without either: 1.59 times on a dry upper flank, and 1.72 on a body without rivers, over 60 Nodes. A river on a flank was looked for on 14 volcanoes and found on none, since they are hard and rivers go round them. So that case has no number. Beside rivers far from any volcano it was 1.39 against 1.12 without volcanoes, but over 4 Nodes only.

**Looks at cones a new Node takes** for its error, on a cone itself, against walks over all of them. The error is asked for up to 19 times, for the Node and those below it, and the numbers are the sum. `NodeLists` keeps a list a Node down to level 5, and smaller Nodes use the one they lie in. None is missed at any level:

| Cones on the body | All of them | From the list, mostly | At most | Small Nodes that have none |
| --- | --- | --- | --- | --- |
| 280 | 5,320 | about 120 | 209 | 96% |
| 582 | 11,058 | about 220 | 437 | 94% |

**A Frame,** without and then with them, in milliseconds, measured with the trial's shape, which had more bends in its gullies. The same places each time, once without the volcano's shape:

| View | RTX 5090, High, 1080p | AMD integrated GPU (RDNA 2), Low, 720p |
| --- | --- | --- |
| 12 km away | 1.44 to 1.49, 1.59 | 16.3, 16.0 |
| From the air | 1.31, 1.56 | 16.6, 16.4 |
| 5 km away | 1.87, 1.73 | 23.0, 19.5 |
| On the rim | 1.35, 2.96 | 14.1, 24.5 |

**The Tile Pool runs out at Low.** At 1080p along the belts the pixel error went up to 10.6 to 12.9 at four of seven views. Plain ground without a volcano reached 10.6 too, so it is the Pool's size and not the cones.

**Weak spots:**

- **Teeth in narrow gullies and on the rim,** from afar and from the air. At Low nearly always, at High where a gully is deep and lies across the grid. A Node's vertices are further apart there than the gully is wide. Softer gullies would hide it and look wrong from nearby, so the shape stays exact, and fine shapes are to fade out with distance once a Node morphs towards its parent's ground.
- **Ribs on the steep wall of a crater,** from the rim, for the same reason.
- **They all have a small crater:** no caldera and no small cones on the flanks.
- **Snow looks grey** in the snowy ones (issue 451).

## Fifth part: archipelagos

Small islands as [drowned hill country](../design/body-landforms.md#archipelagos), 2026-12-29. Counted on the coarse ground of Thousand Islands (Seed 11, 88% sea, `Archipelagos` 6), in one archipelago of its 193, from 60 random beaches within 40 km of its middle, 240 for high among low. An island is in sight if it rises 0.3° over its shore, in the best quarter of the way round.

| | In clumps | High among low | The same, `SizeSpread` 0.3: the planet's own | Even | Skerries |
| --- | --- | --- | --- | --- | --- |
| Land, of 20% asked for at the heart | 12.3% | 12.7% | 14.3% | 21.2% | 11.6% |
| Islands over 1 km² on 1,000 km² | 7 | 8 | 16 | 21 | 9 |
| Over 1, 10, 100 and 1,000 km² on 450 × 450 km | 720, 133, 24, 4 | 718, 126, 23, 2 | 1,261, 226, 21, 1 | 1,981, 398, 0, 0 | 851, 112, 25, 4 |
| Tops of those over 1 km², middle and highest | 190, 425 m | 141, 698 m | 179, 564 m | 209, 494 m | 22, 51 m |
| Beaches with three or more in sight; with none | 61%; 25% | 80%; 5% | 89%; 6% | 85%; 3% | 3%; 51% |

**The maintainer chose** high among low for the planet, 2026-12-29.

**Before,** the same planet had 0.4 to 0.7 islands over 1 km² on 1,000 km² off its coasts.

**Three things the pictures taught:**
- **Depth has to follow height.** A trial that made hills low over whole stretches but left the sea as deep drowned them: three islands in sight from 26% of beaches.
- **All islands of one size look like confetti from orbit.** Swells of the floor from 64 km down give few large ones and many small. The number over A then falls with A to the power of −0.73 to −0.76 from 1 to 100 km², close to Earth's −0.6 to −0.7. The price is on the beaches: three or more in sight from 80% at a `SizeSpread` of 0.6, 79% at 0.5, 84% at 0.4 and 89% at 0.3 and 0.2. Thousand Islands has 0.3 for its name's sake: 0.2 shows no more and looks like confetti again from orbit. Some 4 to 7% of beaches see none at any of them, so a landing has to look for its view.
- **Plain noise makes cushions.** Crests from 2 km to 250 m run out into headlands. Close up slopes stay smooth until the ribs of W5h join them.

**What they cost,** middle and 95th percentile of the GPU Frame at a beach of Thousand Islands, before the error at cliffs was raised; without islands it is open sea:

| | Without | With |
| --- | --- | --- |
| Low, 1280 × 720, an AMD integrated GPU (RDNA 2) | 10.0, 10.3 ms | 15.9, 16.6 ms |
| Ultra, 1920 × 1080, the RTX 5090 | 1.7 to 1.9, 1.8 to 1.9 ms | 2.2, 4.4 to 4.5 ms |

At Low 3.3 ms of the 5.9 is land that fills pixels, and 3 ms its triangles. At Ultra the slow Frames are the card's clock: every pass takes twice as long in them, even those with the same work.

**To make,** a Surface Chunk at eight of their beaches takes 2.9 ms from afar and 2.3 near the ground, on one thread of a Ryzen 7 9800X3D; at like coasts of the mainland 2.2 and 2.3. Without AVX-512 3.7 and 3.2 against 2.2 and 2.7. One noise after another it was 2.2 times as long from afar (`EightNoises`).

**The islands are split finer than other land.** At eye height 24 of their beaches took 3,286 Nodes at Low and 2,123 at High, and 3,438 and 2,694 since the error is large enough at cliffs and crests; 24 coasts of the mainland with as much land and slopes of 9.2° instead of 10.7° took 2,311 and 729. High wasn't timed again. The excess is in hills a few kilometres off, levels 11 to 14, where the stated error is some 15 times the real one of the middle Node. Tighter by what a small Node holds (crests, slope, height of its cliffs) it saved 5% at Low, and the coarser ground gave more dark teeth, so it stayed as it was.

**Pillars at the rim:** the land's noise came back over the islands' first metres as strong as it is beside them, hundreds of metres near mountains. The ground climbed 70 m within 3 m. Found by 400,000 pairs of places 3 m apart, each halved towards the larger difference; no true jump was left.

**Dark teeth** at the foot of steep banks come from the shadows' coarser grid. With the full grid in the shadow map the large ones went, and small ones came on slopes that had none.

**The coarse ground and the exact one** differ within 3 km of twelve places by 0.4 to 7.5 m in the mean and 11 to 49 m at most, in the small hills. Shores hardly move, but who looks for a view has to look at the exact ground.
