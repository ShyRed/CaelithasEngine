# M3 slices: Impostors, Scatter, light and the forest sample

Status: 18 to 23 done · Slices 18 to 23 of the [M3 plan](m3-procedural-core.md). Results: [m3-results-forest.md](m3-results-forest.md) for 18 and 19, [m3-results-light.md](m3-results-light.md) for 20 to 22, except slice 22's, which stays below, and [m3-results-sample.md](m3-results-sample.md) for 23. Other slices: 1a and 1b in [m3-slices.md](m3-slices.md), 2 to 4 in [m3-slices-building-blocks.md](m3-slices-building-blocks.md), 5 and 6 in [m3-slices-materials.md](m3-slices-materials.md), 7 to 10 in [m3-slices-content.md](m3-slices-content.md), and 11 to 17 in [m3-slices-rendering.md](m3-slices-rendering.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 18. Impostor baking and drawing

- The renderer bakes an octahedral Impostor on the GPU from a mesh bundle's `ImpostorRequest`, on first use, from Level 0 with slice 14's materials. It stores the atlas in the Asset Cache, keyed by the bundle's hash plus the bake version. The layout, view count and channels are spike 1a's answer.
- Drawing: the last Detail Level of slice 12's selection, blending the three nearest views with the parallax correction 1a chose; relit from stored normals by the View's Shading Preset; a dithered fade from Level 3. Missing atlases fall back to Level 3.
- Beyond a few kilometres, instances merge into one proxy per Surface Chunk, as [rendering.md](../design/rendering-scene.md#detail-levels-and-impostors) designs; the slice measures whether the forest needs it in M3 or it moves on.
- Measured: 1a's pass bars, now on the engine's path; a bake is deterministic on one GPU (the same atlas twice); goldens of a tree at the switch distance in both levels.
- Depends on 1a, 4, 12 and 14.
- Research first: spike 1a's write-up; how baking runs without stalling a Frame (its own queue submission, budget per Frame).

**Result:** built; what it measured and how it deviated are in [m3-results-forest.md](m3-results-forest.md#18-impostor-baking-and-drawing).

### 19. GPU Scatter and grass

- Visual-only Scatter on the GPU, per Surface Chunk, as spike 1b settled: grass, flowers and small debris from slice 8's Generators, with the same integer hash as the CPU (slice 2) and the chunk's height, slope and material tiles read from the CPU Surface Chunk, never recomputed ([gpu-noise.md](../research/gpu-noise.md#choices-this-drives)).
- Grass is suppressed under trees and rocks from the CPU Scatter's instance list (slice 10). A parity probe checks that GPU instances match a CPU mirror on one Surface Chunk: identical cells and priorities.
- Density falls with distance, per a Quality preset; grass casts no shadow (slice 20).
- Measured: 1b's pass bars on the engine's path; parity on lavapipe; the GPU cost of the grass at 1440p.
- Depends on 1b, 2, 8, 10 and 11.
- Research first: spike 1b's write-up; Ghost of Tsushima's grass (GDC 2021) for distance fades and clumping.

**Result:** built; what it measured and how it deviated are in [m3-results-forest.md](m3-results-forest.md#19-gpu-scatter-and-grass).

### 20. Sun shadows

As [forest-shadows.md](../research/forest-shadows.md) recommends:

- **Cascades:** four, fitted to bounding spheres and snapped in double on a grid tied to the Zone's origin; 2048² `D32_SFLOAT` in a texture array; a practical split with λ = 0.8 from 0.5 m to 1,000 m and a 10% blend band.
- **Filtering:** hardware-compare PCF on a 3 × 3 to 5 × 5 disc with a world-space kernel; a normal offset of 1.5 texels plus slope bias. No EVSM, MSM or PCSS in M3.
- **Casters** through slice 11 and 12's cull per cascade: Level 3 for trees and rocks, Level 2 alpha-tested only in cascade 0 on High, no grass. Wind moves casters in cascades 0 and 1 only.
- **Refresh:** cascades 0 and 1 every Frame; 2 and 3 on alternate Frames, redrawn only when they snap a step or the sun turns 0.05°.
- **Far forest and dawn:** Impostor proxies in cascade 3 out to 1 km; beyond that, a shadow-height pass per Surface Chunk over the ground and a canopy height from the CPU Scatter, which also gives long shadows at sunrise. Virtual shadow maps stay a later option.
- Lavapipe draws one 512² cascade with 2 × 2 PCF; the Scripted Runs set that Quality.
- [rendering.md](../design/rendering-scene.md#lighting) gains the split, size, filter, refresh and the shadow-height pass; [procedural.md](../design/procedural.md#gotchas-we-design-around) says Level 3 must keep the canopy's mass.
- Measured:
  - CsCheck properties on a CPU mirror of cascade fitting: the snapped cascade does not move under sub-texel camera motion 6,400 km from the body's centre, its texel size is constant under rotation, and the cascade picked is continuous across a blend band;
  - a GPU test: two camera poses less than a texel apart give identical maps;
  - shadow cost on the local GPU at 1440p (about 0.8 ms estimated; mid-range about 1.5 ms).
- Depends on 12 and 14; 18 for the proxies.
- Research first: Valient's stable cascades (ShaderX6) and Horizon Zero Dawn's vegetation talk (GDC 2018), which the write-up read only as summaries.

**Result:** built; what it measured and how it deviated are in [m3-results-light.md](m3-results-light.md#20-sun-shadows).

### 21. Sky ambient

The carried-over rows from M2 slices 17 to 20 and 19, as [sky-ambient.md](../research/sky-ambient.md) recommends:

- **Skylight:** each Frame the per-View Sky-View Table is projected to L2 spherical harmonics in the light buffer's workgroup (about 0.01 to 0.03 ms); below the horizon, one ground colour. Specular ambient from a mip chain on the same table, an analytic DFG term, Lagarde's specular occlusion and a horizon term.
- **Moonlight:** a second directional light from the moon's illuminance after transmittance and its Brightness Multiplier. One shadow-casting light, the stronger, cross-faded in twilight. An isotropic floor of 0.002 lux for starlight and airglow.
- **Occlusion:** XeGTAO (MIT) at half resolution with bent normals and multi-bounce, plus a canopy-cover height per Surface Chunk from the Scatter, so the forest floor is shaded at scale.
- The terrain and meshes use the same terms through slice 15's `ambient` hook. The ground is no longer black before sunrise.
- **Exposure:** keep the high percentile at 95 and try the low one from 75 down to 60, retuning `Compensation` on the dawn goldens; the EV100 −4 floor stays. [exposure.md](../design/exposure.md#not-done) records the result; the dawn goldens are regenerated in this slice.
- **Aerial Perspective on terrain** (the carried-over test): black and white patches at 1, 8 and 64 km, their in-scatter and transmittance checked against `AtmosphereReference`.
- [atmosphere-and-sky.md](../design/atmosphere-and-sky.md), [views-and-depth.md](../design/views-and-depth.md#the-mesh-path) (the View constants gain SH, moon and floor) and [rendering.md](../design/rendering-scene.md#lighting) are updated.
- Measured: an SH reference theory (a hemisphere sky gives `π L (1 + n·z) / 2`); a moonlit pixel within 10% of the expected luminance; ambient cost under 0.2 ms at 1440p without GTAO.
- Depends on 15 (the hook) and 20 (the shadowing light); touches terrain shaders, so never beside 13 or 16.
- Research first: Hillaire's EGSR 2020 paper and Karis 2013 (the write-up read them only as summaries); the multi-bounce GTAO constants.

**Result:** built; what it measured and how it deviated are in [m3-results-light.md](m3-results-light.md#21-sky-ambient).

### 22. Bloom, glare, local exposure and night vision

The carried-over row from M2 slice 19, as [bloom-and-night-vision.md](../research/bloom-and-night-vision.md) recommends:

- **Order:** scene → `exposure` count → sun glare → bloom → final pass (local exposure, scotopic, AgX, UI). [hdr-output.md](../design/hdr-output.md) records it.
- **Bloom:** Call of Duty's 13-tap downsample and 3 × 3 tent upsample, Karis averaging on the first level only, six levels at 1440p in FP16, mixed by `scene · (1 − s) + bloom · s` with `s` = 0.04, so energy is kept and nothing is thresholded in Photoreal. Anime gets a threshold of 1.0 with a 0.5 knee and strength 0.15 through slice 15's post hook.
- **Glare:** one static point-spread quad on the sun, made by a pure Generator after Spencer et al. (1995), scaled by the sun's visibility from 16 depth taps smoothed over 0.15 s. No glare over the whole image.
- **Local exposure:** a bilateral grid after Sucker Punch's, the identity by default; built because a sunlit canopy over a dark floor may need it, measured on the forest in slice 23.
- **Scotopic vision:** the CIE 191 mesopic weight on the larger of the adapted and the pixel luminance, with a luminance-kept blue tint, in the final pass. The adapted luminance comes from the adapted EV, so dark adaptation follows auto exposure's 1 EV/s towards dark, with no second state; [exposure.md](../design/exposure.md#not-done) records that this answers "slow dark adaptation".
- **Accessibility:** each effect has a setting; glare is smoothed and stays within WCAG 2.3.1's flash limits; reduced motion turns glare off.
- Measured:
  - a CPU twin of the bloom chain keeps an impulse's energy (sum 1 within 1e-4) and a flat image flat;
  - the scotopic weight is 0 at 0.005 cd/m², 1 at 5 and never falls, and the tint keeps luminance for any colour (CsCheck);
  - local exposure at contrast 1 and detail 1 is the identity;
  - goldens: the night dawn scene with and without scotopic tint, Anime bloom, the sun's glare;
  - cost on the local GPU at 1440p: about 0.24 ms for all four, budget 0.4 ms.
- Research first: the scotopic tint's constants and Jensen's and Kirk's models, which the write-up could not fetch; Jimenez's SIGGRAPH 2014 slides.

- Depends on nothing in M3; it touches the exposure and output passes, so it runs early, beside the Generator slices, and merges before or after 15 but not at once.

**Result:** built as specified in [hdr-output.md](../design/hdr-output.md#post-passes), with the open sources read in [bloom-and-night-vision-sources.md](../research/bloom-and-night-vision-sources.md). The Shading Preset hook is `Renderer.PostEffects` (`Photoreal`, `Anime`, `None`), named so because analyzer CA1711 rejects a type ending in "Stack". `RenderingSettings` gains `Bloom`, `SunGlare`, `LocalExposure` and `NightVision`. The tint is Durand and Dorsey's chromaticity in Rec.709, (1.039, 0.962, 1.261) at luminance 1, not their NTSC triple. The mesopic weight is CIE 191's line without the MES2 iteration. Larson, not Durand and Dorsey, is the source of the scotopic-luminance formula. Kirk's and Patry's matrices are unpublished, so there is no Purkinje brightening. The glare PSF is `GlareGenerator` (version 1, golden-hashed): Spencer's photopic f1 and f2 with the mesopic halo weight, 96 needles, ±20°. Its quad scales by `AtmospherePass.Sun`'s light at the camera. Local exposure runs only when not the identity, so turning it on compiles the graph. Tests: the bloom twin keeps an impulse's energy and a flat image flat for 1, 3 and 5 levels; night vision keeps luminance (CsCheck), and the mesopic weight is 0 at 0.005, 1 at 5 and never falls; local exposure is the identity at 1, 1, 1; the dawn theory gains `dawn-night-photopic` and `dawn-sunrise-anime`. Every llvmpipe golden with a View changes, since Photoreal is the default, and all come from nightly run 49289155690: the dawn, sky, terrain and `views-depth` goldens and the sample's morning. `terrain-wireframe` and `views-depth` change only by the 4% bloom mix. Measured on the local GPU (Dawn sunrise, mean of three runs of 300 Frames) with local exposure on, all four cost 0.18 ms at 1440p against the 0.4 ms budget (glare 0.015, bloom 0.054, local exposure 0.087, final pass +0.027), and 0.15 ms at 1080p. Local exposure costs about the same at both sizes. Without it, the default, the total at 1440p is about 0.09 ms. Not done: Purkinje brightening, a slower rod adaptation, Glare on the moon, and the forest measurement of local exposure (slice 23).

### 23. Forest sample

- `CaelithasKingdoms`: the sample's forest Recipes: three tree species, one bush, grass and flowers, two rock kinds and their materials, Scattered around the M2 start on the home body. Play walks from the dawn start into the forest.
- Settings gain the Shading Preset (Photoreal or Anime) and a Quality preset (render scale, shadow size, POM steps, Detail Level bias, Scatter density).
- The exit criterion's Scripted Run in the nightly `gpu-tests` job, its budget measured on the local GPU, and its counts recorded ([M3 plan](m3-procedural-core.md#goal-and-exit-criterion)).
- The Preview contact sheets of the sample's Recipes are checked in, with `--check` in PR CI.
- The HDR checklist gains a forest scene at noon (bloom and glare below peak).
- Depends on every slice before it.
- Research first: how open-world games pace a first walk into a forest (sight lines, clearings); forest density and species mixes in temperate woods, so the Recipe reads as a real forest.

**Result:** built; what it measured, the exit criterion and how it deviated are in [m3-results-sample.md](m3-results-sample.md#23-forest-sample).
