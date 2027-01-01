# Weather and wind

Status: the weather core, its day, year, showers and lightning, and the wind near the ground are built (M4, B10a to B10c, [plan](../plans/m4-weather.md)), the rest designed · Package: `CaelithasEngine.Procedural` (folder `Weather`, headless, runs on the Dedicated Server), with its seam in `Universe`

Weather is what happens on top of a body's [Climate](climate-and-weather.md) at a moment: a pure function of Seed, place and Universe Time ([ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md)). The decisions at a glance are in [climate-and-weather.md](climate-and-weather.md#decisions-at-a-glance). Research: [procedural-weather.md](../research/procedural-weather.md).

## Weather Systems and Weather Kinds

Built in `CaelithasEngine.Procedural.Weather` (B10a); formulas and constants are in the types' docs. The sample takes its wind from it ([sample-game.md](sample-game.md)).

| Part | What it does |
| --- | --- |
| `BodyWeather` | The reader: `At(direction, height, time)` gives a `WeatherSample`, `Air` the [wind at a spot](wind.md), with thermals and breezes, `MeanAt` what the Climate says without systems |
| `WeatherRecipe` | The Kinds, Storminess, wind and size. Apart from the `BodyRecipe`, so one baked body may have any weather or none |
| `WeatherKind` | The seam: how large and lasting, how many, where they come, and what one does at a point of itself. Built in: `Lows` with fronts, `Highs`, `RainAreas` |
| `WeatherRings` | Places the systems of a Kind, moves them, fades them, and holds their mean |
| `WeatherGround` | What the weather asks of the Climate, at 32² a face: prevailing wind with its yearly wave, how often each Kind comes, the day's swing, the rain's seasons |
| `WeatherSun`, `RainYear` | The star's place and [the day](#the-day-and-the-year); how a year's rain is shared out |
| `Showers`, `LightningStrike` | [Single showers and what strikes from them](#showers-and-lightning) |
| `WeatherAtmosphere` | Any `IAtmosphere` with that wind |

- **Rings that turn.** A system belongs to a cell of a ring of latitude, and a ring turns as a whole with the wind that steers it. The rate is constant and its period a whole number of microseconds, so places are exact at any age and a read visits only cells beside it. Fixed cells would have to be searched as far as a system travels, thousands of kilometres. The price: a ring's systems don't speed up or slow down with the season, and each strays from its cell only by some m/s.
- **Two in each cell,** half a life apart. As one fades the other grows and their strengths add up to one, so the mean never swings with time. Every cell has a beat of its own.
- **The Climate is met in the mean.** Systems are placed evenly, so the mean of their sum is what one of them does, summed over its area and life, for the area of a cell. The engine takes that sum once, for any Kind. Rain is divided by it, and from wind and warmth it is taken away. A game's own Kind can't spoil the Climate. One thing more hangs on the latitude: systems look to their pole, so a Kind whose rain lies on one side leaves the equator too dry and the poles too wet, up to twice; lows were 5% short at 50° and 20% at the poles. That is measured once a Kind and divided out as well.
- **Dry places have fewer rains, not only less.** Each system has a rank, and a place feels those below its share. So a desert waits for weeks and then gets a proper rain, and a front that runs into it stops raining. At least 4% of the systems bring some, or one shower would hold the rain of a year.
- **Lows** come amid the westerlies, none at the equator or on a body with one belt. Around each runs air, a third of it inwards. The warm front carries a wide band of rain ahead of it; at the cold one a narrow band, a turn of the wind and colder air pass within an hour or two. **Highs** turn the other way, bring no rain and keep the wind from standing still between two fronts, in the trades too. **Rain areas** bring most rain of warm places.
- **They follow the belts:** size and life shrink with the width of a body's belts of wind, so a small or fast body has small quick lows. `WeatherRecipe.Size` makes them smaller for any body; the wind stays as fast as it is.
- **No air, no weather:** below 0.001 bar the air is still. Mars, at 0.006, has some.
- Cyclones, dust storms and ash are later entries through the same seam.

## The day and the year

Built (B10b, part 1). The star's place over the body comes from the Rails (`WeatherRecipe.AroundStar` and `Spin`), whose day then counts and not the Recipe's. Without them the Recipe's day, year, tilt and midsummer make an orbit and a spin, so there is one way for all.

- **The day** is one wave on the temperature that adds up to 0, so the Climate's mean stays. It is warmest an eighth of a day after noon, as ground is that takes up heat and gives it back, for a day of 24 hours and of 60. It swings with the root of the day's length, with the light, and up to thirteen times as far without air. Land swings by 10 to 21 K for each unit of the light's wave, the drier the more, the sea by 1.2. Rain takes up to seven tenths of it away. A polar night is still.
- **A body that keeps one face to its star** has no day, and no warmth on that side beyond what the Climate says.
- **The year's rain** is shared out by two waves, one a year and one twice a year, with a mean of 1 and never below 0. In a dry season it rains less often, not only less. The weather works them out when it is made, from the eight times of year that `RainStage` knows, on 64² cells a face. A layer of the Bake would have given every later stage a new key, and each player a new Bake of the same bits.
- **Both can be switched off** for no cost, or made up to 3 and 5 times as strong (`DaySwing`, `RainSeasons`).

| A body like Earth, Seed 47 [M] | |
| --- | --- |
| All hours and seasons of a century, 120 places: rain, warmth | 0.9993 of the Climate's; 0.01 K off in the mean, 0.13 K at most |
| Warmest of the day against its coldest: dry land, rainforest, sea | 17, 9 (5 on a rainy day) and 1 K. Earth's deserts have 15 to 20 and its humid tropics 8 to 10, from memory |
| Wettest over driest month at 15° | 1.2 |
| Two wet seasons within 12° of the equator | nowhere; at 42% of places with a tilt of 45°, 60% with 60° |
| A read, with day and year | 0.1 to 0.2 µs more |
| Making the weather | 0.1 s more |

**Limits.** The seasons of rain are far weaker than Earth's in the tropics, as the Climate's belt of rain follows the sun only a third of the way and has no monsoon. On land they also come late: at 15° it is wettest 3.7 months after the warmest month, at sea within weeks of it [M]. Both are the Climate's own, as `RainStage` works them out; until now only the year's sum of them was kept. A body without air has no weather and so no day here, though its ground would swing the most.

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

**Cost** [M], in a shared lane, so right to some 10%: 2.5 µs a read, on day 1, on day 9000 and at a quarter of the size alike, nothing allocated. Making a body's weather takes about 0.5 s on one thread, two fifths of it the Climate's winds. A read goes straight to the rings within reach, so it costs the same at every `Size` down to 0.01, where there are some 2,000 rings.

**Limits.** Lows don't deepen over warm sea or die over mountains, and drift to no side: on Earth they run towards the pole. Two lows never know of each other. Fronts keep their shape for life. By the poles the systems leave some tenths of a m/s in the mean wind.

## Showers and lightning

Built (B10b, part 2).

- **Showers bring no rain of their own.** They share out what a Kind has in its area: 85% of a rain area's, 15% of a low's (`WeatherKind.Showery`), the rest falls evenly. They know nothing of the areas, so the Climate's mean stays. A shower is up to 28 km wide, mostly less, and gone after an hour or so, on any body and at any `Size`.
- **By the hour.** On land most come 4.5 hours of 24 after noon, at sea before dawn and less so. There are more of them then, not heavier ones, and over the day they add up to the mean. Clouds cool the day by the whole area's rain, not by the single shower: so warmth and rain keep their means together, with nothing to put right afterwards.
- **Lightning is a list:** `BodyWeather.Strikes(search, list, out listedTo)` for an area and a span. The ground is cut into cells of 100 km² and time into 20 s; each holds one candidate, which strikes or not by a draw against the shower's rain just there. So it is the same list for every peer, in any order asked, and two spans that meet have the strikes of the whole. How many come follows from the rain: over land one to 200,000 t of it, at sea a fiftieth of that, none in light rain or cold air.
- **A full list** ends at `listedTo`, in the order of time: ask again from there and nothing is lost. An area has a radius of 500 km at most.
- **Faster days:** with `Rate` a storm that passes 20 times as fast has a 20th of the strikes, so a player never stands in 20 times as many.
- **Each without the other:** `Showers = null` for even rain, `Lightning = 0` for none, and `WeatherOverride.Lightning` for strikes without a cloud. An Override with no rain has no lightning either, unless it says so. What a strike does is a game's own rule.
- **Switched off, the bits are those from before.** With `Showers = null` to the last bit. With `DaySwing` and `RainSeasons` at 0 too, but for the last bits of the year's angle, which come from the orbit since there is a day.

| A body like Earth, Seed 47 [M] | This body | Earth |
| --- | --- | --- |
| All hours and seasons of a century, 240 places | rain 1.003 of the Climate's, warmth 0.01 K off, 0.09 K at most | – |
| Most rain on land within 24° | 15 to 18 h, 1.43 of the mean; least 3 to 6 h, 0.55 | 15 to 18 h, often half as much again or more |
| Most rain at sea | 6 to 9 h, 1.16 | 4 to 8 h, up to a quarter more |
| Rain of one hour in a hundred wet ones | 18 mm an hour on land; the most seen 124 | – |
| Strikes to the ground, all over the body | 10 a second | 44 flashes a second, most of them within the clouds |
| Strikes for each km² and year, tropics | land 4, sea 0.3 | – |
| A read where it can shower, and where not | 0.64 µs more; nothing | |
| `Strikes` within 20 km for a Tick of 50 ms, within 100 km | 0.5 µs, 6 µs | |

**Limits.** A shower brings no gust and no cool air, and showers don't line up or cluster. Mountains and coasts call up none of their own. Lightning within the clouds isn't listed. A search costs 1.4 µs for each 100 km² and 20 s: some 30 ms for a minute within 500 km.

## Wind near the ground

What blows at a spot, with its gusts, and what height, forest, slope and summit make of it: [wind.md](wind.md). `At` tells the wind of an area only, as a station on open level land there would measure it at 10 m.

## Gameplay fields and accumulated state

- `BodyWeather.At(direction, height, time)` returns a `WeatherSample`: wind, gusts, temperature, precipitation and how much of it is snow (built); fog visibility, wetness and snow depth later. It is public, allocation-free and callable from any thread.
- **Wetness and snow depth** are a windowed integral: 8 to 16 past samples, decayed, cached per Surface Chunk, Overrides included. Snow depth slows movement and footing. It never deforms collision.
- **Per-client detail**, such as drawn puddles, decays on each client and is Visual Output.

## Weather Overrides, lightning and forecasts

- A `WeatherOverride` holds area, edge, ramps in and out, and what to set: wind, gusts, precipitation, temperature, each or none. `BodyWeather.With(overrides)` gives the weather with them on top, for next to nothing, so every reader and every forecast sees the same (built). As a replicated component it comes with B10f.
- **Lightning.** Strike time and point are pure ([built](#showers-and-lightning)), the same list on every machine. The Authority resolves what a strike hits, such as metal, and replicates it as an event (ADR 0030). Clients draw it.
- **Forecasts** are `BodyWeather.At` with a later time. Overrides appear once started. Fuzzing them for players is the game's choice.

## Time and warp

Weather runs on Universe Time. Games warp it for faster days. Above about 60x warp, weather falls back to climatology: statistics without individual systems, so nothing flickers.

## Debug Views

Temperature, precipitation and wind vectors, beside the Bake's biome, drainage, plates and crater-age views. Each shows the Gameplay field, not the drawn result.

## Later: other bodies

Recorded, not built: Mars global dust storm as a seeded yearly toggle (about a third of years); Venus lightning as a preset flag, default off and documented as disputed; gas giants sky-only; tidal heating an authored number first; Pluto and Triton nitrogen pressure fixed per preset; thin-air audio filtering belongs to [audio.md](audio.md). Each preset brings its own Weather Kind and Reference Set.

## Tests

- Built (`WeatherTests`): the day's hour, size and sum for three lengths of it; the rain's seasons for two tilts; a golden hash of every field, on Windows and Linux, in any order and on eight threads; no allocation; as many systems asked on day 9000 as on day 1; rain, wind and warmth against the Climate over all hours and seasons of a century, for a hostile Kind of a game's own too; the largest step along walks over the poles, the cube's edges and the rings' borders and through time; own Kinds, leaving out, no air; overrides.
- Built (`WindTests`): one air for every reader, with a golden hash; gusts as strong as published over sea, grass and forest and at any part of their minute; gusts that go with a wind while it turns, on day 9000 too; what height, slope, summit and hollow do.
- Built (`ShowersTests`): showers' hour on land and at sea; one list of strikes for every peer, Tick by Tick backwards, with room for three and for a part of the area, with a golden hash; fewer at a faster pace; showers without lightning, lightning without rain, neither under a clear sky.
- To come: Overrides appear in wetness and snow integrals; the warp fallback is continuous at its threshold.
- Visual Output: invariants and the Preview drift bound only.

## Open questions

- How many past samples of 2.5 µs each a Surface Chunk's wetness may use (B10f).
- Whether the climatology fallback needs a blend band around 60x warp.
