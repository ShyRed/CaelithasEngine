# Nature foundation results: grass

What the grass sessions of the [nature foundation](nature-foundation.md) built and measured, N6a to N6d ([briefs](nature-foundation-sessions-grass.md)).

## N6a. Grass Field

**Result:** Built ([procedural-content.md](../design/procedural-content.md#grass-field); research and Reference Set [nature-grass-field.md](../research/nature-grass-field.md)). `SurfaceGrass.Build` writes a Node's Grass Field, 257 × 257 texels of density, height, four kind weights, flowers and flower kind, from the Surface Chunk and the CPU Scatter placed with a margin (`SurfaceScatter.WithMargin`, `ScatterChunk.Around`). It thins under crowns, is bare at trunks and rocks, and agrees with its neighbours along shared edges, inside a face, across a face edge and at a cube corner. Nothing reads it yet: N6b's blades are its first consumer.

**Measured** (COST_MACHINE, Release, `GrassField.Node` and `GrassField.NodeAndPlace` in the Bench, one Generation thread, Earth radius, level 17, 76 m Nodes, the Bench's forest of 3 m trees; ms per Surface Chunk, median):

COST_TABLE

**Contact Sheets** (Preview, Seeds 0 to 7, 77 m Nodes on a small hilly body): `grass-field/parkland.png` and `grass-field/forest.png` in the sample's previews.

STATS_TABLE
