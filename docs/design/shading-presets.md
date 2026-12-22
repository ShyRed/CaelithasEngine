# Shading Presets

Status: Photoreal and Anime built (M3 slice 15, [plan](../plans/m3-slices-rendering.md#15-shading-presets)) · Package: `CaelithasEngine.Rendering` (`ShadingPreset`, `View.ShadingPreset`, `Views/ViewEdges`) · Research: [shading-presets.md](../research/shading-presets.md), and section 6 of [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md).

How a View changes art style without touching a material. [rendering.md](rendering-scene.md#shading-presets) keeps the decision at a glance; [materials.md](materials.md) has Photoreal's BRDF.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Choice | Per View: `View.ShadingPreset`, Photoreal by default | Splitscreen may show both; materials never change |
| Shader | `mesh.slang` declares `extern struct ShadingModel : IShadingModel`; each preset's module exports one | Slang's link-time specialisation: one entry module, no defines; a new preset is one module and one `ShadingPreset`, with no edit to `mesh.slang` |
| Interface | `shade`, `ambient`, `shadow`, `transmitted` over `SurfaceData` and `LightSample`, in the imported `shading.slang`; `lightSurface` sums them for every lit draw | Both sides of a link must see one interface: an import, not an include |
| Permutations | Per preset: 6 mesh pipelines (vertex kind × solid, faded, masked), with outlines 4 hull pipelines, and 5 terrain pipelines once a terrain is added (stand-in and textured shading, their pre-passes, and textured shading with a far field) | Built up front, so switching compiles nothing |
| Anime look | Feathered two-tone step, cool shade tint, binary highlight, rim, flat ambient, hard shadow threshold | The common core of the toon models read (Xrd, UTS, Roystan) |
| Outlines | Inverted hull per solid bucket, gone by 90 m and thinner on small meshes, plus depth-only lines per View for creases and hard-edged silhouettes, never on ground or grass | The hull gives colour and width; the lines close the hull's gaps; what is too small or thin to carry a line turned black ([#303](https://github.com/ShyRed/CaelithasEngine/issues/303), [#280](https://github.com/ShyRed/CaelithasEngine/issues/280)); on ground every gentle brow became a line across the screen |
| Tone curve | `PostEffects.Tonemapper`: AgX for Photoreal, `Tonemapper.Anime` for Anime | Flat colours stay flat; Post Effects already belong to a preset |

## Linking

`shading.slang` is a module: `SurfaceData`, `LightSample`, `IShadingModel`, and Photoreal's BRDF from `brdf.slang`, which it includes. `mesh.slang` imports it and declares the extern model; `photoreal.slang` and `anime.slang` import it and each ends in `export struct ShadingModel : IShadingModel = Photoreal;` (or `Anime`). Slang's documentation shows the interface shared by `import`; an include would give each module its own copy of the interface and the link would fail.

`ShaderRequest.Links` names the modules linked to the root. `SlangWorker` reads each through the compile's file system, so its content joins the cache key as an included file does; the request's link names join the key and the permutation table (format version 4). `ViewPass.Shaders` holds one request per preset, `mesh.slang` plus `ShadingPreset.Module`. A call to the model is static, so the linked program has no dynamic dispatch and Photoreal's SPIR-V does what slice 14's did.

The sky fill comes from Photoreal's module. `terrain.slang` declares the same extern model, and `TerrainDraw.Shaders` holds one request per preset too: each preset gets the stand-in, the textured ground and the far-field ground pipelines, chosen by the View's preset when its terrain draws ([terrain-materials.md](terrain-materials.md#normals-and-lighting)). The ground gets no hull: the lines alone outline it.

Every lit draw (mesh, Impostor, terrain) calls one `lightSurface<ShadingModel>(s, toLight, light, visibility, dfg)` in `shading.slang`: the light sample through the model's `shadow`, then `shade` plus `ambient`. Each caller passes the sun's visibility from the shadow maps (`sunLight` in `shadows.slang`, at its own surface point and geometric normal); textured terrain multiplies in a smooth terminator on the ground's own normal. The model's `shadow` then shapes it, so Anime's hard step reaches meshes, Impostors and terrain alike. Sky ambient changes that one function.

## Photoreal

Slice 14's model, split: `shade` is the direct GGX and Lambert term times the light's visibility, `ambient` the flat term on both lobes. The caller adds emission. Output differs from slice 14's only by float rounding in the ambient product.

## Anime

| Part | Rule | Constant |
| --- | --- | --- |
| Albedo | Base colour, darkened on metals | × (1 − 0.4 · metalness) |
| Step | Half-Lambert `n·l / 2 + 1/2` against `1.5 − threshold`, feathered by at least a pixel (`fwidth`) | feather 0.01 |
| Shade | Albedo × a cool tint; flat ambient adds to it | (0.42, 0.45, 0.57) |
| Highlight | Disc of `n·h` whose radius grows with roughness, lit side only; white 0.9 on dielectrics, base colour on metals; × `SurfaceData.highlight`: 0 on grass, where it turned whole blades and stems white | radius 0.08 to 0.45 rad; none past roughness 0.7 |
| Rim | `1 − n·v` past 0.7, × `saturate(n·l + 0.25)`, in the light's colour, × `SurfaceData.rim`: 1 on meshes and impostors, 0 on ground and grass, which are seen at grazing angles throughout | strength 0.35 |
| Ambient | Albedo × ambient × occlusion | flat |
| Shadow | `smoothstep(0.4, 0.6, visibility)` | visibility from the sun's cascades ([sun-shadows.md](sun-shadows.md)) |

The **threshold** is Arc System Works' per-vertex shadow threshold (Guilty Gear Xrd), read from a Static vertex's colour alpha: 1, the default, puts the terminator at `n·l = 0`; 0 keeps the vertex in shade. Foliage vertices use 1. The vertex alpha also multiplies a cut-out's alpha, as glTF says; there is no free vertex channel.

## Outlines

A preset with `Outlines` draws each solid and faded bucket a second time with the `outlineVertex` and `outlineFragment` entry points and front faces culled. The vertex moves along its normal's direction on screen by 1/360 of the View's height in NDC (1.5 pixels at 1080p), constant to 8 m and thinning as one over distance beyond, down to one pixel (`ViewConstants.projection.w` carries NDC units per pixel). Two limits then take it under a pixel: at most 5% of the bounding sphere's radius on screen, and a fade to nothing from 40 to 90 m from the camera, by the vertex, so a long mesh keeps its near end's line. The hull is the lit base colour × 0.15. It writes depth, so the Hi-Z pyramid sees a slightly fatter occluder. Cut-outs get no hull: the hull of a card is the card. The faded hull dithers with its surface.

The limits came from captures with each source switched off ([#303](https://github.com/ShyRed/CaelithasEngine/issues/303)). A hull that stayed a pixel wide drew each far rock, itself under a pixel, as a black dot, and each far trunk and branch as a black stick. The size limit alone left the sticks, since a tree's sphere is large and its trunk thin; the fade alone left small rocks nearby mostly black; a fade from 60 to 120 m, as the lines', left sticks at the forest's edge. Both limits act on the width, so a line thins as the camera leaves and nothing pops. A line under a pixel covers a pixel only in some of TAA's jitter phases, and the reactive weight keeps it darker than its share. Letting such a line say solid, so that TAA averaged it, thinned the far sticks further, but a rock's line jumped from grey to black within six Frames as the walker came within 40 m, so every hull stays reactive.

The lines (`ViewEdges`, `edges.slang`) draw inside the Views pass, right after the View's own draws and before the next View's: its depth and stencil go to read-only, one triangle over its area multiplies the Scene Target by the lines, and both go back to an attachment. They read only that View's depth, so an inset drawn later neither gets the lines of the View under it nor leaves a silhouette around its frame in that View. A View without outlines costs no barrier. With an Atmosphere, the sky's aerial perspective then hazes the lines with the rest of the scene. Reversed-Z depth is affine across a plane on screen, so the second difference of depth over depth is zero on a flat face: 0.001 starts a crease line and 0.003 makes it full. A pixel on the View's edge has one neighbour along that axis and draws no line along it, since a clamped or mirrored neighbour would make the second difference a first one and line the border. A neighbour more than 5% farther marks the pixel as a silhouette's near side, which closes the gaps the hull leaves at hard edges, since our meshes have no smoothed normals. A line multiplies its pixel by 0.2 and fades out from 60 to 120 m. The multiply only darkens, so the Scene Target's cap and NaN rule hold without `stored()`.

Ground and grass get no line. By the depth rule a gentle brow 44 m ahead is a silhouette, and it drew a dark stroke across the whole screen, which the user ruled out for Anime; terrain's rim is 0 for the same reason. The depth target is `D32_SFLOAT_S8_UINT`, and stencil bit 0 (`ViewPass.GroundStencil`) marks ground: terrain's fill and the grass's blades and cards set it where they pass the depth test, and every mesh, hull and Impostor pipeline clears it there, so the bit belongs to the surface a pixel shows whatever order the draws ran in. For the lines, depth and stencil go to `DEPTH_STENCIL_READ_ONLY_OPTIMAL`: the shader samples depth through a depth-only view while the stencil test (`EQUAL 0` under the bit) skips ground pixels before the shader runs. Ground depth still feeds its neighbours' tests, so a mesh standing on terrain keeps the silhouette line on its own, near side. A mesh partly hidden behind a hill's brow or grass gets no line along that edge, since the near side there is ground. Grass counts as ground because nearly every blade, stem and flower head is a silhouette a few pixels wide, so a meadow read as dark speckle ([#280](https://github.com/ShyRed/CaelithasEngine/issues/280)). Lines only on surfaces at least six pixels wide kept the tufts' outlines but left the meadow speckled. Cheaper-looking ways were weaker: a flag in the Scene Target's alpha needs a blend by the destination's colour times its alpha, which no blend factor gives, and one in depth's low mantissa bit needs a `gl_FragDepth` write, costing terrain its early-Z. D32S8, as every Vulkan device draws into D24S8 or D32S8 and AMD's lack D24S8; NVIDIA and lavapipe draw into and sample it. The Hi-Z build, the Atmosphere and glare sample the depth-only view too.

## Tone curve and Post Effects

The Post Effects and the tonemap work on the whole Scene Target, which all Views share, so they stay on the renderer: `ShadingPreset.PostEffects` is the record to set on `Renderer.PostEffects`. `PostEffects.Anime` now also sets `Tonemapper.Anime`: below 0.8 × peak the curve does not bend; above, PBR Neutral's shoulder bends the brightest channel towards the peak and the others keep their ratio. Saturation × 1.1 about Rec. 709 luminance then applies to every colour, so only greys pass unchanged, and the per-channel clamp to the peak can shift a saturated colour's hue there. `OutputColor.AnimeCurve` is the CPU twin. `RenderingSettings.Tonemapper` is null by default; a player who sets it, AgX included, wins over the preset's curve.

## Measured

On the RTX 5090: 29 × 17 spheres of 3,072 triangles filling the screen, 400 Frames, three alternating runs. The `views` pass's fastest Frame went from 0.122–0.126 ms (Photoreal) to 0.177–0.184 ms (Anime) at 1920 × 1080, and from 0.169–0.173 ms to 0.215–0.242 ms at 2560 × 1440, the hull doubling vertex work for every mesh. Means are noisy (0.21–0.29 ms at 1080p). The lines, measured while they were a pass of their own after the Views pass: 0.011–0.012 ms at 1080p and 0.017–0.021 ms at 2560 × 1440. Moving them into the Views pass added two barriers per Anime View and changed no shader work.

Leaving ground out, on the RTX 5090 at 2560 × 1440 over 200 m hills with 64 cubes, two runs of `main` and the branch alternating on an idle GPU, 1,200 Frames each: the lines' median cost, Frames with them against Frames without, fell from 0.018–0.019 ms to 0.009–0.010 ms, since the stencil test drops ground pixels before the shader. The `views` pass without lines stayed at 0.785–0.802 ms against 0.791–0.793 ms on `main`, so the stencil plane costs nothing measurable.

Tests: Anime's lines leave hilly ground out and keep a cut-out cube's silhouette on it, and solid cubes past the hull's fade draw no dark dots (`TerrainRenderingTests`; 182 ground pixels fail it with the stencil test off, and 37 of the far cubes' 46 with both of the hull's limits off, which it can't tell apart); the `scatter-grass-anime` golden shows blades and cards without lines, beside clump meshes that keep them; both presets compile and link with the pass's push constants; a linked module's edit recompiles and two links give two SPIR-V; the Anime curve's properties and its GPU readback against the twin; the `materials-spheres` and `materials-spheres-anime` goldens; an inset View in the other preset that leaves the main View's pixels around it alone and draws the same whatever the main View's preset; and switching a View's preset and Post Effects for 10 Frames each way, allocating nothing and leaving the graph's version alone.

## Not yet

- Smoothed normals in a second vertex stream, so hulls stay whole on hard-edged meshes; a hull only for flagged meshes, such as characters.
- A normal target for the edge pass, so creases between faces at one depth show, and a flag to keep cut-outs and foliage out of it: wind and dither may flicker lines there.
- Per-View Post Effects and tone curve, a game's own preset on the app builder, a ramp texture per Material.
- Metals read as darker plastic with a coloured highlight, not as metal. A large flat mesh used as ground still takes the rim at grazing angles.
- The hull's fade and the lines' go by distance, not size on screen: a zoomed View would lose the outlines of what it magnifies. The lines also ignore size, so a rock under about three pixels within 60 m is mostly line.
- Thin branches still draw as dark lines from about 90 m in: the size limit knows the tree's sphere, not the branch's width.
