# Wind near the ground

Status: built (M4, B10c, [plan](../plans/m4-weather.md)) · Package: `CaelithasEngine.Procedural` (folder `Weather`), with its seam `IAtmosphere` in `Universe`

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
