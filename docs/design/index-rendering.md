# Rendering: design docs

The Vulkan renderer: the device and the Frame, what is drawn, light and sky, and what happens to the picture afterwards. Terrain has [an index of its own](index-terrain.md). Start with [rendering.md](rendering.md) and [rendering-scene.md](rendering-scene.md). Part of the [docs index](../README.md); a new doc of this area gets its row here.

| Doc | Covers |
| --- | --- |
| [gpu-workarounds.md](gpu-workarounds.md) | Every GPU driver, vendor and software-renderer quirk known: cause, workaround, the test that guards it, when to remove it |
| [rendering.md](rendering.md) | Vulkan baseline, render graph, Views, GPU-driven culling, streaming, shaders, HDR, VR |
| [rendering-scene.md](rendering-scene.md) | Detail Levels and Impostors, Scatter, materials, Shading Presets, lighting, Surfaces, water, Atmosphere and Sky Objects |
| [water.md](water.md) | The liquid layer, the drawn sea, rivers too fine for the grid and lakes (built); waves, flowing water and underwater (not built) |
| [effects.md](effects.md) | Effects such as fire, sparks and dust: the Effect Recipe and its parts, particles as a formula of their age, the memory of path and wind, shares, what a look never does; being built |
| [particles.md](particles.md) | GPU particles: closed-form rain and snow, the stateful pool, the Gameplay boundary, fixed modules, lighting and order, rain occlusion, budgets, the slice order; not built |
| [clear-water.md](clear-water.md) | Liquid one sees into: why it draws late, how brightness and image fade, blended or bent (built; off unless a game sets it) |
| [depth-prepass.md](depth-prepass.md) | The depth pre-pass: the thin G-buffer, `EQUAL` shading, cut-outs and MSAA, position invariance, its known limits |
| [gpu-culling.md](gpu-culling.md) | Instance records and cull phases, the pass order per View, visibility bits, the Hi-Z pyramid and occlusion test, the Fade Band |
| [sun-shadows.md](sun-shadows.md) | The sun's Shadow Cascades: fit and snap, Shadow Quality, casters per cascade, refresh, receivers' filter and bias |
| [still-maps.md](still-maps.md) | What stands still in cached shadow maps of its own, so that a moving body doesn't redraw its surroundings |
| [contact-shadows.md](contact-shadows.md) | The sun's screen-space contact shadows for grass and rocks: a jittered march over this Frame's depth that TAA averages, its reach, thickness and budget |
| [local-lights.md](local-lights.md) | Torches, campfires and lamps: the light grid, one loop for every lit surface, units and falloff, what a game does, what is to come |
| [sky-ambient.md](sky-ambient.md) | The sky's light on surfaces: L2 harmonics and a mip chain from the Sky-View Table, moonlight and the caster, the night floor, XeGTAO and the canopy map |
| [materials.md](materials.md) | The material record and table, bindless textures, Photoreal's BRDF and its energy compensation, vertex kinds, pipeline buckets, cut-outs, parallax |
| [posed-meshes.md](posed-meshes.md) | Meshes that bend by bones: the posing pass, what a game does, a shape's vertices, motion, bounds, shadows |
| [foliage.md](foliage.md) | Wind from the Wind Word, foliage transmission, MSAA and alpha-to-coverage for cut-outs, the Impostor hand-over |
| [grass-blades.md](grass-blades.md) | Grass blades grown each Frame from the Grass Field: tiles, stratified thinning, Bézier blades, clumps, per-blade sun, travelling gusts, motion, cost |
| [grass-interaction.md](grass-interaction.md) | Grass Contacts and the Interaction Field: how grass bends, is trampled and rises again, its rolling lattice, edge states, limits |
| [ground-cover.md](ground-cover.md) | The Ground Cover map and the terrain's sward: the ground under and past the blades, the hand-over, litter, root darkening |
| [impostors.md](impostors.md) | Baking an Impostor Atlas on the GPU from a Mesh Bundle, its schedule, cache key and finishing, the Impostor Detail Level in the cull, the card and its three-frame blend, lighting |
| [shading-presets.md](shading-presets.md) | Shading Presets: the linked `ShadingModel`, Photoreal and Anime, inverted-hull outlines and the edge pass, the Anime tone curve, switching cost |
| [shader-pipeline.md](shader-pipeline.md) | Slang compiling on workers, SPIR-V cache keys, the pipeline-cache blob header, permutation tables |
| [device-and-swapchain.md](device-and-swapchain.md) | Device check and order, VMA budget, BRUTAL binding coverage, swapchain synchronisation and recreation, validation |
| [hdr-output.md](hdr-output.md) | Swapchain format ranking, paper white and peak per OS, the final pass (AgX, UI composite, encodings), SDR fallback |
| [hdr-checklist.md](hdr-checklist.md) | The manual check of real HDR output on Windows and Linux, and its results |
| [exposure.md](exposure.md) | Fixed or auto exposure: the luminance histogram, metering at Middle Grey, adaptation speeds towards light and dark, clamps per scene, the dawn tuning |
| [exposure-by-light.md](exposure-by-light.md) | The exposure by the open light and the sun's altitude: shade that stays shade, a sunrise that keeps its colours, bright salt and snow by day |
| [exposure-at-night.md](exposure-at-night.md) | A night with torches and fires: exposed for what they light, a large part and a small one, such as a room seen through its door |
| [render-graph.md](render-graph.md) | Render Phases, Render Plan compilation, barrier rules, the Frame, pooled targets, GPU timings |
| [fsr-upscaler.md](fsr-upscaler.md) | AMD's FSR 3.1 as an upscaler plug-in: the pinned SDK, its native build, interop, which View it takes, sky motion and the reactive mask, sharpening, fallback to TAA |
| [render-scale.md](render-scale.md) | The Render Scale: scaled targets, the Post Target, TAAU's reconstruction, mip bias, RCAS sharpening, and the upscaler seam FSR plugs into |
| [temporal-aa.md](temporal-aa.md) | TAA: Halton jitter, the history and the resolve, resets and `View.Cut`, its order before the post passes, its known limits |
| [follow-camera.md](follow-camera.md) | The Eye Camera at a body's eyes, the Follow Camera behind it, and what it does in tight places |
| [views-and-depth.md](views-and-depth.md) | Camera and View, camera-relative hi/lo transforms, reversed-Z depth, the sky's depth test, the minimal mesh path, what Views share |
| [atmosphere-and-sky.md](atmosphere-and-sky.md) | `AtmosphereDesc` and the Atmosphere Generator, the Hillaire tables per body and per View, the CPU reference, units |
| [sky-objects.md](sky-objects.md) | The sun's disc, the moon, stars and the galaxy's glow drawn as light from outside the Atmosphere |
| [clouds-and-weather-look.md](clouds-and-weather-look.md) | Cloud layers per body, clouds from orbit, the Weather Map, the clouds' own history, wet and snowy surfaces, weather budgets per preset; the low cloud layer, its shadows and the flat layer built, the Weather Map and the rest not |
| [mist.md](mist.md) | Mist with light shafts: a grid of Froxels per View lit through the shadow maps, its history and closed form, the layer's settings, the sample's use at Ultra, cost |
