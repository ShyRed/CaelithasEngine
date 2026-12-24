# Nature foundation results: Low on the integrated GPU

Where Low stands on an AMD integrated GPU (RDNA 2, two compute units), measured on 2026-12-24 against the maintainer's target: 30 fps, 33.3 ms p95, at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)). Since then the terrain got cheaper at Low ([below](#the-half-terrain-grid)). The first measurement is N4a's ([nature-results-baseline.md](nature-results-baseline.md#low-on-the-amd-integrated-gpu)); the ideas for reaching the target are in [nature-igpu-levers.md](../research/nature-igpu-levers.md).

**In short, with the [half terrain grid](#the-half-terrain-grid):** `coast` and `meadow` meet the target, `meadow` narrowly: its shadow redraws are 3.6 % of the Frames, just short of the 5 % that would set the p95. `edge` misses it by the redraws, and without them by 0.6 ms standing and 2 walking, `interior` by far.

**Before it,** as the tables down to that section show: only `coast` met the target. `orbit` did in GPU time, but its Frame interval was 34.1 ms p95. No single setting tried brought `edge` or `interior` there. The largest causes need engine work. At p50 they were the terrain's two passes, whose cost hardly depends on pixels and so most likely comes from its triangles, and in the forest the foliage. At p95 they were, and are, the whole redraws of the shadow cascades.

## Where Low stands

ms, p50 / p95. "Over" is the p95's distance from 33.3 ms. The last column leaves the `shadows` pass out of each Frame.

| Place, state | GPU Frame | Over | Main thread | Without `shadows` |
| --- | --- | --- | --- | --- |
| `coast` standing | 23.5 / 23.8 | met | 1.1 / 1.4 | 23.2 / 23.4 |
| `orbit` standing | 32.9 / 33.1 | met by 0.2; Frame interval 34.1, over by 0.8 | 1.2 / 1.3 | 32.8 / 33.0 |
| First 20 s after Play, two launches | 30.6 / 40.2 | 6.9 | 1.4 / 2.3 | 30.1 / 30.4 |
| `meadow` standing | 31.1 / 41.0 | 7.7 | 1.4 / 1.5 | 30.7 / 30.9 |
| `edge` turning, 6° a second | 46.3 / 58.4 | 25.1 | 1.5 / 1.7 | 43.1 / 49.1 |
| `edge` standing | 46.7 / 73.6 | 40.3 | 1.4 / 1.5 | 46.0 / 46.5 |
| `edge` standing, Anime | 46.3 / 73.8 | 40.5 | 1.4 / 1.5 | 45.6 / 46.1 |
| `edge` walking | 51.8 / 78.4 | 45.1 | 1.4 / 1.6 | 49.9 / 52.0 |
| N4a's 60 s walk, two rounds | 60.0 / 88.4 | 55.1 | 1.5 / 1.7 | 53.2 / 57.0 |
| `interior` standing | 66.8 / 97.6 | 64.3 | 1.4 / 1.6 | 61.0 / 61.3 |
| `close` standing | 69.4 / 100.7 | 67.4 | 1.4 / 1.6 | 62.4 / 62.7 |

## What each lever saves

ms saved against Low in the same round, round 1 / round 2, all measured. A minus is slower. The last column describes pictures of the lever; where it says "not pictured", it is what the setting should do. The pictures were taken in still air, the timed runs in the default wind. A drift (below) spoils some rounds at `edge`: for `Grass=false` trust round 2, for the density and the reach of 400 m round 1.

| Lever | p50 | p95 | p95 without `shadows` | What one sees |
| --- | --- | --- | --- | --- |
| **At `edge`** | | | | |
| Reach 400 m, from 1 km | 4.5 / 6.7 | 27.0 / 29.1 | 4.4 / 6.8 | The far forest is gone, its hills are bare |
| `Grass=false` | 2.9 / 4.0 | 2.8 / 3.0 | 2.3 / 3.7 | No grass or flowers: a plain green ground |
| `Shadows=Off` | 1.7 / 2.0 | 28.0 / 28.0 | 0.8 / 1.0 | No sun shadows (not pictured) |
| `Density=0.3`, from 0.6 | 0.7 / 2.6 | 6.7 / 8.3 | 0.2 / 2.4 | A slightly thinner forest edge |
| `Sharpness=0` | 0.8, its pass | 0.8, its pass | 0.8, its pass | Softer (not pictured) |
| `ContactShadows=false` | 0.6 / 0.6 | 0.4 / 0.7 | 0.4 / 0.6 | Grass and rocks sit less firmly (not pictured) |
| `DetailBias=2`, from 1 | 0.2 / 0.5 | 0.0 / 0.1 | 0.0 / 0.2 | Almost nothing |
| `ParallaxSteps=0` | none in its pass | none in its pass | none in its pass | Not pictured; the Frame read 2.1 / 0.3 slower, the drift |
| `Shadows=Minimal` | −4.8 / −5.0 | 21.6 / 21.1 | 0.1 / 0.0 | No shadows past 100 m (not pictured) |
| Render Scale 0.67, from 0.5 | −8.0 / −6.7 | −8.1 / −7.5 | −8.6 / −6.9 | Sharper |
| Reach 1.5 km | −9.0 / −6.7 | −15.7 / −13.7 | −9.2 / −6.8 | More far forest |
| `TemporalAa=false`, draws at 100% | −17.3 / −17.7 | −17.1 / −17.5 | −17.9 / −17.9 | Not pictured |
| **At `interior`** | | | | |
| `DetailBias=2` | 12.8 / 11.8 | 12.8 / 11.4 | 12.4 / 11.6 | Plainer, larger leaf cards near the player |
| `Density=0.3` | 7.9 / 7.1 | 15.2 / 13.8 | 6.3 / 5.6 | Visibly fewer trees, more light and grass |
| `Shadows=Off` | 7.5 / 7.6 | 37.7 / 37.6 | 1.3 / 1.4 | No sun shadows (not pictured) |
| Reach 400 m | 4.7 / 4.2 | 28.8 / 28.0 | 4.4 / 4.3 | Almost nothing: near trees hide the rest |
| Render Scale 0.67 | −5.3 / −4.9 | −5.3 / −5.7 | −5.5 / −5.1 | Sharper |

- **Low alone:** the bias, the density, the reach, the shadows and the sharpness are in the Quality table (`QualityLevel`), so they can change at Low without touching the others. The switches `RenderingSettings.ContactShadows` and `RenderingSettings.Grass` need a field there first.
- **No setting of their own:** flowers and water. Water costs 1.1 ms at `edge`, 2.4 at `meadow`, 3.1 at `coast` and 10.8 at `orbit`.

## What bounds it

- **Not the CPU:** the main thread takes about 1.5 ms, at most 2.3 at p95 just after Play. The Frame interval stays within about 0.5 ms of the GPU Frame at p50 and 1.2 at p95.
- **Probably not presenting to the other GPU's display:** the `present` pass takes 0.3 ms. A copy between the GPUs that the Frame waits for would show in the gap above. One that slows the passes through shared memory would not, and that was not tested.
- **Most likely the terrain's triangles, at p50.** With 1.8 times the pixels, `EarlyDraw` stays at 9.1 ms and `SolidShading` goes from 8.6 to 9.6. Extrapolated, about 16 ms of the two at `edge` don't depend on pixels. `EarlyDraw` also follows the terrain triangles from stop to stop: 2.9 to 4.2 ms a million. `SolidShading` follows them less well. No run changed the triangles alone, so the cost of each draw, vertex fetches or tiny triangles could have a share.
- **Moving adds about 3 ms** to `EarlyDraw` at the same terrain triangles (9.1 standing, 12.2 walking). That fits the second placement for motion that the levers' research names, but it was not isolated.
- **Pixels:** TAA (5.5), post (2.0) and sky (1.2) cost about 8.7 ms everywhere.
- **Foliage at `interior`** takes 30.1 ms: 18.8 draw, 11.1 shading, 0.3 cull, for 53,000 visible instances and about 1.0M triangles. It is probably mostly triangles. 1.8 times the pixels adds 1.5 to 2.3 ms to the draw and 1.0 to the shading, while `DetailBias=2` cuts them from 18.4 and 11.0 to 12.0 and 5.0 (round 1) and the triangles to about 0.3M; its fewer cards also overlap less. About 44,000 instances stand past 400 m and cost about 4 ms.
- **Foliage at `edge` is different:** 50,000 instances with under 0.1M triangles still take 11.9 ms, and 1.8 times the pixels adds 4.5 ms to the draw. There it is pixels or the number of instances.
- **Memory** was not separated from the rest.

**The p95 is the shadow redraws.** Each cached cascade redraws whole when the sun has turned 0.05° ([sun-shadows.md](../design/sun-shadows.md#refresh)). The day is 24 h and Universe Time runs at 20 times real speed, so that is about every 0.6 s; at `edge` the redraws came every 0.64 s. The far cascade costs about 27 ms there and 31 at `interior`. Spreading each redraw over 8 Frames is **estimated** from the recorded Frames at about 33 ms p95 at `meadow`, 51 to 55 at `edge` and 71 to 74 at `interior`. The p50 would rise by about 1 to 4 ms at the last two. It assumes that both cached cascades may redraw in the same Frame, which today's rule forbids, as only about 13 and 9 Frames lie between redraws there ([#407](https://github.com/ShyRed/CaelithasEngine/issues/407)).

## Passes

ms at p50; `shadows` as p50 / p95. Groups are summed per Frame. The triangles include the shadows'.

| Place | Early draw | Solid shading | Foliage | Grass | TAA | Water | `shadows` | Triangles |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `meadow` | 6.5 | 7.1 | 0.2 | 5.1 | 5.4 | 2.4 | 0.3 / 10.2 | 1.9M |
| `edge` | 9.1 | 8.6 | 11.9 | 5.8 | 5.5 | 1.1 | 0.7 / 27.6 | 2.6M |
| `edge` walking | 12.2 | 8.4 | 12.0 | 6.2 | 5.5 | 1.3 | 1.5 / 28.5 | 2.8M |
| `interior` | 9.1 | 9.4 | 30.1 | 1.2 | 5.5 | 1.2 | 5.7 / 36.4 | 3.6M |
| `close` | 9.0 | 9.2 | 31.7 | 1.2 | 5.5 | 1.1 | 7.0 / 38.1 | 3.6M |
| `coast` | 4.8 | 5.5 | 0 | 0.4 | 5.4 | 3.1 | 0.3 / 0.6 | 1.3M |
| `orbit` | 4.3 | 8.3 | 0 | 0.3 | 5.5 | 10.8 | 0.1 / 0.1 | 1.6M |
| 60 s walk | 12.2 | 8.6 | 18.1 | 2.0 | 5.5 | 1.4 | 6.4 / 34.4 | 3.7M |

**Against N4a:** the walk went from 63.6 / 96.4 to 60.0 / 88.4 ms. The two differ in more than the build: driver 26.11.2 then and 26.12.1 now, and FIFO then and uncapped now. Both ran in still air.

## The half terrain grid

Slice B of the plan, measured on 2026-12-24 after the tables above, which stand for `main` before it. Low draws every terrain Node at every second row and column (`TerrainGrid.Half`, [terrain-rendering.md](../design/terrain-rendering.md#the-half-grid)). ms, p50 / p95, 10 s windows, two rounds in one launch that agree within 0.2 at p50; the first is shown, full grid → half grid.

| Place | GPU Frame | Without `shadows` | `EarlyDraw` + `SolidShading`, p50 | `shadows` | `terrainTriangles`, p50 |
| --- | --- | --- | --- | --- | --- |
| `coast` ¹ | 23.1 / 23.5 → 16.0 / 16.4 | 22.7 / 23.0 → 15.6 / 15.8 | 9.9 → 4.0 | 0.3 / 0.6 → 0.4 / 0.8 | 1.32M → 0.46M |
| `meadow` | 30.0 / 31 to 40 ² → 21.4 / 22.6 | 29.6 / 29.8 → 20.9 / 21.1 | 12.6 → 5.1 | 0.3 / 1 to 10 ² → 0.5 / 1.7 | 1.66M → 0.59M |
| `edge` ¹ | 45.7 / 73.0 → 34.2 / 61.4 | 45.1 / 45.6 → 33.4 / 33.9 | 16.9 → 5.8 | 0.6 / 27.7 → 0.8 / 27.9 | 2.20M → 0.71M |
| `edge`, walking | 49.6 / 77.1 → 35.8 / 62.9 | 48.1 / 49.0 → 34.6 / 35.3 | 19.5 → 6.7 | 1.5 / 28.5 → 1.0 / 28.1 | 2.20M → 0.73M |
| `interior` | 65.2 / 95.9 → 54.2 / 84.6 | 59.2 / 59.5 → 48.0 / 48.2 | 17.3 → 6.8 | 6.0 / 36.5 → 6.4 / 36.4 | 2.18M → 0.71M |

¹ Measured with the dropped lever 3 (below) still in place, which read 0.5 to 0.6 ms higher with the full grid at the other two stops, and within 0.2 with the half grid.

² Redraws are exactly 5 % of the Frames, so the p95 falls on either side of them. Both grids had 16.

- **The cost was geometry.** A quarter of the ground's triangles takes 59 to 66 % off the two passes.
- **Triangles** fall to a third, not a quarter: the shadows' casters were on the half grid already, and one level more is drawn near the camera. The two together are about 0.16M to 0.19M at `meadow` and `edge`.
- **The p95 is still the shadow redraws** ([#407](https://github.com/ShyRed/CaelithasEngine/issues/407)): at `edge` and `interior` they are as dear as before. At `meadow` they are as many as before, but among more Frames, so most of the p95's fall is that and not cheaper redraws. Without that pass, `edge` is at 33.9 ms p95 and its walk at 35.3.
- **High is as it was:** the walk at `edge` on the RTX 5090 took 3.33 / 4.10 ms on `main` and 3.30 / 4.12 with this, one 10 s round each.

**Contact on rougher ground.** A CPU probe (not committed) compared the drawn ground with the level-17 triangles objects stand on, at 36,000 random points 2 to 1,000 m from six cameras, 8 px at 360 rendered lines. Within 57 m the two grids are alike. Past it, the largest gap in rendered pixels:

| Ground | Full | Half |
| --- | --- | --- |
| Dawn sample | 0.01 | 0.06 |
| 16 detail octaves, 1.5 km | 0.07 | 0.15 |
| 16 detail octaves, 5 km | 0.22 | 0.50 |
| 18 detail octaves, 3 km | 0.16 | 0.30 |

On the roughest that is 1.1 m at up to 1 km, and 9 cm (0.33 pixels) between 57 and 115 m. Pops were not probed there ([#410](https://github.com/ShyRed/CaelithasEngine/issues/410)).

**Tried and dropped,** so nobody need try them again:

- **Strips in the index buffer** ([lever 2](../research/nature-igpu-levers.md#2-the-levers)). The same triangles in strips six quads wide should shade 37 % fewer vertices. The two passes took 9 to 13 % *longer* on the integrated GPU at every place, and as long on the RTX 5090 (0.5 ms). Strips of 16 were about 4 % slower, in 1 s windows only. Row order is also the faster one on the half grid, by 1 to 8 %. Why was not found: this GPU does not reuse vertices as the model of 14 to 32 recent ones says.
- **Loading a vertex once for both Frames of its motion** (lever 3; transforming the placed point alone is wrong for a morphing Node, as `MotionTests` shows). Against the final build, in separate launches, it took 1.2 ms off the two passes walking and added 0.4 to 0.5 standing with the full grid; with the half grid 0.4 off and 0.1 on. The standing cost is all in `SolidShading`, so sharing in the pre-pass alone might keep the gain: not tried ([#409](https://github.com/ShyRed/CaelithasEngine/issues/409)). Nothing on the RTX 5090. Too small a trade for a change to every preset's shader.

## Correctness

- **Device loss, fixed:** at 614f7912 the sample lost the device seconds after Play at every stop but `orbit` ([#402](https://github.com/ShyRed/CaelithasEngine/issues/402), fixed by [#406](https://github.com/ShyRed/CaelithasEngine/pull/406)). With the fix it starts, settles and quits at all six stops at High and Low, and at `edge` in Anime. One start ran under validation without a message.
- **`Gpu` tests:** grass, terrain, View, Foliage and Impostor classes pass. `AtmosphereTests` fails only its transmittance rows, at 42.1 dB as before ([#146](https://github.com/ShyRed/CaelithasEngine/issues/146)).

## How it was measured

- **Build:** e78be0ed, the fix's head, NativeAOT, a cooked Pack and a warm Asset Cache. Low, Render Scale 50%, Photoreal, TAA, SDR, uncapped, the default wind (0 on the walk), driver 26.12.1. CPU load was under 7% before every launch.
- **Windows:** 20 s a stop, 60 s twice for the walk, 15 s twice for a lever, in two holds of 15 and 17 minutes.
- **From a scratch launcher:** the first 20 s after Play, as a run can't start at a chosen Graphics Quality ([#403](https://github.com/ShyRed/CaelithasEngine/issues/403)). It is the same code with settings held in memory. Standing at `edge` it read 46.6 / 73.9 ms against the shipped Game's 46.7 / 73.6.
- **Reach has no setting:** it was changed through another Graphics Quality with every other setting named. The 1.5 km row may also place some flowers farther out.
- **A drift nobody explains:** at `edge` the foliage draw stepped up by 1 to 2 ms between segments, first at `Grass=false` in round 1 and again before round 2, with foliage shading (0.4) and contact shadows (0.1). At `interior` it stepped up by 1.4 between the rounds. Within a segment it is steady. So the rounds are given apart, and at `edge` a difference under about 2 ms counts only where a pass shows it.
- **Another one:** in a trial with 1 s windows, TAA with its sharpening took 7.5 to 8.5 ms in the segments after TAA had been off, instead of 5.5. It did not come back in the measured runs.
- `Density=0.3` at `interior` also removes trees near the camera, so it is not the same view.
