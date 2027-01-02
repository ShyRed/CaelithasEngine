# Light Tiles: finer light on rough ground

Status: built beside W5h's mountains · Package: `CaelithasEngine.Rendering` (`TerrainLight`, `LightPool`, `RenderingSettings.FineLight`, `TerrainOptions.LightTiles`)

A Node takes each normal from its points on both sides, so what is narrower than some four of them shows in its outline and not in its light. Walls of ribs were lit like soap. A **Light Tile** holds a Node's normals at half the spacing of its points, 129 × 129 of them, for the light alone.

Measured on seven views of steep mountains at High, 1080p, on walls: how far a Node's light lies from that of its four children, as a root mean square.

| Distance | A point every | Light off by |
| --- | --- | --- |
| 1.5 to 4 km | 5 to 21 m | 3 to 4° |
| 4 to 10 km | 10 to 83 m | 6 to 7° |
| 10 to 20 km | 38 to 166 m | 8 to 9° |

## Decisions

| Decision | Why |
| --- | --- |
| Finer normals, not finer Nodes | On the same walls a pixel error of 4 instead of 8 changed nothing, as the floor of one Node side decides there; 2 looked like Light Tiles and took 4,900 to over 8,000 slots, at 158 KB each, instead of 2,048 |
| A tile is the normals of the Node's four children, built and thrown away but for these | No Surface needs to know of it, and where the children take over they are lit by the same normals, to the 0.1° they are packed in |
| At the end of its morph a Node whose parent has a tile is lit by its own points' normals, not the parent's | They are what the parent's tile shows, so no seam and no jump |
| The ground says who gets one: an error over a fifth of the points' spacing (`ISurface.NodeError`), then a gain of at least 3° once it is made | Walls, gorges and gullies alike, and no list of landforms. A Node that gained nothing isn't tried again while it is remembered |
| Once 32 tiles of a level are made and fewer than one in 16 gained, no more of that level are | The error alone says "rough" of nearly every Node. Counted on 160 Nodes a level: on a cratered moon none gains from 42 m between points down to 3 m, though all are rough by it; on steep mountains nearly all do from 10 km to 38 m, half at 10 m, hardly any at 2 m |
| Memory is taken with the first tile that gains | Ground that gains by none holds none |
| Where the Node beside shows less of its tile, or has none, a tile fades to as much within an eighth of the Node | Both sides are lit alike at every moment, also while one comes in. The record carries it in 15 steps an edge |
| Made after everything else, in the `Assets` band, 16 at once | The Node is there meanwhile, only plainer. The tile fades in over 0.4 s |
| A Node that changes in a [step of the ground](terrain-change.md) loses its tile as its ground goes over, and gets another | A tile of the ground before would light shapes that are gone |
| Normals in a storage buffer, ten bits an axis, blended in the fragment shader | No image, no descriptor and no border texels |
| The pre-pass keeps the points' normals | Only occlusion and contact shadows read them, which reach metres, and these walls are kilometres away |
| From Medium up, by entry points and shader modules of its own | At Low even an unused test per pixel costs. The others stay the same code to the byte |
| The lit entry points hand over no more than the others do, in the same places | One more output of the terrain's vertex shader [lost the device](gpu-workarounds.md) on an AMD GPU, where no pixel read it, and nobody knows why. The point in view axes is the point from the eye, turned, so the pixel works it out and its place takes where the pixel lies in the tile; the slot goes above the terrain's index |
| Lit pipelines only for a terrain whose ground may gain, made on a thread of their own (`TerrainDraw.UseFineLight`) | Other ground is drawn with what it always was. Nobody waits: until they are there the terrain is lit by its points |
| The tiles are a buffer bound as a set of its own | No shader takes their address out of a buffer, which an AMD compiler got wrong and lost the device ([gpu-workarounds.md](gpu-workarounds.md)) |
| A Node's record says its tile's slot and both shares in the one number it had to spare | A longer record lost the device: `terrain-cull.slang` copies records by a length of its own |
| From high up a tile's light leans to level as the points' does | Hidden there, two levels of Nodes would meet in different light |
| Only for ground with a `TerrainMaterial` | The stand-in colours are for ground whose textures are still loading |

A tile is made on a lane of the Generation pool and not as a Generator's run, so it doesn't step aside within a tile.

## Limits

- **Light alone:** outlines, shadows and which Surface Class covers a place stay as coarse as the points.
- **Twice as fine is not exact:** four times comes close, at 264 KB and 16 grandchildren a Node.
