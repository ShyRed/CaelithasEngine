# Bodies generated while the game runs

Status: principle **decided** by the maintainer (2026-12-23); the design below is proposed and not built, and its tiers wait for the Worlds phase's spikes ([plan](../plans/worlds.md)) · Packages: `CaelithasEngine.Core` (Generation pool, Asset Cache), `CaelithasEngine.Procedural` (the Bake), `CaelithasEngine.Universe` (seams) · Extends [planet-bake.md](planet-bake.md)

## The principle

**Any body can be generated from its Recipe while the game is running.** That is the engine's main path. The result is kept in the Asset Cache, so a second visit is quick. Cooking a body before the game ships is an optional shortcut for games with one or a few fixed bodies: it may shorten a first start, and nothing may depend on it. A game cannot cook hundreds of bodies it does not know yet.

What follows:

- A design that is only fast enough when cooked is not good enough.
- No feature, test or bar may assume a Pack holds the body.
- When time runs short, cooking is cut before runtime generation is.
- Every Seed must work, not only one somebody liked.

**The second principle: the engine enables developers and forces nothing on them.** A Seed alone gives a sensible world. Every parameter can be set, what is set wins over what physics would derive, and every stage can be left out or replaced: [bodies made to order](body-recipes.md).

## What a player waits for

Three different waits, so three numbers. All on a laptop RTX 3070 (115 W) machine with **the threads play has** (10 Generation threads on 16 logical cores, 2 of them kept for Surface Chunks, [app-host.md](app-host.md)), the forest running, and an empty cache. The coarse map's 5 s are measured, on 4 threads and without the stages still to come: 3.10 s at worst while the rest of the pool is idle, 4.90 s and not smooth while it is busy ([W0a](../plans/worlds-results-bake.md)). The rest are proposals [A] until the other spike has measured.

| Wait | From | Bar | From the cache |
| --- | --- | --- | --- |
| **See it:** land, sea and climate colours of the whole body | The request | First shape 1 s, coarse map 5 s | 0.5 s |
| **Land on it:** exact ground, rivers and lakes around the landing place | The request | 15 s | 1 s |
| **Keep moving:** the ground ahead of the player | – | Never waits, walking, riding or in a glider; from low orbit, never seen unfinished from closer than its detail shows | Same |

Travel hides most of the wait: generation starts when a body becomes a likely target (chosen, or approached), not on arrival. The bars hold without that help.

The 15 s are 5 s for the coarse map, 6 s for a region and 4 s for the Surface Chunks [A]. A landing place inside one region needs one thread for that region; one at a corner needs four regions, and so four threads.

**The whole body in full detail** takes about 25 s on 4 threads with 70% sea, erosion and Climate only ([W0a](../plans/worlds-results-bake.md#a-whole-fine-map)). It is no bar.

**While it runs,** no slow Frame coincides with Bake activity, p95 Frame interval stays within the spread of the same walk without a Bake, and there is no catch-up Tick.

**So a Bake holds at most 4 threads during play, and can give them back when Generation is busy.** W0a measured both ends ([results](../plans/worlds-results-bake.md#smooth-play)). Alone on 4 threads a Bake leaves p95 at 11.6 to 11.9 ms, against 11.5 to 11.8 ms without it. Beside 6 busy synthetic pool threads p95 is about 17 ms: a player who walks into new ground while another body is baked. On 8 threads the bar is missed too.

**Giving way is not shown to be enough.** Ten busy synthetic threads without a Bake are worse still (p95 27 ms), so the pool's own work may break the bar, and a Bake that gives way takes longer than the 4.90 s measured. W2b and W2f measure both with real ground loading, and the pool can't give way yet ([#378](https://github.com/ShyRed/CaelithasEngine/issues/378)).

## Tiers

| Tier | Covers | Grid | Holds | Used for |
| --- | --- | --- | --- | --- |
| Shape | Whole body | 6 × 64² | Plates, height, Climate; no rivers | The first second; bodies seen from far away |
| Coarse map | Whole body | 6 × 256², cells of about 39 km on an Earth-size body [calc] | All stages: which way every large river runs, lakes that span regions, Climate, Biomes | Views from space; the frame every region is fitted into |
| Bake region | About 1/64 of a face, 384 a body, some 1,250 km across [calc] | 128² cells of about 10 km, or finer | Erosion, smaller rivers, lakes and Surface Classes at fine scale | Exact ground: standing, colliding, saving |

"Bake region" is a working name. The glossary gets its term when W0b has shown what it is.

### Can a region be baked without the whole fine map?

Yes, with one condition, and it has to be stated plainly.

- **What is ruled out.** A region cannot give the bits a fine solve of the whole body would give. The water in a river depends on all the land upstream, and that may be half a continent. So "bake a region now and the global 1024² map later" would change the ground under the player.
- **What works.** The region *is* the fine tier, and there is no global fine solve. Each region is a pure function of the Recipe, the coarse map and its own number. Whatever crosses its edge comes from the coarse map alone: how much water enters and leaves, where, at what level, and the height along the edge. A neighbour works out the same values, so neither needs the other, and the order of visits cannot matter. [ADR 0006](../adr/0006-pure-deterministic-generators.md) and [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) hold.
- **What it costs.** The coarse map decides for good where large rivers run; fine erosion cannot move them to another basin. The ground near an edge is less free than elsewhere, so edges may show as lines.
- **Shape of a region.** Squares are simple, but a lake or valley may be cut by an edge. Following the coarse map's watersheds puts edges on ridges, where no water crosses except at one river point. Those regions vary in size and large basins must be split. W0b tries both.

### Rules for an edge

Proposed; W0b tests each and may replace it.

1. **Fine changes fade out** in value and slope over a band inside the edge. There the ground is the coarse map's, so two regions agree in height and slope, and a finished region can sit beside a coarse one. Land outside the edge may be solved along with the region, so that erosion does not bend at the edge, and is then thrown away.
2. **No new lake touches an edge.** A hollow that would is filled, unless the coarse map holds that lake; then its level counts in every region.
3. **Large rivers** enter and leave where the coarse map says. In between, either the coarse course is cut into the region first, or the region finds its own way between the fixed points. Cells differ by a factor of four, so the two courses may lie a coarse cell apart, and views from orbit must fade from one to the other.
4. **No mixtures.** Each tier is an immutable Surface with its own `Bounds`, Level Error and `Estimate`. A Node is exact when all regions it touches are done, otherwise coarse. A Node larger than a region is always coarse. So what a Node holds never depends on what else was visited.

**If regions fail** (visible edges, or too slow), the order of fallbacks keeps runtime generation in each case:

1. One global fine map, if it fits the 15 s with play's threads. It doesn't as it stands: 100 steps take 25 s on four threads with 70% sea, and about 65 s without a sea (extrapolated).
2. The coarse map alone, with large rivers and noise detail. Less shaped ground, fewer rivers, but any body, quickly.

## From coarse to fine

Coarse ground is for looking at. Nobody stands on it, collides with it or saves it, so [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)'s rule holds: only Gameplay Output may be waited for, and the Frame never waits. The Nodes of a region change together, with a fade. A region is requested early enough that the change happens while its difference is still small on screen.

## Many bodies

Estimates [calc], from about 20 bytes a cell and 122 bytes a river segment ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md)), before any compression. The coarse map's rivers come from [W0a's count](../plans/worlds-results-bake.md#river-cells); W2g replaces the rest.

| | Shape | Coarse map | One region | Player on a body: coarse map and 9 regions | Every region of a body |
| --- | --- | --- | --- | --- | --- |
| Size | 0.5 MB | 8 MB, rivers of 100 m and more up to 5 MB more | 0.3 MB, up to 1.3 MB with many rivers | About 27 MB | About 180 MB with 70% sea, 330 MB without |
| 200 bodies | 100 MB | Up to 3 GB | – | – | Far too much: never held |

- **Memory.** A budget for all bodies together, 256 MB on a client and 1 GB on a Dedicated Server [A]. At 27 MB each that is about 37 players each alone on a body [calc]; players near each other share. W2g tests both cases, and M5 decides for its hundreds of players. Regions far from every player go first, then the coarse maps of bodies nobody is near. The shape stays.
- **Cache.** The Asset Cache has 2 GiB for everything ([assets.md](assets.md)) and evicts by last use. Bodies get a share of it, 512 MB [A], so that a tour of many bodies cannot push out materials and shaders. Each stage and region is an entry of its own. Anything evicted is generated again, with the same bits.
- **Several requests.** Ordered by need: the region under a player or landing place, the next regions along the way, the coarse map of the target, shapes, then guesses. A Bake never holds all the pool's threads. A request nobody needs any more is cancelled at its next pause point, and what is finished stays in the cache.
- **Server and clients.** Only the Recipe and the Generator Version cross the network, and the Session already pins the Version ([networking.md](networking.md)). A Dedicated Server bakes the coarse map of each body with a player on it and the regions around each player, about 27 MB for one player on one body. It draws nothing, so it needs no Visual Output, and the shape tier only if the coarse map starts from it. A client bakes what it sees and where it stands. Whoever is later waits: an entity on ground the Authority has not finished stays pending, as [physics.md](physics.md) plans for collision.

## Which bodies

| Family | In the Worlds phase |
| --- | --- |
| **Earthlike:** rocky, 0.5 to 2 Earth masses, with an Atmosphere; temperate, ocean, dry and frozen | Covered: every Seed generates within the bars, and the look is approved on samples of each |
| **Other rocky bodies:** airless, heavier or lighter, without liquid | Always generate valid, walkable ground: noise relief, bare rock, no rivers. No approval of the look; craters come with their own Reference Set |
| **Tidally locked, very slow or very tilted** | Generate as asked; where the Climate's model no longer holds, the report says so ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) |
| **Gas giants, methane and lava worlds** | Not covered |

The families say whose look is approved, not what is allowed. A Recipe outside them never fails the Bake: it gives what was asked as far as the stages can, and [a report](body-recipes.md#what-a-check-may-say).

**Seams that stay open** for the rest: the tectonics style, the list of Stamps, the Surface Class table's rows, `LiquidKind`, Weather Kinds, and the list of stages itself, so that a body may skip drainage or add dunes. None of them may name Earth.

## Every Seed works

One hand-picked body proves little. A **Seed corpus** runs every stage over many Seeds and the corners of the Recipe's range: ocean share 0 to 1, tilt 0 to 90°, slow and fast spin, hot and cold, small and large. It checks what must always hold:

- the Bake ends, throws nothing, and has a bounded number of steps;
- heights are finite and inside `Bounds`; every [parameter](body-recipes.md#parameters) a Recipe sets is what the finished body measures, pairs of extremes included, such as hot with no liquid, 100% ocean, and frozen with a sea;
- every river falls and ends in a sea or lake; no lake stands above its banks;
- neighbouring regions agree in height and slope along their edges; the order of regions does not matter;
- time and memory stay under a fixed multiple of the median.

Seeds that once failed stay in the corpus. New Seeds come from the commit's hash, so nobody picks them, and a failure names its Seed.

## ADRs

- **Agrees with** ADR 0006 (regenerate instead of saving or sending), ADR 0029 and ADR 0031.
- **Needed:** a new ADR for the tiers, once W0b has answered: the fine tier is regions, each a pure function of the coarse map, and large rivers are fixed by the coarse map. It is hard to reverse, because every saved place depends on it.
- **[ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)** (proposed) matters more now. A save on a generated body stores its Recipe, and a later Generator Version would move the ground under it. That must be settled before the first game saves a place on such a body, at the latest with saves in M7.
