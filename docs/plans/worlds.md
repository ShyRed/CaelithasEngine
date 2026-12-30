# Worlds: the phase between the Nature foundation and M4

Status: **proposed**, W0a, W0b, W1a, W1b, W1c, W3a, W4a, W4b, W5a and W5b done · The executable plan of the phase in the [roadmap](../design/roadmap.md#worlds). Design: [planet-runtime.md](../design/planet-runtime.md) and [body-recipes.md](../design/body-recipes.md) (the two principles), [planet-bake.md](../design/planet-bake.md), [climate-and-weather.md](../design/climate-and-weather.md), [water.md](../design/water.md). Research: [index-worlds.md](../research/index-worlds.md). [A] marks proposals and estimates, [calc] computed numbers; none is measured.

## Goal

**The engine makes a world from a Recipe while the game runs:** plates raise its mountains, Climate waters them, drainage cuts its valleys, and rivers run through Biomes to a sea that is drawn. Any Seed gives a world in seconds and without a stutter: Earthlike bodies with all of this, other rocky ones with plain ground. Cooking one before the game ships is an optional shortcut ([the principle](../design/planet-runtime.md#the-principle)).

**The developer decides what world it is.** A Seed is enough, and every parameter can be set, in code or in an optional Screen ([bodies made to order](../design/body-recipes.md)).

**What the player sees at the end:**

- **At home:** the morning starts in a meadow beside a forest, with a river nearby. Upstream it leads into mountains with bare rock and snow; downstream it meets the sea. From orbit the same river, coast, deserts and forests are there.
- **Elsewhere:** the player picks a world by a Seed, takes a random one, or sets how hot, wet and mountainous it is, and keeps walking. Moments later it can be seen from orbit and walked on. Coming back takes no time.

## Where the code stands

Checked on 2026-12-23:

- **No liquid existed** before W1a. `ISurface` had `Radius`, `Bounds`, `LevelError`, `Estimate`, `Build` and `Sample`, and sea level was the convention "height below 0", which the shaders still use. Nothing draws water.
- **Nothing reads `Estimate`.** From orbit, the terrain's own coarse Nodes draw the body.
- **A Generator is one call.** It runs on one thread and can be cancelled but not paused or split.
- **A Surface never changes** once made. Nothing swaps coarse ground for fine.
- **Ground layers are fixed rules** of height and slope in `terrain.slang`, with a CPU copy in `SurfaceGrass`. Scatter masks know height and slope only.
- **The sample has one body and one start,** and its forest and camera stops depend on that ground. `Cook` knows no Recipes.

## Exit criterion

Five parts, all on a laptop RTX 3070 (115 W). None uses a cooked body.

### 1. A world nobody picked, made during play

While the player walks the home body's river bank, a Scripted Run asks for a body that no Pack or cache holds. The commit's hash picks the Seeds: its first five Earthlike bodies, for which every stage runs, and its first other rocky body. All six must pass, with play's thread count, never the menu's boost:

- **Waits:** it is seen and can be landed on within the [three bars](../design/planet-runtime.md#what-a-player-waits-for): first shape 1 s, coarse map 5 s, landing 15 s [A].
- **No stutter:** no slow Frame coincides with Bake activity, p95 Frame interval stays within the spread of the same walk without a Bake, and there are 0 catch-up Ticks.
- **No jump:** no swap from coarse to fine moves an outline by more than 2 pixels [A] on the descent from orbit to the ground, and the maintainer approves the clip.
- **Second visit:** no stage runs, and landing takes at most 1 s [A].

### 2. Any world

The [Seed corpus](../design/planet-runtime.md#every-seed-works) passes: 1,000 Seeds at the 64² size and 50 at 256² with sampled regions [A], over the whole range of Recipe parameters, corners and pairs of corners included. With 200 bodies requested in turn, memory and cache stay inside their budgets.

### 3. Worlds made to order

Three bodies, each made during play from its parameters, within the waits and smoothness of part 1: a **hot dry desert** without any liquid, a **100% ocean**, and a **fully frozen** body.

- **They are what was asked:** the desert has the mean temperature asked and no liquid anywhere; the ocean has no dry cell; the frozen one is below freezing in every month everywhere.
- **They look like it:** the maintainer approves each near and at `orbit`: the desert in W7c, the ocean in W6a, the frozen one in W6c.
- **They can be stood on,** [ocean and ice included](../design/body-recipes.md#standing-on-a-body-without-land).
- **Both ways work:** each is made once by code and once through `BodyScreen`, with equal hashes, and is removed again without a restart.

### 4. Home looks right and stays in budget

One river of the home body, the **exit river**, picked by W5f:

- **Look:** the maintainer approves, at High, 67% to 1080p output, the stops `source`, `river`, `mouth` and `orbit`, and the Nature foundation's four stops at their new places.
- **The river is real:** a headless test follows it through the public `SampleLiquid` seam from at least 1,500 m above the sea to the sea, over at least 300 km, with a level that never rises downstream. Source and mouth lie at most 400 km apart, so both fit the `orbit` picture, about 460 km high from 400 km up at a 60° field of view [calc].
- **GPU cost** at p95: a walk along the river stays within the World share of 11.5 ms without its water passes, or N11's accepted number if that is higher. The water passes cost at most 1.0 ms [A], from the part of the Frame the [budget](../research/visual-foundation-budget.md) keeps for M4 to M7.
- **Start-up,** NativeAOT build: with the home body in the Asset Cache, the bars of [progressive-content.md](../design/progressive-content.md#how-it-is-measured) hold. On the very first start its Bake begins in the menu; if Play is pressed at once, ground to stand on is there within 15 s [A], and the forest's bars count from then.

### 5. Every building block can be seen

Each [kind of Landform](../design/body-landforms.md) this phase builds is a row in `BodyScreen` and stands on an example body the player can pick: at least a **volcanic world** and a **cratered moon**. A body that asks for none has the same hashes as before the kind existed.

## Scope

In: the Bake in tiers, made at runtime, paused, cancelled, cached and evicted; plates, Climate, drainage, River Network, lakes, Biomes; volcanoes, old ranges and craters as [optional building blocks](../design/body-landforms.md); rock, ledges and stones on steep ground; the liquid layer; opaque water; ground, Scatter and grass by Biome; bodies added, changed and removed during play, in code or in `BodyScreen`; the sample's home on new ground; cooking a body, last and optional. Which bodies: [planet-runtime.md](../design/planet-runtime.md#which-bodies).

**Not in this phase:**

| Left out | Where | Why |
| --- | --- | --- |
| Flying between bodies, a body growing from a dot in the sky, travel between stars, the limb and haze from space | M9 | Galaxy travel. This phase cuts to the new body's orbit |
| See-through water, underwater, reflections beyond the sky's, waves boats feel | M4 | They need the transparent pass, or something that floats |
| Collision from the Surface, walkable ice, friction per Surface Class, storm statistics | M4 | Their first readers come there |
| Landform queries, footstep sounds, Bake Debug Views | M6 to M8 | Same |
| Dunes, canyons, ice caps and other Landforms; gas and lava worlds | [After the phase](../design/body-landforms.md#the-kinds) | Each needs a Reference Set |
| Painted masks, river courses drawn by hand, the full Recipe editor | M8 | They need the Editor. `BodyScreen` [stops before that](../design/body-recipes.md#in-the-game-bodyscreen) |
| Currents, tides, new species per Biome | Later | Deferred in the design |

## Budgets

Waits, memory and cache are in [planet-runtime.md](../design/planet-runtime.md#many-bodies). For building:

| What | Bar | Source |
| --- | --- | --- |
| One Bake Region on one thread, all stages | 6 s: erosion 4 s, River Network with its index 1 s, lakes and Surface Classes 0.5 s, spare 0.5 s | [A]. The coarse map's 5 s and this leave 4 s for Surface Chunks |
| Between two points where a stage can pause | 0.5 s | [A]; a pause that comes later would hold a thread the Surface Chunks need |
| Threads all Bakes may hold in play | 4 of the 10 | [A]; W0a: 3.10 s at worst and smooth while the rest of the pool is idle; 4.90 s and not smooth while it is busy |
| A Surface Chunk with a river in it, and without | At most 2 and 1.25 times one with hills of noise; at 80 km 2.5 and 2 | Proposed, [measured](worlds-results-river-ground.md#cost); 25% and 5% were guesses from before |

## The slices

One slice is one session and one pull request, run by the loop of [nature-foundation-sessions.md](nature-foundation-sessions.md) with the changes in [worlds-order.md](worlds-order.md#how-sessions-run). **Laptop:** M measures under a hold; C takes the GPU briefly for captures; B needs a hold for CPU timings; – needs none. **Look:** Ref needs a Reference Set, OK the maintainer's approval. Days are nominal [A].

| # | Slice | Package | Days | Depends on | Laptop | Look |
| --- | --- | --- | --- | --- | --- | --- |
| W0a | Spike: what a Bake costs with play's threads (**done**, [results](worlds-results-bake.md)) | `spikes/` | 2 | – | B | – |
| W0b | Spike: can a region be baked alone (**done**, [results](worlds-results-regions.md)). **W0a and W0b gate every slice from W2a on** | `spikes/` | 4 | W0a | B | OK |
| W1a | The liquid seam: `ISurface.SampleLiquid`, `LiquidKind`, sea level (**done**) | Universe, Procedural | 2 | – | – | – |
| W1b | The sea, drawn | Rendering, sample | 4 | W1a | M | Ref, OK |
| W1c | The home body from orbit | Rendering, sample | 3 | W1b | M | Ref, OK |
| W2a | The Body Map and its tiers | Procedural | 4 | W0b | – | – |
| W2b | The Bake on the Generation pool, during play | Core, Procedural | 4 | W2a | B | – |
| W2c | Ground from the coarse map | Procedural, sample | 4 | W1a, W2b | B, C | – |
| W2d | Fine ground, region by region | Procedural, Universe | 3 | W2c | B | – |
| W2e | Fine ground replaces coarse, drawn | Rendering, sample | 3 | W2d | M | – |
| W2i | Bodies made to order: `BodyRecipe`, add and remove | Procedural, Rendering | 3 | W2d | – | – |
| W2f | Another world during play, and `BodyScreen` | UI, sample | 4 | W1c, W2e, W2i | M | OK |
| W2g | Many bodies: budgets, eviction, server | Core, Procedural | 3 | W2d | B | – |
| W2h | Per-Node splits, so a river refines only its own Nodes | Universe, Rendering | 3 | W2e | M | – |
| W3a | Plates (**done**, [results](worlds-results-plates.md)) | Procedural | 4 | W2b | B | Ref, OK |
| W4a | Climate: a body's air and sea, temperature, seasons (**done**, [results](worlds-results-climate.md)) | Procedural | 4 | W2b | B | – |
| W4b | Climate: wind and rain (**done**, [results](worlds-results-rain.md)) | Procedural | 3 | W3a, W4a | B | – |
| W5a | Drainage: routing and lakes (**done**, [results](worlds-results-drainage.md)) | Procedural | 4 | W2b | B | – |
| W5b | Erosion of the whole body, coarse (**done**, [results](worlds-results-erosion.md)) | Procedural | 4 | W1c, W2c, W3a, W4b, W5a | B, C | Ref, OK |
| W5c | Erosion of a region, fine (**done**, [results](worlds-results-region-erosion.md)) | Procedural | 4 | W2f, W5b | B, C | OK |
| W5d | The River Network (**done**, [results](worlds-results-rivers.md)) | Procedural | 4 | W5c | B | Ref |
| W3b | Stamps: volcanoes, island chains, old ranges | Procedural, UI, sample | 4 | W2f, W5d | B | Ref, OK |
| W5e | `RiverField`: rivers carve the ground (built, results: [large rivers](worlds-results-river-ground.md), [small ones](worlds-results-small-rivers.md)) | Procedural | 4 | W2h, W5d | B, C | – |
| W5f | Places: the exit river, and a landing place on any body (landing **done**, [design](../design/lookouts.md)) | Procedural, sample | 3 | W2f, W5d | C | OK |
| W5g | Lakes and endorheic basins in the liquid layer | Procedural | 3 | W5e, W5f | B | – |
| W5h | Rocky ground: detail from 2 km down to a grain, rock walls, stones | Procedural, Rendering, sample | 5 | W5e | B, C | Ref, OK |
| W6a | Rivers and lakes, drawn | Rendering, sample | 4 | W1b, W5g | M | Ref, OK |
| W6b | Rivers from orbit | Rendering | 3 | W1c, W6a | C | OK |
| W7a | Biomes and Surface Classes (part 1, the table and its stage, **done**, [design](../design/body-surface-classes.md)) | Universe, Procedural | 3 | W5c | B | – |
| W7b | Ground layers by Surface Class | Rendering, Procedural | 3 | W7a | M | – |
| W3c | Craters | Procedural, UI, sample | 4 | W3b, W7b | B | Ref, OK |
| W3d | The look of airless ground | Rendering, Procedural | 3 | W3c | M | Ref, OK |
| W7c | The ground of each Biome | Rendering, Procedural | 4 | W1c, W7b | M | Ref, OK |
| W6c | Ice, then waterfalls, drawn | Rendering | 3 | W6a, W7c | C | Ref, OK |
| W7d | Scatter and grass by Biome | Procedural, sample | 4 | W5f, W7c | M | OK |
| W8a | Any Seed: the full corpus | Procedural | 3 | W2g, W5g, W7a | B | – |
| W8b | The sample moves to its new home | Sample | 3 | W6b, W6c, W7d, W8a | M | OK |
| W8c | Optional: cook a body into a Pack | Cook, Core | 3 | W8b | M | – |
| W9 | The exit run | Docs, sample | 3 | all but W8c | M | OK |

39 slices, about 135 nominal days; without W8c, which may be left out, 38 and about 132 [calc]. The Nature foundation's table has about 110.

All generation is headless. No slice adds a package.

## Where the rest is

- Briefs, first half: [spikes and sea](worlds-sessions-base.md) (W0, W1), [runtime](worlds-sessions-runtime.md) (W2), [the Bake's stages](worlds-sessions-bake.md) (W3 to W5c). Second half, one paragraph each: [W5d to W7d, W3c and W3d](worlds-slices-later.md) and [W8 and W9](worlds-slices-end.md).
- Order, laptop queue, decisions, issues: [worlds-order.md](worlds-order.md). Risks and the descope order: [worlds-risks.md](worlds-risks.md).
