# Planet landforms

What landforms an Orbital Body's Surface needs beyond noise, which ones decide collision, how procedural methods make them, and how they could sit in a Recipe without breaking `Bounds(node)`. Input to the design doc and ADR for the body map. Detail tables, the source list and Reference Set candidates: [planet-landforms-sources.md](planet-landforms-sources.md). Legend: `[V]` verified at the source this session, `[S]` secondary source, abstract or search summary, `[M]` memory/unverified, `[calc]` computed here, `[A]` our analysis. Formulas are restated, no code is copied. Not repeated here: noise ([terrain-noise](terrain-noise.md)), cube-sphere mapping and LOD ([cube-sphere-terrain](cube-sphere-terrain.md)), the plate and erosion plan ([terrain.md](../design/terrain.md), "Later stages").

## 1. Plates, and bodies without them

| Item | Fact | Tag |
| --- | --- | --- |
| Cortial et al. 2019 | Procedural, not physical. Plates move and deform a crust; subduction, continental collision, oceanic crust generation and rifting are computed at interactive rates on a GPU; a user can trigger events such as a rifting. The coarse crust is amplified with real elevation data or procedural landforms. The preprint says complex planets take a few minutes. Sample counts and step timings not read | [S] abstract and preprint via search |

**Runtime and determinism.** [A] Plate simulation steps through time, so it is a one-off body-map bake, never per Node. It is deterministic if step order, point order and arithmetic are fixed (`DetMath`). Cortial's figure of "a few minutes" for a whole planet is for an interactive GPU tool, not a CPU bake in restricted arithmetic; expect minutes, and measure.

**Failure modes.** [A] Plates that look like a Voronoi diagram unless edges are warped. Features that follow a boundary exactly look ruled. A random plate layout gives no ocean basins unless water fraction is set afterwards (terrain.md plans this). Voronoi by direction has no history, so no old orogens and no hotspot tracks unless added as stamps.

**Bodies with no plates** get other tectonics, not none (numbers in the companion): Mercury contracts and grows lobate thrust scarps (relief up to about 1.5 km); the Moon has small young scarps; Mars is a stagnant lid with the Tharsis rise; icy moons crack into ridges and chaos terrain; Io has compression mountains (mean 6 km) and over 400 paterae [S].

[A] Rule: a Recipe field `Tectonics` of `Plates | StagnantLid | Contracting | IceShell` picks the first stage of the body map, derived by physics (mass, heat, water) unless pinned (ADR 0023). Plates for every planet would be the naive reading.

## 2. Impact craters

**Production.** Cumulative crater density is a steep power law. Neukum's lunar function is an 11th-degree polynomial of log diameter, valid 10 m to 300 km, with an age function [S] ([Ivanov et al. 2002](https://www2.boulder.swri.edu/~bottke/Reprints/Ivanov-etal_2002_AstIII_Craters.pdf)). Open-source stamp generators use one cumulative exponent near -2 to -3; LunarLander uses -2.4 [S].

**Saturation.** Small craters reach equilibrium: new ones erase old ones, so density stops rising. Equilibrium is a few percent of geometric saturation with a cumulative slope of -2 [V] ([Minton et al. 2019](https://arxiv.org/abs/1902.07746), abstract); Gault's range is 1 to 10 % of geometric saturation, 1.54 D⁻² per km² for D in km [S] (Minton's text via search; [Xiao and Werner 2015](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1002/2015JE004860)). [A] Cap the small end at the equilibrium density, not the production slope.

**Shape by size.**

| Item | Value | Tag / source |
| --- | --- | --- |
| Simple to complex | Scales as 1/g. Moon about 15 km; Mercury and Mars about 7 km; Earth 3 to 5 km (sedimentary vs crystalline rock) | [V] [Melosh 1999](https://glaciers.pdx.edu/fountain/readings/TopicsInGeomorphology/Melosh1999_ImpactCrateringMars.pdf) |
| Other estimates | Moon 16 km maria, 21 km highlands (Pike 1980); 17.7 and 20.1 km (Krüger 2018); Mars 6 to 11 km | [S] search summary |
| Icy bodies | Transition at much smaller diameters than on rock | [V] Melosh |
| Simple craters | Bowl, depth about 1/5 of diameter | [V] Melosh |
| Complex craters | Central peak, terraces; depth grows about as D^(1/3) | [V] Melosh |
| Larger | Peak rings at about half the rim diameter, also scaling as 1/g; multi-ring basins do not scale as 1/g | [V] Melosh |
| Ejecta | Thickness falls roughly as distance⁻³ from the rim; blanket a few radii; rays far beyond | [S] [crater-generator](https://carlcapu9.github.io/crater-generator/); rays [M] |

[calc] A physics default for ADR 0023: transition ≈ 15 km × (1.62 m/s² ÷ g). Mars and Mercury (g ≈ 3.7) give 6.6 km, Earth 2.5 km, matching the observed ranges.

**Degradation.** Old craters lose depth and rim sharpness by diffusion, mostly from small distal ejecta [V] Minton. Newer craters cut older ones. Cheap model: age blends a fresh profile toward a softened one.

**Procedural methods seen** [S] (companion): bowl, rim and ejecta stamps with power-law sizes; planet_generator adds central peaks, age degradation, per-chunk lookup and size fading at 14 to 23 ms a chunk.

**Cheap and bounded per Node.** [A]
- Pick craters by hierarchical hash: for diameter class k, a cube-sphere grid with cells about 2^k × the class diameter; each cell holds a Poisson count from `hash(seed, class, cell)`. A Node asks only the cells that touch it plus a margin of the largest ejecta radius. No global list.
- Cut each profile off at a few radii, so each stamp has finite support and is exactly zero outside it.
- Below a Node's Level Error, fold the class into one stated amplitude term, as finer noise octaves are.
- [calc] At 1 to 10 % of geometric saturation there are 0.015 to 0.15 craters of 1 km or more per km², 0.6 to 6 million on the Moon (3.8 × 10⁷ km²). So craters under about 1 km become hash-placed detail or Visual Output (section 7).

## 3. Volcanoes

| Item | Value | Tag |
| --- | --- | --- |
| Olympus Mons size | About 600 km wide (NASA, via Wikipedia); 840 × 640 km including the scarp-draping flows (Plescia 2004) | [V] [Wikipedia](https://en.wikipedia.org/wiki/Olympus_Mons); [S] Plescia |
| Height | Summit 21.3 km above the MOLA datum; relief 21.9 km (Plescia) to about 26 km above the Amazonis plains | [V] Wikipedia |
| Flank slope | Mean about 5 degrees (Plescia 2004); steeper mid-flank, shallower toward the base; basal scarp about 30 degrees. Wikipedia says "5 %" (about 2.9 degrees), citing Carr 2007 | [S] Plescia via search; [V] Wikipedia wording |
| Caldera | Six nested calderas, 60 × 80 km, up to 3.2 km deep | [V] Wikipedia |

[A] A volcano profile is a radial function: height = H × shape(r / R); shield a low power law, strato a concave exponential, cinder a straight cone plus crater. Low gravity allows taller edifices; a physics default of H inversely proportional to g is a hypothesis to test against a Reference Set, overridable per Recipe.

## 4. Canyons, rifts, escarpments and eroded forms

- **Valles Marineris:** about 4,000 km long; troughs 50 to 100 km wide merging into a depression up to 600 km wide; the floor reaches 10 km deep in places [V] [USGS](https://www.usgs.gov/centers/astrogeology-science-center/science/valles-marineris-grand-canyon-mars). Other sources give about 7 km [S]. Origin: Tharsis stress and rifting [S].
- **Rifts, escarpments:** line profiles along a spline (two normal faults, or one scarp) [A].
- **Mesas, buttes, karst, badlands:** products of layered-rock erosion and dissolution, so made by body-map erosion plus a rock hardness field, not stamps [A].

## 5. Aeolian landforms

Dune type follows wind regime and sand supply: barchan (one wind, little sand), transverse (one wind, much sand), linear (bimodal wind), star (many directions); exceptions exist, so wind alone does not decide [V] (companion).

| Body | Size | Tag |
| --- | --- | --- |
| Mars | Mean dune size 160 to 220 m (older surveys about 500 m); smallest about 80 m; mean height 21 to 26 m; large ripples about 2 m wavelength | [V] [Gunn et al. 2022](https://pmc.ncbi.nlm.nih.gov/articles/PMC9684498/) |
| Titan | Linear, 1 to 2 km wide, 1 to 4 km apart, about 100 m high, within 30 degrees of the equator | [V] [ESA](https://sci.esa.int/web/cassini-huygens/-/49878-cassini-s-radar-observes-titan-s-tropical-dune-fields) |

[A] Dunes need a wind regime (Climate) and sand. Mars dunes average over 20 m high, so dune fields are Gameplay Output: type, wavelength and height from the body map, crest shape from a deterministic pure function of position.

## 6. Glacial and periglacial

Mars polar deposits are 2 to 3 km thick [S]; south-cap pits several to 10 m deep [V]; the rest [M] (companion).

[A] Glacier carving is a body-map erosion step. Ice caps are a Climate output (below freezing all year) that adds ice height on top of the Bake height or sets `Liquid` kind to ice. Sublimation pits are Visual Output.

## 7. Gameplay Output or Visual Output (ADR 0029)

[A] Test: does simulation, a collider, a save or the network read it? Then it is Gameplay Output.

| Gameplay Output (body-map Bake, or pure per-Node stamps) | Visual Output |
| --- | --- |
| Plate or contraction relief, volcanoes, calderas, canyons, rifts, craters down to the size a player can stand in or a vehicle can hit (about 2 to 5 m relief) | Smaller craters, ejecta boulder fields, ray brightness, dune ripples, patterned ground, sublimation pits, glacial striations |
| Erosion, rivers, lakes, ice cap height | Detail normals, albedo, roughness, wetness |
| Dune fields (Mars dunes average over 20 m) | Ripple texture |

Visual may read Gameplay (slope, rock kind), never the reverse.

## 8. Landforms as Recipe building blocks

| Kind | What it is | Fit |
| --- | --- | --- |
| Field | A function of direction summed into height (fBm, ridged, warped) | Already in the Surface; bounds add (terrain.md) |
| Stamp | A profile with finite support: crater, volcano, caldera, canyon segment, dune patch | Bounded by support and amplitude, per operator (below) |
| Process | A pass over the body map in fixed order: plates, erosion, glaciers, rivers | Not per Node; makes the map Nodes sample |

[A] Pipeline: plates or contraction → stamps larger than a map cell, rasterised into the map → erosion → body map. Nodes then sample the map plus pure detail fields and the same stamp rule for stamps below the map's cell size.

**Placement that is deterministic and order-independent.** [A]
1. Each Landform kind places by `hash(bodySeed, kind, gridCell)`: presence, centre, size, age. Same rule in every Node and in the Bake; child Seeds derived, never drawn.
2. Centres by direction on the sphere, not Node coordinates, so face seams do not matter.
3. A cell queries neighbours within the largest support radius (the feature-point idea of cellular noise).
4. Sum, max and min are commutative, so enumeration order is irrelevant. An age-ordered overwrite (newer crater replaces the old surface) is not commutative; it stays deterministic only if each sample gathers the stamps touching it and applies them sorted by a total key (age, then id). That is a small sort per sample.
5. Restricted arithmetic; a profile change bumps the Generator Version.

**Conservative `Bounds(node)` with stamps.** [A] Adding stamp ranges to the field range is safe only for additive stamps.
- **Sum** (height += profile, zero outside support): bounds = field range + Σ [min(0, low_i), max(0, high_i)] over stamps whose support meets the Node. Safe for any overlap and order.
- **Max or min against an absolute profile** (volcano as max(h, cone), crater floor as min(h, floor)): addition is not safe. Example: field range [100, 200] m and a floor of −500 m by `min` gives a true low of −500 m; addition gives −400 m. Use the operator: for `min`, low = min(field low, stamp low); for `max`, high = max(field high, stamp high).
- **Age-ordered overwrite:** safe by addition only if each stamp writes a bounded change relative to the surface it replaces (Δ in [Δlow ≤ 0, Δhigh ≥ 0]); then Σ Δ bounds any order and any mix of operators. A stamp writing absolute heights needs the operator rule.

## 9. Gotchas

- **Aliasing of small craters:** bowls smaller than the vertex spacing pop as the Detail Level changes; fade them by size [S, planet_generator PR 11].
- **Seams:** stamps must use sphere distance, not face-local distance, or craters distort at face edges [A]; Alien-Worlds-Generator uses great-circle arcs [S].
- **Sources disagree:** Olympus Mons slope ("5 %" vs 5 degrees), size (600 vs 840 km), Valles depth (7 vs 10 km). Keep two sources per number in the Reference Set [V].
- **Giant stamps on small bodies:** cap stamp sizes by body radius.
- **Unbounded ejecta tail:** a power law never reaches zero; cut it, or support and `Bounds` are infinite.
- **Uniform random craters look wrong:** real fields cluster (secondaries).
- **Stamps then erosion:** erosion erases fresh rims; the order is part of the Version.

## 10. What this means for CaelithasEngine [A]

- **"The Bake does everything" is too coarse.** Processes (plates, erosion, glaciers, rivers) need the body map. Stamps split: those above the map cell go into the Bake before erosion (so drainage and lakes see them); smaller ones are pure per-Node stamps with no Bake.
- **The map cannot hold small craters.** [calc] At 1024 cells per face edge a cell is about 9.8 km on Earth (πR/2 ÷ 1024; cells vary about 1.45× in edge length across a face, from the area ratio of 2.1). Nyquist needs two cells per wavelength, so craters under about 20 km cannot appear at all, and a bowl with a rim needs about 4 to 6 cells (40 to 60 km). On the Moon a cell is 2.7 km (π × 1,737 km ÷ 2 ÷ 1024): nothing under about 5 km, rims from about 10 to 16 km. Mars: 5.2 km.
- **Tectonics by body class** (section 1), derived by physics (ADR 0023). Craters apply to every solid surface, thinned by resurfacing age.
- **Cost:** a terrain `Bounds` costs 0.53 µs and selection asks about 5,000 per Frame (terrain.md). A stamp term adds a cell loop per class; budget and measure before fixing the class count.
- **Gameplay vs Visual:** craters and volcanoes above the player-scale threshold go in the golden hash; the rest in the detail pass with a Look Revision.
- **`ISurface`:** expose "what Landform is here" as a pure function, for Scatter, sound and AI.
- **Climate coupling:** dunes need wind, glaciers temperature, erosion rain, so the body-map bake runs after a coarse climate pass. The hypothesis kept Bake and Climate separate.

## 11. Open questions for the maintainer

1. **Where do craters live?** (a) stamps only; (b) map only; (c) map above about 40 km (Earth) or 10 km (Moon), stamps below. Recommend (c): the map cannot hold small craters, and big ones must shape drainage.
2. **Tectonic styles in v1?** Plates only; plates + stagnant lid/contraction; all four. Recommend the middle; ice shell later.
3. **Cortial-style plates or Voronoi by direction?** Voronoi has no history; Cortial gives arcs and orogens at a cost of minutes. Recommend Voronoi + stamps first, behind an interface Cortial can replace.
4. **Gameplay threshold for stamps:** smallest crater or dune in the golden hash (2, 5 or 10 m relief)? Recommend about 5 m.
5. **Erosion after stamps?** Rounds old rims; wrong for fresh craters. Recommend per-stamp age that skips erosion on young ones.
6. **Overlap rule:** sum, max/min, or age-ordered overwrite? Recommend age-ordered with a total sort key and bounded-change stamps, so `Bounds` stays additive.
7. **Landform queries on `ISurface`?** Recommend yes, as a pure function.
8. **Climate before or after the Bake?** Recommend coarse height → climate → erosion.
9. **Real bodies:** must "Mars" put Olympus Mons at its real place? Recommend pinned Landforms by name and position, generated by default.
10. **Resurfacing age per body** setting crater density? Recommend yes, derived from size and activity, overridable.
