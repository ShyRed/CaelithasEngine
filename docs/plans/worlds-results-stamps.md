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
| `HeightStage` on one thread at 256² | 95 to 140 ms more with `VolcanoChains` 1, of a Bake of some 4 to 5 s; 220 to 240 ms with 3 |
| Memory | One byte a cell of the coarse map, 0.4 MB, in bodies that have volcanoes |
| Level Error of coarse ground | At most 11% more on levels 0 to 2 on one of three bodies, 4% on levels 3 to 5 on another, else the same |

**Not measured yet:** Nodes in view, Frame times, and the Bake with play's threads. They come with the volcanic planet.

### Weak spots

- From orbit a young volcano is a rather even shape with a large cap of snow.
- Seen from the shore a shield is a long, low line, as real ones are. Who expects a steep cone won't find one yet.
- On a map of the whole body chains look like strings of dots, since the ridge between them lies under water.
