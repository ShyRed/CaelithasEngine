# M4's second half: weather, wind, water and vehicles

Status: **draft**, B10a in review · Slice B10 of [m4-bodies-in-motion.md](m4-bodies-in-motion.md), cut into pull requests. Design: [weather.md](../design/weather.md), [ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md). Research: [procedural-weather.md](../research/procedural-weather.md) and its [check of 2026-12-31](../research/procedural-weather-sources.md#6-checked-again-2026-12-31). [M] marks measured numbers, [calc] reckoned ones, [A] judgement.

**At the end:** one air. The same front that bends the grass fills the sail, lifts the glider, raises the sea and can be read in a forecast.

## The pieces

Days are nominal [A]. **Look:** OK needs the maintainer's approval on pictures; "same" means the picture stays as it is.

| # | Piece | What a game gets | An unlike use that proves it | Days | Needs | Look |
| --- | --- | --- | --- | --- | --- | --- |
| B10a | Weather core, headless | `BodyWeather.At(direction, height, time)`: wind, temperature, rain and snow for any body and time; lows with fronts, areas of rain; own Weather Kinds; overrides; `IAtmosphere.Wind` | A desert body whose only Kind is a dust storm of the game's own; a body without air | 3 | – | same |
| B10b | The day and the year in the weather | Showers inside the areas of rain, warm afternoons and cool nights, lightning times and places, rain by season (a new Climate layer) | A body with a day of 60 hours; a game that takes the showers and no lightning | 3 | B10a, `lakes` off `RainStage` | same |
| B10c | Wind near the ground | Gusts as a sum anybody can read on the processor, roughness of sea, grass and forest, valleys and ridges from the Body Map, rising air for a glider | A sail at 10 m and a glider at 1,000 m over the same place | 3 | B10a | same |
| B10d | The GPU wind map | One picture of the air around the camera that shaders read; `Renderer.Wind` stays as the override for tests | Grass at the player's feet and clouds at 2 km from one map | 2 | B10c | same, by override |
| B10e | The readers move over, one pull request each | See [below](#who-reads-the-wind) | – | 3 | B10d | OK each |
| B10f | Weather as game state | `WeatherOverride` as a replicated component; wetness and snow depth; fog's sight; a forecast; climatology above 60x Time Warp | A spell's storm over a village; a farm that only asks "does it rain tomorrow?" | 3 | B10b | same |
| B10g | Gameplay waves | A sum of waves to float on, from wind, fetch and swell ([water.md](../design/water.md)) | A pond and an ocean | 3 | B10a | same |
| B10h | Clear water | P0's transparent pass, refraction, depth colour | Glass or ice in the same pass | 4 | – | Ref, OK |
| B10i | Boat | Buoyancy and a sail as parts of any Vehicle | A raft without a sail; a barrel | 3 | B10g, B10h, B10c | Ref, OK |
| B10j | Glider | Wings as parts, rising air | A kite on a rope | 3 | B10c | Ref, OK |
| B10k | Cart | Wheels, a hitch | A hand cart without an animal | 3 | B9 | Ref, OK |

About 33 days for the 26 planned: moving each reader over by itself (B10e, 3 days) and weather as game state (B10f, 3 days: replicated overrides, wetness, a forecast) were not in the first count, and the day and the year in the weather (B10b) were counted within the core. **Order:** B10a, then two lanes: B10b, c, d, e in one; B10h, B10g in the other. Then boat, glider, cart. B10f goes where there is room, before the Weather look phase. Rain, clouds and wet ground to look at stay in that phase.

**What a game may leave out:** all of it. Nobody makes a `BodyWeather` by itself: not `UseGameDefaults()`, not a body. Without one the air is still, nothing is computed and nothing is kept. No piece brings a game rule: that rain puts out a fire or lightning hurts is a Feature a game adds.

## B10a: the weather core

**Rings that turn.** A Weather System stands in one cell of a ring of latitude. Each ring turns as a whole with the wind that steers it there, at a constant rate whose period is a whole number of microseconds. So the place of a system is exact at any age, and a read visits only the cells beside it, on day 1 and on day 9000. The plan of ADR 0030 had fixed cells: a low that travels 4,000 km would then have to be looked for in dozens of them.

**The Climate is met by itself.** Systems are spread evenly over the ground and over time, so the sum of their rain has a mean known beforehand; the Climate's rain divides by it. How dry a place is changes how many of the systems bring rain there, not only how much. What a Kind adds to wind and temperature has its mean taken away. The engine does all this by integrating the Kind's shape once, so a Kind of the game's own can't spoil the Climate either.

**Seams.** A `WeatherKind` says how large, how long, how many, where, and what it does at a point of itself. The engine places it, moves it, fades it in and out, and holds its mean. A `WeatherOverride` is laid on top with `BodyWeather.With(...)`, which gives a new weather that shares all tables; so forecasts, wind and rain see the same overrides.

**Tests:** the same bits in any order and on eight threads; no allocation; as many systems asked on day 9000 as on day 1; rain, wind and warmth against the Climate; the largest step along walks over poles, cube edges and ring borders; a Kind of the game's own, leaving one out, overrides, no air. **Budget:** the aim was 2 µs a read and 20 ms to make. Built: 2.5 µs and 0.3 s [M], so 100 reads a Tick take 0.3 ms. In the sample a worker makes it once the Bake is done, with the first step of B10e, and the air stays as it is until then; B10b, which touches the Climate's winds anyway, can keep them in the Bake.

## B10c: the wind, in detail

| Part | How | Read by |
| --- | --- | --- |
| Prevailing wind, lows, fronts | B10a | everybody |
| Gusts | A sum of some 16 waves in time and place, carried along by the wind's own integral: no pattern may race when the wind turns | Vehicles, cloth, projectiles; the grass draws the same ones |
| Height | A logarithmic law over the ground's own roughness (sea 0.2 mm, grass 3 cm, forest 1 m) up to about 1 km, then the wind aloft | sail, glider, clouds |
| Ground | Faster over ridges, along valleys, sea breeze and slope winds, from the Body Map alone | everybody |
| Rising air | Sunny slopes and thermals by the sun's height, ridge lift from wind and slope | glider, birds, smoke |

## Who reads the wind

Today `Renderer.Wind` is one direction, speed and gust share for the whole picture, set by the sample from its Recipe. Each reader below works out its own gusts from it. They move **one at a time**, each in a pull request of its own. The first step of every move feeds the new source with today's constant wind and shows the same picture; the second lets the weather in, with the maintainer's yes.

| Order | Reader | Its stand-in today | How it moves |
| --- | --- | --- | --- |
| 1 | `Renderer.Wind`, set by `DawnScene` | A constant from the sample's Recipe | Asks `IAtmosphere.Wind` at the player once a Tick, blended over seconds. An override by hand still wins |
| 2 | Banner, cloak, tails (`Renderer.WindAt`) | The mean wind times the gust of the grass at that place | The same call answers from B10c's gusts at the chain's own height |
| 3 | Flame, embers, smoke, foot dust (`EffectWorld`) | The mean wind times a gust that has no place | Each Effect asks at its own place. Its [two sums of the wind](../design/effects.md) stay, so nothing jumps |
| 4 | Grass (`GrassWind`) | Gusts from a noise that travels with the mean wind | Reads the wind map; the noise only fills in below the map's cell |
| 5 | Trees and bushes (`wind.slang`, `FoliageWind`) | A gust phase drawn by lot for each tree | Reads the wind map, so gusts run through a wood |
| 6 | Clouds (`AtmospherePass.Clouds`) | Twice the ground's wind, summed Frame by Frame | Wind aloft from the map; the sum stays. Cover from the weather waits for the Weather look phase |
| 7 | Water's ripples | A light breeze whatever the wind | With B10g |

Reduced motion stays a switch before all of them.

## Decisions

| # | Question | Decision |
| --- | --- | --- |
| 1 | How large and how fast is weather? Earth's lows are 2,000 km wide and take two days to pass, so one evening of play sees one kind of weather | The maintainer, 2026-12-31, on the recommendation: "Yes to both". Earth's size is the engine's default; the sample takes a quarter of it (`WeatherRecipe.Size = 0.25`), so a front passes about once a day. Systems get smaller and shorter-lived by the same share; the wind gets no stronger. It stays one value, to be looked at again once the weather is seen in the game |
| 2 | Which reader moves first? | The order above (orchestrator, 2026-12-31): each move by itself, first with the same picture |

## Risks

| Risk | Signal | Way out |
| --- | --- | --- |
| The weather looks like a pattern of discs | The map of one moment | More Kinds and shapes; showers in B10b |
| Real wind is too strong or too weak for the approved meadow | B10e's first pictures | `WindFactor`, or the sample's home in a sheltered place |
| Two readers disagree during the move | Banner against grass | Both answer from one call before either changes |
