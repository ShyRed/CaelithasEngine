# CPU Scatter research (M3 slice 10)

Date: 2026-12-14. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory or judgement, re-verify; [V sim] measured by a throwaway script this session (not engine code; rerun in the slice).

Authoritative placement of trees, bushes and rocks per Surface Chunk by hash-priority thinning, for [procedural-content.md](../design/procedural-content.md#scatter). The GPU twin for visual-only Scatter is in [gpu-scatter.md](gpu-scatter.md).

## 1. Matern hard-core processes

- **Definitions** (Matern 1960, 1986) [S] https://arxiv.org/abs/1209.2566 (Teichmann et al. give both). Take a Poisson parent of intensity lambda and a hard-core distance R. Type I deletes every point that has any other parent within R. Type II gives each point an independent mark and deletes a point only if a neighbour within R has a lower (or higher: the direction is a convention) mark. Our hash priority is the mark.
- **Type II retention** for a Poisson parent [S] https://arxiv.org/pdf/1103.1598 : a point survives with probability (1 - e^(-lambda pi R^2)) / (lambda pi R^2), so the survivor intensity is (1 - e^(-lambda pi R^2)) / (pi R^2). It rises towards 1 / (pi R^2) as lambda grows. Type I keeps lambda e^(-lambda pi R^2) and is always sparser. Teichmann et al. state that their generalised type II always keeps more points than the matching type I [V] https://arxiv.org/pdf/1209.2566 (Remark 13).
- **Packing**: the largest type II density is 25 % of the plane, against 90.7 % for the hexagonal packing [V] https://people.math.aau.dk/~jm/Matern3.pdf (Fig. 4 caption). Matern type III is random sequential adsorption in the limit and packs far more densely (31 to 49 % in their runs) [V] same paper; the RSA jamming figure of about 54.7 % for disks is [S] https://www.lptmc.jussieu.fr/user/viot/ARTICLES/41.pdf (seen in search results only).
- **Relative radius** (Lagae and Dutre 2008, section 3 [V]: rho = disk radius over the largest possible radius for N points): dart throwing reaches about 0.75 [V] https://lirias.kuleuven.be/server/api/core/bitstreams/d96d7880-89c3-4122-925b-c7d53ec1fb98/content . Type II at 25 % is about 0.52 by the same definition [M, from the formulas above].
- **Jittered-grid parent**: no source found. [V sim] 400 x 400 cells, torus, full-cell jitter, uniform priority, one run:

| r (cells) | Poisson formula | Jittered grid | Nearest survivor, mean |
| --- | --- | --- | --- |
| 1.0 | 30.5 % | 35.9 % | 1.24 |
| **1.5** | **14.1 %** | **14.6 %** | **1.91** |
| 2.0 | 8.0 % | 8.1 % | 2.56 |
| 3.0 | 3.5 % | 3.6 % | 3.85 |

  So the Poisson formula holds within about 0.5 percentage points from r = 1.5 cells; below that the grid's regularity keeps more. Minimum survivor distance equalled r. For r = 1.5 the survivors cover 26 % of the plane with disks of radius r / 2. Measure again in the slice, with its real hash and mask.
- **Density masks**: a mask that keeps a candidate when its density beats a hash threshold scales lambda locally. Survivor density is then capped by the formula above, so the spacing, not the mask, sets the densest forest: at r = 1.5 cells, at most about 0.14 survivors per cell [M].

## 2. Blue-noise quality

- No source found on the radial distribution or spectrum of type II against dart throwing [M]. Lagae and Dutre give the dart-throwing spectrum as the reference: a ring at the principal frequency and low anisotropy [V] (their Fig. 3). Type II has the same hard core but a lower packing, so expect a weaker ring and a wider gap in the radial distribution [M]. The sim above shows a mean nearest distance of 1.27 r.
- For vegetation this is enough: the hard core stops overlapping canopies, and the irregular remainder reads as natural. Check by plotting the radial distribution of the real output, once, in the slice.

## 3. Horizon Zero Dawn (van Muijden, GDC 2017)

Slides read as text [V] https://www.guerrilla-games.com/media/News/Files/GDC2017_VanMuijden_GPUBasedProceduralPlacementInHorizonZeroDawn.pdf (the full text; tile sizes are in images and not stated).

- **Goals**: data driven, deterministic, locally stable, art directable. 500+ asset types, 100,000+ objects in the scene, about 250 us average busy GPU load.
- **Inputs**: World Data, 2D maps streamed in sections at 0.5 to 2 m per texel (placement maps 1 m, BC7), about 4 MB per km2. Artists combine them in a graph that is flattened into layers.
- **Per layer**: DENSITYMAP (mipmapped world data, scalable granularity), GENERATE, PLACEMENT. GENERATE is dither based and "responsible for collision": a precomputed tile of thresholds with an even spread and maximal 2D distance, scaled so that its distance equals the footprint. One sample per thread: range test, threshold test, position, normal. About 10 us; PLACEMENT (basis, bounds) about 7 us.
- **Between layers**: layers with different footprints need a read-back and dependencies. Layers with the same footprint use layered dithering: two values in the density map and a two-sided threshold test, so they cannot collide and need no flush.
- **Contrast**: HZD thins by a fixed pattern and a threshold, not by neighbour priority, and solves cross-footprint exclusion with a dependency. Our CPU chain (section 6) is that dependency, made local by recomputation.

## 4. Ghost of Tsushima

- Sucker Punch's streaming talk [V] https://media.gdcvault.com/GDC+2021/ghost_streaming_gdc2021.pdf budgets about 2,500 trees per forest tile and 10,000+ instances with bushes and flowers, on 100 m tiles, and lists "chained randomized placement" in Maya and in-engine painting. It gives no placement algorithm for trees.
- The grass talk is GPU-only [S] https://jairsantana.com/posts/grass/ . Nothing public found on tree spacing.

## 5. Other shipped approaches

- **Far Cry 5** (GDC 2018): offline in Houdini, biome recipes by water, cliff and altitude, rebuilt nightly; no spacing algorithm published [S] https://tools.engineer/gdc2018-procedural-world-generation-of-far-cry-5 .
- **UE5 PCG Self Pruning**: removes points whose bounds overlap; "Large to Small" keeps the larger bounds first, "All Equal" ignores size. It is an order-based greedy prune over bounds, not a hash-priority rule [S] https://zhuanlan.zhihu.com/p/31901026310 (community notes; Epic's reference page did not load). Randomisation is an option [M].
- **Witcher 3**: not checked.

## 6. Neighbourhood reach

- **Parallel tiled Poisson disk** (Wei 2008): the grid cell diagonal equals r so a cell holds at most one sample; a candidate checks the cells within a fixed window, 5 x 5 in 2D (5 x 5 x 5 in 3D); cells of one phase group lie at least r apart and run at once [S] https://www.liyiwei.org/papers/sample-siga10/paper.pdf (Bowers et al., restating Wei 2008; Wei's own paper did not load). Cell size r / sqrt 2 gives ceil(r / c) = 2 cells: the same rule as ours.
- **Our rule, confirmed**: a survivor test needs every candidate within r, so a chunk needs ceil(r / c) cells beyond its edge. A candidate's priority and position depend only on its own hash, so type II needs no deeper chain within one layer.
- **Correction for layers**: with exclusion distance e, a layer-2 candidate q is tested against layer-1 survivors within e, and each of those needs layer-1 candidates within r1. If an excluded candidate still suppresses neighbours, a chunk needs layer-1 candidates out to e + r1 plus layer-2 candidates out to r2. If excluded candidates are dropped before the layer-2 thinning, as in section 1's mask rule, a neighbour q' within r2 of q must itself be tested, so the layer-1 reach grows to r2 + e + r1. Layer 3 adds r3 + e3 on top again. Decide the order once and write it down. Reach in cells is that sum divided by c, rounded up [M, derived].
- **Masks** that read only the candidate's own position add no reach; a slope mask reads heights one sample either side. Neighbours across a cube-face edge need the other face's lattice [M].

## 7. Recommendations for slice 10

1. Keep Matern II with hash priority; budget survivors from (1 - e^(-lambda pi r^2)) / (pi r^2) and expect about 14.6 % at r = 1.5 cells and full density.
2. Treat 25 % packing as the cap: spacing sets the densest forest, masks only thin it.
3. Fix the exclusion order once. Before thinning, excluded candidates never suppress neighbours, but the reach grows to r2 + e + r1; after it, the reach stays e + r1. Slice 10 chose after (section 8). Keep the total in cells as a constant per layer.
4. Test the output with one property test (minimum distance equals r, no candidate lost across chunk edges) and one golden.
5. Measure the radial distribution once; a blue-noise claim has no source.

## 8. Design and results (slice 10)

Measured by the slice in engine code [V]; the reasoning is [M, derived].

- **Lattice stretch.** S2's quadratic projection composed with the gnomonic map stretches a face's `s, t` lattice by a smallest singular value of 8/9 (exactly at the face corners) to 4/3 (mid-face) per unit of `s`; the largest is 1.72, so cells are up to 1.94 times longer one way than the other. The area element runs from 8√2/9 (S2's minimum) to 2.64, a ratio of 2.10. The smallest stretch changes by at most 2.67 per unit of `s`. Measured on a 4001² grid.
- **Spacing in metres.** A geodesic of length L maps back into the lattice as a curve no longer than L / σ_min, so lattice distance × σ_min bounds the true distance from below. Each Node takes σ_min over its corners, less 3 × 1.5 Node sides of slope, which covers every pair it compares. Cells are sized so the spacing is at most two of the smallest cells; mid-face it is about 1.3.
- **Face edges.** The neighbouring face's lattice folds across the edge as an isometry, so integer offsets and fixed-point positions compare exactly from both sides. Breaking the fold's offset turn made the edge and corner property tests fail (2.76 m between trees spaced 3 m).
- **Cube corners.** Three faces meet, so each face's chart around a corner misses a quarter. A geodesic between two faces that crosses the third face's whole 120° sector is at least as long as either endpoint's distance from the corner, so when only one face keeps candidates within the spacing of a corner, no pair goes unchecked. A probe of 4 corners × 40 Seeds at 1.5 m found no violation even without the rule, because near a corner the lattice is stretched more along its edges than σ_min assumes; the rule stays because it is proven.
- **Exclusion after thinning.** An excluded survivor still suppresses its own layer, so a layer's halo is the later layers' clearance and halos, not a chain of spacings. The cost is slightly fewer bushes next to trees.
- **Clearance across lattices.** Both points scale to 2^-20 / (cells × earlier cells) of a Node, so the squared clearance grows with both layers' cells: 0.15 m moss clearing trees by 12 m passes 2^63, and a saturating 64-bit limit cleared a square. It compares in 128 bits: the farthest moss dropped mid-face fell from 1.64 to 1.19 times the clearance, the rest being the lattice's stretch.
- **Biomes**: terrain has none yet, so the masks are density, altitude and slope.
- **Forest** (Earth radius, level 17, 76 m Nodes): trees 3 m (28 cells per Node side), bushes 1.5 m at density 0.4 with 1 m clearance (57), rocks 2 m at 0.1 with 1.5 m (43). Per hectare over 3 × 3 Nodes: mid-face 377 trees, 1,062 bushes, 60 rocks (one Node: 160, 443, 21); at a face edge's middle 250, 903, 73; at a cube corner 208, 728, 61. The trees sit at Matérn II's cap, so the stretch's anisotropy shows: an anisotropic spacing per Node would even it out.
- **Cost** (Bench, Release, shared machine, noise about 44 %): `Scatter.ForestNode` 0.60 ms, `Scatter.ForestNodeCorner` 0.52 ms, 0 B. Building the 3 × 3 ground is not included: a caller walking Node by Node builds about three Surface Chunks a step.
