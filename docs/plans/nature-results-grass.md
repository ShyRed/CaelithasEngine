# Nature foundation results: grass

What the grass sessions of the [nature foundation](nature-foundation.md) built and measured, N6a to N6d ([briefs](nature-foundation-sessions-grass.md)).

## N6a. Grass Field

**Result:** Built ([procedural-content.md](../design/procedural-content.md#grass-field); research and Reference Set [nature-grass-field.md](../research/nature-grass-field.md)). `SurfaceGrass.Build` writes a Node's Grass Field, 257 × 257 texels of density, height, four kind weights, flowers and flower kind, from the Surface Chunk and the CPU Scatter placed with a margin (`SurfaceScatter.WithMargin`, `ScatterChunk.Around`). It thins under crowns, is bare at trunks and rocks, and agrees with its neighbours along shared edges, inside a face, across a face edge and at a cube corner. Nothing reads it yet: N6b's blades are its first consumer.

**Measured** (laptop, AMD Ryzen 7 5800H, Release, the Bench at c014a00 with `--rounds 5`, one thread; Earth radius, level 17, 76 m Nodes; the Bench's forest of 3 m trees, bushes and rocks, several hundred crowns and footprints a Node):

| Benchmark | Median per Surface Chunk | Noise | Allocated |
| --- | --- | --- | --- |
| `GrassField.Node`: `SurfaceGrass.Build` alone | 7.28 ms | 2.3 % | 0 B |
| `GrassField.NodeAndPlace`: with the Scatter's placement at the field's margin | 8.01 ms | 1.0 % | 0 B |
| `Scatter.ForestNode`, for scale: the placement without a margin (the run before, 7d90529) | 0.38 ms | 0.9 % | 0 B |

The margin adds about 0.35 ms to a placement. The field is built once per Node on a Generation thread, beside the Surface Chunk the Scatter already needs; nothing reads it per Frame. Most of the time goes to the texels under the crowns and footprints and to combining the 66,049 texels; both are plain loops a later slice can split across threads or move to compute if the streaming budget asks.

**Contact Sheets** (Preview, Seeds 0 to 7, 77 m Nodes on a small hilly body, 0.6 m a pixel): `grass-field/meadow.png`, `parkland.png` and `forest.png` in the sample's previews, with trees at densities 0.03, 0.15 and 0.9. Median over the Seeds, min to max in brackets:

| Sheet | Cover | Flowers | In a drift |
| --- | --- | --- | --- |
| Meadow | 89.8 % (85.7 to 92.2) | 5.6 % (4.2 to 8.6) | 11.8 % |
| Parkland | 78.0 % (73.3 to 79.9) | 4.7 % (3.2 to 7.0) | 10.0 % |
| Forest | 62.1 % (59.9 to 64.4) | 2.8 % (1.6 to 3.7) | 5.9 % |

The meadow meets the Reference Set's targets: at least 80 % cover and 5 to 10 % in flower. Shade lowers both as the canopy closes, and flowers keep to the sun.

**Look against the photographs:** the first sheets showed a single crown leaving almost no grass beneath it and trunk bare discs about 3 m across, where the photographs show grass under a lone tree and 0.5 m rings at trunk bases. Crowns now stop 0.65 of the daylight and trunks bare 0.3 m with a 0.5 m fade.
