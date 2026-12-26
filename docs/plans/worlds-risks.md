# Worlds: risk register

Status: **proposed** · The top risks of the [Worlds phase](worlds.md). Each has a signal, a mitigation and a point at which the slice stops and descopes instead of iterating. The orchestrator checks this table when a slice reports, and the maintainer decides every descope. Bars marked [A] are proposals. **"Cook it instead" is never a mitigation:** the engine must make any body while the game runs ([the principle](../design/planet-runtime.md#the-principle)).

| # | Risk | Signal | Mitigation | Kill or descope when |
| --- | --- | --- | --- | --- |
| 1 | **The coarse map is too slow for play.** W0a measured 3.10 s at worst on 4 threads beside an idle pool and 4.90 s beside a busy one, without the River Network, lakes, Biomes and Stamps ([results](worlds-results-bake.md)) | W0a at 1, 4 and 8 threads; W5b in the engine | Fewer, larger steps; start from the 64² result; catchments in parallel; the shape tier covers the first seconds; an early request | Over 5 s with every lever: the coarse map drops to 128² a face, then to fewer steps with less relief. Runtime generation stays |
| 2 | **Regions don't work:** edges show, lakes are cut, or one takes over 6 s. W0b: edges pass once neighbours are mixed, 1.87 s for a corner ([results](worlds-results-regions.md)) | W2e's walk across an edge; W5c | Neighbouring solves mixed over 16 rows; large rivers and lakes from the coarse map | At the gate: the design's two [fallbacks](../design/planet-runtime.md#can-a-region-be-baked-without-the-whole-fine-map). After W2e only the shape of regions may change |
| 3 | **The Bake disturbs play:** dropped Frames, catch-up Ticks, slow Surface Chunks | W2b's and W2f's runs with and without a Bake; then every Bake slice | A thread limit; pause points every 0.5 s; below-normal priority; no work on the Frame's thread but small swaps | Any slow Frame traced to the Bake after tuning: one thread less until it is gone. With fewer than four threads, only landing places inside one region keep the 15 s; smooth play wins over a short wait |
| 4 | **Coarse to fine jumps** | W2e's descent; W5c changes the difference between the tiers | A step that fades, and a change that runs out beside a missing neighbour ([#388](https://github.com/ShyRed/CaelithasEngine/issues/388)); desert peaks mended ([#386](https://github.com/ShyRed/CaelithasEngine/issues/386)); ask early; swap whole regions with a fade | Over 2 pixels [A] after tuning: fine erosion may change heights less, so fine ground stays nearer to coarse ground |
| 5 | **Some Seeds fail:** no land, one endless lake, a Bake that never ends, a flat start | The Seed corpus, from W2b on | Fixed step counts; checks with each stage; `Unmet` instead of a throw; plain ground as the last resort | A class of Recipes still fails at W8a: it becomes a named `Unmet` case with plain ground. Desert, ocean, frozen and temperate bodies may not go that way |
| 6 | **Many bodies fill memory or the cache:** up to 330 MB for a body baked everywhere, 3 GB of raw coarse maps for 200 bodies [calc] | W2g's measured sizes | Regions held only near players; shares with eviction; lossless compression; meanders worked out, not stored; a larger smallest river | Over budget: coarse maps of bodies nobody is near are dropped to their shape and made again |
| 7 | **Results differ between operating systems,** thread counts or orders of visit, and server and client disagree | A golden hash differs on Linux CI; W2d's order test | Restricted arithmetic, total orders, fixed step counts, integer areas; a hash at each stage names the first bad one | A stage stays unequal after two days: it runs on one thread |
| 8 | **Rivers read at 10 m but not from orbit.** A rendered pixel covers about 640 m from 400 km up; a river that fits the picture is about 90 m wide [calc, A] | `orbit` in W6b | Drawn by coverage and widened to about one pixel (D4, accepted); the valley's own colour | W6b is rejected twice: `orbit` shows valley and mouth, and a descent clip the whole course |
| 9 | **The River Network costs too much per Surface Chunk,** or refines the whole planet, since Level Error is one value per level | W2h's and W5e's Bench rows, and Node counts away from rivers | An index per region; W2h's per-Node splits with per-level morph ranges ([terrain-detail.md](../design/terrain-detail.md#next-step-per-node-splits)) | Over 25% [A] after tuning: smallest river 30 m, then carving only at Node levels that can show the river |
| 10 | **Rivers and noise fight:** hills in a channel, water above its banks | Three test rivers in W5e | Noise fades near rivers; the bed is always below the level | Two rejections of W6a for that: a wider flat valley floor |
| 11 | **Start-up gets slower,** as home is now generated on the first start | `--measure 0:` in W8b, NativeAOT, empty and filled cache | The Bake starts in the menu, boosted; home's landing regions first | Ground later than 15 s on a first start [A]: the menu shows how far the world is. A cooked home (W8c) helps this one game only |
| 12 | **The forest sample changes under the new ground** | The rules tests; stops that no longer show their subject | A Bake is opt-in per Recipe; ground without one keeps today's layers and masks; the old ground stays as a fixture run (D2) | W8b is rejected twice: the new home ships as one of the "Worlds", and the morning stays on the old ground until M4 |
| 13 | **Biomes look like paint** | W7c's sheets and `orbit` | Borders blended and broken by noise; today's species at other densities | Two rejections of W7c: four classes |
| 14 | **Opaque water looks wrong or costs too much** | W1b's sheets and pass time | It comes early, before anything depends on it | Over 1.0 ms p95: glitter and foam at half rate |
| 15 | **Made to order, but not as asked:** a pinned desert with a lake, or a Pin that breaks a later stage | The corpus's corners; exit part 3's counts | Each stage solves for a pinned value and measures it at the end; a stage left out has a stated stand-in | A pair of Pins can't be met together: the report names it as `Unmet`, never a silent change |
| 16 | **One laptop, and a slower CI** | More than two slices waiting for a hold; the PR tier over 10 min | Bakes at 64² while building and in the PR tier, 256² `Slow`; the full corpus in the nightly | The nightly grows by more than 15 min [A]: the corpus rotates, a tenth of its Seeds each night |

## Descope order

When time or cost runs out, cut in this order. After every step, any Seed still becomes a world during play.

1. **W8c, cooking.** Optional by principle, so it goes first.
2. **Craters, then volcanoes** (W3d, W3c, W3b). They move behind W9 and are never dropped ([rule 4](../design/body-landforms.md#the-rules)).
3. **Waterfalls** (part of W6c). The flags stay in the network. Ice stays: a frozen body needs it.
4. **Riders in W7d,** such as #274's edge mantle.
5. **Endorheic basins:** every lake fills to its spill (part of W5g).
6. **Biomes to four classes, desert and ice among them** (W7c), then today's Scatter masks with density by class only (W7d).
7. **The orbit half of the exit river:** valley and mouth instead of the whole river (W6b).
8. **`BodyScreen`'s finer parameters:** it keeps size, relief, ocean, temperature and rainfall; code has them all.
9. **The home's move** (W8b): new worlds are reached from the old morning.

**Never cut:** generation during play, worlds made to order by code, the three waits, smooth play while a Bake runs, the Seed corpus, exact determinism, one source for ground, liquid and drawing, and the unchanged output of Recipes without a Bake.

Map size, steps and the shape of regions are not on the list. They are settled at the gate, or in W5b and W5c at the latest, since changing them moves every river and every saved place.
