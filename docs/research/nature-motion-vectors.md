# Nature N1c: motion vectors

Date: 2026-12-17. Part of the [nature foundation index](index-nature-foundation.md). Extends [visual-foundation-rendering.md](visual-foundation-rendering.md) (TAA) and [nature-depth-prepass.md](nature-depth-prepass.md) (the pre-pass); not repeated here.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. The plan: the N1a pre-pass also writes an RG16F motion target for every vertex path (wind, instancing, Impostors, terrain morph); jitter arrives with N2a.

## 1. What the engines write

| Engine | Sign | Units | Format | Jitter |
| --- | --- | --- | --- | --- |
| Unreal | current minus previous [V, `VelocityCommon.ush`] | NDC, range -2..2 | 16:16 unorm, `PF_G16R16`; clear 0 means "static" [V, `Common.ush`, `VelocityRendering.cpp`] | Subtracted from both [V] |
| Godot 4 | previous minus current [V, `scene_forward_clustered.glsl`] | NDC x 0.5, so UV scale | RG16F (the TAA shader reads `rg16f` images) [V] | Each frame's own jitter subtracted [V] |
| Bevy | current minus previous [V, `prepass.wesl`] | UV, +y down (NDC x (0.5, -0.5)) | `Rg16Float` [V, `prepass/mod.rs`] | Unjittered matrices on both sides [V] |
| FSR 2/3 | previous minus current [V, FidelityFX SDK docs] | Pixels at render size, range `<-w,-h>..<w,h>`; `motionVectorScale` converts NDC | 16-bit used internally; more precision gains nothing [V] | Motion vectors "should not have jitter", unless the jitter-cancellation flag is set [V] |
| DLSS | "Adding the vector to the pixel's location gives its previous location" [V, Programming Guide, 31 March 2026] | Pixels at render size; scale parameters can flip sign or scale | RG16F or RG32F [V] | `MVJittered` flag: DLSS subtracts the jitter itself [V] |

- [V] Karis's 2014 slides: "Use same velocity buffer calculation as motion blur", "Remember to remove jitter", "Need velocity (motion vectors) for everything", "Minor imprecision will streak a static image", with a 16:16 RG buffer. They list procedural animation, scrolling textures and almost-opaque translucents as tricky. [V] The slide text does not say "evaluate the animation at the previous time"; it only says the velocity must be right. The slides are Karis's, "High Quality Temporal Supersampling", SIGGRAPH 2014 Advances.
- [A] The sign is a convention each reader fixes with a scale. Previous minus current in UV is Godot's exact choice, and FSR and DLSS only need a scale to take it. DLSS's own dense-resolve sample computes current minus previous and multiplies by (0.5, -0.5) times the view size, which reads opposite to its prose; its scale parameters exist for this. We did not resolve that tension. Test the sign on the three GPUs with a camera pan, not from the docs.

## 2. Previous inputs through the same placement code

- [V] Unreal's velocity vertex shader runs the vertex factory and the material's world-position offset twice: `VertexFactoryGetWorldPosition` and `GetMaterialWorldPositionOffset` for now, `VertexFactoryGetPreviousWorldPosition` and `GetMaterialPreviousWorldPositionOffset` for the previous frame. It transforms the previous point by the previous view's clip matrix.
- [V] Godot's vertex stage runs a second time under `MOTION_VECTORS` with `prev_data` (previous time, previous transform): `global_time = scene_data_block.prev_data.time`, so a `vertex()` that reads `TIME` gets the previous clock. Both clip positions leave as varyings, and the fragment divides each by its own w.
- [V] Bevy does the same with the previous model matrix, skinning and morph weights.
- [V] Unreal's SpeedTree path has `GetPreviousSpeedTreeData()`: every wind input (`PrevWindVector`, `PrevWindGlobal`, `PrevWindBranch`, leaf ripple and so on) has a `Prev` twin.
- [V] Epic's TSR page: a material that moves vertices must "specify the value of what the previous frame was"; the Previous Frame Switch node exists for runtime parameters a time-only function cannot track. "Output velocities due to vertex deformation" is on by default; velocity written after the base pass adds draw calls, "a forest of trees" being the named worst case.

## 3. Cards, billboards and Impostors

- [V] Horizon Zero Dawn (Gilbert and Sanders, GDC 2018): the vegetation shaders write "Motion Vectors (if placed by the Placement System)" among the G-buffers; the plants' last LOD is a billboard shader. The slides say nothing on a billboard's motion. We found no Decima talk on it.
- [V] Unreal's Niagara sprite vertex factory shows the three choices in one file. With `AccurateMotionVectors` it rebuilds the previous card from the previous particle position, size, rotation, facing and camera offset, so the card's turn appears as motion. Without it, the previous vertex is the current one minus `velocity * DeltaSeconds`, so only the translation appears.
- [S] A forum answer suggests the Previous Frame Switch for an Impostor's previous facing, and a small renderer (cinnabar PR 205) rotates instances by the previous camera's axes. Neither was opened at the code.
- [A] No source stores depth or a surface point for a per-pixel previous position. That choice is ours, argued from the aim: an Impostor stands for a mesh that does not turn with the camera. A per-vertex card rotation (the Niagara accurate mode) puts the turn into the motion of the whole sprite, and the reader then drags last frame's leaves along a rotation that never happened to the tree.

## 4. Cut-outs and dithered fades

- [V] Unreal's velocity pixel shader runs `DiscardMaterialWithPixelCoverage` and `ClipLODTransition`: it discards where the base pass discards.
- [V] AMD's FSR 2.1 plugin notes warn that dithered LOD transition with velocity off "can result in a mismatch between the velocity and the dithered base pass".
- [A] In our pipeline the pre-pass is the only pass that discards (N1a), and motion lives in it, so the two cannot disagree. A shading pass that reads motion never meets a hole.

## 5. Terrain with CDLOD morphing

- [V] Unreal Landscape: `VertexFactoryGetPreviousWorldPosition` reads the **current** `GetLocalPosition(Intermediates)`, which already holds this frame's LOD morph, and moves it by the previous transform ("Landscape's transform never changes"). So the morph is evaluated at the current eye and appears as no motion.
- [S] Two hobby projects (issue 2792, quat-3d pull request 183) judge the morph sub-pixel per frame and reproject from depth and camera only. Both are search snippets we did not open.
- [M] Strugar's 2009 paper blends each vertex toward its coarser neighbour by distance to the camera; we could not open it. We found no engine that evaluates the morph at the previous eye.

## 6. Still pixels and the sky

- [V] Unreal: a velocity texel of 0 (the clear colour) means "not drawn"; the encoding avoids 0,0 for written values (`0.499f`, `32767/65535`). TSR then rebuilds the velocity of those pixels from depth with `View.ClipToPrevClip` (`TSRDepthVelocityAnalysis.ush`).
- [V] Bevy: a separate fullscreen pass writes sky motion from the camera's turn, using unjittered view matrices on both sides, and only where depth equals the cleared 0 (reversed-Z). `NoBackgroundMotionVectors` opts out.
- [V] DLSS's dense-resolve sample does the same for texels with no velocity: previous clip from `ClipToPrevClip` with the stored depth.
- [A] Geometry with no motion of its own still gets a non-zero vector when the camera moves, so a zero is not "static" for the reader. The reader tells sky by depth and reprojects it.

## 7. One clip position per vertex path, interpolated

- [V] Unreal outputs `PackedVelocityA` (current clip) and `PackedVelocityC` (previous clip) as interpolants, both marked `INVARIANT`, and divides by w per pixel. Godot's `screen_position` and `prev_screen_position` are varyings of the same kind. Bevy interpolates the two world positions instead and multiplies by the two matrices per pixel.
- [A] Either way a still object has bit-identical current and previous inputs and matrices, runs the same instructions, and gets exactly zero; `SV_Position` is not used, because it is the jittered position. Keep one function that places a vertex, called twice, so the two paths share instructions.

## 8. Precision of RG16F [calc]

- A half float has a 10-bit stored mantissa: a worst-case rounding error of 2^-11 of the value, 0.049 %. In UV units the error in pixels is `W * |m| * 2^-11`, which is about 0.05 % of the motion in pixels at any size.

| Motion | 1080p (W 1920) | 4K (W 3840) |
| --- | --- | --- |
| 1 px | 0.0005 px | 0.0005 px |
| 10 px | 0.005 px | 0.005 px |
| 100 px | 0.05 px | 0.05 px |
| 1000 px | 0.47 px | 0.47 px |

- Below 2^-14 (6.1e-5 UV, 0.23 px at 4K) half floats go denormal with a fixed step of 6e-8 UV, so tiny motion keeps full relative accuracy to about 0.0002 px.
- Unreal's 16:16 fixed point has a uniform step of 3.05e-5 UV, 0.059 px at 1080p and 0.117 px at 4K. Half float is finer than that below about 0.03 UV (60 px at 1080p, 120 px at 4K) and coarser above it. Karis used 16:16 and warned only about imprecision that streaks static images, which half float's relative error does not do near zero.

## What N1c takes [A]

- The pre-pass writes RG16F motion for every vertex path, as Godot and Bevy do for their prepasses. Write it in the same fragment that discards, as Unreal does, so cut-outs and dithered fades cannot disagree.
- Previous inputs go through the same placement functions (wind, instance fetch, morph), called a second time with last frame's values, as in Unreal, Godot and Bevy. Both clip positions go out as interpolants; the fragment divides each by its w.
- Impostor motion from the stored surface point per pixel. **No source does this**: Unreal's sprites (accurate mode) rebuild the previous rotated card, which would put the card's turn into the motion. Ours is reasoned, so test it with a camera orbit and check the Impostor shows no smear.
- Wind at the previous clock. Unreal and Godot do this (previous wind data, previous `TIME`).
- Terrain morph at the previous eye. **The sources disagree with it**: Unreal Landscape evaluates the morph at the current eye and we found no engine that does otherwise. Keep it only if it costs nothing; otherwise follow Unreal and treat the morph as zero motion. N1c keeps it: every vertex is placed a second time anyway, and the morph adds a shift of its samples.
- Sky left 0 for the reader to reproject by the camera's turn from depth. This agrees with Unreal, Bevy and DLSS's sample; the reader needs a depth test to tell sky from still geometry.
- Motion in UV units of the View's area, **previous minus current**, jitter excluded (none exists yet; N2a adds jitter and must subtract it, with unjittered matrices on both sides like Bevy or by subtracting each frame's jitter like Godot). Godot's convention is exactly this; Unreal and Bevy use the opposite sign, and FSR and DLSS take either through a scale. N1c's twin test pins the sign against a moving camera.

## Sources

- Karis, "High Quality Temporal Supersampling", SIGGRAPH 2014: https://de45xmedrsdbp.cloudfront.net/Resources/files/TemporalAA_small-59732822.pdf
- Unreal source (GitHub, `EpicGames/UnrealEngine`): `Engine/Shaders/Private/` `VelocityShader.usf`, `VelocityCommon.ush`, `Common.ush`, `LandscapeVertexFactory.ush`, `SpeedTreeCommon.ush`, `TemporalSuperResolution/TSRDepthVelocityAnalysis.ush`; the Niagara sprite vertex factory; `VelocityRendering.cpp`
- Epic, TSR: https://dev.epicgames.com/documentation/unreal-engine/temporal-super-resolution-in-unreal-engine; AMD FSR 2.1 plugin part 2: https://gpuopen.com/learn/fsr-2-1-unreal-engine-plugin-part2/
- Godot: https://github.com/godotengine/godot (`servers/rendering/renderer_rd/shaders/forward_clustered/scene_forward_clustered.glsl`, `effects/taa_resolve.glsl`)
- Bevy: https://github.com/bevyengine/bevy (`bevy_pbr/src/prepass/prepass.wesl`, `render/pbr_prepass_functions.wesl`, `bevy_core_pipeline/src/prepass/mod.rs`, `background_motion_vectors.wesl`)
- FidelityFX SDK, FSR 2/3 temporal upscaling: https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK (`Kits/FidelityFX/docs/techniques/super-resolution-temporal.md`)
- NVIDIA DLSS Programming Guide: https://github.com/NVIDIA/DLSS (`doc/DLSS_Programming_Guide_Release.pdf`)
- Gilbert and Sanders, "Between Tech and Art: The Vegetation of Horizon Zero Dawn", GDC 2018: https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf
- Strugar, "Continuous Distance-Dependent Level of Detail for Rendering Heightmaps", 2009: not opened
