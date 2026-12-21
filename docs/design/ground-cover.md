# Ground cover

Status: built (N6c-1) · How the ground under and past the grass blades reads as grass, so the hand-over from blades to ground does not show. Research and Reference Set: [nature-meadow-ground.md](../research/nature-meadow-ground.md). The mechanics are in `GroundCover` (its CPU twin `GroundCover.Twin`), `ground-cover.slang`, `ambient.slang`'s `groundCoverAt` and `terrain.slang`'s sward term. The blades: [grass-blades.md](grass-blades.md). The field: [procedural-content.md](procedural-content.md#grass-field).

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Where the ground learns about the grass | A **Ground Cover map**: every drawn Node's Grass Field splatted from above into 512² texels of 0.5 m around the first View's camera (to 128 m) | Terrain Nodes come at every level and Grass Fields at one; a map needs no Node mapping and follows the canopy map's pattern ([sky-ambient.md](sky-ambient.md)) |
| Its lattice | On the plane square to the body's radius at an anchor, kept until the camera strays 1 km; the centre moves by whole texels on it | A texel's ground never moves as the camera walks, so the map never resamples |
| A new anchor | Drawn into the other of two layers; the receivers crossfade over 0.5 s | A re-anchor would otherwise pop the 0.5 m colour |
| Redraws | Only when the centre moves a texel, a Node arrives or leaves, or one is still growing in | About three a second walking |
| Per texel | Sward map: the kinds' mean colour (as its square root, for 8 bits) and the cover; ground map: the litter that shows (`litter × (1 − density)`), the share of a field's arrival, the height | What the terrain's sward term needs, in two RGBA8 images |
| Filtering | Five mips by blits, sampled with the pixel's own gradients | Grazing views past about 60 m would alias |
| Arrival | Each Node's samples weighted by its blades' arrival (`GrassDraw.ArrivalOf`) | The ground fades in with the blades |
| Past the map | Its outer 32 texels fade out into `TerrainMaterial.Sward` | A colour to the horizon, and where no field has arrived |
| The sward term | Where Flat and Slope lie: the base colour (0.30 of the kinds') under drawn blades, turning to what a sward shows between 0.6 and 0.85 of the blades' far distance, before they shrink; there, the tips (1.10, 1.15, 0.75 of the kinds') mixed with the base by the gap fraction `exp(−0.5 · 4 · cover / cos θ)`; litter brown where litter shows; the layers' soil where the field is bare | Gaps between drawn blades are a sward's shaded floor, not soil; a real sward from far shows its tips (nature-meadow-ground.md, sections 3 and 5) |
| Far variation | The sward takes the layers' macro tint to the power 0.7 | A far slope past the map is not one flat colour; no repeat shows at 1:1 (N6c-1, batch 2) |
| Opt-in | `TerrainMaterial.Sward`, null by default | Terrain without grass, and the `terrain-*` fixtures, keep their output |
| Root darkening | On the blades, by density (grass-blades.md) | The blades' roots and the ground beneath meet at the same shade |

## Cost

To be measured (N6c-1's hold): the map's writes and the terrain's extra fetch count in the grass total against the 1.56 ms gate. Memory: 2.8 MB for both images with their mips and layers, 8 MB of splat sums.

## Not yet

- Flowers' colour in the map, and debris items whose share the ground's litter gives up near the eye (N6c-2).
- The map per View; one follows the first View's camera.
