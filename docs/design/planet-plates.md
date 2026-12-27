# Plates

Status: in force (W3a); the maintainer's yes on the maps is recorded in [its results](../plans/worlds-results-plates.md) · Package: `CaelithasEngine.Procedural` (`PlateStage`, `HeightStage`)

How a body gets its continents, ocean basins and mountain belts. It is the first part of the [Bake](planet-bake.md). The parameters are in [body-recipes.md](body-recipes.md#parameters), the targets in [real-land.md](../research/real-land.md#targets-for-w3a), and the formulas in the types' docs and code.

## The idea: one break-up, in closed form

Plates that are drawn first and heights that are looked up from them give outlines like cells of a foam. Simulated plates cost seconds. So the stage tells one story and computes only its end:

1. **Long ago** there was one large continent, with smaller pieces around it (`Scatter`), on plates that lay elsewhere.
2. **Each large plate turned** to where it is now and took its part of the crust along (`Drift`). So facing coasts match across an ocean, a ridge runs between them, and the front of a plate that carries land meets the sea floor there.
3. **Small plates** fill places along the borders of the large ones.

Everything is a formula of a direction and the Seed: no step in time and no state, so any map size gives the same continents.

| Decision | Why |
| --- | --- |
| Crust travels with its plate, looked up at the place it came from | Coasts that match, and passive edges with wide shelves behind, active ones with narrow shelves in front, without a rule for either |
| Sizes of the plates are fitted on a small grid, in a fixed number of rounds | A target such as "20 times larger" can't be left to chance |
| Borders are bent by noise before a plate is looked up | Straight arcs show the method |
| Belts come from the speed at which two plates close at a border, averaged over 420 km of it | One belt then swells, thins and ends by itself, and changes from one kind to the next without a cut |
| The distance to a belt or a ridge crosses plates | Otherwise a belt or the sea floor stops with a step at the next plate's border |
| Continents before belts, belts before the sea | The sea's level is counted from the finished heights, so the Recipe's share is exact |

## Stages and layers

| Stage | Layer | Holds |
| --- | --- | --- |
| `body-plates` | `plate` | The plate of each cell |
| `body-height` | `height` | Metres above the sea; the sea lies at 0, on the body's radius |
| | `uplift` | The metres of it that belts and arcs raised |

- **Two stages, so that a wetter body keeps its plates** from the Asset Cache: `body-plates` reads the plates' own Seed, their number, `PlateSpread`, `Drift` and `Scatter`, and neither the radius nor the share of ocean.
- **`height` without `uplift` is the ground without mountains.** Erosion starts from the whole height, and takes from the difference only where the land's own level lies.
- **The sea level** is found by halving over whole-number cell areas, so threads can't change it. With a share of 0 or 1 it lies 1 km below the lowest cell or above the highest (less on a small body, as all heights there).
- **Single cells are tidied:** a cell that three of its four neighbours disagree with joins their plate, and none lies more than 500 m below all four. Borders and trenches are finer than a cell, which would leave crumbs and deep holes.
- **What a border does:** land against sea floor gives a belt some way inland and a trench; land against land a broad high belt, wider on one side; sea floor against sea floor an arc of islands and a trench. Where plates part under the sea lies a ridge, and the floor sinks with the distance from it; where they part under land, a rift valley.
- **A small body** couldn't bear Earth's heights, so below a radius of 40 km all heights shrink, to stay below 0.45 of the radius (with a larger `Strength` below a larger radius). Lengths are shares of the radius.
- **`TectonicStyle.None`** gives the noise the Bake had before.

## Limits

- **Belts are too steep on small bodies:** they get narrower with the radius but not lower. A game can lower them with [`Relief`](body-recipes.md#parameters).
- **One break-up only.** No worn-down old ranges inside continents: W3b's Stamps bring them, as they brought [hotspot chains](body-landforms.md#volcanoes), for bodies that ask for them.
- **Belts are smooth** here; erosion gives them ridges ([planet-drainage.md](planet-drainage.md#erosion)). The inside of a continent stays gentle. A short, fast collision looks like a slab.
- **Coasts cut by a plate's border** can run straight for some hundred km.
- **Some Seeds miss** one of two targets that depend on where continents happen to drift: the largest land mass and the spread of the coasts' raggedness ([how many](../plans/worlds-results-plates.md)). They are worlds a game can have, so nothing redraws them.

## Sources

[planet-landforms.md](../research/planet-landforms.md) section 1 · [real-land.md](../research/real-land.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)
