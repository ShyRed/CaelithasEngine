# Wind near the ground

Status: built (M4, B10c, [plan](../plans/m4-weather.md)) · Package: `CaelithasEngine.Procedural` (folder `Weather`), with its seam `IAtmosphere` in `Universe`

`BodyWeather.At` tells the wind of an area, as a station on open level land measures it at 10 m. What blows at a spot is `BodyWeather.Air` (B10c), and `IAtmosphere.Wind` is the seam to it, exact and in `DetMath`. Everybody asks the same call: grass, a banner, a sail, a glider. Particles read only the GPU wind map ([particles.md](particles.md)).

| Part | What it does |
| --- | --- |
| `Air`, `AirSample` | Mean and gust at a place, altitude and time, over the body's own ground or ground that the caller knows better |
| `IAtmosphere.MeanWind` | The mean alone, to the bit, for three fifths: forecasts, clouds, the trim of a sail |
| `WindGusts` | The gusts as a formula of place and time |
| `GroundWind`, `WindGround` | What height, roughness, slope and exposure make of the wind |
| `WindRelief` | Those of a whole body, from its Body Map |
| `SunWinds`, `Thermals` | [The air that the sun moves](#the-air-that-the-sun-moves) |
| `IWindGround`, `BodyWeather.Over` | Ground that a game knows better than the Body Map: its fields, woods and hills |
| `SteadyWind` | One wind of a game's choice with the same gusts and height law, for a body without a Body Map or a game without weather |

- **Gusts can't race.** A pattern read at the place less wind times time runs ever faster as the clock ages, once the wind changes, and summing the wind up has no formula where it changes from place to place. So the pattern is made anew every minute. Two overlap, and each drifts all its life with the one wind that blows in its middle. Whoever goes along with the eddies feels the same gust after 2.5 s (correlation 1.00), in a steady wind, in one that a game turns round within two minutes, and on day 9000.
- **The minute can't be felt.** The two fade so that their squares add up to one, so gusts are as strong at any part of it, within a tenth. Who stands still feels 0.34 m/s of change in half a second at every twelfth of the minute, as the eddies going by drown the fade. All places share the minute: with one of its own for each place, neighbours' patterns would drift for unlike times and stretch, in a meadow by most of their size.
- **Two clocks in one time.** The weather runs on Universe Time, which many games let run faster: the sample's day at 20 times. A gust has to cross a meadow in the seconds of who stands in it, or it would race with the day. So the wind is asked for with a `WindTime`: the weather's instant and the seconds of the Ticks. `UniverseClock.WindNow` hands it out, and no `UniverseTime` turns into one by itself, so a game can't forget it. It is no clock of the weather's own (ADR 0030). Above 30 times the gusts fade and from 60 on there are none, as the wind itself then turns within seconds.
- **Saves and peers.** The Ticks count from when the Authority made its clock. A save keeps none of them: after loading, the weather is the same and the gusts are others. All peers of a Session need the same second, so the Authority sends `WindNow` with its `Now`, and one who joins later has it with the first.
- **As strong as the ground makes them:** a share of 1 / ln(z / roughness) of the wind, three quarters of it across and up to half upwards. The weather makes them up to 2.5 times as strong, most at a cold front. Eddies are 16 to 256 m and travel 1.43 times as fast as the wind at 10 m, as they reach up to some 100 m.
- **Height:** a logarithmic law over the ground's roughness. From 200 m on all ground has the same wind, from 1,000 m on it grows no more. At 10 m a sea has 1.2 times and a forest 0.7 times the open land's. Roughness goes by Surface Class (`WeatherRecipe.Roughness`), as a mean over some 150 km on Earth.
- **Land brakes the air above it too.** The log law alone bends only the lowest 200 m of one wind that sea and land would share, and gave land the wind of a sea. So the weather's wind loses a share by the roughness of the land some 150 km around: what is left is (roughness / the sea's) to the power of −0.045, 0.8 over grassland and 0.68 over forest. The share fades upwards to nothing at 1,000 m, so a glider climbs out of it, and across a coast over some 200 km. `At` and `Air` both have it; an Override's wind, breezes and slope winds don't. A neutral boundary layer explains about half of that power; the rest stands for calm nights, which the weather doesn't have hour by hour. `WeatherRecipe.GroundDrag` makes it up to 3 times as much, and 0 gives the bits from before.
- **Relief:** the part of the wind that runs at a slope loses up to half and climbs with the rest: the lift along a ridge. A summit reaches into the faster wind above, a hollow is sheltered. The Body Map knows ranges and wide valleys only, so a glider hands in the slope of the exact ground below it, and a banner in a clearing its own roughness.
- **Nothing for nothing:** level bodies keep and read no relief, `Gustiness = 0` skips the gusts, and a body without air has neither.
- **Cost** [M], in a shared lane: 3.6 µs with gusts by the ground, 3.8 µs aloft with thermals, 2.3 µs for the mean, 0.4 µs for a `SteadyWind`. The wind is asked for at three to five times, and those share the search for the systems. What hangs on one body, such as a Creature's tail, ears and mane, shares one read: within a metre or two the gust is the same (correlation 0.98 at 5 m).
- **On the GPU** the gusts are a map round each camera: [gust-map.md](gust-map.md). `Renderer.Wind` is still what trees, clouds and Effects read, until they move over. Who moves over when is in the [plan](../plans/m4-weather.md#who-reads-the-wind).
- **Water** receives smoothed wind, fetch and storm age from the same Weather Systems ([water.md](water.md)). Swell comes from the storm list.

| Mean wind at 10 m, Earth's size, Seed 47 [M] | Without drag | With it | Measured |
| --- | --- | --- | --- |
| Land, over open grass | 5.3 m/s | 4.2 | 3.3 at stations, [reckoned 3.9 to 4.3 over open grass](../research/procedural-weather-sources.md#6-checked-again-2026-12-31) |
| Coast, 25 km to either side | 5.8 m/s | 5.0 | – |
| Sea | 7.1 m/s | 7.0 | 6.6 at buoys |

## The air that the sun moves

Built (B10b, part 3), in `Air` alone. `Breezes`, `SlopeWinds` and `Thermals` of the `WeatherRecipe` make each up to 3 times as strong, or 0 for none and no cost; with all three at 0 the bits are those from before.

- **Thermals** are where a pilot looks for them. Each rises from one place and asks the ground there: how well it warms (`WindGround.Heats`: dark dry ground 1, forest 0.5, water 0), how the sun lies on its slope, and whether a wood stands upwind. The Seed only says where one may be. They reach as high as the day's swing of the land allows, some 800 m over rainforest and 2,200 over a desert, and are strongest a third of the way up. Rain and wind over 7 to 14 m/s take them.
- **From 30 m up.** Below that there is none, and up to 200 m they grow. So the [map of the gusts](gust-map.md), which grass and trees read, lacks nothing: at the camera its mean and gusts are `Air` to the bit. Its mean is one for a View, breeze and slope wind included, so farther off grass has the slope wind of the ground at the camera.
- **What rises, sinks,** slowly and far round it: over a disc some four times as wide as its core, at most a fifteenth as fast. A pilot flies between thermals through air that sinks a little, not through a wall. So at any height the mean over an area is 0, whatever ground lies below, with no sum to be kept.
- **They drift, and can't race.** As with the gusts, two patterns overlap, each carried by the one wind of its middle. A thermal lives 8 to 15 minutes in the Ticks' own time, so a pilot has them also where a day takes 72 minutes.
- **The game's own ground.** A pilot looks for a field or a sunny slope of a few hundred metres. `BodyWeather.Over(ground)` lends the weather a game's exact ground, the same on every peer: a thermal then asks it at its source, and all winds near the ground feel it. **Without it** a thermal asks the Body Map, whose cells are 40 km wide on Earth: deserts have strong ones, forests weak ones and seas none, but within a region they are strewn evenly, with no field, hillside or lee that would give one away. The `WindGround` that a caller hands to `Air` counts for the wind at that spot, not for the thermals over it.
- **The breeze** blows along the slope of a smoothed map of land and sea, up to 60 km to either side of a coast on Earth, and back between 800 and 2,200 m. An island 40 km wide has seven tenths of it, from both sides towards its middle. One that the Body Map doesn't have has none.
- **Slope winds** run up by day and down by night, within some 100 m of the ground, and climb with the slope. The air sinks for it over the land around, by the Body Map's own relief. Over a slope that the caller hands in, that part is missing.
- **One wave drives both,** 0 over the day, stronger and shorter by day, at its height 3 hours after noon. The mean wind stays the Climate's. The clouds of a whole rain area damp it, as they do the day's warmth.
- **A body with one face to its star** has no breeze and no slope wind, as no hour comes to turn them. On its lit side thermals rise for ever.

| Body like Earth, Seed 47 [M] | This body | Published |
| --- | --- | --- |
| Breeze at a coast at 10 m, all weathers | 4.5 m/s at 15 h, 2.7 back at night | 5 to 10 and about 7 m/s by day |
| Up and down a steep slope | 2.1 and 1.3 m/s | 1 to 5 and 1 to 4 m/s |
| Strongest thermal over 16 km of farmland at noon, 500 m up | 5.1 m/s, 1.5% of the air over 1 m/s | a mean velocity scale of 2.6 m/s for 1,400 m of depth |
| Vertical mean over that farmland | under 0.001 m/s | – |
| Fastest sinking there | 0.6 m/s, where some overlap | – |
| `Air` at 500 m over dry land at noon, and over the game's own ground | 3.7 and 3.8 µs | |

## A body without a Body Map

`BodyWeather.WithoutMap` makes the weather of a body whose ground a game makes in another way, as the sample's home: over a small map of its own, from a `BodyRecipe` with that body's size, mass and orbit. Its winds, seasons and fronts are right for such a body, its coasts and hills are not those that a player sees. So the game picks a Seed with land where it plays, leaves breezes and slope winds out, and hands in the ground near by with `Over`. With 32 cells a face it takes 0.12 s for the map and 0.11 s for the weather on a worker [M, shared lane]; 16 cells are hardly quicker, 64 take 0.54 s in all, and a place's mean and strongest hours are the same over any of them, to 0.2 m/s. Until it is made, a `SteadyWind` with `BodyWeather.GustSeedOf` blows with the same gusts.

## Through a front, from Frame to Frame

No gust pattern jumps as the wind turns. At 60 Frames a second, at the sample's meadow, the most that a gust changed in one Frame, as a share of its own strength (a jump would be near 1) [M]:

| The wind turns in a real minute | At 20 times | At 60 | At 300 | A steady wind |
| --- | --- | --- | --- | --- |
| 2 degrees, as usual | 0.033 | 0.034 | 0.037 | 0.03 |
| 23 degrees, one hour in a hundred | 0.019 | 0.029 | 0.053 | 0.02 |
| 123 degrees, the sharpest front of 60 days | 0.014 | 0.025 | 0.063 | 0.01 to 0.02 |

At 60 and 300 times the gusts were asked for at 20 (`WindTime.Rate`), as the sample does, so that grass goes on swaying while a player warps the day. What carries them is then the wind of now and no longer that of their minute's middle, so they drift too fast or too slowly while the wind turns.

## Limits

The windiest hours are too windy: one in a hundred has over 15 m/s over open grass and 22 at sea, where winds of these means usually have about 10 and 17 (a Rayleigh spread) [calc]. Lows add up where they meet. Thermals have no cloud on top, draw no air in at their foot and don't line up with the wind; their cores are wider and they are fewer than measured ones, so that a glider can circle in them. The land breeze is as deep as the sea breeze, where Earth's is a quarter of it, and no front runs inland. A breeze doesn't know lakes. Nothing lies in the lee of a hill but the hill's own slope, and no wall or wood shelters what is behind it. The wind aloft doesn't turn with height. When a game changes its rate at once, a pattern gets the wind of another minute and the gust jumps: from 1 to 20 times by less than 0.1 m/s in most weather, but by 2.4 of a gust's 7 m/s, and up to 9 in one case of ten, in the hundredth of places where the wind turns fastest at a quarter of Earth's size [M]. That is one flick at a front, and only then. A `WeatherOverride` that a game adds and that begins within the same minute does it too, by 1.4 m/s for a wind of 10 that turns by a quarter [M]: let it begin a minute later, or live with the flick. Within a small `WeatherOverride`, whose wind changes much from one end to the other, gusts are drawn out.
