# Levers for Low on an integrated GPU

Date: 2026-12-24. Read at `614f7912`. Question: what takes Low to 33.3 ms p95 at 1280 × 720 output on an AMD integrated GPU (RDNA 2, two compute units) ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)), with Medium, High and Ultra unchanged? Nothing here was built or measured, and the levers are ideas to weigh, not decisions. What other games and vendors do: [nature-igpu-precedents.md](nature-igpu-precedents.md). How a game picks Low at its first start: [nature-first-start-quality.md](nature-first-start-quality.md).

Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source or in our code, [S] a secondary source or search summary, [calc] our arithmetic, [A] our assessment. Every saving is an estimate.

**Measured since:** [nature-results-igpu.md](../plans/nature-results-igpu.md) has the starting point and the levers that need no code. Where its figures differ from the estimates here, use those.

## In short

- **The early draw is mostly terrain, not trees** [V, from the code]. Trees and shrubs are Foliage and draw later. So 12.2 ms at 360p is one terrain grid, and it is the first thing to thin.
- **The terrain ignores the Render Scale and the Quality.** It draws about as many triangles at 640 × 360 as at 1080p, places each vertex twice in the pre-pass while the camera moves, and its index order was modelled to shade vertices about 1.6 times as often as needed (not borne out: lever 2).
- **The tail should be smaller already.** N9a's shadow cache landed after the 2026-12-18 run.
- **Every lever can stay out of Medium, High and Ultra.** Some help them too, with the same picture: 12 and 15, and perhaps 13. (2 and 3 were meant to, and did not.)
- **No single lever reaches the target.** The best set is estimated at 17 to 30 ms off about 53.

## 1. Where Low's triangles go

The 2026-12-18 walk counted 4.4M triangles at p50, of which 1.6M were shadows ([baseline](../plans/nature-results-baseline.md#low-on-the-amd-integrated-gpu)). `Triangles` adds Views and shadows once each, so the Views held about 2.8M, and drew them twice: pre-pass, then shading [V, `DrawCounts`].

| Content | Pre-pass part | Shading part | Triangles at Low |
| --- | --- | --- | --- |
| Terrain | `EarlyDraw`, or `LateDraw` where newly seen | `SolidShading` | 8,704 a Node. About 1.9M at 216 Nodes in view, less what Hi-Z hides [calc, from [terrain-detail.md](../design/terrain-detail.md#gpu)] |
| Rocks | `EarlyDraw`, `LateDraw` | `SolidShading` | Up to 8,000 each; not counted apart |
| Trees as meshes | `FoliageDraw` | `FoliageShading` | About 0.2 to 0.4M inside the forest [calc] |
| Shrubs | `FoliageDraw` | `FoliageShading` | 2,400 or 700 each |
| Impostors | With their mesh's phase | The same | 2 each; about 25,000 in the frustum to 1 km [calc]. They cost pixels, not triangles |
| Grass blades and cards | `GrassDraw` | `GrassShading` | About 17,000 blades at full density [calc]; new since the baseline |
| Water | `EarlyDraw` | its own | The walk is inland, so none [A] |
| Shadows | `shadows` | – | 0.16M p50, 0.46M p95 on the laptop since N9a [V] |

**Switches at Low** [V; distances calc, 65° field of view]. A mesh's height is its sphere's diameter on screen; the bias of 1 doubles every threshold.

| Hand-over | Share of screen height | Rendered pixels at 360p | Distance, sphere radius 7 to 10 m |
| --- | --- | --- | --- |
| Level 0 to 1 (20,000 to 6,000) | 100% | 360 | 11 to 16 m |
| Level 1 to 2 (to 1,500) | 50% | 180 | 22 to 31 m |
| Level 2 to 3 (to 300) | 28% | 101 | 39 to 56 m |
| Level 3 to Impostor | 18.5% | 67 | 59 to 85 m |

High's Impostors take over at the same 67 rendered pixels (724 lines, bias 0). **So Low's bias of 1 only makes up for its smaller target; it is not yet a cut** [calc]. An Impostor frame is 170 texels, so it stays sharp up to about 170 rendered pixels.

**Terrain at Low** [V, code; calc]:

- One Node side of reach sets every level, whatever the View's height ([known limit](../design/terrain-detail.md#gotchas)). At 360 lines a quad at its range's end is about 4.4 pixels wide, and flat ground seen from 1.7 m squashes it far below one pixel high.
- A vertex loads three samples and morphs. While the camera moves, the pre-pass places it a second time for its motion, and shading places it once more: three placements.
- *(The model below did not hold: strips were slower. See lever 2.)* The index buffer runs along rows of 65 vertices. Modelled with batches of 384 indices and 14, 15 or 32 recent vertices, a Node shades 8,320 vertices; in strips six quads wide, 5,280 (−37%) for the same triangles.

### The knobs

| Knob | Where | Touches | Low alone? |
| --- | --- | --- | --- |
| Low's row: shadows, grass, Render Scale, bias, density, reach | `GraphicsSettings.cs:106` | Everything below | **Yes** |
| `DetailBias` (clamped −2 to 3) | `RenderingFeature.cs:117`, `Renderer.cs:1711` | Trees, shrubs, rocks, wind's calming | Yes, from the row |
| Tree switch heights; Impostor switch | `TreeMesher.cs:130`, `ImpostorRequest.cs:54` | Generated meshes | **No:** every Quality |
| Triangle budgets | `DetailBudgets.cs:26` to `32` | Generated meshes | **No** |
| Terrain grid; caster grid (step 2) | `TerrainDraw.cs:159`, `:181`; draw at `:335` | Early and solid parts | No setting yet; needs one |
| Terrain error and reach | `DawnScene.cs:197` | Terrain | No: set once a scene. Error does nothing here, as the floor decides |
| Terrain and mesh motion | `terrain.slang:177`, `mesh.slang:336` | Pre-pass vertices | No: shared shaders |
| Blade, card and Scatter distances | `BladePlacement.cs:22`, `:52`, `ScatterQuality.cs:34` | Grass | Also Lavapipe's (CI), and any game on `ScatterQuality.Low` |
| Cascades, size, reach | `SunShadows.cs:33` | Shadows | Yes in the sample; any game on `ShadowQuality.Low` |
| Contact shadows; steps | `RenderingFeature.cs:111`, `ContactShadows.cs:44` | A compute pass, on at Low | Needs a column in the row |
| TAA's history filter; sharpening | `taa.slang:170`, `:385` | Output pixels | Filter: no, needs a variant. Sharpness: yes |
| Ground shading | `terrain.slang:557` | `SolidShading` | No: needs a variant, as `HasFarField` is |

The far forest's colour starts where Low's reach ends by itself (`DawnScene.cs:403`), so #304's hand-over moves with the reach.

## 2. The levers

**Starting point.** The baseline's passes add up to 61.5 ms at p50. Scaling its shadows by the laptop's gain from N9a (−84% p50, −77% p95) gives about 2 ms p50 and 10 ms p95, so about 53 ms p50 [calc]. Grass blades (in place of Clumps), contact shadows and the far field came later and are not in it. Replace these figures with `igpu-baseline`'s.

**The shading passes may start lower.** The device loss on this GPU came from `sunLight` in `shadows.slang`: it copies the array of cascades and inlines its filter twice, so AMD's compiler ran out of registers and spilled to scratch memory ([#402](https://github.com/ShyRed/CaelithasEngine/issues/402)). `igpu-baseline` reports that its fix, not yet merged, takes the trees' shaders from 223 to 242 registers down to 61 to 84. Whether that saves time is unmeasured. If it does, solid shading (9.9) and foliage shading (7.9) shrink, and with them the solid part of lever 1.

**The rule for every lever:** the AMD integrated GPU is the bare minimum, a laptop RTX 3070 the optimum and the RTX 5090 the high end, and a saving for the first takes no detail from the others. Under "Reaches": **Low** is a number in Low's row. **Low, by a new switch** is shared code that needs a setting or shader variant, the other presets keeping today's path. **All, same look** helps every preset.

Savings are ms of that Frame at p50. They overlap: 1, 2 and 3 share the same vertices.

| # | Lever | Saves (estimate) and why | Reaches | What one would see | Effort | Risk | What settles it |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | **Terrain grid at step 2 for Low.** Built: saves 6 to 13 ms in the two passes ([measured](../plans/nature-results-igpu-slices.md#the-half-terrain-grid)) | **8 to 12.** A quarter of the vertices in the early draw (12.2) and solid shading (9.9), if both are mostly vertices. The early draw's p95 is within 2% of its p50 and it samples no texture | **Low, by a new switch:** `TerrainDraw.cs:159`, `:335`, and the morph in `terrain-nodes.slang` | Little: about a rendered pixel at worst, on far ridges [calc]. Level hand-overs may pop | 1 to 2 days: the caster grid exists, but the morph must reach the next even vertices | Pops, seams at Node edges, objects' ground contact (a few mm) | `EarlyDraw`, `SolidShading`, `terrainTriangles`, grid 1 against 2 |
| 2 | **Terrain index order in strips.** Tried and dropped: 9 to 13 % slower on this GPU ([measured](../plans/nature-results-igpu-slices.md#the-half-terrain-grid)) | 3 to 6 alone, about 1 after 1. A third fewer vertices | **All, same look:** `TerrainDraw.cs:190` | Nothing: the same triangles | Hours | Low. The gain on RDNA 2 is modelled, not known | `EarlyDraw` before and after; High on the laptop too |
| 3 | **Terrain motion without a second placement.** Tried and dropped: wrong for a morphing Node, and loading once but placing twice saves 1.2 ms walking and costs 0.5 standing, a third of that after 1 ([measured](../plans/nature-results-igpu-slices.md#the-half-terrain-grid)) | 2 to 5 alone, about 1 after 1. Transform the placed point by the last Frame's pose instead of loading and morphing again. The compiler may already share the loads | **All, same look** once proven: `terrain.slang:177` | Nothing expected: it drops the morph's own drift from the motion | Half a day | Prove the other presets unchanged, and still pixels still exactly 0 | **No code:** `EarlyDraw` at a stop, standing still against slowly turning |
| 4 | **Bias 2 to 2.3 at Low.** Built as a bias past Level 0 alone, with plain Impostors ([measured](../plans/nature-results-igpu-slices.md#trees-at-low)) | 3 to 6. Tree meshes fall to a quarter, about 0.05 to 0.1M triangles [calc], with their wind and overdraw | **Low** | Impostors from about 25 to 40 m, 133 to 164 rendered pixels tall. Still crowns, flatter near trees; plainer rocks and shrubs | One number | Impostors sample nine times a pixel and overlap: some of the gain returns as pixels | **No code:** `DetailBias=2` against 1 |
| 5 | **Reach 1 km to 500 or 600 m.** Not taken: bares the hillside (same) | 1 to 3. A third to a quarter of the Impostors, less culling | **Low** | Far trees become coloured ground: no crowns on the skyline | One number, then the look | The seam, judged by eye (#304) | `Density` as a stand-in, then a build with the reach |
| 6 | **Fewer blades and flowers** | 2 to 4 of an unmeasured part, perhaps 3 to 8. Distances of 2, 6 and 15 m keep about 40% of the blades [calc]. Flowers alone save little (#290) | **Low,** and Lavapipe through `ScatterQuality.Low` | Thinner grass; the ground's colour from 15 m | Numbers | Low; CI's pictures change too | The grass parts on the baseline |
| 7 | **Cheaper TAA for Low.** Built otherwise: a thread for each 2 × 2 pixels at 50%, 3.0 ms less with the same picture ([measured](../plans/nature-results-igpu-savings.md#taa)) | 2 to 3 of 5.2. A five-tap bilinear history in place of 16 loads; no sharpening saves up to 0.8 | Sharpness: **Low**. Filter: **Low, by a new switch** (`taa.slang:170`) | Slightly softer; more shimmer on twigs without sharpening's lift | 1 day | Ghosting; a second path to test. FSR is dearer here: 16.1 against 11.7 ms at 1080p | `Sharpness=0`, then the variant |
| 8 | **Plainer ground shader** | 1 to 3. No parallax, one layer, no macro tint | Parallax: **Low**. Rest: **Low, by a new switch** (`terrain.slang:557`) | Flatter soil and rock, mostly under grass | 1 to 2 days | A visible repeat | `ParallaxSteps=0` bounds a part of it |
| 9 | **Two cascades to about 150 m** | Under 1 at p50, 1 to 4 at p95. Near split 22 m against 30 | **Low** (`ShadowQuality.Low`) | No tree shadows past 150 m | One row | Two cascades still reaching 400 m widen the near one to 51 m, redrawn every Frame: worse | `Shadows=Minimal` and `Off` as bounds |
| 10 | **Contact shadows off** | About 0.4: the laptop's 0.097 ms, scaled by pixels, steps and TAA's laptop-to-iGPU factor of 24 [calc] | **Low,** by a new column in the row | Grass and rocks sit less firmly | One column | Low | **No code:** `ContactShadows=false` |
| 11 | **Terrain in one pass** (colour, depth and G-buffer together) | 2 to 5 after 1. One terrain pass less | **Low, by a new switch:** `ViewPass.cs` | Nothing, if contact shadows are off | 3 to 5 days | Shades ground that trees then hide; breaks the one pre-pass rule for one Quality | Only if 1 to 4 fall short |
| 12 | **Cull terrain by patch,** as Far Cry 5 does | 1 to 3 after 1. Near Nodes reach far outside the view | **All, same look:** `TerrainDraw.Cull.cs` | Nothing | 2 to 4 days | More indirect commands | Nodes and vertices drawn against visible |
| 13 | **FP16 and subgroup sizes** (#179) | 0 to 2. About 10% of the shader-bound passes at best | **All, same look** if precision holds: `GpuDevice`, shaders | Nothing | 2 days or more | AMD's compiler has bitten twice (#144, #146); it will not make FSR cheaper than TAAU by itself | One shader first: TAA's colour maths |
| 14 | **Half-rate work:** cascade 0 every other Frame | Up to 1 | **Low, by a new switch:** `SunShadows.cs` | Near leaf shadows sway in steps | 1 to 2 days | Uneven Frame times, so little for p95 | `shadows` after 9 |
| 15 | **Fewer registers in the hot shaders:** #402's fix, then one filter per pipeline | **Not estimated.** The trees' shaders would hold about a third of the registers, so up to three times the waves in flight; it helps only where shading waits on texture reads. Low takes one shadow tap, yet its shaders carry the code for all 14 (`cascadeLight`'s `taps`), so a constant fixed per pipeline would drop the rest | **All, same look:** `shadows.slang`, read by terrain, meshes, Impostors, grass and water | Nothing | #402's fix is written; the filter constant 1 day | More pipelines to build; the pictures must stay the same | `SolidShading`, `FoliageShading` and `GrassShading` before and after #402's fix, then AMD's register counts |

**"No early draw" on its own saves nothing.** It is not extra work: it lays down the ground's depth, motion and normals, which TAA, contact shadows and the equal-depth shading read. Drawing only near occluders early moves the rest to the late draw. The useful forms are 1, 11 and 12.

**The cascade advice is out of date.** The baseline kept three cascades because the two nearest redrew every Frame. Since N9a only cascade 0 does, so two cascades are possible again, if the reach shrinks with them.

### A suggested order [A]

1. **Measure without code,** one launch at Low: `DetailBias=2`, `ContactShadows=false`, `Sharpness=0`, `ParallaxSteps=0`, `Shadows=Off`, `Density=0.3`, each a `--measure-segment`. A stop held still against a slow turn bounds lever 3.
2. **Take what nobody can see:** #402's fix first, as every later figure rests on it, then 2 and 3 (tried and dropped).
3. **Then the terrain grid (1),** the largest single estimate (built).
4. **Show the maintainer pictures** of 4, 5, 6 and 9, each alone and all together.
5. **Then 7 (built, as a thread a block) and 8;** 11 to 14 only if the target is still missed.

[calc] Before any was built: levers 1 to 3 together 9 to 14 ms (measured: 1 alone, 6 to 13), 4 and 5 together 4 to 9, 7 and 8 together 3 to 6, and 9 and 10 about 1: 17 to 30 ms, without 15, so 23 to 36 ms at p50 before grass and the rest of what came since. **Whether p95 holds 33.3 ms is open.**

## What is uncertain

- **Settled 2026-12-24: terrain is geometry-bound.** Whether by vertices or triangles is not known, as the half grid cuts both. The guess was:
- **That terrain is vertex-bound.** It rests on the flat p50 and p95, the missing texture reads and the triangle size. If a step-2 grid barely moves `EarlyDraw`, the cost is raster or memory, and 1 to 3 shrink with it.
- **The terrain's share.** 216 Nodes is the start meadow at 60° and 1080p, not the walk. The baseline's `terrainTriangles` answers it.
- **Impostor overdraw,** which decides how far 4 can go.
- **Grass on this GPU:** never measured; the range above is wide.
