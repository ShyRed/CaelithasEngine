# Procedural weather research (CaelithasEngine) - 2026-12

Date: 2026-12-18. Scope: weather as a deterministic function of Seed, position and Universe Time at planet scale: what shipped games do, which closed-form models can be evaluated at any (position, time) without simulating history, wind, precipitation, lightning, accumulated state, overrides, forecasts and networking. It feeds the design doc and ADR for the Climate and Weather layers. Read with [universe.md](../design/universe.md) (Atmosphere seam), [foliage.md](../design/foliage.md) (Wind), [flora-wind.md](flora-wind.md) and [foliage-shading-and-wind.md](foliage-shading-and-wind.md). Per-game detail, scales, wind constants and lightning fits are in [procedural-weather-sources.md](procedural-weather-sources.md).

Checked again on 2026-12-31, before the weather core was built: [what still holds and what doesn't](procedural-weather-sources.md#6-checked-again-2026-12-31). In short: cells must travel with the wind, and no compressed clock is needed.

Legend: [V] verified at the source this session (URL given); [S] secondary source, search summary or fan resource; [M] memory, re-verify; [calc] our arithmetic; [A] our analysis.

## 1. What shipped games do

Detail and sources: companion file, section 1.

- **Streamed simulation:** Microsoft Flight Simulator streams a real forecast model (250 million cells, 60 layers) from meteoblue; nothing is computed on the client [V].
- **2D weather map read by clouds and VFX:** Horizon (overridable by any texture) [S]; Star Citizen (built from planet temperature, humidity and wind, one GPU and CPU sampling API) [V, forum mirror of the official report].
- **Time-bucketed odds:** Breath of the Wild (per-climate odds, a draw every 4 in-game hours) [S, fan wiki only]; Valheim (a draw every 11 min 6 s from per-biome odds) [S, fan datamine]; Minecraft (two independent random timers; a storm about 1.4% of the time) [V, calc].
- **Authored wind plus local emitters:** Ghost of Tsushima: one wind vector, noise-varied magnitude, up to hundreds of summed "vorticles"; no global wind field [V].

Findings:
- No shipped game publishes a stateless planet-scale weather function. The nearest are the time-bucketed draws of Valheim and BotW, both coarse in time and space, and both known only from fan sources. [A]
- Star Citizen's report says its weather map is built "to allow weather to drive VFX, physics, and gameplay" [V, mirror]. That is a stated aim in an R&D section, not a shipped, documented design.
- One hobby project that built weather as a function of world, place and time found its forecast agreed with live weather only 66% of the time, because a cheaper lookup skipped fronts; the fix was one computation for every view [V, weak evidence].

## 2. Deterministic models and evaluating them at any time

The target is `Weather(seed, position, t)` with cost bounded and independent of how far `t` is from zero.

| Model | Closed form at (x, t)? | Cost | Gotcha |
| --- | --- | --- | --- |
| Regime per time bucket: hash(seed, region, floor(t / T)) picks a state | Yes | 1 hash | Steps at bucket edges: blend neighbours over 10 to 25% of T. No persistence unless T is long. |
| Markov chain on regimes | No: the state at step n needs n draws | O(n) | A save at day 9000 makes n huge. |
| Checkpointed chain: draw the state at an anchor every K buckets from the stationary law, then walk at most K steps | Yes, bounded | O(K) | Weather jumps at an anchor. Run two chains offset by K/2 and cross-fade, or anchor only at calm regimes. [A] |
| Renewal process: hashed regime durations, found by walking spawn buckets back | Yes, with a bounded look-back | O(look-back / T) | Needs a maximum duration; cap heavy tails. |
| Advected noise: field = noise(x - D(t)), D the displacement | Yes if D has a closed form | 1 to 3 lookups | D must be the integral of wind over time (section 3). Use double and wrap for large D. |
| Advected noise that evolves (Neyret 2003) | Yes: blend several advected copies that regenerate at zero weight | 2 to 3 lookups | Non-linear steps (abs, threshold) after the blend [S]. |
| Moving analytic objects (fronts, cyclones): each (storm-track cell, time bucket) hashes to zero or more systems with birth point, velocity, lifetime, radius | Yes; visit buckets with birth in [t - max life, t] near x | tens of hashes | Move along a great circle. One envelope (rise, plateau, decay) so intensity is zero at both ends. |
| Convective cells: jittered grid at cell size, time bucket at least one cell life | Yes; 3 time buckets x 9 space cells | about 27 hashes | Advect by a displacement that is continuous across buckets, or cells jump. |

Scales (companion, section 2): thunderstorm cells 30 to 60 minutes [S]; lows about 1000 km [M]. At about 10 km per body-map cell, lows and fronts can read the body map; convective cells must be procedural below it [calc/A]. Convection peaks by local solar time from the Calendar [A].

## 3. Wind

Layers from slow to fast [A]: mean wind from Climate (hours, 10 km grid); synoptic flow around analytic lows and fronts (tens of minutes, 100 km); terrain and mesoscale (sea breeze, katabatic, channelling from the body map; hours, 1 to 10 km); the boundary-layer profile (height only); gusts and turbulence (0.1 to 10 Hz, 1 to 100 m).

- **Log law:** speed scales with ln(z / z0), with Davenport roughness from 0.0002 m (sea) to 1 m (forest) [S]. From 10 m/s at 10 m, 100 m gives 12.1 m/s over sea and 20 over forest [calc]. Waves read the 10 m speed; a sail needs mast height.
- **Turbulence spectrum:** the IEC 61400-1 Kaimal model gives length scales and intensities by height and turbulence class (along-wind scale about 57 m at 10 m; about 1.8 m/s at 10 m/s, class B) [S, calc]. Dryden is a stateful filter; von Karman fits data better [S].
- **Stateless turbulence [A]:** sum a few tens of fixed-frequency terms with hashed phases (spectral synthesis), sampled at x - D(t) under Taylor's frozen-turbulence assumption. Taylor holds only when the gusts are small next to the mean wind [M], so in near-calm use plain time noise.
- **Displacement is the integral of wind [A].** If the noise is sampled at x - u(t) t, its apparent speed is u + t du/dt, which grows without bound with t: patterns race whenever the wind changes. The displacement must be the integral of u. The cheapest closed form writes the mean wind as a constant plus a few sinusoids, whose integrals are known (mean x t plus amplitude over frequency times a sine), so D(t) is O(1) at any t. Piecewise-constant wind per bucket needs a running sum from an anchor, and a new anchor shifts D unless the sum is exact. A wind that varies in space has no closed-form displacement; use one D per weather region and blend regions.
- **Rates:** foliage needs the mean plus a coarse gust at a few Hz; a vehicle needs wind each tick at tens of metres (at 100 m/s a 50 m eddy is a 2 Hz event) [A]. No game publishes its wind sampling cost.

## 4. Precipitation, lightning, fog, dust

- **Type:** Bourgouin (2000) melting and refreezing areas of the temperature profile; the 2021 revision uses wet-bulb temperature [S]. Game-grade rule [A]: surface wet-bulb below 0 °C gives snow, just above sleet, above that rain. Freezing rain needs a warm layer aloft over sub-zero ground, which a warm front can supply if fronts carry a vertical structure.
- **Intensity:** gamma or log-normal wet-day amounts per Climate month, heavier inside convective systems than in frontal rain. Constants come from the Climate Reference Set [A].
- **Lightning per storm:** Price and Rind 1992, flashes per minute = 3.44e-5 H^4.9 over land, H the cloud-top height in km [V, restated by Luhar et al. 2021]. Land 6, 10 and 15 km give 0.22, 2.7 and about 20 per minute [calc]. Their ocean form (H^1.73) underestimates the observed ocean rate by about 28 times; use the Luhar et al. refit 2.0e-5 H^4.38 [V]. Flashes are a Poisson process: hash (cell id, 1 s bucket) gives a strike and its ground point. Storm height must come from cell intensity, and the rate is steep in it.
- **Fog:** radiation fog (clear calm humid night over land, burns off after sunrise) and advection fog (warm moist air over cold water) [M]. Both are functions of Climate humidity, Calendar hour and Wind, so they fit a pure function. Visibility drives fog density (Visual) and AI sight (Gameplay).
- **Dust and sand:** dry, bare, erodible ground and wind over a threshold [M]; erodibility from the biome table. The main weather on Mars-like bodies [A].

## 5. Local consistency, seasons, time warp

- **One truth:** the far cloud deck, the cloud overhead and the weather 50 km away come from the same systems and cells. CPU builds the nearby feature list in `DetMath`; the GPU shapes it with float noise. Pass features down, not pixels up [A].
- **Seasons:** Weather scales system frequency and intensity by Climate month, and the convective trigger by local hour [A].
- **Time warp:** every method in section 2 is O(1) in time, but storms flicker at high warp. Above about 60x [A], cross-fade to the monthly climatology.

## 6. Gameplay Output vs Visual Output (ADR 0029)

| Value | Reader | Output |
| --- | --- | --- |
| Mean plus synoptic wind at a point and height | physics, sails, projectiles, buoyancy waves (`water.md`), sound | Gameplay (`DetMath`) |
| Turbulence for vehicles | flight model, client prediction | Gameplay if a client predicts its own vehicle |
| Precipitation rate and type, temperature, fog visibility | fire, traction, survival, AI sight | Gameplay |
| Lightning strike time and ground point | damage, fire | Gameplay |
| Wetness, snow depth, river level | traction, fire spread, fords | Gameplay if read; the drawn puddle is Visual |
| Cloud shape, rain particles, gust detail in grass, cloud shadow map | renderer | Visual |

Pushback on the hypothesis: layer 4 says local effects never feed gameplay, yet wetness, snow depth and lightning do. Split it into (a) derived Gameplay values from the same pure function and (b) drawn effects [A]. The Gameplay tier needs `DetMath` for sin, exp, pow and ln (log law, Kaimal, Holland), since Windows and Linux libm differ; integer hashing is already exact [A].

## 7. Overrides

- **Shape [A]:** centre (body-fixed), radius, start Universe Time, ramp in, hold, ramp out, target state or delta, priority. Result = lerp(base, target, w(x, t)), w a smoothstep of distance and time. Weather takes the list as input, so it stays pure. Tens of bytes each, replicated as events, saved, sent to late joiners.
- **Prior art:** Horizon's override texture [S]; BotW's fixed-weather quest areas [S, fan wiki]; Minecraft `/weather` [V]; an Unreal plugin replicating weather state at about 2 Hz [S] https://github.com/jurizuInteractive/jkweather-docs.
- **Gotchas [A]:** overrides must enter the history integrals (wetness) and the forecast; ramps avoid pops; they live in Universe Time, not wall time; two on one point need a priority or a blend.

## 8. Accumulated state

Options compared in the companion, section 5. Recommended [A]: a windowed integral for Gameplay (wetness as decayed past rain, sampled at 8 to 16 log-spaced past times, cached per Surface Chunk); per-frame GPU accumulation for drawn detail only, since it differs per player; no replicated grid until a game needs one. Snow depth has no closed form because melt clamps at zero: window back to the last bare ground or cap depth by season.

## 9. Forecasts and networking

- **Forecasts:** a pure function gives exact forecasts by evaluating future t, through the same code path as live weather [A]. A game may add deliberate fuzz beyond a horizon. Overrides are not forecast before they start.
- **Bandwidth:** a 64 x 64 grid of 4 fields at 2 bytes is 32 KB a full update [calc]; a pure function is zero bytes. Replicate only the Seed (already in the Recipe), Universe Time and the override list. Saves store overrides and a Generator Version.
- **Clock agreement:** Universe Time must be an integer tick count, and Gameplay reads (lightning, rain damage) use the Authority's tick. A 100 ms clock offset can move a strike by one bucket; use 1 s strike buckets and let the Authority confirm hits [A].

## Gotchas

1. A Markov chain needs history; key it per bucket or checkpoint it.
2. A stateful gust filter or per-frame sim breaks purity and the forecast.
3. Sampling noise at x - u(t) t makes patterns race when the wind changes; integrate the wind, in double or wrapped.
4. Bucket edges pop; blend over a ramp.
5. Forecast and live weather must share one code path.
6. Overrides must reach the integrals and the forecast.
7. Lightning rate is steep in cloud height; small intensity errors give large rate changes.
8. The Price and Rind ocean formula underestimates ocean lightning about 28-fold, and its coefficient is quoted as 6.4 or 5.94; use the 2021 refit.
9. Time warp makes storms flicker; cross-fade to climatology.
10. GPU floats and CPU `DetMath` disagree at cloud edges; test cover within a tolerance [A].
11. A compressed weather clock makes storms outrun the wind that drives grass and waves [A].

## What this means for CaelithasEngine [A]

- **Climate must export weather statistics, not just means.** Per cell and month: prevailing wind, storm-track bands, system frequency, convective potential, wet-day odds, gamma amounts. Climate then Weather is the right order, but the interface is wider than temperature and humidity.
- **Weather is a feature list, not a field.** `WeatherSampler.Query(position, time)` returns mean and synoptic wind, precipitation rate and type, temperature offset, fog, and nearby systems and cells. One pure function; `DetMath` for Gameplay fields.
- **`IAtmosphere.Wind(position, time)`** calls the sampler and gains a height argument for the log law. Foliage's one wind per Zone becomes one sample per Zone at the camera; per-instance gusts stay Visual.
- **Visual twin for clouds (N10):** a per-frame weather map around the camera built on the GPU from the CPU's feature list, so cloud cover and rain read the same cells.
- **Cost:** about 30 to 50 hashes per Gameplay query [A, unmeasured]; tens of queries per frame, plus about one per Surface Chunk for wetness windows.
- **Overrides:** a `WeatherOverride` list is a Gameplay input to the sampler.
- **Tests:** golden hashes of sampled Gameplay fields over a (position, time) grid on both platforms; continuity at bucket edges; forecast equals live.

## Open questions for the maintainer

1. **Weather clock.** Real timescales (a front takes days), compressed 4 to 10x, or a per-body Recipe value? Recommend a per-body scale defaulting to about 6x, because short sessions never see a front at 1x; it decouples storm motion from Wind (gotcha 11), so systems should move on the scaled clock and Wind should stay real.
2. **Statelessness.** Pure function with checkpointed chains and a cross-fade, or coarse replicated state? Recommend pure.
3. **Which fields are Gameplay.** Is turbulence Gameplay (client-predicted vehicles) or Visual? Recommend Gameplay for a cheap spectral sum, since flight is a stated use.
4. **Accumulated state.** Windowed integral (recommended), visual only, or replicated grid? Does snow depth block movement or only look?
5. **Overrides.** Shape as in section 7? Forecast them once started, not before? Recommend yes.
6. **Forecasts.** Player-facing? Recommend exact for 6 hours, then deliberate fuzz.
7. **System coverage in v1.** Fronts, lows and convective cells, or also tropical cyclones, dust storms, volcanic ash? Recommend the first three, with a hook for the rest.
8. **Non-Earth bodies.** One model with Climate parameters, or per-kind models? Recommend one model plus a gas-giant band-and-vortex case.
9. **Lightning authority.** Pure strike time and point, with metal attraction resolved by the Authority and replicated as an event? Recommend yes.
10. **Terrain-modified wind.** Body map only, or Surface Chunks near the player (lee waves)? Recommend body map only.
11. **Time warp ceiling.** Recommend climatology above 60x, tunable.
12. **Authoring.** Are story or art overrides (fixed-weather areas) in scope for the first build?

## Not verified

BotW and Valheim mechanics come only from fan wikis and a fan datamine. Horizon and NMS facts are from search summaries. Nothing technical was found on Death Stranding or Elite Dangerous. Fog and dust thresholds, low sizes and the Taylor validity condition are from memory. The 2 J/kg Bourgouin value is from training notes.
