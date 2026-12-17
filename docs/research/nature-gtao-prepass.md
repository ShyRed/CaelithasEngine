# Nature N1b: GTAO on the pre-pass

Date: 2026-12-17. Part of the [nature foundation index](index-nature-foundation.md). Builds on [nature-depth-prepass.md](nature-depth-prepass.md) (section 5 records that XeGTAO recommends screen-space normals; not repeated) and [sky-ambient-sources.md](sky-ambient-sources.md) (section 4, GTAO). Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the cited source (pages were read through a summarising fetch, so only short facts are taken), [S] secondary, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. The question: N1b moves GTAO between the pre-pass and shading, so it reads this Frame's depth and the pre-pass's geometric octahedral normal (R16G16_UINT, no normal maps) instead of rebuilding normals from depth. What does the evidence say about the normal input, its cost, the read at shading time, and MSAA edges?

## 1. How a G-buffer normal enters XeGTAO

- [V] `XeGTAO_MainPass` takes `viewspaceNormal` as a plain `lpfloat3` parameter. It does not decode a packed format. The caller supplies a unit vector in **view space** (`XeGTAO.hlsli`).
- [V] With `XE_GTAO_GENERATE_NORMALS_INPLACE` defined, the main pass overwrites that parameter with `XeGTAO_ComputeViewspaceNormal`: view-space depth, `XeGTAO_CalculateEdges`, five positions (centre, left, right, top, bottom), then `XeGTAO_CalculateNormal`. The in-place path reuses the two `GatherRed` results the main pass already holds.
- [V] The in-place path needs 32-bit depth. The README says 16-bit "is not compatible" with the built-in generator. Our MIP0 prefilter output must stay fp32 for that path; a G-buffer normal has no such limit.
- [V] The README says it is "always advisable" to provide screen-space normals, with the generator as fallback.
- [V] Neither the README nor `XeGTAO.hlsli` mentions normal maps, geometric against shading normals, or a normal and depth that disagree. Consistency is implicit: the built-in normal comes from the same depth. [A] A pre-pass normal gives up that guarantee. We must keep it ourselves (section 5).

## 2. Cost of the two paths

- [V] The README gives no timing for normal generation. Its figures are whole-effect: High preset about 0.56 ms (RTX 2060, 1080p) and about 1.4 ms (RTX 3070, 4K); bent normals add about 25%; the fp16 path saves 5 to 20%.
- [calc] Per half-resolution texel, depth-derived: four neighbour depths plus the centre, five loads of 4 bytes (fp32), plus edge and cross-product ALU. XeGTAO's gathers already fetch those texels for the main pass, so the **extra** memory traffic of the in-place path is near zero. Pre-pass normal: one 4-byte `R16G16_UINT` load plus about 10 ALU for the octahedral decode. At 960 x 540 (0.5 M texels) the difference is a few ALU ops per texel, well under 0.1 ms on a desktop GPU [A].
- [A] The reason to switch is therefore not bandwidth. It is correctness: no edge-weight guesses at silhouettes and creases, and the same normal as shading.
- [V] XeGTAO's prefilter pass converts depth to view space and builds the MIP chain in fp16 with a weighted average. It is separate and stays.

## 3. How other engines feed AO from a pre-pass

- [V] **Unity URP.** SSAO uses `_CameraNormalsTexture` from the `DepthNormals` pass by default. Setting Source to Depth skips that pass and reconstructs normals from depth (Normal Quality Low 1 sample, Medium 5, High 9). The docs state no cost or quality comparison. The Depth option exists for custom shaders without that pass.
- [V] **Bevy.** `ScreenSpaceAmbientOcclusion` requires `DepthPrepass` and `NormalPrepass` and inserts them. Docs recommend temporal AA to reduce its noise. Frame placement is not stated.
- [V] **Godot 4 Forward+.** `_render_scene` selects `PASS_MODE_DEPTH_NORMAL_ROUGHNESS` when SSAO is on; the target is the `normal_roughness` texture, with a separate MSAA twin. `_process_ssao` runs in `_pre_opaque_render`, before the opaque pass, once per view (`render_forward_clustered.cpp`). Its prepass applies normal maps, per nature-depth-prepass.md.
- [M] **Unreal.** Search results show no official GTAO path for desktop forward shading, and a studio post reports adding mini G-buffers for AO. Unconfirmed.

## 4. Half-resolution AO read at shading

- [S] The GTAO paper (Jimenez et al. 2016) computes at half resolution, gathers a 4x4 pixel neighbourhood with a bilateral reconstruction, and accumulates over 6 rotations in time. Read through a search summary, not the PDF.
- [V] XeGTAO defaults to full resolution. Its FAQ suggests half or checkerboard resolution with "a bilateral upsample" added to the denoiser. It ships no upsampler.
- [V] Godot's SSAO runs at half size when `ssao_half_size` is set and interleaves back to full size, with an edge-aware blur and a sharpness setting. The upsample filter itself was not read [M].
- [A] Our 5x5 depth-aware blur runs at half resolution. At shading, a 2x2 depth-weighted tap over the four nearest half-res texels, weighted by the difference between full-res view depth and each texel's stored depth, is the standard cure for halos. It needs the half-res depth, which the MIP chain's level 0 already is.

## 5. MSAA edge: normal and depth from different surfaces

- [V] Godot resolves its normal and depth for the prepass **together**: one chosen sample index feeds both, so they name one surface. The choice is made in `resolve.glsl` (`MODE_RESOLVE_GI`); with 2 samples it keeps the nearer. A disabled `#if 0` block holds a "closest to camera" variant. [S]
- [V] Nothing in XeGTAO, URP or Bevy docs covers a normal and depth mismatch at MSAA edges.
- [A] Ours differ: depth takes the nearest sample, the normal takes sample 0. At a silhouette the two can name different surfaces. A cleared (empty) sample 0 under a covered pixel gives the code (0, 0), which decodes to a normal facing straight away from the camera.
- [A] At half resolution the depth MIP filter already rejects far samples. A wrong normal on one edge texel changes the horizon search for that texel only, and the 5x5 depth-aware blur then hides it. A normal facing away from the camera from a cleared texel is wrong for the whole texel, so it must be handled.
- [A] A compute resolve is not required for AO. A cheap guard is: if the code is the cleared (0, 0), use the camera-facing normal. The pre-pass already flips back faces' normals.

## Recommendation for N1b [A]

1. Feed `XeGTAO_MainPass` the pre-pass normal, decoded to a unit view-space vector, and drop the `XE_GTAO_GENERATE_NORMALS_INPLACE` path and its edge weights. Keep the half-res prefilter MIP chain unchanged.
2. Build the half-res normal from the same full-res texel the depth MIP0 takes (the top-left of the 2x2), so a texel's normal and depth agree wherever possible. Do not average octahedral codes.
3. Guard the decode: a cleared code becomes the camera-facing normal. No compute resolve for AO.
4. Run the pass after the pre-pass and before shading, per View. Shading reads the result at its own pixel with a 2x2 depth-weighted upsample from the half-res target, not last Frame's reprojection.
5. Expect little time saved (extra loads are about zero, section 2). Report the Frame time and a before and after of silhouette edges and creases, not a speed-up.
6. Keep the 5x5 blur. Revisit the denoiser with TAA; Bevy and the GTAO paper both rely on temporal accumulation.

## Sources

- https://github.com/GameTechDev/XeGTAO (README, `Source/Rendering/Shaders/XeGTAO.hlsli`, `vaGTAO.hlsl`)
- https://docs.unity.com/en-us/engine/6000.0/manual/lighting-overview/lighting/shadows-in-urp/post-processing-ssao/ssao
- https://docs.rs/bevy/latest/bevy/pbr/struct.ScreenSpaceAmbientOcclusion.html
- https://github.com/godotengine/godot (`servers/rendering/renderer_rd/forward_clustered/render_forward_clustered.cpp`, `effects/ss_effects.cpp`, `shaders/effects/resolve.glsl`)
- https://www.iryoku.com/downloads/Practical-Realtime-Strategies-for-Accurate-Indirect-Occlusion.pdf
- https://dev.epicgames.com/documentation/en-us/unreal-engine/rendering-settings-in-the-unreal-engine-project-settings
