# Docs

Every design doc, by area. Status lines at the top of each doc say what is designed and what is built.

| Doc | Covers |
| --- | --- |
| [design/overview.md](design/overview.md) | Goals, non-goals, principles, packages, a game in 20 lines |
| [design/architecture.md](design/architecture.md) | Package layers, worlds, memory, time and logging, testing, repo layout, with summaries of the two below |
| [design/app-host.md](design/app-host.md) | The builder, Features, service wiring, `GameContext`, `TickContext` and `FrameContext`, the Authority and Tick Systems, the client and Frame Systems, `TestHost`, process roles, the core split |
| [design/scripted-runs.md](design/scripted-runs.md) | Scripted Runs: steps, exit codes, screenshots (SDR by default, `--hdr` for PQ), timing and goldens |
| [design/threading.md](design/threading.md) | Owner threads, worker schedulers, the Frame and the Tick |
| [design/api-guidelines.md](design/api-guidelines.md) | Naming, API shape, docs in code, analyzers, errors, versioning |
| [design/universe.md](design/universe.md) | Rails, Galaxies, Star Systems, Orbital Bodies, Surfaces |
| [design/universe-frames.md](design/universe-frames.md) | Universe Positions, Reference Frames, Universe Time, Zones |
| [design/universe-surfaces.md](design/universe-surfaces.md) | The cube-sphere mapping, Nodes, Detail Level selection and balancing |
| [design/universe-rails.md](design/universe-rails.md) | Kepler solver, physical and pinned orbits, rotation, tilt and tidal lock, the home sky, the rise search |
| [design/universe-systems.md](design/universe-systems.md) | The stellar population, the Habitable Zone, Star System generation, Pins and constraint checks |
| [design/universe-galaxy.md](design/universe-galaxy.md) | The Galaxy's shape, Star Tiers and Sector Blocks, the sky query, glow tiles, star colours |
| [design/procedural.md](design/procedural.md) | Generators: building blocks, Scatter, terrain, sounds, creatures, execution |
| [design/generator-contract.md](design/generator-contract.md) | The Generator contract, Recipes, Seeds, determinism, Golden Tests and Visual Output checks, the Preview tool and its Drift Bound |
| [design/procedural-content.md](design/procedural-content.md) | Scatter, Detail Levels, Mesh Bundles and Impostor requests, rock and material Generators |
| [design/progressive-content.md](design/progressive-content.md) | Generated content arrives coarse first and nearest first, with Ladders, Stand-ins and Readiness, one Generation pool and a throttle |
| [design/progressive-content-kinds.md](design/progressive-content-kinds.md) | Every kind of generated content, from terrain to generative AI: its Ladder, Stand-in, Gameplay stage and Readiness |
| [design/flora-generators.md](design/flora-generators.md) | Tree, bush and grass Generators: skeletons, levels by rule, roots, wind data, colliders |
| [design/flora-surfaces.md](design/flora-surfaces.md) | Leaf, Twig and Bark Generators: leaf outlines and veins, twigs baked into the Leaf Cluster atlas, fracture bark |
| [design/terrain.md](design/terrain.md) | Gradient noise and fBm, the terrain Surface, its bounds and Surface Chunks, Generation and Integration, the selection budget |
| [design/planet-bake.md](design/planet-bake.md) | The Bake of each Orbital Body: Stamps and Landforms, plates, the Body Map, Climate before drainage, the River Network and lakes, Biomes and Surface Classes, bake timing and tiers; not built |
| [design/planet-runtime.md](design/planet-runtime.md) | Generating any body while the game runs: the principle, what a player waits for, tiers, many bodies, body types, the Seed corpus; not built |
| [design/body-recipes.md](design/body-recipes.md) | Bodies made to order: `BodyRecipe` parameters, starting points, checks, own stages, adding and removing bodies during play, `BodyScreen`; not built |
| [design/climate-and-weather.md](design/climate-and-weather.md) | Climate from star flux, tilt and spin; Weather Systems and Weather Kinds as pure functions of Universe Time; wind; the Gameplay weather fields, wetness and snow; Weather Overrides, lightning and forecasts; not built |
| [design/terrain-rendering.md](design/terrain-rendering.md) | Drawing terrain: the shared grid mesh, the Tile Pool, the morph and skirts, the Ground Camera |
| [design/terrain-culling.md](design/terrain-culling.md) | Which selected terrain Nodes each View draws: frustum and horizon on the CPU, two Hi-Z phases on the GPU (split out of terrain-rendering.md) |
| [design/terrain-detail.md](design/terrain-detail.md) | How near a terrain Node must be to split: each level's measured error, the one-side floor balancing needs, the finest level under the camera, the contact level, counts and pops |
| [design/terrain-materials.md](design/terrain-materials.md) | Ground layers by height and slope with height blending, Body-fixed Triplanar coordinates without a seam, whiteout normals, parallax on the dominant plane, preset lighting (split out of terrain-rendering.md) |
| [design/terrain-streaming.md](design/terrain-streaming.md) | Streaming terrain: the selector's gate, integration, eviction by priority, budget scaling, pool sizes, the force-split trial |
| [design/assets.md](design/assets.md) | Names, handles, sources, the Asset Cache, Provenance |
| [design/asset-cook.md](design/asset-cook.md) | `Cook`: importers, import keys, `cook.lock.json`, `--check`, source formats |
| [design/gltf-import.md](design/gltf-import.md) | The `gltf` importer: reader, limits, mesh optimisation, `MeshFile`, materials, textures and their kinds |
| [design/asset-streaming.md](design/asset-streaming.md) | Streaming priorities, the `Streaming` scheduler, cancellation, byte budgets, residency |
| [design/gpu-upload.md](design/gpu-upload.md) | The Staging Ring, the Upload Budget, transfer-queue ownership, texture and mesh residency, eviction, Packs at runtime (split out of rendering.md and asset-streaming.md) |
| [design/gpu-workarounds.md](design/gpu-workarounds.md) | Every GPU driver, vendor and software-renderer quirk the engine works around or knows of: cause, workaround, the test that guards it and on which GPU, when to remove it |
| [design/rendering.md](design/rendering.md) | Vulkan baseline, render graph, Views, GPU-driven culling, streaming, shaders, HDR, VR |
| [design/rendering-scene.md](design/rendering-scene.md) | Detail Levels and Impostors, Scatter, materials, Shading Presets, lighting, Surfaces, water, Atmosphere and Sky Objects (split out of rendering.md) |
| [design/water.md](design/water.md) | The liquid layer and the drawn sea (built); waves, lakes, rivers and underwater (not built) (split out of rendering.md) |
| [design/particles.md](design/particles.md) | GPU particles: closed-form rain and snow, the stateful pool, the Gameplay boundary, fixed modules, lighting and order, rain occlusion, budgets, the slice order; not built |
| [design/depth-prepass.md](design/depth-prepass.md) | The depth pre-pass: the thin G-buffer, `EQUAL` shading, cut-outs and MSAA, position invariance, its known limits (split out of views-and-depth.md) |
| [design/gpu-culling.md](design/gpu-culling.md) | Instance records and cull phases, the pass order per View, visibility bits, the Hi-Z pyramid and occlusion test, the Fade Band (split out of rendering.md) |
| [design/sun-shadows.md](design/sun-shadows.md) | The sun's Shadow Cascades: fit and snap, Shadow Quality, casters per cascade, refresh, receivers' filter and bias |
| [design/contact-shadows.md](design/contact-shadows.md) | The sun's screen-space contact shadows for grass and rocks: a jittered march over this Frame's depth that TAA averages, its reach, thickness and budget |
| [design/sky-ambient.md](design/sky-ambient.md) | The sky's light on surfaces: L2 harmonics and a mip chain from the Sky-View Table, moonlight and the caster, the night floor, XeGTAO and the canopy map |
| [design/materials.md](design/materials.md) | The material record and table, bindless textures, Photoreal's BRDF and its energy compensation, vertex kinds, pipeline buckets, cut-outs, parallax (split out of rendering.md) |
| [design/foliage.md](design/foliage.md) | Wind from the Wind Word, foliage transmission, MSAA and alpha-to-coverage for cut-outs, the Impostor hand-over |
| [design/grass-blades.md](design/grass-blades.md) | Grass blades grown each Frame from the Grass Field: tiles, stratified thinning, Bézier blades, clumps, per-blade sun, travelling gusts, motion, cost |
| [design/grass-interaction.md](design/grass-interaction.md) | Grass Contacts and the Interaction Field: how grass bends, is trampled and rises again, its rolling lattice, edge states, limits |
| [design/ground-cover.md](design/ground-cover.md) | The Ground Cover map and the terrain's sward: the ground under and past the blades, the hand-over, litter, root darkening |
| [design/impostors.md](design/impostors.md) | Baking an Impostor Atlas on the GPU from a Mesh Bundle, its schedule, cache key and finishing, the Impostor Detail Level in the cull, the card and its three-frame blend, lighting (split out of rendering.md) |
| [design/shading-presets.md](design/shading-presets.md) | Shading Presets: the linked `ShadingModel`, Photoreal and Anime, inverted-hull outlines and the edge pass, the Anime tone curve, switching cost |
| [design/shader-pipeline.md](design/shader-pipeline.md) | Slang compiling on workers, SPIR-V cache keys, the pipeline-cache blob header, permutation tables (split out of rendering.md) |
| [design/device-and-swapchain.md](design/device-and-swapchain.md) | Device check and order, VMA budget, BRUTAL binding coverage, swapchain synchronisation and recreation, validation (split out of rendering.md) |
| [design/hdr-output.md](design/hdr-output.md) | Swapchain format ranking, paper white and peak per OS, the final pass (AgX, UI composite, encodings), SDR fallback (split out of rendering.md) |
| [design/hdr-checklist.md](design/hdr-checklist.md) | The manual check of real HDR output on Windows and Linux: UI at paper white, no clipping below peak, clean SDR fallback, the dawn scene, and its results |
| [design/exposure.md](design/exposure.md) | Fixed or auto exposure: the luminance histogram, metering at Middle Grey, adaptation speeds towards light and dark, clamps per scene, the dawn tuning |
| [design/render-graph.md](design/render-graph.md) | Render Phases, Render Plan compilation, barrier rules, the Frame, pooled targets, GPU timings (split out of rendering.md) |
| [design/fsr-upscaler.md](design/fsr-upscaler.md) | AMD's FSR 3.1 as an upscaler plug-in: the pinned SDK, its native build for Windows and Linux, interop, which View it takes, sky motion and the reactive mask, sharpening, fallback to TAA |
| [design/render-scale.md](design/render-scale.md) | The Render Scale: scaled targets, the Post Target, TAAU's reconstruction, mip bias, RCAS sharpening, and the upscaler seam FSR plugs into |
| [design/temporal-aa.md](design/temporal-aa.md) | TAA: Halton jitter, the history and the resolve, resets and `View.Cut`, its order before the post passes, its known limits |
| [design/views-and-depth.md](design/views-and-depth.md) | Camera and View, camera-relative hi/lo transforms, reversed-Z depth, the sky's depth test, the minimal mesh path, what Views share (split out of rendering.md) |
| [design/atmosphere-and-sky.md](design/atmosphere-and-sky.md) | `AtmosphereDesc` and the Atmosphere Generator, the Hillaire tables per body and per View, the CPU reference, units (split out of rendering.md) |
| [design/sky-objects.md](design/sky-objects.md) | The sun's disc, the moon, stars and the galaxy's glow drawn as light from outside the Atmosphere (split out of atmosphere-and-sky.md) |
| [design/clouds-and-weather-look.md](design/clouds-and-weather-look.md) | Cloud layers per body, clouds from orbit, the Weather Map, the clouds' own history, wet and snowy surfaces, weather budgets per preset; not built (split out of atmosphere-and-sky.md) |
| [design/physics.md](design/physics.md) | Jolt per Zone, characters, Vehicles, flight model, Mounts and Seats |
| [design/animation.md](design/animation.md) | Skeletons, blending, IK, procedural gaits, animation Detail Levels |
| [design/networking.md](design/networking.md) | Sessions, Transports, Replication, Interest, prediction, Voice Chat transport |
| [design/audio.md](design/audio.md) | Emitters and Playbacks, Room Acoustics, Speech, music, Voice Chat |
| [design/ui-and-input.md](design/ui-and-input.md) | Actions, Glyphs, strings, multi-window, VR input |
| [design/ui-kit.md](design/ui-kit.md) | Screens and controls, Skins, focus and the Active Device, fonts and scale, usability rules, contrast (split out of ui-and-input.md) |
| [design/imgui-renderer.md](design/imgui-renderer.md) | Our Dear ImGui renderer: the UI pass, colour, the 1.92 texture protocol, the platform adapter, headless tests (split out of ui-and-input.md) |
| [design/platform.md](design/platform.md) | Windows, displays, devices, key labels, text input, focus loss, the contract suite (split out of ui-and-input.md) |
| [design/gameplay.md](design/gameplay.md) | Pathfinding, Dialogue, Stats, interaction, inventory, behaviour, saves |
| [design/generative-ai.md](design/generative-ai.md) | Language model and ComfyUI clients, safety, in-game and in-Editor uses |
| [design/editor-and-tools.md](design/editor-and-tools.md) | The Editor, Debug Views, testing helpers, Bench and Preview tools |
| [design/testing-and-ci.md](design/testing-and-ci.md) | What to test and never test, test budgets, rules for every change |
| [design/running-tests.md](design/running-tests.md) | What to run locally and what CI runs, keeping the suite fast (split out of testing-and-ci.md) |
| [design/ci-pipeline.md](design/ci-pipeline.md) | CI, nightly and release workflows, pipeline rules, answered and open questions |
| [design/native-code.md](design/native-code.md) | Our C/C++ shims: thin-shim and pinned-upstream rules, the native quality gates, CodeQL for C/C++, every third-party native library with its commit and licence |
| [design/sample-game.md](design/sample-game.md) | CaelithasKingdoms, the showcase |
| [design/sample-measuring.md](design/sample-measuring.md) | The sample's `--measure`: one window, and several settings in one launch |
| [design/roadmap.md](design/roadmap.md) | Milestones, spikes and sample slices |

- [adr/](adr/): decisions that are hard to reverse, one per file.
- [analyzers/](analyzers/): one page per analyzer rule (`CE0002`, `CE0003`, `CE0005`, `CE0007`, `CE0008`), each with a bad and a good snippet.
- [plans/m0-foundations.md](plans/m0-foundations.md): the plan for milestone M0, its exit criterion and the slice table.
- [plans/m0-slices.md](plans/m0-slices.md) and [plans/m0-slices-tick-loop-and-tools.md](plans/m0-slices-tick-loop-and-tools.md): each M0 slice in detail, with what it measured.
- [plans/m1-first-light.md](plans/m1-first-light.md): the plan for milestone M1, its exit criterion and the slice table, and what research changed.
- [plans/m1-slices.md](plans/m1-slices.md), [plans/m1-slices-rendering-and-ui.md](plans/m1-slices-rendering-and-ui.md), [plans/m1-slices-ui-kit.md](plans/m1-slices-ui-kit.md) and [plans/m1-slices-ui-and-sample.md](plans/m1-slices-ui-and-sample.md): each M1 slice in detail, with what it must research first.
- [plans/m2-a-world-to-stand-on.md](plans/m2-a-world-to-stand-on.md): the plan for milestone M2, its exit criterion and the slice table, and what research changed.
- [plans/m2-slices.md](plans/m2-slices.md), [plans/m2-slices-universe.md](plans/m2-slices-universe.md), [plans/m2-slices-assets.md](plans/m2-slices-assets.md), [plans/m2-slices-import.md](plans/m2-slices-import.md), [plans/m2-slices-rendering.md](plans/m2-slices-rendering.md) and [plans/m2-slices-sky.md](plans/m2-slices-sky.md): each M2 slice in detail, with what it must research first.
- [plans/m3-procedural-core.md](plans/m3-procedural-core.md): the plan for milestone M3, its exit criterion and the slice table, and what research changed.
- [plans/m3-slices.md](plans/m3-slices.md), [plans/m3-slices-building-blocks.md](plans/m3-slices-building-blocks.md), [plans/m3-slices-materials.md](plans/m3-slices-materials.md), [plans/m3-slices-content.md](plans/m3-slices-content.md), [plans/m3-slices-rendering.md](plans/m3-slices-rendering.md) (its results in [plans/m3-results-rendering.md](plans/m3-results-rendering.md), [plans/m3-results-materials.md](plans/m3-results-materials.md) and [plans/m3-results-foliage.md](plans/m3-results-foliage.md)) and [plans/m3-slices-forest.md](plans/m3-slices-forest.md) (its results in [plans/m3-results-forest.md](plans/m3-results-forest.md), [plans/m3-results-light.md](plans/m3-results-light.md) and [plans/m3-results-sample.md](plans/m3-results-sample.md)): each M3 slice in detail, with what it must research first.
- [plans/nature-foundation.md](plans/nature-foundation.md): the plan for the nature foundation phase between M3 and M4 (pre-pass, TAA, determinism boundary, budget, generated leaves and bark, grass, tree growth, terrain, shadows, clouds), its exit criterion and session table; its lanes, start order, shared files, the maintainer's decisions and what it absorbs in [plans/nature-foundation-order.md](plans/nature-foundation-order.md).
- [plans/nature-results-core.md](plans/nature-results-core.md): what the nature foundation's rendering core sessions built and measured, N1a to N2b.
- [plans/nature-results-core-2.md](plans/nature-results-core-2.md): the rendering core sessions' results continued, from N2c on.
- [plans/nature-results-baseline.md](plans/nature-results-baseline.md): N4a's budget baseline: per-pass numbers at High 67% on the RTX 5090 and the laptop, the tripwires, start-up, and Low on the AMD integrated GPU.
- [plans/nature-results-content.md](plans/nature-results-content.md): what the nature foundation's content sessions (N3 and N5) built and measured.
- [plans/nature-results-progressive.md](plans/nature-results-progressive.md): what the nature foundation's progressive-content sessions (PC1, PC2) built and measured.
- [plans/nature-results-startup.md](plans/nature-results-startup.md): what the slices after PC2 built and measured to draw the first trees sooner after Play.
- [plans/nature-results-grass.md](plans/nature-results-grass.md): what the nature foundation's grass sessions (N6) built and measured.
- [plans/nature-results-trees.md](plans/nature-results-trees.md): what the nature foundation's tree sessions (N7) built and measured.
- [plans/nature-results-shadows.md](plans/nature-results-shadows.md): what the nature foundation's shadow and light sessions (N9) built and measured.
- [plans/nature-results-sky.md](plans/nature-results-sky.md): what the nature foundation's cloud and sky sessions (N10) built and measured.
- [plans/nature-results-terrain.md](plans/nature-results-terrain.md): what the nature foundation's terrain look sessions (N8) built and measured.
- [plans/nature-foundation-sessions.md](plans/nature-foundation-sessions.md): how each session of the phase runs (the loop, conventions, the GPU, visual checkpoints and approval artefacts, ADR 0029's acceptance), its spikes and HDR checks in [plans/nature-foundation-sessions-spikes.md](plans/nature-foundation-sessions-spikes.md), with the session briefs in [plans/nature-foundation-sessions-core.md](plans/nature-foundation-sessions-core.md), [plans/nature-foundation-sessions-content.md](plans/nature-foundation-sessions-content.md), [plans/nature-foundation-sessions-grass.md](plans/nature-foundation-sessions-grass.md) and [plans/nature-foundation-sessions-world.md](plans/nature-foundation-sessions-world.md); what each part builds in [plans/nature-foundation-slices.md](plans/nature-foundation-slices.md); its risks in [plans/nature-foundation-risks.md](plans/nature-foundation-risks.md).
- [plans/worlds.md](plans/worlds.md): the plan for the Worlds phase between the Nature foundation and M4 (worlds generated during play: the Bake, Climate, rivers, Biomes and drawn water), its exit criterion, budgets and slice table; its lanes, laptop queue, decisions and issues in [plans/worlds-order.md](plans/worlds-order.md), its risks and descope order in [plans/worlds-risks.md](plans/worlds-risks.md).
- [plans/worlds-sessions-base.md](plans/worlds-sessions-base.md), [plans/worlds-sessions-runtime.md](plans/worlds-sessions-runtime.md) and [plans/worlds-sessions-bake.md](plans/worlds-sessions-bake.md): the session briefs of the Worlds phase's first half; [plans/worlds-slices-later.md](plans/worlds-slices-later.md) and [plans/worlds-slices-end.md](plans/worlds-slices-end.md): its second half, one paragraph a slice.
- [plans/worlds-results-water.md](plans/worlds-results-water.md): what the Worlds phase's water lane built and measured, from W1b on.
- [research/README.md](research/README.md): cited research behind the decisions, with one index per milestone or phase.
