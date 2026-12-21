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

## N6b. Blades

**Result:** Built ([#279](https://github.com/ShyRed/CaelithasEngine/pull/279), [grass-blades.md](../design/grass-blades.md), research and Reference Set [nature-grass-blades.md](../research/nature-grass-blades.md)).
- **Generation:** blades grown each Frame from each Node's Grass Field: a tile pass, a blade pass with a stratified roll, and two counted indirect draws (15 and 7 vertices).
- **Shading:** sun visibility per blade, contact shadows capped at half on blades.
- **Wind:** gusts on axes fixed to the ground.
- **Density on High:** 400 blades/m² to 3 m, none past 60 m. At the Meadow stop the first View draws about 86,000 blades (27,600 near, 58,100 far).
- **#197:** the visual-only Generators are marked `[VisualOutput]`.

**Measured** on a laptop RTX 3070 (115 W): High at 67% to 1920 × 1080, Photoreal, TAA, SDR, uncapped, the default wind, a 600-Frame warm-up, 3,000-Frame windows, two rounds alternating in one launch. Times are ms, p50 / p95.

| Scene | Blades | M3's Clumps | No grass | Grass parts p95 (gate 1.56) |
| --- | --- | --- | --- | --- |
| Meadow stop, still | 5.44 / 5.74 | 6.11 / 6.34 (at 5 m) | 5.37 / 5.61 | 1.15, 1.16 |
| Edge walk | 9.99 / 13.22, 10.09 / 13.02 | 11.30 / 14.36 (at 5 m) | 10.27 / 13.03 | 1.30, 1.30 |

- **The bar** (the maintainer: "Two gates"):
  - **Gate 1:** the grass parts (`GrassBlades`, `GrassDraw`, `GrassShading`) are within the RTX 5090's 0.30 ms share × 5.2.
  - **Gate 2:** the GPU Frame's p50 with blades is at most with Clumps. Blades were 0.3 ms (Meadow) and 0.9 ms (Edge walk) cheaper than the Clumps at the 5 m radius, and cost less again at 3 m.
- **The 5 m radius** measured 1.547 / 1.552 at Meadow and 1.591 / 1.596 on the walk, over the gate; the maintainer took the 3 m reserve.
- **Cost against no grass:** about +0.1 ms on the Frame.
- **Earlier batches:** per-pixel sun shadows on blades cost about 1 ms of their shading (the split: shading 1.34 ms with them, 0.34 without), so the sun is taken per blade. Vertex pulling cost 0.55 ms more than instancing.
- **Deferred:** the RTX 5090 rows go to [#221](https://github.com/ShyRed/CaelithasEngine/issues/221).
- **Contact shadows,** sunlit view, bottom-of-frame grass crop: luma 53.0 with full contact shadows, 64.3 capped, 72.9 off. They darken the sward 12% instead of 27%.

**Look:** approved by the maintainer on 2026-12-21 ("Approve, and file the Anime speckle as a follow-up"), on the freeze sheet at the Meadow, Edge, Close and sunlit views and a 15 s wind clip. Earlier calls:
- look 3 with blades to 60 m;
- the 3 m reserve;
- contact shadows softened on blades.

**Left:**
- the blade atlas from the Leaf Generator ([#277](https://github.com/ShyRed/CaelithasEngine/issues/277));
- fields only within the blades' reach, and refused Nodes retried ([#278](https://github.com/ShyRed/CaelithasEngine/issues/278));
- Anime's outline speckle on blades ([#280](https://github.com/ShyRed/CaelithasEngine/issues/280));
- the circular bare ground, moved to N6c ([#158](https://github.com/ShyRed/CaelithasEngine/issues/158));
- grass casting sun shadows ([#247](https://github.com/ShyRed/CaelithasEngine/issues/247));
- the ground past the blades' 60 m, which is N6c's hand-over.
