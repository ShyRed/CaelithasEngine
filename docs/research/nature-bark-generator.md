# Bark Generator: fracture, layers and the Reference Set for N5c

Date: 2026-12-17. Research for slice N5c, building on [nature-leaf-reference.md](nature-leaf-reference.md) (N0a: one brown Voronoi template for every species, plates stretched 4:1) and [visual-foundation-generators.md](visual-foundation-generators.md) section 3. Tags as there: [V] read this session from the primary source, [S] secondary or search summary, [M] memory, [calc] our arithmetic, [A] analysis, [meas] measured here from a photograph.

Species: `Broadleaf` is European beech (*Fagus sylvatica*), `Birch` silver birch (*Betula pendula*), `Conifer` Norway spruce (*Picea abies*), and `Furrowed` pedunculate oak (*Quercus robur*), the classic fracture bark.

## 1. Fracture

### Lefebvre and Neyret 2002 [V]

"Synthesizing Bark", Eurographics Workshop on Rendering, pp 105 to 116 ([PDF](https://inria.hal.science/inria-00537488/file/bark.pdf)).

- **Model:** bark is a stack of strips around the trunk, each a chain of quasi-rigid epidermis elements and soft fracture elements, simulated in 1D. Strips couple only through cracks running from one to the next. Growth is radial, cracks run along the trunk, and the bark is elastic in the short term and plastic in the long term.
- **Opening:** each step a strip lengthens by the girth's growth; an element breaks where its relative lengthening passes a threshold `S + A·rnd`. A weakness map, plus jitter, picks the weakest place. The noise amplitude `A` sets the density of cracks.
- **Widening:** the strain left after a break becomes the crack's width, so the earliest cracks are the widest.
- **Running on:** a crack enters the neighbouring strip when its length over its width passes a jittered threshold. It follows the line of greatest strain with an angular jitter, so cracks interlace and leave narrow strips between them.
- **Outputs:** crack outlines and widths, epidermis and fracture textures, and a depth profile across each crack for relief. It tiles with cyclic boundaries and takes under a second. No botanical numbers: every parameter is tuned by eye.

### Others

- **Federl and Prusinkiewicz 2004** [S] ([ICCS 2004](https://algorithmicbotany.org/papers/fracture.iccs2004.pdf)): finite elements on a bilayer; the parameters are layer thickness and fracture toughness. Heavier than we need, and no numbers.
- **Dale et al. 2014** [S] ([Annals of Botany 114:629](https://pmc.ncbi.nlm.nih.gov/articles/PMC4217681/)): grass-tree bark, where the ratio of growth along and around the trunk turns vertical cracks into reticulate and diamond patterns. A lever, not a measurement.
- **Production layers** [V] (80.lv's Substance bark, cited in visual-foundation-generators.md): plates, a height per plate, micro-noise, moss in the hollows, and a palette from photographs.

### What we built [A]

`BarkFracture` keeps Lefebvre and Neyret's strips, with stress from shear lag instead of a spring chain: a plate glued to the wood carries tension that grows with distance from its free edges, so a cell's stress is its distance to the nearest crack in its strip, capped at twice a critical length. A cell breaks where that over its strength (one minus the weakness) is greatest. Twelve steps lower the threshold, so the first cracks open at the weakest places and end widest and deepest, and plates finish one to two critical lengths wide. That ties the furrow spacing to one Recipe number. A crack runs on while the ratio stays above a share of the threshold, turning at a cost, and joins a crack it meets. The same model across the trunk, with the furrows blocked, cuts the ridges into plates or scales.

## 2. Reference Set

The photographs are in the reference library under `flora/beech/`, `flora/birch/`, `flora/spruce/` and `flora/oak/`, outside the repository (`CLAUDE.local.md` names the folder). Each is CC0 or public domain as its own file page states. No photograph is committed.

### Photographs

| Subject | Shows | Source | Author | Licence |
| --- | --- | --- | --- | --- |
| beech | Trunk close-up; smooth grey bark with burls, cracks and lichen; rougher than typical | [Rotbuche_Stamm_Rinde.JPG](https://commons.wikimedia.org/wiki/File:Rotbuche_Stamm_Rinde.JPG) | Angela Huster | CC0 |
| beech | Close-up, smooth grey trunk with white spots of lichen | [Bark_of_Fagus_sylvatica_with_white_spots.jpg](https://commons.wikimedia.org/wiki/File:Bark_of_Fagus_sylvatica_with_white_spots.jpg) | Jugrü | Public domain |
| beech | Close-up, smooth bark with nodules, green algae film | [Beech_Bark_nodules.JPG](https://commons.wikimedia.org/wiki/File:Beech_Bark_nodules.JPG) | Rosser1954 Roger Griffith | Public domain |
| beech | Old trunk at about 1 m, burrs, canker and ridges (damaged) | [Beech_bark_burrs_and_canker.JPG](https://commons.wikimedia.org/wiki/File:Beech_bark_burrs_and_canker.JPG) | Rosser1954 | Public domain |
| beech | Whole trunk at mid distance in winter, smooth grey with moss patches | [20140212Fagus_sylvatica7.jpg](https://commons.wikimedia.org/wiki/File:20140212Fagus_sylvatica7.jpg) | AnRo0002 | CC0 |
| beech | Looking up a forked trunk; elephant-hide wrinkles below the fork | [20140212Fagus_sylvatica6.jpg](https://commons.wikimedia.org/wiki/File:20140212Fagus_sylvatica6.jpg) | AnRo0002 | CC0 |
| beech | Mature trunk at eye height in a stand, smooth silver grey | [Fagus_sylvatica1_Fischerhölzli_Honeret.jpg](https://commons.wikimedia.org/wiki/File:Fagus_sylvatica1_Fischerh%C3%B6lzli_Honeret.jpg) | Hubi47 | CC0 |
| birch | Mature trunk section, focus-stacked | [Birch_trunk_with_bark_in_Norrkila.jpg](https://commons.wikimedia.org/wiki/File:Birch_trunk_with_bark_in_Norrkila.jpg) | W.carter | CC0 |
| birch | Close-up of a mature trunk: white bark peeling in strips, dark fissured patches | [Bark_on_birch_in_Norrkila.jpg](https://commons.wikimedia.org/wiki/File:Bark_on_birch_in_Norrkila.jpg) | W.carter | CC0 |
| birch | Old trunk, dark, deeply fissured bark with white patches between the ridges | [Bouleau_verruqueux_Tronc_2.jpg](https://commons.wikimedia.org/wiki/File:Bouleau_verruqueux_Tronc_2.jpg) | Vassil | Public domain |
| birch | Trunk at eye height: white bark with dark diamond-shaped scars | [20130315Birke_Hockenheim2.jpg](https://commons.wikimedia.org/wiki/File:20130315Birke_Hockenheim2.jpg) | AnRo0002 | CC0 |
| birch | Close-up of white bark with dark horizontal lenticels (a fallen trunk) | [Silver_Birch_Bark.JPG](https://commons.wikimedia.org/wiki/File:Silver_Birch_Bark.JPG) | Rosser1954 Roger Griffith | Public domain |
| birch | Young trunk close up: creamy white bark, lenticels, a dark branch scar | [20191119Betula_pendula4.jpg](https://commons.wikimedia.org/wiki/File:20191119Betula_pendula4.jpg) | AnRo0002 | CC0 |
| birch | Whole trunk at about 10 m: white upper bark, dark fissured base | [Vízhajtás1.JPG](https://commons.wikimedia.org/wiki/File:V%C3%ADzhajt%C3%A1s1.JPG) | Syp | Public domain |
| spruce | Mature lower trunk; small scaly plates, reddish grey | [Fichte_Zell,_1.jpg](https://commons.wikimedia.org/wiki/File:Fichte_Zell,_1.jpg) | Rainer Lippert | CC0 |
| spruce | Bark close-up | [Norway_Spruce_bark_detail.jpg](https://commons.wikimedia.org/wiki/File:Norway_Spruce_bark_detail.jpg) | MONGO | Public domain |
| spruce | Close-up of a mature trunk: small flaking grey-brown scales under moss and lichen | [PiceaAbiesBark.jpg](https://commons.wikimedia.org/wiki/File:PiceaAbiesBark.jpg) | Chhe | Public domain |
| spruce | Old trunk at about 2 m: grey-brown scaly bark, dead lower branches | [Spruces_with_branches_at_Myrstigen.jpg](https://commons.wikimedia.org/wiki/File:Spruces_with_branches_at_Myrstigen.jpg) | W.carter | CC0 |
| spruce | Old trunks at 3 to 10 m in a dim stand | [Old_spruces_at_Myrstigen_track.jpg](https://commons.wikimedia.org/wiki/File:Old_spruces_at_Myrstigen_track.jpg) | W.carter | CC0 |
| spruce | Dense even-aged stand: many brown trunks at 5 to 30 m | [Spruce_forest_at_Holma.jpg](https://commons.wikimedia.org/wiki/File:Spruce_forest_at_Holma.jpg) | W.carter | CC0 |
| spruce | Single trunk at about 5 m in sun: reddish brown, finely scaly | [Norway_Spruce_(48578947481).jpg](https://commons.wikimedia.org/wiki/File:Norway_Spruce_(48578947481).jpg) | Dan Keck from Ohio | CC0 |
| spruce | Trunk at about 3 m: reddish-brown scaly bark in sun | [Norway_Spruce_(48578947411).jpg](https://commons.wikimedia.org/wiki/File:Norway_Spruce_(48578947411).jpg) | Dan Keck from Ohio | CC0 |
| oak | Close-up of grey-green ridged plates with orange furrow floors | [Stieleiche_Stamm_mit_Austrieb.jpg](https://commons.wikimedia.org/wiki/File:Stieleiche_Stamm_mit_Austrieb.jpg) | Pedalito | CC0 |

### Measured numbers

Primary sources give bark thickness and albedo per species, but no flora or survey we could read measures furrow spacing, plate size or lenticels for these species. So thickness bounds the depths, and the sizes come from N0a's estimates and ratios measured on the photographs, against the trunk's diameter or the bark's thickness.

| Statistic | Beech | Birch | Spruce | Oak |
| --- | --- | --- | --- | --- |
| Single bark thickness at 20 / 40 cm diameter | 4 / 6.2 mm [calc] from Lojo et al. 2021 [V] and the Czech standard [V] | 3 to 5 mm [A]; no equation found | 6 / 11 to 12 mm [calc] from Stängle et al. 2016 [V] | 11 / 17 mm [calc], Czech oak group [V] |
| Texture with age | Smooth, never fractures; the periderm stretches for over 200 years, shed as dust [S] Packham et al. 2012 | Red-brown, then white with horizontal bands, then white with black diamonds; base deeply fissured into small black knobbly plates [V] BSBI | Closed and red-brown young, grey-brown and scaly towards the base with age [S] | Smooth and grey to about 20 years, then deep furrows along the trunk, shallower cross ones, trapezoidal plates [S] |
| Furrow spacing (plate width) | None | Base: 3 to 8 cm [A] N0a | 2.5 to 5 cm around, 3 to 7.5 cm long [meas] on Lippert, against the trail sign, taken as 10 to 15 cm; "5 to 10 cm" [S] unreliable | 3 to 6 cm [A] N0a, FNA |
| Furrow depth | None | Base: 10 to 30 mm [A] N0a | 2 to 6 mm [A], under the 6 to 12 mm bark | 10 to 20 mm [A], under the 11 to 17 mm bark |
| Lenticels | Small, stay visible [S] | Horizontal dark lenses, 6 to 14% of the stem's diameter long and 10 to 20 times as long as tall, one row every 3.5% of it along the trunk [meas] on Rosser1954's log; paper birch: 3.6 mm on a 2.5 cm and 10.1 mm on a 14.5 cm stem [S] (US PP15768). On a 25 cm trunk [calc]: 15 to 35 mm, about 3,000 a square metre | None | None |
| Albedo, visible | 15% trunks, 10 to 18% by age [V] Pilarski et al. 2008 | 0.22 at 415 nm rising to 0.55 at 925 nm [V] Juola et al. 2020; the most variable species, CV 34 to 46% [V] Juola et al. 2022 | 0.07 at 415 nm [V] Juola et al. 2020; lower-visible group [V] Juola et al. 2022 | Lower-visible group [V] Juola et al. 2022 |
| Hue, linear R/G and B/G | 0.93 to 1.01 and 0.6 to 0.9: grey with a green film [meas] on Jugrü, Rosser1954, AnRo0002 | 1.0 and 0.96 on white bark [meas] on W.carter, AnRo0002 | 0.98 to 1.04 and 1.0 grey, to 0.47 with moss [meas] on MONGO, Lippert, Chhe | 1.03 and 0.69 [meas] on Pedalito |
| Moss and lichen | Bryophytes below 2 m, lichens above [S] SLU | | Height explains about 6% of lichen communities, aspect about 1% [S] Lichenologist | |

### Targets

What the Recipes must hit at 512 texels on a 0.8 m tile. `BarkGeneratorTests.Species_AnySeed_StatisticsMeetTheReferenceTargets` checks each row over Seeds 0 to 3; Preview prints the same statistics beside `target.*`. The photographs' hue ratios set each species' colour, the albedo sources its brightness.

| Target | Beech | Birch, eye height | Birch, base | Spruce | Oak |
| --- | --- | --- | --- | --- | --- |
| Furrow spacing, cm | none | none | 3 to 8 | 2.5 to 7 | 3 to 6 |
| Plate length, cm | none | none | 3 to 12 | 3 to 10 | 5 to 15 |
| Furrow depth, mm | none | none | 10 to 30 | 2 to 6 | 10 to 20 |
| Lenticel length, mm | 1 to 5 | 5 to 30 | any | none | none |
| sRGB luma of the mean albedo | 88 to 125 | 115 to 185 | 35 to 90 | 70 to 115 | 80 to 120 |

### Generated

[meas] `preview bark --stats`, Seeds 0 to 7 at 512, after tuning; every value within its target.

| Statistic | Beech | Birch, eye height | Birch, base | Spruce | Oak |
| --- | --- | --- | --- | --- | --- |
| Furrow spacing, cm | none | none | 5.6 to 5.9 | 3.3 to 3.4 | 4.6 to 5.0 |
| Plate length, cm | none | none | 6.9 to 7.5 | 3.3 to 3.5 | 6.5 to 7.1 |
| Furrow depth, mm | none | none | 14.9 to 16.6 | 3.7 to 4.0 | 11.3 to 12.4 |
| Lenticel length, mm | 3.5 to 3.7 | 20.8 to 21.1 | 27 to 29, mostly hidden | none | none |
| sRGB luma | 109 to 110 | 163 to 164 | 76 to 87 | 111 to 113 | 101 |

**Maintainer's verdict, 2026-12-17:** "Yes, one more round". Birch, the birch base and oak as they were. Beech's lichens were perfect circles, the most generated-looking thing on the sheet: real ones are irregular lobed blotches with soft, frayed edges, varied in size, merging, pale grey-white or greenish, mostly large and low in contrast. Spruce was flatter, more regular and redder than the photographs: real spruce is mostly grey to grey-brown, with thin scales that curl and lift at their edges, varying more in height and tone, and fresh red-brown only where a scale has flaked off. The second round answers both: lobed, frayed colonies with their own tint and density; spruce scales grey with curled rims, more tone and height per scale, and red-brown only in flakes.

## 3. Decisions [A]

- **One tile per species and age, square on the trunk.** 0.8 m at 1,024 texels is 1,280 texels a metre, as dense as the near Leaf Cluster cards. N5d sets the tree's `BarkTileMetres` to it and drops the sample's `TextureScale` (1, 4), which stretches plates 4:1. Rows run up the trunk, as the mesher's v does.
- **Age in the Recipe, not in the tile.** A tiling map cannot know where on the tree it is, so a trunk and a limb take two Recipes (a young limb is `Age` 0), and an old birch's black base is its own Recipe (`BirchBase`).
- **Moss and lichen as masks.** The bundle carries both masks, and the albedo applies them at the Recipe's shares. Driving moss by height and aspect needs the position on the tree, so it waits for a shader or a vertex mask: a follow-up for N5d. Height matters far more than aspect, per the surveys above.
- **Colour from measured albedo.** Each species' outer colour sits at its measured visible albedo. Juola et al.'s per-band spectra are in a Mendeley dataset we could not fetch; per-channel colour is [A] until someone reads it.

## Sources

- Lefebvre and Neyret 2002, [PDF](https://inria.hal.science/inria-00537488/file/bark.pdf). Read [V].
- Stängle et al. 2016, *Canadian Journal of Forest Research* 46:39, [PDF](https://www.biom.uni-freiburg.de/mitarbeiter/dormann/staengle2016canjforres.pdf). Read [V].
- Lojo et al. 2021, *Šumarski list* 145:239, [PDF](https://hrcak.srce.hr/file/377085). Read [V].
- Jankovský et al. 2023, *Croatian Journal of Forest Engineering* 44:95, the Czech bark standard, [PDF](https://crojfe.com/site/assets/files/4837/lowe_95-102.pdf). Read [V].
- Juola et al. 2020, *Silva Fennica* 54(4), [article 10331](https://www.silvafennica.fi/article/10331), and 2022, *Ecology and Evolution*, [doi:10.1002/ece3.8718](https://pmc.ncbi.nlm.nih.gov/articles/PMC8928865/). Read [V]; dataset [doi:10.17632/pwfxgzz5fj.2](https://data.mendeley.com/datasets/pwfxgzz5fj/2) not fetched.
- Pilarski et al. 2008, *Polish Journal of Environmental Studies* 17:773, [PDF](http://www.pjoes.com/pdf-88167-22025?filename=22025.pdf). Read [V].
- BSBI plant crib, [Betula](https://bsbi.org/learn/resources/plant-crib/betula). Read [V].
- Packham et al. 2012 and Atkinson 1992 (Biological Floras), FNA, US plant patent PP15768, the SLU and Lichenologist epiphyte surveys: search summaries only [S].
