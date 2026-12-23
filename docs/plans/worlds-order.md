# Worlds: order, decisions and issues

Status: **proposed** · Lanes, the laptop queue, shared files, the maintainer's decisions and the issues of the [Worlds phase](worlds.md).

## Lanes

```mermaid
flowchart LR
    W0 --> W2a --> W2b --> W3a --> W4b --> W5b --> W5c --> W5d --> W5e --> W6a --> W6b --> W8b --> W9
    W2b --> W4a --> W4b
    W2b --> W5a --> W5b
    W2b --> W2c --> W5d
    W1a --> W1b --> W1c --> W6b
    W1a --> W2c
    W1b --> W6a
    W5b --> W7a --> W7b --> W7c --> W8b
    W1c --> W7b
    W2c --> W7b
    W2c --> W8a --> W8b
    W5b --> W3b
```

W3b also needs W2c and W3a, and lands before W8b if it is built.

- **Water lane:** W1a → W1b → W1c. Independent of the Bake, so the sea is in the sample while the Bake has no picture yet.
- **Bake lane:** everything headless. After W2b, up to three run side by side: W3a, W4a and W5a (different folders, one new stage each), with W2c as a fourth when the water lane is idle.
- **Critical path:** W0, W2a, W2b, W3a, W4b, W5b, W5c, W5d, W5e, W6a, W6b, W8b, W9: about 44 of the 82 nominal days [calc].

## Start order

1. **Beside N11,** which owns the laptop's GPU: W1a and W2a's research, both without heavy runs. W0 as soon as N11 leaves a gap for its CPU timings.
2. **After N11:** W1b, then W1c on the laptop queue; W2a and W2b behind W0's gate.
3. **After W2b:** W3a, W4a and W5a together; W2c when W1a and W2b are in.
4. **Then:** W4b, W5b. Full briefs for the second half are written here.
5. **Then:** W5c → W5d → W5e in the Bake lane; W7a beside them, then W7b; W8a in any gap.
6. **Last:** W6a, W6b, W7c, W3b if it is still in, W8b, W9.

## The laptop

One laptop RTX 3070 (115 W) does everything, so its hold is the bottleneck. In order: W0 (B) → W1b (M) → W1c (M) → W2b (B) → W2c (B, C) → W5b (B) → W5d (B, C) → W7b (M) → W6a (M) → W6b (C) → W7c (M) → W3b (B) → W8a (M) → W8b (M) → W9 (M). Neighbours may swap. Slices marked – (W1a, W2a, W3a, W4a, W4b, W5a, W5c, W5e, W7a) only build and test there.

A Bake is itself a heavy job: a full one never runs beside another session's measured run. Sessions work at 64² or 256² and bake 1024² once, at the end.

**The desktop** stays off limits. The roadmap put W0 there; it runs on the laptop instead.

- **What a desktop number would still add:** whether the design's "under 30 s on the desktop" holds, and the ratio of the two CPUs. Both go to [#221](https://github.com/ShyRed/CaelithasEngine/issues/221).
- **What can't wait for it,** and is decided from W0's laptop numbers: map size, step count and solver, how stages split and pause, whether a stage needs parallel parts, and whether the phase goes on at all.
- **Why that is safe:** the home body is baked at cook time. A player first waits for a Bake at M9, when other bodies can be visited, and the 30 s target can be settled before then.

## How sessions run

The loop, conventions, checkpoints and approval artefacts of [nature-foundation-sessions.md](nature-foundation-sessions.md) hold unchanged. What differs:

- **Plan critique for every Bake slice,** since all of it is Gameplay Output.
- **Maps before ground:** a Bake slice is judged on Preview's maps and Contact Sheets, and from W2c on also at `orbit` through the run option for the baked body.
- **A stage's Version bumps once per slice** that changes it. Later stages' goldens change with it; the pull request lists them.
- **Results** go to `worlds-results-<area>.md`: `bake`, `water`, `ground`.
- **Approvals** use the stops of the phase: `coast` and `orbit` from W1b and W1c, `source`, `river` and `mouth` from W8b.

**Shared files, merged one at a time:** `ISurface.cs`: W1a, W7a. `TerrainSurface.cs` and `TerrainRecipe.cs`: W1a, W2c, W5d, W5e, W3b. `Core/Generation`: W2b, W8a. `terrain.slang`: W1b, W1c, W6b, W7b. The water shader: W1b, W6a, W6b. `SurfaceGrass.cs`: W7b, W7c. `DawnWorld.cs` and `CameraStop.cs`: W1b, W1c, W2c, W8b. `planet-bake.md`: every Bake slice, each its own section.

## Decisions for the maintainer

| # | Question | Options | Recommendation |
| --- | --- | --- | --- |
| D1 | How slow may a full Bake be on the laptop before we change course? | (a) 60 s is good and up to 5 min is acceptable, as the home body is baked when cooking; (b) hold to 30 s now | (a). Nobody waits for a Bake while playing before M9 |
| D2 | What happens to today's meadow and forest place when the sample gets its new world? | (a) The game moves at the end of the phase, and the old ground stays as a measuring run until M4 ends; (b) the game keeps the old place and the new world is a second start; (c) move and delete the old | (a). One world to play, and the Nature foundation's numbers stay comparable. All stops need your approval again |
| D3 | How finished must each Biome look? | (a) Every Biome gets its own ground and density, with only today's three tree species and plants; this pulls "more than four ground layers" from M7 into this phase; (b) only forest and grassland, everything else plain; (c) new plants per Biome as well | (a). (b) looks empty from orbit; (c) is a phase of its own |
| D4 | May rivers be drawn wider than they are when seen from orbit? | (a) Yes, up to about one pixel, fading to true width on the way down; (b) true width only, so most rivers vanish | (a), judged on W0's pictures and again in W6b |
| D5 | Is opaque water good enough for this phase? | (a) Yes: reflection, colour by depth, foam, but no view of the river bed until M4 adds transparency; (b) bring the transparent pass forward from M4, about one more slice [A] | (a). M4 needs that pass for boats and particles anyway |

## Open design decisions

Not decided here, because each touches an ADR or a design doc:

- **O1, stages in the Generator contract** (W2b). [planet-bake.md](../design/planet-bake.md) calls the Bake "a stage of the terrain Generator", but the contract has no stages. A chain of Generators needs no ADR; changing the contract does.
- **O2, body Recipes and [ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)** (W8a). The design relies on its Format, but the ADR is only proposed. The home body's Recipe ships with the game and is not saved, so the phase doesn't need it; the first saved body does.
- **O3, Level Error with rivers** (W5d). One error per level was chosen so shared vertices morph alike. Per-Node splits keep that and may become necessary; `terrain-detail.md` then changes.
- **O4, far rivers wider than their liquid** (W6b, after D4). `water.md` wants drawing and buoyancy to read one source. A widened river must stay past the distance at which anything can touch it, and the doc must say so.
- **O5, the far tier's use** (W2b). The glossary and [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md) expect a coarse tier to draw first. The phase builds the 256² size for tests and Preview but draws no unbaked body. That defers the rule to M9 and doesn't change it: if the Bake is missing at Play, the player waits for Gameplay Output, which the ADR allows.

## Open issues that belong to a slice

Nothing was moved or edited. "Before" means the slice should not start measuring or testing without it.

| Issue | Slice | Why |
| --- | --- | --- |
| [#291](https://github.com/ShyRed/CaelithasEngine/issues/291) Boosted runs hold Surface Chunks back | W2b | Bake stages are the longest runs the pool will hold |
| [#281](https://github.com/ShyRed/CaelithasEngine/issues/281) two flaky headless Rendering tests | Before W2c | One of them covers terrain streaming |
| [#199](https://github.com/ShyRed/CaelithasEngine/issues/199) Preview's blind spots | W3a, the missing pictures only | Maps are how the Bake is judged |
| [#204](https://github.com/ShyRed/CaelithasEngine/issues/204) terrain's pixel error under the Render Scale | W5d | It decides Node counts together with rivers |
| [#162](https://github.com/ShyRed/CaelithasEngine/issues/162) freeze goldens' material maps | Before W7b | Ground materials change there |
| [#315](https://github.com/ShyRed/CaelithasEngine/issues/315) slabs lie along the slope | W7c | Shares its Version bump |
| [#274](https://github.com/ShyRed/CaelithasEngine/issues/274) forest edge mantle | W7c, if time allows | Density by place |
| [#304](https://github.com/ShyRed/CaelithasEngine/issues/304) trees past 1 km | N11 first; what is left, W7c | Forests grow with Biomes |
| [#322](https://github.com/ShyRed/CaelithasEngine/issues/322) warm start in the NativeAOT build | Before W8a | Its "before" number |
| [#244](https://github.com/ShyRed/CaelithasEngine/issues/244) two launches differ | Before W8b, better before W1b | Every sheet compares launches |
| [#252](https://github.com/ShyRed/CaelithasEngine/issues/252) sheet tool misreads HDR stills | Before W1b, if HDR sheets are used | Sheets look a stop dark |
| [#225](https://github.com/ShyRed/CaelithasEngine/issues/225) split `docs/README.md` | Any time | This phase adds rows |
| [#221](https://github.com/ShyRed/CaelithasEngine/issues/221) deferred desktop runs | W0, W9 | Collects this phase's desktop numbers |

## What would be created

For the maintainer to approve; none exists yet. The milestone "Worlds" is already there. One issue per slice is not needed. Follow-ups to file when the plan is accepted:

- M9: draw a body before its Bake is done, with the first-visit loading state and the 30 s target.
- M4: storm statistics as a Climate output; walkable lake ice; spray at waterfalls.
- Backlog: the Moon's craters with their Reference Set; river deltas; reeds and new species per Biome; painted masks and river splines with the Editor (M8).
