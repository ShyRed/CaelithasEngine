# Climate and weather

Status: designed, not built. The Worlds phase builds Climate; M4 builds the weather core and wind; a later Weather look phase builds the drawing ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Procedural` (folders `Climate` and `Weather`, headless, runs on the Dedicated Server), with seams in `Universe`

**Climate** is a body's long-run weather, computed once in the Bake. **Weather** is what happens on top of it at a moment, a pure function of Seed, position and Universe Time ([ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md)). The Bake pipeline is in [planet-bake.md](planet-bake.md); drawing is in [atmosphere-and-sky.md](atmosphere-and-sky.md). Particles are in [particles.md](particles.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Climate | Zonal seasonal energy-balance model, a rule table and wind-advected moisture on a 256² grid per cube face | Cheap: at 256² the balance takes about 10 ms and the moisture 0.2 to 0.35 s on 4 threads ([W0a](../plans/worlds-results-bake.md#time-per-stage)), and enough for biomes and storm statistics ([planet-climate.md](../research/planet-climate.md)) |
| Seasons | A pure function of time: first harmonic, plus a second for high tilt or eccentricity | No per-season Bake |
| Weather | Closed-form Weather Systems on a seeded lattice, reading a statistics map. No Markov chains | Bounded cost at any time; a save at day 9000 costs the same ([procedural-weather.md](../research/procedural-weather.md)) |
| Gameplay fields | Wind, temperature, precipitation kind and rate, lightning, fog visibility, wetness, snow depth | Gameplay and the Authority read them; Gameplay Output (ADR 0029) |
| Clock | Universe Time only; warp for faster days | One clock ([gameplay.md](gameplay.md)) |
| Replication | Weather Overrides and `LightningStrike` events only | No weather bandwidth |
| Accumulated state | Windowed integral of the function | No history to save or sync |
| Wind | `IAtmosphere.Wind(position, altitude, time)` is Gameplay Output; the GPU wind map is Visual Output | Foliage, clouds and particles stay cheap; gameplay stays exact |
| Made to order | `BodyRecipe.Temperate with { … }`; what is set wins, and checks report it ([body-recipes.md](body-recipes.md)) | ADR 0023 |

## Climate

- **Annual Bake pass.** The Bake runs the model once for the year and stores per cell: mean and range of temperature, precipitation, wind and storm statistics. These fields set Biomes and Weather, so they are Gameplay Output with golden hashes.
- **Energy balance.** Insolation comes from Rails (star direction, tilt, eccentricity), so the sky and the climate share one clock. Zonal bands exchange heat by diffusion. The Recipe names the ice-albedo branch; the default is derived from the flux.
- **Moisture.** Prevailing wind from a rule table (circulation cells by spin and pressure) advects moisture over the 256² grid. Hills lift it (orographic uplift). The result is corrected for height at full resolution.
- **Seasonal function.** Annual means plus the first harmonic of the year; a second harmonic when tilt or eccentricity is high. Time of day is a separate cheap term from Rails.
- **Statistics map.** Weather reads storm-track bands, system frequency, wet-day odds and convective potential. Biomes read temperature and precipitation, not latitude.
- **Not in v1.** No ocean currents, no monsoon. Tidally locked bodies fit the table shape but are not built.

## Weather Systems and Weather Kinds

- A **Weather Kind** is an entry in the body's list: how a kind of system spawns, moves, grows and fades. Earthlike has fronts and lows, and convective cells. Cyclones, dust storms and ash are later entries through the same hook.
- A **Weather System** is a closed-form moving object: each (track cell, time bucket) hashes to zero or more systems with birth point, velocity, lifetime and radius, and one rise-plateau-decay envelope. A query visits the buckets whose systems can reach the point.
- Convective cells use a jittered grid below the body map's resolution and peak by local solar time.
- Sizes and lifetimes are Recipe values with game-friendly defaults: fronts last 6 to 12 hours.
- Terrain wind effects (channelling, sea breeze, katabatic) come from the body map only.

## Wind

- **Layers.** Climate's prevailing table, plus Weather Systems, plus terrain effects, plus turbulence (a cheap spectral sum), scaled by height with a roughness profile.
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
