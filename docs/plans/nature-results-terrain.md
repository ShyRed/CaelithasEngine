# Nature foundation results: terrain

What the nature foundation's terrain look sessions built and measured: [N8](nature-foundation-sessions-world.md#n8-terrain-look-and-far-field) and its slices. The plan is [nature-foundation.md](nature-foundation.md).

## N8a. Macro colour and the far field

**Built** ([terrain-materials.md](../design/terrain-materials.md#the-far-field), research and Reference Set [nature-far-field.md](../research/nature-far-field.md)):

- `TerrainFarField`: past the Ground Cover map the meadow varies in patches of kind and brightness, and past the drawn trees the ground carries the forest's colour and standing crowns. Both are worked out per pixel from body-fixed noise.
- `TerrainForest` holds the sample's tree masks, so the far forest grows where the Scatter's trees do.
- The Meadow stop's horizon stays sea floor: "Leave the sea floor until water exists" (the maintainer, 2026-12-22).

**Measured** on a laptop RTX 3070 (115 W): High at 67% to 1920 × 1080, Photoreal, TAA, SDR, uncapped, 20 s windows, `main` (94e0880) and the final shader (87a0fb56) in alternating launches. `SolidShading`, p50 / p95 in ms, against a bar of +0.08 ms for each:

| | `main` | N8a | Difference | Bar |
| --- | --- | --- | --- | --- |
| Meadow, sunlit, 300° | 1.786 / 1.863, 1.782 / 1.860 | 1.865 / 1.952, 1.861 / 1.952, 1.865 / 1.957 | +0.08 / +0.09 | p50 met, **p95 missed by 0.01** |
| Edge walk | 0.497 / 0.659, 0.507 / 0.678, 0.505 / 0.678 | 0.524 / 0.701, 0.525 / 0.703, 0.526 / 0.707 | +0.02 / +0.03 | met |

The maintainer accepted the p95 missed by 0.01 ms on 2026-12-22.

- **One launch is left out:** `main`'s first at 300°, 2.253 / 2.307. Launches fall into two timing states, in which passes N8a does not touch shift too. The rule, fixed before the split below was read: `clouds` and `EarlyDraw` both at or above 0.55 ms p50, or both below, and only launches in the same state are compared. That launch had 0.42 and 0.41, the others 0.72 to 0.78 and 0.68. On the Edge walk `EarlyDraw` is always near 0.4, so its launches fit neither state and all six are compared.
- **GPU Frame** at 300°: 6.56 to 6.62 ms p50 against `main`'s 6.54, inside the World's 11.5 ms share.
- **On against off is not enough.** An earlier shader measured +0.06 ms at 300° with the far field switched on against off in one launch, and +0.23 ms against `main`: the code slowed the shader with the far field off too.

Where those +0.23 ms came from, 300°, p50, one timing state:

| Shader | Launches | Over `main` |
| --- | --- | --- |
| Before the fix | 4 | +0.23 |
| Without the far field's vertex output | 3 | +0.10 |
| Without its noise | 3 | +0.04 |
| Without both | 3 | +0.02 |

10.2% of that picture is far meadow and 3.4% far forest. The fix: one vertex output fewer, the far field's values read only where used, crowns that stop early, and a pipeline without the code for ground that has no far field.

**Meadow facing 73° and 180°** were measured only on against off: +0.03 / +0.03 at 73° with the first shader, +0.01 / +0.01 at 180° with the second.

**The trees' cost at range, and no canopy shell.** Trees drawn to 2 km against 1 km in one launch, two rounds each, GPU Frame p50:

| | 2 km | 1 km | Difference |
| --- | --- | --- | --- |
| Meadow, 330° | 7.37 ms | 6.12 ms | +1.25 ms |
| Edge walk | 9.05 ms | 8.00 ms | +1.05 ms |

78% of the placed instances stand past 1 km (413,541 against 90,970). No canopy shell in N8a (the orchestrator, 2026-12-22): the Frame has the room, and N11 weighs a shell or a shorter reach ([#304](https://github.com/ShyRed/CaelithasEngine/issues/304)).

**Start-up,** terrain complete: warm 2.35 s median of 3 against `main`'s 2.11, inside the 2.5 s bar, but probably 0.1 to 0.2 s slower, cause not looked for ([#306](https://github.com/ShyRed/CaelithasEngine/issues/306)). Cold, one run a side before the last shader change: 2.71 s against 3.09, inside 15 s.

**Wall time** of the measured holds: 9 minutes for the first on/off runs, 5 for the second, 9 for the first `main` comparison, 13 for the split, 16 for the final comparison with its stills and tests.

**On the RTX 5090 (2026-12-25, 45e576f2):** `SolidShading` with its finish takes 0.11 / 0.38 ms on the Edge walk, 0.13 at p95 on the Frames at speed, inside its 0.20 ms share. The comparison with `main` before N8a was not run there and is proposed to be dropped: the GPU's changing clocks hide a difference this small ([nature-results-exit.md](nature-results-exit.md#how-it-was-measured)).

**Left:** Anime's outlines swallow distant rocks, on `main` too ([#303](https://github.com/ShyRed/CaelithasEngine/issues/303)), since fixed: [shading-presets.md](../design/shading-presets.md); the RTX 5090's numbers ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)).

## N8b. Ground texturing and slope-aware sinks

**Built** ([terrain-materials.md](../design/terrain-materials.md#the-fine-details-fade), [procedural-content.md](../design/procedural-content.md), research and Reference Set [nature-ground-tiling.md](../research/nature-ground-tiling.md)):

- **The ground's fine detail fades to its mean** where a rendered pixel's length along the view nears the texture's 4 m repeat. The rays towards the horizon at the Meadow and the stripes on the sunlit slope are gone.
- **The Scatter sinks its own instances,** by a constant and by the radius of the base they stand on times the slope's tangent (`ScatterLayer.Sink`, `ScatterLayer.Footprints`). `CpuScatterLayers.SetSink` is gone.
- **Not built:** hex tiling, since the fade removed the repeat and none was seen near the eye; biplanar mapping, which saves samples only on three-plane ground, 0.2% of the ground within 2 km of the start; noise swells in the faded detail's place, tried and dropped.

**Measured** on a laptop RTX 3070 (115 W): High at 67% to 1920 × 1080, Photoreal, TAA, SDR, uncapped, 20 s windows, `main` (c044b058) and the final shader (5364b6e) in six alternating launches. `SolidShading`, p50 / p95 in ms:

| | `main` | N8b | Difference | Bar |
| --- | --- | --- | --- | --- |
| Meadow, sunlit, 300° | 1.858 / 1.953, 1.858 / 1.956 | 1.948 / 2.077, 1.945 / 2.072, 1.952 / 2.080 | +0.090 / +0.122 | +0.10 met / +0.12 **missed by 0.002**, accepted |
| Edge walk | 0.510 / 0.686, 0.529 / 0.701, 0.531 / 0.705 | 0.547 / 0.743, 0.538 / 0.732, 0.544 / 0.746 | +0.020 / +0.043 | +0.04 / +0.05 met |

- **The maintainer accepted** the p95 missed by 0.002 ms on 2026-12-22, together with the final look.
- **One launch is left out at 300°,** `main`'s first, 2.312 / 2.387, by N8a's rule: its `clouds` and `EarlyDraw` were 0.42 and 0.41 ms p50, the others' at or above 0.67. So two launches of `main` stand against three.
- **The GPU Frame** at 300° rose by more than `SolidShading`: 6.55 to 6.73 ms p50, +0.19, and +0.11 in a second set of launches with the variant below. Part is in `clouds`, which N8b does not touch; the rest is unexplained. On the Edge walk it did not clearly change.
- **Skipping the fetch of a wholly faded colour was slower:** +0.114 / +0.144 at 300° and +0.026 / +0.063 on the walk, in six launches of its own. It was taken out again.

**Rocks:** a slope limit of 35° removes none in this world. The steepest of 83,655 within 5 km of the start stands on 27.0°, and the steepest of 8 million sampled points of ground is 32.8°. Upright slabs sunk by their whole base were all but buried at 25°, so theirs is 0.30 m instead of 0.52: in the ground up to 20°, and a corner at most 4.9 cm clear at 27° at scale 1, 7.8 cm on the largest.

**Left:** slabs that lie along the slope ([#315](https://github.com/ShyRed/CaelithasEngine/issues/315)); `--settle` never ended after one long `--advance`, on `main` too (fixed since, [#314](https://github.com/ShyRed/CaelithasEngine/issues/314)); the RTX 5090's numbers ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)).
