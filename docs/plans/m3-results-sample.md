# M3 results: the forest sample

What slice 23 of [m3-slices-forest.md](m3-slices-forest.md) built, measured and changed from its plan, and M3's exit criterion as measured ([M3 plan](m3-procedural-core.md#goal-and-exit-criterion)). Slices 20 to 22: [m3-results-light.md](m3-results-light.md).

## 23. Forest sample

**Result:** Built ([sample-game.md](../design/sample-game.md#the-forest-m3); research [forest-sample.md](../research/forest-sample.md)). `ForestRecipe` in `CaelithasKingdoms` holds three tree species of three individuals each (shares 45, 30 and 25), one shrub, a boulder and a slab, meadow grass and flowers: the Recipes Preview's checked-in sheets already show, Seeds 0 to 2 of their 0 to 15, so `preview --check` in PR CI covers them unchanged. Its Scatter puts trees from 292 m up, 14 m above the dawn start, with a 2 m hard core at 0.7 density: about 500 trees a hectare inside the forest uphill to the west-south-west, none on the start's meadow. `Forest` in the Game generates the Assets through a Generation Scheduler and the Asset Cache, makes one mesh a Frame, then streams the Scatter's Nodes on worker threads: a planner walks the Nodes in reach, builders build each Node's ground and place it, and the main thread hands six placed Nodes a Frame to the renderer. The Settings Screen gains the Shading Preset and the Graphics Quality (Lavapipe, Low, Medium, High, Ultra), which set the Shadow Quality, the grass's reach, GTAO, MSAA, parallax steps, the Detail Level bias and the forest's density and reach. `--face`, `--advance` and `--measure` are new Scripted Run steps. The HDR checklist gains the forest at noon.

Engine changes the sample needed: `Renderer.AddScatter(scatter, centre, variants)` draws a Scatter's CPU layers (`CpuScatterLayers`, one Instance Group per Node, with a sink per layer); `RenderingSettings.DetailBias` and `ParallaxSteps`; `Renderer.DrawCounts`, summed on the GPU as the cull compacts and read back without a stall; `Renderer.FrameWait`, so the main thread's work can leave out the swapchain's waits; `GpuTimings.MeasureViewParts`, timestamps inside the `views` pass; `Mesh.IsImpostorSettled`; and `MeshBundle.Recolour`, which turns a rock's masks into colours. Two changes cut what the forest drew: cascade 2 now casts Impostors as cascade 3 did, and terrain casters draw every other row and column of their grid ([sun-shadows.md](../design/sun-shadows.md#casters)). The dawn's avocado now stands 10 cm into the ground, as it floated over the downhill side of its spot. A canopy Node without trees, which the forest's edge places at low density, flushed a null allocation; lavapipe crashed on it, and it now flushes nothing.

Tests: three new methods. `KingdomsTests` places the sample's Scatter on the CPU around the start and 150 m uphill: no tree within 30 m of the start, and over 400 a hectare of all three species in the forest; and it streams the forest as the player walks 80 m before anything is taken, and every Node then near has its grass, which a build planned without grass used to keep. Both are `Slow`, at about 2 s. `DawnRunTests` gains the forest's Scripted Run at the Lavapipe quality but full density, `Slow` and so in the nightly's full Gpu run only, as it outlasts a pull request's 15-minute hang limit ([ci-pipeline.md](../design/ci-pipeline.md#gpu-tests-and-goldens)): Play, warp past sunrise, face the hill, go 150 m into the forest at once (`--advance`, as lavapipe draws it at about 4 s a Frame under validation), screenshots `forest-edge` and `forest-inside` against llvmpipe goldens, zero validation errors, three Frames' counts under the bars and an allocation-free Frame; the dawn run plays at the Lavapipe quality, and both share one Asset Cache, across the two `dotnet test` processes gpu-tests.yml runs too. The morning run in pull requests now takes about 10 min instead of 4, most of it generating the forest's Assets cold. The cull's property gains a random Detail Level bias, the canopy test first places a Node without trees, and the main menu runs pick the art style and the quality.

**A3, the settings High ships with** (RTX 5090, driver 617.14, 1920 × 1080, Photoreal, High, 30 s walks after the measured terrain error and leaf clusters landed; run-to-run noise about ±0.2 ms):

| Change from High as first built | GPU p50 / p95 | Triangles p50 / p95 | Kept? |
| --- | --- | --- | --- |
| MSAA 4× (two runs) | 4.33 to 4.55 / 5.45 to 5.66 ms | 7.7M / 10.1M | No: MSAA off |
| MSAA 2× | 4.23 / 5.56 ms | 7.7M / 10.1M | No |
| MSAA off (three runs) | 3.26 to 3.28 / 4.27 to 4.29 ms | 7.6M / 10.0M | Yes |
| MSAA off, grass 0.2 m apart (was 0.3 m) | 3.29 / 4.27 ms | 7.7M / 10.1M | Yes |
| MSAA off, without cut 1 (cascade 2 casts meshes) | 3.34 / 4.74 ms | 8.4M / 21.8M | Cut kept |
| MSAA off, without cut 2 (terrain casters on the full grid) | 3.30 / 4.25 ms | 8.4M / 11.2M | Cut kept |

- **AA:** MSAA costs about 1.1 ms, and 2× costs as much as 4×, as the multisampled targets cost more than the samples. Most of the forest's edges are cut-outs, which MSAA does not keep from shimmering in motion; that needs TAA. High and Medium therefore draw without MSAA, Ultra keeps 4×, and **foliage aliasing is a known gap until TAA** ([nature-foundation.md](nature-foundation.md), N2).
- **Cut 1** halves the shadow triangles at p95 (17.3M without it) and saves 0.45 ms of the `shadows` pass at p95. Its cost: on High, shadows from about 120 m to 270 m come from Impostor cards, so a crown's shadow there is its baked outline, not its leaves.
- **Cut 2** no longer saves GPU time now that the terrain is lighter, but it saves 0.75M triangles at p50 and 1.1M at p95, which the triangle bar needs. Its cost would be missing relief in the terrain's own shadows. The pictures show none: on the local GPU the start and edge shots with and without it differ by under 24 levels in every pixel, and on lavapipe the sunrise golden's sky and far terrain, in a low sun's long shadows, match the golden from before the cut to within 1 level. It stays as a triangle-budget measure.
- **Grass** at 0.2 m reads as a meadow, not planted tufts, at no measurable GPU cost.

**The final run**, M3's interim baseline: one 60 s walk with an empty Asset Cache, then one with it warm, as above with High as shipped.

| Measure | Bar | Cold walk p50 / p95 | Warm walk p50 / p95 |
| --- | --- | --- | --- |
| GPU Frame | ≤ 2.5 ms p95 | 3.80 / 5.08 ms | 4.02 / 5.24 ms |
| Main thread, without swapchain waits | ≤ 4 ms p95 | 1.01 / 1.26 ms | 0.88 / 1.27 ms |
| `views` (early draw / foliage draw) | | 2.66 / 3.31 (0.68 / 1.80) ms | 2.90 / 3.42 (0.68 / 1.97) ms |
| `shadows` | | 0.79 / 1.83 ms | 0.75 / 1.99 ms |
| Every other pass | | under 0.07 ms each at p50 | the same |
| Triangles, shadows included | | 10.3M / 12.7M | 10.3M / 12.7M |
| Of them shadows / terrain | | 5.1M / 2.2M (p50) | 5.1M / 2.2M (p50) |
| Indirect commands (shadows) | | 272 / 295 (64 / 83) | 272 / 296 (64 / 83) |
| Visible instances | | 235,000 | 235,000 |
| Frames below 60 fps in the walk | none | 0 | 46, at about 37 s, with the main thread under 1.5 ms and the GPU under 6.2 ms |

Start-up: the forest's Assets took 5.4 s cold (bar 20 s) and 1.1 s warm (bar 2 s). Frames below 60 fps while it starts: 352 of 1,490 cold, worst 39.9 ms, from 5.3 s on, after the Assets are made, with the main thread under 1 ms in most; 11 of 548 warm, worst 23.4 ms. The cold run bakes every Impostor that the warm run reads from the Asset Cache.

On lavapipe (gpu-tests run 50032252621, Mesa 26.2.4), the forest run at the Lavapipe quality and full density, 150 m inside the forest, counted over three Frames 5.43M to 5.44M triangles (2.88M in the View, 2.55M in its one cascade, 2.13M of all of them terrain) and 216 indirect commands, with 17,124 visible instances. The run took 1,537 s, 564 Frames, most of it generating the forest's Assets and settling at about 4 s a Frame under validation, which is why it is nightly-only.

Deviations: no render scale, as the Scene Target has no extent of its own apart from the swapchain's (a Graphics Quality sets the rest). The research's layout is only partly built: the forest edge is the 292 m contour, so it has no bays, and there is no path, landmark tree or clearing, as Scatter masks know height, slope and altitude only. Shrubs fringe the edge 4 m below the tree line instead of a shrub belt, and grass does not thin under the canopy, which needs a light mask. Grass and flowers cast no shadow, as slice 20 decided, so tufts in the sun show no contact shadow. The trees are the tree Generator's Version 3, with leaf clusters on their cards ([#125](https://github.com/ShyRed/CaelithasEngine/pull/125)), and the terrain splits Nodes by measured error ([#126](https://github.com/ShyRed/CaelithasEngine/pull/126)): both landed after this slice's first measurements, which the forest review ([forest-review.md](../research/forest-review.md)) paused. The forest's counts are asserted on lavapipe at the Lavapipe quality with full density, one cascade and a Detail Level bias of 1, not at High, which lavapipe cannot draw (it clamps shadows to Minimal); High's counts are the local GPU's, above.

## Exit criterion

M3 closes on these numbers as an **interim baseline**; the [nature foundation](nature-foundation.md) phase reworks the Frame before M4.

| Criterion | Result | Met? |
| --- | --- | --- |
| Forest of ≥ 400 trees a hectare, three species, shrubs, two rocks, grass and flowers | about 500 a hectare (`KingdomsTests`) | Yes |
| Scripted Run on lavapipe: goldens, exit 0, no validation errors, allocation-free Frame | `DawnRunTests`, forest edge and inside, in the nightly (since the CI tiers a local real-GPU run, its goldens retired) | Yes |
| ≤ 8M triangles and ≤ 2,000 indirect commands, shadows included, lavapipe | 5.44M triangles, 216 commands | Yes |
| Preview sheets checked by `preview --check` | unchanged sheets, checked in PR CI | Yes |
| HDR checklist gains the forest at noon | step 8 | Yes |
| GPU Frame ≤ 2.5 ms p95 on the RTX 5090 | 5.1 to 5.2 ms | **No**, 2.6 to 2.7 ms over |
| Main thread ≤ 4 ms p95 | 1.3 ms | Yes |
| Forest Assets ≤ 20 s cold, ≤ 2 s warm | 5.4 s, 1.1 s | Yes |
| No Frame below 60 fps while starting | 352 cold, 11 warm | **No** |

Scaled to the mid-range card by the plan's bandwidth ratio of 5.0, 5.2 ms is about 26 ms, so the forest runs at about 38 fps there, not 60. High at the 5090's 1080p has three costs that matter, which no content cut here would fix:

1. **Foliage draw, about 2 ms at p50:** the leaf-cluster cards' fragments and overdraw, with no depth pre-pass. The nature foundation's N1 pre-pass and N2 TAA with a Render Scale of 67% target it.
2. **Shadows, 0.75 ms at p50 and 2 ms at p95:** every cascade redrawn as the eye moves. Cached far cascades and the N1 pre-pass's screen-space contact shadows share the cost.
3. **Early draw, 0.7 ms:** terrain and Impostors, which the Render Scale also cuts.

The start-up hitches come after the Assets are made, with the main thread idle; finding where that time goes is part of the nature foundation's budget baseline (N4).
