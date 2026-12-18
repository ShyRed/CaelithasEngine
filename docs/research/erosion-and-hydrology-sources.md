# Erosion and hydrology: sources and detail

Companion to [erosion-and-hydrology.md](erosion-and-hydrology.md). Tags as there: [V] read at the source this session, [S] abstract, search summary or secondary, [M] memory, [calc] computed here.

## Erosion methods compared

| Method | What it is | Cost and determinism | Fit | Tag |
| --- | --- | --- | --- | --- |
| Thermal (Musgrave et al. 1989) | Move material to a lower neighbour when the slope exceeds a talus angle; O(n) | Deterministic as a gather from a copy (Jacobi), never in place | Does nothing at 10 km cells (main note, section 2); useful at 10 to 100 m cells | [S] [SIGGRAPH](https://dl.acm.org/doi/abs/10.1145/74334.74337) |
| Grid hydraulic (Mei et al. 2007) | Virtual-pipe shallow water plus sediment capacity in GPU textures | Gather passes; interactive rates, no numbers on the page | Visual detail only | [V] [abstract](https://evasion.inrialpes.fr/Publications/2007/MDH07/) |
| Droplet (Beyer 2015) | Each drop runs downhill with inertia, capacity, deposition, evaporation and a brush radius | Drops write to one map, so order matters; parallel runs do not repeat | Small areas, chunk detail | [S] [thesis page](https://www.firespark.de/?id=project&project=HydraulicErosion) |
| Stream power | Graph over receivers, not grid physics | O(n) per step | The body map | [V] FastScapeLib |
| Glacial (Cordonnier et al. 2023) | Learned ice flow plus multi-scale advection: U valleys, hanging valleys, fjords | Heavy | Parametric stand-in | [S] [SIGGRAPH history](https://history.siggraph.org/learning/forming-terrains-by-glacial-erosion-by-cordonnier-jouvet-peytavie-braun-cani-et-al/) |

What breaks determinism [S] ([GPU erosion write-up](https://makeitshaded.github.io/terrain-erosion/)): float atomic adds (addition is not associative), droplets racing on one map, unordered priority queues. Deterministic routes: gather instead of scatter, fixed-order reductions, integer or fixed-point sums, one owner thread per tile. One GPU write-up used integer buffers and could only erode amplitudes above a metre.

## Runtime hydrology in games

| Game | What it does | Tag |
| --- | --- | --- |
| Timberborn | 2D virtual-pipe water over tiles, a depth per tile, ticks "every couple hundred ms"; dams regulate flow between tiles, floodgates can be partly open; current derived from water moved between ticks | [V] [Game Developer](https://www.gamedeveloper.com/design/deep-dive-timberborn-s-water-mechanics) |
| Cities: Skylines | Water fills basins and flows downstream; sources and sinks change the level; dams act as a threshold | [S] [wiki](https://skylines.paradoxwikis.com/Water) |
| From Dust | Grid fluid and lava on a fixed island map | [M], no source checked |

## Sources

| Source | Used for | Tag |
| --- | --- | --- |
| Cordonnier et al. 2016, CGF 35(2), DOI 10.1111/cgf.12820, [abstract](https://perso.liris.cnrs.fr/apeytavi/website/publication/hal-01262376/), [PDF](https://www.cs.purdue.edu/cgvlab/www/resources/papers/Cordonnier-Computer_Graphics_Forum-2016-Large_Scale_Terrain_Generation_from_Tectonic_Uplift_and_Fluvial_.pdf) | Uplift map, stream graph, kernel blending; convergence after about 200 time steps | [V] abstract; steps [S] search snippet; timing table not read (PDF over fetch limit) |
| Braun and Willett 2013, Geomorphology 180-181, DOI 10.1016/j.geomorph.2012.10.008 | Implicit O(n) solver ([Semantic Scholar](https://www.semanticscholar.org/paper/A-very-efficient-O(n),-implicit-and-parallel-method-Braun-Willett/7620ee44d1e31a198790b2d86979c5be62d528ed)) | [S]; title and claim [V] in FastScapeLib references |
| [FastScapeLib docs](https://fastscape.org/fastscapelib-fortran/) | Equation terms, p exponent, Newton for n ≠ 1, Mountain example (400², 100 steps, 90 to 100 s) | [V] |
| Schott et al. 2023, ACM TOG 42(5), DOI 10.1145/3592787, [project](https://aparis69.github.io/public_html/projects/schott2023_Uplift.html) | Uplift authoring, interactive erosion | [V] abstract; 80 to 600 m cells [S] search summary; timings not read |
| Schott et al. 2024, [Terrain Amplification using Multi-scale Erosion](https://dl.acm.org/doi/abs/10.1145/3658200) | Option D | [S] title |
| Galin et al. 2019, CGF 38(2), [EG library](https://diglib.eg.org/items/47f03175-46e8-44e8-94ef-663bef354d1c) | Survey | [S] |
| Hergarten 2021, [ESurf 9](https://esurf.copernicus.org/articles/9/1239/2021/) | Common exponents m = 0.5, n = 1 | [S] |
| Barnes, Lehman, Mulla 2014, DOI 10.1016/j.cageo.2013.04.024, [arXiv 1511.04463](https://arxiv.org/abs/1511.04463) | Priority-Flood complexity, 37.2 % maximum speed-up (16.8 % mean) of the improved variant, total-order tie-break, breaching | [V] full text |
| Cordonnier, Bovy, Braun 2019, [ESurf 7, 549](https://esurf.copernicus.org/articles/7/549/2019/) | Basin-graph routing; carving cuts a narrow trench, filling spreads erosion star-like; on 16,384² (Xeon Silver 4110) Priority-Flood+ε was slower with few minima, faster with many | [V] |
| Barnes, Callaghan, Wickert 2021, [ESurf 9, 105](https://esurf.copernicus.org/articles/9/105/2021/); Part 2 [ESurf 8, 431](https://esurf.copernicus.org/articles/8/431/2020/) | Depression hierarchy, Fill-Spill-Merge: water fills a depression, spills over its sill, merges with the neighbour when both are full | [S] |
| Jain et al. 2024, [FastFlow](https://www-sop.inria.fr/reves/Basilic/2024/JKGFC24/) | GPU routing: 5× flow routing, 34 to 52× depression routing on 1024² | [V] abstract |
| Tarboton 1997, [WRR 33(2)](https://agupubs.onlinelibrary.wiley.com/doi/abs/10.1029/96WR03137) | D8 sends all flow to one neighbour (grid bias); D-infinity splits it between two by facet slope, with no single channel | [S] |
| Génevaux et al. 2013, ACM TOG 32(4), [PDF](https://perso.liris.cnrs.fr/eric.galin/Articles/2013-river-networks.pdf) | Rosgen classes, braided near coasts, deltas at high-flow mouths; network only subdivides upstream, so no deltas or oxbows | [V] text |
| Derzapf et al. 2011, [project page](https://cg.cs.uni-bonn.de/publications/derzapf-2011-river) | Whole planets with river networks "within seconds"; adaptive refinement during fly-throughs | [V] abstract |
| Davis 2026, [Plate-Local River Generation, arXiv 2610.00301](https://arxiv.org/abs/2610.00301) ([HTML](https://arxiv.org/html/2610.00301v1)) | Exact distance to segments, monotone heights, 0 of 1,450 segments rise, 122 B a segment, no spatial index, 1.13 vs 0.27 µs a sample on an Apple M4 Max (stated as observational) | [V] HTML read |
| Leopold and Maddock 1953, [USGS PP 252](https://pubs.usgs.gov/pp/0252/report.pdf) | Exponents: downstream 0.5, 0.4, 0.1; at a station 0.26, 0.40, 0.34 (20 sections, Great Plains and Southwest) | [S] (403 on fetch; values agree across citing papers) |
| Moody and Troutman 2002, ESPL | Width ≈ 7.2 √Q (m, m³/s; Q near bankfull) from 226 rivers worldwide | [S] via citing papers |
| Leopold and Wolman 1960, GSA Bull. 71, [PDF](https://bpb-us-e1.wpmucdn.com/blogs.uoregon.edu/dist/5/10896/files/2015/04/Leopold_Wolman_1960-1wypmnk.pdf); [NCHRP 533](https://www.trb.org/publications/nchrp/nchrp_rpt_533.pdf) | Meander wavelength 10.9 W^1.01, = 4.7 times bend radius, so radius about 2.3 W | [S] |
| Dai and Trenberth 2002, [J. Hydrometeorol. 3](https://journals.ametsoc.org/view/journals/hydr/3/6/1525-7541_2002_003_0660_eofdfc_2_0_co_2.xml) | Continental discharge 37,288 km³ a year, excluding Antarctica and Greenland | [S] |
| Musgrave, Kolb, Mace 1989 | Thermal erosion | [S] |
| Mei, Decaudin, Hu 2007 | Virtual-pipe GPU erosion | [V] abstract |
| Cordonnier et al. 2023 | Glacial landforms | [S] |
| Repo: `docs/design/terrain.md`, `water.md`, `universe.md`, `docs/research/cube-sphere-terrain.md` | Engine context, S2 quadratic mapping, area ratio 2.1 | [V] |

## Numbers used

| Number | Value | Basis |
| --- | --- | --- |
| Cell size at 1024 per face | 10,008 km ÷ 1024 = 9.8 km | [calc] |
| Runoff | 37,300 km³ a year over about 1.35 × 10⁸ km² of ice-free land ≈ 0.27 m a year | [calc] from [S] Dai and Trenberth; land area [M] |
| Discharge per cell | 0.27 m × 96 km² ≈ 2.6 × 10⁷ m³ a year ≈ 0.82 m³/s | [calc] |
| Cells for a river of width W | Q = (W ÷ a)², cells = Q ÷ 0.82; a = 7.2: 10 m ≈ 2 cells, 100 m ≈ 235 cells, 1 km ≈ 23,500 cells; a = 3: 10 m ≈ 14, 100 m ≈ 1,350 | [calc] |
| Talus step per cell | tan 30° × 9.8 km = 5.7 km | [calc] |
| FastScape example rate | 95 s ÷ (400² × 100) ≈ 6 µs a cell-step | [calc] |
| Cells in the map | 6 × 1024² = 6.29 M | [calc] |

## Not verified

Cordonnier 2016 and Schott 2023 timings (PDF too large or blocked); Mei 2007 frame rates; the USGS PP 252 original (403); Génevaux 2013 timings; From Dust internals; what FastScape's Mountain example spends its time on (deposition, diffusion and iteration count are unstated).
