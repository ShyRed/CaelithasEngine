# Nature N10b: cloud shadows and the flat cloud layer

Date: 2026-12-20. Part of the [nature foundation index](index-nature-foundation.md). Builds on [nature-cumulus.md](nature-cumulus.md) (the trace, its update and cost) and [weather-rendering.md](weather-rendering.md), which already chose a Beer shadow map and the flat layer as Low's mask; this note gathers what shipped engines publish about cloud shadow maps and flat layers, and photographs of cumulus shadows on hills and fields. The slice is N10b in [nature-foundation-sessions-world.md](../plans/nature-foundation-sessions-world.md#n10b-cloud-shadows-and-the-flat-layer).

Tags: [V] read at the cited source this session, [S] secondary, [M] memory, unverified, [calc] our arithmetic or a measurement on a photograph, [A] our assessment. Slide decks were read as extracted text: numbers shown only as images were not recoverable.

## 1. Reference Set: cumulus shadows on the ground

Eight CC0 or public-domain photographs, in the reference library under `scenes/cloud-shadows/`, each licence as its own file page states. They go with N10a's and N10c's cumulus under `scenes/cumulus/`.

| File | Shows | Author, licence |
| --- | --- | --- |
| `cloudshadows_hills_RomainGuyfromSanFrancisc.jpg` | Ground level: a shadow darkens a grassy hill's near slope, the crest stays lit | Romain Guy, CC0 |
| `cloudshadows_hills_NationalParkServiceAlask.jpg` | From the air: shadows drape over bare ridges and gullies | NPS Alaska Region, public domain |
| `cloudshadows_hills_NationalParkServiceAlask-2.jpg` | Green hills under broken cloud, several patches on the slopes | NPS Alaska Region, public domain |
| `cloudshadows_valley_RyanHagerty.jpg` | A farmed valley from a hillside, patches across floor and far slopes | Ryan Hagerty, public domain |
| `cloudshadows_valley_WilfredoRodriguezWilfred.jpg` | A forested U-shaped valley, far slopes broken into lit and dark | Wilfredo Rodríguez, CC0 |
| `cloudshadows_valley_AlaskaNPS.jpg` | A flat valley at low sun from above, long shadows merging at the horizon | Alaska NPS, public domain |
| `cloudshadows_plain_EvergladesNPSfromHomeste.jpg` | A flat wetland from low altitude at a grazing angle, shadows receding into haze | Everglades NPS, public domain |
| `cloudshadows_plain_NationalParkService.jpg` | Salt flats from a high viewpoint, many small shadows matching the clouds' outlines | NPS, public domain |

**What they show** [calc unless tagged]: luminance below is linear (sRGB decoded), on the same surface lit and shaded; the photographs' tone curves are unknown, so the ratios are guides, not measurements of irradiance.

- **Depth near the camera:** on the Wolf Crossing hill's foreground grass, shadow against lit is 0.047 against 0.338, a ratio of **0.14**. Under a fair-weather cumulus, optical depth 10 or more, the sun's direct beam is gone and only the sky's light remains ([nature-cumulus-reference.md](nature-cumulus-reference.md)) [A].
- **Depth with distance:** on the Everglades plain, a shadow about a kilometre out is 0.52 of the lit grass beside it (0.062 against 0.118), and one near the horizon 0.85 (0.192 against 0.226). The haze's in-scatter adds the same light to both, so far shadows fade into the Aerial Perspective, which already draws over them [A].
- **Edge:** the Everglades shadow's edge, at x = 1000, falls from 0.17 to 0.07 within about 20 pixels of a 1,920-pixel frame, against a shadow some 450 pixels deep: crisp, not blurred. The sun's 0.53° disc gives a penumbra of about 11 m under a 1,200 m cloud base (1,200 × tan 0.53°) [calc, sun diameter M]; the wisps at a cloud's edge soften it further.
- **Shape:** shadows have the clouds' outlines, offset along the sun's direction; at low sun they stretch to several times the cloud's width (Noatak valley); on slopes they bend with the terrain (Erickson Creek).
- **Cover:** the shadowed share of the ground roughly matches the sky's cloud cover [A].

**Targets** for the slice, each checked as named: the shaded ground under a full cloud at the Meadow stop lands at about 0.1 to 0.25 of the lit ground beside it (a Gpu test against the sky light alone, and the sheet); the edge is under about 50 m wide on the ground near the camera (sheet); far shadows fade with the haze, not with a cut-off at the map's edge (sheet and clip); shadows travel with the wind at the clouds' speed, `Renderer.Wind` × 2 aloft (clip).

## 2. Cloud shadow maps in shipped engines

| Engine | Map | Resolution, reach | Update | Consumers | Cost |
| --- | --- | --- | --- | --- | --- |
| Red Dead Redemption 2 (Bauer 2019) [V] | Exponential shadow map: transmittance-weighted depth marched from the sun | 768² R16F, 6 mips, blurred; reach not stated | 1 ray in each 4 × 4 tile a Frame (16 Frames) | sun on surfaces × cascade × terrain shadow, no extra rays; the fog's shadow volume | 0.156 ms on PS4, read from the pass list's order |
| Frostbite (Hillaire 2016) [V] | 2D transmittance texture projected on the world, flat planet around the camera | not stated | not stated | opaque, transparent, particles, the dynamic GI's input | not stated (clouds 1.60 ms at 1080p, Xbox One) |
| Hillaire 2020 (Frostbite, Unreal) [V] | Beer shadow map, R11G11B10F: front depth, mean extinction behind it, max optical depth | not stated | not stated | sun on surfaces; the atmosphere per pixel with jitter and TAA, or through the Sky-View and Aerial Perspective tables | not stated |
| Unreal 5, Volumetric Cloud [V] | Beer shadow map ("faster, grayscale", recommended on PS4 and Xbox One), or ray-marched secondary rays | base 512 × a scale; Cloud Shadow Extent in km around the camera | snapped to the camera; wiki: 20 km snap [S] | Cast Cloud Shadows on surfaces and on the atmosphere, separate strengths; the sky light's own Cloud Ambient Occlusion map | not stated; budget example: sky and clouds 0.6 ms |
| Unity HDRP [V] | volumetric clouds' shadow, and the Cloud Layer's baked shadow used as the sun's light cookie | 64² to 1,024²; Cloud Layer Shadow Size | Cloud Layer: on parameter change | sun only | not stated |
| Nubis Evolved 2022, Nubis³ 2023 [V] | a long-distance shadow map in the envelope lighting; a voxel density cache | not stated | voxel cache every 8 Frames | the clouds' own light | cache 0.1 to 0.2 ms each 8 Frames |

Unreal's cvar defaults (`r.VolumetricCloud.ShadowMap.MaxResolution` 2,048, `RaySampleMaxCount` 128, `SpatialFiltering` 1, `SnapLength` 20 km) come from a third-party wiki built from UE 5.4's source [S]; Epic's API pages refused the fetch.

**The Beer shadow map's formula** [V, Hillaire 2020]: `opticalDepth = min(maxOpticalDepth, meanExtinction × max(0, d − frontDepth))`, `T = exp(−opticalDepth)`. Against an exponential map it does not darken with the distance below the cloud, which an ESM does (its transmittance tends to 0 the further a receiver lies past the front), so a surface on the ground sees the cloud's whole optical depth, clamped, and points inside the cloud see part of it. The blur goes on the mean extinction and maximum optical depth only, never the front depth.

**The sky ambient** [V]: Bauer 2019 traces 32 × 32 sky-irradiance probes, 256 m apart, third-order SH, through clouds and fog, 0.22 ms on PS4; Unreal draws a separate top-down Cloud Ambient Occlusion map for the sky light; Hillaire 2020 lists cloud occlusion of the sky's light as important. None reuses the sun's shadow map unchanged for the sky's light [A].

## 3. Flat layers for low presets

- **Unity HDRP Cloud Layer** [V]: one or two flat layers from an RGBA cloud map, wind by uniform distortion or a flow map, an optional 2D self-shadow march baked to a texture when parameters change, and Cast Shadows, which bakes a shadow texture used as the sun's light cookie (multiplier, tint, resolution, size). The clearest shipped low-cost pattern: the same 2D texture draws the sky and shadows the ground. No cost given.
- **Horizon Zero Dawn** [V, Nubis 2017]: low clouds volumetric, cirrus a 2D texture lookup.
- **Red Dead Redemption 2** [V]: the clouds' own weather input is a top-down 2D map (512² R16G16, two layers over the world), so a flat source for shadows is the same kind of texture.
- **How HDRP lights its flat layer** [V, read in its source, 2026-12-25]: the baked march starts inside a slab at the cloud map's opacity, walks at most 500 units towards the sun in 6 steps by default (2 to 32), sums a density where a point lies in a band around the slab's middle whose width is the map's value there, and takes Beer's law through two scattering octaves of a two-lobe phase (0.7 forward, 0.3 back). So the shipped flat layer already treats its 2D map as a thickness, a height field, for the light; only the view ray still meets it as one shell.
- **Marching a height field per pixel** [V, GPU Gems 3, chapter 18, Policarpo and Oliveira 2007]: relief mapping walks the view ray through a height field in a short linear search, then halves the last step; steps that are too long miss thin structures, and a relaxed cone map needs 15 steps and 6 halvings.
- **Two heights a column is a shipped cloud model** [S, notes on the Nubis³ slides (Schneider 2023, slide 20), not read at the slides]: Guerrilla's "envelope" holds clouds as 2D fields of least height, greatest height and type, shapes a density between the two and then refines it with 3D noise; 9.4 MB a cloudscape. Theirs is still marched as a volume.
- **Not found:** a primary source for a shipped low preset that swaps volumetric clouds for a flat layer with its cost, or an official Unreal 2D cloud layer.

## 4. What this means for N10b [A]

- **One top-down Beer shadow map** of the volumetric shell, marched from the sun through `coarseDensity` (the cone samples' density, no erosion), stored as front depth, mean extinction and maximum optical depth: Hillaire 2020's format, chosen already in [weather-rendering.md](weather-rendering.md). An ESM's darkening with depth is wrong for hillsides at low sun.
- **Resolution and reach:** shadows matter as far as the Aerial Perspective leaves them visible, a few kilometres at the haze of the Meadow stop; 512² over about 20 km gives 40 m texels, near the 11 m penumbra plus the wisps' softness, and 1,024² would give 20 m. The plan picks one and measures it.
- **Update:** Bauer's 1 in 16 a Frame fits, since the sun and the wind move the map slowly; the map's anchor snaps to whole texels so it does not crawl.
- **Cost:** RDR2's 0.156 ms on PS4 for 768² amortised over 16 Frames suggests well under 0.1 ms on the laptop RTX 3070 for a 512² map at the same rate, with a short coarse march; the plan measures it beside the clouds' 0.52 ms.
- **Consumers:** the sun's colour at every lit surface (meshes, foliage, grass, terrain, Impostors) multiplied by the map's transmittance, after the cascade and contact terms; the sky light dimmed for the clouds, either one scalar per View after the trace or a top-down occlusion like Unreal's.
- **The flat layer** (Low, Medium): HDRP's pattern, one 2D coverage field drawn in the sky composite and read by the same shadow lookup, so receivers have one path for both presets.

## 5. The flat layer as a height field (#266, 2026-12-25) [A unless tagged]

N10b's prototypes drew one shell with a pattern on it, and three rounds of better patterns and lighting still read as paper scraps. The Reference Set says why: from the ground at 5° to 40° up, where a player looks, a cumulus shows its lit **side** above a dark, flat base, with the base foreshortened and the side not. One shell has no side, whatever its shading.

So #266 keeps HDRP's one 2D map but lets the view ray meet its thickness, as relief mapping does: per column of the layer, the height the cloud starts and ends at. Baked from the volumetric layer's own density, the field also inherits its places, outlines and coverage, and its shadows and sky light can stay the volumetric ones. What two heights a column can't hold is an overhang: a side leans in or stands, never out.

## References

- Bauer, F. *Creating the Atmospheric World of Red Dead Redemption 2*, SIGGRAPH 2019 Advances: https://advances.realtimerendering.com/s2019/
- Hillaire, S. *Physically Based Sky, Atmosphere and Cloud Rendering in Frostbite*, SIGGRAPH 2016 course notes: https://media.contentapi.ea.com/content/dam/eacom/frostbite/files/s2016-pbs-frostbite-sky-clouds-new.pdf
- Hillaire, S. SIGGRAPH 2020 Physically Based Shading course slides: https://blog.selfshadow.com/publications/s2020-shading-course/hillaire/s2020_pbs_hillaire_slides.pdf
- Schneider, A. *Nubis*, SIGGRAPH 2017 Advances: https://advances.realtimerendering.com/s2017/
- Schneider, A. *Nubis, Evolved*, SIGGRAPH 2022 Advances: https://advances.realtimerendering.com/s2022/SIGGRAPH2022-Advances-NubisEvolved-NoVideos.pdf
- Schneider, A. *Nubis³*, SIGGRAPH 2023 Advances: https://advances.realtimerendering.com/s2023/
- Epic Games. Volumetric Cloud component: https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-cloud-component-in-unreal-engine
- Unity. HDRP Cloud Layer: https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/cloud-layer-volume-override-reference.html
- Notes on the Nubis slides (third party), pmndrs/clouds: https://github.com/pmndrs/clouds/blob/main/docs/research/nubis-sources.md
- Unity. HDRP's Cloud Layer bake (read for its numbers; no code taken): https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.render-pipelines.high-definition/Runtime/Sky/CloudSystem/CloudLayer/BakeCloudTexture.compute
- Policarpo, F. and Oliveira, M. M. *Relaxed Cone Stepping for Relief Mapping*, GPU Gems 3, chapter 18: https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-18-relaxed-cone-stepping-relief-mapping
- UE 5.4 cvar wiki (third party): https://indxzero.github.io/ue544cvarwiki/articles/r.volumetriccloud.shadowmap.maxresolution
