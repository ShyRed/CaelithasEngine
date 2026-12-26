---
status: accepted
---

# Fine ground is made region by region, from the coarse map alone

Builds on [ADR 0006](0006-pure-deterministic-generators.md), [ADR 0029](0029-exact-determinism-covers-gameplay-output.md) and [ADR 0031](0031-nothing-waits-for-a-whole-set.md). Measured by the spike W0b ([results](../plans/worlds-results-regions.md)). Design: [planet-runtime.md](../design/planet-runtime.md). The maintainer accepted it on 2026-12-24, after looking at the pictures.

A Body Map has a coarse map of the whole body, 256² cells a face, and finer **Bake Regions** where someone goes. There is no fine map of the whole body.

- **A region is a pure function** of the Recipe, the coarse map and its own number: a square of 32 × 32 coarse cells, solved with a margin of 12 coarse cells around it, at four fine cells to a coarse one.
- **Neighbours are mixed.** Within 16 fine rows of an edge the ground is the weighted mean of every solve that covers it. The weights come from where regions lie, and sum to one. No solve reads another region's finished ground, so the order of visits can't matter.
- **The coarse map fixes the large rivers for good:** course and level of every river from 100 m wide, all lakes that span regions, and the sea. Every solve holds them alike.
- **Erosion uses the fine cell's own water.** It doesn't borrow a coarse cell's.
- **A place is ready when every solve that shares in it is done:** one to four.

**What a game may set.** All of the above is fixed for every body and belongs to the Generator Version, since every saved place depends on it. The numbers count cells, so on a smaller body a region is smaller in kilometres; only Earth-size bodies were measured. A Recipe sets the body, its sea and its hardness, and which rivers are carved or drawn, but not where regions meet or which rivers they share.

**Amended on 2026-12-26: a river counts as large by its water, against the body's size** (`Erosion.LargeRiver`): what runs off 5.6 · 10⁻⁴ sr of land with Earth's runoff. That is the 100 m above on Earth, so nothing changes there, and small bodies have large rivers for their size ([planet-drainage.md](../design/planet-drainage.md#waters-every-region-holds)). A very wet body still has several times as many. The next paragraph is the state before that; which rivers are carved and drawn is still W5d's to decide.

**The 100 m limit isn't settled for other sizes.** It is in metres, while all else counts cells, and it was only measured on Earth-size bodies. On a small moon hardly any river is that wide, so none would share a course; on a large or very wet body nearly all would. W5d decides whether it becomes a drained area in coarse cells ([#385](https://github.com/ShyRed/CaelithasEngine/issues/385)). The smallest river a Recipe asks for is a separate value.

## Considered options

- **Fade to the coarse map at the edge.** The design's first way: neighbours agree without knowing each other, and finished ground can sit beside coarse ground. But the ground near an edge is smoother than elsewhere. From orbit the review saw a smooth cross about 40 km wide where four regions meet. Holding slopes to the coarse map's hid the cross and made all ground dull, with 40 to 43% of the slope.
- **Regions along watersheds.** No water crosses except at river mouths, but contrast at the edges failed on three of seven bodies, and sizes vary.
- **One fine map of the whole body.** No edges, but about 25 s on 4 threads with 70% sea against 15 s for a landing, and far too much memory for hundreds of bodies.
- **The coarse map alone, with noise.** Any body, quickly, but with fewer rivers and less shaped ground. It stays the fallback.

## Consequences

- A finished region needs its neighbours' solves too: nine for a whole square, 25 for nine squares [calc]. A solve is cached by itself, so neighbours share it.
- Finished ground doesn't meet the coarse map's height at an edge. While a neighbour is missing, nobody may stand, build or save in the mixed rows. Amended on 2026-12-26: the rim needs no fade of its own. A solve gives its *change* to coarse ground, a missing one counts as none, and the weights sum to one, so the drawn ground is smooth beside it ([exact-ground.md](../design/exact-ground.md#what-is-drawn-meanwhile)).
- Later changes to size, margin, weights or the 100 m limit move the ground under saved places. They bump the Generator Version ([ADR 0028](0028-persisted-recipes-carry-a-format.md)).
- Rivers under 100 m have no shared course. Where solves are mixed, the River Network must settle them, and close or drain the few hollows the mixing makes.
