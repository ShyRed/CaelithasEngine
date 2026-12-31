# Materials

How a surface's data reaches the GPU and how Photoreal shades it. Built in M3 slice 14 ([plan](../plans/m3-slices-rendering.md#14-pbr-materials)), parallax in slice 16; research in [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md), sections 1, 4 and 8, and [pom-and-terrain-texturing.md](../research/pom-and-terrain-texturing.md). Split out of [rendering.md](rendering-scene.md#materials), which keeps the decisions at a glance.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Data | glTF 2.0 metallic-roughness, one 64-byte record per `Material` (`MaterialRecord`) | One layout for cooked, generated and code-made materials |
| Textures | Bindless combined image samplers, 16-bit slots, non-uniform indexing | One multi-draw spans many materials |
| BRDF | Filament's: GGX, height-correlated Smith, Schlick, Lambert diffuse | Cheap, reciprocal, well tested |
| Energy | Multi-scatter compensation from a 64 × 64 DFG table; diffuse × (1 − specular albedo) | Rough metals keep their brightness; no gain |
| Aliasing | Tokuyoshi–Kaplanyan specular anti-aliasing, roughness floor 0.045 | Fewer fireflies on fine normals |
| Pipelines | Vertex kind × fragment shader (solid, faded, masked); sidedness is dynamic cull mode | Six mesh pipelines per [Shading Preset](shading-presets.md); only fades and cut-outs discard, so solid draws keep early depth |
| Cut-outs | Coverage sharpened to a pixel: alpha-to-coverage under MSAA, dithered without it ([foliage.md](foliage.md#msaa)) | A dither is the only partial coverage one sample has |
| Parallax | Occlusion mapping by the height map: a quarter of `RenderingSettings.ParallaxSteps` (32 by default, 0 off) to all of them by n·v, faded out over its mips 2 to 3 and from 12 to 15 m, no depth write, never on foliage | Depth within arm's reach for little cost; early depth and Hi-Z stay intact |

## Material table

`MaterialTable` holds one device-local buffer of 64-byte units: the DFG table first (512 units of `float2`), then one record per `Material` in use, its row its unit. A record changes only when its `Material`'s fields or texture residency do, and only changed rows are copied, at the start of a Frame. `Material` is immutable, so a game makes a new one to change a surface. The table keeps the rows, keyed by reference, not the `Material`: `Material.Default` and a game's materials outlive any one Renderer.

A Submesh names its material, so each draw command carries one. The cull writes one command per mesh, Detail Level and Submesh, and its compaction writes each command's material row beside it. The vertex shader reads that row by `SV_DrawIndex` and passes it flat to the fragment shader. A `MeshInstance`'s `Albedo` multiplies the base colour, so its default is white.

The record mirrors `materials.slang` byte for byte; a test reads both, with `brdf.slang`'s constants beside `Brdf`'s. The record had no free word, so `Material.HeightScale` takes the flags' free bits 4 to 15, in 1/16,384 of a repeat (0 to 0.25). Draws that push no table address, such as terrain, read it from `ViewConstants.materials`.

## Bindless textures

One set per frame slot, one binding of `min(16384, the device's update-after-bind limits)` combined image samplers, partially bound and update-after-bind. A slot's set is rewritten before the slot records, so no descriptor changes under a Frame in flight. Lavapipe's limits were not read from its source ([research](../research/pbr-pom-and-presets.md#8-slice-14s-open-items-2026-12)), so they are read at run time. Slot 0 holds a 1 × 1 white image and textures take slots from 1. A missing texture, or one that is an array or a cube map rather than one 2D image, samples slot 0 and the shader then picks the record's fallback. The sample itself is never skipped, because llvmpipe runs both sides of a branch and would still form the address of a slot past the set.

A texture gets its slot the first time a material in use names it, and a record names the slot only while the texture is resident; before that the shader uses the factor alone. One sampler serves all: linear, repeat, 8× anisotropic.

**Giving back.** The table keeps every material it ever drew, so a game that makes materials over time gives them back with `Renderer.RemoveMaterial`, once nothing uses them: it refuses while a mesh, a terrain or a grass layer still names one, and says which. It looks that up when called, rather than counting users each time a mesh is made or changed. A row and a slot are given out again only after the Frames in flight, and an empty slot goes back to the white image. A texture made in code goes with the last material in the table that names it, and streams in again from its own bytes if another one names it later; a loaded texture stays with the Asset library. The atlases of a mesh's Impostor belong to the mesh and go with `Mesh.Dispose`, a quick one as soon as the full one draws. In the sample, a forest's materials and atlases were 157 MB at every Play.

## Photoreal BRDF

Filament's model: GGX D, height-correlated Smith V, Schlick F with f90 = 1, Lambert diffuse. Lambert replaced Burley, as Filament chose: Burley's grazing retro-reflection costs ALU for little change at our light counts and keeps sky SH ambient from being exact. Compensation is `1 + f0 (1 / dfg.y − 1)` from a 64 × 64 table built on the CPU at start-up (1024 Hammersley samples, Karis 2013). A 32 × 32 table left a 1.2% gain at grazing angles. Diffuse is scaled by `1 − E_spec`, which Filament does not do: it trades the diffuse lobe's reciprocity for no energy gain.

`Brdf` is the CPU mirror. Property tests on it check that D is normalised, that a white furnace gains no energy at any roughness and loses under 5% with compensation, that each lobe is reciprocal, and that specular anti-aliasing only widens a lobe within its threshold.

Light units: `light.rgb` is a white Lambertian's response, so direct light is `(diffuse + π · specular) · light · n·l`. The flat ambient term lights `diffuse + E_spec`. Emission is in cd/m², scaled by the View's exposure (`ViewConstants.sky.w`), and keeps its colour in the dark as a flame does ([local-lights.md](local-lights.md)): past 1.5 stops over middle grey it hardly grows brighter. `Material.Emissive` is the one value of a material that may change while it is drawn: its row is compared each Frame anyway. GGX at the roughness floor peaks at millions times the light's colour at grazing angles, so a fragment scales its light down to 32,768, keeping hue, and zeroes NaN, as every Scene Target writer does ([hdr-output.md](hdr-output.md)).

## Vertices and pipelines

Both vertex kinds pack into 32 bytes (`PackedVertex`): float position, octahedral snorm16 normal and tangent with the bitangent's sign in the tangent's low bit, float UV, then RGBA8 colour (`Static`) or the wind word (`Foliage`). The kind is a specialisation constant. A `Foliage` mesh also keeps one byte a vertex beside them, its radius there (`VertexRadii`), which only the Anime outline reads ([shading-presets.md](shading-presets.md#outlines)).

Each Submesh has its own draw command. A fragment shader that may `discard` turns off most GPUs' early depth test for the whole draw, so a solid instance inside a Detail Level fade draws with its own shader: the cull fills each command's run of the visible list from the front with instances that do not fade and from the back with those that do, and compaction sends the back to a faded bucket. Twelve buckets (kind × solid, faded or masked × sidedness), and a thirteenth for Impostors ([impostors.md](impostors.md#draw)), each get their own run in each cull phase's list, so a View draws one `vkCmdDrawIndexedIndirectCount` per phase and bucket with commands, and sets the cull mode per bucket. A back face flips its normal. A Static cut-out mesh is not flagged as foliage: it draws in the early and late phases, and its discarded pixels write no depth, so the Hi-Z pyramid stays conservative. A Foliage-kind mesh sways in the wind, so its instances are flagged and draw in the foliage phase ([foliage.md](foliage.md)).

A masked material compares alpha with its cutoff, sharpened to one pixel by `fwidth` (Castaño 2010), against interleaved gradient noise; under MSAA it returns that coverage as alpha and its pipeline covers the share of samples (slice 17). glTF `BLEND` draws as `Mask` until there is a transparency pass. `Material.Foliage` (flag bit 3) makes a thin surface pass light from behind ([foliage.md](foliage.md#leaves)).

## Parallax

Parallax occlusion mapping (Tatarchuk 2006) in `parallax.slang`, shared by `mesh.slang` and `terrain.slang`. A Static mesh whose material has a height map (R, 1 at the surface, as slice 5's BC5) and a `HeightScale` above 0 gets it; a Foliage pipeline never does, by its specialisation constant. The fragment takes the eye in the tangent frame, then walks the ray down through the map in `lerp(most, most / 4, n·v)` steps, `most` being `RenderingSettings.ParallaxSteps` from the View's constants, with n·v floored at 0.15 for the ray's slope, and intersects the line through the last two samples. Every sample of the material, base colour to emission, then uses the shifted coordinates with the unshifted ones' gradients (`SampleGrad`): the shift jumps between steps, and a loop's own derivatives are undefined. The effect fades out by the height map's mip level, from full at 2 to none at 3, and by distance, from 12 to 15 m, so it costs only on surfaces near the eye. `Renderer.CreateMaterial`'s maps come with the default `HeightScale` of 0.02, so generated rock and bark get it.

No depth is written. Meshes and terrain keep early depth: only fades and cut-outs `discard`, and no fragment writes `SV_Depth`. Silhouettes, intersections, decals, the Hi-Z pyramid, the Anime lines and later shadows see the flat surface. A depth write would force late depth testing for the whole draw, and conservative depth (`depth_greater`) is not honoured alike by every driver ([research](../research/pom-and-terrain-texturing.md#1-pom-cost-and-quality)), so it was not measured. No self-shadowing: 8 more samples per light. Tatarchuk's own mip threshold is 4; ours is 3, as the ground is seen at grazing angles.

## Graphics Quality

A game's Graphics Quality sets the Shadow Quality, MSAA, `RenderingSettings.ParallaxSteps` and `RenderingSettings.DetailBias` (each step of bias halves the distance a mesh's Detail Levels and Impostor switch at), `RenderingSettings.FarDetailBias` (the same for the switches past Level 0's alone, [gpu-culling.md](gpu-culling.md)), `RenderingSettings.PlainImpostors` ([impostors.md](impostors.md#plain)), and the game's own Scatter density and reach; a change recreates targets or the forest, never the graph. The sample's five are in [sample-game.md](sample-game.md). Render scale is not built: the Scene Target would need its own extent through the Views, glare and bloom (M3 slice 23).

## Not yet

- Slice 5's height is BC5, not the plan's BC4: one channel of two is wasted.
- Parallax self-shadowing, silhouettes and a depth offset.
- Per-instance material overrides, freeing rows and slots. Past the set's capacity a texture draws as its fallback, silently.
- Every texture is wanted at full detail, whatever its size on screen.
- glTF emission has no unit; a cooked emissive factor times its strength is read as cd/m², so imported emission is dim at daylight exposure.
- A cooked mesh without tangents gets an arbitrary one, so its normal map is wrong; derivative tangents or a flag would fix it.
- The DFG table is built on the main thread at start-up; it could be baked into the engine's assets.
- Of `KHR_texture_transform`, only the base colour's scale; glTF per-texture samplers are ignored.
- Clearcoat, sheen, transmission and the other extensions listed in [rendering.md](rendering-scene.md#materials).
- A leaf's lower-face albedo, thickness and transmittance: the Leaf Generator makes them ([flora-surfaces.md](flora-surfaces.md#leaves)), but a material carries only the upper face, so foliage still lights both faces alike. The Twig Generator bakes the faces into the Leaf Cluster atlas and keeps thickness and transmittance in its `TwigBundle` ([flora-surfaces.md](flora-surfaces.md#twigs-and-the-leaf-cluster-atlas)).
- A bark tile's moss and lichen masks and its parallax depth: the Bark Generator makes them ([flora-surfaces.md](flora-surfaces.md#bark)), but a material carries neither, so a tree on `BarkMaterials.Tile` sets its height scale from `BarkMaterials.DepthMetres` and gets moss only as albedo until a shader reads the masks by height.
