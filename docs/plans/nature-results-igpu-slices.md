# Nature foundation results: the slices for Low on the integrated GPU

What each slice of [#205](https://github.com/ShyRed/CaelithasEngine/issues/205) took off Low on an AMD integrated GPU (RDNA 2, two compute units). Where Low stood before them, what bounds it and how it was measured: [nature-results-igpu.md](nature-results-igpu.md).

**The two were not measured together yet.** The figures of the half terrain grid ([#411](https://github.com/ShyRed/CaelithasEngine/pull/411)) include the shadows from before the shadow slice ([#413](https://github.com/ShyRed/CaelithasEngine/pull/413)), and the shadow slice's figures lack the half grid. Each table compares only within itself.

## The half terrain grid

Slice B of the plan, measured on 2026-12-24 after the tables of [nature-results-igpu.md](nature-results-igpu.md), which stand for `main` before it. The shadows are the ones from before [Shadows at Low](#shadows-at-low). Low draws every terrain Node at every second row and column (`TerrainGrid.Half`, [terrain-rendering.md](../design/terrain-rendering.md#the-half-grid)). ms, p50 / p95, 10 s windows, two rounds in one launch that agree within 0.2 at p50; the first is shown, full grid → half grid.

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
- **The p95 was still the shadow redraws** ([#407](https://github.com/ShyRed/CaelithasEngine/issues/407)): at `edge` and `interior` they are as dear as before. At `meadow` they are as many as before, but among more Frames, so most of the p95's fall is that and not cheaper redraws. Without that pass, `edge` is at 33.9 ms p95 and its walk at 35.3.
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

## Shadows at Low

Measured on 2026-12-24 at 549981dc against 39bd1b29's shadows in the same launch: the settings of [nature-results-igpu.md](nature-results-igpu.md#how-it-was-measured), without the half terrain grid, 20 s windows, two rounds that agree within 1 ms (round 1 shown). **The hitches are gone:** at `edge` and `interior` a Frame with a redraw costs at most 5 ms more than its neighbours, where it cost 28 to 32.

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
