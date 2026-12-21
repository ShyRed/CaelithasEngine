# Meadow flowers, debris, root darkening and the ground past the blades

Research for slice N6c (2026-12-21). Builds on [nature-grass-field.md](nature-grass-field.md) (where grass and flower drifts grow, bare ground at trunks), [nature-grass-blades.md](nature-grass-blades.md) (the blades and their distances) and [nature-leaf-generator.md](nature-leaf-generator.md) (contours, venation, optics). None is repeated. Tags: [V] read at the source this session, [S] secondary source or search summary, [calc] our arithmetic, [A] our assumption or default.

Fetch record: the floras (Info Flora, Plantlife, Den virtuella floran) were not reached, so flower sizes come from encyclopaedia pages that cite them [V] and stay to be checked against a flora. The Ghost of Tsushima grass talk (GDC 2021) was not read; its far-field notes are [S].

## 1. Flower heads

| Kind | Head | Petals | Stem | Colour | Source |
| --- | --- | --- | --- | --- | --- |
| Oxeye daisy | 20 to 75 mm (floras 25 to 65) | 15 to 40 white strap-shaped rays, 10 to 20 mm, around a yellow disc | to 80 cm | white, yellow disc | [V] [Wikipedia](https://en.wikipedia.org/wiki/Leucanthemum_vulgare); [S] Flora of NZ |
| Meadow buttercup | about 25 mm | 5 broad, overlapping, glossy | 30 to 100 cm | yellow | [V] [Wikipedia](https://en.wikipedia.org/wiki/Ranunculus_acris) |
| Red campion | 18 to 25 mm | 5, deeply notched (bifid), narrowed to the base | 30 to 90 cm | dark pink | [V] [Wikipedia](https://en.wikipedia.org/wiki/Silene_dioica) |
| Dandelion | involucre 14 to 25 mm wide; head not verified | 40 to over 100 strap-shaped florets | 5 to 40 cm, up to 70 | yellow to orange-yellow | [V] [Wikipedia](https://en.wikipedia.org/wiki/Taraxacum_officinale) |
| Brown knapweed | 20 to 60 mm | a ragged fringe of larger outer florets | 20 to 100 cm | violet-purple | [V] [Wikipedia](https://en.wikipedia.org/wiki/Centaurea_jacea) |

- **Gloss:** buttercup petals reflect no more than about 5% specularly near normal incidence, rising at grazing angles; the matte yellow beneath absorbs blue (carotenoid peaks 425 to 478 nm) [S, [J. R. Soc. Interface 2017](https://pmc.ncbi.nlm.nih.gov/articles/PMC5332578)]. So a petal is a dielectric of F0 about 0.05, its albedo near zero in blue [calc].
- **For us [A]:** a petal is a leaf with another contour: strap (daisy, dandelion), obovate (buttercup), bifid (campion). The heads stand 10 to 40 cm above the sward's top in the photographs, on bare stems, facing up and a little towards the light.

## 2. Flowers into distance

- Flowers read as confetti beyond about 10 m unless grouped (N6a's section 6). In the Reference Set, scattered heads merge into a speckle past about 20 m and into a tint of the green past about 60 m (`meadow_buttercup-drift`); a campion drift reads as a pink band at 10 to 40 m (`meadow_flower-drifts`) [A].
- Pixel size at the stops [calc]: at 67% of 1080 (723 rows) and a vertical field of 60°, one row spans `2 · d · tan 30° / 723`, so 1.6 mm per metre: 5 cm at 30 m, 16 cm at 100 m. A 25 mm head is under one pixel from about 16 m.
- **For us [A]:** heads drawn while they are at least about 1.5 pixels, with the count thinned as blades are; the cover they no longer draw moves into the blades' colour, and past the blades into the ground's, so the drift's colour holds at every distance.

## 3. Root darkening

- **In the sward:** light falls through grass as `exp(−k · LAI)`, grassland `k` 0.50 ± 0.15 [S, [meta-analysis](https://agris.fao.org/search/en/records/65df241d7c7033e84becf3ca)]; for a leaf area index of 4 the floor gets about 13% of the top's light [calc]. Hay-meadow LAI of 3 to 6 is not verified [S, candidate: [Hammerle et al. 2008](https://bg.copernicus.org/articles/5/421/2008/)]. Scattered light adds to it, so a base at 15 to 25% of the tip's brightness is plausible [A].
- Ghost of Tsushima fades its blades' base occlusion out with distance, because dark roots read as dark spots far away [S, via a [reimplementation's notes](https://github.com/cainrademan/Unity-Grass)].
- **At trunks:** shaded trunk bases carry a 0.5 m ring of moss, litter and dead wood (`forest-floor_trunk-base`), rocks a 0.3 to 0.5 m bare rim (N6a's Reference Set) [A].

## 4. Debris

- Tree litter falls about tenfold across a forest-to-grassland edge, from about 650 to 65 g/m² over transects 12 to 15 m long [S, Loydi et al. 2014, [record](https://forschung.uni-giessen.de/converis/portal/detail/Publication/186917741?lang=en_GB)]. Under scattered beech, litter falls with distance from the trunk (N6a, Tesei et al. 2025).
- Beech leaves 4 to 10 × 2.5 to 4 cm [S, [Trees and Shrubs Online](https://www.treesandshrubsonline.org/articles/fagus/fagus-sylvatica/)]. Litter spectra resemble soil's and lack chlorophyll's green [S, [van Leeuwen and Huete](https://opus.lib.uts.edu.au/handle/10453/13592)].
- Not found: twig counts per m², summer straw cover. The photographs set them [A]: under closed beech the floor is bare brown litter with fallen wood (`forest-floor_herbs-in-gap`); in a rough meadow a fallen trunk is half buried by the sward and dead stems streak the green (`meadow_debris`).

## 5. The ground past the blades

- Gap fraction: a view at zenith angle θ sees the ground through a sward with probability `P(θ) = exp(−G · LAI / cos θ)`, `G` = 0.5 for a spherical leaf distribution [S, [lecture notes](https://srs.bnu.edu.cn/docs/20221005145730909048.pdf)]. For LAI 4: 14% straight down, 2% at 60°, almost none at 80° [calc]. From eye height 1.7 m, ground at 10 m is seen at 80°, so past a few metres a meadow shows only blade tops and flowers.
- In every distance photograph the sward keeps its hue to the tree line, lighter and a little yellower than near, where dark gaps show between blades; no brown ground anywhere (`meadow_distance-*`) [A].
- Ghost of Tsushima replaces its far grass with a terrain texture authored to match it [S, same notes].
- **For us [A]:** past the blades the ground is the sward's colour seen from far, its tips' colour more than its roots', with the drifts' flower colour mixed in; under the blades it is the sward's dark base, so gaps between drawn blades are never brown.

## Reference Set

New photographs in the reference library (fetched 2026-12-21), beside N6a's and N6b's in `scenes/meadow/`, `scenes/forest-floor/` and `flora/grass/`, which this slice reuses for drifts, litter, trunk rings and sward bases. All CC0. Estimates read off them are [A].

| File | Shows | Author | Source |
| --- | --- | --- | --- |
| meadow_distance-sun_Anonymous.png | Sunny pasture to the horizon at eye height; green holds to 300 m | Anonymous | [Commons](https://commons.wikimedia.org/wiki/File:Spazierg%C3%A4ngerin_mit_Hund_neben_Hochsitz_Deutschland_09.png) |
| meadow_distance-overcast_LeonhardLenz.jpg | Flat meadow to a tree line at 300 m; texture to 20 m, then even green | Leonhard Lenz | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_in_SAC_Jasmund_2021-09-13_01.jpg) |
| meadow_distance-slope_LeonhardLenz.jpg | Slope to the skyline at 150 m; far sward lighter and yellower than near | Leonhard Lenz | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_in_SAC_Jasmund_2021-09-13_13.jpg) |
| meadow_debris_LeonhardLenz.jpg | Fallen trunk half buried in a rough sward; dead stems through the green | Leonhard Lenz | [Commons](https://commons.wikimedia.org/wiki/File:Meadow_in_NP_Jasmund_near_Werder_2021-09-13_05.jpg) |
| meadow_buttercup-drift_Industrees.jpg | Buttercups and daisies on a slope: speckle past 20 m, tint past 60 m | Industrees | [Commons](https://commons.wikimedia.org/wiki/File:Een_rompgemeenschap_met_scherpe_boterbloem.jpg) |
| meadow_buttercup-heads_AnRo0002.jpg | Buttercup heads on branching stems 30 to 60 cm above the sward | AnRo0002 | [Commons](https://commons.wikimedia.org/wiki/File:20180501Ranunculus_acris1.jpg) |
| flowers_head_Pugstar.jpg | Buttercup head: five glossy obovate petals | Pugstar | [Commons](https://commons.wikimedia.org/wiki/File:Buttercup-362786.jpg) |
| flowers_head_Z3lvs.jpg | Oxeye daisy head: 20 to 30 strap rays, disc a third across | Z3lvs | [Commons](https://commons.wikimedia.org/wiki/File:White_daisy_with_a_yellow_centre_in_grass.jpg) |
| flowers_head_LeafyHistory.jpg | Red campion: five bifid magenta petals on a dark calyx | LeafyHistory | [Commons](https://commons.wikimedia.org/wiki/File:Red_campion_in_shady_wildflower_meadow_.jpg) |
| flowers_stems_PeterCooperJr.jpg | Two daisies on bare stems 20 to 30 cm above a rough sward | Peter Cooper Jr. | [Commons](https://commons.wikimedia.org/wiki/File:Two_daisies,_Capen_Hill_2026-06-21.jpg) |
| flowers_stems_Starglidebcn.jpg | Common daisies at ground level, a white speckle at a few metres | Starglide.bcn | [Commons](https://commons.wikimedia.org/wiki/File:Macro_of_daisies_02.jpg) |

No CC0 photograph of summer twigs or leaf litter in a meadow was found; the forest-floor photographs stand in.

**Targets:**

| Target | Value | Checked by |
| --- | --- | --- |
| Hand-over | Mean luma and chroma of the ground just past the blades' far distance within 5% of the sward's just inside it, at the sunlit view and Edge | Band statistic on the look sheets |
| Flower heads | Daisy 30 to 50 mm, buttercup 20 to 30, campion 18 to 25, dandelion 25 to 40 [A] | Head Generator property test |
| Flower cover | 10 to 20% seen from above in drift hearts, 5 to 10% over open meadow | Preview `flowerPercent`, meadow sheet |
| Drift colour | A drift's tint holds from 10 m to the horizon, no step at the heads' or the blades' end | Sunlit sheet, 1:1 crops |
| Litter | Thick deep under crowns, none where no crown shades; the edge's tenfold fall is the shade's rim and the renderer's density term | `Build_AnySeed_ThinsUnderCrownsAndBaresFootprints` |
| Bare rims | Ragged: texels at one distance from a trunk keep shares of grass a third of full cover apart | `Build_AnySeed_RaggedBareRims` (#158) |
| Root darkening | Blade base 20 to 35% of the tip's brightness in dense sward, fading with distance | Close and Meadow crops |
