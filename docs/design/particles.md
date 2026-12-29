# Particles

Status: designed for weather and nature, not built; its Recipe, closed form and first half of P0 are being built as [Effects](effects.md), weather particles come in the Weather look phase ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Rendering` (particles are client-only entities, [architecture.md](architecture.md))

GPU particles for weather and nature: rain, snow, fireflies, leaves, dust, plumes. They are parts of an [Effect](effects.md), which decides how a Recipe looks, how a particle moves and how fewer are drawn; this doc keeps what weather adds. Research: [particle-systems.md](../research/particle-systems.md) (numbers and sources in its `-sources.md`), [weather-rendering.md](../research/weather-rendering.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Owner | The pass and the Recipe with Effects; refraction's copy of the picture with M4's water; the rest in the Weather look phase | Fire came first and needs no refraction |
| Ambient weather | Closed-form: position is a hash of Seed, camera cell and Universe Time; no state | No dead list, readback or bandwidth; replays look alike |
| Stateful pool | Only for what must hit real things, such as leaves that settle on a roof | Wind over time needs no state: an Effect's memory holds it ([effects.md](effects.md#the-memory)) |
| Authoring | Fixed C# modules, no graph | Small, testable and AOT safe; a graph needs an editor and a compiler |
| Gameplay | No GPU readback into simulation; hazards are replicated events drawn per client | GPU floats differ by vendor ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) |
| Blending | No OIT at first: additive and premultiplied only | Rain, dust and fireflies need no order |
| Lighting | As every [Effect](effects.md#drawing): sun, sky, local lights and mist, once a particle | One sample per particle is cheap |
| TAA | Rain is drawn after the resolve | Thin fast streaks smear in TAA's history |
| Rain occlusion | A small top-down height map around the camera, shared with puddles | Works under roofs; screen depth does not |
| Vacuum | Plumes are ballistic, with no drag | `AtmosphereDesc.Density` is zero |
| Overflow | Drop the oldest for ambient particles, the newest for events | Events must start on time |

## Stages

Every system runs the same chain, in compute, per frame slot: **emit** (from a rule, a world sample or an event buffer), **simulate** (integrate, read wind and noise, collide, age, kill), **compact** (alive indices and the indirect draw arguments), **order** (only where blending needs it), **indirect draw** (billboards, stretched billboards, later ribbons and meshes) into the transparent pass, on the indirect path the cull already uses ([gpu-culling.md](gpu-culling.md)). Closed-form parts skip emit, compact and the lists: a compute shader derives the particle from its index.

- **Wind and weather** are shared Slang includes: particles read the wind map derived from `IAtmosphere.Wind` and the Weather Map, never a copy of a constant, so rain, grass and clouds agree ([foliage.md](foliage.md), [clouds-and-weather-look.md](clouds-and-weather-look.md)).
- **Precision:** positions are relative to an emitter or volume origin held in double and passed as hi and lo floats, as Instance Groups do. A Zone rebase moves only the origin.
- **Per-particle randomness** is a hash of (Seed, Effect Part, particle number), never a stateful generator and never the pool slot.
- **Soft edges** read the pre-pass depth; the transparent pass writes none, so Hi-Z reuse stays intact.

## Closed-form particles

Rain, snow and fireflies live in a camera-attached volume of hash-recycled cells. A cell's particles are a pure function of (Seed, cell, Universe Time), stretched along fall plus wind minus camera motion. Rate, kind and fall speed come from the weather sample: rain tops out near 9 m/s, snow about 1 m/s, scaled by air density and gravity on other bodies. Far rain is image-space layers (Tatarchuk's), which is also all that Low draws. Fireflies and pollen read biome and Calendar.

## The stateful pool

What must hit real things, such as leaves that settle, uses a dead list and an alive list, curl noise (divergence-free, so nothing piles into sinks), wind, and collision against the rain occlusion height map. A burst that does not fit in the pool follows the overflow rule above. Atomics make slot order nondeterministic; that is fine because randomness hashes a particle id.

## Gameplay boundary

The test is [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md): does anything the simulation reads, saves or sends depend on the particle? Rain, snow, mist, dust, spray, leaves, fireflies, splashes and ripples are Visual Output, on the GPU, client only. Hail and lava bombs that hurt are not particles: they are Gameplay Output, replicated events (kind, position, normal, Seed, Universe Time) that each client expands into its own look by hash. A GPU readback belongs to the frame thread and may feed audio or camera effects, never the simulation. Lightning is no particle either: a `LightningStrike` event drives a flash light, a bolt ribbon and sparks ([climate-and-weather.md](climate-and-weather.md)).

## Authoring

An Effect Recipe is a C# record of parts with fixed, typed fields ([effects.md](effects.md)), one GPU record a part. Odd effects need a new field or picture in code. A graph would emit Slang text too, which AOT allows, but it needs an editor and a compiler to maintain, so it waits for an Editor that wants one. A module change bumps the Look Revision; goldens are perceptual.

## Lighting, TAA and occlusion

- **Light, order and TAA** as every Effect has them ([effects.md](effects.md#drawing)). Rain is drawn after the resolve. The lens drops of rain are Ultra only.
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
| P0 | Transparent pass after opaque, depth read-only, one premultiplied blend for what glows and what covers, depth fade | With [Effects](effects.md). The copy of the picture for refraction and the order of water and Effects: M4, with water |
| P1 | Rain drawn after the TAA resolve | Weather look |
| P2 | Effect Recipe, closed form, hash | With Effects |
| P2b | Births around the camera; rain, snow, fireflies | Weather look |
| P3 | Top-down occlusion and height map, shared with puddles | Weather look |
| P4 | Stateful pool: lists, indirect draw, collision; leaves that settle | Weather look |
| P5 | Sample the local lights' grid and the mist | With Effects |
| P6 | Sort or weighted blended OIT for smoke; half-resolution mist | When smoke appears |
| P7 | Ribbons, mesh particles, particle shadows; plumes for geysers and volcanoes | Later |

## Tests

Per [testing-and-ci.md](testing-and-ci.md): a property test that a closed-form cell yields the same particles for the same (Seed, cell, time) and recycles by hash; Gpu golden scenes for rain, snow and a pool burst (perceptual, after the resolve for rain); a pool test that overflow drops the oldest ambient and the newest event; an allocation-free frame. GPU times are logged, never asserted.

## Open questions

- Transparent overdraw cost at 4K, and the froxel volume's size, once measured.
- Whether smoke needs a per-system sort or weighted blended OIT.
- Whether hail ever hurts in a shipped game; the event path exists either way.
