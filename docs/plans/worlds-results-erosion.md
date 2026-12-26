# Worlds results: erosion of the whole body

What W5b of the [Worlds phase](worlds.md) built and measured. The design is in [planet-drainage.md](../design/planet-drainage.md#erosion), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w5b-erosion-of-the-whole-body-coarse).

**The maintainer on the maps and pictures, 2026-12-26:** "Erosion looks fine."

**The rain changed after that,** on the same day ([what](worlds-results-rain.md)), and puts more water in the rivers. At the same strength mountains would have been 5% lower, so rivers now cut a fifth less for the same water. Slopes, heights, lakes, rivers and coasts below are measured again; time and the other sections are those of the first version.

## Against the brief

| Done when | Result |
| --- | --- |
| The coarse map within 5 s in the running game, with play's threads | 1.3 to 1.9 s with 70% sea, 2.3 s without, 2.6 to 3.4 s with 2% sea, the slowest kind, on the main machine ([below](#time)). **The laptop, which decides, hasn't measured it** |
| Slope falls with the water by the exponent the model predicts | −0.5 within 0.05, on settled rivers with an even push (test) |
| Few hollows left, lakes and not noise | 150 to 250 a body on 0.9 to 2.9% of the land; before 710 to 890 on 8 to 13%. Earth's lakes cover about 2% [A] |
| Slopes and the relief of belts meet the targets with Earth's settings | The middle of twelve Seeds meets each. Two Seeds with few belts have too gentle a mean slope, one keeps a peak of 7.6 km that the plates gave it |
| The maintainer approves maps and `orbit` | Yes, on 2026-12-26 |

**Two of the brief's sentences changed.** Rain that doubles makes valleys lower, but not always deeper against their ridges, as those wear too. And it holds where the crust doesn't rise: a dry valley in wet land rises with the land. The test says so. Hardness isn't taken from the plates, as their borders would show.

## Slopes and heights

Twelve Seeds with Earth's settings, cells of 39 km, inland, measured [as Earth was](../research/real-land.md#slope-and-cell-size):

| | Earth | Target | Before | After: least, middle, most |
| --- | --- | --- | --- | --- |
| Mean slope | 0.37% | 0.25 to 0.5% | 0.16 to 0.25% | 0.21, 0.28, 0.33% |
| Half of the land under | 0.18% | 0.1 to 0.25% | 0.06 to 0.11% | 0.09, 0.12, 0.16% |
| 90% over half | 4.9 | 4 to 8 | 3.8 to 7.4 | 4.5, 5.3, 6.7 |
| Belts, mean | 0.6 to 2.2% | the same | 0.9 to 1.3% | 1.2, 1.3, 1.5% |
| Flat land, mean | 0.04 to 0.19% | under 0.2% | 0.09 to 0.11% | 0.15, 0.17, 0.19% |
| Land with 1,500 m of relief | 9.6% | 4 to 15% | 4.5 to 8.6% | 4.7, 7.7, 10.3% |
| Highest cell | 6.0 km | under 7 km | 5.8 to 7.7 km | 5.1, 6.0, 7.6 km |

**Low country.** Four Seeds: a tenth of the land away from the sea lies under 73 to 116 m, on Earth under 94 m. The first version cut low country as hard as mountains; then it was 24 to 66 m, and a strip of hundreds of kilometres behind the coast was drawn as beach.

**Gorges.** Rivers that leave cells over their corners left some 200 cells a body over 300 m below all four sides, one by 1.9 km. Earth has 24, the deepest 630 m. Now such a gorge takes a flank down with it, and none that erosion made is deeper than 300 m.

## Rivers against the grid

Rivers of 100 m and more (7.2 √discharge) in stretches of eight cells; rows are two such rivers side by side on the same course for five cells and more, two or three cells apart, among rivers of 30 m and more. Earth's ground on the same cells, routed the same way, is the measure.

| | Within 4° of the grid's eight directions | The same against a grid turned away | In rows |
| --- | --- | --- | --- |
| By chance | 17.8% | 17.8% | – |
| Earth's ground | 16.7% | 17.7% | 3.0% |
| Twelve Seeds, before (the first two columns six) | 15.9% | 17.7% | 5.4% |
| Twelve Seeds, after | 15.7% | 17.9% | 1.6% |

- **On the whole rivers don't follow the grid,** before or after. What the eye caught in the first trial were rows of valleys on even flanks: a river goes straight on until something turns it.
- **What helped is rock that differs from cell to cell** by up to 1.6 times either way, on top of the patches. Without it 2.8% lie in rows. With four times either way it is 0.5%, but ridges break into dots.
- Rows that are left stand on short steep coasts.

## Coasts

- **No cell changes between land and sea.** The drawn shore moves by 0.7 to 0.9 km on average (four Seeds), as the ground behind it is lower. Were the cells beside the sea cut like others, it would be 4.6 km.
- **Ponds.** Noise pushed low valley floors below 0, where all ground is drawn as sea: with erosion 0.9 to 1.2% of the land inland, 0.2 to 0.3% before (two Seeds). Held back to 0.7 m for each metre a cell stands above the sea, it is 0.04 to 0.06% (four Seeds).
- **That rule holds inland only.** Applied at the shore as well, it straightened coasts: inlets and islets went. The first pictures showed it.

## The small map and the large one

Both wear their own ground. Large rivers of the 256² map lie 13 to 21 km from those of the 64² map on average, which is less than half a cell of the small one; before erosion 10 to 19 km. Of their cells 69 to 79% end within 300 km of where the small map ends them, before 77 to 83%. Heights differ by 37 to 54 m for half of the land and 390 to 490 m for 90%, before 24 to 29 m and 350 to 410 m. So W2f has a little more to hide than without erosion, and some rivers will jump to another valley.

A start from the 64² result makes them no more alike.

## Rain and temperature after erosion

- **Temperature** is shifted, not worked out again: 0.06 to 0.08 K off on average and 0.30 K at most on land, against a new solve (four Seeds).
- **Rain** read from the ground before was off by about a quarter of what falls on average and by 8 to 17 m a year in the worst cells, so it is worked out afterwards. The rivers at work get a rain of their own on 64² cells, which costs 0.04 s, and up to 0.2 s with tiny seas.

## Other bodies

- **No air or no rain:** the ground stays to the bit.
- **`Frozen`:** hardly changes, by 200 m in its worst cell. Its mountains stay soft, and its hollows stay, under ice.
- **Rain of 0.1 m on a desert** cuts valleys where water comes together.
- **`Strength` 3, radius 20 km, no sea, 1% sea:** sound ground (tests).
- **`TectonicStyle.None`** keeps some 2,000 small hollows on 4% of its land.
- **1% sea** is dry: hollows stay on 12% of its land, before 38%.

## Time

Whole Bakes in the sample game on the main machine: at the edge of a settled forest, walking, with play's threads, one Bake after another and no cache, three launches, not NativeAOT.

| | From request to coarse map | Erosion at 64² | Erosion at 256² | Rain at 256² |
| --- | --- | --- | --- | --- |
| 70% sea, three Seeds | 1.3 to 1.9 s | 0.06 to 0.09 s | 0.25 to 0.37 s | 0.45 to 0.69 s |
| No sea, with rain asked for | 2.3 s | 0.13 s | 0.77 to 0.83 s | 0.67 s |
| 2% sea, three Seeds | 2.6 to 3.4 s | 0.19 to 0.28 s | 0.83 to 1.2 s | 0.81 to 1.1 s |

- **Right after Play,** beside the arriving forest, the same Bakes take 6 to 10 s, as play comes first ([why](worlds-results-runtime.md#how-long-a-bake-takes)).
- **Frames kept to 60 Hz** with Bakes running all the time: p95 16.7 ms, the longest 22.6 ms.
- **Cells downstream first** need no lists of catchments: a cell has fewer cells above it than its receiver, so the few with 512 and more go one after another in the order of that number, and every branch beside them on any thread.

## The look

Maps with rivers and lakes, `orbit`, `globe`, `belt` and the mountains from 200 km up, for the home Seed and four nobody picked, each before and after. On the maps soft domes have become ranges with ridges and side valleys, and rivers branch from them to the sea. In the game it shows where snow lies: what was one white sheet is broken by valleys. At eye height hills look much as before, since the ground there is noise until W5c.

Weak spots:

- Rows of short rivers on some steep coasts.
- **Mountains lose height and snow.** The highest percent of land starts at 2.6 to 4.5 km, before at 3.6 to 4.7 km and on Earth at 4.6 km; in very wet ranges whole highlands fall below the height at which the sample draws snow. Letting the crust rise more brought 7 to 12% back, but then rivers settled half as well and dry bodies kept more hollows.
- **Snow can end along a straight line,** some 35 km long, seen from 200 km up (Seeds 379137 and 338112). It stays with the revised rain. It is the border between two rows of the map's 39 km cells: where they differ by 1.7 to 2.6 km the ground is steepest just there, and passes the 2,200 to 2,600 m from which the sample draws snow. Finer ground breaks it up in part ([W5c](worlds-results-region-erosion.md#weak-spots)).
- Belts at the sea keep a steep front, as cells beside the sea stay.
- The plates' deep holes inside continents stay as they are.
- From `orbit` mountains still look flat until finer ground or shadows come ([#374](https://github.com/ShyRed/CaelithasEngine/issues/374)).

## For later slices

- **W5c** starts from `goal` and holds the coast by the same two rules ([what it needs](../design/planet-drainage.md#erosion)).
- **W5d:** along rivers of 100 m and more, 1% of the steps from cell to cell fall by over 400 m. Those are candidates for waterfalls, not all of them real.
- **W5g:** lakes are hollows in dry and hard country now, few enough to be records.
