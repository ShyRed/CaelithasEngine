# Grass Field: where grass grows, and how much

Date: 2026-12-17. Research for slice N6a. Builds on [visual-foundation-generators.md](visual-foundation-generators.md) section 4 and the "Ghost of Tsushima: grass" part of [visual-foundation-look.md](visual-foundation-look.md); neither is repeated. Tags: [V] read in the primary source this session, [S] secondary source or search summary, [M] memory, [calc] our arithmetic, [A] assumption or default of ours.

The field: about 0.3 m texels over a ~76 m chunk, so 256 x 256 texels [calc]. Per texel: density, height, species weights, flower drift. Inputs: slope, altitude, moisture, and the placed trees, shrubs and rocks.

## 1. Deussen et al. 1998

[Paper](https://www.cs.princeton.edu/courses/archive/spr01/cs598b/papers/deussen98.pdf), SIGGRAPH 98. [V]

- **Plants are circles.** Each plant is a circle in a continuous field, after Firbank and Watkinson. Two overlapping circles compete.
- **Self-thinning:** start with random circles of random radii. When two overlap, the smaller dies. Plants past a size limit die too. Average area against density follows a slope of -1, which is the -3/2 mass law [V].
- **Species model:** each species has an arrival rate, a maximum size, a growth rate, a survival chance when dominated, and a wet or dry preference.
- **Vigor:** a number from 0 to 1, a randomised function of water concentration at the plant and its preference.
- **Competitive ability = vigor x relative size** (size over maximum size). The weaker plant is dominated and may die.
- **Result:** with eight species, wet-loving and dry-loving ones segregate by themselves. Nettles got high density along a stream in the painted version.
- **Painted route:** grey images give density per species. Floyd-Steinberg halftoning turns them into points. A relaxation toward Voronoi centres evens the spacing. Crown projections are combined with density images "to decrease the density or vigor" underneath.

**Reusable per chunk, with no simulation [A]:**

| Idea | Use in the field |
| --- | --- |
| Vigor from moisture and preference | `vigor_s = 1 - abs(moisture - pref_s)`, clamped to [0, 1] |
| Competitive ability | species weight = vigor x size factor; the winner takes the texel with a soft margin |
| Crown projection lowers density | the shade term in section 2 |
| Density image, then dither | the field is the density image; scatter picks points |

The dynamic parts (death, age, seeding) need a time loop. Skip them; the field is a closed-form snapshot.

## 2. Light and understory grass

No paper gives a clean grass-cover against light curve for temperate forest. What exists:

- **No stand-level link.** 10,895 plots in the Pacific Northwest showed no significant relation between canopy cover and herb cover [V]. Canopy cover is a poor proxy; transmitted light is better [S, [Dormann et al. 2020](https://bmcecol.biomedcentral.com/articles/10.1186/s12898-020-00311-9)].
- **Light compensation** of turfgrasses is about 2 to 5% of full sun [S, Beard 1973, via search].
- **Herbage yield of a cool-season woodland sward:** the same as full sun at 30% shade, -22% at 50% shade, -36% at 70% shade [S, [Influence of solar radiation...](https://www.researchgate.net/publication/227683248_Influence_of_solar_radiation_on_the_productivity_and_nutritive_value_of_herbage_of_cool-season_species_of_an_understorey_sward_in_a_mature_conifer_woodland)].
- **Beech floor:** 5 to 10% light under closed beech; 10 to 36% toward gap centres [S]. Mean herb-layer cover in Hungarian mixed forests is only about 5% [S].
- **Beer-Lambert** `tau = exp(-k * LAI)` with k about 0.5: LAI 6 gives 5% [calc, k is [M]].
- **Water can matter more than light** on dry sites: herbs followed throughfall more than light in Wisconsin pine [S, [Anderson et al. 1969](https://esajournals.onlinelibrary.wiley.com/doi/10.2307/1934853)].

**Default curve [A], anchored on the above.** Density factor `d` against transmitted light `L`:

| L | 100% | 70% | 50% | 30% | 20% | 10% | 5% | 3% |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| d | 1.00 | 1.00 | 0.80 | 0.65 | 0.45 | 0.20 | 0.08 | 0 |

Test targets: monotone, `d = 0` at or below 3%, `d >= 0.95` at or above 70%.

**Shade footprint.**
- Mean crown width: beech 9.3 m, oak 8.1 m, so radius about 4.6 and 4.0 m [V, [Austrian crown models](https://www.mdpi.com/1999-4907/11/1/114), Table 2].
- Shade offset = crown height / tan(sun elevation) [calc]. At 50 N the noon sun is 63 deg (midsummer), 40 deg (equinox), 16 deg (midwinter) [calc]. For a crown centre 8 m up that is 4, 10 and 28 m.
- Default: a disc of crown radius, offset 4 m away from the sun, with a 1.5 m soft edge [A]. One offset keeps the field independent of time of day.

## 3. Bare ground at trunks and rocks

No source measures a bare-ring width. Evidence is indirect:

- Under scattered beech, species richness and live biomass rise with distance from the trunk. Litter and root biomass fall with distance. Water is lowest near the trunk in every season [S, [Tesei et al. 2025](https://onlinelibrary.wiley.com/doi/10.1111/jvs.70021)].
- Beech stemflow lowers topsoil pH up to 5 m from the stem; the minimum (pH 3.36) was at 0.15 m [S, Falkengren-Grerup 1989]. Oak gives under 1% stemflow, beech 13% [S].
- Tree sizes: mature beech 30 to 60 cm DBH, very large trees 80 cm or more, rarely over 100 to 130 cm [S, [Vandekerkhove et al. 2018](https://purews.inbo.be/ws/files/14319320/Vandekerkhove_etal_2018_Verylargetreesinold_growthbeechforest_FEM_accepted.pdf)]. Oak standards 71 to 148 cm [S]. Root flare: not found. Taking base radius = 1.3 x DBH radius [A]:

| DBH | Trunk radius | Flare radius | Bare radius (flare + 0.5 m) |
| --- | --- | --- | --- |
| 0.3 m | 0.15 m | 0.20 m | 0.7 m |
| 0.6 m | 0.30 m | 0.39 m | 0.9 m |
| 1.0 m | 0.50 m | 0.65 m | 1.15 m |

At 0.3 m texels a 0.6 m tree is 2 texels wide and its bare disc about 6 texels across [calc]. **Default [A]:** density 0 inside flare + 0.5 m, rising to full over a further 1.0 m. Rocks: bare to the rock edge, ramp over 0.6 m.

## 4. Forest edge

Govaert et al. 2020 [V] ([paper](https://www.dora.lib4ri.ch/wsl/dload/wsl:22516/PDF2/Govaert-2020-Edge_influence_on_understorey_plant-(accepted_version).pdf)): 45 transects in 15 European forests, plots 3 x 3 m at 1.5, 4.5, 12.5, 35.5 and 99.5 m from a south-facing edge.
- **Unthinned dense stands** (canopy openness 5.8%): edge influence not significant. A shrub wall seals the edge.
- **Recently thinned stands** (openness 14.8%): richness gradients to 35.5 m; significant at 1.5 to 4.5 m (all species) and 18 to 35.5 m (generalists).
- Meta-analyses put temperate edge influence at 10 to 40 m [S]. About 20% of forest lies within 100 m of an edge [V, same paper].
- **Fringe:** Central European edges have a mantle (edge trees and a shrub belt) and a herb fringe (Saum) toward the meadow [S, [EUNIS](https://eunis.eea.europa.eu/habitats/129)]. The Swiss inventory records widths in classes; I did not get the class limits. Fringe widths are **not found**.

**Default [A]:** grass density ramps from meadow to its forest-floor level over 15 m from the crown line. Shrubs and tall herbs sit in the first 3 to 6 m. Use 35 m as the upper limit for an open edge. A dense edge (many shrubs) cuts the ramp to under 5 m.

## 5. Wet and dry patches

- Grassland soil moisture in Saskatchewan varied at **20 and 40 m**; the wetness index varied at **120 m**. Leaf area index correlated with moisture (r2 = 0.43) and with the wetness index (r2 = 0.37) [S, [Detecting grassland spatial variation...](https://www.tandfonline.com/doi/abs/10.1080/01431160600794621)].
- Field-scale correlation lengths of soil moisture: 78 to 307 m [S, Water Resources Research].
- Deussen's vigor term (section 1) is the model for species shift [V]. I found no measured height difference for a wet hollow against a dry knoll.

**Default [A]:** moisture = topographic wetness from the terrain (about 100 m scale) plus noise at a 30 m wavelength with about one third of the weight. A 76 m chunk then holds 2 to 3 patches per axis. Wet end: height x1.3, density x1.0; dry end: height x0.7, density x0.8 [A]. Test targets: field correlation length in 20 to 40 m; chunk edges continuous.

## 6. Flowers in drifts

- Jena experiment, 80 x 80 cm observation areas, mown twice a year like a hay meadow [V, [Ebeling et al. 2008](https://www.lss.ls.tum.de/fileadmin/w00bds/toek/05_Publikationen/PDF_Mittarbeiter/PDF_Publikationen/2008-03.pdf)]:

| Sown species | Flowering species at once | Blossom cover |
| --- | --- | --- |
| 1 | 1.0 | 3.0% |
| 8 | 3.8 | 9.3% |
| 16 | 6.8 | 10.9% |
| 60 | 12.5 | 15.1% |

- Pollinator richness saturates at about **15 to 17% blossom cover** [V, same paper].
- Clonal spread works over 10 cm to a few metres [S]. Aggregation shows at 0.5 to 2 m, over 4 m in older stands [S, Tibetan meadow and restoration studies]. Seed dispersal is shorter than patch spacing, so patches clump [S].
- Flowers read as confetti beyond about 10 m unless grouped [S, see generators 4].

**Default [A]:** drifts of 3 to 8 m diameter, centres 15 to 25 m apart (low-frequency noise, thresholded). Inside a drift flower cover 15%, peak 25%. Outside, 0 to 2%. Mean over a chunk 5 to 10%, which fits the table. One to three species per drift, 3 to 6 per chunk.

## 7. Meadow structure

| Quantity | Value | Source |
| --- | --- | --- |
| Tillers, ryegrass pasture | 10,000 to 15,000 per m2 | [S] Davies 1988, via search |
| Tillers, timothy/meadow fescue | 2,400 to 5,300 per m2 | [S] |
| Tillers, tall fescue | 4,000 to 6,000 per m2 | [S] |
| Height, Arrhenatherum meadow | mean 66 cm, flower stems 111 cm | [S] [Polish study](https://www.researchsquare.com/article/rs-8618743/v1) |
| Height, mountain hay meadow | 13 cm cut, 24 cm unmanaged | [S] Czech Polygono-Trisetion |
| Height, grazed upland pasture | 4 to 6 cm | [S] |
| Height, hay meadow before cut (UK) | cut at 15 to 20 cm in midsummer | [S] |
| Bare ground, semi-natural grassland | 10% or less passes (Irish survey); 5 to 10% target (UK) | [S] [NPWS](https://www.npws.ie/sites/default/files/publications/pdf/IWM-78-Irish-semi-natural-grassland-survey.pdf) |
| Forest-floor grass height | not found | |

Higher swards have fewer, larger tillers [S]; so height and blade density trade off. The "cut" figures are residual heights, not growth.

## 8. Placement textures in shipped games

- **Ghost of Tsushima** [V]: the slides state that the compute shader finds "grass type and height from texture at position" and drops lanes without grass. They give no density channel, resolution or painting method. Far grass is "far LOD texture on terrain". The [slides](https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf) are mostly image captions. [S] A blog says tiles use 512 x 512 textures, about 39 cm per texel, holding terrain height and material, grass type, clumping, blade size and wind interaction ([LucasLab](https://lucaslabstudio.wordpress.com/2024/08/02/creating-realistic-vegetation-with-procedural-content-generation/)). That puts a tile near 200 m [calc]. Our 0.3 m is a little finer. I did not reach the GDC Vault talk.
- **Horizon Zero Dawn** [S]: stacked 2D density maps per world tile, an ecotope picks asset types, and deterministic dithering turns density into positions (van Muijden, GDC 2017, via a [design note](https://github.com/tsebens/silent_water/issues/1155)).
- **Far Cry 5** [S]: artists paint sub-biomes and exclusion masks; Houdini scatters from viability masks, with size converted to density ([notes](https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/index.html)).
- All three: a density-like map per type, painted or derived, and a deterministic point step. Ours is derived, not painted.

## Reference Set

To fill.

## Design and results

What N6a built (`SurfaceGrass`, [procedural-content.md](../design/procedural-content.md#grass-field)) against the research above. Measured cost and the sheets: [nature-results-grass.md](../plans/nature-results-grass.md#n6a-grass-field).

| Item | Chosen | From | Checked by |
| --- | --- | --- | --- |
| Texels | 4 per Surface Chunk quad, 257 per side, 0.3 m on Earth | Ghost's 0.39 m [S] | — |
| Light to density | `((L − 0.03) / 0.67)^0.6`: 0.81 at 50 %, 0.44 at 20 %, 0.26 at 10 %, 0 at 3 % | Section 2's table | `Build_AnySeed_ThinsUnderCrownsAndBaresFootprints`: never denser in shade, under half within 0.6 of a crown radius |
| Crown shade | Each crown stops its opacity (0.9 for broadleaf) inside its radius, fading over 1.5 m; overlaps multiply | 5 to 10 % under closed beech | Same test; open ground keeps its density exactly |
| Sun offset | None: the shade sits under the crown | One offset would need the body's axis and a season; a later Look Revision can add it | — |
| Footprints | Bare inside the footprint plus a texel diagonal, back to full over the fade (at least a texel) | Section 3: flare + 0.5 m, 1.0 m ramp; rocks 0.6 m | Same test: no grass or flower within a footprint |
| Edge | Emerges from the crowns: open past the last crown's rim, forest-floor density under closed canopy | Section 4's 10 to 35 m: a few crown widths | Contact Sheets |
| Moisture | Noise at 30 m as a rank (uniform 0 to 1) plus 5 × the height's Laplacian; dry ground keeps 0.8 of the cover | Section 5 | Contact Sheets |
| Kinds | Meadow 0.55 m, wet 0.75 m, dry 0.38 m, woodland 0.3 m, weighed by quartic light and moisture niches | Sections 1, 5 and 7 | Weights sum to 255 in every texel |
| Flowers | Drifts where 20 m noise passes its 80th percentile; 35 % flowers at a drift's heart, 1 % elsewhere, in sun only | Section 6: 5 to 10 % per chunk | Preview `flowerPercent` |
| Edges between Nodes | Shared ground points, the neighbours' instances via `ScatterChunk.Around`, shared noise points, the hollow from the neighbour's own samples | — | `Build_NeighbouringNodes_AgreeOnSharedEdges` inside a face, across a face edge and at a cube corner: within 2 of 255 |

Built on a Generation thread from the Surface Chunks the Scatter already needs; it allocates nothing (`Build_PlacedNode_AllocatesNothing`).
