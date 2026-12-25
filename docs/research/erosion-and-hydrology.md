# Erosion and hydrology for planet-scale terrain

Research note for the terrain "Later stages" ([terrain.md](../design/terrain.md)): erosion, drainage, rivers, lakes, deltas and waterfalls on a per-body body map of 6 × 1024² cells, and how they reach `ISurface.Liquid` ([water.md](../design/water.md)). It tests the four-layer hypothesis (Bake, Climate, Weather, local visual) against the literature. Sources, method and game tables, and the numbers used: [erosion-and-hydrology-sources.md](erosion-and-hydrology-sources.md). Legend: [V] verified at the source this session, [S] abstract, search summary or secondary source, [M] memory/unverified, [calc] computed here, [A] our analysis. Formulas are restated in words; no code is copied.

## 1. Stream power: the model that makes landscapes

| Item | Fact | Tag |
| --- | --- | --- |
| Law | Elevation changes by uplift minus incision. Incision is erodibility K times drained area to a power m times slope to a power n. Optional deposition (G) and hillslope diffusion (Kd) | [V] [FastScapeLib](https://fastscape.org/fastscapelib-fortran/) |
| Equilibrium | Relief is the balance of uplift and erosion; you author uplift, not heights | [S] Schott 2023 |
| Graphics origin | Cordonnier et al. 2016: painted uplift, a stream graph, then blended landform kernels | [V] [abstract](https://perso.liris.cnrs.fr/apeytavi/website/publication/hal-01262376/) |
| Solver | Braun and Willett 2013: O(n), implicit in time. Each cell is solved after its downstream receiver. n ≠ 1 needs Newton iterations, slower by a factor of order n | [V] FastScapeLib |
| Practice | m = 0.5, n = 1 are common [S]; rivers' m/n has a middle value of 0.425 ([real land](real-land.md)); FastScape's exponent p = 10 is steepest descent, p = 0 spreads flow evenly [V]; Schott 2023 uses 80 to 600 m cells [S]; Cordonnier 2016 converges in about 200 steps [S] | companion |

**Scale mismatch.** [A] Our body map has about 9.8 km per cell: a face spans 90° of a 6,371 km sphere, 10,008 km, over 1024 cells [calc]. That is 16 to 120 times coarser than the papers. At 10 km stream power gives a **drainage layout** (basins, trunk rivers, ridges), not valleys. Those need a finer model (section 6).

**Fits restricted arithmetic.** [A] m = 0.5 and n = 1 need only `+ - * / sqrt`, which ADR 0006 allows. Avoid n ≠ 1 and `pow` in the Bake.

**Order of layers.** [A] Discharge is runoff times drained area, so river size, lake levels and endorheic basins need precipitation. A uniform runoff shapes erosion, but a coarse annual precipitation map must exist before hydrology. So Climate splits into "annual climate" (a Bake input) and "seasonal climate" (a function of time).

## 2. Particle, grid and thermal erosion

Methods compared in the companion. Findings that decide the design:

- **Thermal erosion does nothing at body-map scale.** [calc] A 30° talus angle allows a 5.7 km step between 9.8 km cells; real ones reach 28% ([measured](real-land.md)). [A] terrain.md plans a thermal pass on the body map; drop it there and keep it for chunk detail (10 to 100 m cells), or give it a scale-dependent angle that is no longer physical.
- **Grid hydraulic and droplet erosion** (Mei 2007, Beyer 2015) are GPU or order-dependent: Visual Output only [S].
- **Determinism** [S]: float atomics, racing droplets and unordered queues break it; gathers, fixed-order reductions and integer sums keep it. So **CPU, integer or fixed order, for Gameplay**; GPU erosion only for detail, as terrain.md says.

## 3. Depression filling, flow routing, lakes

| Topic | Fact | Tag |
| --- | --- | --- |
| Priority-Flood | Flood inwards from the edge with a priority queue; every cell then drains. O(n) for integer heights, O(n log n) for floats; an improved variant is O(m log m), m ≤ n, up to 37 % faster. The ε variant adds a tiny rise so filled flats keep flow directions | [V] [Barnes et al. 2014](https://arxiv.org/abs/1511.04463) |
| Determinism | A second key, an insertion counter, gives a total order and a reproducible result; depressions then drain to several equal-height outlets. Needed for ε > 0, watershed labels and flow directions | [V] same |
| Routing without changing heights | Cordonnier, Bovy and Braun 2019: a minimum spanning tree of basin passes reroutes receivers; linear time (proven for planar graphs, shown for 8-connected grids); carving or filling | [V] [ESurf 2019](https://esurf.copernicus.org/articles/7/549/2019/) |
| More | FastFlow GPU routing, Fill-Spill-Merge lake levels, D8 vs D-infinity | companion |

**Recommendations.** [A]
- Single-receiver (D8) routing on slightly perturbed heights for channels and stream power; accumulation from the same tree. D-infinity only for visual wetness.
- Fill lakes with Priority-Flood+ε and the insertion counter. Keep the **original** heights in the map; store each lake as a record (level, spill cell, outlet, bounds), so `Liquid` can say "level plus extent".
- Endorheic basins: a lake reaches its spill only if inflow beats evaporation. With annual runoff and an evaporation rate, a closed basin stops below its spill, or dries to a salt flat. Fill-Spill-Merge fits.
- The sea is the base level: cells below sea level are outlets and are not eroded.

## 4. Doing this on a cube-sphere

[A]
- **No edges.** Seed Priority-Flood from ocean cells. A body with no ocean needs a rule (its lowest cell is the outlet, or all is endorheic).
- **Neighbour table** for all 6 × 1024² cells, crossing faces, built once; the 8 cube corners have 3 neighbours (4-connected) or a missing diagonal (8-connected). Bilinear lookups at face edges use a one-cell halo, copied deterministically.
- **Distances and areas.** S2 quadratic mapping, area ratio about 2.1 ([cube-sphere-terrain.md](cube-sphere-terrain.md)): slope from true 3D distance, discharge with a per-cell area weight. Accumulate an **integer** sum of area units: integer addition is associative, so even a parallel sum matches on Windows and Linux.
- **Order.** Receivers in topological order; ties by cell index, never thread or hash order.

## 5. Rivers: size, shape, profile

| Item | Fact | Tag |
| --- | --- | --- |
| Hydraulic geometry | Width, depth, velocity are power laws of discharge. Downstream exponents 0.5, 0.4, 0.1; at a station 0.26, 0.40, 0.34; each set sums to 1 | [S] Leopold and Maddock 1953 (original 403; values agree across citing papers) |
| Width | About 7.2 √Q metres (Q in m³/s, near bankfull), from 226 rivers; poor for braided rivers | [S] Moody and Troutman 2002 |
| Meanders | Wavelength about 11 widths (10.9 W^1.01); bend radius about 2.3 widths | [S] Leopold and Wolman 1960 |
| Graph-first networks | Génevaux 2013 subdivides only upstream, so no deltas or oxbows; Derzapf 2011 makes planet river networks within seconds | [V] companion |

**How big are rivers against a 10 km cell?** [calc] Assume Earth's mean runoff, spread evenly: 37,300 km³ a year of continental discharge [S] over 1.33 × 10⁸ km² of land without ice sheets ([measured](real-land-sources.md)) is 0.28 m a year; below, 0.27 is used. A 96 km² cell then feeds about 0.82 m³/s. With width 7.2 √Q, a river is 10 m wide after about 2 cells, 100 m after about 235 cells (23,000 km²) and 1 km only after about 23,500 cells (2.3 million km²). A smaller coefficient of 3 gives about 14 and 1,350 cells. Either way nearly every river on the map is **narrower than one cell**. The map decides where rivers go; drawn width must come from discharge, not cell size. Arid and wet regions shift these counts by an order of magnitude, which is why the annual climate map matters.

**Water surface first.** [A] Depth grows downstream as the bed falls, so bed plus depth can rise on flat reaches. Make the **water surface** monotone (a running minimum from the mouth), then bed = surface − depth.

**Waterfalls.** [A] Stream power makes knickpoints where erodibility jumps or base level drops. Mark a network vertex with a drop: bed and surface step, the terrain gets a cliff, the flow map adds foam.

**Deltas.** [A] At low-slope, high-discharge mouths use the deposition term (G) to build a fan, then split the last reaches into 2 to 5 distributaries; drainage graphs do not make deltas for free [V] Génevaux.

## 6. Rivers narrower than a cell: a vector network

| Option | How | For | Against |
| --- | --- | --- | --- |
| A. Raster only | Carve rivers into map cells | Simple | 10 km wide trenches; D8 zigzags |
| B. Vector network (recommended) | Cells above a discharge threshold become splines with meanders; polylines store Q, width, surface and bed per vertex; chunks carve by distance to the nearest segment | Any Detail Level, exact width, one function for height, collision and `Liquid`. Davis 2026: exact segment distance, every segment descends, 0 of 1,450 rose [V] [arXiv 2610.00301](https://arxiv.org/abs/2610.00301) | Needs a spatial index per Node: Davis scans all of a plate's segments, 1.13 µs a sample vs 0.27 µs without rivers (Apple M4 Max, observational) [V] |
| C. Erosion per chunk | Accumulate flow inside each chunk | Tributaries free | Needs a halo; differs per Detail Level |
| D. Multi-scale amplification (Schott 2024) | Refine with finer erosion | Best look | Research code, not a pure function [S] |

Recommendation [A]: **B for trunk and large rivers**, plus a stochastic tributary refinement below the cell size (Génevaux-style branching, seeded by the Recipe and the parent segment, so pure per Node). Tributaries below an order threshold are valleys with no `Liquid`.

**One function, four readers.** [A] A pure `RiverField(position)` returns distance, bed and water surface: `Build`, `Sample` and collision use the bed, `Liquid` the surface.

**Memory.** [calc] At Davis's 122 bytes a segment [V], 100,000 segments is about 12 MB. Cache height (25 MB as f32), lakes and network; recompute receivers on load [A].

## 7. Lakes and water level as `Liquid`

[A]
- A **lake record**: id, exact level, spill cell, outlet vertex, bounds, seasonal range; found by a cell-to-lake lookup.
- **Extent from height.** Water where terrain is below the level inside the lake's footprint (dilated one cell): a fine shoreline at any Detail Level, no stray puddles.
- **No floating lakes.** Inside the footprint force terrain to at most `level − depth` by a smooth minimum, so every Detail Level has the basin.
- **Seasonal lakes.** Level = base + a Calendar season factor times the climate's wet-season amplitude; playas fill when it lifts the level above the floor.

## 8. Runtime hydrology

Live game water (Timberborn: virtual pipes over tiles [V]; companion) needs one Authority owning the grid and bandwidth for changed tiles. [A] Fine for a few hundred metres, wrong for a planet: unbounded state, and `universe.md` wants such fields to cost no bandwidth. Pure alternatives: seasonal river level = bed + depth(Q × season factor); floods = that level raised within a flood corridor; a lake filling by rain = the level function with a closed-form lag. Dug canals and dams would need a later Zone-local Authority sim, saved and replicated.

## 9. Glacial and coastal

- **Glacial.** [A] Above the snow line, a U (parabolic) valley profile, tarn basins at valley heads, fjords as flooded U valleys. Parametric and pure; full ice flow is out of budget.
- **Coast.** [A] Shelf and beach blend near sea level, sand on low slopes, cliffs where exposure is high and rock hard: local terms, not a simulation.

## 10. Costs

**Measured since** by W0a ([results](../plans/worlds-results-bake.md#a-whole-fine-map)): 100 steps on a body with 70% sea take 25 s on 4 threads. The estimates below are from before. 6 × 1024² = 6.29 M cells. [calc] unless noted.

| Stage | Estimate | Basis |
| --- | --- | --- |
| Priority-Flood+ε, binary heap | 0.5 to 2 s | 100 to 300 ns a cell |
| One stream power step (route, accumulate, implicit update) | 0.3 to 1 s | 50 to 150 ns a cell |
| 100 to 300 steps | 30 s to 5 min | lean estimate |
| Accumulation, rivers and lakes | about 1 s | O(n) passes |

Published check: FastScape's Mountain example (400², 100 steps) runs in 90 to 100 s [V], about 6 µs a cell-step, 50 times the lean figure (it adds deposition and diffusion). At that rate 6.29 M cells take an hour for 100 steps, two for Cordonnier's 200. So the estimate was **between about 30 seconds and two hours**; W0a's measurement lies at its low end.

Cost levers [A]: large implicit steps; 512² for far bodies; bake once per Recipe + Generator Version into the Asset Cache on a worker. FastFlow-style GPU routing is not exactly repeatable, so not Gameplay.

**`Estimate` before the bake ends.** [A] `Build` is pure and cannot read a half-finished map. Simplest rule: a Surface is **not ready** until baked; the scheduler skips its Nodes and far views use the noise estimate, marked approximate, never saved.

## 11. Gotchas

| Failure | Cause | Fix |
| --- | --- | --- |
| Rivers run uphill after a Detail Level change | Bed read from terrain that differs per level | Bed and surface from the network profile, monotone by construction |
| River misses the sea | Coast from fine noise, mouth from a coarse cell | Extend the last vertex below sea level; flatten a coastal ramp at mouths |
| Parallel straight rivers | D8 bias on planar slopes | Weigh drops by random factors fixed per cell, which leaves heights alone ([built](../design/planet-drainage.md#routing)); splines; meanders |
| Plate borders break rivers | Per-plate river sets cannot cross borders (Davis 2026 works per plate) [V] | Route on the whole body map |
| Different result on Linux | Float atomics, unordered queues, `pow` | Integer accumulation; counter tie-break; m = 0.5, n = 1 |
| Lake chain spills the wrong way | Equal-height sills | Total-order tie-break [V] |

## 12. What this means for CaelithasEngine

[A]
- **Bake** gets four steps: uplift + stream power (layout), Priority-Flood+ε with lake records, a vector river network with a monotone profile, parametric glacial and coastal terms. All CPU, deterministic, Gameplay Output. No thermal pass at 10 km cells.
- **Climate** is needed twice: an **annual** precipitation and temperature map as a Bake input (discharge, endorheic lakes, snow line), and a **seasonal** factor as a pure function moving river and lake levels. Weather stays out of hydrology.
- **Local visual**: GPU erosion detail, foam, wet shores, puddles; none feeds `Liquid`, which answers from lake records and `RiverField`.
- **ADR 0029**: river and lake geometry are Gameplay Output (buoyancy, collision, saves); flow maps and foam are Visual Output.
- **Budget**: about 37 MB per body (height + network) plus lakes; bake of minutes to hours, to measure first.
- **Tests**: golden map hash after N steps on both platforms; river surface never rises downstream at three Detail Levels; lake cells at or below level.

## 13. Open questions for the maintainer

1. **Map resolution.** 1024² plus option B (recommended), 2048² (4× a step), or finer near a landing site?
2. **Bake time.** First visit with a loading state (recommended), pre-baked at cook time, or a fast low-quality mode? Depends on your tolerance for a wait per body.
3. **Estimate before bake.** Not ready until baked (recommended); a two-tier bake (128² far as a deterministic downsample, 1024² near); or noise only.
4. **Climate before hydrology.** Split Climate into an annual input and a seasonal function? Recommended: yes.
5. **Endorheic lakes.** Shrink or dry in arid basins (needs evaporation; recommended) or always fill to the spill?
6. **Rivers as Gameplay.** If boats, fords and swimming matter, rivers are DetMath end to end (recommended), at the cost of a spatial index and tests.
7. **Seasonal level and floods.** Pure function only (recommended), or a later local sim for canals and dams?
8. **Waterfalls and deltas.** Waterfalls at hard-rock steps first (recommended); deltas later.
9. **Tributary depth.** Which orders get `Liquid` (recommended: down to about 10 m wide) and which are only valleys?
10. **Runoff.** Earth-like by default (about 0.27 m a year), derived by physics for other bodies (ADR 0023), with a Recipe override?
11. **Thermal erosion.** Drop it from the body map (recommended) and keep it for chunk detail, changing terrain.md?
12. **Glacial and Reference Set.** Parametric U valleys now (recommended)? Which rivers, deltas and lakes form the target table?
