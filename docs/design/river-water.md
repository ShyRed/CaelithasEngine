# The water of a body's rivers

Status: built · Package: `CaelithasEngine.Procedural` (`LargeRivers`, `RegionErosionStage`, `RegionRivers`, `RiverSums`) · Extends [river-network.md](river-network.md)

No river goes on with less water than came, but for what the air takes and what seeps away as said below, and none is wide all at once ([#602](https://github.com/ShyRed/CaelithasEngine/issues/602)). Three sources say how much water there is, and they don't drain all land alike: the coarse map for large rivers, each region's solve for its small ones, and the next region's.

| Where they meet | Rule | Why |
| --- | --- | --- |
| **A large river begins** | It has all the water at once that no other large river brings it (`LargeRivers.WaterOf`) | The coarse map says what leaves a coarse cell. Short stretches above another large river's joint had almost none, and rivers of 160 m ran into them |
| **More comes to a large river than it carries** | All rivers that run there have less by one share, from their springs on (`RegionErosionStage`, in the layer `flow`) | The large one is the body's and can't wait for solves. So small ones fit to it, and as they all lose the same share they still add up |
| **Less comes to its spring than it begins with** | The largest river that comes there goes on as the large one, and widens to it evenly over its last stretch, one fine cell; from a brook where next to nothing comes (`RegionRivers`) | The large river itself can't begin thinner, as no solve is known when it is made. Seen from the small one it is the same, and it only rises |
| **Inside a region** | Way and water are one solve's | They add up by construction |
| **From one region into the next, or where finished ground turned a way** | What the next solve doesn't know of goes on with the river until that has as much by itself. What two solves disagree about seeps away evenly over at most 15 cells (`RegionRivers.Carried`) | To follow it to the river's end a region's middle would have to wait for its neighbours' solves. 32 to 106 such places a body without lakes |

`RegionRivers.Carried` is no value of the Recipe: it says how far solves may disagree, not how a body's ground takes up water.

## How much it was

Every region of 17 bodies at the game's size, each with 0.9 to 2.3 million cells of small rivers.

| Places a body | Before | Now |
| --- | --- | --- |
| A river goes on more than a tenth narrower | 484 to 2,623 | 0 to 8 |
| A large river begins at once wider than what comes to it, by over 1.4 times | 618 to 4,008 | 66 to 721 |
| One grows by more than a tenth of its width from one cell to the next | 242 to 3,724 | 167 to 1,308 |

`preview body` with `"layer": "rivers"` counts it for any Recipe and marks the falls on a map (`RiverSums`). Neither a body's waters nor a region's solve or rivers takes measurably longer.

## Limits

- **It seeps:** up to a ninth of a river's water from one cell to the next, a twentieth of its width, at some dozens of places a body.
- **A crossing right before a large river** leaves no way to seep. On 4 of the 17 bodies one joint is like that, the worst from 116 to 27 m. There the width changes evenly over the last stretch.
- **Large rivers that lose water to a lake they run through** do so in one cell. The eight places on one dry body are two of these and six small rivers that lose water to the air inside a region.
- **Springs to which no cell of land drains,** such as one right beside another river: 66 to 721 a body, where a large river stands there as wide as it is. It was 88 to 835.
- **Rivers that had to fit are narrower than before.** On two bodies some 700 and 560 joints have rivers more than a tenth narrower, 24 each less than half as wide, and 1 to 2% of a body's small river cells fall below the smallest width. Their valleys are the solve's and don't change.
- **Hollows too small to show as lakes** lose water to the air where a body asks for that. It is taken from the river over those 15 cells too, and not at one.
