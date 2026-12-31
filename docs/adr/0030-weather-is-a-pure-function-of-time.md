---
status: accepted
---

# Weather is a pure function of Seed, position and Universe Time

Refines [ADR 0006](0006-pure-deterministic-generators.md) and [ADR 0029](0029-exact-determinism-covers-gameplay-output.md). Research: [procedural-weather.md](../research/procedural-weather.md), [weather-rendering.md](../research/weather-rendering.md), [planet-climate.md](../research/planet-climate.md). Design: [climate-and-weather.md](../design/climate-and-weather.md).

Weather is `Weather.At(position, time)`, a pure function of the body's Seed, a position and **Universe Time**. It reads the Bake's climate statistics ([planet-bake.md](../design/planet-bake.md)): storm-track bands, system frequency, wet-day odds and convective potential. It keeps no state and has no clock of its own.

- **Coarse fields are Gameplay Output** under ADR 0029: wind (mean, synoptic, turbulence), temperature, precipitation kind and rate, lightning strike times and points, and fog visibility. They use the restricted arithmetic (`DetMath`) and carry exact golden hashes on Windows and Linux. They join the Generator `Version`.
- **Accumulated state is a windowed integral of that function.** Wetness and snow depth sum 8 to 16 past samples, decayed, and the result is cached per Surface Chunk. Weather Overrides are part of the integrand.
- **Weather Overrides and `LightningStrike` events are the only replicated weather state.** An Override is a small record (area, ramp in and out, target Weather Kind and strength). The Authority resolves what a strike hits, such as metal, and replicates the strike as an event.
- **Drawn detail is Visual Output.** The Weather Map, cloud shapes, rain, puddles and the GPU wind map are built from the Gameplay fields and carry a Look Revision.
- **Warp.** Weather runs on Universe Time. Above about 60x warp, it falls back to climatology, the Bake's statistics without individual Weather Systems.

## Considered options

- **A replicated weather simulation.** Costs bandwidth, a save format and a tick cost, and clients drift. Rejected: nothing in the game needs state that a pure function cannot give.
- **Markov-chain regimes.** The state at step n needs n draws, so a save at day 9000 is expensive. Checkpointed chains jump at anchors. Rejected for the closed-form Weather Systems, which cost a bounded number of hashes at any time.
- **A separate weather clock.** A second clock disagrees with Rails and the Calendar, and needs syncing. Rejected: games warp Universe Time for faster days.
- **Weather as Visual Output only.** Cheapest, but wind, rain and temperature would never reach gameplay, the glider, the boat or a forecast. Rejected.

## Consequences

- Zero bandwidth for weather except Overrides and strikes. A late joiner reads the same function.
- Forecasts are free: `Weather.At` with a later time is the live function. Fuzzing a forecast for players is the game's choice. An Override appears in forecasts once it has started.
- `Weather.At` allocates nothing and runs on any thread, so the simulation, physics and audio read it directly.
- `IAtmosphere.Wind` gains `altitude`: `Wind(position, altitude, time)`. `Renderer.Wind` stays only as an override for tests and fixed scenes. [foliage.md](../design/foliage.md) and [universe.md](../design/universe.md) already say so.
- A change of Gameplay weather output bumps the Version and updates its goldens in the same change.
- Tests check: golden hashes of the Gameplay fields on both OSes; a forecast equals a live sample at the same time; Overrides appear in the integrals; `Weather.At` is allocation-free; Visual Output is checked by invariants and the Preview drift bound only.

## As built (2026-12-31)

The decision stands; three details were settled with M4's weather core ([plan](../plans/m4-weather.md)). The reader is `BodyWeather.At(direction, height, time)`, as `Weather` is its namespace and every other reader of a body takes a direction. Weather Systems stand on rings of latitude that turn at exact rates, not on fixed cells. The storm statistics are worked out from the Climate when a body's weather is made, not baked, and an Override says what to set instead of naming a Weather Kind. Gusts alone don't pass in Universe Time but in the time that bodies move in (`WindTime`), or they would race where a game's days are faster. That is still no clock of the weather's own: `UniverseClock` counts the Ticks anyway, and hands out both.
