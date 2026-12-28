# Terrain materials

Status: built in M3 slice 16 ([plan](../plans/m3-slices-rendering.md#16-pom-and-terrain-materials)) · Package: `CaelithasEngine.Rendering` (`TerrainMaterial`, `TerrainLayer`; internal `TerrainDraw.TextureOrigin`, `terrain.slang`) · Research: [pom-and-terrain-texturing.md](../research/pom-and-terrain-texturing.md), section 5 of [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md#5-triplanar-terrain-and-the-seam).

How a terrain's ground is textured and lit. Split out of [terrain-rendering.md](terrain-rendering.md), which keeps the mesh, morph and culling. Parallax itself is in [materials.md](materials.md#parallax).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Layers | Shore, Flat, optional Slope, Steep, each a `Material` in the material table | One record and bindless path for meshes and ground; generated maps work unchanged |
| Choice | Rules by height and slope, then the two strongest blended by height (Mishkinis) | No weight maps to stream; stones of one layer show through another |
| Projection | **Body-fixed Triplanar**: three planes along the body's axes, tightened weights, 5% taken off each so most ground samples one or two | The same coordinates on both sides of a cube-face edge: no seam |
| Coordinates | Per View and terrain, the eye in repeats less whole multiples of 7, in double; per vertex, its eye-relative point in repeats | Shared vertices are bit-identical already, so their coordinates are too; no planet-scale float |
| Normals | Whiteout per plane (Golus), coordinates sign-corrected so no plane is mirrored | Cheap, and correct on both sides of each axis |
| Parallax | Dominant plane, first layer only, fading out as that plane's weight falls from 0.9 to 0.6 and as the two layers' weights close within 0.2 | Three loops per pixel cost too much; the fades keep the shift from jumping where the dominant plane or layer changes |
| Sward | `TerrainMaterial.Sward`: where Flat and Slope lie, the ground takes the sward's colour from the Ground Cover map, or this colour past it ([ground-cover.md](ground-cover.md)) | The ground under and past grass blades reads as grass, and the hand-over does not show |
| Tint | `TerrainMaterial.Tint`, null by default: one colour for all ground but its snow and the sea floor, with the layers' fine detail near by. From 800 m off it is that colour alone and none of the layers' detail is sampled; `Snow` says where snow lies | A stand-in for other worlds until W7b, which removes both ([sample-worlds.md](sample-worlds.md#its-grounds-colour)). Without them world 12 from orbit takes 3 to 5 ms less on the AMD integrated GPU |
| Far field | `TerrainMaterial.FarField`: past the Ground Cover map the sward varies in 220 m patches of kind and brightness, and past the drawn trees the ground they grow on takes their canopy's colour | A far slope is neither one colour nor a repeat, and the forest does not end where its trees stop drawing |
| Shading | The View's Shading Preset, as meshes; the stand-in colours too; no Anime rim (`SurfaceData.rim` 0) and no Anime lines (the ground stencil bit, [shading-presets.md](shading-presets.md#outlines)) | Anime and Photoreal both reach the ground; ground is grazing almost everywhere, so a rim would wash it out, and every gentle brow became a line across the screen |

## Layers and their rules

`TerrainInstance.Material` takes a `TerrainMaterial`. Each `TerrainLayer` is a `Material` (`new TerrainLayer(material)`, such as one from `Renderer.CreateMaterial` with slice 5's maps) or a colour and a normal map, which become a fully rough Material without height, made once per terrain and texture pair so setting the material again reuses its row. A Material's `TextureScale` must be whole numbers on terrain (the setter throws otherwise): the texture origin moves by whole repeats as the eye travels, and only a whole scale hides those moves. Setting the material builds the four Materials (Slope falls back to Flat). Each Frame the terrain uses them in the material table, which wants their textures at full detail, height maps included even at a height scale of 0, since layers blend by height; the ground keeps its stand-in colours until every texture of every layer has at least its tail on the GPU, and keeps them for good if one fails, so a half-loaded material never shows. Each drawn Node's record carries the four rows; the shader reads the table through the View's constants (`ViewConstants.materials`), since the 128 push-constant bytes are full.

Rule weights per pixel: Steep from a slope cosine of 0.93 to 0.80 (about 22 to 37 degrees); Shore below 4 to 40 m above the radius, on what is not steep; of the rest, Slope from a cosine of 0.985 to 0.95 (about 10 to 18 degrees), Flat elsewhere. Snow above 2,200 to 2,600 m and the sea floor keep their stand-in colours. The two largest weights, each less the third largest, are renormalised, so where three overlap (a shore on a gentle slope) the second and third swap at weight 0, not at the weight they share. Each layer scores `weight + 0.5 · height` and shows where its score is within 0.2 of the better one. With the two weights summing to 1, a layer at weight 0 never shows, so layers fade in without popping, and a layer under 1/32 is not sampled. The research's Mishkinis form, `weight + height`, lets a layer at weight 0 show at half strength where it is tall, which pops as it enters; halving the height's share fixes that.

## Coordinates and the seam

`TerrainDraw.TextureOrigin` takes the eye's body-fixed position in repeats (`1 / TileSize` per metre) and removes whole multiples of `MacroRepeats` (7) per axis, in double. The vertex shader passes each vertex's eye-relative point in body axes, the same float3 the morph produces, and the fragment works out `origin + relative / TileSize` (`TerrainDraw.TextureCoordinates`). Shared vertices are bit-identical across Nodes ([terrain-rendering.md](terrain-rendering.md#morph-and-edges)), so their coordinates are too, on any face and at any level. Near the eye both terms are small; a point 1 km away is 250 repeats out, where a float step is 1.5e-5 of a repeat.

This replaces the plan's per-Node centre: a per-Node origin would need its own reduction and offset, and two Nodes would still round a shared point differently. A per-View origin needs no Node input at all. As the eye moves, the origin and the relative point move in opposite directions, and the macro sample's quarter turn keeps whole multiples of 7 whole, so neither sample swims.

Each plane `a` takes `(s · T[b], −T[c])`, with `(a, b, c)` cyclic and `s` the sign of the normal along `a`, so its image is not mirrored on the far side and its +Y runs along `+c`. Plane weights are `max(|n| − 0.3, 0)²`, normalised, less 0.05 each and renormalised, so a plane fades out to 0 rather than being cut. The planes then blend by height as the layers do, scoring `weight · (1 + 0.5 · height)`: the height is the two layers' mixed by their weights, so it does not change where the layers swap, and it scales with the plane's weight, so a plane fading out cannot win by height. Near a cube corner, where all three planes take a third and each is stretched by up to 1.7, the ground shows patches of each projection instead of all three over each other. Each layer's colour is tinted to break up the repeat: the same texture turned a quarter and 7 times larger, read at mip 5 or coarser, where its shapes have blurred into colour, over its mean (the last mip), mixed in at 0.6. A full-detail macro sample, averaged in as first built, drew slice 5's grass blades and soil gaps seven times too large, as dark patches near the eye.

## Normals and lighting

Per plane, the layer's normal map (BC5, OpenGL style) is whiteout-blended with the ground's normal in that plane's frame: the map's xy plus the ground's in-plane components, the map's z times the ground's component along the plane's axis. That is then turned back to body axes and weighted. Snow and the sea floor keep the ground's normal. The ground then goes to the View's `ShadingModel` as a dielectric `SurfaceData` with the layers' roughness and occlusion, lit like a mesh through `lightSurface`: the light's visibility is the sun's shadow maps' (slice 20) times a smooth terminator on the ground's own normal, shaped by the preset's `shadow`, so Anime's hard step reaches the ground. The stand-in colours are lit the same way, fully rough, with the shadow maps' visibility alone. Both write `stored(light)`. Neither pipeline discards or writes depth, so terrain keeps early depth.

## Parallax on terrain

Only on the plane with the largest weight, with the first layer's height map, in that layer's repeats. The eye ray is taken in that plane's frame and the steps and fades are the mesh's ([materials.md](materials.md#parallax)), times a fade from 1 to 0 as the plane's weight falls from 0.9 to 0.6, and another as the two layers' weights close from 0.2 apart to equal, where the first layer, whose height map drives the shift, changes. Every sample of that plane, for both layers, uses the shifted coordinates with the unshifted gradients; the other planes are not shifted.

## The fine detail's fade

The layers' colour fades to its mean where a rendered pixel's length along the view reaches a quarter to 0.6 of the texture's repeat: about 31 to 48 m away on level ground from standing height at 1080p and a 67% Render Scale, farther at more pixels and on ground that faces the eye. Anisotropic filtering averages along the view only, which leaves each column of the texture its own mean, and the same columns return every 4 m: rays towards the horizon. Captures with the detail and the macro tint each switched off showed that the detail draws them. The macro tint stays, so the middle distance is not flat, and the normals, roughness and occlusion do not fade. The fade holds with and without a far field.

Noise swells in the detail's place were built and dropped (the maintainer, 2026-12-22): they drew broad streaks of their own on the sunlit slope. Under the home's grass no repeat was seen near the eye. On bare ground it is: there [hex tiling](texture-repeat.md) hides it.

## The far field

`TerrainFarField` (N8a) covers the ground past what is drawn on it. The game sets it, with `TerrainForest` holding the masks of its own tree Scatter, and sets it again when the trees' reach changes. Decided:

- **Noise per pixel, not baked per Node.** Vertices there lie 20 to 170 m apart, too coarse for 220 m patches, and a baked map would be one more thing to stream. Noise in the body's axes needs no Asset, no memory and no seam handling ([nature-far-field.md](../research/nature-far-field.md)).
- **Coordinates as the textures':** `TerrainLook` holds, per View and terrain, the eye in noise cells less whole periods, in double. The period is 1,024 cells (225 km), and every octave is a whole multiple of the first, or it would jump where the origin wraps.
- **Bare ground can have the patches too** (`TerrainFarField.VariesBareGround`), from as near as the game says (`PatchesFrom`): for planets nothing grows on yet ([texture-repeat.md](texture-repeat.md)).
- **The mean stays the sward's.** Dry and wet tints are the square root of their ratio and its inverse, so the Ground Cover map hands over to the same colour on average. The patches fade in from 128 m, the map's edge, to 280 m; inside it nothing changes.
- **No repeat:** over the same range the sward drops the layers' macro tint and fine detail. Anisotropic filtering keeps both sharp along a slope, where they repeat every 28 m and every 4 m and drew a grid.
- **Footprint from distance and lean**, not from screen derivatives, which are constant over a triangle and would show the far grid's facets. A field fades out as a pixel nears its cell size.
- **The forest** lies over every layer, as trees grow on ground up to 32 degrees that is mostly Steep. It fades in from 0.75 to 0.95 of the trees' reach, under the last of them. Its height and slope are morphed as the vertex is, so its edges do not step between Nodes. Its colour is measured against the Impostors in front of it, in sun. It is a closed forest at every Quality, though Low and Medium draw fewer of the trees in front: approved so (the maintainer, 2026-12-22).
- **Its crowns stand.** Noise on the ground lies flat, and a grazing eye saw it squashed into ripples. Four height layers of one noise, fixed to the ground and shifted along the eye's ray, read as upright crowns and hold still as the camera moves. They thin out towards the tops rather than taper as cones, and fade by the rendered pixel, so at a lower Render Scale they are gone sooner.
- **Its normal leans to the eye,** as the sides of standing crowns do. With the hill's own normal it took the zenith's blue in cloud shadow. What blue is left there is haze over the longer ray, and stays.
- **A pipeline of its own.** Ground without a far field is drawn by one compiled without its code (`HasFarField` in `terrain.slang`), as unused code still slows a shader. New far-field code belongs behind that constant.

The sea floor and snow keep their colours.

## Costs

The far field adds 0.08 ms p50 where far ground fills a seventh of the picture ([results](../plans/nature-results-terrain.md#n8a-macro-colour-and-the-far-field)). The rest was measured on the RTX 5090: see the slice 16 Result in [m3-results-materials.md](../plans/m3-results-materials.md#16-pom-and-terrain-materials). Per pixel on one plane with two layers: 10 texture fetches plus up to 33 for parallax; three planes take 30. Past the far field's 280 m, ground that is all sward or all forest samples no layer textures, only their mean occlusion.

## Tests

- CPU, through `TerrainDraw.TextureOrigin` and `TextureCoordinates` with `TerrainPosition`: ground points on both sides of a cube-face edge, from eyes as far as a Node of levels 0 to 20 is drawn, get the body-fixed point's coordinates modulo 7 within one texel of a 1,024-texel map or one 4K pixel (CsCheck).
- GPU on lavapipe: `terrain-corner` and `terrain-corner-anime`, slice 5's soil, grass, moss and rock from 8 m above the point where three cube faces meet; a steady Frame allocates nothing. `terrain-far-field`: hills to the skyline with patches and forest.
- CPU, through `TerrainLook`: the noise is the same at a point from any eye, across cube-face edges and period wraps, and the patches keep the sward's mean.

## Not yet

- Near the cube's eight corners and twelve edges flat ground takes two or three planes, each stretched; a per-region frame would need its own seams. Biplanar sampling would save samples only on three-plane ground, 0.2% of the ground within 2 km of the sample's start. It, hex tiling and a coarser repeat with distance are in the [research](../research/nature-ground-tiling.md), not built.
- Layer choice by weight maps or by noise; per-Node material changes; more than four layers.
- Parallax shadows; terrain parallax on the other planes or layers.
