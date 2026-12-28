# Climate and weather

Status: temperature and seasons (W4a, [results](../plans/worlds-results-climate.md)), wind and rain (W4b, [results](../plans/worlds-results-rain.md)) built, the rest designed. The Worlds phase builds Climate; M4 builds the weather core and wind; a later Weather look phase builds the drawing ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Procedural` (folders `Climate` and `Weather`, headless, runs on the Dedicated Server), with seams in `Universe`

**Climate** is a body's long-run weather, computed once in the Bake. **Weather** is what happens on top of it at a moment, a pure function of Seed, position and Universe Time ([ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md)). The Bake pipeline is in [planet-bake.md](planet-bake.md); drawing is in [atmosphere-and-sky.md](atmosphere-and-sky.md). Particles are in [particles.md](particles.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Climate | Zonal seasonal energy-balance model, winds by rule and wind-advected moisture on a 256² grid per cube face | Cheap: at 256² temperatures take 24 ms and rain 0.4 s on 4 threads, and enough for biomes and storm statistics ([planet-climate.md](../research/planet-climate.md)) |
| Seasons | A pure function of time: one wave a year. A second for high tilt or eccentricity was dropped in W4a: a check reports such bodies instead | No per-season Bake, and two layers less for bodies few games have |
| Weather | Closed-form Weather Systems on a seeded lattice, reading a statistics map. No Markov chains | Bounded cost at any time; a save at day 9000 costs the same ([procedural-weather.md](../research/procedural-weather.md)) |
| Gameplay fields | Wind, temperature, precipitation kind and rate, lightning, fog visibility, wetness, snow depth | Gameplay and the Authority read them; Gameplay Output (ADR 0029) |
| Clock | Universe Time only; warp for faster days | One clock ([gameplay.md](gameplay.md)) |
| Replication | Weather Overrides and `LightningStrike` events only | No weather bandwidth |
| Accumulated state | Windowed integral of the function | No history to save or sync |
| Wind | `IAtmosphere.Wind(position, altitude, time)` is Gameplay Output; the GPU wind map is Visual Output | Foliage, clouds and particles stay cheap; gameplay stays exact |
| Made to order | `BodyRecipe.Temperate with { … }`; what is set wins, and checks report it ([body-recipes.md](body-recipes.md)) | ADR 0023 |

## Climate

- **Annual Bake pass.** The Bake runs the model once for the year and stores per cell: mean and yearly wave of temperature, rain and runoff (built), then storm statistics. These fields set Biomes and Weather, so they are Gameplay Output with golden hashes.
- **Temperature** (built): see [below](#temperature-and-seasons).
- **Wind and rain** (built): see [below](#wind-and-rain).
- **Time of day** is a separate cheap term from Rails.
- **Statistics map.** Weather reads storm-track bands, system frequency, wet-day odds and convective potential. Biomes read temperature and precipitation, not latitude.
- **Not in v1.** No ocean currents, no monsoon, no flow from day to night on tidally locked bodies.

## Temperature and seasons

Built in `CaelithasEngine.Procedural.Climate`; formulas and constants are in the types' docs.

| Part | What it does |
| --- | --- |
| `BodyOrbit` | What the body's place means: light, eccentricity, tilt, when midsummer falls, day and year. `BodyOrbit.Of` reads it from a Star System's Rails; a moon has its planet's light and year |
| `BodyNature` | Mass, air and sea: what the Recipe sets, the rest derived from mass, light and Seed |
| `EnergyBalance` | A year's temperatures in 90 bands of latitude, over land and over sea |
| `ClimateStage`, `body-climate` | From bands to cells: layers `temperature`, `season-cosine`, `season-sine` |
| `BodyClimate` | The reader: temperature at a place, height and time of year |

- **The balance** follows North and Coakley 1979: little heat stored on land, much at sea, exchange between the two and between latitudes. What is lost to space goes with the fourth power of the temperature, through grey air, where North has a straight line: the Recipe's range from −120 to 120 °C, and airless rock, lie far outside the line's.
- **A mean that is asked for is met by the greenhouse:** the air gets whatever it takes. So the two states that ice allows under the same light, warm and frozen, don't compete, as each has its own mean. Ice is settled before the seasons and then stays, or over a long year it would grow or melt past any correction. Without a mean asked for the balance starts warm.
- **Heights:** the layers hold for height 0. A reader takes off 6.5 K for each km, more or less with gravity, and nothing without air. So fine ground, and ground that erosion lowers, is right without a new Climate. The mean is the ground's: height 0 is warmer by what the land stands above it, some 30 K on a body that is nearly all land. **After erosion** the land is lower, so `body-erosion` makes the shift again, and the mean holds.
- **Land and sea in a cell** are mixed by how much sea lies within about 0.14 radii, 900 km on Earth. Continents get hot summers and cold winters, coasts don't.
- **The season comes from Universe Time** through the Rails (`BodyClimate.SeasonAt`), 0 when the body is nearest to its star.
- **Air and sea without a Recipe's word.** With an orbit: light against the fourth power of the escape speed says whether air stays (Zahnle and Catling 2017), the mass and the Seed how much; the Seed picks a temperate, dry or ocean world, or none if the light would boil it. In the Habitable Zone such a body has the greenhouse that keeps its sea open, as the zone's own outer limit assumes, and one Seed in eight is frozen all the same. **Without an orbit** nothing is known of the place, so light, air and sea are Earth's.

**Limits.** By latitude and distance to the sea only: no currents, no monsoon, no cold east coasts. No clouds that answer to the climate, and no runaway greenhouse: a body with too much light is just hot. Bodies that keep one face to their star, or turn less than ten times a year, tilt beyond 60° or have an eccentricity over 0.3 get temperatures, and `BodyRecipe.Check` calls them `Unmet`. Most rocky bodies of red dwarfs keep one face to them, and red dwarfs are the most common stars.

## Wind and rain

| Part | What it does |
| --- | --- |
| `Winds` | Prevailing wind near the ground, eight times a year; rebuilt from the map in some ms, so it is not a layer |
| `CoolSeas` | Where the trades leave cold water before a coast |
| `SphereWaves` | The seas' outline as smooth waves over the sphere, which the highs follow |
| `AirMoisture` | Carries water with the wind until what rises over each cell is what falls or leaves |
| `RainStage`, `body-rain` | Layers `rain` and `runoff`, metres of water a year of 365.25 days |
| `BodyClimate` | The reader: `RainAt`, `RunoffAt`, and `EvaporationAt`, what a lake or wet ground loses in a year, for dry basins (W5g) |

- **Belts.** Easterlies, westerlies and polar easterlies by the distance from where the trades meet, which follows the warmest latitude a third of the way. Their number goes with the root of spin × radius over the root of gravity: 3 to a pole on Earth, 1 to 7 elsewhere, blended in between.
- **The belts lean to the half with more land,** by at most 8°, or a quarter of a belt where that is less, and not at all without a sea or without land. On Earth the trades meet some 6° north, as the northern half is the warmer one ([Schneider et al. 2014](https://www.nature.com/articles/nature13636)). Why it is that half has to do with ocean heat and the shape of coasts, which the model lacks: **land is a stand-in, fitted to Earth alone**.
- **Cool seas.** Trades push a wide sea's warm water to the west. Cold water comes up before a long coast in its east, and along the equator, where the trades of both sides pull the sea apart. Less rises from it, and air over it is held down, so hardly any rain falls there. It takes a coast of 5 to 11° from north to south (550 to 1,200 km on Earth), at the equator of 3° and more, and open sea to its west: islands and narrow seas stay warm. Lengths are angles along parallels, so no cube face can show. A body with one belt has none.
- **Storms** mix wet air towards the poles, most at 1.6 belts from half way between the equator and where the trades meet.
- **Highs over the sea, lows over land.** Belts alone make every coast on one latitude alike. The flow round the highs brings warm wet air to east coasts and dry air to west coasts near 30°. It follows spherical harmonics of the seas' outline up to degree 12, which know nothing of the cube; means of neighbouring cells bent the wind along the faces' edges.
- **Water in the air.** The sea fills it, land gives back what it can (Turc and Pike, from the degrees above freezing after Holdridge), and it rains the more the wetter the air is. Cold and high air holds less, so slopes that face the wind are wet and what lies behind is dry. It sees the ground as means over 80 km, not over cells: a small body has Earth's heights on far shorter slopes. Neither these means nor a cell's slope hang on how the cells lie ([why](../plans/worlds-results-rain.md#the-cubes-edges)). Flow towards a pole rains more; air that is nearly dry rains only where the ground climbs.
- **No order of cells.** The plan had a fixed sweep with a rule for the faces' edges. Instead every round reads only the last round's values, and coarser maps settle what would take many rounds (multigrid). So there is no edge rule that could show. It goes on until what rises and what falls agree within 0.1%: 5 to 8 rounds a season on a body like Earth, up to 40 on odd ones. Mixing also crosses the cells' corners: with four sides alone it is a third too weak in one direction near the cube's corners.
- **The light on the sea sets a limit:** it could lift 3.1 m a year on Earth, where 1.3 rise. Without it a hot sea, or a puddle under dry air, would water a whole body.
- **`Rainfall` is met exactly.** Up to twice what the sea gives by itself the pattern stays the sea's. More than that, and any rain without a sea, falls as if all ground were wet, or a small sea's few coasts would drown. The report calls rain without a sea, or more than the light could lift from all of the body, `BrokenByPin`, also when `RainFactor` raises it so far; without air none falls, and that is `Unmet`.
- **No cell gets more than 12 times the mean,** or 30 m where that is more: Earth's wettest places have some 12 m, 12 times its mean. What a cell would get beyond it goes to the others, each as much more as it has, so the mean stays ([how often](../plans/worlds-results-rain.md#a-ceiling)).
- **`runoff` counts every cell as land,** the sea's too: fine ground moves coasts a little. On frozen ground all snow is runoff.
- **It is worked out on the finished ground,** after erosion. The rivers at work before it get a rain of their own, on 64² cells ([planet-drainage.md](planet-drainage.md#erosion)).

**Limits.** No monsoon, so Arabia gets far too much rain; rainforests inside continents get some two thirds of theirs. No currents but for the cool seas. Every strength is fitted to Earth's rain ([how well](../plans/worlds-results-rain.md#against-earth)); where a rule acts comes from the body's own belts, coasts and spin. Over a sea without land rain depends on the latitude alone. Bodies that keep one face to their star get one belt with trades to the warmest latitude, not a wind from night to day; `ClimateModel` is `Unmet` for them already.

## Weather Systems and Weather Kinds

- A **Weather Kind** is an entry in the body's list: how a kind of system spawns, moves, grows and fades. Earthlike has fronts and lows, and convective cells. Cyclones, dust storms and ash are later entries through the same hook.
- A **Weather System** is a closed-form moving object: each (track cell, time bucket) hashes to zero or more systems with birth point, velocity, lifetime and radius, and one rise-plateau-decay envelope. A query visits the buckets whose systems can reach the point.
- Convective cells use a jittered grid below the body map's resolution and peak by local solar time.
- Sizes and lifetimes are Recipe values with game-friendly defaults: fronts last 6 to 12 hours.
- Terrain wind effects (channelling, sea breeze, katabatic) come from the body map only.

## Wind

- **Layers.** Climate's prevailing wind (`Winds`), plus Weather Systems, plus terrain effects, plus turbulence (a cheap spectral sum), scaled by height with a roughness profile.
- **Gameplay wind** is `IAtmosphere.Wind`: exact, `DetMath`, read by the glider's thermals, boats, projectiles and audio. Particles read only the GPU wind map ([particles.md](particles.md)).
- **GPU wind map** is derived from it each frame near the camera and is Visual Output. Foliage ([foliage.md](foliage.md)), clouds and particles read it. `Renderer.Wind` stays only as an override for tests and fixed scenes.
- **Water** receives smoothed wind, fetch and storm age from the same Weather Systems ([water.md](water.md)). Swell comes from the storm list.

## Gameplay fields and accumulated state

- `Weather.At(position, time)` returns a `WeatherSample`: wind, temperature, precipitation kind and rate, fog visibility, wetness and snow depth. It is public, allocation-free and callable from any thread.
- **Wetness and snow depth** are a windowed integral: 8 to 16 past samples, decayed, cached per Surface Chunk, Overrides included. Snow depth slows movement and footing. It never deforms collision.
- **Per-client detail**, such as drawn puddles, decays on each client and is Visual Output.

## Weather Overrides, lightning and forecasts

- A `WeatherOverride` (ECS component) holds area, ramp in and out, and target kind and strength. It blends into the function and its integrals, and replicates like any component.
- **Lightning.** Strike time and point are pure. The Authority resolves metal attraction and replicates a `LightningStrike` event. Clients draw it.
- **Forecasts** are `Weather.At` with a later time. Overrides appear once started. Fuzzing them for players is the game's choice.

## Time and warp

Weather runs on Universe Time. Games warp it for faster days. Above about 60x warp, weather falls back to climatology: statistics without individual systems, so nothing flickers.

## Presets and Recipe inputs

- Recipe inputs: tilt, spin, pressure, ocean share, rainfall and Storminess. Flux comes from Rails; the rest is derived (derived values follow [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
- Unusual values are honoured and reported, never clamped or refused ([body-recipes.md](body-recipes.md#what-a-check-may-say)).
- Starting points are C# values built from measured parameters (`BodyRecipe.Temperate with { … }`). No real-world maps ship.
- Each layer has its own hashed seed. Hand edits are painted masks and splines in the Recipe. The Recipe carries the ADR 0028 format.

## Debug Views

Temperature, precipitation and wind vectors, beside the Bake's biome, drainage, plates and crater-age views. Each shows the Gameplay field, not the drawn result.

## Later: other bodies

Recorded, not built: Mars global dust storm as a seeded yearly toggle (about a third of years); Venus lightning as a preset flag, default off and documented as disputed; gas giants sky-only; tidal heating an authored number first; Pluto and Triton nitrogen pressure fixed per preset; thin-air audio filtering belongs to [audio.md](audio.md). Each preset brings its own Weather Kind and Reference Set.

## Tests

- Golden hashes of every Gameplay field on Windows and Linux. A change bumps the Version.
- Property tests: a forecast equals a live sample; Overrides appear in wetness and snow integrals; `Weather.At` allocates nothing; fields stay in bounds; the warp fallback is continuous at its threshold.
- Visual Output: invariants and the Preview drift bound only.

## Open questions

- Measured cost of `Weather.At` per sample and per chunk integral, which sets how many sample points a chunk may use.
- Whether the climatology fallback needs a blend band around 60x warp.
