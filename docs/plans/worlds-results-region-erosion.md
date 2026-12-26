# Worlds results: erosion of a region

What W5c of the [Worlds phase](worlds.md) built and measured. The design is in [planet-drainage.md](../design/planet-drainage.md#erosion-of-a-region), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w5c-erosion-of-a-region-fine).

**The maintainer on six sheets and a clip of the way down, 2026-12-26:** "Yes, approved".

## Against the brief

| Done when | Result |
| --- | --- |
| Slopes and peaks at 10 km cells meet the targets | Yes, on all four bodies ([below](#slopes-and-peaks)) |
| A region at most 4 s on one thread | 0.20 to 0.22 s |
| A corner's four solves at most 6 s on 4 threads | Under 0.9 s even on one thread [calc], and once a body 0.25 to 0.37 s for the waters all regions hold |
| Landing within 15 s in the running game | 8.5 and 11.9 s from asking for a new world to all of its landing place being there, empty cache, RTX 5090. **The laptop, which decides, hasn't measured it** |
| The descent clip shows no outline moving over 2 pixels | At most 1.0 pixel on the way down, and 1.7 at `orbit` when the ground changes there |
| A walk across a region's edge shows no line in slope, drainage or colour | No edge measures anything ([below](#edges)); held rivers, lakes and seas are the same in every solve (test) |
| The maintainer approves the ground and `orbit` | Yes, on 2026-12-26 |

## Slopes and peaks

All regions with land of Seeds 1, 2, 7 and 47 with Earth's settings, cells of 10 km, inland, measured [as Earth was](../research/real-land.md#slope-and-cell-size):

| | Earth | Target | The four bodies |
| --- | --- | --- | --- |
| Mean slope | 0.85% | 0.6 to 1.2% | 0.62 to 0.71% |
| Half of the land under | 0.33% | 0.2 to 0.5% | 0.27 to 0.35% |
| 90% over half | 6.9 | 5 to 9 | 5.0 to 6.5 |
| Highest cell | 6.6 km | under 8 km | 6.1 to 7.3 km |
| Over 1.4 km above the smoothed coarse map ([#386](https://github.com/ShyRed/CaelithasEngine/issues/386)) | 0.014% | under 0.03% | 0.019 to 0.025% |
| The most above it | 2.7 km | under 3 km | 2.1 to 2.3 km |

- **Land stands 32 to 40 m higher on average,** a region by −70 to +188 m. Where the coarse map is over 2 km high it is 74 to 167 m. So 2.1 to 3.5% of the land lies over 2.4 km, where the sample begins to draw snow; before 1.9 to 3.3%.
- **How far ground moves:** half of the land by under 19 to 29 m, 90% by under 174 to 210 m, 99% by under 373 m, one cell a body by up to 2,000 m.
- **Mixing leaves no hollows:** one cell in 100,000, 2 m deep ([#387](https://github.com/ShyRed/CaelithasEngine/issues/387)).
- **Ponds:** 0.01% of the land goes under the sea, where noise dips.
- **Rivers and their banks:** a bank lies over 50 m below the river on 0.3 to 0.4% of the cells of large rivers, before erosion on 0.7 to 1.2%.
- **Low country:** 7 to 14% of the land inland lies under 100 m, on Earth 14%.

## Edges

As [W0b](worlds-results-regions.md#edges): against a control with shifted regions; half of the edges under 15%, 90% under 30%. One face each of Seeds 1, 2, 7 and 47, 164 edges:

| | Contrast, half / 90% | Roughness | Step |
| --- | --- | --- | --- |
| **As built,** every body | 0.0 / 0.0% | 0.0 / 0.0% | 0.0 / 0.0% |
| Fault: a margin of 4 rows, the worst body | 1.0 / 1.7% | 6.3 / 11.6% | 26.8 / **38.2%** |
| Fault: rivers at another height in each solve, the worst body | 2.0 / 5.3% | 10.7 / **31.3%** | 27.6 / **84.5%** |
| Fault: a hard cut without mixing | 0.0 / 0.0% | 0.0 / 0.0% | 0.0 / 0.0% |

A hard cut isn't seen because nothing is left to see: 99% of the places in the mixed rows lie within 0.2 m of each other in two solves, 90% to the bit.

## What was tried

| Way | What happened |
| --- | --- |
| No ceiling on what rises | Up to 0.34% of the cells over 1.4 km above the coarse map (six regions) |
| A ceiling on the goal, 550 to 1,000 m | Peaks right, but wet land over 2 km sank by 180 to 400 m on average, and ranges lost their snow |
| The same with ridges raised by how rough the coarse map is, or with weaker rivers | The average is right, single wet basins still sink by 300 m and more |
| Frost by the coarse map's height | One line on the map divided ground cut by 2 km from ground lifted as a whole |
| Streams that cut as deep as they like | Large rivers ran up to 1.8 km above their banks |
| The ceiling as built, but 1 km instead of 375 m | 0.074 to 0.139% of the cells over 1.4 km, up to 2.8 km; the highest cells stay (6.1 to 7.3 km), 90% over half is 5.5 to 7.2, and land stands 43 to 55 m higher |
| **A ceiling of 375 m on the ground itself, frost by the fine cell's height, no stream deeper than a large river** | All targets met, and neighbours' solves agree |

The averages had hidden the last three faults; a relief map of one region showed them at once.

## Other bodies

Seeds 1 and 47. All stay within their limits, and 99% of the mixed places lie within 0.1 m of each other.

| | Mean change | Slope, 90% over half |
| --- | --- | --- |
| Radius 560 km | +32, +38 m | 4.9, 4.7 |
| Radius 30 km | +10, +11 m | 3.8, 3.6 |
| `Relief` 0.3 | +12, +12 m | 5.6, 6.9 |
| `Relief` 3 | +58, +55 m | 4.6, 5.0 |
| 5 m of rain | +18, +23 m | 5.1, 4.5 |
| No rain | 0, to the bit | – |
| Frozen, 200 K | 0 | – |

**A very wet body** (5 m of rain) has four times as many cells of large rivers. A solve gets no slower, 0.17 to 0.18 s. What all its solves share takes 1.0 to 1.1 s once, against 0.3 to 0.35 s, and some 27 MB instead of 19 as long as its regions are made. On its way it allocates 350 to 380 MB, mostly for the ground it looks at. It is one piece of work that can't pause for longer than the 0.5 s the [plan](worlds.md#budgets) allows; it takes none of the threads kept for Surface Chunks.

## Waits in the running game

Measured, with the landing above, just before the review's last fixes, which add 0.04 s to a solve and hardly move the ground.

- **Standing at `belt`** with a fresh cache, all of the ground there has changed 9.7 s after it is asked for on Seed 47 and 8.3 s on 338112, in three steps, the first after 3.7 to 3.9 s. Solves are the smallest part: with the light stand-in the first step took 3.9 s too.
- **The fade on an AMD integrated GPU at Low** takes 30.3 ms at p95 standing and 34.7 ms while turning over the most ground, against 33.3 ([measured](../design/terrain-change.md#what-it-costs)).
- **At rest** the same view takes 1.4 ms more there than without erosion (23.8 against 22.4 ms, one launch each): ground that may change by 2 km has a larger Level Error, so more Nodes are drawn.

## Weak spots

- **At eye height little changes.** A cell is 10 km wide, so its valleys and ridges are seen on maps, from orbit and as far mountains. Nearer ground is still noise, until rivers carve it (W5e).
- **On flat land rivers can run dead straight** along the grid for some hundred kilometres, as on the coarse map. The River Network gives them curves (W5d).
- **Side valleys on some fronts stand like the teeth of a comb,** one cell apart.
- **Steep, warm, wet fronts lose their highest peaks.** Where the coarse map is under 1 km high beside deep sea, its noise builds cells of 3 to 4 km, and rivers take them down. The `belt` stop looks for just such a place: a white range there is smaller now on Seed 338112 and green on 379137. On 338112 the coarse map has 23 °C there in summer. At `orbit` Seed 47 loses a patch of snow the same way.
- **Snow can still end along a straight line** where two cells of the coarse map differ by 3 km and more. Smaller steps are broken up.
- **Low land is drawn as beach** up to 40 m, also far inland, so wide river plains look sandy from `orbit` (W7b).
- **Single gorges are more frequent than on Earth:** 490 to 870 cells a body lie over 300 m below all four sides, on Earth 378 on as many cells.
