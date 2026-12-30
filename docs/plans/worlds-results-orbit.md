# Worlds results: from orbit

What W1c of the [Worlds phase](worlds.md) built and measured. The slice is in [worlds-sessions-base.md](worlds-sessions-base.md#w1c-the-home-body-from-orbit).

## W1c. The home body from orbit

**Built** (research: [orbit-views.md](../research/orbit-views.md)):

- The sample's `--stop orbit`, 400 km straight above `coast`, and `--descend <seconds>`, the way down for a `--record` or `--measure`. The picture holds 59% land [calc, a map on the processor].
- Haze and sunlight for an eye above the air ([atmosphere-and-sky.md](../design/atmosphere-and-sky.md)). Before, the ground had no haze from orbit, and all of it at once below 160 km.
- Terrain that reaches farther from high up, `TerrainOptions.HighReach` ([terrain-detail.md](../design/terrain-detail.md)), and calmer slopes ([terrain-rendering.md](../design/terrain-rendering.md#from-high-up)).
- Of these, only `HighReach` waits for a game to ask for it. The haze, the light, the calmer slopes and the clouds' fade show in every game from high up. The `terrain-wireframe` golden, taken from 300 km, changed by the slopes: up to 23 of 255 in the ground's shading, with every line where it was.
- Clouds and their shadows fade out with the eye's height ([clouds-and-weather-look.md](../design/clouds-and-weather-look.md)). From orbit there are none; the maintainer finds that fine for now ([#365](https://github.com/ShyRed/CaelithasEngine/issues/365)).
- **Fixed on the way:** on a fast descent the clouds broke into a grid of dots. Pixels not traced in a Frame kept the distance from where the eye had been, and so lay behind the ground: 909 m off on average in the test, 80 m now.
- **A change of look:** the far forest no longer darkens towards the sun when seen steeply. Views up to 30 degrees below the horizontal are as before.

**Accepted** by the maintainer on 2026-12-23 as the base for judging rivers and landscapes, with the sea as it is and the forest's change from above.

**Measured** on a laptop RTX 3070 (115 W): High, Photoreal, 67% to 1920 x 1080, TAA, uncapped, before the forest's change.

| GPU Frame | p50 | p95 |
| --- | --- | --- |
| `orbit`, `HighReach` 1 | 8.1 ms | 8.9 ms |
| `orbit`, `HighReach` 2, the sample's | 10.1 ms | 10.3 ms |
| `orbit`, `HighReach` 4 | 13.0 to 13.1 ms | 13.4 to 13.5 ms |
| `coast`, two runs | 4.41, 4.35 ms | 4.62, 4.59 ms |
| `coast` on main, two runs | 4.38, 4.35 ms | 4.61, 4.64 ms |
| The 20 s descent, `HighReach` 2 | 6.8 ms | 9.9 ms |

- **`orbit` costs more than twice `coast`.** Shading the ground takes 4.5 ms and the sea 3.0 ms at `HighReach` 2. The cost follows the number of triangles, which are a few pixels wide there and probably shade most pixels several times.
- **Streaming keeps up:** at `HighReach` 4, the hardest case, 3,073 Surface Chunks came in over the descent, and after its first Frame none took longer than 15.2 ms.
- **Haze** from 400 km against the reference: light added 0.138 against 0.138, light let through 0.856 against 0.857.
- **On the ground nothing changed:** in still air, `edge`, `meadow` and `coast` differ from main as much as two launches of main do.

**Left:**

- Clouds seen from orbit ([#365](https://github.com/ShyRed/CaelithasEngine/issues/365)).
- The beach's texture repeats show as stripes from above ([#372](https://github.com/ShyRed/CaelithasEngine/issues/372)).
- Thin cloud outlines around mountains that reach into them ([#373](https://github.com/ShyRed/CaelithasEngine/issues/373)).
- Mountains look flat from orbit ([#374](https://github.com/ShyRed/CaelithasEngine/issues/374)).
- From orbit the ground gets almost no sky light ([#375](https://github.com/ShyRed/CaelithasEngine/issues/375)); nothing looks too dark for it yet.
- The heights all this works by fit only an Earth-sized body, and games can't set how calm slopes get ([#377](https://github.com/ShyRed/CaelithasEngine/issues/377)).
- Grass is far brighter than measured meadow and rings the coasts: W6's palettes.

## Finer ground from space at High and Ultra

From space the sample's ground had one point about every 2 km from 234 km up, so small craters fell between them and rivers broke into rows of dots. `RenderingSettings.OrbitReach` makes the fine levels reach farther there: 4 at High and Ultra, in full from 60 km up. It grows with the height to there, so nothing changes below some 30 km. (2026-12-29, on the coarse ground of a moon with craters and Fire Islands, and the home world, counted without a GPU at High.)

| Eye at rest | Slots of 2,048 at 2 | at 4 | Triangles in view at 2 | at 4 |
| --- | --- | --- | --- | --- |
| 45 km, where 3 is reached | 602 to 858 | 930 to 1,306 | 1.2 to 1.7 million | 2.1 to 2.9 |
| 60 km | 534 to 794 | 1,166 to 1,678 | 1.1 to 1.6 | 2.8 to 4.1 |
| 90 km | 510 to 750 | 1,090 to 1,574 | 1.1 to 1.5 | 2.5 to 3.8 |

- **A flight down** from 400 to 1.5 km in 40 s, over each of the three: at most 1,678 slots, and the pixel error never changed, so nothing swings.
- **Why not all the way down:** at 4 the home world at 30 km asked for more than the pool holds, and all of its ground got coarser, 8.8 pixels instead of 8.
- **3 was not enough:** the moon and the rivers looked nearly as at 2. 6 showed hardly more than 4, and the pool ran short in 7 of 18 views.
- **Low and Medium stay at 2.**

**The GPU's time,** p50 of 5 s over Fire Islands, Photoreal, the eye still (2026-12-30):

| Height | RTX 5090, High, 1920 x 1080: at 2 | at 4 | AMD integrated GPU (RDNA 2), High, 1280 x 720: at 2 | at 4 |
| --- | --- | --- | --- | --- |
| 60 km | 1.34 to 1.36 ms | 1.83 to 1.86 ms | 53.9 ms | 69.6 ms |
| 234 km | 1.33 ms | 1.76 to 1.79 ms | 52.2 ms | 67.1 ms |
| 1,200 km | 1.48 to 1.54 ms | 2.23 to 2.28 ms | 61.5 ms | not measured |

- **Two passes each on the RTX 5090,** one on the AMD GPU. The RTX 5090 changes between two speeds within a pass, so its p95 is up to twice the p50, in both versions; one pass at 2, from 234 km, ran mostly at the slower one, 2.25 ms, and isn't in the table.
- **At High the AMD GPU is far too slow with or without it,** and takes 29% longer with it. At Low, which is meant for it, nothing changes: 22.3, 21.1 and 26.2 ms, before and after.
