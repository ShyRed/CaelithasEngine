# M4's second half: weather, wind, water and vehicles

Status: accepted, B10a built, B10c, B10d and B10b1 to B10b4 in review · Slice B10 of [m4-bodies-in-motion.md](m4-bodies-in-motion.md), cut into pull requests. Design: [weather.md](../design/weather.md), [ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md). Research: [procedural-weather.md](../research/procedural-weather.md) and its [check of 2026-12-31](../research/procedural-weather-sources.md#6-checked-again-2026-12-31). [M] marks measured numbers, [calc] reckoned ones, [A] judgement.

**At the end:** one air. The same front that bends the grass fills the sail, lifts the glider, raises the sea and can be read in a forecast.

## The pieces

Days are nominal [A]. **Look:** OK needs the maintainer's approval on pictures; "same" means the picture stays as it is.

| # | Piece | What a game gets | An unlike use that proves it | Days | Needs | Look |
| --- | --- | --- | --- | --- | --- | --- |
| B10a | Weather core, headless | `BodyWeather.At(direction, height, time)`: wind, temperature, rain and snow for any body and time; lows with fronts, areas of rain; own Weather Kinds; overrides; `IAtmosphere.Wind` | A desert body whose only Kind is a dust storm of the game's own; a body without air | 3 | – | same |
| B10b1 | The day and the year in the weather | Warm afternoons and cool nights, [rain by season](../design/weather.md#the-day-and-the-year), from the star's place over the body | A day of 60 hours; a body that keeps one face to its star | 1 | B10a | same |
| B10b2 | Showers and lightning | Showers inside the areas of rain, most in the afternoon on land; times and places of strikes as a list for an area and a span | A farm with showers and no lightning; a haunted moor with lightning and no rain | 2 | B10b1 | same |
| B10b3 | Air that the sun moves | Thermals, sea breeze and slope winds, in `Air` alone and back under 5 µs a read | A glider over a hot plain; a coast at night | 2 | B10b1, B10c | same |
| B10b4 | Land brakes its wind | A mean as measured over land, the sea's as it was, no step between | A bare moon-grey desert and a forest; a game with 0 | 0.5 | B10c | same |
| B10c | Wind near the ground | Gusts anybody can read on the processor, roughness of sea, grass and forest, valleys and ridges from the Body Map, lift along slopes for a glider | A sail at 10 m and a glider at 1,000 m over the same place | 3 | B10a | same |
| B10d | The GPU wind map | [One map of the gusts around each camera](../design/gust-map.md) that shaders read; `Renderer.Wind` stays as the override for tests | Grass at the player's feet and clouds at 2 km from one map | 2 | B10c | same, by override |
| B10e | The readers move over, one pull request each | See [below](#who-reads-the-wind) | – | 3 | B10d | OK each |
| B10f | Weather as game state | `WeatherOverride` as a replicated component; wetness and snow depth; fog's sight; a forecast; climatology above 60x Time Warp | A spell's storm over a village; a farm that only asks "does it rain tomorrow?" | 3 | B10b | same |
| B10g | Gameplay waves | A sum of waves to float on, from wind, fetch and swell ([water.md](../design/water.md)) | A pond and an ocean | 3 | B10a | same |
| B10h | [Clear water](../design/clear-water.md) | The bed and what stands in it through clear shallows, bent by the ripples; clear and muddy water side by side. Three pull requests: the way to draw it (off), the look, the kinds | A green acid. Glass and ice need a pass after the mist and are a piece of their own | 4 | – | Ref, OK |
| B10i | Boat | Buoyancy and a sail as parts of any Vehicle | A raft without a sail; a barrel | 3 | B10g, B10h, B10c | Ref, OK |
| B10j | Glider | Wings as parts, rising air | A kite on a rope | 3 | B10c | Ref, OK |
| B10k | Cart | Wheels, a hitch | A hand cart without an animal | 3 | B9 | Ref, OK |

About 33 days for the 26 planned: moving each reader over by itself (B10e, 3 days) and weather as game state (B10f, 3 days: replicated overrides, wetness, a forecast) were not in the first count, and the day and the year in the weather (B10b) were counted within the core. **Order:** B10a, then two lanes: B10c, d, b, e in one; B10h, B10g in the other. Then boat, glider, cart. B10f goes where there is room, before the Weather look phase. Rain, clouds and wet ground to look at stay in that phase.

**What a game may leave out:** all of it. Nobody makes a `BodyWeather` by itself: not `UseGameDefaults()`, not a body. Without one the air is still, nothing is computed and nothing is kept. No piece brings a game rule: that rain puts out a fire or lightning hurts is a Feature a game adds.

## B10a: the weather core

**Rings that turn.** A Weather System stands in one cell of a ring of latitude. Each ring turns as a whole with the wind that steers it there, at a constant rate whose period is a whole number of microseconds. So the place of a system is exact at any age, and a read visits only the cells beside it, on day 1 and on day 9000. The plan of ADR 0030 had fixed cells: a low that travels 4,000 km would then have to be looked for in dozens of them.

**The Climate is met by itself.** Systems are spread evenly over the ground and over time, so the sum of their rain has a mean known beforehand; the Climate's rain divides by it. How dry a place is changes how many of the systems bring rain there, not only how much. What a Kind adds to wind and temperature has its mean taken away. The engine does all this by integrating the Kind's shape once, so a Kind of the game's own can't spoil the Climate either.

**Seams.** A `WeatherKind` says how large, how long, how many, where, and what it does at a point of itself. The engine places it, moves it, fades it in and out, and holds its mean. A `WeatherOverride` is laid on top with `BodyWeather.With(...)`, which gives a new weather that shares all tables; so forecasts, wind and rain see the same overrides.

**Tests:** the same bits in any order and on eight threads; no allocation; as many systems asked on day 9000 as on day 1; rain, wind and warmth against the Climate; the largest step along walks over poles, cube edges and ring borders; a Kind of the game's own, leaving one out, overrides, no air. **Budget:** the aim was 2 µs a read and 20 ms to make. Built: 2.5 µs and 0.3 s [M], so 100 reads a Tick take 0.3 ms. In the sample a worker makes it once the Bake is done, with the first step of B10e, and the air stays as it is until then. With B10b1 it takes 0.1 s more. All of it stays out of the Bake: a new layer there would give each later stage a new key, and each player a new Bake.

## B10c: the wind near the ground

Built: [wind.md](../design/wind.md). Two things differ from the first draft. The gusts are not carried by the wind's own integral, as that has no formula where the wind changes from place to place; the pattern is made anew every minute instead. And **thermals, sea breeze and slope winds move to B10b3,** as they need the time of day. `SteadyWind` came in addition: B10e's first steps feed today's constant wind through it.

## Who reads the wind

Today `Renderer.Wind` is one direction, speed and gust share for the whole picture, set by the sample from its Recipe. Each reader below works out its own gusts from it. They move **one at a time**, each in a pull request of its own. The first step of every move feeds the new source with today's constant wind and shows the same picture; the second lets the weather in, with the maintainer's yes.

| Order | Reader | Its stand-in today | How it moves |
| --- | --- | --- | --- |
| 1 | `Renderer.Wind`, set by `DawnScene` | A constant from the sample's Recipe | The weather's wind at the player, blended over seconds (`Wind.Towards`). An override by hand still wins. The sample's first morning keeps its breeze, then the weather takes over |
| 2 | Banner, cloak, tails (`Renderer.WindAt`) | The mean wind times the gust of the grass at that place | The same call answers from B10c's gusts at the chain's own height |
| 3 | Flame, embers, smoke, foot dust (`EffectWorld`) | The mean wind times a gust that has no place | Each Effect asks at its own place. Its [two sums of the wind](../design/effects.md) stay, so nothing jumps |
| 4 | Grass (`GrassWind`) | Gusts from a noise that travels with the mean wind | Reads the wind map; a noise fills in below the map's cell. Went first, with 1 and 2, as its field would jump in a wind that turns; still fed with a constant |
| 5 | Trees and bushes (`wind.slang`, `FoliageWind`) | A gust phase drawn by lot for each tree | Reads the wind map, so gusts run through a wood |
| 6 | Clouds (`AtmospherePass.Clouds`) | Twice the ground's wind, summed Frame by Frame | Wind aloft from the map; the sum stays. Cover from the weather waits for the Weather look phase |
| 7 | Water's ripples | A light breeze whatever the wind | With B10g |

Reduced motion stays a switch before all of them.

## Decisions

| # | Question | Decision |
| --- | --- | --- |
| 1 | How large and how fast is weather? Earth's lows are 2,000 km wide and take two days to pass, so one evening of play sees one kind of weather | The maintainer, 2026-12-31, on the recommendation: "Yes to both". Earth's size is the engine's default; the sample takes a quarter of it (`WeatherRecipe.Size = 0.25`), so a front passes about once a day. Systems get smaller and shorter-lived by the same share; the wind gets no stronger. It stays one value, to be looked at again once the weather is seen in the game |
| 2 | Which reader moves first? | The order above (orchestrator, 2026-12-31): each move by itself, first with the same picture |
| 3 | What becomes of the approved meadow? | Its first morning keeps the approved breeze and then goes over into the weather, as a value of the sample's Recipe. The home's weather blows over a small map of its own, as the home has no Body Map (orchestrator, 2026-12-31) |

## Risks

| Risk | Signal | Way out |
| --- | --- | --- |
| The weather looks like a pattern of discs | The map of one moment | More Kinds and shapes; showers in B10b2 |
| Real wind is too strong or too weak for the approved meadow | B10e's first pictures | `WindFactor`, or the sample's home in a sheltered place |
| Two readers disagree during the move | Banner against grass | Both answer from one call before either changes |
