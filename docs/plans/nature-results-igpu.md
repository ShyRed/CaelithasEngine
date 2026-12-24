# Nature foundation results: Low on the integrated GPU

Where Low stands on an AMD integrated GPU (RDNA 2, two compute units), measured on 2026-12-24 against the maintainer's target: 30 fps, 33.3 ms p95, at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)). The first measurement is N4a's ([nature-results-baseline.md](nature-results-baseline.md#low-on-the-amd-integrated-gpu)); the ideas for reaching the target are in [nature-igpu-levers.md](../research/nature-igpu-levers.md).

**In short:** only `coast` meets the target. `orbit` does in GPU time, but its Frame interval is 34.1 ms p95. No single setting tried brings `edge` or `interior` there. The largest causes need engine work. At p50 they are the terrain's two passes, whose cost hardly depends on pixels and so most likely comes from its triangles, and in the forest the foliage. At p95 they are the whole redraws of the shadow cascades.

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

**The p95 is the shadow redraws,** since fixed ([Shadows at Low](#shadows-at-low)). Each cached cascade redrew whole when the sun had turned 0.05° ([sun-shadows.md](../design/sun-shadows.md#refresh)). The day is 24 h and Universe Time runs at 20 times real speed, so that is about every 0.6 s; at `edge` the redraws came every 0.64 s. The far cascade costs about 27 ms there and 31 at `interior`. Spreading each redraw over 8 Frames is **estimated** from the recorded Frames at about 33 ms p95 at `meadow`, 51 to 55 at `edge` and 71 to 74 at `interior`. The p50 would rise by about 1 to 4 ms at the last two. It assumes that both cached cascades may redraw in the same Frame, which today's rule forbids, as only about 13 and 9 Frames lie between redraws there ([#407](https://github.com/ShyRed/CaelithasEngine/issues/407)).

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

## Shadows at Low

Measured on 2026-12-24 at 549981dc against 39bd1b29's shadows in the same launch: the settings above, 20 s windows, two rounds that agree within 1 ms (round 1 shown). **The hitches are gone:** at `edge` and `interior` a Frame with a redraw costs at most 5 ms more than its neighbours, where it cost 28 to 32.

ms. The redraws are the whole redraws of cascade 1 and the far cascade in 20 s, times what each adds to `shadows`.

| Place | Shadows | GPU Frame p50 / p95 / p99 / max | `shadows` p50 / p95 | Cascade 1 | Far cascade |
| --- | --- | --- | --- | --- | --- |
| `edge` | before | 46.7 / 73.7 / 74.3 / 74.6 | 0.7 / 27.6 | 30 × 3.4 | 31 × 27.1 |
| | **new** | 46.4 / 47.7 / 50.8 / 51.5 | 0.4 / 1.6 | 30 × 1.2 | 7 × 4.5 |
| | new, no sun step | 46.5 / 50.5 / 51.1 / 51.3 | 0.4 / 4.6 | 32 × 1.3 | 32 × 4.3 |
| `interior` | before | 66.7 / 96.7 / 97.4 / 97.5 | 6.2 / 36.0 | 30 × 5.6 | 31 × 29.9 |
| | **new** | 65.7 / 68.7 / 70.6 / 70.9 | 5.1 / 8.2 | 29 × 3.0 | 7 × 4.9 |
| | new, no sun step | 65.7 / 70.6 / 70.9 / 71.2 | 5.2 / 10.0 | 29 × 2.8 | 29 × 4.9 |

- **The caster did it.** The far cascade's Impostors read three frames of their atlas, with a depth step each, for one bit of coverage. Low now reads one sample of the nearest frame. In a probe with 6 s windows at a reach of 200 m, the far redraw went from 23.8 to 4.0 ms at `edge` and from 31.4 to 5.3 at `interior`. Without any Impostor casters, no redraw of it stood out.
- **The shorter reach did not.** The plan estimated that 200 m would take the far redraw from 31 to about 8 ms. It stayed at 30 in the forest, although its triangles fell to about a quarter: the map keeps its texels and the cards lie as many deep. Only `meadow`, without trees in the box, went from 10.2 to 4.4. A 512² map, a quarter of the pixels, took it to about 9 at `interior`.
- **What the reach gives:** 250 m instead of 400 takes about 1 ms off the p50 at `interior` and halves cascade 1's redraw. 200 m saves 0.4 ms more, but crowns about 100 m away at `edge` then cast as cards in the far cascade, and look paler.
- **What the sun step gives:** 2 to 3 ms of p95, as fewer Frames redraw. The largest Frame is the same without it.
- **Other places, with the reach of 200 m and the old caster:** `meadow` went from 40.7 to 31.2 ms p95, `close` from 100.4 to 70.7 and the `edge` walk from 78.6 to 53.9. With the old caster, their p99 stayed near the old p95 in the forest. They were not measured again with the new one.
- **Spreading the redraws** ([#407](https://github.com/ShyRed/CaelithasEngine/issues/407)) is not needed for these.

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
