# Leaf Generator: venation, margin, optics and colour for N5a

Date: 2026-12-17. Research for slice N5a, building on [nature-leaf-reference.md](nature-leaf-reference.md) (N0a: size, aspect, petiole, vein-pair targets) and [visual-foundation-generators.md](visual-foundation-generators.md) section 2. Tags as there: [V] read this session from the primary source, [S] secondary or search summary, [M] memory, [calc] our arithmetic, [A] analysis.

Species: `Broadleaf` is European beech (*Fagus sylvatica*), `Birch` is silver birch (*Betula pendula*), `Conifer` is Norway spruce (*Picea abies*, brief notes only).

## 1. Venation

### Runions et al. 2005 [V]

The model grows veins toward auxin sources inside a growing blade. Source: Runions et al., SIGGRAPH 2005, read from a web.archive.org copy of the authors' PDF.

- **Sources:** dart-thrown at least a **birth distance** `bs` from other sources and `bv` from vein nodes (`bs = bv`), after every growth step; darts per unit area per step (lambda) set regularity.
- **Growth step:** each vein node moves a fixed `D` (1 in every row) toward the mean direction of the sources nearest to it.
- **Open venation:** a source dies when any vein node is within the **kill distance** `dk`. The result is a tree.
- **Closed venation:** a source is influenced by every vein node that is its *relative neighbour*, and survives until all tagged veins have reached it or left its zone, so veins meet and loop. Cost O(k·n) with Delaunay neighbours.
- **Growth type:** marginal growth (edge scales, veins stay put) gives smooth primaries and secondaries and, with many darts, ladder-like tertiaries; uniform isogonic growth gives a fine reticulate net (their poplar). Fig. 9: `dk` of 40, 20, 10, 5, 1 gives ever denser veins and loops.
- **Vein width:** Murray's law, `r_parent^n = r_child1^n + r_child2^n`, starting from veinlets of minimum width. **n = 2 for every figure except the developmental model (n = 3)**, the original Murray value. In closed patterns the children contribute equally.
- **Reported values** [V] (table 1, in vein-segment units, `D` = 1): kill distance 1, birth distance 2 to 15. [calc] Take the ratios, not the units: birth several times kill, kill about one step.

### Leaf architecture terms [V] (Leaf Architecture Working Group 1999 manual)

- **Orders:** primary (midrib: widest, tapering), secondary (to the margin), tertiary (the widest veins forming an organised field); 4 to 7 orders in all.
- **Secondaries:** *craspedodromous* ends at the margin, ordinarily in a tooth; *semicraspedodromous* forks just inside it; *brochidodromous* joins in arches; *eucamptodromous* curves up inside the margin.
- **Tertiaries:** *percurrent* crosses between secondaries unbranched; *reticulate* anastomoses. **Areoles** are the smallest tissue areas bounded by veins.
- **Teeth:** sinuses under a quarter of the way to the midvein; *serrate* lean along the margin, *dentate* stand perpendicular, *crenate* are rounded; two or three size groups are compound.

### Beech and birch

| Trait | Beech | Birch |
| --- | --- | --- |
| Lateral veins | 5 to 8 pairs [V] T&S; 5 to 9 [V] botany.cz | 5 to 8 [V] T&S; 6 to 8 [V] Flora of China; 5 to 7 [S] FNA |
| Secondary type | Craspedodromous to a tiny tooth, straight and parallel [S]; some authors say eucamptodromous when entire [S] | Craspedodromous: a large tooth ends each main vein [S] FNA |
| Angle to midrib | 30 to 50 degrees, falling base to tip [S] Kobayashi 1998 | Not found: [A] 40 to 60, falling apically |
| Tertiaries | Percurrent, mostly [M] | Percurrent to weakly reticulate [M] |

[A] For the generator, both are *open at the primary and secondary order*: hand-place the midrib and secondaries from the Recipe. Closed loops matter only at the tertiary order, below the readable scale.

### What to draw at 70 to 250 texels per leaf length [A, calc]

| Texels per leaf length | Draw |
| --- | --- |
| 70 | Midrib about 2 texels at the base, tapering. Secondaries 1 texel or a normal-map ridge only. Tertiaries as a faint noise in translucency, not lines |
| 250 | Midrib 4 to 6, secondaries 2 to 3, percurrent tertiaries 1 texel, about 6 to 10 between neighbouring secondaries |

- **Relative widths** [A]: midrib : secondary : tertiary about **1 : 0.5 : 0.2** (Murray n = 2 gives a child 0.5 to 0.7 of its parent).
- **Relief** [M]: veins sit slightly sunken above and ridged below: shallow groove in the front normal map, ridge on the back. Veins read in normal and translucency maps more than albedo.
- **Algorithm** [A]: draw primaries and secondaries parametrically; Runions-style dart throwing is an optional, costly tertiary filler.

## 2. Serration

### Bilsborough et al. 2011 [V]

Read from the authors' PDF through web.archive.org.

- **Mechanism:** two feedback loops at the margin: PIN1 moves auxin up its own gradient to form maxima; CUC2 is needed for PIN1 to repolarise, and auxin represses CUC2. Teeth are the auxin maxima; sinuses are the CUC2 sites.
- **Spacing:** "approximately equidistant boundaries", appearing basipetally; more margin length gives more teeth (reduced TCP activity adds serrations).
- **Depth:** raising the maximum CUC2 concentration deepens the serrations. Uniform CUC2 gives fewer and shallower teeth. Without CUC2 or PIN1 the margin is smooth.
- **Shape:** the proximal flank of a tooth is longer than the distal one, so teeth tilt toward the apex.
- **Takeaway** [A]: per tooth, a parametric margin needs a position from a spacing rule (regular: intervals within about 25%), a depth, and an asymmetry (longer base-side flank). The genetics gives no numbers.

### Species values

- **Beech:** entire to shallowly crenate or undulate, ciliate [V] botany.cz; "remotely and very finely toothed" [V] T&S. One blunt tooth per secondary end, depth under 0.02 of half-width [A].
- **Birch:** coarsely, irregularly doubly serrate [V] Flora of China, T&S. 12 or 15 to 27 teeth a side, of which 5 to 7 large (2 to 3 mm) ones end main veins [S] FNA via OregonFlora, so 1 to 3 minor teeth per primary [calc]. Pointed primary teeth curve toward the apex [S]. Primary depth 0.08 to 0.15 of half-width, minor 0.02 to 0.04 [A].

## 3. Optics

### Measured and modelled values

- [V] Wang et al. 2005 model a leaf as a slab with rough surfaces; no per-species RGB table.
- [V] Habel, Kusternig and Wimmer 2007: tree-leaf fronts have a broad specular lobe and backs are diffuse "in most cases"; fronts and backs differ in albedo. Specular fits from Bousquet: refractive index 1.2 to 1.7, **roughness 0.078 (laurel) to 0.5 (hazel)**. At 510 nm: scattering 10.2 / mm, absorption 0.4 / mm; light diffuses only a few millimetres.
- [V] Forests 2019, 10, 925 (350 to 720 nm, sun leaves, integrating sphere, lit on the front, mean percent):

| Species | Transmittance | Reflectance, specular excluded | Reflectance, specular included (8 degrees off normal) |
| --- | --- | --- | --- |
| *Fagus sylvatica* | 6.00 | 6.86 | 20.57 |
| *Betula pendula* | 6.94 | 8.81 | 21.24 |

- [calc] The specular share is 0.137 (beech) and 0.124 (birch): a broad gloss lobe beyond a 0.04 Fresnel term, so feed it as roughness.
- [V] Remote Sensing 2018, Hovi et al. 2017: the back reflects more than the front in the visible, with no per-species green values.

### Linear ranges [calc]

The PAR means include the blue and red absorption bands, so the green peak is about 1.6 to 2.2 times the mean [M]. The final table's albedo and transmittance ranges follow from the means above, with the back at 1.2 to 1.5 times the front in the visible [A], and keep albedo plus transmittance under 0.45 in every channel. Perceptual roughness 0.4 to 0.6 front, 0.75 to 0.9 back [A] from Habel's 0.078 to 0.5 span.

- **Conifer** [A]: needles albedo G 0.05 to 0.10, transmittance under 0.03.
- **Veins** [M, A]: paler, yellower, transmittance about half the blade (thicker); midrib albedo 1.2 to 1.5 times the blade.

## 4. Colour variation

- **Chlorophyll** [S]: birch green leaves hold 40 to 50 ug/cm2, yellow ones under 10, and reflect up to twice as much at 550 nm; birch yellows by chlorophyll loss alone (no anthocyanin). Beech spans 0 to 70 ug/cm2 [V].
- **Age** [A]: map age 0 to 1 to chlorophyll 1.0 to 0.1: G reflectance up to 2x, R up, B flat, transmittance down slightly. Beech goes bronze to brown (anthocyanin, tannin) [M].
- **Gradient** [A, no measured source]: tint yellow-green by distance from the veins and toward the petiole; edge and tip senesce first. Peyrat et al. 2008 add age fade and insect holes [S].
- **Blemishes** [A]: few necrotic spots (brown, 2 to 5% of area), margin browning, alpha holes; under 5% in all.

## For the Leaf Generator

The targets and ranges the Recipes start from; `LeafSpecies` holds the values drawn, and its `LeafTargets` the statistics that tests and Preview check.

| Parameter | Broadleaf (beech) | Birch |
| --- | --- | --- |
| Blade length (m) | 0.04 to 0.10 (0.07) [V] N0a | 0.03 to 0.075 (0.05) [V] N0a |
| Aspect, length / width | 1.4 to 2.5 (1.8) [calc] N0a | 1.0 to 1.5 (1.25) [calc] N0a |
| Widest point, fraction from base | 0.45 [A] | 0.30 [A] |
| Base shape | Rounded [V] T&S | Truncate to broadly cuneate [V] Flora of China |
| Tip shape | Acute, short point [V] T&S | Acuminate to caudate [V] Flora of China |
| Petiole share of blade | 0.08 to 0.15 [calc] 3 to 10 mm of 4 to 10 cm | 0.25 to 0.35 [V] T&S |
| Secondary vein pairs | 5 to 8 (7) [V] T&S, botany.cz | 5 to 8 (6) [V] T&S, Flora of China |
| Secondary angle | 30 to 50 degrees, steeper at the base [S] | 40 to 60 degrees [A] |
| Venation type | Open primary and secondary, percurrent tertiary [A] | same [A] |
| Margin type | Sinuate, ciliate [V] botany.cz, T&S | Doubly serrate [V] Flora of China, T&S |
| Primary teeth per side | 5 to 8, one per secondary [A] | 5 to 8, one per secondary [S] FNA |
| Tooth depth, fraction of half-width | 0 to 0.02 [A] | 0.04 to 0.06 primary [A] from the photograph; the first estimate, 0.08 to 0.15, drew stair-steps |
| Minor teeth per primary | 0 [A] | 1 to 3 (2) [calc] |
| Front albedo linear RGB | 0.04 to 0.08 / 0.08 to 0.15 / 0.02 to 0.05 [calc] | 0.05 to 0.10 / 0.10 to 0.18 / 0.02 to 0.06 [calc] |
| Back albedo linear RGB | 0.06 to 0.11 / 0.12 to 0.22 / 0.03 to 0.07 [A] | 0.07 to 0.14 / 0.14 to 0.26 / 0.03 to 0.08 [A] |
| Transmittance linear RGB | 0.03 to 0.07 / 0.08 to 0.15 / 0.01 to 0.04 [calc] | 0.04 to 0.09 / 0.10 to 0.18 / 0.02 to 0.05 [calc] |
| Roughness front / back | 0.45 to 0.6 / 0.75 to 0.9 [A] from [V] Habel | 0.4 to 0.55 / 0.75 to 0.9 [A] from [V] Habel |

## Reference Set

- **Photographs:** N0a's beech and birch leaves ([nature-leaf-reference.md](nature-leaf-reference.md#photographs)), in the reference library's `flora/beech` and `flora/birch`. The sheet sets the generated leaves beside them. Five to ten a subject is the rule; CC0 and public-domain candidates on Commons (`Category:Fagus sylvatica (leaves)`, `Category:Betula pendula (leaves)`) wait for the maintainer's go-ahead to download. The set lacks a lower face and a backlit wild-type leaf.
- **Numbers and targets:** the tables above; `BeechTargets` and `BirchTargets` hold N0a's length, aspect, vein pairs and teeth a side (12 to 27 for birch, [S] FNA).

## Sources

- Runions et al. 2005, SIGGRAPH, [ACM](https://dl.acm.org/doi/10.1145/1186822.1073251), read from the [authors' PDF](https://algorithmicbotany.org/papers/venation.sig2005.pdf) via web.archive.org. Bilsborough et al. 2011, PNAS 108(8), [doi](https://www.pnas.org/doi/10.1073/pnas.1015162108), [authors' PDF](https://algorithmicbotany.org/papers/leafmargin.pnas2011.pdf) the same way.
- Leaf Architecture Working Group 1999, [Manual of Leaf Architecture](https://personal.ems.psu.edu/~pwilf/1999_MLA.pdf); the Ellis et al. 2009 edition [S].
- Wang et al. 2005, [leaf.pdf](https://www.microsoft.com/en-us/research/wp-content/uploads/2016/02/leaf.pdf); Habel et al. 2007, [preprint](https://www.cg.tuwien.ac.at/research/publications/2007/Habel_2007_RTT/Habel_2007_RTT-Preprint.pdf).
- [Forests 2019](https://doi.org/10.3390/f10100925); [Remote Sensing 2018](https://www.mdpi.com/2072-4292/10/1/25); [Hovi 2017](https://www.silvafennica.fi/article/7753).
- T&S, [*Fagus sylvatica*](https://www.treesandshrubsonline.org/articles/fagus/fagus-sylvatica/) and [*Betula pendula*](https://www.treesandshrubsonline.org/articles/betula/betula-pendula/); [botany.cz](https://botany.cz/en/fagus-sylvatica/); [Flora of China via WFO](https://www.worldfloraonline.org/taxon/wfo-0000335449).
- [S] only: FNA teeth via [OregonFlora](https://oregonflora.org/taxa/index.php?taxon=3267); Kobayashi 1998 angles via [PMC4241078](https://pmc.ncbi.nlm.nih.gov/articles/PMC4241078/); Peyrat et al. 2008.
