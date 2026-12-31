# Weather and wind

Status: the weather core and the wind near the ground are built (M4, B10a and B10c, [plan](../plans/m4-weather.md)), the rest designed · Package: `CaelithasEngine.Procedural` (folder `Weather`, headless, runs on the Dedicated Server), with its seam in `Universe`

Weather is what happens on top of a body's [Climate](climate-and-weather.md) at a moment: a pure function of Seed, place and Universe Time ([ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md)). The decisions at a glance are in [climate-and-weather.md](climate-and-weather.md#decisions-at-a-glance). Research: [procedural-weather.md](../research/procedural-weather.md).

## Weather Systems and Weather Kinds

Built in `CaelithasEngine.Procedural.Weather` (B10a); formulas and constants are in the types' docs. Nothing in the sample reads it yet.

| Part | What it does |
| --- | --- |
| `BodyWeather` | The reader: `At(direction, height, time)` gives a `WeatherSample`, `Air` the [wind at a spot](#wind-near-the-ground), `MeanAt` what the Climate says without systems |
| `WeatherRecipe` | The Kinds, Storminess, wind and size. Apart from the `BodyRecipe`, so one baked body may have any weather or none |
| `WeatherKind` | The seam: how large and lasting, how many, where they come, and what one does at a point of itself. Built in: `Lows` with fronts, `Highs`, `RainAreas` |
| `WeatherRings` | Places the systems of a Kind, moves them, fades them, and holds their mean |
| `WeatherGround` | What the weather asks of the Climate, at 32² a face: prevailing wind with its yearly wave, how often each Kind comes |
| `WeatherAtmosphere` | Any `IAtmosphere` with that wind |

- **Rings that turn.** A system belongs to a cell of a ring of latitude, and a ring turns as a whole with the wind that steers it. The rate is constant and its period a whole number of microseconds, so places are exact at any age and a read visits only cells beside it. Fixed cells would have to be searched as far as a system travels, thousands of kilometres. The price: a ring's systems don't speed up or slow down with the season, and each strays from its cell only by some m/s.
- **Two in each cell,** half a life apart. As one fades the other grows and their strengths add up to one, so the mean never swings with time. Every cell has a beat of its own.
- **The Climate is met in the mean.** Systems are placed evenly, so the mean of their sum is what one of them does, summed over its area and life, for the area of a cell. The engine takes that sum once, for any Kind. Rain is divided by it, and from wind and warmth it is taken away. A game's own Kind can't spoil the Climate. One thing more hangs on the latitude: systems look to their pole, so a Kind whose rain lies on one side leaves the equator too dry and the poles too wet, up to twice; lows were 5% short at 50° and 20% at the poles. That is measured once a Kind and divided out as well.
- **Dry places have fewer rains, not only less.** Each system has a rank, and a place feels those below its share. So a desert waits for weeks and then gets a proper rain, and a front that runs into it stops raining. At least 4% of the systems bring some, or one shower would hold the rain of a year.
- **Lows** come amid the westerlies, none at the equator or on a body with one belt. Around each runs air, a third of it inwards. The warm front carries a wide band of rain ahead of it; at the cold one a narrow band, a turn of the wind and colder air pass within an hour or two. **Highs** turn the other way, bring no rain and keep the wind from standing still between two fronts, in the trades too. **Rain areas** bring most rain of warm places.
- **They follow the belts:** size and life shrink with the width of a body's belts of wind, so a small or fast body has small quick lows. `WeatherRecipe.Size` makes them smaller for any body; the wind stays as fast as it is.
- **No air, no weather:** below 0.001 bar the air is still. Mars, at 0.006, has some.
- Convective cells come later (B10b): a jittered grid below the body map's resolution, peaking by local solar time, inside the rain areas. Cyclones, dust storms and ash are later entries through the same seam.

**Beside Earth** (a body of 256² cells a face, Seed 47, Earth's size; Earth's numbers in [the check](../research/procedural-weather-sources.md#6-checked-again-2026-12-31)):

| | This body | Earth |
| --- | --- | --- |
| Rain against the Climate, 3.2 million places and times | 1.003 | – |
| One year's rain at one place against the Climate | 0.8 to 1.25 up to 55° of latitude, 0.35 to 2 by the poles, where little falls | years differ too |
| Rain over 0.1 mm an hour, 40° to 60° | 20% of the time, 17 times a month | 11% of the time over all seas, 40% over the Southern Ocean |
| Wind's spread about its mean, each way, 40° to 60° | 4.3 m/s | 5.6 and 6.7 over all seas, with the belts' own differences in it |
| Lows travel | 6 m/s at 22° to 45°, 12 m/s at 45° to 67° | 10 to 15 m/s |
| Rain areas in the trades travel | 8 m/s to the west | waves 7 to 9 m/s to the west |
| A sharp front, 4 K colder within 4 hours, 40° to 60° | 3.5 a month; 23 at a quarter of the size | – |
| Steepest change over 5 km, and in 5 minutes | wind 1.3 and 0.9 m/s, temperature 1.3 and 0.9 K, rain 0.6 and 0.5 mm an hour | – |

Across a ring's border the wind changes no more than beside it: 0.101 against 0.103 m/s in 10 km from south to north, in the mean of 12,000 and 24,000 places and times. Over a pole it is as smooth.

**Cost** [M], in a shared lane, so right to some 10%: 2.5 µs a read, on day 1, on day 9000 and at a quarter of the size alike, nothing allocated. Making a body's weather takes about 0.3 s on one thread, two thirds of it the Climate's winds. A read goes straight to the rings within reach, so it costs the same at every `Size` down to 0.01, where there are some 2,000 rings.

**Limits.** The year's rain falls evenly over the seasons, as the Climate keeps no rain by season yet (B10b). No time of day. Lows don't deepen over warm sea or die over mountains, and drift to no side: on Earth they run towards the pole. Two lows never know of each other. Fronts keep their shape for life. By the poles the systems leave some tenths of a m/s in the mean wind.

## Wind near the ground

`BodyWeather.At` tells the wind of an area, as a station on open level land measures it at 10 m. What blows at a spot is `BodyWeather.Air` (B10c), and `IAtmosphere.Wind` is the seam to it, exact and in `DetMath`. Everybody asks the same call: grass, a banner, a sail, a glider. Particles read only the GPU wind map ([particles.md](particles.md)).

| Part | What it does |
| --- | --- |
| `Air`, `AirSample` | Mean and gust at a place, altitude and time, over the body's own ground or ground that the caller knows better |
| `IAtmosphere.MeanWind` | The mean alone, to the bit, for less than half: forecasts, clouds, the trim of a sail |
| `WindGusts` | The gusts as a formula of place and time |
| `GroundWind`, `WindGround` | What height, roughness, slope and exposure make of the wind |
| `WindRelief` | Those of a whole body, from its Body Map |
| `SteadyWind` | One wind of a game's choice with the same gusts and height law, for a body without a Body Map or a game without weather |

- **Gusts can't race.** A pattern read at the place less wind times time runs ever faster as the clock ages, once the wind changes, and summing the wind up has no formula where it changes from place to place. So the pattern is made anew every minute. Two overlap, and each drifts all its life with the one wind that blows in its middle. Whoever goes along with the eddies feels the same gust after 2.5 s (correlation 1.00), in a steady wind, in one that a game turns round within two minutes, and on day 9000.
- **The minute can't be felt.** The two fade so that their squares add up to one, so gusts are as strong at any part of it, within a tenth. Who stands still feels 0.34 m/s of change in half a second at every twelfth of the minute, as the eddies going by drown the fade. All places share the minute: with one of its own for each place, neighbours' patterns would drift for unlike times and stretch, in a meadow by most of their size.
- **Two clocks in one time.** The weather runs on Universe Time, which many games let run faster: the sample's day at 20 times. A gust has to cross a meadow in the seconds of who stands in it, or it would race with the day. So the wind is asked for with a `WindTime`: the weather's instant and the seconds of the Ticks. `UniverseClock.WindNow` hands it out, and no `UniverseTime` turns into one by itself, so a game can't forget it. It is no clock of the weather's own (ADR 0030). Above 30 times the gusts fade and from 60 on there are none, as the wind itself then turns within seconds.
- **Saves and peers.** The Ticks count from when the Authority made its clock. A save keeps none of them: after loading, the weather is the same and the gusts are others. All peers of a Session need the same second, so the Authority sends `WindNow` with its `Now`, and one who joins later has it with the first.
- **As strong as the ground makes them:** a share of 1 / ln(z / roughness) of the wind, three quarters of it across and up to half upwards. The weather makes them up to 2.5 times as strong, most at a cold front. Eddies are 16 to 256 m and travel 1.43 times as fast as the wind at 10 m, as they reach up to some 100 m.
- **Height:** a logarithmic law over the ground's roughness. From 200 m on all ground has the same wind, from 1,000 m on it grows no more. At 10 m a sea has 1.2 times and a forest 0.7 times the open land's. Roughness goes by Surface Class (`WeatherRecipe.Roughness`), as a mean over some 150 km on Earth.
- **Relief:** the part of the wind that runs at a slope loses up to half and climbs with the rest: the lift along a ridge. A summit reaches into the faster wind above, a hollow is sheltered. The Body Map knows ranges and wide valleys only, so a glider hands in the slope of the exact ground below it, and a banner in a clearing its own roughness.
- **Nothing for nothing:** level bodies keep and read no relief, `Gustiness = 0` skips the gusts, and a body without air has neither.
- **Cost** [M], in a shared lane: 4.3 and 5.3 µs with gusts in two runs, 2.0 and 2.4 µs for the mean, 0.4 µs for a `SteadyWind`. With gusts it asks for the wind at three times. What hangs on one body, such as a Creature's tail, ears and mane, shares one read: within a metre or two the gust is the same (correlation 0.98 at 5 m).
- **On the GPU** the gusts are a map round each camera: [gust-map.md](gust-map.md). `Renderer.Wind` stays only as an override for tests and fixed scenes. Who moves over when is in the [plan](../plans/m4-weather.md#who-reads-the-wind).
- **Water** receives smoothed wind, fetch and storm age from the same Weather Systems ([water.md](water.md)). Swell comes from the storm list.

**Limits.** No thermals, sea breeze or slope winds: they need the time of day (B10b). Nothing lies in the lee of a hill but the hill's own slope, and no wall or wood shelters what is behind it. The wind aloft doesn't turn with height. When a game changes its rate at once, a pattern gets the wind of another minute and the gust jumps: from 1 to 20 times by less than 0.1 m/s in most weather, but by 2.4 of a gust's 7 m/s, and up to 9 in one case of ten, in the hundredth of places where the wind turns fastest at a quarter of Earth's size [M]. That is one flick at a front, and only then. Within a small `WeatherOverride`, whose wind changes much from one end to the other, gusts are drawn out.

## Gameplay fields and accumulated state

- `BodyWeather.At(direction, height, time)` returns a `WeatherSample`: wind, gusts, temperature, precipitation and how much of it is snow (built); fog visibility, wetness and snow depth later. It is public, allocation-free and callable from any thread.
- **Wetness and snow depth** are a windowed integral: 8 to 16 past samples, decayed, cached per Surface Chunk, Overrides included. Snow depth slows movement and footing. It never deforms collision.
- **Per-client detail**, such as drawn puddles, decays on each client and is Visual Output.

## Weather Overrides, lightning and forecasts

- A `WeatherOverride` holds area, edge, ramps in and out, and what to set: wind, gusts, precipitation, temperature, each or none. `BodyWeather.With(overrides)` gives the weather with them on top, for next to nothing, so every reader and every forecast sees the same (built). As a replicated component it comes with B10f.
- **Lightning.** Strike time and point are pure. The Authority resolves metal attraction and replicates a `LightningStrike` event. Clients draw it.
- **Forecasts** are `BodyWeather.At` with a later time. Overrides appear once started. Fuzzing them for players is the game's choice.

## Time and warp

Weather runs on Universe Time. Games warp it for faster days. Above about 60x warp, weather falls back to climatology: statistics without individual systems, so nothing flickers.

## Debug Views

Temperature, precipitation and wind vectors, beside the Bake's biome, drainage, plates and crater-age views. Each shows the Gameplay field, not the drawn result.

## Later: other bodies

Recorded, not built: Mars global dust storm as a seeded yearly toggle (about a third of years); Venus lightning as a preset flag, default off and documented as disputed; gas giants sky-only; tidal heating an authored number first; Pluto and Triton nitrogen pressure fixed per preset; thin-air audio filtering belongs to [audio.md](audio.md). Each preset brings its own Weather Kind and Reference Set.

## Tests

- Built (`WeatherTests`): a golden hash of every field, on Windows and Linux, in any order and on eight threads; no allocation; as many systems asked on day 9000 as on day 1; rain, wind and warmth against the Climate over four years, for a hostile Kind of a game's own too; the largest step along walks over the poles, the cube's edges and the rings' borders and through time; own Kinds, leaving out, no air; overrides.
- Built (`WindTests`): one air for every reader, with a golden hash; gusts as strong as published over sea, grass and forest and at any part of their minute; gusts that go with a wind while it turns, on day 9000 too; what height, slope, summit and hollow do.
- To come: Overrides appear in wetness and snow integrals; the warp fallback is continuous at its threshold.
- Visual Output: invariants and the Preview drift bound only.

## Open questions

- How many past samples of 2.5 µs each a Surface Chunk's wetness may use (B10f).
- Whether the climatology fallback needs a blend band around 60x warp.
