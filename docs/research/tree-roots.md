# Tree roots research (CaelithasEngine) - 2026-12

Date: 2026-12-16. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. [calc] = our arithmetic, [A] = analysis.

Scope: a root flare (trunk widening near its base) and a few surface roots or buttresses on the tree **Generator**, so the trunk meets sloped ground in a natural way. The skeleton and mesh are in [flora-generators.md](../design/flora-generators.md). Species figures for conifers, birch and oak are thin: no fetched source gave a flare ratio, so those are [M] or [A].

## 1. Real trees

**Findings**
- [V] A tree has 5 to 15 or more primary structural roots from the root collar. They leave obliquely downward and turn horizontal a short way from the trunk. The zone of rapid taper is about 1 to 2 m from the trunk on large trees. Temperate trees have modest vertical (buttress-like) thickening of these roots, tropical trees much more. https://auf.isa-arbor.com/content/36/4/149 (Day et al., Arboriculture & Urban Forestry)
- [S] Danjon et al. (2005) define the zone of rapid taper as roots within 2.2 x DBH of the trunk. Roots there are thick; by 2 to 3 m they are often 2 to 5 cm across and taper to 10 to 20 mm. Both via the Day et al. search summary above, not read at source.
- [S] Older literature gives 4 to 11 major woody roots per tree, and the largest 5 laterals carry about 80% of root cross-section. Same search summary.
- [V] Planting guides put the top root and the flare within 2 inches (5 cm) of the soil surface, and structural roots no deeper than 3 inches at 4 inches from the trunk. So on healthy open-grown trees the flare is visible and roots run shallow. http://hort.ufl.edu/woody/root-ball-dimensions.shtml (Gilman, UF/IFAS) and https://csfs.colostate.edu/wp-content/uploads/2022/06/How_to_Properly_Plant_a_Tree_CSFS-v1.pdf
- [V] Buttress roots: 500 buttressed trees in a Hainan forest had 1 to 7 buttresses, and 69.57% had 3 to 5. A buttress counted if longer than 20 cm. Trees averaged 28.5 cm DBH. The paper gives no heights. https://www.frontiersin.org/journals/plant-science/articles/10.3389/fpls.2025.1538583/full
- [V] Buttresses reach up to 9 m tall, occur on shallow-rooted trees in nutrient-poor tropical soils, and are larger on the side away from canopy stress. https://en.wikipedia.org/wiki/Buttress_root (Wikipedia, so [S] grade). Another summary reports buttress height grows faster than tree size and that buttress count does not rise with DBH (Kibale study, via search summary only).
- [S] Butt swell in Scots pine: the height of the swelling and the taper curve's turning point vary widely, typically 0.2 to 0.3 of tree height. Silva Fennica, mixed pine and birch stands (search summary; https://silvafennica.fi/volume/44/8 not read). This looks like the whole lower-stem curve, not just the visible flare.
- [S] Taper models add a base-flare term because annual wood is thicker near the base. dyntaper vignette: https://cran.r-project.org/web/packages/dyntaper/vignettes/dyntaper.pdf (search summary).
- [M] Visible flare on temperate broadleaves (oak, beech) is roughly 1 to 2 trunk diameters tall, and the ground-level width is about 1.3 to 2 times the trunk width above it. Conifers flare less and more evenly. Birch and aspen are slim with low, weak flare. Plantation spruce on shallow soil can show shallow plate roots. None of this was verified.

## 2. How tools model it

**Findings**
- [V] SpeedTree Modeler has a Flares displacement on branches. It "simulates the bottom of a trunk expanding into the root system". Properties: Number, Balance (even to random spacing), Width (radial spread), Length (reach beyond the base radius), Height (how far up the spine), Radius (maximum displacement as a multiple of branch radius), Pinch, Noise scale, Angle, Seed. https://docs.speedtree.com/doku.php?id=spine_generator and https://docs.unity.com/en-us/speedtree-modeler/10/branch-generator-properties (property list from the search summary; Unity page defines Radius, Height, Pinch).
- [V] SpeedTree roots are ordinary branches: Gravity pulls them down, and a Timing option that starts a child with its parent suits roots. Same Unity page.
- [S] Blender's Sapling add-on has a Root Flare setting (a radius multiplier for the base), Base Splits, Taper and Trunk Height. The 2011 original did not flare. It has no root branches. https://github.com/abpy/improved-sapling-tree-generator/wiki (search summary). Described only; no code used.
- [V] Weber and Penn (1995) flare the trunk with an exponential: only the lowest eighth of the trunk is touched, and the factor grows fast toward the ground. They add lobes with `1 + depth * sin(lobes * angle)`. Preset Flare values run 0.6 (aspen) to 1.2 (black oak); aspen uses 5 lobes at depth 0.07. They have no roots. https://courses.cs.duke.edu/cps124/fall01/resources/p119-weber.pdf
- [S] "Parametric Modeling of Trunk-Root Junctions Using Astroidal Expansion Geometry" (SciTePress 2011) says tree models mostly ignore the trunk base and proposes an astroid-shaped cross-section for it. Abstract only: https://www.scitepress.org/papers/2011/33249/33249.pdf
- [S] Bloomenthal (1985) uses non-circular trunk cross-sections and blobby joins. "Clasping Trees" (Eurographics) grows roots over meshes by space colonisation, which would suit terrain contact. Both via search summary.

## 3. Mesh notes for games

**Findings**
- [A] Lobed cross-section: scale each ring vertex by `1 + a(z) * lobe(theta)` where `lobe` is a sum of narrow bumps, one per root, centred on the root azimuth. Take `a(z)` from the flare curve (largest at the ground, zero at flare height). This keeps one ring grid, with no stitching and no extra draw.
- [A] Surface roots as separate tubes need rings of other side counts. Give each root a low side count (4 to 6), start it inside the trunk (centre at the trunk surface, radius below the lobe) so the join hides in the trunk, and sink its far end below ground. A cap is not needed below the terrain.
- [A] UV: keep `u` as a fixed number of bark tiles around the ring (not arc length), and set `v` from arc length along the surface. Then lobes stretch bark sideways only a little and the flare does not smear it. This matches the ring-grid layout in flora-generators.md, section 1.
- [A] Normals: compute from the lobed ring, then blend each root's first rings toward the trunk normal over a short span. This is cheaper than welding and hides the seam. Wind weight stays 0 at the base, as in the existing Wind Word.

## 4. Implications for the tree Generator

All values are [A], drawn from the findings above. Tune by eye on slopes.

| Parameter | Broadleaf | Conifer | Birch | Notes |
| --- | --- | --- | --- | --- |
| Flare strength (extra radius at ground, share of trunk radius) | 0.35 (0.2 to 0.6) | 0.2 (0.1 to 0.35) | 0.12 (0.05 to 0.25) | Weber-Penn presets give 0.6 to 1.2 on a different curve [calc: not directly comparable] |
| Flare height (x trunk radius) | 3 (2 to 5) | 3 (2 to 4) | 2 (1.5 to 3) | Curve: exponential-like, zero at the top |
| Root count | 5 (3 to 7) | 4 (3 to 6) | 3 (2 to 4) | Within the 4 to 11 literature range, only the visible ones |
| Root length (x trunk radius) | 4 (2.5 to 6) | 3 (2 to 5) | 2.5 (1.5 to 3.5) | Real zone is 1 to 2 m, about 2.2 x DBH |
| Root start radius (share of trunk radius) | 0.45 | 0.35 | 0.3 | Tapers to about 0.1 at the tip |
| Sink depth (x trunk radius) | 0.5 (0.3 to 1) | 0.4 | 0.3 | Far end below local ground, so slopes hide it |
| Buttress chance (tall, plate-like root) | 0.1 | 0.05 | 0 | Tropical presets: 1.0, 3 to 5 buttresses, height 3 to 6 x trunk radius |

- [A] Space roots evenly with a random jitter of about 25% of the gap. On slopes, bias length 1.3x and height up on the uphill side, which is where buttresses grow.
- [A] Deterministic: take root azimuth, length and count from the Recipe seed only, per ADR 0006. A change in output bumps the Generator version.
- [A] Cost: one lobed ring grid plus 3 to 7 tubes of 4 to 6 sides by 3 to 4 rings is under about 150 vertices. Drop the root tubes first at lower Detail Levels and keep the flare.

## 5. What was built, and where it departs

- [A] Built as `TreeRoots` with a round flare, not lobes: the trunk's 8, 6, 4 and 3 sides cannot hold one bump per root, and root tubes that start inside the flare give the lobes instead. Profile `F (1 − d/H)²`, a straight cone below the ground ([flora-generators.md](../design/flora-generators.md#trees)).
- [A] Defaults were raised by eye from section 4 in Blender close-ups: flare 0.5, 0.3 and 0.2 (broadleaf, conifer, birch), start radius 0.45, 0.45 and 0.4, conifer length 3.5. Section 4's values made the flare and roots hard to see at Level 0.
- [A] Sink depth is 1 trunk radius, not 0.5: the foot must cover the slope across its widest ring, `atan(depth / (1 + F))`, 34° by default. Each root's tip sinks in proportion to its reach. A root path shallow enough to show on flat ground cannot also stay under a 30° downhill slope: there the thick part near the trunk shows, as eroded roots do, while the thin end is already under.
- [A] As section 4 suggests, root tubes stop at Level 1; Levels 2 and 3 keep the flare. A tree's bounds and sphere hold only what is above the ground, so the buried foot and roots do not push its Detail Level switches out or thin its Impostor's texels.
