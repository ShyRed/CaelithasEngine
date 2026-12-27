# Ultra on strong GPUs: what is left once villages and characters are reckoned in

Date: 2026-12-27. Question: the exit run took 3.8 ms GPU at p50 at Ultra on the RTX 5090 at 1080p ([nature-results-exit.md](../plans/nature-results-exit.md#every-case)). What should the rest of the Frame be spent on? Structures, characters and animation are still missing (M4 to M7), so the budget comes before any candidate.

Tags: [V] read at the source this session, through a fetch tool's extraction or the paper's text; [S] a secondary source or a search summary; [M] measured here; [C] worked out from those; [A] our assumption.

## Answer in short

- **Nature already uses its share** at 2160p and 60 fps, and is over it at 1440p and 120 fps. At 1440p and 60 fps about 4 ms are free, and M4 to M7 have the first claim on them.
- **More than half of nature's time doesn't depend on the pixels.** Cheaper trees and shadows help 120 fps, a lower Render Scale only partly.
- **Recommended soon:** a froxel volume for mist and light shafts, which torches, halls and weather need later.
- **No Quality above Ultra,** and no dearer Ultra now.

## Measured

RTX 5090, driver 617.14, Ultra (Render Scale 100%, TAA), Photoreal, SDR, wind 7 m/s, standing 8 s a window, the driver's 60 fps cap in place. A JIT Release build that also held the trials below, switched off. ms, p50 / p95 [M]:

| Camera Stop | 1080p | 1440p | 2160p | 2160p from 67% |
| --- | --- | --- | --- | --- |
| `interior`, first and last window of the launch | 3.88 / 4.73 | 4.54 / 5.35, 4.53 / 5.35 | 5.93 / 6.72, 5.90 / 6.72 | 4.68 / 5.46, 4.70 / 5.47 |
| `close` | – | 4.60 / 5.43 | 5.99 / 6.78 | – |
| `edge` | – | 4.28 / 5.00 | 5.62 / 6.31 | 4.59 / 5.23 |
| `meadow` | – | 2.42 / 3.08 | 3.03 / 3.26 | – |

| `interior`, p50 | Shadows | Foliage | Grass | Clouds | TAA | Post |
| --- | --- | --- | --- | --- | --- | --- |
| 1080p | 0.49 | 2.13 | 0.13 | 0.35 | 0.09 | 0.08 |
| 1440p | 0.50 | 2.34 | 0.13 | 0.56 | 0.15 | 0.10 |
| 2160p | 0.49 | 3.09 | 0.13 | 0.39 | 0.37 | 0.19 |

- **Fixed and per pixel** [C]: from 1440p to 2160p `interior` grows by 0.30 ms per million pixels, which leaves about 3.4 ms that don't.
- **The p95** hangs on whole redraws of the shadow cascades, in 7.5 to 7.8% of the Frames at `interior`, since the sample's sun runs at 20 times real speed. Without those Frames 1440p has a p95 of 4.6 ms. [#407](https://github.com/ShyRed/CaelithasEngine/issues/407) spread them over several Frames and is parked.
- **Clocks:** the GPU often ran below its full clock (graphics 1,410 to 2,670 MHz, memory 7,001 or 14,001 MHz), so the times are upper bounds, and times at two sizes don't compare exactly. Clouds show it: cheaper at 2160p than at 1440p.
- **Main thread:** 2.4 / 2.7 ms at every size.
- **GPU memory:** the whole GPU's use rose by about 2.2 GB at 1440p and 2.5 GB at 2160p while the sample ran.
- **Not measured:** walking, planets, HDR, another GPU.

### Trials

At 1440p, sun and time held, the clouds' shadow taken away, against the same launch without the trial. Trial code, never merged. ms at p50 [M]:

| Trial | `interior` | `meadow` | Seen |
| --- | --- | --- | --- |
| Mist lit by the sun through the shadow maps, 48 steps a pixel in every surface's shader | +1.5 | +1.3 | The largest change: shafts and depth between trunks. A froxel volume does this once for all surfaces |
| Shadow edges as wide as the sun's disc makes them, 16 + 24 taps | +0.11 | +0.01 | Small: today's filter blurs near edges about as much |
| The same, and grass blades cast into the nearest cascade | +0.12 | +0.02 | Hardly visible at `edge`. Only blades in view cast, and a blade takes one shadow value |
| `DetailBias` −2: full meshes 2.8 times as far as Ultra's −0.5 (at `edge`) | 4.5 to 9.1 | – | Spruces gain; birches turn into bare branches, as their full mesh shows fewer leaves than its coarse levels |

## What later content needs

No published Frame of an open-world game split by pass was found, so two ways were reckoned and compared.

**From our own budget** [C]: High leaves 5.2 of 16.7 ms on the reference GPU to M4 to M7 ([visual-foundation-budget.md](visual-foundation-budget.md)). Divided by 5.3 that is 1.0 ms on the RTX 5090. With half of it per pixel and half as much again for Ultra's quality: 3.6 ms at 1440p, 7.3 at 2160p.

**From single costs** [A, scaled with a PS5 at 1 / 4.7 of an RTX 5090, C]:

| Content, with its shadows | 1440p | 2160p | Published |
| --- | --- | --- | --- |
| Buildings, villages | 0.8 | 1.5 | Nothing found |
| 100 characters, creatures and Mounts | 1.2 | 2.0 | Strand hair on 8 heads, PS5: rendering capped at 3 ms, simulation about 2 [[V]](https://www.ea.com/technology/news/strand-hair-dragon-age-the-veilguard). Skinning 100 bodies of 3,400 vertices: 0.29 ms on an RTX 3060 [[S]](https://github.com/adel-elmala/rasm/pull/68) |
| Vehicles | 0.2 | 0.3 | Nothing found |
| Particles and weather | 0.5 | 1.2 | Our cap: 0.7 ms at High on the laptop ([particles.md](../design/particles.md#budgets)) |
| Local lights | 0.8 | 1.5 | MegaLights, PS5, 1080p, 941 lights: 5.5 ms [[S]](https://github.com/Far-Beyond-Pulsar/Helio/issues/48) |
| UI | 0.1 | 0.2 | Our cap: 0.2 ms ([ui-and-input.md](../design/ui-and-input.md)) |
| **Sum** | **3.6** | **6.7** | |

The two agree within 10%, but both rest on assumptions: take them as right within a factor of two.

**On the CPU:** our target is under 20 µs a character on one core ([animation.md](../design/animation.md)), 2 ms for 100, spread over workers. Unreal's animation budget defaults to 1.0 ms [[V]](https://dev.epicgames.com/documentation/en-us/unreal-engine/animation-budget-allocator-in-unreal-engine). With entities and the UI about 2.5 to 3 ms more on the main thread [A]. So nothing for Ultra may add objects that the CPU handles.

## The budget

RTX 5090, ms. A tenth of the Frame stays free for the system and for swings, another tenth for what nobody has thought of yet.

| Target | Frame | Margin | Later content | Reserve | Left for nature | Nature today, p95 | Spare |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1440p, 60 fps | 16.7 | 1.7 | 3.6 | 1.7 | 9.7 | 5.4 | +4.3 |
| 2160p, 60 fps | 16.7 | 1.7 | 6.7 | 1.7 | 6.6 | 6.8 | −0.2 |
| 2160p from 67%, 60 fps | 16.7 | 1.7 | 3.8 | 1.7 | 9.5 | 5.5 | +4.0 |
| 1440p, 120 fps | 8.3 | 0.8 | 3.6 | 0.8 | 3.1 | 5.4 | −2.3 |
| 1440p from 67%, 120 fps | 8.3 | 0.8 | 2.0 | 0.8 | 4.7 | about 4.7 [C] | 0 |

**Other GPUs,** share of the RTX 5090's frame rate over 21 games, many of them upscaled [[V]](https://www.computerbase.de/artikel/grafikkarten/rangliste.2487/):

| GPU | Memory | 1440p | 2160p | Automatic Quality |
| --- | --- | --- | --- | --- |
| RTX 5080 | 16 GB | 74% | 67% | High |
| RTX 5070 Ti | 16 GB | 66% | 59% | High |
| RX 9070 XT | 16 GB | 62% | 55% | High |
| RX 7900 XTX | 24 GB | 65% | 58% | Ultra |

- **16 GB cards at High is right.** Memory isn't what limits them, speed is.
- **The automatic rule goes by memory alone,** so an RX 7900 XTX gets Ultra and a faster RTX 5080 High. Before villages arrive it should weigh speed and the output's size ([nature-first-start-quality.md](nature-first-start-quality.md)).
- **A Quality above Ultra:** cards with 24 GB are 2.3% of Steam's November 2026 survey, those with 16 GB 17.1%, in a month that swung widely [[V]](https://store.steampowered.com/hwsurvey/Steam-Hardware-Software-Survey-Welcome-to-Steam). A game that has such a preset pays about 30% for a slight gain [[S]](https://www.pcgamer.com/hardware/kingdom-come-deliverance-2-performance-analysis-scalable-frame-rates-decent-graphics-and-barely-a-stutter-in-sight/). Single switches do the same without one more level to test.

## Candidates

| Candidate | Published | What it means here |
| --- | --- | --- |
| **Froxel mist and light shafts** | Assassin's Creed 4, 160 × 90 × 64: about 1.1 ms [[V]](https://bartwronski.com/wp-content/uploads/2014/03/ac4_gdc_notes.pdf). Ghost of Tsushima, 128 × 64 × 64: about 0.5 ms on a PS4 [[V]](https://advances.realtimerendering.com/s2021/jpatry_advances2021/index.html). Unreal: 1 ms on a PS4, 3 ms on a GTX 970 at Epic [[V]](https://dev.epicgames.com/documentation/unreal-engine/volumetric-fog-in-unreal-engine) | About 0.3 ms at 1440p [A], to be proved. Three volumes of 160 × 90 × 128 in RGBA16F: 42 MiB [C]. Reads the cascades, writes nothing they need. Particles' P5 waits for it |
| **Indirect light by probes** | id Tech 8: 2.05 ms on a PS5 at 1440p, 1.7 ms on an RTX 4080 at 2160p; atlas and cache 78 MB [[V]](https://advances.realtimerendering.com/s2025/content/SOUSA_SIGGRAPH_2025_Final.pdf). Lumen: 4 ms for 60 fps on consoles [[V]](https://dev.epicgames.com/documentation/unreal-engine/lumen-performance-guide-for-unreal-engine) | 0.4 ms at 1440p [C]. Needs ray query and a scene to trace. The roadmap has it at M7 |
| **Reflections on water** | Assassin's Creed 4's half-resolution screen-space reflections: about 1 ms, 2 at worst (the notes above) [V]. AMD's stochastic ones are MIT [[V]](https://gpuopen.com/fidelityfx-sssr/), without a published time | The roadmap has them at M4, with the boat. A planar reflection draws the forest twice |
| **Shadow edges by the sun's size** | The sun's 0.53° give 9 mm of edge per metre to the caster [C]. No cost found for a comparable GPU | 0.1 ms, measured above. Worth more on houses than on leaves: with M7 |
| **TAA history finer than the output** | Unreal keeps it at 200% at Epic and Cinematic, against blur in motion [[V]](https://dev.epicgames.com/documentation/unreal-engine/temporal-super-resolution-in-unreal-engine) | 0.3 to 0.5 ms and 0.35 GB more at 1440p, 0.8 GB at 2160p [C]. Not tried. Judge it once characters move |

**Looked at and left:**

- **Virtual shadow maps:** geometry that sways in the wind invalidates its pages every Frame [[V]](https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine).
- **Ray-traced sun shadows:** 0.71 ms on an RTX 5080 in one game with opacity micromaps [[V]](https://developer.nvidia.com/blog/path-tracing-optimizations-in-indiana-jones-opacity-micromaps-and-compaction-of-dynamic-blass/), but no figure for keeping a swaying forest's acceleration structures up to date was found.
- **NVIDIA's denoisers and DLSS:** their licences forbid use that would put them under an open-source licence ([RTXDI](https://raw.githubusercontent.com/NVIDIA-RTX/RTXDI/main/LICENSE.txt), [DLSS](https://github.com/NVIDIA/DLSS/blob/main/LICENSE.txt)) [V]. So no SDK file in this repository; a game may add DLSS by a package of its own.
- **Trees with full geometry to the horizon:** Unreal turns far foliage into voxels, still experimental [[V]](https://dev.epicgames.com/documentation/unreal-engine/nanite-foliage). It stays in the roadmap's later rendering milestone.

## Weak spots seen at Ultra

Stills at 1440p at the Camera Stops, at dawn and on three of the menu's planets, beside the Reference Sets. Worst first:

1. Leaves as large as a head stuck to spruce trunks ([#456](https://github.com/ShyRed/CaelithasEngine/issues/456)).
2. Flowers that are flat discs ([#247](https://github.com/ShyRed/CaelithasEngine/issues/247)).
3. The forest in a cloud's shadow: grey, without depth. In the sun it holds up far better.
4. The ground texture's repeat on generated planets.
5. Clouds whose lobes hardly shade each other ([#259](https://github.com/ShyRed/CaelithasEngine/issues/259)).
6. Hard-edged grey patches on the sea, and no single clouds in it ([#367](https://github.com/ShyRed/CaelithasEngine/issues/367)).
7. Grass like combed threads, with little shade between blades (#247).

Only the third is Ultra's to mend. The others are content that every Graphics Quality shares.
