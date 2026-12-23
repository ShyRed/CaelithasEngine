# Rendering: scene content

Part of [rendering.md](rendering.md), split from it to keep each doc readable (#210): how the renderer draws what a scene holds. The renderer's core (device, swapchains, the render graph, Views, the GPU-driven pipeline, streaming, shaders, HDR and VR) stays in rendering.md.

## Detail Levels and Impostors

Selection is by projected screen size of the bounding sphere, with thresholds from the mesh's **Generator** ([procedural.md](procedural.md)). A stateless **Fade Band** 10% above each switch height draws an instance in both levels with complementary dither, so a switch fades as the camera moves, with no timer or hysteresis ([gpu-culling.md](gpu-culling.md#fade-band)). Under MSAA it still dithers ([foliage.md](foliage.md#msaa)).

The last level is an octahedral Impostor (two BC7 atlases: albedo with coverage, normal with depth), blending the 3 nearest views, each with one parallax step from its depth, and writing no pixel depth so early-Z holds. It replaces Level 3 at about 100 px of tree height at 1080p ([impostors.md](../research/impostors.md#6-results-slice-1a)). The renderer bakes it on the GPU from the bundle's Level 0 on first use and stores it in the **Asset Cache**, keyed by the bake's inputs plus its version; it is relit from stored normals by the View's Shading Preset ([impostors.md](impostors.md)). It casts in the shadow cascades from the third on as its card turned to the sun ([sun-shadows.md](sun-shadows.md)). Far proxies wait ([impostors.md](impostors.md#constraints-and-limits)).

## Scatter rendering

Two paths, one rule ([procedural.md](procedural-content.md#scatter)). **Anything with collision or gameplay meaning** (trees, blocking rocks, harvestables) comes from the authoritative CPU Scatter; the renderer draws those instances from the CPU result, uploaded per Surface Chunk. **Visual-only instances** (grass, flowers, small debris, ground cover) come from the GPU Scatter: a compute pass per Node from the same integer hash and the CPU Surface Chunks' heights, appending into the instance pool, clear of the CPU layers' instances; they never feed gameplay ([procedural-content.md](procedural-content.md#gpu-scatter), [Grass](flora-generators.md#grass)). Wind phase is a per-instance position hash ([foliage.md](foliage.md#wind)).

## Materials

A material is **surface data** (glTF 2.0 metallic-roughness plus clearcoat, sheen, transmission, volume, anisotropy, specular, ior, emissive strength, texture transform, height map; in a bindless buffer) kept apart from the **shading model**. Slice 14 built metallic-roughness, emission and cut-outs: [materials.md](materials.md), which also holds POM, triplanar terrain and the quality presets.

## Shading Presets

A preset is a Slang module exporting the `ShadingModel` the Views pass links, plus Post Effects, a tone curve and an outline flag; each View picks one when recording. Built in slice 15: [shading-presets.md](shading-presets.md).

| Preset | Shading |
| --- | --- |
| Photoreal (default) | GGX, Lambert diffuse, clustered lights, GTAO, AgX or PBR Neutral |
| Anime | Ramp-lit toon, rim, stylised specular, outlines (inverted hull plus screen-space edges), own tone curve, smoothed normals |

Stylized (painterly) and Retro follow on the same interface; a game registers its own on the app builder. Presets have shadow and ambient hooks, because toon wants a hard threshold.

## Lighting

- Clustered forward: froxel light lists in compute.
- Sun: 4 sphere-fit, texel-snapped cascades in one D32_SFLOAT array, PCF with Castaño's taps; cascades from 1 on cached in wrapped layers that scroll and redraw only their dirty rects, with opaque, still Caster Levels; casters culled by the cull pipeline, Impostors from the third ([sun-shadows.md](sun-shadows.md)).
- Ambient: the sky's L2 harmonics and a mip chain on its Sky-View Table, the moon as a second light, a 0.002 lux floor, XeGTAO (MIT) at half resolution on the depth pre-pass, read the same Frame, and a canopy map from the Scatter ([sky-ambient.md](sky-ambient.md)). Reflection probes later.

## Surfaces

All kinds share one Surface Chunk streaming layer: priority by screen-space error, LRU by node, parent kept until children are ready.

| Surface kind | Rendering |
| --- | --- |
| Heightmap | Cube-sphere, 6 quadtrees, CDLOD with a 3D morph on one shared grid mesh, vertices from a Tile Pool; Nodes picked by distance in double; 65x65 samples plus border; neighbour level delta at most 1 ([terrain-rendering.md](terrain-rendering.md)) |
| Voxel | Meshes per voxel cell, through the normal GPU-driven path |
| Gas giant | Volumetric shell raymarched from a volume descriptor with banded and flow noise |

Collision comes from the same samples as the visuals.

## Water

The sea is built: the terrain's Nodes drawn again at the liquid's level, opaque, in both Shading Presets. Waves, lakes, rivers and underwater are planned. All come from the body's liquid layer ([water.md](water.md)).

## Atmosphere and Sky Objects

Hillaire's tables from a per-body `AtmosphereDesc`, in lux and cd/m², with stars and the moon composited at far depth: [atmosphere-and-sky.md](atmosphere-and-sky.md).
