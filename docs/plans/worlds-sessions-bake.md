# Worlds sessions: plates, Climate, drainage and rivers

Status: **proposed**, none started · Session briefs W3a to W5c, with W3b, of the [Worlds phase](worlds.md). Rules every session follows: [worlds-order.md](worlds-order.md#how-sessions-run).

Every slice here adds one stage to the Bake, headless, in `Procedural`, and inherits four rules:

- **Arithmetic:** Gameplay Output under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md): `[Deterministic]` code, `DetMath`, fixed visiting order, ties by cell index, a fixed number of iterations and never "until converged". No parallel floating-point sums; areas add as integers.
- **Tests:** a golden hash at 64² a face in the PR tier (24,576 cells [calc]), at 256² with the `Slow` trait, and at 1024² too once W2b shows that the nightly can afford it. The properties named below run at 64².
- **To look at:** Preview draws the stage's layer as a map and as a Contact Sheet over eight Seeds.
- **Seeds:** the stage reads its own named Seed, so a change here never moves an earlier stage.

## W3a. Plates

- **Goal:** continents, ocean basins and mountain belts that come from plates and not from noise, with the share of ocean the Recipe asks for.
- **Scope:** a tectonics stage behind an interface that later styles can fill ([planet-landforms.md](../research/planet-landforms.md) section 1): Voronoi plates with ragged edges, continental or oceanic; belts where they collide, rifts where they part; today's noise as variation inside. Sea level is solved from the ocean fraction by counting cells. Preview: the terrain map learns the new layers. Docs: `planet-bake.md`.
- **Research first:** a Reference Set in numbers: Earth's distribution of heights with its two peaks, belt widths and heights, shelf widths, from public-domain data.
- **Done when:** the ocean share is within one percentage point of the Recipe's [A]; the heights show two peaks at the measured levels; belts follow plate borders; the maintainer approves the Contact Sheet of eight Seeds as "worlds, not noise"; the stage fits its share of W0's time.
- **Tests:** ocean share and the two peaks as properties over 100 Seeds (`Slow`); changing the ocean fraction moves no plate.
- **Not here:** hotspot chains and old orogens, which are large Stamps (W3b).
- **Depends on:** W2b · **Laptop:** – · **Look:** Ref, OK · **Days:** 4.

## W4. Climate

Order: height, Climate from the uneroded height, erosion, Biomes ([planet-climate.md](../research/planet-climate.md) section 12). A second pass on eroded height stays out until a map shows the need.

### W4a. Temperature and seasons

- **Goal:** each place knows its mean temperature and yearly swing, from the star, tilt, orbit and height.
- **Scope:** `Procedural/Climate`: the seasonal energy balance per latitude band; the mean and first harmonic per cell on 256²; correction for height at read time; the Recipe's Climate inputs with `BodyPresets.Earthlike` and the first `Unmet` checks (reported, never clamped, [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)). Star flux and tilt come from the body's Rails. Docs: `climate-and-weather.md`.
- **Research first:** how the ocean mask from W3a or the noise stage damps the swing; which inputs the sample's generated system already fixes (its tilt is drawn from the Seed).
- **Done when:** Earth's inputs give the research's values within a stated tolerance: 341.4 W/m² mean insolation, a peak near 27 °C close to the equator, below 0 °C poleward of about 60°, about 59 °C between equator and pole; the season follows Universe Time without a new Bake.
- **Tests:** those values as theory rows; more flux never cools the body; the hemispheres' seasons are opposite.
- **Depends on:** W2b · **Laptop:** – · **Days:** 3.

### W4b. Wind and rain

- **Goal:** rain falls where wind brings it: wet windward slopes, rain shadows, dry belts near 15 to 35°, wet storm tracks.
- **Scope:** `Procedural/Climate`: prevailing winds from the rule table by spin; moisture picked up over sea and carried over the 256² grid in a fixed order, lifted by hills; annual rain, evaporation, and the runoff left for rivers; the Aridity bias. Debug pictures through Preview: temperature, rain, wind. Docs: `climate-and-weather.md`.
- **Research first:** the sweep's order across cube-face edges, so no face border shows; an evaporation formula from W4a's fields for W5e's dry basins.
- **Done when:** on the Earthlike preset, zonal mean rain has its peak near the equator, lows in the subtropics and a second peak in the middle latitudes; the lee of a test ridge gets less rain than its windward side; mean land runoff lies within a factor of two of the 0.27 m a year behind the research's river widths [A]; no cube edge shows in the picture.
- **Tests:** the ridge as a fixture; water is conserved: rain plus what stays in the air equals what evaporated; more Aridity never adds rain in total.
- **Not here:** storm statistics (M4's weather core).
- **Depends on:** W3a, W4a · **Laptop:** – · **Days:** 3.

## W5. Drainage

### W5a. Routing and lakes

- **Goal:** every land cell knows where its water goes, and every hollow is a lake record.
- **Scope:** Priority-Flood ordered by height, then cell index (the research's insertion counter would depend on the order cells are listed in), flow direction by true distance on the sphere, accumulation in integer units in topological order; lake records with level, spill cell and outlet; the original heights stay in the map. Ocean cells are the outlets; a body without an ocean drains to its lowest cell. Docs: `planet-bake.md`.
- **Research first:** the fixed small perturbation that keeps rivers from following the grid's eight directions ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 11), and which of the outputs a running game needs in memory after the Bake.
- **Done when:** from every land cell the flow reaches an ocean cell or a lake's outlet, with no loops, across face edges and corners; the area arriving at the outlets equals the land area exactly; W0's time holds.
- **Tests:** those two as properties; equal sills give the same outlet for any order in which the cells are listed; a rotated fixture basin over a cube corner drains like one inside a face.
- **Depends on:** W2b (the noise height is enough to build on) · **Laptop:** – · **Days:** 4.

### W5b. Erosion

- **Goal:** valleys lead to the sea and mountains have ridges at map scale, shaped by the rain that falls on them.
- **Scope:** implicit stream-power erosion with W0's step count and size, uplift from W3a's belts, discharge from W4b's runoff, routing from W5a in each step; pause points between steps; an erodibility layer from the plates, so hard rock leaves steps that W5c can mark as waterfalls (the design's Body Map lists no such layer yet). Docs: `planet-bake.md`, with the measured time per stage.
- **Research first:** a Reference Set in numbers: how slope falls with drained area on real rivers, basin shapes, heights of old and young belts.
- **Done when:** the whole Bake to this stage meets the gate on the laptop, measured in the engine and not in the spike; on a small fixture run to steady state, slope falls with drained area by the exponent the solver's parameters predict (the body itself stops earlier, so it is not held to that); the maintainer approves the before and after maps and the baked body at `orbit`; the hollows left on land are few enough to be lakes and not noise, counted.
- **Tests:** no cell ends below its receiver; doubling rain never makes valleys shallower on a fixture ridge; the golden hash after the chosen number of steps.
- **If the time misses the gate:** the levers in W0's order, then the maintainer.
- **Depends on:** W1c (the `orbit` stop), W2c (the baked body), W3a, W4b, W5a · **Laptop:** B, C · **Look:** Ref, OK · **Days:** 4.

### W5c. The River Network

- **Goal:** the drainage becomes rivers: curves with discharge, width, depth and a level that only falls on its way to the sea.
- **Scope:** cells above a discharge threshold become smoothed courses with a parent at each junction; width from `7.2 √Q` metres; the level made monotone from the mouth upwards; drops at hard-rock steps flagged as waterfalls. The smallest river is a Recipe value, 10 m by default, raised if W0's count breaks the memory bar. Preview draws rivers over the height map. Docs: `planet-bake.md`.
- **Meanders are worked out where they are needed,** from the river's id and the distance along it, and never stored. A 10 m river bends about every 110 m, so stored bends would multiply the memory by the number of bends in a 10 km cell.
- **Research first:** a Reference Set of Earth rivers in numbers (width against discharge, meander length, slope); a depth formula, as the research gives only exponents; whether tributaries below a cell are needed, which the research proposes and the design does not.
- **Done when:** every river reaches a sea or a lake; no level rises downstream; discharge adds up at each junction; widths and meander lengths lie in the Reference Set's range; the whole Body Map meets the [memory bar](worlds.md#budgets).
- **Tests:** those as properties; meanders give the same bits whichever Node asks.
- **Depends on:** W5b, and W3b if it is built · **Laptop:** – · **Look:** Ref · **Days:** 4.

## W3b. Stamps

Its place is between W5b and W5c. Large Stamps change the height before Climate and erosion, so every river, rain map and Biome moves with them. After W5c that would void approvals, so the slice is built here or dropped for the phase.

- **Goal:** hotspot chains and old orogens in the Bake, and one small kind, a volcanic cone, placed per Node, to prove the path the Moon's craters will need.
- **Scope:** placement from a hash of kind and grid cell; operators in (age, id) order, each with its `Bounds` rule; a Recipe can pin a Landform by name and place. Docs: `planet-bake.md`.
- **Research first:** a Reference Set in numbers for the three kinds ([planet-landforms.md](../research/planet-landforms.md)).
- **Done when:** a pin survives a new Bake; the cone is seen on the baked body; `Bounds` for 5,000 Nodes, about one selection's worth, are timed with and without Stamps.
- **Tests:** shuffled Stamps give equal output; `Bounds` hold every sample with Stamps in it.
- **Depends on:** W2c, W3a, W5b · **Laptop:** B · **Look:** Ref · **Days:** 4.
