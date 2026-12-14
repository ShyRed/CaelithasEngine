# Materials

How a surface's data reaches the GPU and how Photoreal shades it. Built in M3 slice 14 ([plan](../plans/m3-slices-rendering.md#14-pbr-materials)); research in [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md), sections 1 and 8. Split out of [rendering.md](rendering.md#materials), which keeps the decisions at a glance.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Data | glTF 2.0 metallic-roughness, one 64-byte record per `Material` (`MaterialRecord`) | One layout for cooked, generated and code-made materials |
| Textures | Bindless combined image samplers, 16-bit slots, non-uniform indexing | One multi-draw spans many materials |
| BRDF | Filament's: GGX, height-correlated Smith, Schlick, Lambert diffuse | Cheap, reciprocal, well tested |
| Energy | Multi-scatter compensation from a 64 × 64 DFG table; diffuse × (1 − specular albedo) | Rough metals keep their brightness; no gain |
| Aliasing | Tokuyoshi–Kaplanyan specular anti-aliasing, roughness floor 0.045 | Fewer fireflies on fine normals |
| Pipelines | Vertex kind × fragment shader (solid, faded, masked); sidedness is dynamic cull mode | Six mesh pipelines; only fades and cut-outs discard, so solid draws keep early depth |
| Cut-outs | Dithered coverage, sharpened to a pixel | Alpha-to-coverage needs MSAA (slice 17) |

## Material table

`MaterialTable` holds one device-local buffer of 64-byte units: the DFG table first (512 units of `float2`), then one record per `Material` in use, its row its unit. A record changes only when its `Material`'s fields or texture residency do, and only changed rows are copied, at the start of a Frame. `Material` is immutable, so a game makes a new one to change a surface.

A Submesh names its material, so each draw command carries one. The cull writes one command per mesh, Detail Level and Submesh, and its compaction writes each command's material row beside it. The vertex shader reads that row by `SV_DrawIndex` and passes it flat to the fragment shader. A `MeshInstance`'s `Albedo` multiplies the base colour, so its default is white.

The record mirrors `materials.slang` byte for byte; a test reads both, with `brdf.slang`'s constants beside `Brdf`'s.

## Bindless textures

One set per frame slot, one binding of `min(16384, the device's update-after-bind limits)` combined image samplers, partially bound and update-after-bind. A slot's set is rewritten before the slot records, so no descriptor changes under a Frame in flight. Lavapipe's limits were not read from its source ([research](../research/pbr-pom-and-presets.md#8-slice-14s-open-items-2026-12)), so they are read at run time. Slot 0 holds a 1 × 1 white image and textures take slots from 1. A missing texture samples slot 0 and the shader then picks the record's fallback. The sample itself is never skipped, because llvmpipe runs both sides of a branch and would still form the address of a slot past the set.

A texture gets its slot the first time a material in use names it, and a record names the slot only while the texture is resident; before that the shader uses the factor alone. One sampler serves all: linear, repeat, 8× anisotropic. Slots and rows are never freed yet; a game that makes many materials over time must reuse them.

## Photoreal BRDF

Filament's model: GGX D, height-correlated Smith V, Schlick F with f90 = 1, Lambert diffuse. Lambert replaced Burley, as Filament chose: Burley's grazing retro-reflection costs ALU for little change at our light counts and keeps sky SH ambient from being exact. Compensation is `1 + f0 (1 / dfg.y − 1)` from a 64 × 64 table built on the CPU at start-up (1024 Hammersley samples, Karis 2013). A 32 × 32 table left a 1.2% gain at grazing angles. Diffuse is scaled by `1 − E_spec`, which Filament does not do: it trades the diffuse lobe's reciprocity for no energy gain.

`Brdf` is the CPU mirror. Property tests on it check that D is normalised, that a white furnace gains no energy at any roughness and loses under 5% with compensation, that each lobe is reciprocal, and that specular anti-aliasing only widens a lobe within its threshold.

Light units: `light.rgb` is a white Lambertian's response, so direct light is `(diffuse + π · specular) · light · n·l`. The flat ambient term lights `diffuse + E_spec`. Emission is in cd/m², scaled by the View's exposure (`ViewConstants.sky.w`).

## Vertices and pipelines

Both vertex kinds pack into 32 bytes (`PackedVertex`): float position, octahedral snorm16 normal and tangent with the bitangent's sign in the tangent's low bit, float UV, then RGBA8 colour (`Static`) or the wind word (`Foliage`). The kind is a specialisation constant.

Each Submesh has its own draw command. A fragment shader that may `discard` turns off most GPUs' early depth test for the whole draw, so a solid instance inside a Detail Level fade draws with its own shader: the cull fills each command's run of the visible list from the front with instances that do not fade and from the back with those that do, and compaction sends the back to a faded bucket. Twelve buckets (kind × solid, faded or masked × sidedness) each get their own run in each cull phase's list, so a View draws one `vkCmdDrawIndexedIndirectCount` per phase and bucket with commands, and sets the cull mode per bucket. A back face flips its normal. Cut-out meshes are not flagged as foliage: they draw in the early and late phases, and their discarded pixels write no depth, so the Hi-Z pyramid stays conservative.

A masked material compares alpha with its cutoff, sharpened to one pixel by `fwidth` (Castaño 2010), against interleaved gradient noise. glTF `BLEND` draws as `Mask` until there is a transparency pass.

## Not yet

- Height maps are carried but not sampled: POM is slice 16. Slice 5's height is BC5, not the plan's BC4.
- Per-instance material overrides, freeing rows and slots.
- Of `KHR_texture_transform`, only the base colour's scale; glTF per-texture samplers are ignored.
- Clearcoat, sheen, transmission and the other extensions listed in [rendering.md](rendering.md#materials).
