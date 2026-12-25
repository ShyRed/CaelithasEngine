# Nature foundation results: savings beside the trees and the ground

What the work after the half terrain grid, the cheaper shadows and the cheaper trees ([nature-results-igpu-slices.md](nature-results-igpu-slices.md)) took off Low on an AMD integrated GPU (RDNA 2, two compute units), towards 33.3 ms p95 at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)).

**How it was measured,** unless a section says otherwise: 2026-12-24, by the settings of [nature-results-igpu.md](nature-results-igpu.md#how-it-was-measured), at 54c03aa2 and the change in one launch of one build, in alternating segments. ms. Each table compares only within itself.

## TAA

TAA at a Render Scale of 50% resolves by blocks of 2 × 2 output pixels ([temporal-aa.md](../design/temporal-aa.md#the-two-passes)). The picture is the same.

GPU Frame, p50 / p95 / p99 / max, 6 s windows, two rounds that agree within 0.1 at p50 (round 1 shown):

| Place | Before | After |
| --- | --- | --- |
| `edge` | 27.0 / 28.4 / 29.0 / 31.7 | **23.9 / 24.3 / 26.0 / 28.6** |
| `edge`, walking | 28.4 / 30.8 / 33.0 / 33.0 ¹ | **25.3 / 27.3 / 30.1 / 38.5** ¹ |
| `interior` | 38.3 / 41.3 / 43.7 / 43.8 | **35.1 / 38.1 / 40.3 / 41.3** |
| `close` | 40.2 / 43.8 / 45.9 / 46.4 | **37.3 / 40.5 / 42.4 / 43.0** |
| `meadow` | 21.2 / 21.5 / 22.0 / 23.3 | **18.3 / 18.6 / 19.0 / 20.3** |

¹ One Frame of a walk is its max: 41.3 before and 39.0 after in round 2.

The `taa` pass went from 4.6 to 1.6 ms at every place, whatever is in view. `taa sharpen` stays at 0.8.

**Where the 4.6 ms went.** Variants of the pass at `meadow`, 1 s windows, one launch:

| Variant | `taa` | |
| --- | --- | --- |
| As it was | 4.6 | |
| No 3 × 3 moments (no clip box) | 2.2 | Shows the cost: the clip box is what keeps ghosts out |
| One history sample instead of Catmull-Rom's 16 loads | 3.4 | Softer in motion |
| Five-tap Catmull-Rom | 4.0 | Slightly softer |
| 3 × 3 colours loaded once a group, in group-shared memory | 4.2 | Same picture |
| 3 × 3 loads not repeated for the sample itself | 4.5 | Same picture |
| No moments, one sample | 1.5 | The floor of the pass |

So the arithmetic of the moments bounds it, not the texture reads that [lever 7](../research/nature-igpu-levers.md#2-the-levers) blamed. At 50% the four pixels of a block share their nine samples, so a thread a block does that arithmetic once instead of four times, and the full history filter can stay. A cheaper filter on top would save little and soften the picture: not taken.

**The same picture, but for roundings.** `TemporalAaTests` compares the two resolves after Frames of a turning camera before a tree. Over 29 Frames the mean difference was 0.00002 on the RTX 5090 and 0.00004 on the integrated GPU, of a range of 0 to 1, with at most two pixels past 0.01. Clips of `edge` and `close` standing, walking, strafing and turning are as sharp and as steady as before: the mean second difference between Frames moved by at most 0.06 of 255.

## The terrain's vertex loads

While the camera moves, the terrain's pre-pass places each vertex twice, in this Frame and in the last, for its motion. It now reads the vertex's three samples from the Tile Pool once and places it twice from them (`nodeVertexBefore` in `terrain-nodes.slang`, [#409](https://github.com/ShyRed/CaelithasEngine/issues/409)). Shading is as it was. The earlier try shared the loads in every pass and cost 0.4 to 0.5 ms standing ([the half terrain grid](nature-results-igpu-slices.md#the-half-terrain-grid)); this one costs nothing there.

Measured on 2026-12-25 on 4a1260d6 with both pre-passes in one build, switched between alternating segments: 5 s windows, two rounds, one launch a GPU, 1280 × 720 output. ms, p50 / p95, before → after:

| GPU, place | Round | GPU Frame | `EarlyDraw` | `SolidShading` |
| --- | --- | --- | --- | --- |
| Integrated, Low, `edge` walking | 1 | 25.81 / 28.03 → **25.19 / 27.01** | 3.74 / 3.86 → **3.13 / 3.22** | 3.23 / 3.38 → 3.25 / 3.38 |
| | 2 | 25.74 / 27.52 → **25.26 / 27.30** | 3.74 / 3.86 → **3.13 / 3.22** | 3.25 / 3.39 → 3.25 / 3.41 |
| Integrated, Low, `edge` | 1 | 24.26 / 24.64 → 24.26 / 24.60 | 2.69 / 2.72 → 2.70 / 2.72 | 3.12 / 3.23 → 3.12 / 3.22 |
| | 2 | 24.37 / 24.76 → 24.26 / 24.59 | 2.69 / 2.72 → 2.70 / 2.73 | 3.12 / 3.22 → 3.11 / 3.22 |
| Integrated, Low, `meadow` | 1 | 18.37 / 18.65 → 18.40 / 18.69 | 2.03 / 2.05 → 2.03 / 2.05 | 3.20 / 3.31 → 3.21 / 3.30 |
| | 2 | 18.35 / 18.65 → 18.37 / 18.64 | 2.03 / 2.05 → 2.04 / 2.05 | 3.21 / 3.30 → 3.20 / 3.30 |
| RTX 5090, High, `edge` walking | 1 | 3.40 / 4.14 → 3.34 / 4.19 | 0.31 / 0.35 → 0.29 / 0.32 | 0.19 / 0.26 → 0.19 / 0.25 |
| | 2 | 3.33 / 4.01 → 3.35 / 4.21 | 0.30 / 0.32 → 0.29 / 0.32 | 0.18 / 0.24 → 0.17 / 0.24 |
| RTX 5090, High, `edge` | 1 | 3.31 / 4.11 → 3.33 / 4.17 | 0.30 / 0.32 → 0.30 / 0.33 | 0.18 / 0.23 → 0.17 / 0.23 |
| | 2 | 3.33 / 4.13 → 3.40 / 4.21 | 0.30 / 0.32 → 0.33 / 0.35 | 0.18 / 0.23 → 0.18 / 0.28 |

- **Walking gains 0.6 ms** of `EarlyDraw` on the integrated GPU, 0.5 to 0.6 of the GPU Frame at p50. Without the `shadows` pass the Frame's p50 goes from 25.05 and 25.08 to 24.47 twice. The p95 of the GPU Frame moves with the shadow redraws, so its fall is not all this change's.
- **Standing is unchanged:** a still Frame skips the second placement, before as after.
- **The RTX 5090 is unchanged:** the rounds of one variant differ as much as the two variants do. One segment of each ran 0.07 ms slower over all passes.

**The same picture.** A test-only build walked and turned over rough ground, 7 Frames on each grid, textured and in the stand-in colours, with one pre-pass and then the other over the same poses. The motion, normals, material bytes and depth were the same bits in all 28 pairs of Frames on both GPUs. The Scene Target too, but for at most 3 bytes in some Frames on the half grid, and two walks with the same pre-pass differ there just as much. The shading draws' and the water's shaders, inlined and optimised, are the same SPIR-V instructions as before.

## Bloom

The down steps share their taps between texels, and the up steps' tent takes four bilinear taps instead of nine ([hdr-output.md](../design/hdr-output.md#post-passes), [#427](https://github.com/ShyRed/CaelithasEngine/pull/427)): 0.99 → 0.59 ms at every quality's settings on this GPU at 1280 × 720, with the same picture but for the sampler's rounding. The shared taps give 0.31 of it, the tent 0.09. Four taps in the final pass's own tent were 0.04 slower.

## Shadows in the forest

**Where 5.3 ms went:** cascade 0 drew every caster whole every Frame, swaying, cut out. At `interior`, without the coverage test it took 1.4 to 1.7 ms, and with the opaque Caster Levels, still every Frame, 1.2 to 1.3. Low now does three things ([shadow-cache.md](../design/shadow-cache.md#refresh)):

- **The nearest cascade is cached** like the others, its casters at rest: 0.2 to 0.3 ms on most Frames.
- **The sun steps by half a texel** instead of a quarter. The middle cascade's whole redraws, about 3 ms each, then come in fewer than one Frame of twenty. In a run without this step, the p95 was 33.1 instead of 30.9 at `interior` and 34.3 instead of 32.3 at `close`.
- **The cached maps scroll by 16 texels at once.** Turning at `close`, `shadows` took 4.9 ms by single texels, 0.9 by 16, and 0.6 by 32 or 64.

Measured on 2026-12-25 on 4ea83772 (with everything above) and this change in one launch, 6 s windows. GPU Frame, p50 / p95 / p99 / max, round 1, and round 2's p95. Turning is 6° a second.

| Place | Before | After | p95, round 2 |
| --- | --- | --- | --- |
| `edge` | 24.0 / 24.5 / 25.8 / 29.1 | 23.5 / 23.9 / 25.3 / 28.5 | 24.4 → 23.9 |
| `edge`, walking | 24.8 / 27.2 / 29.2 / 32.7 | 24.2 / 25.0 / 29.1 / 30.5 | 26.9 → 25.0 |
| `edge`, turning | 25.9 / 27.2 / 27.8 / 29.2 | 23.9 / 24.9 / 26.0 / 28.5 | 27.1 → 25.0 |
| `interior` | 35.3 / 38.1 / 40.3 / 40.9 | **30.2 / 31.2 / 33.9 / 36.1** | 38.1 → 31.0 |
| `interior`, walking | 36.5 / 39.7 / 41.6 / 42.2 | **30.9 / 32.8 / 35.2 / 37.5** | 39.7 → 33.1 |
| `interior`, turning | 39.0 / 40.2 / 42.2 / 42.6 | **30.9 / 32.7 / 34.4 / 36.1** | 39.8 → 32.8 |
| `close` | 37.3 / 40.4 / 42.4 / 43.2 | **31.4 / 32.3 / 35.2 / 36.8** | 40.7 → 32.3 |
| `close`, walking | 36.8 / 40.1 / 41.3 / 42.9 | **30.2 / 32.4 / 35.8 / 36.1** | 40.5 → 32.7 |
| `close`, turning | 40.5 / 42.5 / 44.4 / 45.6 | **31.5 / 33.1 / 35.0 / 37.2** | 42.0 → 33.6 |
| `meadow` | 18.0 / 18.3 / 18.8 / 20.1 | 17.6 / 17.9 / 18.2 / 20.1 | 18.3 → 17.9 |

**In these windows** every row is under 33.3 ms p95 but turning at `close`, on the line at 33.1 and 33.6. **The target is not reached everywhere in the forest:** the full measurement, with 10 s windows and separate launches (`nature-results-igpu-final.md`, [#434](https://github.com/ShyRed/CaelithasEngine/pull/434)), has these over it with this change, worse of two rounds: walking at `interior` 34.6, turning at `close` 33.7 at 6° a second and 35.9 at 60°, and Anime 34.5 at `interior` and 35.7 at `close`. Standing there in Photoreal meets it, at 31.2 and 32.5, and so does everything outside the forest.

**What it costs just after Play,** from the same measurement: the p95 of the first 20 s goes from 22.0 to 24.3 ms and the slowest Frame from 35 to 43 ms to 46 to 47, as the shadows are redrawn while content arrives.

**What it costs the picture,** in still air: brightness within 1% at `interior` and `close`; fewer and larger flecks of sun on trunks and ground, and one bush is less lit. `edge` and `meadow` look the same. In wind the shadows near the camera stand still while leaves and branches move. In clips the picture is as steady or calmer, standing, walking and turning.

## Foliage placed once an instance

The cull now works out once for each tree and bush what all its vertices share: its place, its turn and the wind on it, in this Frame and the last ([gpu-culling.md](../design/gpu-culling.md#placements)). **Every forest case meets 33.3 ms p95 with it,** the tightest with 1.3 ms to spare, and the picture is the same but for rounding.

**Where the time went.** Variants at `close` in Anime, 2 s windows, one launch, p50:

| Variant | GPU Frame | `FoliageDraw` | `FoliageShading` |
| --- | --- | --- | --- |
| As it was | 34.4 | 12.0 | 7.1 |
| Every triangle moved off the screen | 35.0 | 12.8 | 6.8 |
| No hull ([#433](https://github.com/ShyRed/CaelithasEngine/issues/433)) | 30.4 | 9.4 | 5.9 |
| No wind | 28.5 | 8.3 | 5.0 |
| No second placement for motion | 30.5 | 8.3 | 7.1 |
| The second placement reusing the first one's loads | 33.9 | 11.7 | 7.1 |

So the trees cost vertices, not pixels, and most of a vertex's work was its instance's. The hull costs 4 ms because it does that work again.

**Before → after,** measured on 2026-12-25 on 38fec124 with both vertex shaders in one build, switched between alternating segments: 10 s windows, two rounds, two launches. GPU Frame, ms:

| Place | Round | p50 | p95 | Max |
| --- | --- | --- | --- | --- |
| `interior` | 1 | 30.4 → 25.7 | 31.5 → **26.5** | 36.7 → 32.1 |
| | 2 | 30.4 → 25.8 | 31.7 → **26.9** | 36.6 → 32.1 |
| `interior`, walking | 1 | 30.8 → 26.0 | 33.5 → **27.7** | 39.3 → 35.9 |
| | 2 | 30.8 → 26.2 | 33.6 → **28.4** | 37.8 → 35.1 |
| `interior`, Anime | 1 | 33.5 → 27.1 | 34.6 → **28.1** | 39.5 → 33.1 |
| | 2 | 33.3 → 27.0 | 34.6 → **28.1** | 39.6 → 33.0 |
| `close` | 1 | 31.5 → 26.5 | 33.2 → **27.6** | 38.2 → 33.4 |
| | 2 | 31.5 → 26.6 | 33.1 → **27.7** | 38.3 → 33.4 |
| `close`, turning 6° a second | 1 | 31.5 → 26.7 | 34.1 → **29.3** | 37.9 → 33.7 |
| | 2 | 31.2 → 26.8 | 33.5 → **29.8** | 37.9 → 33.0 |
| `close`, turning 60° a second | 1 | 30.2 → 25.2 | 36.5 → **31.9** | 43.5 → 39.0 |
| | 2 | 30.5 → 25.4 | 36.8 → **32.0** | 40.6 → 40.0 |
| `close`, Anime | 1 | 34.9 → 28.1 | 36.4 → **29.2** | 41.8 → 34.7 |
| | 2 | 34.8 → 28.0 | 36.2 → **29.3** | 41.7 → 34.6 |

- **Passes at `close`,** p50: `FoliageDraw` 9.7 → 6.7 and `FoliageShading` 6.4 → 4.5; in Anime 12.4 → 7.9 and 7.2 → 4.6.
- **The slow Frames that are left** are the shadows': their p95 is 7 ms in the fast turn, as the cached maps scroll, and 1.4 to 4.2 elsewhere.
- **Outside the forest** nothing changes: `edge` 24.0 → 24.3 p95, walking there 25.2 → 24.9, `meadow` 17.9 → 18.0, one round of 4 s. Its trees are Impostors, which the cull does not place.
- **The RTX 5090 is unchanged:** 3.85 to 3.89 → 3.85 to 3.86 ms p50 at `close` on High, 3.70 → 3.68 there in Anime on Ultra. On High the p95 varied by up to 1.7 ms between rounds, either way round, with no pass that moved: about one Frame in 20 redraws shadows.

**The same picture.** The tests' tree, still, in the wind and with outlines, drawn by both vertex shaders: no pixel of 102,400 differs by more than 2 of 255 on the RTX 5090, at most 2 do on the integrated GPU. In the game at `close` in still air, screenshots of the two builds of the same TAA phase differ by a mean of 0.06 of 255 in Anime, and two of `main`'s own by 0.09 at least.

**No look change was needed,** so the hull's fade, the sharpening and the contact shadows stay as they were.

## What is left in the forest

Before the section above, which takes 5 ms off the foliage:

The largest passes at `close`, standing, p50, of a Frame of 31.3 ms: foliage draw 9.7 and shading 6.4, ground draw 2.8 and shading 4.0, TAA 1.6 and its sharpening 0.8, grass 0.7, output 0.7, bloom 0.6, contact shadows 0.5, atmosphere 0.5, sky objects 0.5, present 0.3, shadows 0.3. `interior` has 8.9 and 6.1 for the foliage and is otherwise alike.

- **Contact shadows off** saves 0.5 ms at `interior` and `close`, 0.3 at `edge`, and takes turning at `close` to 32.5 and 32.7. In the forest hardly a difference shows, but the grass at `edge` turns flat: the dark between its blades goes. Four steps instead of eight save 0.2. Kept as it is.
- **Sharpening** is the next pass whose cost is known: 0.8 ms everywhere.
- **Foliage** is half the Frame. [Trees at Low](nature-results-igpu-slices.md#trees-at-low) has what each of its levers gives.
