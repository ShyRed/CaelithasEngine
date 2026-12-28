# The forest by context: research and Reference Set for N7c

Date: 2026-12-21. Status: N7c's research and Reference Set. Slice N7c gives each tree of the sample's forest a light context (open, edge or interior) from the stand's density around it. It also fixes the stand-grown Norway spruce (#177). Tags as in [README.md](README.md): [V] verified in the source we read, [S] secondary, an abstract or a search summary, [M] unchecked, an estimate, [calc] our arithmetic, [A] our assessment.

Most primary sources here were paywalled or blocked to the fetch tool, so few numbers are [V]. They choose a rule and its ranges; they are not constants the tests pin. The species' architecture and the earlier crown photographs are in [nature-species-architecture.md](nature-species-architecture.md) and [nature-species-reference.md](nature-species-reference.md). Edge and density targets for the sample are in [forest-sample.md](forest-sample.md).

## 1. Which neighbours count

- **Radius.** In old-growth beech, the direction of crown displacement correlated best with neighbour pressure from neighbours within 12 m, by basal area and relative position (Schröter, Härdtle and von Oheimb 2012) [S]. Distance-dependent competition indices have no standard radius. The siplab vignette uses 6 m as an example [S]. Lorimer (1983) ties the radius to a multiple of the mean crown radius, since a fixed radius understates competition as stems die [S].
- **Counts at the sample's density** (550 stems/ha, 0.055 per m²; Poisson expectation; Matérn thinning makes counts more regular) [calc]:

| Radius | Full disc (interior) | Half disc (edge) |
| --- | --- | --- |
| 6 m | 6.2 | 3.1 |
| 8 m | 11.1 | 5.5 |
| 10 m | 17.3 | 8.6 |
| 12 m | 24.9 | 12.5 |

- Mean spacing is 4.3 to 4.6 m, and the mean crown radius at full cover is about 2.4 m (10,000 / 550 = 18 m² each) [calc].
- **Lopsidedness.** Where neighbours stand evenly round a tree, their mean offset is near 0. For a half disc of uniform density it is 4R / (3π) ≈ 0.42 R [calc]. The mean offset tells an edge tree from an interior one, which the count alone cannot.

## 2. How crowns respond

- **Displacement toward free space.** In old-growth beech (Serrahn), the crown centre stands a mean 1.95 m from the stem base, 0.37 of the crown radius, away from the neighbour-pressure vector of size, distance and position (Schröter 2012) [S]. In Sudeten relict beech the mean is about 1.5 m, mostly downslope [S]. The trees around also shape crown asymmetry in spruce and birch (Russ J Ecosyst Ecol 2016) [S], with no numbers found.
- **Edge depth.** A review found edge influence on crown length weak and no deeper than about 20 m [S]. Gap-border trees have lower crown bases and larger crown volumes than interior trees (Bohnhorst et al. 2024, TLS, 249 trees) [S]. Forestry's edge mantle of 10 to 20 m is in [forest-sample.md](forest-sample.md) [S].
- **Spruce live crown ratio.** 0.62 to 0.75, similar for edge and interior trees, in strip-cut stands (Frontiers in Plant Science 2021) [V]. Crown length over height in a Czech and Austrian leaf-area table runs 0.37 to 0.58 from pole to mature stands [S]. An open-grown spruce keeps live limbs nearly to the ground, 0.8 to 1.0 [M]. Crown ratio rises as density falls (Pretzsch) [S]. A stand-grown spruce's bulk crown, where most of its foliage is, is the upper 40 to 60%, not the upper quarter; its live crown runs lower, to its lowest live limb [A].
- **Spruce limb thickness.** Branch diameter rises strongly as density falls (Mäkinen et al. 2003) [S]. The thickest limb at 2 to 3 m is 0.09 to 0.10 of the stem's radius, as N7b cited ([nature-species-architecture.md](nature-species-architecture.md)) and #177 repeats; not re-checked here.
- **Birch and beech in stands.** Birch needs a live crown of at least half its height to keep growing (Zalitis and Zalitis 2007) [S]. Birch is a pioneer with a high crown base and sits at edges and in gaps ([forest-sample.md](forest-sample.md)). No beech crown-ratio source was found. N7b's interior beech reaches 0.55.

## 3. The rule N7c uses [A]

- **Radius** R = 15 m. That is about four stem spacings at 550 a hectare, about 39 neighbours inside a stand and 20 at an edge [calc].
- **Open** when fewer than 3 neighbours stand within R.
- **Edge** by Rayleigh's test on the neighbours' offsets oᵢ: |Σ oᵢ|² ≥ 4 · Σ |oᵢ|².
  - Trees standing evenly around a tree pass with a chance of about e^−4, 2% [calc].
  - A half disc of N neighbours scores about 0.36 N, so about 7 at an edge [calc].
- **Interior** otherwise.
- **Why not the count or the mean offset at 10 m:** at 10 m an interior tree's mean offset spreads about 0.12 R per axis [calc], so a threshold of 0.2 R would mark about a quarter of interior trees as edge.
- **Direction:** away from Σ oᵢ. The tree Generator's Edge crown leans to its +X side ([flora-generators.md](../design/flora-generators.md#trees)), so the Scatter turns +X to face the gap.
- **Measured** on the Procedural tests' ground, 550 stems a hectare, with the edge on an altitude contour:
  - at R = 15 m and k = 4, all 84 trees more than R + 2 m inside are Interior;
  - all 22 within R/4 of the edge are Edge, and all face the open ground within R to within 30°;
  - Edge trees stand a mean 4.2 m from the contour.
  - At R = 10 m, 7 of 15 edge trees were Edge.
  - The same stand thinned to a density of 0.02, from 0.7, is 45% Open.
- **Stand-grown spruce** (#177): its stand was as dark as its dense crowns made it, darker than a beech stand, though closed spruce lets 4% of the sky reach the floor against beech's 1.3% ([nature-forest-light.md](nature-forest-light.md)). The tree Generator's `StandShade` of 0.5 brings its live crown to 0.65, inside section 2's measured 0.62 to 0.75. The 0.8 it had first reached that only by needles that lay inside the trunk; without them it gave 0.57.

## 4. Photographs

Five new, all CC0 as their own file pages state, in the reference library under `scenes/forest-edge/`, outside the repository (`CLAUDE.local.md` names the folder). No photograph is committed.

| File in the library | Shows | Author | Source |
| --- | --- | --- | --- |
| `forest-edge_meadow-spruce_Ballapete.jpg` | Meadow facing a mixed edge at 10 to 150 m: edge spruces keep dense live crowns down to the meadow on the open side | Ballapete | [Commons](https://commons.wikimedia.org/wiki/File:Forbach_am_Waldrand_an_Waldwiese.jpg) |
| `forest-edge_broadleaf-wall_Ballapete.jpg` | Broadleaf edge at 10 to 30 m across a meadow: leaves reach the ground on the open side, no boles visible | Ballapete | [Commons](https://commons.wikimedia.org/wiki/File:Forbach_am_Waldrand_an_Waldwiese_mit_Herbstzeitlosen.jpg) |
| `forest-edge_spruce-track_RolandKnobloch.jpg` | Spruce and pine edge beside a meadow track at 2 to 20 m: live green limbs low on the open side, dead twigs inside; a spruce wall to the ground beyond | Roland Knobloch | [Commons](https://commons.wikimedia.org/wiki/File:Landappbw_1106390_1824_Waldrand_Zwischen_Rappenhof_und_Linsenhof.jpg) |
| `forest-edge_broadleaf-open-side_RolandKnobloch.jpg` | Broadleaf edge in spring leaf at 15 to 30 m: crowns low and spread toward the meadow, short boles | Roland Knobloch | [Commons](https://commons.wikimedia.org/wiki/File:Landappbw_1118946_4871_Waldrand_Zwischen_Alfdorf_und_Pfahlbronn.jpg) |
| `forest-edge_spruce-low-limbs_WolfgangStanglmeier.jpg` | Spruce edge at 5 to 15 m in winter: dense live limbs down to 1 to 2 m on the open side, a dark interior behind | Wolfgang Stanglmeier | [Commons](https://commons.wikimedia.org/wiki/File:Picknicktisch_am_Waldrand_n%C3%B6rdlich_Spurkenbach.jpg) |

Earlier photographs used here are already listed in [nature-species-reference.md](nature-species-reference.md), [nature-growth-reference.md](nature-growth-reference.md) and [forest-sample.md](forest-sample.md): the stand-grown crowns `flora/*/…_crownstand_*`, the forest interiors in `scenes/forest-interior/`, and the meadow edge (Jebulon). Two stand spruces, `spruce_crownstand_AnRo0002-2.jpg` and `-5.jpg`, show live crowns over the upper 40 to 55% of the height, at most 0.08 to 0.12 of the height wide in radius, with drooping limbs [M, measured on the photographs].

## 5. Targets and their checks

| Target | Range | Checked by |
| --- | --- | --- |
| Trees more than R + 2 m inside a stand's edge | at least 90% Interior (measured 100%) | Scatter property test |
| Trees within R / 4 of the edge | at least 80% Edge, 90% of them with +X within 30° of the open ground (measured 100%, 100%) | Scatter property test |
| The stand thinned to a density of 0.02, from 0.7 | over 30% Open (measured 45%), under 2% in the full stand | Scatter property test |
| Interior spruce live crown ratio | 0.62 to 0.75 [V]; the leaf-area table's 0.4 to 0.6 [S] is the bulk crown, 0.50 at the 10th percentile of leaves | tree crown property rows |
| Interior spruce crown radius at its widest | at least 0.08 H; 0.08 to 0.12 H in the photographs [M] | tree crown property rows |
| Spruce thickest limb near the crown base over the stem's radius | 0.09 to 0.10 measured in stands [V]; open-grown trees carry thicker | recorded (about 0.07 stand-grown, 0.17 open) |
| Edge crowns from the meadow | live crowns to the ground on the open side, as the five photographs | Edge sheet, maintainer |

## Sources

1. Schröter M, Härdtle W, von Oheimb G (2012). Crown plasticity and neighborhood interactions of European beech in an old-growth forest. Eur J For Res 131:787–798. https://link.springer.com/doi/10.1007/s10342-011-0552-y [S]
2. Spatial pattern of relict beech forests in the Sudetes. J For Sci 62:293–305 (2016). https://jfs.agriculturejournals.cz/pdfs/jfs/2016/07/01.pdf [S]
3. Norway spruce in strip cuts. Frontiers in Plant Science (2021). https://www.frontiersin.org/journals/plant-science/articles/10.3389/fpls.2021.703674/full [V]
4. Non-destructive substitutes for leaf area in Norway spruce stands. https://pmc.ncbi.nlm.nih.gov/articles/PMC2954308 [S]
5. Bohnhorst et al. (2024), gap-border crowns by TLS. Forest Ecosystems. https://doaj.org/article/88c4e14916b04c3695e93b1afb0a8871 [S]
6. Mäkinen H et al. (2003). Branch characteristics of Norway spruce. Forestry 76(5):525. https://jukuri.luke.fi/items/c786c00e-4415-44b6-a5fc-81c1e191384d/full [S]
7. Lorimer CG (1983). Tests of age-independent competition indices. For Ecol Manage. https://harvardforest1.fas.harvard.edu/publications/pdfs/Lorimer_ForestEco&Manag_1983.pdf [S]
8. siplab competition-index vignette. https://cran.r-project.org/web/packages/siplab/vignettes/cindex.pdf [S]
9. Zalitis T, Zalitis P (2007). Baltic Forestry 13:61–67. https://balticforestry.lammc.lt/bf/PDF_Articles/2007-13[1]/61_67%20Zalitis%20T%20&%20Zalitis%20P.pdf [S]

Not read: Seidel et al. 2011 (crown plasticity by TLS), Pretzsch's crown-asymmetry papers, Mäkinen and Colin, Kantola and Mäkelä 2004.
