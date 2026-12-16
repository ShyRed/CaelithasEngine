# Forest sample research (CaelithasEngine) - 2026-12

Date: 2026-12-16. Legend: [V] = primary source opened this session; [S] = secondary source or search summary, not opened; [M] = from memory, re-verify; [calc] = our arithmetic; [A] = analysis. Numbers refer to the source list.

Scope: how the forest sample paces a first walk from a start meadow into the trees, and what stand numbers make the Recipe read as a real temperate forest (species mix, spacing, shrubs, ground layer, clearings). The exit criterion is at least 400 trees per hectare of three species (broadleaf, conifer, birch), one bush, grass and flowers, and two rock kinds.

## 1. Pacing the first walk into a forest

**Findings**
- [V] The Witcher 3 world team places large to small (big trees, then small trees, then ferns and grass) with brushes, then deletes and moves plants by hand so the result looks natural. Where a plain meets woodland they blend vegetation by hand. They say long treks through woods feel monotonous and break them up "with some clearings, terrain height, or water". [1]
- [V] Guerrilla's GDC 2017 talk and Sucker Punch's GDC 2021 talk are rule-driven, GPU-run placement graphs. The session pages say artists can still paint a tree line by hand. Neither page says anything about clearings, density or readability, and we did not see the slides. [2][3]
- [S] A level-design chapter says each sight line is a design decision: it shows a landmark to walk toward (a tower, a glowing tree), hides threats enough that they are not ambushes, and holds parts of the space back. [4] A forum answer on linear forest levels says keep a clear path, put a notable tree or mountain to one side, and avoid turns over 45 degrees (search summary; the page returned 403). [5]
- [S] A hobby-project issue describes an even 42% forest with no gaps: the hero vanishes among trunks. Its fix is glades plus a winding path. Weak evidence, but it names our failure case. [6]
- [A] No source gives numbers for sight-line length or clearing spacing. The numbers in section 6 are our choices.

## 2. The forest edge as a threshold

**Findings**
- [S] Alpine forestry guidance (search summary of two Austrian and Swiss sheets) sets an edge with three belts from the open side in: a herb fringe (Krautsaum), a shrub belt (Strauchgurtel), and a forest mantle (Waldmantel). Widths: herb fringe at least 3 m and best 5 to 10 m, shrub belt at least 5 m and best 5 to 10 m, mantle at least 10 m and best 15 to 20 m (about 10 m in practice). Total edge depth 10 to 30 m. [7]
- [V] A Swiss survey found nearly all studied edges had a continuous herb strip, the shrub belt was less developed, and the average edge was over 10 m deep. Bramble was the common problem species. [8]
- [V] A gradual edge, with young trees or bushes in front, cuts the chance that wind gets under the canopy and uproots outer trees. Edge trees also differ from interior ones. [9]
- [M] Birch is a light-demanding pioneer, so it sits at edges and in gaps. Common mantle shrubs: hawthorn, blackthorn, hazel, elder, wild rose.
- [A] A real edge is a ramp over 15 to 30 m: herbs, shrubs, low young trees, then the canopy. A hard line of full-height trunks is the "wall of trunks" to avoid.

## 3. Stand numbers for a temperate mixed forest

**Findings**
- [V] Eastern North American old-growth deciduous forests (Keddy 1994, a review): canopy trees (over 10 cm DBH) at 398 stems/ha (range 184 to 1127); all forests recorded 496 stems/ha for deciduous, 623 for mixed, 721 for coniferous. Basal area 36 m2/ha in old growth and 32 m2/ha across mature forests. Young forests 10 to 24 m2/ha. Three to four species make 70% of canopy stems in deciduous forest (2.9 in mixed). Standing dead trees are 98 to 125 per ha. [10]
- [S] Mature beech: 386 stems/ha at 127 years and 486/ha at 103 years in eastern Austria; 496 stems/ha and 30 m2/ha in a managed Apennine stand; 184 stems/ha and 58 m2/ha in old growth. German Schober table: about 27 m2/ha at age 60 to 80 and 32 at 120. Search summaries of papers, not opened. [11]
- [S] Current stands carry 17 to 20% fewer trees than yield-table stands of the same age. Height at age 100 is 29 to 33 m for beech, oak and spruce on good sites, and about 20 m for birch. [12]
- [S] Germany (BWI 2022): average age 82 years. BWI 2012 counts 7.6 bn trees of 7 cm DBH or more: about 660 per ha over about 11.5 M ha [calc]. [13]
- [S] Great Britain's 1995 to 1999 woodland survey: mean cover of upper canopy 27%, lower canopy 44%, shrub layer 30%, field layer 57%, ground layer 56% (all woodland types). Woodland is defined at 20% canopy cover or more. [14]
- [calc] 500 stems/ha at 32 m2/ha means a quadratic mean DBH of about 29 cm. A 4 m crown radius covers 50 m2, so 500 crowns give 2.5 times the ground area: a closed canopy.
- [A] 400 to 600 stems/ha at 10 cm DBH and up matches mature mixed forest, not a young stand (thousands per ha).

## 4. Hard-core spacing under Matern II

**Findings**
- [V] Matern II thinning of a Poisson process of intensity lambda with hard-core radius r keeps points at a density of (1 - exp(-lambda pi r^2)) / (pi r^2). The ceiling as lambda grows is 1 / (pi r^2). [15]
- [V] Pommerening and Stoyan describe the Matern hard-core process as a model for older forests, where trees cannot sit closer than a minimum distance from competition or thinning. [16]

**Numbers** ([calc] from the formula; parent intensity per ha needed to keep the target):

| Hard-core r | Ceiling per ha | Parent for 400 | Parent for 500 | Parent for 600 |
| --- | --- | --- | --- | --- |
| 1.5 m | 1415 | 470 | 617 | 781 |
| 2.0 m | 796 | 556 | 788 | 1116 |
| 2.5 m | 509 | 784 | 2039 | impossible |

- [calc] Radius 2.5 m cannot reach 500 per ha in practice. A square grid at 500 per ha has 4.5 m spacing, so radius 2.0 m gives irregular trunks, not rows.

## 5. Gaps, shrubs and ground layer

**Findings**
- [S] Natural gaps in beech and oak-beech forests are mostly small: 60% under 100 m2 in a Carpathian oak-beech stand; 85% under 250 m2 in a Slovak primeval beech forest. Gap fractions of 3 to 19% of area are reported from ground surveys, far lower from remote sensing.  [18]
- [M] Grass and flowers thrive in gaps and edges, thin under a closed canopy of beech and spruce where light at the floor is a few percent, and give way to leaf litter, moss and bare ground. Boulders on forest floors are sparse and clumped near slopes and old windthrow. We found no inventory number for boulder frequency.

## 6. What this means for the sample's Recipe

All values are [A] design choices built on sections 1 to 5, to be tuned by screenshots.

**Trees**
- Interior target: 550 stems/ha at 10 cm DBH or more (margin over the 400 criterion). Count the criterion over interior hectares, not the meadow.
- Matern II hard-core radius 2.0 m for all species, parent intensity about 930 per ha (kept 550). Thin all three species in one pass so trunks never overlap across species.
- Species mix, interior (fraction of stems): broadleaf 0.45, conifer 0.30, birch 0.25. Within the first 40 m inside the edge: birch 0.40, broadleaf 0.35, conifer 0.25.
- Heights: broadleaf 24 to 30 m, conifer 24 to 32 m, birch 16 to 22 m, each with plus or minus 15% random variation. Add about 10% young trees of 6 to 12 m, placed in the gaps and the edge ramp.
- For about 30 m2/ha basal area: DBH broadleaf 35 to 50 cm, conifer 30 to 45 cm, birch 18 to 28 cm.

**Layout (metres from the start point; the start is in an open meadow)**
- Meadow: radius 60 to 80 m, no trees, sky open.
- Forest edge: the first trunks at 90 to 120 m, in sight from the start. Edge ramp 25 m deep: herb fringe 6 m, shrub belt 8 m, young-tree mantle 11 m. Tree density rises from 0.3 to 1.0 of the interior value over the ramp, and height from 30% to 100% of the interior.
- Make the edge line wavy, with two or three bays of 10 to 20 m.
- Path: a trail 3 m wide from the meadow into the forest, with no trees in its band, bends of 45 degrees or less, and a sight line of 30 to 60 m.
- Landmark: one oversized broadleaf, 1.25 times the interior height, at the first clearing, with its crown rising above the canopy so it is seen from the meadow.
- Clearings: three inside the forest, first at 60 to 90 m inside the edge, then every 100 to 150 m. Each is 12 to 20 m in radius (a diameter of 1 to 1.5 times tree height) with a soft 6 m rim, together 8 to 12% of the forest area. Use a noisy radius, not circles.

**Bushes (one kind)**
- Edge shrub belt: one bush per 12 m2 of belt, about 80 per 100 m of edge, in clumps of 3 to 7.
- Interior: 60 per ha, mostly within 6 m of a clearing rim or path, and about 20 per ha deeper in.

**Grass and flowers**
- Meadow and herb fringe: grass density 1.0 (full). Flowers at 25 to 35% of the grass count in the meadow, clustered, and 40% in the fringe.
- Under canopy: scale grass by local light. Fall from 1.0 in a clearing, to 0.35 at the edge of the mantle, to 0.15 in the interior. Flowers fall to 0.05 in the interior and return to 0.4 in clearings.
- Drive both from a light mask (clearings, edge ramp, path), not from nearest-trunk distance, since at 500 stems/ha every point is within 4 m of a trunk.

**Rocks (two kinds)**
- Interior: 4 boulders and 2 slabs per ha, clumped in groups of 2 to 4 near the path and clearings, with the rest as singles. Edge and meadow: 2 per ha, so the start has a few readable landmarks. [M] No inventory source; an unmeasured guess.

## Sources

1. 80.lv, World Building of Witcher 3 (opened). https://80.lv/articles/world-building-of-witcher-3
2. GDC Vault, GPU-Based Run-Time Procedural Placement in Horizon: Zero Dawn (session page opened). https://gdcvault.com/play/1024700/GPU-Based-Run-Time-Procedural
3. GDC Vault, Samurai Landscapes: Building and Rendering Tsushima Island on PS4 (session page opened). https://gdcvault.com/play/1027352/Samurai-Landscapes-Building-and-Rendering
4. Compelling by Design, chapter 15, level design as spatial craft (opened). https://www.socratopia.app/library/game-design-compelling-en/chapter-15
5. GameDev.net, how to design linear forest levels (403; search summary). https://gamedev.net/forums/topic/694704-how-to-design-linear-forest-levels-in-videogames/
6. Veslandia issue 81, wildwood glades and a deer path (search summary). https://github.com/ShawnJSpencer/Veslandia/issues/81
7. Waldrand guidance sheets (search summary; PDFs not read): https://www.fnp-fna.ch/onewebmedia/Infoblatt_Lebensraum_Waldrand.pdf
8. waldwissen.net, Okologische Aufwertung von Waldrandern (opened). https://www.waldwissen.net/de/lebensraum-wald/naturschutz/artenschutz/oekologische-aufwertung-von-waldraendern
9. Wikipedia, Woodland edge (opened). https://en.wikipedia.org/wiki/Woodland_edge
10. Keddy, Forest Structure in Eastern North America, 1994, Table 2 (PDF opened). https://www.eomf.on.ca/media/k2/attachments/structure.pdf
11. Beech stand data (search summaries): Austrian stand table https://www.researchgate.net/publication/226912617 ; Schober basal area, Freiburg study https://storage.freidok.ub.uni-freiburg.de/publications/269639/
12. Yield tables and site index (search summaries): https://www.ncbi.nlm.nih.gov/pmc/articles/PMC4175583/ ; https://link.springer.com/article/10.1007/s00468-025-02692-0
13. Bundeswaldinventur 2022 brochure and 2012 results (too large to fetch; search summaries). https://www.bundeswaldinventur.de/fileadmin/Projekte/2024/bundeswaldinventur/Downloads/BWI-2022_Broschuere_bf-neu_01.pdf
14. Forest Research, National Inventory of Woodland and Trees 1995-1999 (search summary). https://forest.eea.europa.eu/resolveuid/cc91f0a9-2db9-4006-904a-6cfa705997d6/@@download/file
15. Keeler, Simulating Matern hard-core point processes (opened). https://hpaulkeeler.com/simulating-matern-hard-core-point-processes/
16. Pommerening and Stoyan, Edge-correction needs in estimating indices of spatial forest structure (PDF opened). https://www.pommerening.org/wiki/images/9/9b/For72.pdf
18. Gap studies (search summaries): https://esajournals.onlinelibrary.wiley.com/doi/full/10.1890/ES14-00390.1 (403) ; https://www.sciencedirect.com/science/article/abs/pii/S037811271300501X
