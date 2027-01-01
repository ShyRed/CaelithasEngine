# Worlds: order, decisions and issues

Status: **proposed** · Lanes, the laptop queue, shared files, the maintainer's decisions and the issues of the [Worlds phase](worlds.md).

## Lanes

```mermaid
flowchart LR
    W0a --> W0b --> W2a --> W2b --> W2c --> W2d --> W2e --> W2f
    W1a --> W1b --> W1c --> W2f
    W1a --> W2c
    W2d --> W2g --> W8a
    W2e --> W2h --> W5e
    W2d --> W2i --> W2f
    W2b --> W3a --> W4b --> W5b --> W5c --> W5d --> W5e --> W5g --> W6a --> W6b --> W8b --> W9
    W2b --> W4a --> W4b
    W2b --> W5a --> W5b
    W1c --> W5b
    W2c --> W5b
    W2f --> W5c
    W5d --> W3b --> W3c --> W3d --> W9
    W2f --> W3b
    W7b --> W3c
    W5d --> W5f --> W5g
    W5c --> W7a --> W7b --> W7c --> W7d --> W8b
    W5f --> W7d
    W5e --> W5h --> W9
    W5g --> W8a --> W8b
    W7a --> W8a
    W6a --> W6c --> W8b
    W7c --> W6c
    W8b -.-> W8c
```

Arrows that others already imply are left out. Only W8c may be left out, as nothing waits for it.

- **Runtime lane:** W2a to W2i, first of all lanes behind the gate. It proves "any body, during play" with simple ground, before any effort goes into how the ground looks.
- **Water lane:** W1a → W1b → W1c. Independent of the Bake, so the sea is in the sample while the Bake has no picture yet.
- **Bake lane:** everything headless. After W2b, W2c, W3a, W4a and W5a don't depend on each other.
- **Critical path:** W0a, W0b, W2a to W2d, W2e or W2i, W2f, W5c, W5d, W5e, W5g, W6a, W6b or W6c, W8b, W9: 56 of the 132 nominal days [calc]. The Landforms (W3b to W3d) are not on it: no body changes that doesn't ask for them, so they can move. The Bake lane up to W5b has only 3 days of slack, so it is nearly critical too.

## Start order

1. **Beside N11,** which owns the laptop's GPU: W1a, and W2a's research. W0a and W0b as soon as N11 leaves gaps for their CPU timings.
2. **After N11:** W1b, then W1c on the laptop queue; W2a and W2b behind the gate.
3. **After W2b,** two or three at a time: W2c and W3a first, then W4a and W5a, then W2d and W4b, then W2e and W2i.
4. **Then:** W2f, so that random worlds can be tried from here on; W5b, W2g and W2h beside it.
5. **Then:** W5c. After it, full briefs for the second half are written.
6. **Then:** W5d, with `BodyScreen` (W2f) beside it; W5e and W5f together, W3b beside them; W5g. W7a and W7b beside them, then W3c and W3d. W5h's first two parts, the texture's repeat and stones, touch no file of W5e and start beside it; its heights follow W5e.
7. **Last:** W6a, W6b, W7c, W6c, W7d, W8a, W8b, W9. W8c if there is time.

## The laptop

One laptop RTX 3070 (115 W) does everything, so its hold is the bottleneck. The long holds, in order: W0a (B) → W0b (B) → W1b (M) → W1c (M) → W2b (B) → W2c (B, C) → W2d (B) → W2e (M) → W2f (M) → W2g (B) → W2h (M) → W5b (B, C) → W5c (B, C) → W3b (B) → W5e (B, C) → W5f (C) → W5h (B, C) → W7b (M) → W3c (B) → W3d (M) → W6a (M) → W7c (M) → W6b (C) → W6c (C) → W7d (M) → W8a (B) → W8b (M) → W9 (M) → W8c (M). Neighbours may swap. The stage slices W3a, W4a, W4b, W5a, W5d, W5g and W7a need a short hold each, for their stage time and, once W2f exists, its walk; these are collected (below). W1a, W2a and W2i need none.

A Bake at 256² and the full corpus are heavy jobs: neither runs beside another session's measured run. Sessions work at 64² and bake 256² at the end.

**The main machine** (with the RTX 5090) builds and tests, since 2026-12-25; before, it was off limits. A stage slice times its stage there in the Bench, with play's threads, and gives the number as that machine's. The laptop still decides whether a Bake is fast enough for play, as that is a question for the slower one: its timings wait for one collected visit, so a slice merges without its short hold.

**The laptop still owes:**

| Slice | What |
| --- | --- |
| W3a | The time of `body-plates` and `body-height` at 64² and 256² with play's threads (Bench, `BodyBake.Shape4` and `BodyBake.Threads4`) |
| W4a | The time of `body-climate` at 64² and 256² (same Bench) |
| W4b | The time of `body-rain` at 64² and 256² (same Bench) |
| W5a | The time of `body-drainage` at 64² and 256², with 70% sea and without (same Bench) |
| W5b | The time of `body-erosion` at 64² and 256² (same Bench), and of a whole Bake in the running game with 70% and with 2% sea: does the slowest kind of body keep to 5 s? |
| W2c | The GPU Frame at `orbit` and `coast` of `--body 47` against the home's own ground, and its Node counts |

## How sessions run

The loop, conventions, checkpoints and approval artefacts of [nature-foundation-sessions.md](nature-foundation-sessions.md) hold unchanged. What differs:

- **Plan critique for every Bake slice,** since all of it is Gameplay Output.
- **Maps before ground:** a Bake slice is judged on Preview's maps and Contact Sheets, and from W2c on also at `orbit`, on the home Seed and on Seeds nobody picked.
- **Always during play:** once W2f has landed, every slice that adds to the Bake reruns its walk with a body generated beside it, and reports the three waits and the slow Frames in the pull request. A slice that breaks one doesn't merge.
- **A stage's Version bumps once per slice** that changes it. Later stages are made again, as their keys include it, and their goldens change; the pull request lists them.
- **Results** go to `worlds-results-<area>.md`: `runtime`, `bake`, `water`, `ground`.
- **Approvals** use the stops of the phase: `coast` and `orbit` from W1b and W1c, `source`, `river` and `mouth` from W5f.

**Shared files, merged one at a time:** `ISurface.cs`: W1a, W7a. `TerrainSurface.cs` and `TerrainRecipe.cs`: W1a, W2c, W3b, W5e, W5g. `MapShape.cs` and `MapGround.cs`: W2c, W5e, W5h. The terrain streamer, selector and scheduler: W2d, W2e, W2h. `Core/Generation`: W2b, W2g, W8c. The region chain in `Procedural/Bodies`: W2d, W5c, W5d, W7a. `terrain.slang`: W1b, W1c, W2e, W5h, W6b, W7b, W7c. The water shader: W1b, W6a, W6b, W6c. `SurfaceGrass.cs`: W7b, W7c, W7d. `DawnWorld.cs` and `CameraStop.cs`: W1b, W1c, W2c, W2f, W5f, W8b. `BodyRecipe`: W2i, W3a, W4a, W4b, W5d, W5h, W7a, and `BodyScreen` with it. `planet-bake.md` and `planet-runtime.md`: every Bake slice, each its own section.

## Decisions of the maintainer

**Accepted by the maintainer on 2026-12-23,** as recommended:

| # | Question | Options | Decision |
| --- | --- | --- | --- |
| D1 | How long may a player wait for a new world? | (a) 1 s for a first shape, 5 s for the whole body seen from orbit, 15 s until one can land, and when it is tight, smooth play comes before a shorter wait; (b) other numbers; (c) short waits first, even if play stutters | (a). The spikes show whether the numbers can be met; they come back to the maintainer if not |
| D6 | May a world be made in detail only where someone goes? | (a) Yes: the whole body gets a coarse map with its large rivers fixed for good, and detail is made around the player; (b) no: the whole body in full detail before anyone lands, which means a longer wait and up to about 240 MB a body | (a). Its condition is met: the maintainer saw no edges in W0b's pictures on 2026-12-24 ([results](worlds-results-regions.md)). It is what makes hundreds of bodies possible |
| D7 | Which worlds must look good in this phase? | (a) Earthlike ones: temperate, ocean, dry and frozen. Other rocky bodies can be generated and walked on, but are plain rock; (b) craters for airless bodies as well, about two more slices [A]; (c) Earthlike temperate only | (a). It fits "do Earth properly first", and the rest stays open for later |

- **Bodies made to order** (required on the same day): a developer sets a world's parameters in code or in an in-game UI, and what they set wins ([body-recipes.md](../design/body-recipes.md)).
- **D2:** the game moves to the new world at the end of the phase. The old ground stays as a measuring run until M4 ends.
- **D3:** every Biome gets its own ground and density, with today's three tree species and plants. So "more than four ground layers" comes forward from M7.
- **D4:** rivers may be drawn wider than they are when seen from orbit, up to about one pixel, fading to true width on the way down. Judged on W0b's pictures and again in W6b.
- **D5:** opaque water is good enough for this phase; M4 adds transparency.
- **D8** (2026-12-26): every feature of a body is an optional building block of its Recipe, the sample shows each one, and nothing is made final early ([body-landforms.md](../design/body-landforms.md)). So volcanoes come after the river courses and craters after the ground layers, which widens D7 by craters. "Built here or not at all" is gone.
- **D9** (2026-12-27): the ground gets shapes finer than 150 m, rock walls where it is steep and boulders below them (W5h). The maintainer found the ground "still very soft", and generated land has indeed [practically nothing over 30 degrees](../research/fine-ground.md).

## Open design decisions

Not decided here, because each touches an ADR or a design doc:

- **O1, stages in the Generator contract** (W2b). [planet-bake.md](../design/planet-bake.md) calls the Bake "a stage of the terrain Generator", but the contract has no stages. A chain of Generators needs no ADR; changing the contract does.
- **O2, body Recipes and [ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md).** The design relies on its Format, but the ADR is only proposed. The phase saves no body. The first game that saves a place on a generated one needs it accepted, or a later Generator Version moves the ground under the save.
- **O3, Level Error with rivers** (W2h). One error per level was chosen so shared vertices morph alike. Settled: Nodes morph by their own ranges, and an edge between two that differ takes one ([terrain-detail.md](../design/terrain-detail.md#per-node-splits)).
- **O4, far rivers wider than their liquid** (W6b, after D4). `water.md` wants drawing and buoyancy to read one source. A widened river must stay past the distance at which anything can touch it, and the doc must say so.
- **O5, the tiers** (W0b, W2a). "A region is a pure function of the coarse map, and large rivers are fixed there" is [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md), accepted. It contradicts none: [ADR 0006](../adr/0006-pure-deterministic-generators.md), [0029](../adr/0029-exact-determinism-covers-gameplay-output.md) and [0031](../adr/0031-nothing-waits-for-a-whole-set.md) hold. It replaces the design's global 1024² Body Map. The glossary's term is Bake Region.

## Open issues that belong to a slice

Nothing was moved or edited. "Before" means the slice should not start measuring or testing without it.

| Issue | Slice | Why |
| --- | --- | --- |
| [#291](https://github.com/ShyRed/CaelithasEngine/issues/291) Boosted runs hold Surface Chunks back | Before W2b, in the Nature foundation | The same problem: long runs keep threads the Surface Chunks need |
| [#281](https://github.com/ShyRed/CaelithasEngine/issues/281) two flaky headless Rendering tests | Before W2c | One of them covers terrain streaming |
| [#199](https://github.com/ShyRed/CaelithasEngine/issues/199) Preview's blind spots | W3a, the missing pictures only | Maps are how the Bake is judged |
| [#204](https://github.com/ShyRed/CaelithasEngine/issues/204) terrain's pixel error under the Render Scale | W2h | It decides Node counts together with rivers |
| [#162](https://github.com/ShyRed/CaelithasEngine/issues/162) freeze goldens' material maps | Before W7b | Ground materials change there |
| [#315](https://github.com/ShyRed/CaelithasEngine/issues/315) slabs lie along the slope | Done before W7d, with #545 | One Version bump for both |
| [#545](https://github.com/ShyRed/CaelithasEngine/issues/545) Scatter as dense everywhere on a body | Done before W7d, with #315 | The home keeps its density |
| [#274](https://github.com/ShyRed/CaelithasEngine/issues/274) forest edge mantle | W7d, if time allows | Density by place |
| [#304](https://github.com/ShyRed/CaelithasEngine/issues/304) trees past 1 km | N11 first; what is left, W7d | Forests grow with Biomes |
| [#244](https://github.com/ShyRed/CaelithasEngine/issues/244) two launches differ | Before W8b, better before W1b | Every sheet compares launches |
| [#252](https://github.com/ShyRed/CaelithasEngine/issues/252) sheet tool misreads HDR stills | Before W1b, if HDR sheets are used | Sheets look a stop dark |
| [#225](https://github.com/ShyRed/CaelithasEngine/issues/225) split `docs/README.md` | Done: this phase's rows go in the [plans index](README.md) | This phase adds rows |
| [#221](https://github.com/ShyRed/CaelithasEngine/issues/221) deferred desktop runs | W0a, W9 | Collects this phase's desktop numbers |

## What would be created

For the maintainer to approve; none exists yet. The milestone "Worlds" is already there. One issue per slice is not needed. Follow-ups to file when the plan is accepted:

- M4: storm statistics as a Climate output; walkable lake ice; spray at waterfalls.
- M7: accept ADR 0028 before a game saves a place on a generated body.
- Backlog: reeds and new species per Biome; painted masks and hand-drawn river courses with the Editor (M8).
