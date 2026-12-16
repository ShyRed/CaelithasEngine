# Forest review: what to fix before measuring M3's exit criterion

Date: 2026-12-16. Slice 23 ([m3-slices-forest.md](../plans/m3-slices-forest.md)) measures M3's exit criterion: a GPU Frame of at most 2.5 ms at p95, at most 8M triangles and at most 2,000 indirect commands, on the local RTX 5090 at 1080p, Photoreal, High. Its first runs were about twice over budget. Watching them, the maintainer raised five concerns. This review asks, for each, what the code does, what shipped games and the literature do, and when to fix it:

- **(a)** before slice 23's final measurement, because it changes what is measured;
- **(b)** soon after M3;
- **(c)** in a later milestone of the [roadmap](../design/roadmap.md).

Details and sources:

- [forest-review-terrain.md](forest-review-terrain.md): topics 1 and 2, with a CPU probe of the terrain's real deviation per level.
- [forest-review-foliage.md](forest-review-foliage.md): topics 3 to 5.

Tags: [V] read this session, [S] secondary source, [M] memory, [calc] our arithmetic or probe, [A] analysis.

## Slice 23's numbers this review used

[V] From slice 23's local runs (not committed): High, 1080p, a 30 s walk into the forest.

| Run | GPU p50 / p95 | Triangles p50 (terrain) | Early draw | Foliage draw |
| --- | --- | --- | --- | --- |
| Baseline | 5.8 / 7.2 ms | 10.4M (4.7M) | 2.25 ms | 2.26 ms |
| Terrain pixel error 16 | 4.7 / 6.1 ms | 7.3M (2.6M) | 1.63 ms | 1.98 ms |
| MSAA off | 3.5 / 4.6 ms | 9.6M (4.7M) | 1.10 ms | 1.61 ms |

On the meadow start, terrain was 5.4M of 5.9M triangles. MSAA off there took the early draw from 2.6 to 0.9 ms.

## Verdicts

| # | Concern | Diagnosis | Verdict | Effort | Expected gain |
| --- | --- | --- | --- | --- | --- |
| 1 | Dense triangles on flat terrain | **Missing feature.** Error is the level's spacing, not measured deviation, so flat ground refines like rough ground. On this terrain level 17 is within 1 mm of the truth, yet level 20 is drawn near the eye. | (a) | 2 to 3 days (stopgap: 16 px for the run, documented) | About half the terrain triangles, which are about 45% of all on the walk. At least the 16 px run's 1.1 ms p50, without its loss on rough ground. Likely cuts MSAA's cost too |
| 2 | A rock floated; buildings later | **Not terrain LOD.** The drawn levels near the eye differ from the placement level by at most 1 mm here. A footprint on a slope floats on its downhill side. | (b) slope-aware sink; (c) M7 ground pads | 0.5 day; M7 | No floating rocks; a sound pattern for buildings |
| 3 | Sparse grass, no grass shadows | **Untuned plus missing.** Density is the Recipe's 0.3 m hard core, about 50 blades/m² at most. Receiving sun shadows works. Casting and contact shade are missing by design. | (a) decide density; (b) root darkening, grass-coloured ground, contact shadows | a decision; 0.5 to 5 days | Reads dense at no triangle cost; contact shade |
| 4 | Trees with few leaves | **Untuned content plus one design flaw.** Each card is one 0.15 m leaf, leaves grow only near tips, and Levels 1 to 3 show one leaf scaled up. Most trees in view draw at Levels 1 to 3. The budget is fine. | (a) | 2 to 3 days, Generator Version bump | Trees read full at every level. Changes foliage cost both ways |
| 5 | Pixelated foliage close up | **Content plus a missing feature.** Sub-pixel single leaves, a screen-space dither on the single-sample path that nothing averages, and no TAA. Mips and fades are fine. | (a) the content fix and the AA choice; (b) threshold at one sample, then TAA | as 4; 0.5 day; 1.5 to 2 weeks | Most of the close pixelation now; TAA lets MSAA's 2.3 ms go |

## Should slice 23 pause its final measurement?

Yes. Keep running experiments, but take the exit criterion's numbers after these land:

1. **Terrain error.** Either the measured error, or at least the documented 16 px stopgap.
2. **Tree leaf clusters.** Sparse crowns flatter the foliage pass, and fuller ones will cost more fragments.
3. **The AA choice for High.**
   - MSAA 4× alone is about 2.3 ms. That is nearly the whole budget, which is itself scaled from the mid-range card.
   - It is cheaper once terrain triangles shrink, so re-measure it after item 1.
   - Then measure High as shipped: probably MSAA off, with the aliasing recorded as a known gap until TAA.

Grass density is a decision, not a build: set it before the run. Topics 2 and the (b) items do not move GPU time. If M3 must close sooner, record today's numbers as interim content and say which items are pending.

## Briefs for the (a) items

### A1. Measured terrain error (small separate session)

- **Goal:** split terrain Nodes by their measured deviation from the true surface, not by sample spacing.
- **Where:** `DetailView.NodeError` and its callers (`DetailSelector`, morph ends, `TerrainStreamer.Priority`); the Surface Chunk build in `CaelithasEngine.Universe`/`Procedural`; Tile data.
- **What:**
  - Per Node, δ = max(own, tail). "Own" is max |second difference| / 8 over the 65 × 65 lattice, computed when the chunk is built. "Tail" is Σ A_k · min(2, (s / λ_k)²) over the octaves finer than the spacing, from the Recipe.
  - The cheapest first step is a per-level table from the spectrum.
  - Skirts keep the spacing depth.
  - Within the Scatter's reach, hold δ to 2 px or floor at the placement level (17), so objects stay grounded.
- **Tests:**
  - A property test: the drawn grid is within δ of `Surface.Sample`.
  - One behaviour test: a flat Recipe selects coarser Nodes than a rough one.
  - Refresh the terrain goldens.
  - Update [terrain-rendering.md](../design/terrain-rendering.md) and, if it changes a decision, an ADR.
- **Done:** slice 23's walk shows terrain triangles about halved at 8 px, with no visible pop.

### A2. Leaf clusters (small separate session, Preview tool)

- **Goal:** trees read full at every Detail Level.
- **What:**
  1. The leaf template draws each atlas cell as a twig of 5 to 12 leaves (broadleaf, birch) or a needle spray (conifer), at about 50% coverage.
  2. Card size follows the cluster's leaf area.
  3. Merged cards at Levels 1 to 3 use a dense cell, not their first member's leaf.
  4. `Leafy` admits limbs up to about 10× the tip radius.
- **Versioning:** tree Version 2 to 3, the Preview sheets and goldens in the same change, and a `!` commit.
- **Done:**
  - The Preview contact sheet reads as full crowns at Levels 0 to 3.
  - Each level's silhouette stays within 15% of Level 0.
  - Slice 23 re-measures its foliage pass.

### A3. AA for the budget (slice 23)

- Re-measure MSAA 4× against off after A1.
- Pick High's setting from the result and the scaled budget, and record the foliage aliasing as a known gap.

## Where the (b) items go

They belong in a short rendering follow-up after M3, before M4 starts, added to the roadmap's Carried over table as M4 rows:

- TAA with motion vectors, including wind sway;
- sun contact shadows;
- the single-sample threshold;
- grass root darkening, grass-coloured ground and canopy thinning;
- slope-aware sinks.

[forest-review-foliage.md](forest-review-foliage.md) gives each item's effort.
