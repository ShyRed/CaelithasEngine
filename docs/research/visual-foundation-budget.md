# Visual foundation: a visual target and a budget, together

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). Question 3: what does a scene like the reference cost in shipped games on a 3060-class GPU, and what visual target and budget pair fits each Quality preset?

Tags: [V] read at the source or in the repository this session, [S] a secondary source or search summary (named), [M] memory, [calc] our arithmetic, [A] analysis.

## Today's budget and why it misleads

[V] The M3 plan scales a 60 fps frame (16.7 ms) on an RTX 3060-class GPU at 1080p to the local RTX 5090:

1. Take the smaller of the two ratios, bandwidth at 5.0, which gives 3.3 ms.
2. Take off a 25% margin, which gives **2.5 ms p95** for High at native 1080p ([m3-procedural-core.md](../plans/m3-procedural-core.md)).

Slice 23 measured 5.1 to 5.2 ms p95 with MSAA off in its final 60 s walks (4.3 ms in the 30 s walks that chose High's settings; [m3-results-sample.md](../plans/m3-results-sample.md#exit-criterion)).

[A] That bar has four problems:

1. **It has no visual target.** It says how fast, not how good, so the cheapest way to pass is to show less, and the forest shows that.
2. **It gives the whole frame to M3's scene.** M4 to M7 add characters, skinning, Vehicles, water, effects, the UI and more lights. None of them has a share.
3. **It assumes native 1080p.** Shipped games on this class of GPU mostly render below output resolution and upscale (below).
4. **The ratio is a guess.** At 1080p an RTX 5090 is under-occupied: small dispatches, barriers and fixed costs do not shrink with its size. So 5090 milliseconds times 5 probably *over*-states a 3060's time, and the 25% margin compounds that. Nobody has measured the walk on a mid-range card. (N0b measured it: the guess was wrong the other way, [below](#calibration-n0b).)

## What shipped games cost on a 3060 class GPU

- [V] The RTX 3060 is the second most common GPU in Steam's November 2026 survey, at 3.74%. The RTX 3050 (3.26%) and GTX 1650 (2.41%) are the tail (https://store.steampowered.com/hwsurvey/videocard/).
- [S] Digital Foundry puts the PS5 at about an RX 6700, with the 3060 at about 88% of it (https://www.neogaf.com/threads/digital-foundry-the-ps5-gpu-in-pc-form-radeon-rx-6700-in-depth-console-equivalent-pc-performance.1667623/). So a 3060 target is roughly a PS5 60 fps target.

| Game (engine) | 3060 at 1080p | Source |
| --- | --- | --- |
| Ghost of Tsushima | High 71 fps native, 85 with DLSS Quality (laptop 3060); Very High about 50 to 55 native | [S] https://www.gamepressure.com/editorials/technical-review-of-ghost-of-tsushima-directors-cut-on-pc/z26ff |
| Horizon Forbidden West | 53.5 fps native at the top preset; Sony recommends a 3060 for 1080p at 60 fps on Medium | [S] https://www.tomshardware.com/pc-components/gpus/horizon-forbidden-west-pc-system-requirements-revealed-nvidia-touts-dlss-3-support-plus-thaumaturge-game-ready-driver |
| Black Myth: Wukong (UE5) | About 80 fps Medium, 28 Cinematic, both at 67% upscaling; about 40 to 45 at High | [S] https://www.tomshardware.com/pc-components/gpus/black-myth-wukong-pc-benchmarks-performance-analysis |
| Stalker 2 (UE5) | Under 50 fps native at High | [S] https://www.techspot.com/review/2926-stalker-2-benchmark/ |
| Alan Wake 2 | Official: a 3060 is a 1440p, 30 fps card; 1080p at 60 fps needs a 3070 with upscaling | [S] https://www.techpowerup.com/314962/alan-wake-ii-system-requirements-released-steep-rt-requirements-due-to-path-tracing |
| Forza Horizon 5 | 60 fps at 1080p Extreme, native | [S] https://www.tomshardware.com/features/forza-horizon-5-pc-performance-benchmarks-tested |

- [V] Epic's 60 fps console target is High scalability at about 1080p internal, upsampled by TSR. Lumen's GI, reflections and fog get **4 ms** of it (https://dev.epicgames.com/documentation/en-us/unreal-engine/lumen-performance-guide-for-unreal-engine).
- [V] TSR's effective cost in Fortnite on PS5 and Xbox Series X is about 1.5 ms (https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-super-resolution-in-unreal-engine).
- [S] DLSS and FSR Quality render at 66.7% per axis, so 720p for 1080p output, which shades about 44% of the pixels.

[A] Photoreal nature games reach 50 to 60 fps at native 1080p High on a 3060, and 60 to 85 with Quality upscaling. The reference look on this card therefore means **16.7 ms at 1080p output from a 720p to 900p internal image**. It does not mean 12.5 ms at native 1080p, which is what our 2.5 ms implies.

## Proposed visual target and budget per preset

[A, with [calc] for the 5090 bars] Each preset is a pair: what it must show, and what it may cost. The reference GPU is the RTX 3060 at 1080p output, 60 fps, p95 over the scripted walk.

The **World share** is what M3's scene may spend: terrain, vegetation, shadows, sky, ambient, TAA and post. The rest of the frame is reserved for M4 to M7.

| Preset | Render Scale | Visual target | Frame on the reference GPU | World share | 5090 tripwire p95 |
| --- | --- | --- | --- | --- | --- |
| Low | 50% (540p) | Grass to 40 m, then ground colour; trees switch to Impostors early; 2 cascades; no GTAO; a flat cloud layer. Reads as a meadow and a forest, not a photo | 60 fps on a GTX 1650 or RTX 3050 class card, about 7 ms on a 3060 | 5 ms | 1.0 ms |
| Medium | 67% (720p) | Dense meadow to 60 m; full crowns; 3 cascades; GTAO at half resolution; flat clouds | 12 ms | 8.5 ms | 1.7 ms |
| **High** | 67% (720p, TAAU or FSR Quality) | **The reference look:** meadow with flowers to 100 m, then ground colour to the horizon; full crowns of generated leaves with venation, margins and translucency; distant forest as continuous canopy; 4 cascades plus contact shadows; GTAO; cumulus clouds with shadows; no visible aliasing or shimmer in motion | 16.7 ms | 11.5 ms | 2.3 ms |
| Ultra | 100% at 1080p, or 67% at 1440p | High at native resolution; grass to 130 m; optional MSAA under TAA | 60 fps on an RTX 4070 class card | 11.5 ms there | 3.5 ms |

How the 5090 tripwires come out [calc]:

- High: 11.5 ms ÷ 5.0 = 2.3 ms.
- Medium and Low: the same way, from 8.5 and 5 ms.
- Ultra: a 4070 is taken as about 1.5 times a 3060 [M], so 11.5 × 1.5 ÷ 5.0 ≈ 3.5 ms.
- None of them takes off the old 25% margin. The ratio was meant to err on the safe side (problem 4). It does not: N0b measured 5.3 and proposes 0.94, 1.6 and 2.2 ms, which N4a fixes with the maintainer ([below](#calibration-n0b)).

[A] The tripwires catch regressions on the local GPU. They are not the budget. The budget is the reference GPU's column, so:

- **Calibrate once:** run the same walk on a real 3060 class card, borrowed or rented, and replace the 5.0 ratio with the measured one per pass. Repeat at each milestone end. Until then, a rough check is to run the 5090 at 4K, where it is occupied, alongside 1080p.
- **Measure per pass, not just in total:** early draw, foliage, shadows, GTAO, TAA, sky. Then each slice knows what it spends.
- **Hold the visual target with scene goldens and Preview sheets** reviewed by eye, at the same scripted camera stops as the timing run. A budget without that check rewards removing content.

## What this means for M3's exit

[A] M3 cannot pass its current criterion without cutting the look further. M3's work is done; what is missing is the target that the budget lacked. Proposed **(R)**:

1. Close M3 with slice 23's measured numbers as an interim baseline (5.1 to 5.2 ms p95 in 60 s walks, 4.3 ms in 30 s ones, native 1080p, MSAA off) and its known gaps.
2. Move the frame budget and the visual target, as one pair, to the exit criterion of a nature foundation phase ([nature-foundation.md](../plans/nature-foundation.md)), measured at High with a 67% Render Scale.

Rough expected gains toward the High tripwire, from the A3 run at MSAA off [calc, to measure]:

- Today: 3.3 ms p50, 4.3 ms p95 (the A3 run's 30 s walks).
- A 67% Render Scale cuts the pixel-bound part to 44%. That part is most of the foliage draw (1.5 ms), terrain shading and GTAO.
- The depth pre-pass removes foliage shading overdraw.
- Cheaper shadow casters cut part of the 1.4 ms p95 shadow cost.
- TAA adds about 0.1 ms.
- Net: about 2.2 to 2.8 ms p95 before any new content. The new grass, clouds and contact shadows must then fit in what is left under 2.3 ms. That is tight but plausible, and the reason the plan orders performance work before look work.

## Calibration (N0b)

[V] Measured on 2026-12-17 at M3's close (main 0391e98), slice 23's 60 s walk, High, 1080p: [nature-calibration.md](nature-calibration.md).

- **A laptop RTX 3070 (115 W) stands for the 3060 class** ([S] 0.85 to 1.09 of a desktop 3060 per game). The walk costs it 21.7 ms p50 and 29.2 ms p95, against the 5090's 4.15 and 5.52: **a factor of 5.2 at p50 and 5.3 at p95**, not under 5.0 as problem 4 expected.
- **Per pass:** the draws 5.8 at p50 and 4.3 to 5.0 at p95, shadows 6.2 to 6.8, small dispatches 1.6 to 4 (under 0.3 ms together on the laptop). GPU-size-independent costs exist, but at 1080p they are a small share.
- **Proposed tripwires** at 5.3: Low 0.94 ms, Medium 1.6 ms, High **2.2 ms** p95 on the 5090, for N4a to fix with the maintainer; the plans keep 2.3 ms until then. N4a checks each pass by its own p95 factor, and the laptop's own time is the exit criterion's real test.
- **Low's target (N4a):** the maintainer fixed it on 2026-12-18 at **30 fps, 33.3 ms p95, on the AMD integrated GPU at 720p output**, the exit criterion's figure, with no lower floor. Measured there at N4a: 63.6 ms p50 and 96.4 ms p95 with the table's Low, 2.9 times over, so risk 7 stands and Low must become plainer: the shadow tail, triangles and cascades are the levers ([nature-results-baseline.md](../plans/nature-results-baseline.md#lows-target)). The paragraph below records N0b's state before the iGPU ran.
- **The AMD integrated GPU (RDNA)**, the low-spec point, is blocked: a descriptor-limit bug kept the Renderer from starting there (fixed, #147), then the device is lost a few seconds after Play (#144). Its class, 2 compute units, is far below the GTX 1650 and RTX 3050 of the Low row above. Low's target stays **provisional** until it runs. On the laptop, this table's Low (50% Render Scale at 1080p) is estimated at 7.0 ms p50 and 8.2 ms p95 from M3's Low at 720p and 1080p: the "about 7 ms" above, and 64% over its 5 ms World share.
