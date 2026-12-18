# Particle systems: GPU particles for weather and nature, their link to physics, and what the renderer needs first

Date: 2026-12-18. For the climate and weather design: how shipped engines build GPU particles, which weather and nature effects need them, which particles are Gameplay Output, how to author effects in a code-first AOT engine, and what must exist first. The engine has no particle system and no milestone names one ([visual-foundation-features.md](visual-foundation-features.md)). Per-system tables, physical numbers and cost reports: [particle-systems-sources.md](particle-systems-sources.md).

Tags: [V] read at the source this session, [S] a secondary source or search summary, [M] memory, re-verify, [calc] computed here, [A] our analysis.

## 1. How shipped GPU particle systems are built

- **AMD compute particles** (Thomas, GDC 2014) [V]: emit, simulate, sort and render in compute. A Dead List of free slots, a Sort List of alive ones, bitonic sort, indirect draw, collision against the depth buffer, a heightfield, voxels or primitives. A tiled renderer bins particles per screen tile as Forward+ bins lights. On an R9 290X at 1080p, simulation took 0.39 ms; frame time fell from 4.86 to 3.15 ms, and from 25.0 to 5.1 ms under heavy overdraw. The particle count is not given.
- **Niagara** [V]: modules in emitters in systems, spawn and update per group; Simulation Stages are a GPU feature for grid-like work. Depth collision misses off-screen and hidden geometry; scalability uses Effect Types with per-platform caps and significance [S].
- **The Last of Us Part II** (SIGGRAPH 2020) [V]: compute jobs spawn, update, kill and write **events** into buffers other systems read: a water stream hits geometry by depth and writes a splash hint that a splash system spawns from.
- **Doom Eternal** [V]: simulation as a command buffer run per thread; depth-collision systems after the depth pre-pass, the rest early on async compute; particle lighting in two 2048² atlases; heat haze at quarter resolution.
- **Frostbite 2015** voxelises particles into its extinction volume [V]; **Wronski 2014** applies froxel fog in the forward shader, so particles get fog for one lookup [V].
- **Destiny** (2017) and **Ghost of Tsushima** (2021, about 100k GPU particles, wind as vector plus noise plus "vorticles") author effects in an expression language compiled to shader code [S].
- **Tatarchuk 2006 rain** [V]: falling rain as a full-screen composite of layers; particles only for drips and splashes (10 to 15 thousand and 5 to 8 thousand).

### Stage pattern that every system shares [A]

1. **Spawn** from a rule (rate, burst, a world sample, or an event buffer another system wrote).
2. **Update** in compute: integrate, read fields (wind, noise, SDF, depth), collide, age, kill.
3. **Compact** alive indices and write the indirect draw arguments.
4. **Order** only where blending needs it (per system, per tile, or not at all).
5. **Draw**: billboards, stretched billboards, ribbons or instanced meshes, lit from a shared light structure, into a transparent pass.

### Solutions to the common problems

| Problem | Options | Note |
| --- | --- | --- |
| Blending order | Per-system or per-tile bitonic sort [V]; weighted blended OIT [S]; additive or premultiplied "add" blends need no order | Rain, dust and fireflies are near-additive; smoke and mist need order |
| Overdraw | Half or quarter resolution with depth-aware upsample; tile accumulation; fitted polygons [V, cited by Thomas] | Doom Eternal's haze is quarter res [V] |
| Soft edges | Depth fade in the pixel shader [V] | Needs the pre-pass depth readable |
| Turbulence | Curl noise is divergence-free, so particles do not pile into sinks [S] | |
| Lighting | Light grid or froxels per particle; baked per-system atlases [V] | One sample per particle is the cheap option [A] |
| Shadows | Voxelise into the extinction volume [V] | Big smoke and mist only, never rain |

## 2. Weather and nature uses

Fall speeds set the shapes: rain tops out near 9 m/s, snow about 1 m/s, an 8 cm hailstone about 48 m/s [S]; Enceladus plume grains leave at 80 to 200 m/s [S]; saltating sand stays under about 0.5 m [S].

| Effect | Representation | Reads |
| --- | --- | --- |
| Rain | Streaks in a camera-attached volume of hash-recycled cells, stretched along fall plus wind minus camera motion; far rain as Tatarchuk's image-space layers [V]; splashes from a top-down height texture | Wind, precipitation rate, fall speed, rain occlusion map |
| Rain occlusion | A small top-down depth map around the camera, as Remember Me rendered for splashes and proposed for drops [V]; rebuilt when the camera crosses a cell. Screen-depth collision fails under roofs [S] | Terrain and Instances |
| Snow, hail, sleet | Same volume, slower with turbulence (snow) or heavy fall (hail); hail is Gameplay Output only if it hurts | Wind, temperature |
| Dust devils, sand drift | A low band spawned where wind passes a threshold on dry material; a vortex gives the shape | Wind, `MaterialId`, moisture |
| Spray, waterfall mist | Spawn from `ISurface.Liquid` extents and the wave function (steep crests, flow-map drops); mist at quarter res | Wave parameters, flow maps |
| Ash, lava bombs | Ash: buoyant, curl-noise plume lit by froxels. Bombs: ballistic, visual unless they damage | `GravityField`, wind |
| Geysers, plumes | Ballistic grains; on an airless body drag and wind are zero, so only `GravityField` | `GravityField`, `AtmosphereDesc.Density` |
| Lightning | Not particles: a flash light, a ribbon bolt, sparks at the strike | Weather function |
| Leaves, pollen, fireflies | Sparse cards or additive points in a camera volume, driven by wind or curl noise | Wind, biome, Calendar |

### How effects reach the wind, weather and terrain [A]

- **Wind:** one `Wind(position, time)` in a shared Slang include, the one grass and trees use ([foliage.md](../design/foliage.md)). Particles call it, never copy a constant, or they disagree with the grass.
- **Weather:** precipitation rate, type and temperature are pure functions of Seed, position and Universe Time, read at spawn and update. The ambient case needs no CPU buffer.
- **Terrain:** a top-down height texture around the camera (works under roofs, also gives splash placement); or the depth pre-pass (in view only); or the body map sampled in a shader. The first is the one that works at any scale.
- **True scale:** positions relative to an emitter or volume origin held in double and passed as hi and lo floats, as Instance Groups do ([gpu-culling.md](../design/gpu-culling.md)). A Zone rebase moves only that origin.

## 3. Gameplay Output against Visual Output

The test from [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md): does anything the simulation reads, saves or sends depend on this particle? If yes, it is Gameplay Output, in the ECS and Jolt on the owner thread. If no, it is Visual Output and may live only on the GPU.

| Particle | Class | Where it runs |
| --- | --- | --- |
| Rain, snow, mist, dust, spray, leaves, fireflies, ash look; splashes, ripples, wetness | Visual | GPU, client only |
| Projectiles, debris that blocks or can be stood on, lava bombs or hail that hurt | Gameplay | ECS plus Jolt on the Authority, replicated; a visual trail rides on them |
| Impact sparks, blood, muzzle effects | Visual | GPU, spawned from a replicated event |
| Anything an AI or sound reads (spreading fire, footstep dust) | Gameplay data, visual look | Data in ECS; look on the GPU |

[architecture.md](../design/architecture.md) already lists particles among client-only entities [V repo]. The split is **event up, look down** [A]: gameplay emits a small replicated event (kind, position, normal, Seed, Universe Time) and each client's GPU expands it by per-particle hash, so replays look alike. Naughty Dog's event buffers are visual to visual only [V]; no primary talk found on GPU particles feeding rigid-body simulation [A].

**Readback** [A]: asynchronous readback lands frames late, and a synchronous one can stall [S]. GPU float results differ by vendor, so a readback cannot be Gameplay Output under ADR 0029. A readback buffer belongs to the frame thread, so it may feed audio or camera effects, never simulation.

## 4. Authoring

| Choice | For | Against |
| --- | --- | --- |
| Fixed module list (spawn shapes, forces, collide, colour curve, render mode) in a C# record, compiled to a few Slang permutations | Small, testable, AOT safe | Odd effects need new modules in code |
| Node graph or expression language to Slang text, as Destiny and Ghost [S] | Artist freedom | An editor and a compiler to maintain |
| Hand-written compute per effect | Total control | No sharing, no scalability data |

NativeAOT forbids run-time IL emit, not shader text. [shader-pipeline.md](../design/shader-pipeline.md) compiles Slang at run time in every build, on worker threads, with SPIR-V cached in the Asset Cache [V repo]. The publish carries Slang's native compiler ([ADR 0009](../adr/0009-aot-and-trimming-first.md)) [V repo]. So a module list or graph that emits Slang source is allowed. There is no precompiled-SPIR-V shipping path today. Generated text must be deterministic, because the cache key is its content [A].

Recommended shape [A]: an **emitter Recipe** is a C# record of modules in a fixed order with typed parameters. A Generator maps it to a GPU parameter block and a permutation key. Per-particle randomness is a hash of (Seed, emitter id, particle index, generation), never a stateful RNG. Emitters that read only the Weather function can be **closed-form**: position at time t from the hash, with no state. That is cheapest for rain and fireflies and needs no dead list. Keep stateful simulation for collision, wind-driven leaves and plumes. A module change bumps the Look Revision (ADR 0029); golden tests are perceptual.

## 5. Budgets

No published ms per million particles on a laptop RTX 3070 or an integrated GPU was found. The evidence says overdraw, not simulation, is the cost (Thomas [V]; a Niagara swarm test [S]). Proposal [A], to measure, inside the weather share in [weather-rendering.md](weather-rendering.md#10-what-this-means-for-caelithasengine-a):

| Preset and machine | Particles | Notes |
| --- | --- | --- |
| High, laptop RTX 3070 | 50k to 200k alive, ambient weather at most about 0.5 ms | Cap screen coverage; mist at half res |
| Low, AMD iGPU (about 0.56 TFLOPS, [nature-calibration.md](nature-calibration.md)) | Image-space rain layers; at most a few thousand closed-form particles | No sort, no shadows |

## 6. Gotchas

- **TAA and thin streaks.** Our TAA reprojects with the depth pre-pass's motion; its only reactive path is the Anime hull's lines ([temporal-aa.md](../design/temporal-aa.md)) [V repo]. Particles that write no depth take the background's motion and smear. Options: draw after the resolve, a reactive mask, or particle motion in a separate target [A]. FSR 3.1 takes reactive and transparency masks for this [M].
- **Soft particles** read the pre-pass depth; a particle pass that writes depth would break culling's Hi-Z reuse [A].
- **Overdraw is the real cost** [V].
- **Unsorted indirect draw flickers** (VFX Graph) [S].
- **Depth collision misses roofs, off-screen and thin walls** [S]; rain under an overhang needs an overhead map.
- **Atomics make slot order nondeterministic.** Fine for visuals if randomness hashes a per-particle id, not the slot [A].
- **Pool overflow drops particles silently** (VFX Graph) [S]. Choose: drop newest or oldest.
- **Float precision at body scale.** At 6,000 km from the origin a float steps 0.5 m [calc], so particles need the hi/lo rule.
- **Non-divergence-free noise** piles particles into sinks [S].

## 7. What this means for CaelithasEngine [A]

Against the four-layer hypothesis: layer 4 ("local visual-only effects, never feeds gameplay") is right as a default but too absolute. Damaging hazards (hail, lava bombs, ash fall) and footstep dust that AI or sound reads cross it. The rule is **event up, look down**: a particle can be the look of a gameplay event, but the event is data. Most ambient weather needs no simulation: closed-form emitters keyed on (Seed, Universe Time, camera cell) cost no state, readback or bandwidth, which fits [universe.md](../design/universe.md).

### Prerequisites and a proposed ordering

| Slice | Content | Why first |
| --- | --- | --- |
| P0 | A transparent pass after opaque, depth read-only, pre-pass depth readable; additive and premultiplied blends; depth fade | No transparent pass exists; water, glass and particles need it ([visual-foundation-features.md](visual-foundation-features.md)) |
| P1 | TAA handling for transparents: after the resolve or a reactive mask | Without it rain smears |
| P2 | Emitter Recipe, closed-form emitters, per-particle hash, camera volume, hi/lo origin; rain, snow, fireflies | Cheapest; golden-image tests |
| P3 | Top-down occlusion and height map around the camera | Rain under roofs; shared with puddles and wetness |
| P4 | Stateful pool: dead list, alive list, indirect draw, curl noise, wind, depth or height collision; leaves, dust, spray | Needs P0 to P3 |
| P5 | Particles sample the clustered light lists and froxel fog | [rendering.md](../design/rendering.md) plans clustered forward with froxel light lists in compute; not built. Design it once for lights, fog and particles |
| P6 | Sort for the few smoke emitters, or weighted blended OIT; half-res mist | When smoke appears |
| P7 | Ribbons, mesh particles, particle shadows | Later |

Measure first: transparent overdraw at 1080p and 4K, a froxel volume at Wronski's size, and 100k alive particles on the laptop and the iGPU. Fit with existing seams: `particles update` runs in compute before the Views pass, or after the pre-pass for depth collision, as Doom Eternal orders them [V]. Wind and weather are shared Slang includes. Draws use the indirect path the cull already uses ([gpu-culling.md](../design/gpu-culling.md)). Scalability is an Effect-Type-style table keyed to the Quality presets.

## 8. Open questions for the maintainer

1. **Which milestone owns particles?** With M4's water and transparency; with climate and weather; its own slice before M6. Recommend P0 with water, P2 and P3 with weather.
2. **Fixed modules or a graph?** Recommend fixed modules now; a graph only if the Editor grows one, since graph codegen is the costly part.
3. **Closed-form first?** Recommend yes for ambient weather; a stateful pool only for leaves, dust and plumes.
4. **Gameplay boundary.** Do hail, lava bombs and ash ever hurt? If yes, ECS and Jolt entities with a visual trail. Recommend no in the first version, event-driven when a game asks.
5. **OIT.** Per-system sort, weighted blended OIT, voxel OIT, or none at first. Recommend none: additive and premultiplied only until smoke needs order.
6. **TAA and transparents.** After the resolve (sharp, no history) or a reactive mask (history, softer). Recommend after the resolve for rain, a mask for smoke.
7. **Particles and the light grid.** Build clustered lights, fog and particle lighting together, or light particles by sun and sky first. Recommend sun and sky first, the grid in P5.
8. **Low tier.** Image-space rain layers and a few thousand closed-form particles on the iGPU? Recommend yes; the layers' cost does not grow with rain strength [A].
9. **Vacuum bodies.** Plumes ballistic with no drag, reading only `GravityField`? Recommend yes; it follows from `AtmosphereDesc.Density` being zero.
10. **Readback rule.** Forbid particle readback for gameplay? Recommend yes; allow audio and camera consumers only.
11. **Rain occlusion.** Top-down height map (works under roofs, one small pass) or depth only (free, wrong under roofs). Recommend the map, shared with puddles.
12. **Pool overflow.** Recommend drop oldest for ambient, newest for events that must start on time.

## 9. Not verified

Ghost of Tsushima's and Destiny 2017's slides (search summaries only); Insomniac and Guerrilla particle talks (none found); opacity shadow maps; FSR 3.1's masks; any ms per million particles on mid-range or integrated GPUs.
