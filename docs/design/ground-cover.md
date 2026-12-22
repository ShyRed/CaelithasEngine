# Ground cover

Status: built (N6c-1; flowers and debris N6c-2) · How the ground under and past the grass blades reads as grass, so the hand-over from blades to ground does not show. Research and Reference Set: [nature-meadow-ground.md](../research/nature-meadow-ground.md). The mechanics are in `GroundCover` (its CPU twin `GroundCover.Twin`), `ground-cover.slang`, `ambient.slang`'s `groundCoverAt` and `terrain.slang`'s sward term. The blades: [grass-blades.md](grass-blades.md). The field: [procedural-content.md](procedural-content.md#grass-field).

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Where the ground learns about the grass | A **Ground Cover map**: every drawn Node's Grass Field splatted from above into 512² texels of 0.5 m around the first View's camera (to 128 m) | Terrain Nodes come at every level and Grass Fields at one; a map needs no Node mapping and follows the canopy map's pattern ([sky-ambient.md](sky-ambient.md)) |
| Its lattice | On the plane square to the body's radius at an anchor, kept until the camera strays 1 km; the centre moves on it by whole steps of 8 texels (4 m); a ground point's texel is found on the anchor's lattice, then shifted by the centre's whole texels | A texel's ground never moves as the camera walks, so the map never resamples; a whole redraw costs about 0.43 ms, which a one-texel step put in over 5% of the Edge walk's Frames (N6c-1's hold) |
| Toroidal images (#285) | A texel lies in the images at its place on the anchor's lattice modulo 512; the receivers clamp to the map's edge themselves and sample with a wrapping sampler at that place | A move keeps every texel already drawn where it is |
| A new anchor | Drawn into the other of two layers; the receivers crossfade over 0.5 s | A re-anchor would otherwise pop the 0.5 m colour |
| Redraws | When the centre moves a step (4 m walked), the band that enters: its sums cleared and splatted from the Nodes whose footprint (the box of their ground points, found once a Node and anchor) meets it, it and the ring inside it resolved, and the edges the map left, whose neighbours it now clamps (`GroundCover.BandsOf`); the mips whole. The whole map when a Node arrives or leaves, a new anchor starts, a Node's arrival passes a quarter, or the centre jumps past half the side | The map then holds what a whole redraw draws, bit for bit (the scatter-grass Gpu test), for a strip of about 8 × 512 texels; its own pass, `ground cover`, is timed apart and counts in the grass total |
| Per texel | Sward map: the kinds' mean colour, with the flower kind's mixed in by the drift's cover from above (`750 × flowers × π × 15 mm²`, as the blades take past the heads), as its square root for 8 bits, and the cover; ground map: the litter that shows (`litter × (1 − density)`), the share of a field's arrival, the height | What the terrain's sward term needs, in two RGBA8 images |
| Filtering | Five levels, four mips made by blits, sampled with the pixel's own gradients | Grazing views past about 60 m would alias. Its levels' texels lie on the lattice, and the sampler wraps: within half a level's texel of the map's edge a sample takes some of the far edge, and the coarsest level's texels can straddle the edge; both where it fades out |
| One layer | The first drawn Node's grass layer feeds the map; another layer's Nodes are left out | Each layer's Node offsets are from its own centre; a game draws one body's grass at a time |
| Arrival | Each Node's samples weighted by its blades' arrival (`GrassDraw.ArrivalOf`) | The ground fades in with the blades |
| Past the map | Its outer 32 texels fade out into `TerrainMaterial.Sward` | A colour to the horizon, and where no field has arrived |
| The sward term | Where Flat and Slope lie: the base colour (0.30 of the kinds') under drawn blades, turning to what a sward shows between 0.6 and 0.85 of the blades' far distance, before they shrink; there, the tips (1.10, 1.15, 0.75 of the kinds') mixed with the base by the gap fraction `exp(−0.5 · 4 · cover / cos θ)`; litter brown where litter shows; the layers' soil where the field is bare | Gaps between drawn blades are a sward's shaded floor, not soil; a real sward from far shows its tips (nature-meadow-ground.md, sections 3 and 5) |
| Far variation | The sward takes the layers' macro tint to the power 0.7 | A far slope past the map is not one flat colour; no repeat shows at 1:1 (N6c-1, batch 2) |
| Fine detail | The sward and the litter keep the layers' colour over its mean, clamped to 0.3 to 2.5 | Neither reads as flat paint under the crowns; far off the mips filter it to about 1 (N6c-1, batch 3) |
| Litter | Dry beech leaves in shade (0.19, 0.12, 0.055), where the field's litter shows through its cover | Litter falls tenfold over 10 to 15 m from an edge; the field follows the crowns' shade |
| Herb layer (N6c-2) | The terrain draws up to 0.6 of the litter as low herbs (the sward's tips in shade) where the field's shade blades thicken from 0.08 to 0.25 cover; the field keeps a sparse shade cover of blades (the sample's `LightFloor` 0) | A forest floor stays green over its litter in clumps, bare in the deepest shade, as the beech-floor photographs show, without a meadow's blades or a map channel (the maintainer: "A sparse green herb layer in this slice") |
| Fallen leaves (N6c-2) | The grass draws litter's leaves as cards to 20 m; the terrain's litter gives up their share, `0.14` (High's 40 leaves per m² of about 35 cm²), fading out over the cards' last 15% | Counted once: the near floor keeps its litter, not stripped to soil by a whole debris share (N6c-2's critique) |
| Trunk rings | None of their own: the roots' meshes and the litter under the crowns stand in | Litter already covers the floor under every crown, so a ring is not seen apart from it at the stops; a field channel for it would cost a byte the texel does not have |
| Opt-in | `TerrainMaterial.Sward`, null by default | Terrain without grass, and the `terrain-*` fixtures, keep their output |
| Root darkening | On the blades, by density (grass-blades.md) | The blades' roots and the ground beneath meet at the same shade |

## Cost

The map's writes and the terrain's extra fetch count in the grass total against the 1.56 ms gate. On the Edge walk the map redraws about 55 times in 3,000 Frames, 31 for its centre and 24 for its Nodes (N6c-2; measure's `groundCoverRecentres` and `groundCoverNodeRedraws`). With the toroidal band (#285) the walk's summed `ground cover` time fell from about 30–36 ms to about 21–23 ms a window on a laptop RTX 3070 (115 W): a band costs about 0.2 ms against about 0.7 for a whole redraw, estimated from the sums. A band still blits every mip whole, and Nodes still redraw the whole map: #292. Memory: 2.8 MB for both images with their mips and layers, 8 MB of splat sums.

## Not yet

- The map per View; one follows the first View's camera.
