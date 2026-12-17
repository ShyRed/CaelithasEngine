# Views and depth

Status: built in M2 slice 12 (Camera, View, camera-relative transforms, reversed-Z depth); per-View frustum cull and indirect mesh draws in M3 slice 11; Hi-Z, windows and VR eyes come later · Package: `CaelithasEngine.Rendering` (`Camera`, `View`, `CameraView`, `CameraRelative`, `Mesh`, `MeshInstance`, `Renderer.DepthTarget`)

A **View** is one **Camera** rendering into one target. The camera stands at a Universe Position, so every transform the GPU sees is relative to it and worked out in double first. Depth is one reversed-Z float range from 10 cm to infinity. Moved here from [rendering.md](rendering.md). Research: [views-and-depth.md](../research/views-and-depth.md), [precision-and-rebasing.md](../research/precision-and-rebasing.md#6-spike-p-results-and-depth-state-slice-1a).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Camera | Universe Position + `doubleQuat`, glTF axes (looks down −Z, +Y up), vertical field of view, near 0.1 m | Assets are glTF; no far plane to tune |
| Transforms | Draw origin − camera in double, in the camera frame's axes, sent as a hi/lo float pair; rotation-only view matrix applied on the GPU last | 2.5e-3 px at 4K from 0.1 m to 1 AU, up to 4 km from a mesh's origin (slice 1a) |
| Depth | One `D32_SFLOAT_S8_UINT` target, reversed-Z, infinite far, clear 0, `GREATER`, depth clamp off; stencil bit 0 marks ground | Constant relative precision; no order swaps at 1e-6 from 0.2 m to 2e11 m |
| Sky | Without an Atmosphere, a flat colour drawn last at clip z = 0, w = 1, `GREATER_OR_EQUAL`, writes off; with one, the `sky` pass composites sky and aerial perspective over every View | Covers exactly the pixels left at the clear value |
| Per-draw data | 32-byte instance records in one pool and a per-View group transform, read by instance through a 32-byte push block of device addresses; per-View constants in a per-frame-slot ring | One indirect draw per View; no descriptor set per draw |
| Sharing | One Views pass, one Scene Target and one depth target; each View sets its viewport | Splitscreen without extra targets or passes |

## Views

A View is a camera plus a target: a window, a splitscreen part, a VR eye or an editor panel (an ImGui image, so the Editor can show several). Each View culls against its own frustum and Hi-Z; shadows, Sky Objects and a body's transmittance and multi-scattering tables are shared by Views in one Zone, while the sky-view table and aerial perspective follow each camera ([atmosphere-and-sky.md](atmosphere-and-sky.md#tables-per-body-and-per-view)). Unreal builds shadow depths once per view family and Godot once per viewport; we key shared work on the Zone, never the View ([research](../research/views-and-depth.md#1-what-views-share-in-unreal-and-godot)).

Shared camera mode: several Views, one camera (spectator window, second monitor), sharing the cull. VR eyes share one cull against the combined frustum. Extra OS windows host game Views or ImGui multi-viewport windows. Per-View settings: Shading Preset, resolution scale, Debug Views.

Built now: `Renderer.AddView(camera, area)` adds a View over a `ViewArea` of the main window's Scene Target. The first View adds the `views` pass at `RenderPhase.Scene`, after the scene clear; it keeps the Scene Target (`ColorBlend`) and clears the depth target (`DepthWrite`). Views draw in the order they were added, each in its viewport and scissor, and each clears depth over its own area first, so an inset View such as a mirror may overlap another. Before acquiring the Frame's image, the pass works out every group's transform per View; a missing frame, a disposed mesh or a camera in a Sector throws there, before the frame slot's fence is reset. Each View culls its instances on the GPU (the `cull` pass, before `views`), then splits its draws into up to three rendering scopes with Hi-Z builds between them, moving the depth target to shader-read and back inside the pass ([gpu-culling.md](gpu-culling.md#pass-order)). Each View draws with its own Shading Preset ([shading-presets.md](shading-presets.md)); an Anime View's lines come from its own depth before the next View draws, moving depth to shader-read and back once more. Not yet: a View per window, eye or panel.

## Camera-relative rendering

GPU transforms are float offsets from the View's camera origin, computed in double from Universe Positions whose Reference Frame origin is within 1e9 m of the camera; farther, the double offset rounds to 0.46 px at 4K. `CameraView` holds one View's camera side for one Frame; `CameraView.Relative` turns a draw into a `CameraRelative`:

1. The draw's origin goes into the camera's frame through a `FrameTransform` (`Renderer.Frames.Between`), minus the camera's offset, in double.
2. That offset narrows to a hi/lo pair: `hi = float(c)`, `lo = float(c − hi)`. One float errs over 0.01 px for vertices tens of metres from their origin.
3. The draw's turn and scale, also through the frame transform, narrow to a float 3 × 3 matrix `M`.
4. The vertex shader sums `(hi + M · local) + lo` in the camera frame's axes, then applies the float view rotation and the projection. Slang 2026.7 and 2026.17 emit no SPIR-V `NoContraction` for `precise`, so the request asks for `ShaderFloats.Precise` and the compiler decorates every float operation itself, as for the cull, the Impostors and terrain. Before that, an RTX 5090 reordered terrain's `relativeOf`, the same kind of sum, and the ground near the eye rose into half-metre pyramids. `MaterialShaderTests` checks every request that places points for the decoration; the property test checks the CPU mirror.

The view rotation comes last, on the whole sum, so its rounding turns the picture rigidly. Rotating the offset into view axes on the CPU would rotate the offset and the mesh by two differently rounded matrices, about 6e-8 × the vertex's distance from its origin apart: 4 px at 4K for a vertex 4 km from its origin seen from 10 cm. A rotated mesh still carries that error from `M`; Zones are unrotated, so their `M` is exact; terrain encodes its points itself ([terrain-rendering.md](terrain-rendering.md#morph-and-edges)). A property test checks the CPU mirror of this path (`CameraRelative.Apply`, `CameraView.ToView`, `CameraView.Clip`) against an `Int128` oracle: under 2.5e-3 px from 0.1 m to 1 AU with the mesh origin up to 4 km away.

Instances are stored relative to their **Instance Group**'s origin, a Zone's or a Surface Chunk's, and each View works out that origin's hi/lo offset and `M` in double; the cull and the vertex shader add the instance's own float offset, `((hi + M · p) + M · (R · s · local)) + lo`. `hi + M · p` comes first because it cancels: added to `R · s · local` first, `p` would round at its own hundreds of metres, which near the camera moves a sphere's Detail Level fade by a step. A property test bounds it: under 5e-3 px at 1 m from the camera (falling as 1/distance, at most 5e-4 px over it) for a vertex 512 m from its group's origin and 32 m from its own, from 10 cm to 1 AU. A `MeshInstance` is a group of one at its own origin, so it keeps the 2.5e-3 px bar. Until the Extract carries frame transforms, the renderer reads `Renderer.Frames` on the main thread before each Frame records. `ReferenceFrames` is not thread-safe, and even `Between` writes its pair cache, so that chain must be one only the main thread touches, never the Authority's.

## Depth

One range: reversed-Z, `D32_SFLOAT` depth (with an 8-bit stencil plane since the Anime lines left ground out, [shading-presets.md](shading-presets.md#outlines)), infinite far, clear 0, `GREATER`, no depth clamp; shadows will match. The projection is `clip = (f/a · x, −f · y, n, −z)`: depth is `n / distance`, 1 at the near plane and 0 at infinity, and points nearer than `n` fall outside the clip volume. The y flip is in the matrix, so counter-clockwise faces stay front faces. Sky and stars draw last at clip z = 0, `GREATER_OR_EQUAL`, writes off; plain `GREATER` drew none of them. A `gl_FragDepth` write loses early-Z unless declared `depth_unchanged` or `depth_less`. Measured in [slice 1a](../plans/m2-slices.md#1a-spike-precision-budget).

The graph has two depth uses: `DepthWrite` (clear, test, write) and `DepthTest` (load, test, may write), both in the early and late fragment test stages, `DEPTH_STENCIL_ATTACHMENT_OPTIMAL`. Depth targets also carry `SAMPLED` usage, so a pass may read its own depth between its draws. Barriers name each target's aspects from its format: colour, or depth and stencil for the depth target. A copy names one aspect, and a shader samples depth through `GraphImages.SampledView`, the depth aspect alone. The depth target is allocated only while a pass uses it.

## The mesh path

M2's stand-in, one CPU draw per `MeshInstance` with a 112-byte push block, is gone since M3 slice 11: `Renderer.CreateMesh` copies a mesh into the one mesh buffer and `Renderer.AddMesh` gives its `MeshInstance` a record in the instance pool, which the GPU cull and one indirect draw per View read ([rendering.md](rendering.md#gpu-driven-pipeline)). The API did not change; `CreateMesh` gained an overload with up to four Detail Levels, picked by the bounding sphere's height on screen. Shading is the View's Shading Preset on each Submesh's Material ([materials.md](materials.md)), in Scene Target units: one `DirectionalLight`, or with an Atmosphere the sun and the moon after transmittance, pre-exposed, plus the sky's light ([sky-ambient.md](sky-ambient.md)). Per View, the constants (view rotation, projection, both lights and the caster's shadow strength, the sky's local axes, the address of the View's `AmbientLight` with its harmonics, ground colour and night floor, GTAO's history rows and the canopy map's rows) go into the frame slot's ring with the group transforms, the mesh table and the commands. A `MeshInstance`'s albedo, stored to 10 bits a channel, tints its material. Recording allocates nothing.

Terrain draws in the same pass, after each View's meshes and before its sky fill: one instanced draw per terrain with an 80-byte push block, its per-Node records in a per-frame-slot ring of their own, and its Tile Pool copies recorded before the rendering scope ([terrain-rendering.md](terrain-rendering.md)).

## Tests

- Headless: the camera path against the `Int128` oracle (CsCheck), the cull mirror against a double oracle from 1 m to 1e9 m, the reversed-Z depth at 0.1 m to 1 AU and the near-plane clip, and the depth accesses' stages, access and layout.
- `Gpu` (nightly on lavapipe): two Views of lit cubes with their frames 1 m, 6,400 km and 1 AU from the origin match one golden and each other within the screenshot tolerance, and a steady Frame allocates nothing. The GPU cull's visible list, read back, puts each of 20,000 grouped and 64 single instances in the Detail Level the CPU mirror picks. A depth readback over eight bands from 0.2 m to 1 AU finds the nearer of two quads 1e-5 apart in front whatever the draw order, and the clear value 0 where nothing drew, also under an inset View. A View that cannot draw (no frame chain, a disposed mesh, a camera in a Sector, a removed frame) throws, and once mended the next Frames present.

## Sources

[rendering research](../research/rendering.md), [views-and-depth research](../research/views-and-depth.md), [precision-and-rebasing](../research/precision-and-rebasing.md) sections 3 and 6, [large-worlds](../research/large-worlds.md) section 1, [M2 slice 12 result](../plans/m2-slices-rendering.md#12-views-and-depth).
