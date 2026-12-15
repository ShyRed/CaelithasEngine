# Terrain materials

Status: built in M3 slice 16 ([plan](../plans/m3-slices-rendering.md#16-pom-and-terrain-materials)) · Package: `CaelithasEngine.Rendering` (`TerrainMaterial`, `TerrainLayer`; internal `TerrainDraw.TextureOrigin`, `terrain.slang`) · Research: [pom-and-terrain-texturing.md](../research/pom-and-terrain-texturing.md), section 5 of [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md#5-triplanar-terrain-and-the-seam).

How a terrain's ground is textured and lit. Split out of [terrain-rendering.md](terrain-rendering.md), which keeps the mesh, morph and culling. Parallax itself is in [materials.md](materials.md#parallax).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Layers | Shore, Flat, optional Slope, Steep, each a `Material` in the material table | One record and bindless path for meshes and ground; generated maps work unchanged |
| Choice | Rules by height and slope, then the two strongest blended by height (Mishkinis) | No weight maps to stream; stones of one layer show through another |
| Projection | **Body-fixed Triplanar**: three planes along the body's axes, tightened weights, planes under 5% skipped | The same coordinates on both sides of a cube-face edge: no seam |
| Coordinates | Per View and terrain, the eye in repeats less whole multiples of 7, in double; per vertex, its eye-relative point in repeats | Shared vertices are bit-identical already, so their coordinates are too; no planet-scale float |
| Normals | Whiteout per plane (Golus), coordinates sign-corrected so no plane is mirrored | Cheap, and correct on both sides of each axis |
| Parallax | Dominant plane, first layer only, fading out as that plane's weight falls from 0.9 to 0.6 | Three loops per pixel cost too much |
| Shading | The View's Shading Preset, as meshes; the stand-in colours too; no Anime rim (`SurfaceData.rim` 0) | Anime and Photoreal both reach the ground; ground is grazing almost everywhere, so a rim would wash it out |

## Layers and their rules

`TerrainInstance.Material` takes a `TerrainMaterial`. Each `TerrainLayer` is a `Material` (`new TerrainLayer(material)`, such as one from `Renderer.CreateMaterial` with slice 5's maps) or a colour and a normal map, which become a fully rough Material without height. Setting the material builds the four Materials (Slope falls back to Flat). Each Frame the terrain uses them in the material table, which wants their textures at full detail; the ground keeps its stand-in colours until every texture of every layer has at least its tail on the GPU, and keeps them for good if one fails, so a half-loaded material never shows. Each drawn Node's record carries the four rows; the shader reads the table through the View's constants (`ViewConstants.materials`), since the 128 push-constant bytes are full.

Rule weights per pixel: Steep from a slope cosine of 0.93 to 0.80 (about 22 to 37 degrees); Shore below 4 to 40 m above the radius, on what is not steep; of the rest, Slope from a cosine of 0.985 to 0.95 (about 10 to 18 degrees), Flat elsewhere. Snow above 2,200 to 2,600 m and the sea floor keep their stand-in colours. The two largest weights are renormalised and scored `weight + 0.5 · height`; each shows where its score is within 0.2 of the better one. With the two weights summing to 1, a layer at weight 0 never shows, so layers fade in without popping, and a layer under 1/32 is not sampled. The research's Mishkinis form, `weight + height`, lets a layer at weight 0 show at half strength where it is tall, which pops as it enters; halving the height's share fixes that. Where three rule weights overlap (a shore on a gentle slope), the choice of the second can jump.

## Coordinates and the seam

`TerrainDraw.TextureOrigin` takes the eye's body-fixed position in repeats (`1 / TileSize` per metre) and removes whole multiples of `MacroRepeats` (7) per axis, in double. The vertex shader passes each vertex's eye-relative point in body axes, the same float3 the morph produces, and the fragment works out `origin + relative / TileSize` (`TerrainDraw.TextureCoordinates`). Shared vertices are bit-identical across Nodes ([terrain-rendering.md](terrain-rendering.md#morph-and-edges)), so their coordinates are too, on any face and at any level. Near the eye both terms are small; a point 1 km away is 250 repeats out, where a float step is 1.5e-5 of a repeat.

This replaces the plan's per-Node centre: a per-Node origin would need its own reduction and offset, and two Nodes would still round a shared point differently. A per-View origin needs no Node input at all. As the eye moves, the origin and the relative point move in opposite directions, and the macro sample's quarter turn keeps whole multiples of 7 whole, so neither sample swims.

Each plane `a` takes `(s · T[b], −T[c])`, with `(a, b, c)` cyclic and `s` the sign of the normal along `a`, so its image is not mirrored on the far side and its +Y runs along `+c`. Plane weights are `max(|n| − 0.3, 0)²`, normalised, with planes under 0.05 dropped. The planes then blend by the first layer's height, as the layers do, so near a cube corner, where all three planes take a third and each is stretched by up to 1.7, the ground shows patches of each projection instead of all three over each other. Each layer's colour is sampled twice: at its repeat, and turned a quarter and 7 times larger.

## Normals and lighting

Per plane, the layer's normal map (BC5, OpenGL style) is whiteout-blended with the ground's normal in that plane's frame: the map's xy plus the ground's in-plane components, the map's z times the ground's component along the plane's axis. That is then turned back to body axes and weighted. Snow and the sea floor keep the ground's normal. The ground then goes to the View's `ShadingModel` as a dielectric `SurfaceData` with the layers' roughness and occlusion, lit like a mesh, with a smooth terminator on the ground's own normal as the light's visibility. The stand-in colours are lit the same way, fully rough. Both write `stored(light)`. Neither pipeline discards or writes depth, so terrain keeps early depth.

## Parallax on terrain

Only on the plane with the largest weight, with the first layer's height map, in that layer's repeats. The eye ray is taken in that plane's frame and the steps and fades are the mesh's ([materials.md](materials.md#parallax)), times a fade from 1 to 0 as the plane's weight falls from 0.9 to 0.6. Every sample of that plane, for both layers, uses the shifted coordinates with the unshifted gradients; the other planes are not shifted.

## Costs

Measured on the RTX 5090: see the slice 16 Result in [m3-results-materials.md](../plans/m3-results-materials.md#16-pom-and-terrain-materials). Per pixel on one plane with two layers: 10 texture fetches plus up to 33 for parallax; three planes take 30.

## Tests

- CPU, through `TerrainDraw.TextureOrigin` and `TextureCoordinates` with `TerrainPosition`: ground points on both sides of a cube-face edge, from eyes as far as a Node of levels 0 to 20 is drawn, get the body-fixed point's coordinates modulo 7 within one texel of a 1,024-texel map or one 4K pixel (CsCheck).
- GPU on lavapipe: `terrain-corner` and `terrain-corner-anime`, slice 5's soil, grass, moss and rock from 8 m above the point where three cube faces meet; a steady Frame allocates nothing.

## Not yet

- Near the cube's eight corners and twelve edges flat ground takes two or three planes, each stretched; a per-region frame would need its own seams. Biplanar sampling, hex-tiling and a coarser repeat with distance are in the research, not built.
- Layer choice by weight maps or by noise; per-Node material changes; more than four layers.
- Parallax shadows; terrain parallax on the other planes or layers.
