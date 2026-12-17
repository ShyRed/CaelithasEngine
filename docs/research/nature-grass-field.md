# Grass Field: where grass grows, and how much

Research for slice N6a (2026-12-17). Builds on [visual-foundation-generators.md](visual-foundation-generators.md) section 4 and the "Ghost of Tsushima: grass" part of [visual-foundation-look.md](visual-foundation-look.md); neither is repeated. Tags: [V] read in the primary source this session, [S] secondary source or search summary, [M] memory, [calc] our arithmetic, [A] assumption or default of ours.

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
**Default curve [A], anchored on the above.** Density factor `d` against transmitted light `L`:

| L | 100% | 70% | 50% | 30% | 20% | 10% | 5% | 3% |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| d | 1.00 | 1.00 | 0.80 | 0.65 | 0.45 | 0.20 | 0.08 | 0 |

**Shade footprint.**
- Mean crown width: beech 9.3 m, oak 8.1 m, so radius about 4.6 and 4.0 m [V, [Austrian crown models](https://www.mdpi.com/1999-4907/11/1/114), Table 2].
- Shade offset = crown height / tan(sun elevation) [calc]. At 50 N the noon sun is 63 deg (midsummer), 40 deg (equinox), 16 deg (midwinter) [calc]. For a crown centre 8 m up that is 4, 10 and 28 m.
- Default: a disc of crown radius, offset 4 m away from the sun, with a 1.5 m soft edge [A]. One offset keeps the field independent of time of day.

## 3. Bare ground at trunks and rocks

No source measures a bare-ring width. Evidence is indirect:

- Under scattered beech, species richness and live biomass rise with distance from the trunk. Litter and root biomass fall with distance. Water is lowest near the trunk in every season [S, [Tesei et al. 2025](https://onlinelibrary.wiley.com/doi/10.1111/jvs.70021)].
- Beech stemflow lowers topsoil pH up to 5 m from the stem; the minimum (pH 3.36) was at 0.15 m [S, Falkengren-Grerup 1989]. Oak gives under 1% stemflow, beech 13% [S].
- Tree sizes: mature beech 30 to 60 cm DBH, very large trees 80 cm or more [S, [Vandekerkhove et al. 2018](https://purews.inbo.be/ws/files/14319320/Vandekerkhove_etal_2018_Verylargetreesinold_growthbeechforest_FEM_accepted.pdf)]; oak standards 71 to 148 cm [S]. Root flare: not found; taking 1.3 × the trunk radius [A], a 0.6 m tree's bare disc (flare + 0.5 m) is 0.9 m in radius, 6 texels across [calc].

**Default [A]:** density 0 inside flare + 0.5 m, rising to full over a further 1.0 m. Rocks: bare to the rock edge, ramp over 0.6 m.

## 4. Forest edge

Govaert et al. 2020 [V] ([paper](https://www.dora.lib4ri.ch/wsl/dload/wsl:22516/PDF2/Govaert-2020-Edge_influence_on_understorey_plant-(accepted_version).pdf)): 45 transects in 15 European forests, plots 3 x 3 m at 1.5, 4.5, 12.5, 35.5 and 99.5 m from a south-facing edge.
- **Unthinned dense stands** (canopy openness 5.8%): edge influence not significant. A shrub wall seals the edge.
- **Recently thinned stands** (openness 14.8%): richness gradients to 35.5 m; significant at 1.5 to 4.5 m (all species) and 18 to 35.5 m (generalists).
- Meta-analyses put temperate edge influence at 10 to 40 m [S]. About 20% of forest lies within 100 m of an edge [V, same paper].
- **Fringe:** Central European edges have a mantle (edge trees and a shrub belt) and a herb fringe (Saum) toward the meadow [S, [EUNIS](https://eunis.eea.europa.eu/habitats/129)]. The Swiss inventory records widths in classes; I did not get the class limits. Fringe widths are **not found**.

**Default [A]:** grass falls from meadow to forest-floor level within about 15 m of the crown line, 35 m at most.

## 5. Wet and dry patches

- Grassland soil moisture in Saskatchewan varied at **20 and 40 m**; the wetness index varied at **120 m**. Leaf area index correlated with moisture (r2 = 0.43) and with the wetness index (r2 = 0.37) [S, [Detecting grassland spatial variation...](https://www.tandfonline.com/doi/abs/10.1080/01431160600794621)].
- Field-scale correlation lengths of soil moisture: 78 to 307 m [S, Water Resources Research].
- Deussen's vigor term (section 1) is the model for species shift [V]. I found no measured height difference for a wet hollow against a dry knoll.

**Default [A]:** moisture = topographic wetness from the terrain (about 100 m scale) plus noise at a 30 m wavelength with about one third of the weight. Wet end: height ×1.3; dry end: height ×0.7, density ×0.8 [A].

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

**Default [A]:** drifts 3 to 8 m across, 15 to 25 m apart (thresholded low-frequency noise), 15 % flower cover inside, 0 to 2 % outside, 5 to 10 % over a chunk.

## 7. Meadow structure

| Quantity | Value | Source |
| --- | --- | --- |
| Tillers | 10,000 to 15,000 per m² (ryegrass pasture); 2,400 to 6,000 (timothy, fescues) | [S] Davies 1988, via search |
| Height | Arrhenatherum meadow 66 cm, flower stems 111 cm; mountain hay meadow 24 cm unmanaged; grazed 4 to 6 cm | [S] [Polish study](https://www.researchsquare.com/article/rs-8618743/v1), Czech Polygono-Trisetion |
| Bare ground, semi-natural grassland | 10 % or less passes (Irish survey); 5 to 10 % target (UK) | [S] [NPWS](https://www.npws.ie/sites/default/files/publications/pdf/IWM-78-Irish-semi-natural-grassland-survey.pdf) |

Higher swards have fewer, larger tillers [S]; so height and blade density trade off. The "cut" figures are residual heights, not growth.

## 8. Placement textures in shipped games

- **Ghost of Tsushima** [V]: the compute shader finds "grass type and height from texture at position" and drops lanes without grass; far grass is "far LOD texture on terrain" ([slides](https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf), mostly captions). [S] 512 × 512 textures per tile, about 39 cm per texel ([LucasLab](https://lucaslabstudio.wordpress.com/2024/08/02/creating-realistic-vegetation-with-procedural-content-generation/)).
- **Horizon Zero Dawn** [S]: stacked density maps per tile, deterministic dithering into positions (van Muijden, GDC 2017, via a [design note](https://github.com/tsebens/silent_water/issues/1155)). **Far Cry 5** [S]: painted sub-biomes and exclusion masks, viability masks into density ([notes](https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/index.html)).
- All three use a density-like map per type and a deterministic point step. Ours is derived, not painted.

## Reference Set

Twelve CC0 photographs in the reference library (`scenes/meadow/`, `scenes/forest-edge/`, `scenes/forest-floor/`), fetched 2026-12-17; their `sources.md` hold the full notes. Estimates read off them are [A].

| File | Shows | Author | Source |
| --- | --- | --- | --- |
| meadow_dense-mown_LeonhardLenz.jpg | Mown floodplain meadow in sun: closed sward, 1 m bare wheel track | Leonhard Lenz | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_in_Niederfinow_2021-07-17_04.jpg) |
| meadow_hay-bale_AnRo0002.jpg | Tussocky sward 20 to 40 cm beside a bale; a dry strip in a hollow | AnRo0002 | [Commons](https://commons.wikimedia.org/wiki/File:20131109Karl-Ludwig-See05.jpg) |
| meadow_flower-drifts_GerdaArendt.jpg | Red campion drift about 15 m wide in sun, thinning in tree shadow | Gerda Arendt | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_of_wildflowers,_Oberauroff.jpg) |
| meadow_dandelion-patches_GerdaArendt.jpg | Dandelions in 1 to 3 m patches, 10 to 20 % of the ground | Gerda Arendt | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_with_dandelion_near_Lindenm%C3%BChle,_Lindenholzhausen.jpg) |
| meadow_wet-hollow_GerdaArendt.jpg | Wet seep 8 m wide, 30 % bare, beside a short dense knoll | Gerda Arendt | [Commons](https://commons.wikimedia.org/wiki/File:Ehrenbach_in_wet_meadow.jpg) |
| forest-edge_meadow-edge_Jebulon.jpg | Park edge: tall grass runs to the crown shadow line | Jebulon | [Commons](https://commons.wikimedia.org/wiki/File:Prairie_et_for%C3%AAt_parc_Champs_sur_Marne.jpg) |
| forest-edge_mantle-fringe_Lendskaip.jpg | Natural edge: herb fringe, shrub mantle, canopy over 5 to 10 m | Lendskaip | [Commons](https://commons.wikimedia.org/wiki/File:Een_bosrand,_met_een_mantel_en_een_zoom.jpg) |
| forest-edge_path-to-edge_Z3lvs.jpg | Old field to aspen edge: a ragged 20 m zone of shrub clumps | Z3lvs | [Commons](https://commons.wikimedia.org/wiki/File:Footpath_through_a_grassy_meadow_toward_the_forest_edge,_Potawatomi_State_Park,_Wisconsin.jpg) |
| forest-floor_herbs-in-gap_GerdaArendt.jpg | Bare litter under closed beech; herbs and grass in 2 to 4 m at the gap | Gerda Arendt | [Commons](https://commons.wikimedia.org/wiki/File:Kesselbach,_beech_forest.jpg) |
| forest-floor_trunk-base_eltommo.jpg | Moss and litter rings about 0.5 m at trunk bases; grass in clumps | el_tommo | [Commons](https://commons.wikimedia.org/wiki/File:FFH_Unterwesterwald_bei_Herschbach_(04).jpg) |
| forest-floor_boulders_LeonhardLenz.jpg | 1.5 to 2 m boulders with a 0.3 to 0.5 m bare rim in a beech wood | Leonhard Lenz | [Commons](https://commons.wikimedia.org/wiki/File:NSG_Br%C3%BCsenwalde_2021-05-29_76.jpg) |
| forest-floor_boulder-bare_GraphPixel.jpg | 2 m boulder on a trodden 1 to 2 m apron of bare soil | Graph Pixel | [Commons](https://commons.wikimedia.org/wiki/File:Heronger_Buschberge_Teufelsstein.jpg) |

**Read off the photographs [A]:** open meadow is closed cover, bare only in tracks; under closed beech the floor is bare litter and grass returns within 2 to 4 m of a gap; trunk bases carry a 0.5 m moss and litter ring, boulders a 0.3 to 0.5 m rim (1 to 2 m where trodden); drifts run from 1 to 3 m patches to bands 15 m wide and thin in shade; wet hollows are 5 to 10 m across. No CC0 photograph of a dry knoll in summer or a grass gradient under the first crowns was found: those rest on the numbers above.

**Targets:**

| Target | Value | Checked by |
| --- | --- | --- |
| Shade | Density never higher in shade; under half within 0.6 of a crown radius | `Build_AnySeed_ThinsUnderCrownsAndBaresFootprints` |
| Footprints | No grass or flower inside a trunk's or rock's footprint | Same test |
| Edges | Neighbouring fields within 2 of 255 (4 for kind weights) | `Build_NeighbouringNodes_AgreeOnSharedEdges` |
| Flowers | 5 to 10 % of open meadow in flower | Preview `flowerPercent`, meadow sheet |
| Cover | Open meadow at least 80 % covered (bare ground 2 to 10 %, dry patches thinner) | Preview `coverPercent`, meadow sheet |

## Design and results

What N6a built (`SurfaceGrass`, [procedural-content.md](../design/procedural-content.md#grass-field)) against the research above. Measured cost and the sheets: [nature-results-grass.md](../plans/nature-results-grass.md#n6a-grass-field).

| Item | Chosen | From |
| --- | --- | --- |
| Texels | 4 per quad, 257 per side, 0.3 m on Earth | Ghost's 0.39 m [S] |
| Light | Density `((L − 0.03) / 0.67)^0.6`: 0.81 at 50 %, 0.44 at 20 %, 0.26 at 10 %, 0 at 3 % | Section 2's table |
| Crowns | Each stops its opacity (0.65 broadleaf: the sky still reaches under one; three overlapping leave 5 %) inside its radius, fading over 1.5 m; overlaps multiply; distances seen from above the tree | 5 to 10 % under closed beech |
| Sun offset | None, so the field needs no body axis or season; a Look Revision can add one | Section 2 |
| Footprints | Bare inside the footprint plus the longest texel diagonal (0.57 m on Earth), back to full over the fade: trunks 0.3 m and 0.5 m, rocks their radius and 0.4 m, near the photographs' rings | Section 3, Reference Set |
| Edge | From the crowns: open past the last rim, forest-floor density under closed canopy | Section 4 |
| Moisture | 30 m noise as a rank plus 5 × the height's Laplacian; dry ground keeps 0.8 of the cover | Section 5 |
| Kinds | Meadow 0.55 m, wet 0.75 m, dry 0.38 m, woodland 0.3 m, by light and moisture niches | Sections 1, 5, 7 |
| Flowers | Drifts where 20 m noise passes its 80th percentile; 40 % flowers at the heart, 1 % elsewhere, sun only | Section 6 |
| Node edges | Shared ground points, neighbours' instances (`ScatterChunk.Around`), noise points and hollow samples; exact except within about 40 m of a cube corner | — |

It allocates nothing per Node. The Targets table above names the tests.
