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
- **On the AMD integrated GPU (2026-12-24, e78be0ed)**, Low, 1280 × 720 output. Grass parts, p50 / p95: 5.07 / 5.11 ms at `meadow`, 5.83 / 5.87 at `edge` and 6.24 / 6.63 walking there. At `edge` that is `GrassBlades` 0.69, `GrassDraw` 2.73 and `GrassShading` 2.42 at p50. `Grass=false` took 2.9 and 4.0 ms off the GPU Frame there at p50 in two rounds, less than the parts, as the ground under the grass is then shaded instead; the 2.9 also holds about 1 ms of a drift in the foliage. The blade pass draws correctly since [#402](https://github.com/ShyRed/CaelithasEngine/issues/402)'s fix. More: [nature-results-igpu.md](nature-results-igpu.md).
- **Grass on and off there (2026-12-25, afc26d08),** Low, 1280 × 720 output, one launch, two alternating rounds. GPU Frame, p50 / p95: `meadow`, 10 s windows, 18.4 / 18.7 and 18.5 / 18.8 ms with grass, 14.9 / 15.6 twice without. The Edge walk with W and Shift held, 20 s windows, 26.3 / 29.6 and 26.3 / 29.3 with, 21.6 / 24.6 and 21.6 / 24.5 without. So grass costs 3.6 ms at `meadow` and 4.7 on the walk at p50, 3.2 and 4.8 to 5.1 at p95. Its parts take 5.1 / 5.2 ms at `meadow` and 6.6 / 6.9 on the walk, more than that, as the ground under it is shaded instead. `GrassBlades`, with its shadow lookup for each blade, takes 0.7 of it: no trouble on RDNA.
- **On the RTX 5090 (2026-12-25, 45e576f2)**, High at 67% to 1920 × 1080, with N6c's cards and N6d's field in, blades on and off in one launch, two rounds. The grass row's p95 against its 0.30 ms share: 0.34 and 0.34 ms at `meadow`, 0.36 and 0.36 on the Edge walk, and 0.30 on the walk's Frames at speed. GPU Frame with blades and without, p50 / p95: `meadow` 2.74 / 3.10 and 2.77 / 3.14 against 2.36 / 3.16 and 2.34 / 3.15; the walk 2.48 / 4.87 twice against 2.47 / 4.68 and 2.50 / 4.71. At `meadow` the GPU ran at a fraction of its memory clock, so its numbers are too high. More: [nature-results-exit.md](nature-results-exit.md).
- **Contact shadows,** sunlit view, bottom-of-frame grass crop: luma 53.0 with full contact shadows, 64.3 capped, 72.9 off. They darken the sward 12% instead of 27%.

**Look:** approved by the maintainer on 2026-12-21 ("Approve, and file the Anime speckle as a follow-up"), on the freeze sheet at the Meadow, Edge, Close and sunlit views and a 15 s wind clip. Earlier calls:
- look 3 with blades to 60 m;
- the 3 m reserve;
- contact shadows softened on blades.

**Left:**
- the blade atlas from the Leaf Generator ([#277](https://github.com/ShyRed/CaelithasEngine/issues/277));
- fields only within the blades' reach, and refused Nodes retried ([#278](https://github.com/ShyRed/CaelithasEngine/issues/278));
- Anime's outline speckle on blades ([#280](https://github.com/ShyRed/CaelithasEngine/issues/280)), since fixed: [shading-presets.md](../design/shading-presets.md);
- the circular bare ground, moved to N6c ([#158](https://github.com/ShyRed/CaelithasEngine/issues/158));
- grass casting sun shadows ([#247](https://github.com/ShyRed/CaelithasEngine/issues/247));
- the ground past the blades' 60 m, which is N6c's hand-over.

## N6c-2. Flowers and debris

**Result:** in progress ([grass-blades.md](../design/grass-blades.md), [ground-cover.md](../design/ground-cover.md)).
- **Grass Cards:** flower heads to 40 m and fallen leaves to 20 m, kept from the blades' candidates and roll, so they add no visits. Past the heads, the blades and the Ground Cover map carry the drift's colour; the terrain's litter gives up the leaves' 0.14.
- **Head atlas:** `FlowerHeadGenerator`, petals composed from `LeafGenerator`, made at runtime behind the tree meshes.
- **M3's Clumps** are gone from the sample, with their readiness, measure and Settled plumbing.

**Measured,** the cost prototype, as N6b. Grass parts p95 (`GrassBlades`, `GrassDraw`, `GrassShading`), two rounds, ms; N6c-1's from its own launch:

| Scene | With cards | N6c-1 | Cards |
| --- | --- | --- | --- |
| Meadow stop, still | 0.19 + 0.79 + 0.25 = 1.23 | 0.17 + 0.78 + 0.24 = 1.19 | 2,029 |
| Edge walk | 0.64 + 0.29 + 0.45 = 1.39 | 0.63 + 0.28 + 0.45 = 1.36 | 7,823 |

- **Divergence:** with each card finished in the blade pass, GrassBlades grew 0.39 to 0.65 ms at the Meadow and 0.11 ms on the walk. A card is kept in few threads of a wave, which waited on it; a card pass over the kept cards took it back to +0.02 and +0.01.
- **No grass** measured 0.3 to 0.6 ms faster than N6c-1's, which probably still drew the Clumps.

## N6d. Grass that bends and is trampled

**Result:** built; the maintainer chose the look on 2026-12-22 ("B") ([grass-interaction.md](../design/grass-interaction.md); research and Reference Set [nature-grass-trample.md](../research/nature-grass-trample.md)).
- **Interaction Field:** 64 m around the camera, written each Frame from the Grass Contacts the game adds, only where grass is still down. The sample's walking camera adds one until M4.
- **Grass:** blades, Grass Cards and flower heads lie its way and stand again after 20 s. With nothing pressed no pass runs.

**Measured** as N6b, the default wind, 22 s of settling, one launch a run, two rounds, `main` at 1ee821c. Grass parts with the field, p95 of their per-Frame sum, ms, against the gate of 1.56:

| | `main` | N6d | Difference |
| --- | --- | --- | --- |
| Edge walk | 1.450, 1.465 | 1.508, 1.505 | +0.06, +0.04 |
| Running in circles of 9.5 m, once round in 20 s | 1.386, 1.371 | 1.442, 1.428 | +0.06, +0.06 |

- **Both sides are in the slow mode of [#305](https://github.com/ShyRed/CaelithasEngine/issues/305)** in every one of these launches, so this is the dear case. Without it, an earlier build measured 1.109 and 1.108 on the walk against 1.049.
- **Meadow stop, feet off and on in one launch:** 1.319, 1.326 and 1.335, 1.452.
- **The circles** keep the grass down on the whole loop. A player on foot can't fill the 64 m; a fast Vehicle could press more, which is not measured.
- **Skipping Nodes no trail reaches** measured 1.521 and 1.508 on the walk, so it saved nothing and was dropped. The walk's rows are without it, the other rows with it.
- **A press pass of its own:** reading the field in the blade pass put the walk at 1.582 and 1.586, over the 1.56 gate, in a launch where no contact measured 1.568 and 1.575.
