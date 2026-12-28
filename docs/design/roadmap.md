# Roadmap

Status: M0, M1 and M2 done (a person still needs to run the HDR checklist on a real HDR panel, including M2's dawn scene); M3 done with an interim baseline ([M3 plan](../plans/m3-procedural-core.md)); the Nature foundation came next; now the Worlds phase runs, with M4's first half beside it ([plan](../plans/nature-foundation.md), [Worlds plan](../plans/worlds.md), proposed) · Update this file when a milestone starts, ends or changes scope.

The milestones below are in build order. Each starts with **spikes**: short throwaway experiments that answer a design doc's open question before code depends on the answer. Each ends with a **sample slice** in [CaelithasKingdoms](sample-game.md). Every milestone ships a preview NuGet release.

| # | Milestone | Spikes first | Delivers | Sample slice |
| --- | --- | --- | --- | --- |
| M0 | **Foundations** | ECS under NativeAOT (answered: Arch, [ADR 0005](../adr/0005-ecs.md)); BRUTAL packages publish NativeAOT on both OSes (answered: yes, [ADR 0009](../adr/0009-aot-and-trimming-first.md#m0-spike-result)) | Build, CI on Windows and Linux, `Core` host and features, job graph, ECS, settings, logging, `Testing`, architecture tests, Bench skeleton, analyzers `CE0002`/`CE0003` | A headless sample host that ticks and exits cleanly (done: [M0 plan](../plans/m0-foundations.md)) |
| M1 | **First light** | SDL3 ImGui platform backend ([ADR 0020](../adr/0020-sdl3-for-platform.md)); HDR swapchain on both OSes | `Platform` (windows, input devices), Actions, `Rendering` device and swapchain, render graph, Asset Cache and shader cache, GPU timings, own ImGui renderer, UI kit with Light and Dark Skins, Glyphs, BRUTAL splash and credits, screenshots and scripted runs | Main menu, fully usable with gamepad, mouse and keyboard, in SDR and HDR ([M1 plan](../plans/m1-first-light.md)) |
| M2 | **A world to stand on** | Precision budget at 1 AU and 100 kly; Jolt rebasing cost | Generator core (Seeds, Recipes, `DetMath`); `Universe`: positions, frames, Zones, Rails, Star System generation; Asset import (glTF 2.0, KTX2, PNG, Ogg), packs, `Cook` and streaming; terrain Surface with cube-sphere Detail Levels; Atmosphere; camera-relative rendering; star field from the Galaxy | Stand on the home body before dawn and watch the moon rise, then the sun ([M2 plan](../plans/m2-a-world-to-stand-on.md)) |
| M3 | **Procedural core** | Octahedral Impostor quality versus cost; GPU Scatter of 1M+ instances | `Procedural`: GPU noise with its parity probe, texture and material Generators, flora and rock Generators with Detail Levels, the Generation Scheduler, CPU and GPU Scatter; Impostor baking; GPU-driven culling and Hi-Z; PBR, POM and Shading Presets; sun shadows, sky ambient and bloom; `Preview` tool | Walk through a dense forest at 60+ fps on a mid-range GPU (done with an interim baseline on the RTX 5090 at 1080p, High, MSAA off: 5.1 to 5.2 ms GPU p95 in 60 s walks, 4.3 ms in 30 s ones, against a 2.5 ms bar; main thread 1.3 ms p95; Assets 5.4 s cold, 1.1 s warm; start-up hitches remain. [Results](../plans/m3-results-sample.md#exit-criterion), [M3 plan](../plans/m3-procedural-core.md)) |
| NF | **Nature foundation** | The leaf and bark comparison sheet; calibration on a laptop RTX 3070 (115 W) (mid-range) and an AMD integrated GPU (low-spec) | Thin G-buffer pre-pass and motion vectors; TAA with a Render Scale; an FSR 3.1 upscaler plug-in; the determinism boundary ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)); per-pass budget and named camera stops; generated leaves, twigs and bark; a grass system that bends under contacts; tree growth and species architecture; terrain far field; shadow caching and contact shadows; clouds | Walk from the meadow into the forest at High, 67% Render Scale to 1080p: the look approved at the camera stops, and the World share of 11.5 ms GPU p95 on a laptop RTX 3070 (115 W); Low at 720p and 30 fps on an AMD integrated GPU ([plan](../plans/nature-foundation.md)) |
| W | **Worlds** (designed, not built) | Two spikes on the laptop, with the threads play has: a coarse map of a whole body against 5 s, and whether fine ground can be made region by region ([planet-runtime.md](planet-runtime.md)) | Any body generated from its Recipe during play, cached and evicted: plates and Stamps, Climate, drainage and the River Network, Biomes; liquid for sea, rivers and lakes through `ISurface.SampleLiquid` | Pick any Seed, or order a desert, an ocean or a frozen world, while playing, and land on it; on the home body, a river from a mountain to the sea, seen from the ground and from orbit ([plan](../plans/worlds.md), proposed) |
| M4 | **Bodies in motion** (first half beside W) | A wall laid stone by stone; characters over the seams of Surface Chunks; moving and bending bodies on an integrated GPU | First half: first structures (a wall, a ruined tower), entities from Tick to Frame, `Physics` with a character on Zones, `Animation` with gaits, IK and skinning, Creatures, a person, a horse and Seats. Second half: the weather core and wind ([climate-and-weather.md](climate-and-weather.md)), Gameplay waves, particles' P0 with water, boat, cart, glider | Walk past a wall and a herd to a ruin and ride a horse; then ride to the river, take a boat, fly a glider ([plan](../plans/m4-bodies-in-motion.md)) |
| WL | **Weather look** (designed, not built; after M4) | The Weather Map's 512² faces at orbit; rain after the TAA resolve ([particles.md](particles.md)) | N10's clouds reading the Weather Map ([clouds-and-weather-look.md](clouds-and-weather-look.md)), rain and snow particles (P1 to P4), wet and snowy surfaces, lightning's flash and bolt | Walk through a storm front on the home body: clouds, rain and wet ground that match the forecast |
| M5 | **Together** | Replication bandwidth at 100 and 1,000 simulated players; RakNet unreliable channels | `Networking`: Sessions, loopback and RakNet Transports, Replication, Interest, prediction, interpolation, lag compensation; splitscreen and shared camera; Dedicated Server | Four-player splitscreen plus LAN guests; a Dedicated Server with bots |
| M6 | **Sound** | Concentus Opus under NativeAOT; OpenAL Soft HRTF; acoustics ray budget | `Audio`: Emitters, Playbacks, buses, Room Acoustics, Speech, music director, sound and music Generators, Voice Chat | Talk with a friend inside a cave and hear the echo |
| M7 | **Living world** | Navmesh on curved Surfaces (DotRecast or own) | `Gameplay`: pathfinding, behaviour, Dialogue, Stats, interaction, inventory, saves; houses to go into | A village with townsfolk to talk to, save and load |
| M8 | **Tools and AI** | ComfyUI workflow templates; structured output across local model servers | `Editor` with Debug Views, inspectors, Recipe editor, gizmos; `AI` with language model and ComfyUI clients; model kit | Open the Editor in a running co-op game and retexture a wall via ComfyUI |
| M9 | **The sky is real** | Gas giant shell rendering; voxel Surface as a plug-in proof | Galaxy travel, Sky Object to body transitions, gas and voxel Surface adapters, streaming during travel between bodies, `XR` | Fly the airship off-world to a star picked from the night sky; explore in VR |

## Nature foundation

A phase between M3 and M4, added when M3 closed (2026-12-17). M3's forest works but looks dated and misses its budget, and M4's bodies and Vehicles build on what it lacks: motion vectors, TAA and a pre-pass. So the phase builds that foundation first, then pushes the Generators toward a realistic meadow and forest, and measures look and cost as one pair.

- **Goal:** the reference look of a photoreal meadow and forest, from generated content, within a budget that leaves the rest of the Frame to M4 to M7.
- **Exit criterion:** the NF row's sample slice, in full in the [plan](../plans/nature-foundation.md#exit-criterion).
- **Progressive content** ([ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md), [design](progressive-content.md)): PC1 shares one Generation pool and pauses it while the Authority is behind, merged with risk 12's terrain-streaming session; PC2 makes the sample's forest arrive coarse first and nearest first. Both land before the Worlds phase.
- **Risks:** TAA smearing wind-blown leaves and dithered fades; grass cost; ADR 0029's migration of golden tests; the budget overrunning as look slices land; calibration skewed by the laptop's and integrated GPU's power limits; the FSR plug-in's native build on Linux and under NativeAOT. Each has a descope point in the [risk register](../plans/nature-foundation-risks.md).

## Worlds

**The principle:** the engine can generate any body from its Recipe while the game runs, and keeps it in the cache. Cooking one before the game ships is an optional shortcut for games with a few fixed bodies ([planet-runtime.md](planet-runtime.md)). And it forces no world on a game: every parameter can be set, in code or in an optional Screen ([body-recipes.md](body-recipes.md)).

A phase between the Nature foundation and M4, added with the planet design (2026-12-18). M4's rivers, boats and glider need a world with climate, drainage and water, and the terrain has none beyond a height function. Earthlike bodies come first; alien presets come later, each with its own Weather Kind and Reference Set.

- **Goal:** worlds with plates, Landforms, Climate, drainage, a River Network and Biomes, from any Seed, in seconds and without a stutter.
- **Spikes first:** they gate every later slice of the Bake ([planet-bake.md](planet-bake.md#bake-timing-and-tiers)).
- **Builds, in order:** generation during play with simple ground; plates; Climate; drainage and rivers; Biomes; the sample's new home. Cooking comes last and may be left out.
- **Then:** M4's second half adds the weather core and wind, the Gameplay wave sum and P0; the Weather look phase adds clouds from the Weather Map, rain and snow particles, and wetness ([climate-and-weather.md](climate-and-weather.md), [particles.md](particles.md)).
- **Plan:** [worlds.md](../plans/worlds.md), proposed. It puts the liquid seam and the drawn sea first, beside the spikes, since neither needs the Bake.
- **Risks:** a Bake too slow for play, or one that disturbs it; regions with visible edges; rivers that read well at 10 m but not from orbit; the River Network's cost per Surface Chunk ([risk register](../plans/worlds-risks.md)).

## Carried over

Work a milestone left for a later one, filed where it fits. Planning a milestone starts from its rows: each becomes part of a slice, or moves on with a reason. Delete a row once its work is done.

| For | Work | From |
| --- | --- | --- |
| M3 | **Done** (slice 21). Sky ambient: moonlight and skylight on the terrain and on meshes, so the ground is not black before sunrise. Then revisit auto exposure's metering band (75th to 95th percentile), which stands in for it ([exposure.md](exposure.md#not-done)) | M2 slices 17 to 20 |
| M3 | **Done** (slice 21). A test that measures aerial perspective on the terrain; today only the dawn goldens show it | M2 slice 19 |
| M3 | **Done** (slice 22). Bloom, glare around the sun, local exposure, and scotopic vision (colour loss and blue shift at night, slow dark adaptation) | M2 slice 19 |
| M4 | The sample's walking camera, with the character on spherical gravity: mouse look, settings for turn sensitivity and field of view, a critically damped follow of the ground's height | M2 slice 20 |
| M4 | The sample's Time Warp: an on-screen readout, hold-to-warp as a setting, Scripted Runs that set the rate directly | M2 slice 20 |
| M4 | Wind from the Atmosphere (`IAtmosphere.Wind`, feeding the GPU wind map that foliage reads), and gust fronts: part of M4's weather core, not the Nature foundation | M3 slice 17 |
| M4 | Anime's smoothed-normal hulls, for characters | M3 slice 15 |
| M4 | Motion vectors and normals from every skinned and Vehicle vertex path, as the Nature foundation's rule requires | Nature foundation |
| M4 | Water's transparency, refraction and SSR on the pre-pass, built on P0's transparent pass ([particles.md](particles.md)), with the boat's water ([water.md](water.md)) | Nature foundation |
| M4 | Characters, Mounts and Vehicles write their contacts into the grass interaction field's hook, so grass bends and is trampled under them | Nature foundation N6d |
| M4 | PC3: Tree Skeletons, colliders and rock hulls as their own Gameplay stage, so physics never waits for a mesh ([progressive-content.md](progressive-content.md)) | Progressive content (ADR 0031) |
| W | PC4: generated Pack entries for fixed Recipes (its first half is W8c) and a menu warm-up into the Asset Cache ([progressive-content.md](progressive-content.md)) | Progressive content (ADR 0031) |
| M5 | An exposure per View, for splitscreen | M2 slice 19 |
| M5 | Post Effects and the tone curve per View | M3 slice 15 |
| M5 | A Canopy map per View | M3 slice 21 |
| M5 | Universe Time owned by the Authority; the dawn sample advances it on the Frame thread for now | M2 slice 20 |
| M7 | Reflection probes and a GGX specular chain | M3 slices 14 and 21 |
| M7 | Probe GI for interiors and villages | Nature foundation research |
| M7 | Anime metals that read as metal | M3 slice 15 |
| M7 | Terrain weight-map layers, more than 4 layers, and materials per Node | M3 slice 16 |
| M7 | A normal target for Anime's edge pass, so creases at one depth show | M3 slice 15 |
| M7 | Building Generators bring large surfaces without a visible repeat: each building its own material Recipe, variation by brick or plank and by place, hex tiling only for what has no order ([texture-repeat.md](texture-repeat.md#large-surfaces)) | Worlds W5h |
| M7 | Clustered local lights and decals | M3 plan |
| M8 | A Debug View of the exposure histogram | M2 slice 19 |
| M9 | Sky Objects without an Atmosphere, the look of the moon's Surface (craters), planets in the sky, the moon's opposition surge, haze past 124 km | M2 slices 18 and 19 |
| M9 | The moon's glow and in-scatter in the sky | M3 slice 21 |
| Later | A rendering milestone: meshlets or a visibility buffer, virtual shadow maps, and optional hardware ray tracing, each when a measured budget needs it | M3 plan, Nature foundation research |
| Later | DLSS and XeSS as opt-in packages with their notices (FSR 3.1 is built in the Nature foundation) | Nature foundation |
| Later | Per-Node terrain error, measured after the Nature foundation's budget baseline; imported surfaces as an option for games | Nature foundation |
| Unowned | Measurement gaps: Impostor SSIM, ghosting, BC7 error and Anime on the engine's path; the GPU Scatter's CPU record and submit cost; shadow cascades 1 to 3, which CI never runs because lavapipe is clamped to one cascade | M3 slices 18 to 20 |
| NF | The HDR checklist on a real HDR panel: M1's screens, M2's dawn scene and M3's forest, by the maintainer on the laptop's DisplayHDR panel ([plan](../plans/nature-foundation-sessions-spikes.md#hdr-checks-on-the-laptop)) | M1, M2 slice 20 |

## Resources to study

Outside projects a milestone looks at alongside its own research, for ideas and comparison. Code or data taken from one keeps its licence notice and is recorded in Credits and Provenance.

| Milestone | Resource | Why |
| --- | --- | --- |
| M3 | [ProcThreeTree](https://github.com/SamG-Coder/ProcThreeTree) (TreeGen Studio; MIT, JavaScript on Three.js) | Procedural trees, bushes, grass tiles, fungi and rocks from Recipes and seeds, with editable PBR bark and leaf materials, mesh detail levels, impostors, collision capsules fitted to trunk and limbs, and skeletal or shader wind. A reference for the flora and rock Generators, their Detail Levels, Impostors and wind weights. |

## How work is done

- Each milestone is planned as **slices**: one pull request each, with a short plan written before coding. Each slice ends with tests passing, docs updated in the same pull request, and a note of what was measured.
- Spikes live in `spikes/<milestone>-<topic>/`, are never referenced by packages, and end with a one-paragraph result added to the design doc that asked the question. They are deleted once the answer is recorded.
- A slice that changes a decision updates its design doc or ADR in the same pull request.
- AI agents are welcome contributors. [AGENTS.md](../../AGENTS.md) covers how they work here, including which model and effort to use for which kind of task.
