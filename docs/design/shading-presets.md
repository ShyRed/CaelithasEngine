# Shading Presets

Status: Photoreal and Anime built (M3 slice 15, [plan](../plans/m3-slices-rendering.md#15-shading-presets)) · Package: `CaelithasEngine.Rendering` (`ShadingPreset`, `View.ShadingPreset`, `Post/EdgePass`) · Research: [shading-presets.md](../research/shading-presets.md), and section 6 of [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md).

How a View changes art style without touching a material. [rendering.md](rendering.md#shading-presets) keeps the decision at a glance; [materials.md](materials.md) has Photoreal's BRDF.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Choice | Per View: `View.ShadingPreset`, Photoreal by default | Splitscreen may show both; materials never change |
| Shader | `mesh.slang` declares `extern struct ShadingModel : IShadingModel`; each preset's module exports one | Slang's link-time specialisation: one entry module, no defines, a game's preset needs no engine edit |
| Interface | `shade`, `ambient`, `shadow` over `SurfaceData` and `LightSample`, in the imported `shading.slang` | Both sides of a link must see one interface: an import, not an include |
| Permutations | Per preset: 6 mesh pipelines (vertex kind × solid, faded, masked) and, with outlines, 4 hull pipelines | Built at start, so switching compiles nothing |
| Anime look | Feathered two-tone step, cool shade tint, binary highlight, rim, flat ambient, hard shadow threshold | The common core of the toon models read (Xrd, UTS, Roystan) |
| Outlines | Inverted hull per solid bucket, plus a depth-only edge pass for creases and hard-edged silhouettes | The hull gives colour and width; the pass closes the hull's gaps |
| Tone curve | `PostEffects.Tonemapper`: AgX for Photoreal, `Tonemapper.Anime` for Anime | Flat colours stay flat; Post Effects already belong to a preset |

## Linking

`shading.slang` is a module: `SurfaceData`, `LightSample`, `IShadingModel`, and Photoreal's BRDF from `brdf.slang`, which it includes. `mesh.slang` imports it and declares the extern model; `photoreal.slang` and `anime.slang` import it and each ends in `export struct ShadingModel : IShadingModel = Photoreal;` (or `Anime`). Slang's documentation shows the interface shared by `import`; an include would give each module its own copy of the interface and the link would fail.

`ShaderRequest.Links` names the modules linked to the root. `SlangWorker` reads each through the compile's file system, so its content joins the cache key as an included file does; the request's link names join the key and the permutation table (format version 4). `ViewPass.Shaders` holds one request per preset, `mesh.slang` plus `ShadingPreset.Module`. A call to the model is static, so the linked program has no dynamic dispatch and Photoreal's SPIR-V does what slice 14's did.

The sky fill comes from Photoreal's module. Terrain has its own shader and is not shaded by the preset yet: slice 16 moves it onto material records.

## Photoreal

Slice 14's model, split: `shade` is the direct GGX and Lambert term times the light's visibility, `ambient` the flat term on both lobes. The caller adds emission. Output differs from slice 14's only by float rounding in the ambient product.

## Anime

| Part | Rule | Constant |
| --- | --- | --- |
| Albedo | Base colour, darkened on metals | × (1 − 0.4 · metalness) |
| Step | Half-Lambert `n·l / 2 + 1/2` against `1.5 − threshold`, feathered by at least a pixel (`fwidth`) | feather 0.01 |
| Shade | Albedo × a cool tint; flat ambient adds to it | (0.42, 0.45, 0.57) |
| Highlight | Disc of `n·h` whose radius grows with roughness, lit side only; white 0.9 on dielectrics, base colour on metals | radius 0.08 to 0.45 rad; none past roughness 0.7 |
| Rim | `1 − n·v` past 0.7, × `saturate(n·l + 0.25)`, in the light's colour | strength 0.35 |
| Ambient | Albedo × ambient × occlusion | flat |
| Shadow | `smoothstep(0.4, 0.6, visibility)` | until shadow maps, visibility is 1 |

The **threshold** is Arc System Works' per-vertex shadow threshold (Guilty Gear Xrd), read from a Static vertex's colour alpha: 1, the default, puts the terminator at `n·l = 0`; 0 keeps the vertex in shade. Foliage vertices use 1. The vertex alpha also multiplies a cut-out's alpha, as glTF says; there is no free vertex channel.

## Outlines

A preset with `Outlines` draws each solid and faded bucket a second time with the `outlineVertex` and `outlineFragment` entry points and front faces culled. The vertex moves along its normal's direction on screen by 1/360 of the View's height in NDC (1.5 pixels at 1080p), constant to 8 m and thinning as one over distance beyond, never under one pixel (`ViewConstants.projection.w` carries NDC units per pixel). The hull is the lit base colour × 0.15. It writes depth, so the Hi-Z pyramid sees a slightly fatter occluder. Cut-outs get no hull: the hull of a card is the card. The faded hull dithers with its surface.

The `edges` pass (`EdgePass`, `edges.slang`) runs at Render Phase 1900, after the sky and before exposure meters the scene. It is in the graph whenever there is a View, and draws one triangle per View whose preset has outlines, so switching compiles nothing. Reversed-Z depth is affine across a plane on screen, so the second difference of depth over depth is zero on a flat face: 0.001 starts a crease line and 0.003 makes it full. A neighbour more than 5% farther marks the pixel as a silhouette's near side, which closes the gaps the hull leaves at hard edges, since our meshes have no smoothed normals. A line multiplies its pixel by 0.2 and fades out from 60 to 120 m. The multiply only darkens, so the Scene Target's cap and NaN rule hold without `stored()`.

## Tone curve and Post Effects

The Post Effects and the tonemap work on the whole Scene Target, which all Views share, so they stay on the renderer: `ShadingPreset.PostEffects` is the record to set on `Renderer.PostEffects`. `PostEffects.Anime` now also sets `Tonemapper.Anime`: below 0.8 × peak a colour passes untouched; above, PBR Neutral's shoulder bends the brightest channel towards the peak and the others keep their ratio, then saturation × 1.1 about Rec. 709 luminance. `OutputColor.AnimeCurve` is the CPU twin. A player's `RenderingSettings.Tonemapper` other than the default AgX wins over the preset's.

## Measured

On the RTX 5090: 29 × 17 spheres of 3,072 triangles filling the screen, 400 Frames, three alternating runs. The `views` pass's fastest Frame went from 0.122–0.126 ms (Photoreal) to 0.177–0.184 ms (Anime) at 1920 × 1080, and from 0.169–0.173 ms to 0.215–0.242 ms at 2560 × 1440, the hull doubling vertex work for every mesh. Means are noisy (0.21–0.29 ms at 1080p). The `edges` pass: 0.011–0.012 ms at 1080p and 0.017–0.021 ms at 2560 × 1440.

Tests: both presets compile and link with the pass's push constants; a linked module's edit recompiles and two links give two SPIR-V; the Anime curve's properties and its GPU readback against the twin; the `materials-spheres` and `materials-spheres-anime` goldens, and switching a View's preset and Post Effects for 10 Frames each way, allocating nothing and leaving the graph's version alone.

## Not yet

- Smoothed normals in a second vertex stream, so hulls stay whole on hard-edged meshes; a hull only for flagged meshes, such as characters.
- A normal target for the edge pass, so creases between faces at one depth show, and a flag to keep cut-outs and foliage out of it: wind and dither may flicker lines there.
- Terrain shaded by the preset (slice 16), per-View Post Effects and tone curve, a game's own preset on the app builder, a ramp texture per Material.
- The rim lights a large flat ground seen at a grazing angle; metals read as darker plastic with a coloured highlight, not as metal.
- Hemisphere ambient: one flat ambient term until the Atmosphere's sky ambient reaches meshes.
