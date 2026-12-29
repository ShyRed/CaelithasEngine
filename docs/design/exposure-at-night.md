# Exposure at night

Status: built (L1; the small lit part with #451) · Package: `CaelithasEngine.Rendering` · Code: `AutoExposure.LocalLightStops`, `AutoExposure.LocalLightMostStops`, `AutoExposure.DarkAdaptationTopSpeed`, `ExposureMeter`

How a night with torches and fires is exposed. The meter itself is in [exposure.md](exposure.md), the lights in [local-lights.md](local-lights.md). Without a local light, and by day, nothing here applies.

## A large lit part

A mean of logs has no lower end: the black ground past a fire's reach pulls it down until the fire's own circle blows out. So once a View takes a `LocalLight`, the picture's brightest quarter (ranks 0.72 to 0.97) may show at most `LocalLightStops` against Middle Grey, −1 by default. It counts only where that quarter outshines the open light, 1 to 3 EV above a grey card in it, and only at night: fully up to an open light of 0.5 cd/m² (a full moon's is 0.1), not from 16 (deep in civil twilight) on.

## A small lit part

Since [#451](https://github.com/ShyRed/CaelithasEngine/issues/451). A room seen through its door, or a tower lit from inside, fills less than that quarter, so the rule above meters the black night around it. At a door 5 m from a fire of 150 cd the exposure stood on the sample's EV100 −4 clamp and the walls ran to cream. They lay some 7 to 10 stops over Middle Grey, and the meter saw 3 to 4: past `PostEffects.HoldColorStops` a stop of firelight counts a quarter, and the Scene Target it counts already has that. So `ExposureMeter` first gives those stops back, then goes through the shares of the picture from the brightest down. A share's mean may lie `AutoExposure.LocalLightMostStops` over Middle Grey, 2 by default. What lies above it counts by how large the share is: nothing under a 250th of the picture, all of it from a sixteenth, smoothly between, and the share that asks for most decides.

- No threshold flips while walking up, and more or brighter light never opens the exposure. It asks for the same whatever the exposure of the Frame it counted.
- The start of a 250th is a choice: from a 4,000th on, the tower was darkened from 76 m already, and at 18 m its night lost the stars.
- What shows brighter than held firelight can, 6 stops over Middle Grey, is the moon or a star and isn't counted.
- It is the same exposure for the whole picture, so the night around a bright door gets darker with it. The local exposure pass could darken the door alone, but it is the identity in Photoreal ([exposure.md](exposure.md#metering)), and Low has no time for it.

## Back into the dark

Who turns away from a fire's door is some 7.75 EV from the night. At `AutoExposure.DarkAdaptationSpeed`, 1 EV a second, it is readable (half a stop off) after 7.9 s. A real eye takes minutes, but a player waits. So a game may set `AutoExposure.DarkAdaptationTopSpeed`; the sample has 3 (maintainer, 2026-12-29), and other games stay as they were.

| Reckoned seconds until half / a tenth of a stop is left | Without | Top speed 3 |
| --- | --- | --- |
| From the fire's door into the night | 7.9 / 10.3 | 4.4 / 6.8 |
| From the tower at 18 m into the night | 1.7 / 4.2 | 1.7 / 4.2 |
| By day from the meadow into the forest | 2.2 / 4.6 | 2.1 / 4.5 |

A higher `DarkAdaptationSpeed` would hurry the day as well, as a cloud's shadow is a small step. The top speed only counts for large ones ([exposure.md](exposure.md#adaptation)).

## Tests

`ExposureMeterTests`, without a GPU: the seconds above from the door and by day; a night's lit part from nothing to all of the picture, without a jump; walls seen through a door at `LocalLightMostStops`, and the brighter the smaller they are, whatever the Frame's exposure; a fire that swings by 30% eight times a second, which moves the exposure by a few hundredths of an EV.
