# Plans

The plan, slices, session briefs and results of each milestone and phase, in build order. The [roadmap](../design/roadmap.md) says which comes when. Part of the [docs index](../README.md): add a new plan, slice or results doc here.

## M0

- [m0-foundations.md](m0-foundations.md): the plan for milestone M0, its exit criterion and the slice table.
- [m0-slices.md](m0-slices.md) and [m0-slices-tick-loop-and-tools.md](m0-slices-tick-loop-and-tools.md): each M0 slice in detail, with what it measured.

## M1

- [m1-first-light.md](m1-first-light.md): the plan for milestone M1, its exit criterion and the slice table, and what research changed.
- [m1-slices.md](m1-slices.md), [m1-slices-rendering-and-ui.md](m1-slices-rendering-and-ui.md), [m1-slices-ui-kit.md](m1-slices-ui-kit.md) and [m1-slices-ui-and-sample.md](m1-slices-ui-and-sample.md): each M1 slice in detail, with what it must research first.

## M2

- [m2-a-world-to-stand-on.md](m2-a-world-to-stand-on.md): the plan for milestone M2, its exit criterion and the slice table, and what research changed.
- [m2-slices.md](m2-slices.md), [m2-slices-universe.md](m2-slices-universe.md), [m2-slices-assets.md](m2-slices-assets.md), [m2-slices-import.md](m2-slices-import.md), [m2-slices-rendering.md](m2-slices-rendering.md) and [m2-slices-sky.md](m2-slices-sky.md): each M2 slice in detail, with what it must research first.

## M3

- [m3-procedural-core.md](m3-procedural-core.md): the plan for milestone M3, its exit criterion and the slice table, and what research changed.
- [m3-slices.md](m3-slices.md), [m3-slices-building-blocks.md](m3-slices-building-blocks.md), [m3-slices-materials.md](m3-slices-materials.md), [m3-slices-content.md](m3-slices-content.md), [m3-slices-rendering.md](m3-slices-rendering.md) (its results in [m3-results-rendering.md](m3-results-rendering.md), [m3-results-materials.md](m3-results-materials.md) and [m3-results-foliage.md](m3-results-foliage.md)) and [m3-slices-forest.md](m3-slices-forest.md) (its results in [m3-results-forest.md](m3-results-forest.md), [m3-results-light.md](m3-results-light.md) and [m3-results-sample.md](m3-results-sample.md)): each M3 slice in detail, with what it must research first.

## Nature foundation

- [nature-foundation.md](nature-foundation.md): the plan for the nature foundation phase between M3 and M4 (pre-pass, TAA, determinism boundary, budget, generated leaves and bark, grass, tree growth, terrain, shadows, clouds), its exit criterion and session table; its lanes, start order, shared files, the maintainer's decisions and what it absorbs in [nature-foundation-order.md](nature-foundation-order.md).
- [nature-results-core.md](nature-results-core.md): what the nature foundation's rendering core sessions built and measured, N1a to N2b.
- [nature-results-core-2.md](nature-results-core-2.md): the rendering core sessions' results continued, from N2c on.
- [nature-results-baseline.md](nature-results-baseline.md): N4a's budget baseline: per-pass numbers at High 67% on the RTX 5090 and the laptop, the tripwires, start-up, and Low on the AMD integrated GPU.
- [nature-results-igpu.md](nature-results-igpu.md): Low on the AMD integrated GPU against 30 fps: every Camera Stop, each lever's saving, and what bounds it.
- [nature-results-igpu-final.md](nature-results-igpu-final.md): the final run of Low on that GPU against 33.3 ms p95: every place, the tightest one round by round, and a start inside the forest; and the same places a week later, with fires, people and a horse.
- [nature-results-igpu-slices.md](nature-results-igpu-slices.md): what the slices for Low on that GPU saved: the half terrain grid, the cheaper shadows and the cheaper trees.
- [nature-results-igpu-savings.md](nature-results-igpu-savings.md): what came after them for Low there: TAA by blocks, the terrain's vertex loads, bloom, still and cached near shadows, foliage placed once an instance, and what is left in the forest.
- [nature-results-content.md](nature-results-content.md): what the nature foundation's content sessions (N3 and N5) built and measured.
- [nature-results-progressive.md](nature-results-progressive.md): what the nature foundation's progressive-content sessions (PC1, PC2) built and measured.
- [nature-results-startup.md](nature-results-startup.md): what the slices after PC2 built and measured to draw the first trees sooner after Play.
- [nature-results-settled.md](nature-results-settled.md): why a cold start takes as long as it does to settle, and what changed it.
- [nature-results-grass.md](nature-results-grass.md): what the nature foundation's grass sessions (N6) built and measured.
- [nature-results-trees.md](nature-results-trees.md): what the nature foundation's tree sessions (N7) built and measured.
- [nature-results-forest.md](nature-results-forest.md): the forest seen from the meadow: the spruces' tops, and the mantle that closes its edge.
- [nature-results-shadows.md](nature-results-shadows.md): what the nature foundation's shadow and light sessions (N9) built and measured.
- [nature-results-sky.md](nature-results-sky.md): what the nature foundation's cloud and sky sessions (N10) and the exposure's (#248) built and measured.
- [nature-results-terrain.md](nature-results-terrain.md): what the nature foundation's terrain look sessions (N8) built and measured.
- [nature-results-exit.md](nature-results-exit.md): the final run of High on the RTX 5090 against its 2.3 ms p95 tripwire, the look at the stops, and a trial's detail: what costs the most, the shadows in the forest, and Ultra.
- [nature-foundation-sessions.md](nature-foundation-sessions.md): how each session of the phase runs (the loop, conventions, the GPU, visual checkpoints and approval artefacts, ADR 0029's acceptance), its spikes and HDR checks in [nature-foundation-sessions-spikes.md](nature-foundation-sessions-spikes.md), with the session briefs in [nature-foundation-sessions-core.md](nature-foundation-sessions-core.md), [nature-foundation-sessions-content.md](nature-foundation-sessions-content.md), [nature-foundation-sessions-grass.md](nature-foundation-sessions-grass.md) and [nature-foundation-sessions-world.md](nature-foundation-sessions-world.md); what each part builds in [nature-foundation-slices.md](nature-foundation-slices.md); its risks in [nature-foundation-risks.md](nature-foundation-risks.md).

## Worlds

- [worlds.md](worlds.md): the plan for the Worlds phase between the Nature foundation and M4 (worlds generated during play: the Bake, Climate, rivers, Biomes and drawn water), its exit criterion, budgets and slice table; its lanes, laptop queue, decisions and issues in [worlds-order.md](worlds-order.md), its risks and descope order in [worlds-risks.md](worlds-risks.md).
- [worlds-sessions-base.md](worlds-sessions-base.md), [worlds-sessions-runtime.md](worlds-sessions-runtime.md) and [worlds-sessions-bake.md](worlds-sessions-bake.md): the session briefs of the Worlds phase's first half; [worlds-slices-later.md](worlds-slices-later.md) and [worlds-slices-end.md](worlds-slices-end.md): its second half, one paragraph a slice.
- [worlds-results-bake.md](worlds-results-bake.md): what the Worlds phase's Bake lane measured and built, from W0a on.
- [worlds-results-plates.md](worlds-results-plates.md): what W3a, continents and mountain belts from plates, measured against Earth, and its weak spots.
- [worlds-results-climate.md](worlds-results-climate.md): what W4a, air, sea, temperature and seasons, measured against Earth, and what generated bodies come to.
- [worlds-results-craters.md](worlds-results-craters.md): craters by the age of the ground: counts and slopes against the Moon's, the stated error, Nodes and time.
- [worlds-results-rain.md](worlds-results-rain.md): what W4b, wind and rain, measured against Earth, on other bodies, and its weak spots.
- [worlds-results-erosion.md](worlds-results-erosion.md): what W5b, the erosion of the whole body, measured: slopes, lakes, coasts, rivers against the grid, time.
- [worlds-results-region-erosion.md](worlds-results-region-erosion.md): what W5c, the erosion of a region, measured: slopes and peaks at 10 km cells, edges, what was tried, waits, and its weak spots.
- [worlds-results-lakes.md](worlds-results-lakes.md): what W5g, lakes and dry basins, built and measured: how full lakes are on nine bodies against Earth, what tests found of lakes in the ground, and why rivers ran uphill beside them.
- [worlds-results-lake-shores.md](worlds-results-lake-shores.md): how far lakes reach on finer ground, before and after on four planets, and what it costs.
- [worlds-results-many-bodies.md](worlds-results-many-bodies.md): what W2g built and measured: sizes of a body, memory and cache budgets.
- [worlds-results-rivers.md](worlds-results-rivers.md): what W5d, the River Network, built and measured, part by part.
- [worlds-results-river-banks.md](worlds-results-river-banks.md): how much rivers swell, narrow and split, before and after, against Earth and the Paraná.
- [worlds-results-rivers-sea.md](worlds-results-rivers-sea.md): where rivers meet the sea, before and after each of its rules.
- [worlds-results-river-ground.md](worlds-results-river-ground.md): what W5e, the ground that rivers carve, built and measured.
- [worlds-results-small-rivers.md](worlds-results-small-rivers.md): W5e's second part, small rivers and dry valleys.
- [worlds-results-drainage.md](worlds-results-drainage.md): what W5a, routing and lakes, measured, and its rivers' weak spots.
- [worlds-results-runtime.md](worlds-results-runtime.md): what the Worlds phase's runtime lane built and measured, from W2a on.
- [worlds-results-regions.md](worlds-results-regions.md): what W0b, fine ground region by region, measured, what it rejected and which limits it misses.
- [worlds-results-ground.md](worlds-results-ground.md): what the slices that shape and change the ground built and measured, from W2e on.
- [worlds-results-water.md](worlds-results-water.md): what the Worlds phase's water lane built and measured, from W1b on.
- [worlds-results-node-splits.md](worlds-results-node-splits.md): what W2h, per-Node splits, built and measured, in Nodes, processor time and GPU time.
- [worlds-results-orbit.md](worlds-results-orbit.md): what W1c, the home body from orbit, built and measured.
- [worlds-results-arrival.md](worlds-results-arrival.md): why reaching a forest with an empty cache dropped Frames, and what the quick Impostor gained and cost.
- [worlds-results-mountains.md](worlds-results-mountains.md): what W5h's heights built and measured: young mountains with walls, crests and ribs, against the Alps, what they cost and their weak spots.
- [worlds-results-stamps.md](worlds-results-stamps.md): what W3b built and measured: volcano chains, old ranges, steep volcanoes, archipelagos and pins of all, their heights through erosion, what they cost, and the proof that other bodies keep every bit.

## M4

- [m4-bodies-in-motion.md](m4-bodies-in-motion.md): the plan for milestone M4, whose first half runs beside the Worlds phase: first structures, Creatures, a person and a horse, then wind, boat and glider; its decisions, slices B1 to B10, spikes, budgets and risks.
- [m4-person.md](m4-person.md): the plan for M4's slice B8: the human Generator's first stage, clips and blending, a camera behind the player; its decisions, parts, budget and risks.
- [m4-people-clips.md](m4-people-clips.md): the plan for people who move by recorded or animated clips on the gait's clock: five pieces, decisions, tests.
- [m4-herd.md](m4-herd.md): the plan for M4's slice B6: a herd that grazes, keeps together and flees; the maintainer's decisions, its parts and budget.
- [m4-horse.md](m4-horse.md): the plan for M4's slice B9: a horse, how it moves, a Seat for saddle and bench, riding; decisions, pieces, budget and risks.
- [m4-swinging-chains.md](m4-swinging-chains.md): the plan for M4's slice B12: chains of bones that lag, fall and take the wind, for tails, hair, cloaks and banners; decisions, parts, cost and what it can't do.
- [m4-weather.md](m4-weather.md): the plan for M4's second half, slice B10: weather core, wind, who moves over to it and in which order, then waves, clear water, boat, glider and cart; pieces, decisions, tests and budget.
- [amd-safe-shaders.md](amd-safe-shaders.md): the plan for shaders that AMD's compiler can't break: one entry point per module, no null addresses, no pointers inside buffers, checks without a chip, ten steps and a careful first run; the compile-only proof, done, and its verdict in [amd-safe-shaders-proof.md](amd-safe-shaders-proof.md).
- [local-lights.md](local-lights.md): the plan for torch and campfire, the first part of M7's local lights, built beside M4: slices L1 to L5, budget and risks.
