# Worlds: the phase between the Nature foundation and M4

Status: **proposed**, no session started · The executable plan of the phase in the [roadmap](../design/roadmap.md#worlds). Design: [planet-bake.md](../design/planet-bake.md), [climate-and-weather.md](../design/climate-and-weather.md), [water.md](../design/water.md). Research: [index-worlds.md](../research/index-worlds.md). Numbers marked [A] are proposals or estimates and [calc] are computed; none of those is measured.

## Goal

The home body becomes a world: plates raise its mountains, Climate waters them, drainage cuts its valleys, and rivers run through Biomes to a sea that is drawn. It comes from a Recipe, is pure and cached, and M4's boat, horse and glider build on it.

**What the player sees at the end:** the morning starts in a meadow beside a forest, as today, with a river nearby. Upstream it leads into mountains with bare rock and snow; downstream it widens and meets the sea. The ground changes with the Climate on the way. From orbit the same river, the same coast and the same deserts and forests are there, the river drawn wider than it is if D4 allows it.

## Where the code stands

Checked on 2026-12-23, because it decides the slices:

- **No liquid exists.** `ISurface` has `Radius`, `Bounds`, `LevelError`, `Estimate`, `Build` and `Sample`. Sea level is the convention "height below 0", and nothing draws water: the terrain shader only darkens the sea floor.
- **Nothing reads `Estimate`.** From orbit, the terrain's own coarse Nodes draw the body.
- **A Generator is one call.** It runs on one thread of the Generation pool and can be cancelled but not paused or split. A Bake of 30 s would hold a thread that long.
- **Generated content cannot be cooked.** `Cook` knows no Recipes; that is PC4 in the [roadmap](../design/roadmap.md#carried-over).
- **Ground layers are fixed rules** of height and slope in `terrain.slang`, four of them, with a CPU copy in `SurfaceGrass`. There is no `MaterialId`. Scatter masks know height and slope only.
- **The sample depends on its ground:** the start needs land between 40 m and the forest's tree line at 292 m, and every camera stop is measured from it.

## Exit criterion

One river of the home body, the **exit river**, meets both halves of one pair. W5f picks it by Seed and id in the River Network, and every later slice is judged on it.

- **Look:** the maintainer approves, on real-GPU sheets at High, 67% to 1080p output:
  - three new camera stops on that river, `source`, `river` and `mouth`, and one above it, `orbit`;
  - the four stops of the Nature foundation, at their new places;
  - a clip that descends from `orbit` to `mouth` without the coast or the river jumping.
- **The river is real:** a headless test follows it through the public `Liquid` seam, from a source at least 1,500 m above the sea to the sea, over at least 300 km, with a level that never rises downstream [A: W5f may move these numbers]. Source and mouth lie at most 400 km apart, so both fit the `orbit` picture, which is about 460 km high from 400 km up at a 60° field of view [calc].
- **Cost,** on a laptop RTX 3070 (115 W), at p95:
  - a 20 s walk along the river stays within the World share of 11.5 ms without its water passes, or within N11's accepted number if that is higher;
  - the water passes cost at most 1.0 ms [A], taken from the part of the Frame the [budget](../research/visual-foundation-budget.md) keeps for M4 to M7, where it counts water;
  - the start-up bars of [progressive-content.md](../design/progressive-content.md#how-it-is-measured) hold in the NativeAOT build, with the home body's Bake read from the Pack.
- **Bake:** its measured time per stage on the laptop is recorded and inside the gate W0 sets; its golden hashes are equal on Windows and Linux.

## Scope

In: the Bake with plates, Stamps if time allows, Climate, drainage, River Network, lakes and Biomes; the liquid layer; sea, lakes and rivers drawn as opaque water; ground, Scatter and grass by Biome; the home body in the Pack; the sample on its new ground.

**Not in this phase,** each with its place:

| Left out | Where | Why |
| --- | --- | --- |
| See-through water, refraction, screen-space reflection | M4 | They need the transparent pass P0; the roadmap already places them there |
| Waves boats feel, the FFT ocean, swell | M4 | Nothing floats yet; the sea gets scrolling normals |
| Storm statistics in the Climate maps, and the Storminess bias | M4, weather core | Only `Weather.At` reads them; unread output cannot be judged |
| Walkable lake ice, collision from the Surface, friction per Surface Class | M4 | No physics reads `ISurface` yet |
| Underwater fog and caustics, planar reflection on small lakes | M4 | With transparency. Until then the eye stays above the water |
| Footstep sounds per Surface Class; asking which Landform is at a place | M6, M7 | First readers: sound and behaviour |
| Bake layers as Debug Views in the game | M8 | They need the Editor; Preview draws every layer until then |
| Drawing a body whose Bake is not done, from the far tier or `Estimate` | M9 | The home body is cooked, and no other body can be visited before M9 |
| The first-visit loading state | M9 | Same |
| The Moon's craters and other alien presets | Later | One Earth done properly first ([planet-bake.md](../design/planet-bake.md#decisions-at-a-glance)) |
| The horizon's haze and limb from space | M9 | Already an M9 row; `orbit` looks down |
| Painted masks, river courses drawn by hand | M8 | They need the Editor. Pinned Landforms stay in, with W3b |
| Deltas, glacial valleys, ocean currents, monsoon, tides | Later | Deferred or open in the design |
| New tree species for new Biomes | Later | Each needs its own Reference Set and approval; Biomes reuse today's flora |

## Budgets

| What | Bar | Source |
| --- | --- | --- |
| Full Bake, 1024² a face, on the laptop | 60 s passes; up to 5 min goes on with the cooked home body; above that, stop and descope | [A], decision D1 |
| 256² tier, on the laptop | 5 s | [A]; the design hopes for about 2 s on the desktop |
| One stage's run on the Generation pool | At most 2 s between two points where it can pause | [A], as today's longest run, a fine material map |
| A Surface Chunk with a river in reach | At most 25% over the same chunk without | [A]; the design records 3.41 ms a chunk, without a laptop number ([terrain.md](../design/terrain.md#costs)) |
| A Surface Chunk with no river in reach | At most 5% over an unbaked one | [A] |
| Body Map in memory, River Network included | 100 MB | [A]. The design's 37 MB count height and 100,000 river segments only. With a 10 m smallest river about half of some 1.8 million land cells may hold a segment, so about 110 MB for the network alone [calc, from [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) sections 5 and 6]. W0 counts them; the smallest stored river is the lever |

## The slices

One slice is one session and one pull request, run by the loop of [nature-foundation-sessions.md](nature-foundation-sessions.md) with the changes in [worlds-order.md](worlds-order.md#how-sessions-run). **Laptop:** M measures under a hold; C takes the GPU briefly for captures; B needs a hold for CPU timings only; – needs none. **Look:** Ref needs a Reference Set, OK the maintainer's approval. Days are nominal [A].

| # | Slice | Package | Days | Depends on | Laptop | Look |
| --- | --- | --- | --- | --- | --- | --- |
| W0 | Spike: what a Bake costs. **Gates every slice from W2a on** | `spikes/` | 2 | – | B | – |
| W1a | The liquid seam: `ISurface.Liquid`, `LiquidKind`, sea level | Universe, Procedural | 2 | – | – | – |
| W1b | The sea, drawn | Rendering, sample | 4 | W1a | M | Ref, OK |
| W1c | The home body from orbit | Rendering, sample | 3 | W1b | M | Ref, OK |
| W2a | The Body Map | Procedural | 3 | W0 | – | – |
| W2b | The Bake in stages on the Generation pool | Core, Procedural | 4 | W2a | B | – |
| W2c | The baked Surface | Procedural, sample | 4 | W1a, W2b | B, C | – |
| W3a | Plates | Procedural | 4 | W2b | – | Ref, OK |
| W4a | Climate: temperature and seasons | Procedural | 3 | W2b | – | – |
| W4b | Climate: wind and rain | Procedural | 3 | W3a, W4a | – | – |
| W5a | Drainage: routing and lakes | Procedural | 4 | W2b | – | – |
| W5b | Erosion | Procedural | 4 | W1c, W2c, W3a, W4b, W5a | B, C | Ref, OK |
| W3b | Stamps. Built here or not at all | Procedural | 4 | W2c, W3a, W5b | B | Ref |
| W5c | The River Network | Procedural | 4 | W5b, after W3b if built | – | Ref |
| W5d | `RiverField`: rivers carve the ground | Procedural | 4 | W2c, W5c | B, C | – |
| W5f | The exit river and its place | Sample | 3 | W1c, W2c, W5c | C | OK |
| W5e | Lakes and endorheic basins in the liquid layer | Procedural | 3 | W5d, W5f | – | – |
| W6a | Rivers and lakes, drawn | Rendering, sample | 4 | W1b, W5e | M | Ref, OK |
| W6b | Rivers from orbit | Rendering | 3 | W1c, W6a | C | OK |
| W6c | Waterfalls and frozen lakes, drawn | Rendering | 2 | W6a | C | Ref, OK |
| W7a | Biomes and Surface Classes | Universe, Procedural | 3 | W2c, W5b | – | – |
| W7b | Ground layers by Surface Class | Rendering, Procedural | 3 | W7a | M | – |
| W7c | The ground of each Biome | Rendering, Procedural | 4 | W1c, W7b | M | Ref, OK |
| W7d | Scatter and grass by Biome | Procedural, sample | 4 | W5f, W7c | M | OK |
| W8a | The home body's Bake in the Pack | Cook, Core, sample | 3 | W2c, W5f | M | – |
| W8b | The sample moves to its new home | Sample | 3 | W5e, W6b, W6c, W7d, W8a | M | OK |
| W9 | The exit run | Docs, sample | 2 | all | M | OK |

27 slices, about 89 nominal days, against about 110 for the Nature foundation's table [calc].

**Layers.** All generation is headless: `Universe` holds the seams, `Procedural` the Bake. `Rendering` only reads them. No slice adds a package.

## Where the rest is

- Briefs, first half: [W0 to W2c](worlds-sessions-base.md), [W3a to W5c, with W3b](worlds-sessions-bake.md). Second half, one paragraph each: [worlds-slices-later.md](worlds-slices-later.md).
- Order, laptop queue, decisions, issues: [worlds-order.md](worlds-order.md).
- Risks and the descope order: [worlds-risks.md](worlds-risks.md).
