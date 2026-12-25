# Forest shadows research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M3 sun shadows for a dense forest on a planet-scale Surface: cascade fitting and snapping, splits, filtering, bias, caster Detail Levels, far forest, low-sun shadows from relief, planet precision, budget, tests. Already settled, not repeated: the 4-cascade, texel-snapped, round-robin, cull-reusing design ([rendering.md](../design/rendering-scene.md#lighting)), the camera-relative double maths and reversed-Z ([views-and-depth.md](../design/views-and-depth.md)), and the survey in [rendering-hdr-and-lighting.md](rendering-hdr-and-lighting.md). Shadows are shared per Zone, never per View ([views-and-depth.md](views-and-depth.md), research).

## 1. Stable cascades

**Findings**
- [V] Shimmer comes from the light projection changing as the camera moves. The fix is to round the orthographic min and max to whole texels: divide by world units per texel, floor, multiply. The texture is one texel larger so lookups stay inside. Fitting to the scene AABB makes the projection size vary, which breaks this. https://learn.microsoft.com/en-us/windows/win32/dxtecharts/common-techniques-to-improve-shadow-depth-maps
- [V] The same page: fit near and far planes tightly, and use slope-scaled bias. Too much offset gives Peter Panning. Front-face culling is impractical for foliage cards (no back faces).
- [V] MJP: a sphere fit (Valient, ShaderX6) keeps the size constant under rotation, and snapping handles translation. It only holds while the split distances stay fixed, and it costs resolution. https://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
- [S] Valient's chapter was not found online. A search summary gives: fit a sphere to each slice, project it to light space, and snap to texel increments. A snap origin far from the map loses float precision. Same URL as above, plus search results.
- [V] Sample Distribution Shadow Maps (depth-buffer fitting) read back to the CPU, so they stall or lag a frame. Same MJP URL.

**For us**
- [A] Sphere fit per slice, snap on a light-space grid anchored at the Zone origin, in double (so the grid never moves with the camera). Cast the snapped cascade centre relative to the shadow camera, not the View, so tiny floats feed the GPU.
- [A] Skip SDSM. It breaks sharing between Views and needs readback.

## 2. Splits and blending

**Findings**
- [V] The practical split blends logarithmic and uniform splits with weight lambda, default 0.5. PSSM(3) and PSSM(4) were the trade-off; 1K maps; the page shows no blending (hard switch). https://developer.nvidia.com/gpugems/gpugems3/part-ii-light-and-shadows/chapter-10-parallel-split-shadow-maps-programmable-gpus
- [V] MJP's sample offers log, PSSM and manual splits, with four cascades. Same MJP URL.
- [calc] Practical split, n = 0.5 m, f = 1000 m, lambda 0.8: 53, 118, 270, 1000 m. A sphere-fit 2048 map then gives about 3, 6, 13 and 49 cm per texel (the sphere is wider than the slice, so real numbers are worse by 1.3-2x).

**For us**
- [A] Lambda 0.8 on 0.5-1000 m, tunable per Shading Preset. Blend by a dithered or linear 10% overlap at each outer edge, sampling the next cascade only inside the band.

## 3. Filtering and bias

**Findings**
- [V] Fixed-size PCF with hardware compare: 2x2 to 7x7 cost about 0.4 ms on an AMD 7950 at 1080p, against 2-3 ms for a naive grid. EVSM4 at 2048 with 4x MSAA cost 11.5 ms more than 7x7 PCF, and EVSM and MSM bleed light. https://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
- [V] Normal-offset bias moves the receiver along its normal, scaled per cascade by texel size. MJP starts at a small manual bias (about 0.0015) and an offset scale of 1-2. Same URL.
- [V] MJP's repository covers PCF, VSM, EVSM and MSM. MIT licence, copyright 2016 MJP, so code may be borrowed with the notice. https://github.com/TheRealMJP/Shadows
- [V] Depth bias constants tuned for forward-Z do not transfer to reversed-Z: [views-and-depth.md](views-and-depth.md).
- [M] PCSS (Fernando, NVIDIA 2005) searches for blockers, then filters. Re-verify; not fetched.

**For us**
- [A] Hardware-compare PCF, a gathered disc of 3x3 to 5x5 taps, kernel fixed in world space per cascade. No EVSM or MSM: memory, blur passes and bleeding on a canopy. No PCSS in M3. A Preset hook may widen the kernel in cascade 0 for contact-like softness.
- [A] Normal offset 1.5 texels of the cascade, plus slope-scaled hardware bias, tuned in the golden scene. Orthographic depth is linear, so reversed-Z gains no precision here. Use it anyway: one compare and bias convention.

## 4. Foliage casters

**Findings**
- [V] The Horizon Zero Dawn GDC 2018 talk gives vegetation separate depth-only caster meshes, an alpha-tested one and a cheaper solid one, with a crossfade between cascades. Slice 20 read the PDF: [forest-shadows-sources.md](forest-shadows-sources.md) section 3. https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf
- [S] A blog calls alpha-tested foliage the second-costliest shadow problem: each cascade repeats the alpha test. It lists distance-field shadows, half-resolution foliage slices and capsules. Its figures are unverified. https://app.cinevva.com/blog/2026-05-11-foliage-overdraw
- [V] Unreal's virtual shadow maps: Nanite always renders into them; non-Nanite foliage is the main cost. Beyond Dynamic Shadow Distance, non-Nanite casters fall back to distance-field shadows. Wind (WPO) invalidates cached pages. https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine
- [V] Virtual shadow maps need 64-bit image atomics (`VK_KHR_shader_atomic_int64`) and a 16K map per clip level. Same URL. Too heavy for lavapipe and mid GPUs.
- [S] Ghost of Tsushima: blade-level grass casters were too costly, so it used shadow Impostors from ground height and screen-space shadows. https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf (search summary; PDF too large to read).

**For us**
- [A] [procedural.md](../design/procedural.md) already gives shadow casters Level 3 (300 triangles, opaque, no leaf cards). Keep that for all cascades. Level 3 must keep the canopy's mass, not its holes: bake canopy cards into solid hulls in the Generator, and golden-test canopy light transmission against Level 0.
- [A] Optional High preset: cascade 0 (to about 53 m) casts Level 2 with alpha test. Measure before shipping.
- [A] Wind: casters sway only in cascade 0 and 1. Cascades 2 and 3 use the rest pose, so their cache stays valid.
- [A] Grass and ground cover cast nothing. Leaf translucency is a lighting term: use the Shading Preset's thin-surface term with the cascade-0 shadow, no extra casters.

## 5. Far cascades, cache and far forest

**Findings**
- [A] Sun direction moves slowly on a planet, so a far cascade's contents change only when the snapped origin steps or the sun turns.
- [V] Unreal caches pages and invalidates them on light motion or moving casters. Same Unreal URL.
- Withdrawn: the claim that Guerrilla's talk uses shadow caching with a wind cut-off distance. The slides do not show it ([forest-shadows-sources.md](forest-shadows-sources.md) section 3).

**For us**
- [A] Redraw policy: cascades 0 and 1 every Frame. Cascades 2 and 3 alternate Frames, and redraw only when the snapped centre moves at least 1/8 of the cascade or the sun turns more than about 0.05 degrees. Cascade 3 holds only Impostor proxies and Surface Chunk meshes.
- [A] Past the last cascade (1 km): Surface shadow from section 6, forest from a canopy height value per Surface Chunk (written by the Scatter pass), merged into the same height march. A later option, not M3.
- [A] Virtual shadow maps: a later option for a High tier, if atomics are present; not M3.

## 6. Low sun and relief

**Findings**
- [V] A horizon map stores the horizon angle per height-field point; a DLR paper marches one azimuth direction only (the sun's) per Frame, in parallel per point, and must cross edges between LOD levels. http://elib.dlr.de/101497/1/main.pdf (text extracted locally)
- [S] A compute pass can store a shadow height S = max over t of H(p + t L) - t tan(e), with at most 96 non-linear steps; a receiver below S is shadowed. Regenerate when the sun or height data changes. https://github.com/LootJunkieAzza/NVForever/pull/2920 (a pull request, so unreviewed)

**For us**
- [A] Cascades cover 1 km. A 1 km shadow range misses ridges at dawn. Add a per Surface Chunk shadow-height pass from the height data (the Surface is already resident), refreshed when the sun moves a degree. Cheap, no casters, and it also gives the far forest its canopy. Plan it as a slice of its own.
- [A] Surface Chunk meshes are closed (Skirts, [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)), so shadow passes see no seams.

## 7. Planet precision

- [A] Per cascade: centre and light axes in double; snap in double on the Zone-origin grid; subtract the camera's position in double; upload float. Casters use the same camera-relative function, with the cascade centre as origin.
- [A] Depth range per cascade: near plane pulled back by the tallest caster in the cascade (use depth clamp in shadow passes only). Tight ranges are cheap for linear orthographic depth, so D32_SFLOAT needs no care; a D16_UNORM test is worth measuring (half the bandwidth).
- [calc] Memory: 4 x 2048 x 2048 x 4 B = 64 MiB (16 MiB each). 1024 maps: 16 MiB total.

## 8. Budget [A], to measure

- High-end GPU, 1440p: shadows 0.8 ms (depth plus filtering). Mid-range: 1.5 ms. Forest frame target 60+ fps (16.7 ms).
- Presets: High 4 x 2048, 5x5 PCF, Level 2 in cascade 0. Medium 4 x 2048, 3x3 PCF, Level 3. Low 3 x 1024, 2x2 PCF, 400 m, no cascade-3 refresh.
- lavapipe (CI): 1 cascade of 512, 2x2 hardware PCF, 100 m. Goldens lock the cascade maths, not the look.

## Choices this drives

- **Cascades:** 4 sphere-fit, snapped in double on a Zone-origin grid, 2048 D32_SFLOAT, practical split lambda 0.8 over 0.5-1000 m, 10% blend band.
- **Filtering:** hardware-compare PCF, 3x3-5x5 gathered disc, world-space kernel; normal offset 1.5 texels plus slope bias. No EVSM, MSM or PCSS.
- **Casters:** Level 3 for all trees and rocks; a solid-hull Level 3 from the Generator; Level 2 alpha-tested only in cascade 0 of a High preset. Grass casts nothing. Wind only in cascades 0-1. Slice 20 tests cut-outs in every cascade instead, as the Generator's Level 3 has leaf cards, not a solid hull ([sun-shadows.md](../design/sun-shadows.md#casters)).
- **Refresh:** cascades 0-1 every Frame; 2-3 alternate Frames and only on a snap step or a 0.05 degree sun turn. Slice 20 also redraws them when what casts changes and every 240 Frames, and on any snap step rather than a 1/8 move ([shadow-cache.md](../design/shadow-cache.md#refresh)).
- **Far forest:** Impostor proxies in cascade 3 to 1 km; a per Surface Chunk shadow-height pass (Surface plus canopy) beyond, also for dawn relief. Later: virtual shadow maps.
- **Design doc change:** [rendering.md](../design/rendering-scene.md#lighting) "Sun" bullet: add the split, resolution, filter, refresh policy and the shadow-height pass; [procedural.md](../design/procedural.md) Gotchas: Level 3 casters keep canopy mass.
- **Tests:** a CPU mirror of cascade fitting, as properties (CsCheck): split ends equal the near and far; every slice corner lies inside its sphere; texel size is constant under camera rotation; the snapped origin is an integer multiple of the texel and does not change under sub-texel camera motion, including at planet radius (6.4e6 m); cascade selection is continuous across the blend band. GPU golden: two poses less than a texel apart give identical cascade maps on lavapipe, plus a low-sun forest golden.
