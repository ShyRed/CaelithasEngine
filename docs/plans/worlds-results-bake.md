# Worlds results: the Bake

What the Bake lane of the [Worlds phase](worlds.md) measured and built, from W0a on. The briefs are in [worlds-sessions-base.md](worlds-sessions-base.md#w0-two-spikes-and-a-gate).

## W0a. What a Bake costs with play's threads

**The question:** can a coarse map of a whole body be ready in 5 s while someone plays?

**The answer: yes, with little to spare.** At 4 threads beside the running game the slowest Bake took **4.81 s**, on a body without a sea. A body with 70% sea takes under 2 s. Limits set beforehand: pass to 4 s, marginal to 5 s, fail above. So the bar is **marginal**, and the time below leaves out stages that don't exist yet: the River Network, lake levels, Biomes and Stamps.

The code is a spike, `spikes/w-bake-cost/`: double with `DetMath`'s arithmetic, on `CubeSphere`. Everything ran on a laptop RTX 3070 (115 W) with 8 cores and 16 threads, as NativeAOT.

### The Bake that was timed

**64² a face with 50 steps, then 256² with 100 steps of 1 Myr each.** The 256² map starts from the 64² heights, and its moisture from the 64² moisture. Each step floods, routes, accumulates and erodes.

| Body | Threads | Median | Slowest | Bakes |
| --- | --- | --- | --- | --- |
| **No sea** | **4** | **4.56 s** | **4.81 s** | 11 |
| 70% sea | 4 | 1.80 s | 1.93 s | 24 |
| No sea, 256² with 50 steps | 4 | 2.85 s | 3.14 s | 10 |
| No sea | 8 | 2.14 s | 2.24 s | 10 |
| 70% sea | 8 | 0.82 s | 0.91 s | 26 |

Each Bake is a fresh process beside the game's walk at High, its neighbour tables included (0.06 s, which a second body doesn't pay). Synthetic threads fill the pool to 10: half of their work is noise, half copies memory.

- **With an idle pool** the body without a sea takes 2.72 to 2.86 s at 4 threads (medians of two walks), 3.10 s at worst.
- **What could tip it.** 4.81 s is within 4% of the limit. The assumption that matters most is how much memory the other pool threads move [A]: under a wholly synthetic load the slowest Bake took 4.53 s, and 2.97 s without their copying.
- **The Seed hardly matters, the land does.** Eight more Seeds under the synthetic load, 4 threads: no sea 4.19 to 4.53 s, 30% sea 2.83 to 3.22 s, 70% sea 1.51 to 1.70 s.
- **Hollows that stay would break it.** The model wears nearly all of them away within about 25 steps. Where every step digs them again, the body without a sea takes 17.2 s at worst and 70% sea 4.27 s. The cost is the flood over thousands of basins.

**Levers,** if the missing stages push it over:

| Lever, no sea, 4 threads | Slowest | What it costs |
| --- | --- | --- |
| 50 steps at 256² | 3.14 s | [Less settled](#steps-and-step-size): 7.7% of cells still drain elsewhere than at the end instead of 3.5%, rivers of 100 m and more in 2.1% instead of 0.8% |
| 128² with 100 steps, after 32² with 50 | 1.06 s, synthetic load | Cells twice as wide, about 78 km on an Earth-size body. **What that does to rivers and mountains was not looked at** |

How either looks on a map was not judged. 8 threads fit the time, but not smooth play.

### Smooth play

The same walk, 20 s a round, uncapped. p95 of the Frame interval:

| Beside the game | No Bake | Bake on 4 threads | Bake on 8 threads |
| --- | --- | --- | --- |
| Nothing else (12 bare walks) | 11.46 to 12.05 ms | **11.62 to 11.87 ms** | 12.07 and 12.82 ms |
| Synthetic pool threads up to 10 in all | 13.8 to 14.4 ms (6 threads), 11.6 ms (2) | **17.0 to 17.9 ms** | 13.3 and 14.3 ms |

- **Met on 4 threads while nothing else fills the pool:** p95 stays within the bare walks' spread, with no more slow Frames. The main thread's median still rises from about 4.3 to 6.5 ms. This walk waits for the GPU, which hides that; a game that waits for its CPU would show it.
- **Not met beside 6 busy pool threads:** 44 to 99 Frames over 16.7 ms in a round, against 9 to 14 without the Bake. That is a player who walks into new ground while another body is baked. Memory traffic is a suspicion, not a finding.
- **Not met on 8 threads,** with or without other work.
- **A lower thread priority gained nothing beside an idle pool,** where there was nothing to gain. The Bake ran at `BelowNormal`, as the engine's Generation and Frame workers do; `Lowest` changed neither the walk nor the Bake's time. Beside a busy pool it was not tried.
- **Not covered:** the walk ran without an Authority and loaded no new ground. W2b and W2f test both in the engine.

### Time per stage

70% sea, milliseconds for the whole Bake, medians. "Alone" is without load. Flood, route and accumulate run 51 and 101 times, erosion 50 and 100 times.

| Stage | 1 thread | 4 threads | 8 threads | Menu, 15 | Alone, 1 | Alone, 4 | Alone, 8 | No sea, 4 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **64²** plates and noise | 45 | 11 | 6 | 4 | 24 | 11 | 6 | 10 |
| Energy balance | 13 | 12 | 10 | 10 | 9 | 9 | 9 | 12 |
| Moisture | 70 | 15 | 9 | 6 | 25 | 11 | 7 | 15 |
| Flood | 39 | 11 | 7 | 7 | 19 | 8 | 5 | 32 |
| Route | 2 | 0.6 | 0.4 | 0.4 | 0.7 | 0.4 | 0.4 | 3 |
| Order and accumulate | 31 | 8 | 5 | 4 | 12 | 6 | 4 | 40 |
| Erosion | 15 | 2 | 1 | 0.8 | 3 | 1.5 | 0.9 | 9 |
| **256²** neighbour tables | 204 | 56 | 27 | 17 | 106 | 45 | 27 | 57 |
| Plates and noise | 841 | 222 | 105 | 64 | 459 | 214 | 107 | 215 |
| Sea level (a sort) | 61 | 53 | 48 | 50 | 38 | 39 | 41 | – |
| Energy balance | 16 | 13 | 12 | 12 | 10 | 10 | 10 | 14 |
| Moisture | 1,799 | 336 | 151 | 103 | 474 | 190 | 123 | 354 |
| Flood | 1,529 | 343 | 176 | 115 | 616 | 236 | 148 | 1,002 |
| Route | 127 | 29 | 14 | 9 | 24 | 13 | 9 | 124 |
| Order and accumulate | 2,256 | 339 | 155 | 100 | 530 | 206 | 127 | 1,781 |
| Erosion | 1,023 | 140 | 53 | 29 | 195 | 69 | 40 | 586 |
| **Whole Bake, first in a process** | 8,117 | 1,623 | 791 | 573 | 2,558 | 1,056 | 679 | 4,251 |

Compare thread counts in the "alone" columns only: under load, fewer Bake threads mean more synthetic ones. **Spread:** the matrix ran twice. The medians of whole Bakes agree within 7% but for two cases (9 and 10%); the first Bake of a process in the menu's case differs by 12%. Single runs of a stage of over 20 ms, at 4 and 8 threads, mostly lie within 20% of its median; the worst are plates (39%), accumulation (27%) and erosion (26%).

- **Climate is not "about 1 ms".** The energy balance takes 10 ms. The moisture takes 190 ms at 4 threads alone and 336 ms under load. 16 sweeps a season leave under 1% of the evaporation still in the air.
- **The flood must not be a plain Priority-Flood.** Done with a heap over every cell, it is serial and takes 5.1 s of a 6.7 s Bake (4 threads, load, 70% sea), and 1.8 s without load. Finding each hollow's basin first, then flooding the graph of basins, gives the same bits in 0.34 s and 0.24 s.
- **Catchments in parallel give equal bits.** With 70% sea, 8 threads speed up accumulation 4.2 times and erosion 4.9 times. Without a sea one catchment holds most of the land, and whole catchments speed accumulation up only 1.2 times. Cutting the largest into a trunk and its side branches makes that 3.2 times. The spike cuts once a catchment holds over an eighth of the land.
- **Bits:** every body and chain gave one set of hashes over all thread counts, loads, both floods and both ways of splitting.

### Steps and step size

Compared with the same run at step 400, four Seeds, 70% sea, mean (worst). "Water" is the share of runoff that reaches the sea at another cell, a neighbouring one included; "cells" the share that drains to another neighbour.

| Steps at 256² | 1 Myr, from 64² | 1 Myr, from noise | 0.25 Myr, from 64² |
| --- | --- | --- | --- |
| 25 | water 2.1% (3.2%), cells 12% | 3.8% (4.7%), 21% | 4.1% (4.8%), 25% |
| 50 | 1.2% (2.1%), 6% | 2.0% (2.8%), 14% | 2.3% (3.1%), 17% |
| **100** | **0.3% (0.8%), 2%** | 0.8% (1.1%), 8% | 1.2% (1.8%), 10% |
| 200 | 0.0%, 1% | 0.2% (0.3%), 3% | 0.5% (1.0%), 4% |

Cells whose flow changes in a single step, 70% sea:

| Step | 1 Myr, from 64² | 1 Myr, from noise | 0.25 Myr, from 64² | 0.25 Myr, from noise |
| --- | --- | --- | --- | --- |
| 10 | 2.1% | 2.5% | 2.4% | 2.8% |
| 25 | 0.55% | 0.85% | 0.83% | 1.0% |
| 50 | 0.18% | 0.36% | 0.34% | 0.48% |
| 100 | 0.06% | 0.14% | 0.14% | 0.21% |
| 200 | 0.01% | 0.04% | 0.04% | 0.09% |

- **Chosen: 100 steps of 1 Myr, from the 64² result.** Starting there saves about half the steps. Small steps need more of them; for the same simulated time they are no worse. Whether both step sizes give the same map was not compared, and steps over 1 Myr were not tried.
- **50 steps is a real lever:** rivers of 100 m and more then differ in 0.6% of their cells, not 0.1%.
- **Without a sea** (two Seeds) 100 steps leave 3.5% of cells and 0.8% of those rivers' cells off. Erodibility three times larger or smaller doesn't change the picture.
- **The start decides the map.** From noise or from 64², 46 to 57% of the water reaches the sea at another cell, and 50 to 64% of the cells of rivers of 100 m and more drain elsewhere. W5b must fix one way for good, since every saved place depends on it.
- **Heights are not tuned.** Mountains grow to 15 km at the spike's erodibility and to 4.5 km at three times it. W5b sets it from its Reference Set.

### A whole fine map

6 × 1024²: 64² and 256² as above, then 100 steps at 1024², 70% sea, synthetic load. The moisture comes from 256².

| Threads | Time |
| --- | --- |
| 8 | 12.3 and 12.5 s, measured |
| 4 | 24.7 and 25.6 s, measured |
| 1 | About 125 s, **extrapolated** from 5 steps; the same sum comes out 10 to 20% high at 4 and 8 threads |

1024² by stage at 4 threads, 100 steps: neighbour tables 0.8 s, plates and noise 4.1 to 4.2 s, sea level 1.0 s, flood 5.1 to 5.4 s, route 0.5 s, order and accumulate 8.1 to 8.6 s, erosion 3.0 to 3.1 s. At 8 threads: 0.5, 2.2 to 2.3, 0.9, 2.7, 0.3, 3.4 to 3.6 and 1.2 to 1.3 s.

Without a sea it was not run; at the coarse map's ratio it would take about 65 s at 4 threads, **extrapolated**. So one global fine map misses the 15 s to land with the 4 threads a Bake gets.

### River cells

RIVERS

### NativeAOT for x86-64-v3

**No gain, equal bits.** Twelve pairs of processes, 256² on 8 threads, no load: 0.7% faster (95% interval 0.0 to 1.8%), and 0.3% (−2.0 to 2.4%) for the first Bake of a process. By stage the medians run from 4.9% slower (route) to 2.2% faster (erosion), and no stage's interval reaches 10%. The bar for reopening the [minimum processor](../adr/0009-aot-and-trimming-first.md#the-minimum-processor-2026-12-23) was 10%. The code is scalar: this says nothing about code written with AVX2 in mind.

### What this means for later slices

- **W2b:** a Bake holds at most 4 threads during play and gives way when Generation is busy ([#378](https://github.com/ShyRed/CaelithasEngine/issues/378)). Unproven: that giving way removes the stutter. **W2b and W2f** test it while ground loads, not only on a quiet walk.
- **W4b:** moisture fits, and should start from the 64² field.
- **W5a:** needs the flood over basins and the cut through large catchments from the start.
- **W5b:** must show what it does with hollows. With the spike's model no lakes survive erosion, and keeping them costs up to four times the time.
