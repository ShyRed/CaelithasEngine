# Particles

Status: designed, not built; P0 (the transparent pass) comes with M4's water, weather particles in the Weather look phase ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Rendering` (particles are client-only entities, [architecture.md](architecture.md))

GPU particles for weather and nature: rain, snow, fireflies, leaves, dust, plumes. The engine has none today and no transparent pass. Research: [particle-systems.md](../research/particle-systems.md) (numbers and sources in its `-sources.md`), [weather-rendering.md](../research/weather-rendering.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Owner | P0 with M4's water; the rest in the Weather look phase | Water, glass and particles all need the transparent pass |
| Ambient weather | Closed-form: position is a hash of Seed, camera cell and Universe Time; no state | No dead list, readback or bandwidth; replays look alike |
| Stateful pool | Only for leaves, dust and plumes | They collide or follow wind over time |
| Authoring | Fixed C# modules, no graph | Small, testable and AOT safe; a graph needs an editor and a compiler |
| Gameplay | No GPU readback into simulation; hazards are replicated events drawn per client | GPU floats differ by vendor ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) |
| Blending | No OIT at first: additive and premultiplied only | Rain, dust and fireflies need no order |
| Lighting | Sun and sky until the froxel grid exists | One sample per particle is cheap |
| TAA | Rain is drawn after the resolve | Thin fast streaks smear in TAA's history |
| Rain occlusion | A small top-down height map around the camera, shared with puddles | Works under roofs; screen depth does not |
| Vacuum | Plumes are ballistic, with no drag | `AtmosphereDesc.Density` is zero |
| Overflow | Drop the oldest for ambient particles, the newest for events | Events must start on time |

## Stages

Every system runs the same chain, in compute, per frame slot: **emit** (from a rule, a world sample or an event buffer), **simulate** (integrate, read wind and noise, collide, age, kill), **compact** (alive indices and the indirect draw arguments), **order** (only where blending needs it), **indirect draw** (billboards, stretched billboards, later ribbons and meshes) into the transparent pass, on the indirect path the cull already uses ([gpu-culling.md](gpu-culling.md)). Closed-form emitters skip emit, compact and the lists: the vertex shader derives the particle from its index.

- **Wind and weather** are shared Slang includes: particles read the wind map derived from `IAtmosphere.Wind` and the Weather Map, never a copy of a constant, so rain, grass and clouds agree ([foliage.md](foliage.md), [clouds-and-weather-look.md](clouds-and-weather-look.md)).
- **Precision:** positions are relative to an emitter or volume origin held in double and passed as hi and lo floats, as Instance Groups do. A Zone rebase moves only the origin.
- **Per-particle randomness** is a hash of (Seed, emitter id, particle index, generation), never a stateful generator and never the pool slot.
- **Soft edges** read the pre-pass depth; the transparent pass writes none, so Hi-Z reuse stays intact.

## Closed-form particles

Rain, snow and fireflies live in a camera-attached volume of hash-recycled cells. A cell's particles are a pure function of (Seed, cell, Universe Time), stretched along fall plus wind minus camera motion. Rate, kind and fall speed come from the weather sample: rain tops out near 9 m/s, snow about 1 m/s, scaled by air density and gravity on other bodies. Far rain is image-space layers (Tatarchuk's), which is also all that Low draws. Fireflies and pollen read biome and Calendar.

## The stateful pool

Leaves, dust and plumes use a dead list and an alive list, curl noise (divergence-free, so nothing piles into sinks), wind, and collision against the rain occlusion height map. A burst that does not fit in the pool follows the overflow rule above. Atomics make slot order nondeterministic; that is fine because randomness hashes a particle id.

## Gameplay boundary

The test is [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md): does anything the simulation reads, saves or sends depend on the particle? Rain, snow, mist, dust, spray, leaves, fireflies, splashes and ripples are Visual Output, on the GPU, client only. Hail and lava bombs that hurt are not particles: they are Gameplay Output, replicated events (kind, position, normal, Seed, Universe Time) that each client expands into its own look by hash. A GPU readback belongs to the frame thread and may feed audio or camera effects, never the simulation. Lightning is no particle either: a `LightningStrike` event drives a flash light, a bolt ribbon and sparks ([climate-and-weather.md](climate-and-weather.md)).

## Authoring

An emitter Recipe is a C# record of modules in a fixed order (spawn shape, forces, collide, colour curve, render mode) with typed parameters. A Generator maps it to a GPU parameter block and a permutation key, compiled from Slang through the shader pipeline and cached ([shader-pipeline.md](shader-pipeline.md)). Odd effects need a new module in code. A graph would emit Slang text too, which AOT allows, but it needs an editor and a compiler to maintain, so it waits for an Editor that wants one. A module change bumps the Look Revision; goldens are perceptual.

## Lighting, TAA and occlusion

- **Light:** sun and sky ambient per particle until the clustered lights and froxel fog exist; then particles read both (P5).
- **No OIT** at first. A sort or weighted blended OIT comes with the first smoke emitter (P6).
- **TAA:** particles write no depth and take the background's motion, so they would smear. Rain is drawn after the resolve; smoke may use a reactive mask later ([temporal-aa.md](temporal-aa.md)). The lens drops of rain are Ultra only.
- **Rain occlusion:** a 256² to 512² top-down height map around the camera, rebuilt when the camera moves a quarter of its extent. It stops rain under roofs, places splashes, and drives puddles and wetness ([clouds-and-weather-look.md](clouds-and-weather-look.md#wet-and-snowy-surfaces)).
- **Vacuum bodies:** plumes use `GravityField` only; no drag, no wind.

## Budgets

Inside the weather shares of each preset ([clouds-and-weather-look.md](clouds-and-weather-look.md#budgets)): other weather at most 0.7 ms on the laptop RTX 3070 at High; all weather at most 0.5 ms on the AMD integrated GPU at Low.

| Preset and machine | Particles | Notes |
| --- | --- | --- |
| High, laptop | 50k to 200k alive, ambient at most about 0.5 ms | Cap screen coverage; mist at half resolution |
| Low, integrated GPU | Image-space rain layers; at most a few thousand closed-form particles | No sort, no shadows |

Overdraw, not simulation, is the cost. To measure first: transparent overdraw at 1080p and 4K, and 100k alive particles on the laptop and the integrated GPU.

## Slice order

From the research's P0 to P7, adjusted for decisions 7, 17 and 20 of the planet plan:

| Slice | Content | Phase |
| --- | --- | --- |
| P0 | Transparent pass after opaque, depth read-only, additive and premultiplied blends, depth fade | M4, with water |
| P1 | Rain drawn after the TAA resolve | Weather look |
| P2 | Emitter Recipe, closed-form emitters, hash, camera volume, hi/lo origin; rain, snow, fireflies | Weather look |
| P3 | Top-down occlusion and height map, shared with puddles | Weather look |
| P4 | Stateful pool: lists, indirect draw, curl noise, wind, collision; leaves, dust, spray | Weather look |
| P5 | Sample the clustered lights and froxel fog | With the light grid, later |
| P6 | Sort or weighted blended OIT for smoke; half-resolution mist | When smoke appears |
| P7 | Ribbons, mesh particles, particle shadows; plumes for geysers and volcanoes | Later |

## Tests

Per [testing-and-ci.md](testing-and-ci.md): a property test that a closed-form cell yields the same particles for the same (Seed, cell, time) and recycles by hash; Gpu golden scenes for rain, snow and a pool burst (perceptual, after the resolve for rain); a pool test that overflow drops the oldest ambient and the newest event; an allocation-free frame. GPU times are logged, never asserted.

## Open questions

- Transparent overdraw cost at 4K, and the froxel volume's size, once measured.
- Whether smoke needs a per-system sort or weighted blended OIT.
- Whether hail ever hurts in a shipped game; the event path exists either way.
