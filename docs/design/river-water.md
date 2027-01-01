# The water of a body's rivers

Status: built · Package: `CaelithasEngine.Procedural` (`LargeRivers`, `RegionErosionStage`, `RegionRivers`, `RiverSums`) · Extends [river-network.md](river-network.md)

No river goes on with less water than came, but for what the air takes and what seeps away as said below ([#602](https://github.com/ShyRed/CaelithasEngine/issues/602)). Three sources say how much there is, and they don't drain all land alike: the coarse map for large rivers, each region's solve for its small ones, and the next region's.

| Where they meet | Rule | Why |
| --- | --- | --- |
| **A small river joins a large one** | If more comes to a cell of a large river than that carries, all that runs there has less by one share, from its springs on (`RegionErosionStage`, in the layer `flow`) | The large one is the body's and can't wait for solves. So the small ones fit to it, and as they all lose the same share they still add up |
| **Inside a region** | Way and water are one solve's | They add up by construction |
| **From one region into the next, or where finished ground turned a way** | What the next solve doesn't know of goes on with the river until that has as much by itself, and seeps away evenly over at most 15 cells (`RegionRivers.Carried`) | To follow it to the river's end a region's middle would have to wait for its neighbours' solves. About 30 such places a body |

**How much it was,** on 17 whole bodies of the game's size, each with 0.9 to 2.3 million cells of small rivers: a river went on more than a tenth narrower at 484 to 2,624 places a body, at one from 173 to 20 m, and does at 0 to 8 now. `preview body` with `"layer": "rivers"` counts it for any Recipe and marks the places on a map (`RiverSums`).

## Limits

- **It seeps:** up to a ninth of a river's water from one cell to the next, a twentieth of its width, at some dozens of places a body.
- **A crossing right before a large river** leaves no way to seep. On 4 of the 17 bodies one joint is like that, the worst from 116 to 27 m. There the width changes evenly over the last stretch, as it does at every node.
- **Rivers that had to fit** are about a fifth narrower in the middle, and 1 to 2% of a body's small river cells fall below the smallest width.
- **Hollows too small to show as lakes** lose water to the air where a body asks for that. It is taken from the river over those 15 cells too, and not at one.
- **A large river may begin wider than what comes to it,** as the coarse map brings water there on ways no small river takes.
