# Bodies generated while the game runs

Status: principle **decided** by the maintainer (2026-12-23); its tiers are **decided** too ([ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md), 2026-12-24); the rest of the design below is proposed, and built so far are the Body Map's grids, the running of stages, [exact ground by regions](exact-ground.md), the budgets for [many bodies](#many-bodies), the Bake's plates, Climate, erosion, rivers and lakes, `BodyList` and the UI's `BodyScreen` ([plan](../plans/worlds.md)) · Packages: `CaelithasEngine.Core` (Generation pool, Asset Cache), `CaelithasEngine.Procedural` (the Bake), `CaelithasEngine.Universe` (seams) · Extends [planet-bake.md](planet-bake.md)

## The principle

**Any body can be generated from its Recipe while the game is running.** That is the engine's main path. The result is kept in the Asset Cache, so a second visit is quick. Cooking a body before the game ships is an optional shortcut for games with one or a few fixed bodies: it may shorten a first start, and nothing may depend on it. A game cannot cook hundreds of bodies it does not know yet.

What follows:

- A design that is only fast enough when cooked is not good enough.
- No feature, test or bar may assume a Pack holds the body.
- When time runs short, cooking is cut before runtime generation is.
- Every Seed must work, not only one somebody liked.

**The second principle: the engine enables developers and forces nothing on them.** A Seed alone gives a sensible world. Every parameter can be set, what is set wins over what physics would derive, and every stage can be left out or replaced: [bodies made to order](body-recipes.md).

## What a player waits for

Three different waits, so three numbers. All on a laptop RTX 3070 (115 W) machine with **the threads play has** (10 Generation threads on 16 logical cores, 2 of them kept for Surface Chunks, [app-host.md](app-host.md)), the forest running, and an empty cache. The coarse map's 5 s are measured, on 4 threads and without the stages still to come: 3.10 s at worst while the rest of the pool is idle ([W0a](../plans/worlds-results-bake.md)). A landing's erosion takes under 0.9 s even at a corner and on one thread [calc], and once a body 0.25 to 0.37 s, on the main machine ([W5c](../plans/worlds-results-region-erosion.md#against-the-brief)). The rest are proposals [A].

| Wait | From | Bar | From the cache |
| --- | --- | --- | --- |
| **See it:** land, sea and climate colours of the whole body | The request | First shape 1 s, coarse map 5 s | 0.5 s |
| **Land on it:** exact ground, rivers and lakes around the landing place | The request | 15 s | 1 s |
| **Keep moving:** the ground ahead of the player | – | Never waits, walking, riding or in a glider; from low orbit, never seen unfinished from closer than its detail shows | Same |

Travel hides most of the wait: generation starts when a body becomes a likely target (chosen, or approached), not on arrival. The bars hold without that help.

The 15 s are 5 s for the coarse map, 6 s for a region and 4 s for the Surface Chunks [A]. A landing place in the middle of a region needs one solve, near an edge two, at a corner up to four, and so four threads.

**The whole body in full detail** takes about 25 s on 4 threads with 70% sea, erosion and Climate only ([W0a](../plans/worlds-results-bake.md#a-whole-fine-map)). It is no bar.

**While it runs,** no slow Frame coincides with Bake activity, p95 Frame interval stays within the spread of the same walk without a Bake, and there is no catch-up Tick.

**So a Bake holds at most 4 threads during play, and gives them back while more urgent Generation waits** ([how](threading.md#runs-that-take-several-threads)). On 8 threads W0a missed the bar ([results](../plans/worlds-results-bake.md#smooth-play)).

**The 5 s bar is not met while a forest still arrives from an empty cache.** The coarse map then takes up to 11.6 s, on a single thread ([W2b](../plans/worlds-results-runtime.md#w2b-the-bake-during-play)). That is on purpose: when it is tight, smooth play comes before a shorter wait. Ground goes ahead of the whole Bake, and everything placed ahead of all but its first thread, then the sample forest's fine materials too, which wait behind it since 2027. Once the forest has settled the same Bake takes 2.2 to 3.2 s, also at 40 m/s.

## Tiers

| Tier | Covers | Grid | Holds | Used for |
| --- | --- | --- | --- | --- |
| Shape | Whole body | 6 × 64² | Plates, height, Climate; no rivers | The first second; bodies seen from far away |
| Coarse map | Whole body | 6 × 256², cells of about 39 km on an Earth-size body [calc] | All stages: which way every large river runs, lakes that span regions, Climate, Biomes | Views from space; the frame every region is fitted into |
| Bake Region | 1/64 of a face, 384 a body, some 1,250 km across [calc] | 128² cells of about 10 km | Erosion, smaller rivers, lakes and Surface Classes at fine scale | Exact ground: standing, colliding, saving |

### Can a region be baked without the whole fine map?

Yes, with one condition, and it has to be stated plainly.

- **What is ruled out.** A region cannot give the bits a fine solve of the whole body would give. The water in a river depends on all the land upstream, and that may be half a continent. So "bake a region now and the global 1024² map later" would change the ground under the player.
- **What works.** The region *is* the fine tier, and there is no global fine solve. Each region is solved as a pure function of the Recipe, the coarse map and its own number, with a margin of land around it. Where regions meet, their solves are mixed by fixed weights. No solve reads another's finished ground, so the order of visits cannot matter. [ADR 0006](../adr/0006-pure-deterministic-generators.md) and [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) hold.
- **What it costs.** The coarse map decides for good where large rivers run; fine erosion cannot move them to another basin. And a finished region needs its neighbours' solves as well as its own.
- **Shape of a region.** Squares. Regions along the coarse map's watersheds were tried; their edges failed the contrast limit on three of seven bodies.

### Rules for an edge

Measured by W0b ([results](../plans/worlds-results-regions.md)).

1. **Neighbours are mixed.** A region is solved with a margin of 12 coarse cells (48 fine rows). Within 16 rows of an edge the ground is the weighted mean of all solves that cover it. The weights come from where regions lie and sum to one, at corners too. Fading to the coarse map's ground instead was tried first and dropped: it left a smooth cross about 40 km wide, seen from orbit.
2. **Water that is shared stays put.** Large rivers (100 m wide on Earth, [by their water](planet-drainage.md#waters-every-region-holds) elsewhere), lakes that span regions and the sea keep the coarse map's course and level in every solve, so mixing can't move them. No other lake is kept in the mixed band.
3. **Large rivers** follow the coarse map's course, cut into the region before it is solved. Their water is the coarse map's everywhere, so their width doesn't change at an edge either ([river-network.md](river-network.md), [#385](https://github.com/ShyRed/CaelithasEngine/issues/385)).
4. **No mixtures of tiers.** Each tier is an immutable Surface with its own `Bounds`, Level Error and `Estimate`. A Node is exact when all solves that share in it are done, otherwise coarse. A Node larger than a region is always coarse. So what a Node holds never depends on what else was visited. What is *drawn* meanwhile is a mixture, on purpose, and for looking only ([exact-ground.md](exact-ground.md#what-is-drawn-meanwhile)).

**Mixing leaves no hollows.** The mean of two valley floors could close a valley. With [streams that cut no deeper than large rivers](planet-drainage.md#erosion-of-a-region) two solves agree so well that no such basin is left ([W5c](../plans/worlds-results-region-erosion.md#slopes-and-peaks)).

**If regions fail** (visible edges, or too slow), the order of fallbacks keeps runtime generation in each case:

1. One global fine map, if it fits the 15 s with play's threads. It doesn't as it stands: 100 steps take 25 s on four threads with 70% sea, and about 65 s without a sea (extrapolated).
2. The coarse map alone, with large rivers and noise detail. Less shaped ground, fewer rivers, but any body, quickly.

## From coarse to fine

Coarse ground is for looking at. Nobody stands on it, collides with it or saves it, so [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)'s rule holds: only Gameplay Output may be waited for, and the Frame never waits. The Nodes of a region change together, with a fade. A region is requested early enough that the change happens while its difference is still small on screen.

**How early to ask.** The two grounds differ by up to 174 to 210 m for 90% of the cells and 373 m for 99% ([W5c](../plans/worlds-results-region-erosion.md)), which is 2 pixels from about 120 km away [calc]. So a landing's regions are asked for from orbit, before the descent. In low orbit a body turns some 9 km under the player in the 1.3 s a corner needs with that [calc].

### Finished ground beside a region that isn't ready

[Built](exact-ground.md#what-is-drawn-meanwhile) headless; the drawing of it is next.

- **A place is ready only when every solve that shares in it is done.**
- **A missing neighbour counts as no change,** so a region's change runs out smoothly over the edge and neither side has a step ([#388](https://github.com/ShyRed/CaelithasEngine/issues/388)).
- **Nobody stands, builds or saves where a solve is missing,** because that ground still changes, and saved places must never move.
- **So a neighbour is asked for early:** some 330 to 420 km before its edge, or 480 to 570 km in low orbit ([built](exact-ground.md#asking-in-time)). To the mixed rows, 160 km before the edge, that leaves over an hour in a glider at 40 m/s, and some 40 s in low orbit [calc]. If the neighbour is late all the same, the player waits there as at any ground that isn't Placed.

## Many bodies

Built by W2g ([sizes and times](../plans/worlds-results-many-bodies.md)).

| | First shape | Coarse map | Laid out from it | One region | A player on a body: maps and 9 regions |
| --- | --- | --- | --- | --- | --- |
| In memory | 1.1 MB, 0.1 MB at rest | 17 MB | 23 MB; 19 MB without rivers, up to 90 MB without a sea in 5 m of rain a year | 0.15 MB, its solve 0.2 MB | About 41 MB on a server, 47 MB where it is drawn |
| In the Asset Cache | 0.5 MB | 5 to 7 MB | – | 0.03 MB | – |

- **One memory budget for all bodies** (`BodyList.MemoryBytes`, `BodiesOptions`): 256 MiB with a client, 1.5 GiB on a server without one [A]. At some 40 MB a body, 256 MiB hold five or six in use or lately left, and 1.5 GiB 32 players each on their own. Once it is exceeded, what nobody has wanted for longest goes, one a Frame or Tick: regions of exact ground first, over all bodies, then whole coarse maps with all that is laid out from them. What was wanted within the last 5 seconds never goes, even if it takes more than the budget.
- **"Wanted" stands for near.** `BodyList.Want(body)` says each Frame or Tick that somebody is on a body or goes there; asking for its ground or reading it does too, and the body drawing says it for the body it draws. So last use orders by distance as well, without the list knowing where anybody is. Say it for a body somebody only waits for too, or it may rest before it is ready. A Surface given out before stays valid for whoever holds it.
- **The first shape's heights always stay,** 0.1 MB, so every body can be seen from far away. The whole shape would take 1 MB, 210 MB for 200 bodies. A body whose maps went is `Resting`. Wanted again, it reads them from the Asset Cache, or makes them anew, with the same bits.
- **A share of the Asset Cache:** bodies have a section of their own with 512 MiB of the 2 GiB [A] ([assets.md](assets.md#asset-cache)). It is kept during a run too, by last use, so a tour of many bodies pushes out older bodies and never materials or shaders. Each stage of a body and each region's solve is an entry of its own, packed without loss. Anything gone is generated again, with the same bits.
- **Several requests.** Ordered by need: the region under a player or landing place, the next regions along the way, the coarse map of the target, shapes, then guesses. A Bake never holds all the pool's threads. A request nobody needs any more is cancelled at its next pause point, and what is finished stays in the cache.
- **Server and clients.** Only the Recipe and the Generator Version cross the network, and the Session already pins the Version ([networking.md](networking.md)). A Dedicated Server bakes the coarse map of each body with a player on it and the regions around each player. It draws nothing, so it needs no Visual Output, and the shape only because the coarse map starts from it. A client bakes what it sees and where it stands. Whoever is later waits: an entity on ground the Authority has not finished stays pending, as [physics.md](physics.md) plans for collision.
- **Not kept smaller:** after its Bake a body needs 9 of its map's 43 bytes a cell no more (`plate`, `uplift`, `drained`). They stay, as games may read any layer, and a map that rests frees all of it.

## Which bodies

| Family | In the Worlds phase |
| --- | --- |
| **Earthlike:** rocky, 0.5 to 2 Earth masses, with an Atmosphere; temperate, ocean, dry and frozen | Covered: every Seed generates within the bars, and the look is approved on samples of each |
| **Other rocky bodies:** airless, heavier or lighter, without liquid (`BodyReport.Family` names what a Recipe gives) | Always generate valid, walkable ground: noise relief, bare rock, no rivers. No approval of the look until craters come (W3c, W3d, [body-landforms.md](body-landforms.md)) |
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
- **[ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)** (accepted) holds the tiers: the fine tier is regions, each a pure function of the coarse map, and large rivers are fixed by the coarse map. It is hard to reverse, because every saved place depends on it.
- **[ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)** (proposed) matters more now. A save on a generated body stores its Recipe, and a later Generator Version would move the ground under it. That must be settled before the first game saves a place on such a body, at the latest with saves in M7.
