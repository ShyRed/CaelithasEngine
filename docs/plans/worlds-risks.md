# Worlds: risk register

Status: **proposed** · The top risks of the [Worlds phase](worlds.md). Each has a signal, a mitigation and a point at which the slice stops and descopes instead of iterating. The orchestrator checks this table when a slice reports, and the maintainer decides every descope. Bars marked [A] are proposals.

| # | Risk | Signal | Mitigation | Kill or descope when |
| --- | --- | --- | --- | --- |
| 1 | **The Bake overruns.** Its 30 s target is the research's lean lower end; the one published program would take one to two hours at our size | W0's time per stage; W5b's in the engine | W0 gates the rest. Fewer, larger steps; erosion at 256² refined at 1024²; catchments in parallel. The home body is cooked, so no player waits for it | Over 5 min on the laptop with every lever: 512² for erosion with 1024² height, then noise-made height with drainage only. Both change the design, so the maintainer decides, at W0 or W5b and never later: a new size re-routes every river |
| 2 | **Rivers read at 10 m but not from orbit.** From 400 km a rendered pixel covers about 640 m [calc]. A river that wide drains about 0.9 million km² [calc] and is far too long for one picture; one that fits is about 90 m wide [calc, A] | W0's pictures, then `orbit` in W6b | Far rivers drawn by coverage from the network and widened to about one pixel (D4); the valley's own colour beside them | D4 is no, or W6b is rejected twice: the exit shows the river's valley and mouth at `orbit`, and the whole course on a descent clip |
| 3 | **The River Network costs too much per Surface Chunk.** The only published figure is four times a plain sample | W5d's Bench rows | An index per Node, so a chunk away from rivers pays one lookup; segments culled by reach | Over 25% [A] after tuning: larger smallest river (10 m to 30 m), then carving only from the Node level where the river spans two vertices |
| 4 | **Rivers refine the whole planet.** Level Error is one value per level, so a channel's depth would split Nodes everywhere | Node counts away from rivers in W5d | Per-Node splits with per-level morph ranges, which `terrain-detail.md` keeps open | Node counts over 10% up with both forms: channels count only from the levels that draw near the player |
| 5 | **Rivers and noise fight.** The map knows 10 km cells; the noise below them has hills that block a channel or leave water on a slope | Water above its banks along the test rivers in W5d | Noise fades near rivers; valleys widen with discharge; the bed is always below the level | Two rejections of W6a for that reason: a wider flat valley floor everywhere, with less detail near rivers |
| 6 | **Results differ between operating systems** or between runs, and saves and multiplayer break | A golden hash differs on Linux CI; a run differs with more threads | The rules every Bake brief inherits: restricted arithmetic, total orders, fixed step counts, integer areas; a hash at each stage, so the first bad stage is named; parallel parts only where order cannot matter | A stage stays unequal after two days: it runs on one thread. Shipping only the cooked map is no way out, since other bodies bake on players' machines |
| 7 | **Start-up gets slower.** The ground now needs a map of tens of MB before the first Node, and the forest waits for ground | `--measure 0:` in W8a against the bars, NativeAOT, cold and warm | The Pack entry; reading it while the menu shows; stages pause for the Authority; ADR 0031: only Gameplay Output may block | Terrain complete over 2.5 s warm, or first trees later than before by more than 0.2 s [A]: load only the height near the start first, the rest behind it |
| 8 | **The forest sample changes under the new ground:** tree line, start, all stops, and every number the Nature foundation measured | The rules tests in `CaelithasKingdoms.Tests`; stops that no longer show their subject | A Bake is opt-in per Recipe, and ground without one keeps today's layers and masks (W7b, W7d). The sample stays put until W8b; the old ground stays as a fixture run (D2); W5f settles the place early; one approval round for all stops | W8b is rejected twice: the new place ships as a second start, and the morning stays on the old ground until M4 |
| 9 | **Biomes look like paint:** hard borders, speckle, or bare ground where flora is missing | W7c's sheets and `orbit` | Borders blended and broken by noise; class by smooth Climate fields; today's species at other densities | Two rejections of W7c: four classes (forest, grassland, desert, snow and rock) and the rest merged into them |
| 10 | **Water costs or looks wrong while opaque** | W1b's sheets and its pass time | W1b comes early, before anything depends on it; depth colour from the known floor hides most of the missing transparency | Over 1.0 ms p95: glitter and foam at half rate. Look rejected twice: D5's option (b) |
| 11 | **One laptop:** holds queue up, and a Bake disturbs others' measurements | More than two slices waiting for a hold | Headless lane first; 64² and 256² while building; full Bakes at the end of a slice | The queue stalls for two days: the maintainer is asked for desktop time for CPU-only Bake timings |
| 12 | **CI slows down.** Bakes at full size on hosted runners | The PR tier over its 10 min; the nightly's length | 64² in the PR tier, 256² `Slow`; `Cook --check` compares keys only | 1024² goldens run weekly, or only on the laptop, named in the pull request |
| 13 | **The River Network fills memory,** the Pack and start-up: about 110 MB if every 10 m river is stored [calc] | W0's count of river cells; W5c's measured size | Meanders worked out, not stored; compact segments; a larger smallest river | Over the 100 MB bar at a 30 m smallest river: smaller rivers become dry valleys |

## Descope order

When time or cost runs out, cut in this order. Steps 1 to 5 leave a river from a mountain to the sea, seen from the ground and from orbit; step 6 changes the exit criterion.

1. **W3b, Stamps.** Decided when W5b lands, not later.
2. **W6c, waterfalls and frozen lakes.** The flags stay in the network.
3. **Riders in W7d,** such as #274's edge mantle.
4. **Endorheic basins:** every lake fills to its spill (part of W5e).
5. **Biomes to four classes** (W7c), then today's Scatter masks with density by class only (W7d).
6. **The orbit half of the exit:** the valley and mouth instead of the whole river (W6b).

Map size and erosion steps are not on this list: they are settled at the gate in W0 or W5b, since changing them moves every river. W8a is not on it either: without it, the start-up bars cannot hold.

Never cut: exact determinism, one source for ground, liquid and drawing, and the unbaked Recipes' unchanged output.
