# Worlds sessions: plates, Climate, drainage and erosion

Status: **proposed**, W3a ([results](worlds-results-plates.md)), W4a ([results](worlds-results-climate.md)), W4b ([results](worlds-results-rain.md)), W5a ([results](worlds-results-drainage.md)) and W5b ([results](worlds-results-erosion.md)) done, W3b begun ([results](worlds-results-stamps.md)) · Session briefs W3a to W5c, then W3b, of the [Worlds phase](worlds.md). Rules every session follows: [worlds-order.md](worlds-order.md#how-sessions-run).

Every slice here adds one stage to the Bake, headless, in `Procedural`, and inherits seven rules:

- **Arithmetic:** Gameplay Output under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md): `[Deterministic]` code, `DetMath`, fixed visiting order, ties by cell index, a fixed number of iterations and never "until converged". No parallel floating-point sums; areas add as integers.
- **Tests:** a golden hash at 64² a face in the PR tier (24,576 cells [calc]), and at 256² with the `Slow` trait. The properties named below run at 64².
- **To look at:** Preview draws the stage's layer as a map and as a Contact Sheet over eight Seeds.
- **Seeds:** the stage reads its own named Seed, so a change here never moves an earlier stage.
- **Any body:** the slice adds its checks to the [Seed corpus](../design/planet-runtime.md#every-seed-works). It never throws.
- **Made to order:** its parameters join `BodyRecipe` in the same change, and the starting points and `BodyScreen` too once W2i and W2f have landed; until then those two pick them up. A set value wins and is measured on the finished body. The stage can be left out or replaced ([body-recipes.md](../design/body-recipes.md)).
- **Runtime:** measured in the running game with W2f's run, not alone. The three waits still hold, the stage keeps its share of a region's [6 s](worlds.md#budgets), no pause point comes later than 0.5 s, and play stays as smooth as W2f's baseline. Until W2f has landed, the stage is timed with play's threads in the Bench.

## W3a. Plates

- **Goal:** continents, ocean basins and mountain belts that come from plates and not from noise, with the share of ocean the Recipe asks for.
- **Scope:** a tectonics stage behind an interface that later styles can fill ([planet-landforms.md](../research/planet-landforms.md) section 1): Voronoi plates with ragged edges, continental or oceanic; belts where they collide, rifts where they part; today's noise as variation inside. Sea level is solved from the ocean fraction by counting cells. Preview: the terrain map learns the new layers. Docs: `planet-bake.md`.
- **Research:** done, [real-land.md](../research/real-land.md): Earth's heights, belts, shelves and coasts, ten marks of a real map, and [this slice's targets](../research/real-land.md#targets-for-w3a). Not found: how arcs lie to trenches, from a source we could read.
- **Plates differ in size**, the largest at least 20 times the smallest, and their edges bend. Belts swell, thin and break along an edge, and some edges have none. Shelves are narrow beside young belts and wide elsewhere.
- **Done when:** the ocean share is within one percentage point of the Recipe's [A]; with Earth's settings the heights, plates, shelves and coasts meet the targets, and the relief of belts is left to W5b; belts follow plate borders; the maintainer approves the Contact Sheet of eight Seeds, beside the Reference Set, as "worlds, not noise"; the shape tier, to which plates belong, stays within 1 s.
- **Tests:** ocean share and the two peaks as properties over 100 Seeds (`Slow`); changing the ocean fraction moves no plate.
- **Not here:** hotspot chains and old orogens, which are large Stamps (W3b).
- **Depends on:** W2b · **Laptop:** B · **Look:** Ref, OK · **Days:** 4.

## W4. Climate

Order: height, Climate from the uneroded height, erosion, Biomes ([planet-climate.md](../research/planet-climate.md) section 12). A second pass on eroded height stays out until a map shows the need.

### W4a. A body's air and sea, temperature and seasons

- **Goal:** each place knows its mean temperature and yearly swing, from the star, tilt, orbit and height.
- **Scope:** a generated body has a mass, radius, orbit and spin but no air or sea, so this slice derives air pressure, ocean share and [family](../design/planet-runtime.md#which-bodies) for any rocky body, from its mass, the light it gets and its Seed. A game may set each, and the mean temperature too: the balance is then solved for that mean. `Procedural/Climate`: the seasonal energy balance per latitude band; the mean and first harmonic per cell on 256²; correction for height at read time; the Recipe's Climate inputs with the starting points `Temperate`, `Desert`, `Ocean` and `Frozen`, and the first checks (reported, never clamped, [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)). Star flux and tilt come from the body's Rails. Docs: `climate-and-weather.md`.
- **Research first:** how the ocean mask from W3a or the noise stage damps the swing; which inputs the sample's generated system already fixes (its tilt is drawn from the Seed).
- **Done when:** Earth's inputs give the research's values within a stated tolerance: 341.4 W/m² mean insolation, a peak near 27 °C close to the equator, below 0 °C poleward of about 60°, about 59 °C between equator and pole; the season follows Universe Time without a new Bake; tilt from 0 to 90° and slow or fast spin give finite, ordered temperatures; on Earth's orbit, a pinned mean of −60 or 55 °C is met within 1 °C [A] after the correction for height and reported as `BrokenByPin`; with `Frozen`, no month anywhere is above freezing.
- **Tests:** those values as theory rows; more flux never cools the body; the hemispheres' seasons are opposite.
- **Depends on:** W2b · **Laptop:** B · **Days:** 4.

### W4b. Wind and rain

- **Goal:** rain falls where wind brings it: wet windward slopes, rain shadows, dry belts near 15 to 35°, wet storm tracks.
- **Scope:** `Procedural/Climate`: prevailing winds from the rule table by spin; moisture picked up over sea and carried over the 256² grid (without an order of cells, unlike planned), lifted by hills; annual rain, evaporation, and the runoff left for rivers; the `Rainfall` parameter. Debug pictures through Preview: temperature, rain, wind. Docs: `climate-and-weather.md`.
- **Research first:** the sweep's order across cube-face edges, so no face border shows; an evaporation formula from W4a's fields for W5g's dry basins.
- **Done when:** on `Temperate`, zonal mean rain has its peak near the equator, lows in the subtropics and a second peak in the middle latitudes; the lee of a test ridge gets less rain than its windward side; mean land runoff lies within a factor of two of the 0.27 m a year behind the research's river widths [A]; no cube edge shows in the picture.
- **Tests:** the ridge as a fixture; water is conserved: rain plus what stays in the air equals what evaporated; a lower `Rainfall` never adds rain in total.
- **Not here:** storm statistics (M4's weather core).
- **Depends on:** W3a, W4a · **Laptop:** B · **Days:** 3.

## W5. Drainage

### W5a. Routing and lakes

- **Goal:** every land cell knows where its water goes, and every hollow is a lake record.
- **Scope:** a flood over the basins of hollows, not over every cell, in the order of height, then cell index, and large catchments cut into parts that run in parallel, both as in [W0a](worlds-results-bake.md#time-per-stage) (the research's insertion counter would depend on the order cells are listed in), flow direction by true distance on the sphere, accumulation in integer units in topological order; lake records with level, spill cell and outlet; the original heights stay in the map. Ocean cells are the outlets; a body without an ocean drains to its lowest cell. Docs: `planet-bake.md`.
- **Research first:** the fixed small perturbation that keeps rivers from following the grid's eight directions ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 11), and which of the outputs a running game needs in memory after the Bake.
- **Done when:** from every land cell the flow reaches an ocean cell or a lake's outlet, with no loops, across face edges and corners; the area arriving at the outlets equals the land area exactly; one pass at 256² takes no longer than in W0a.
- **Tests:** those two as properties; equal sills give the same outlet for any order in which the cells are listed; a rotated fixture basin over a cube corner drains like one inside a face.
- **Depends on:** W2b · **Laptop:** B · **Days:** 4.

### W5b. Erosion of the whole body, coarse

- **Goal:** the coarse map gets valleys that lead to the sea and mountains with ridges, shaped by the rain that falls on them. It fixes where every large river runs, for good.
- **Scope:** implicit stream-power erosion on 256² with W0a's step count and size, started from the 64² result if W0a found that it helps; uplift from W3a's belts, discharge from W4b's runoff, routing from W5a in each step; an erodibility layer from the plates, so hard rock leaves steps that W5d can mark as waterfalls (the design's Body Map lists no such layer yet). Docs: `planet-bake.md`, with the measured time per stage.
- **Research:** done, [real-land.md](../research/real-land.md): slope, relief and heights by kind of land, how slope falls with drained area, and [the targets](../research/real-land.md#targets-for-w5b-and-w5c) hardness is set by. Measure W0b's way, by kind of land and with the spread, not the mean alone.
- **Done when:** the coarse map is ready within 5 s in the running game, with play's threads; on a small fixture run to steady state, slope falls with drained area by the exponent the solver's parameters predict (the body itself stops earlier, so it is not held to that); the maintainer approves the before and after maps and the body at `orbit`, on the home Seed and on four nobody picked; the hollows left on land are few enough to be lakes and not noise, counted; with Earth's settings, slopes and the relief of belts, both at 39 km cells, meet the targets. Mountains with the right coarse slopes look flat from `orbit` until finer ground or shadows come ([#374](https://github.com/ShyRed/CaelithasEngine/issues/374)); slopes aren't raised for that.
- **Tests:** no cell ends below its receiver; doubling rain never makes valleys shallower on a fixture ridge; the golden hash after the chosen number of steps.
- **If the time misses:** risk 1's levers in their order, then the maintainer. Never by cooking.
- **Depends on:** W1c (the `orbit` stop), W2c (the coarse map as ground), W3a, W4b, W5a · **Laptop:** B, C · **Look:** Ref, OK · **Days:** 4.

### W5c. Erosion of a region, fine

- **Goal:** the ground where someone lands has the ridges and side valleys the coarse map is too coarse for.
- **From W5b:** start from layer `goal`, not from `height`, which is worn already; balance push and cutting as `Erosion` does, which needs no number of steps in years and lets no dry peak grow; cut no fine cell below the sea and leave those beside it alone, so the shore stays one line; rivers carry the finished ground's `runoff`.
- **Scope:** the same erosion on a region's grid, with the rules for an edge, and for a large river's course, that W0b settled; the water entering from outside comes from the coarse map; lakes that span regions keep the coarse map's level; W2d's chain gets the stage after its simple one, which stays as the ground a failed solve falls back to; the stage states the most it changes heights, at all and between cells up to four apart (`ChangeLimit`), is held to it, and the Level Error adds that. Exact ground is coarse ground and that change ([exact-ground.md](../design/exact-ground.md#how-a-region-is-made)): measure slopes, hollows and shores on the Surface, not on the solve's cells. **Land stays land and sea stays sea,** or the coast jumps when a region arrives: a tenth of it by over 35 pixels at `orbit` with a stand-in that let low land sink, by over 4 with one that didn't ([results](worlds-results-ground.md#w2e-fine-ground-replaces-coarse-drawn)). Docs: `planet-bake.md`, `planet-runtime.md`.
- **Research first:** how to hold back peaks in very dry mountains, which rise up to 7.7 km too high in W0b, without flattening wet ground ([#386](https://github.com/ShyRed/CaelithasEngine/issues/386)); what closes or drains the hollows that mixing makes ([#387](https://github.com/ShyRed/CaelithasEngine/issues/387)). On Earth the most is 2.7 km, and 0.014% of cells pass 1.4 km; measure [as there](../research/real-land.md#peaks-above-the-coarse-map-386), not as W0b did.
- **Measure edges as W0b did:** contrast, roughness by row and the step across, against a control with shifted regions, each with a fault it must catch ([results](worlds-results-regions.md#edges)).
- **Done when:** slopes and peaks at 10 km cells meet [the targets](../research/real-land.md#targets-for-w5b-and-w5c); erosion of a region takes at most 4 s on one thread, a corner's four solves at most 6 s on 4 threads (they run one after another, each on all four, so the stage must share its loops), and landing stays within 15 s in the running game; the descent clip still shows no outline moving over 2 pixels [A]; a walk across a region's edge shows no line in slope, drainage or colour; the maintainer approves ground and `orbit` with nine regions done, on the home Seed and two others.
- **Tests:** nine regions in shuffled order give the same golden hashes; every region that shares a place holds equal heights there; no lake lies in the mixed band unless the coarse map holds it; all water the coarse map sends into a region leaves it or ends in a lake.
- **If it misses:** a coarser region, then less change in height (risk 4). After this slice the region's shape and size are fixed, since every river and saved place depends on them.
- **Depends on:** W2f, W5b · **Laptop:** B, C · **Look:** OK · **Days:** 4.

## W3b. Stamps

The first [Landforms as building blocks](../design/body-landforms.md), after W5d. Large Stamps change the height before Climate and erosion, so every river, rain map and Biome of a body that asks for them moves. A body that asks for none keeps every bit, the home among them, so no approval is void and the slice can move in the order.

- **Goal:** hotspot chains and old orogens in the Bake, and one small kind, a volcanic cone, placed per Node, to prove the path the Moon's craters will need.
- **Scope:** placement from a hash of kind and grid cell; operators in (age, id) order, each with its `Bounds` rule; a Recipe says how much there is of each kind, none unless asked, and can pin a Landform by name and place; how a random world asks for them; where small Stamps may not lie (held rivers, lakes, shores); a row per kind in `BodyScreen` and a volcanic example body in the sample. Large Stamps go into the shape tier and the coarse map, so a region sees them through the coarse map alone. Docs: `body-landforms.md`, `planet-bake.md`.
- **Research first:** a Reference Set in numbers for the three kinds ([planet-landforms.md](../research/planet-landforms.md)).
- **Done when:** a pin survives a new Bake; the cone is seen on the ground; `Bounds` for 5,000 Nodes, about one selection's worth, are timed with and without Stamps; every golden hash of bodies without Stamps is unchanged; the maintainer approves the volcanic world from orbit and on the ground.
- **Tests:** shuffled Stamps give equal output; `Bounds` hold every sample with Stamps in it.
- **Depends on:** W2f, W5d · **Laptop:** B · **Look:** Ref, OK · **Days:** 4.
