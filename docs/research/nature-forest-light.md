# Forest-interior light and exposure

Research for slice N9c (2026-12-18). The maintainer saw the sample's forest interior as pale and flat: its shade far too bright, its sunflecks barely standing out. This write-up gathers what real canopies let through, how cameras and shipped games expose a forest, and whether the aerial perspective hazes forest range. Tags: [V] read in the primary source this session, [S] secondary source or search summary, [M] memory, [calc] our arithmetic, [A] assumption or default of ours. The decisions are in [sky-ambient.md](../design/sky-ambient.md#occlusion) and [exposure.md](../design/exposure.md#metering).

## 1. What reaches a closed forest's floor

Relative light on the floor under full summer leaf, as a share of the open sky's:

| Stand | LAI | Floor light | Method | Source |
| --- | --- | --- | --- | --- |
| European beech, 100–150 years, closed | 8.4 | median **1.3%**; points 0.6–2.8%, stand medians 0.9–2.1% | two quantum sensors, overcast, noon, 110–241 points a stand | Hagemeier and Leuschner 2019, Table 5 and §3.2 [V] |
| Beech thicket, 26 years | – | 0.7% | as above | same [V] |
| Silver birch, closed | 4.6 | median **14.8%**; 6.4–19.8% | as above | same [V] |
| Sessile oak (for scale) | 5.5 | median 8.4% | as above | same [V] |
| Norway spruce, young dense stand | – | overcast daily mean **3.6–4.8%**; clear days 0.9–1.5% of total incident PAR | 30 cosine sensors, 400–700 nm, April to October | Marková and Kubásek 2013, Table II [V] |
| Norway spruce, unthinned, Sweden | – | 1–3% (3–14% heavily thinned) | irradiance against open | abstract only [S] |

- **Beer and Lambert fit.** The same paper's diffuse extinction coefficients reproduce its floor light: beech k = 0.51, so `exp(−0.51 × 8.4)` = 1.4% against 1.3% measured; birch k = 0.37, `exp(−0.37 × 4.6)` = 18% against 14.8% [V, calc]. So a canopy's light falls as `exp(−k · LAI)` with the leaf area above a point: down through a crown. Across a gap or an edge, a point sees a mix of open and covered sky, which adds linearly [A].
- **These are final values.** Floor sensors measure what arrives, inter-reflection between floor and canopy included. Measured floor albedo is low, 0.064–0.092 in visible and PAR (boreal understoreys, Remote Sens. 7:1359) [V], and leaves 0.15–0.17 [V], so the floor–canopy bounce adds about 1% [calc]. A Jimenez multi-bounce at a floor albedo of 0.5 (×1.75 at visibility 0.2) has no counterpart under a canopy.
- **Overcast against clear.** Hagemeier's values are overcast. Marková's spruce gives 3–4 times more under overcast than on clear days, where the beam counts in the total [V]. For the sky's diffuse light alone, overcast values are an upper bound [A].
- **Spectrum.** Leaves pass 3.4–7.2% of PAR, most of it at 500–600 nm; birch about twice linden's green [V, Hagemeier §3.1]. Canopy-level visible transmittance exceeds leaf level (Rautiainen et al. 2024) [V]. No photopic-to-PAR ratio for floor light was found; the green cast is a modest factor, not an order of magnitude [A].

**Against the engine before N9c:** full cover let `exp(−1.6)` = 0.20 of the sky through, and multi-bounce at the ground's 0.5 lifted it to 0.35. That is 27 times beech's measured 1.3% (4.7 stops), 8 times dense spruce's, and 2.4 times birch's [calc].

## 2. Sunflecks

- A floor point is in a fleck less than 10% of the time, yet flecks bring 10–80% of the daily light; only 1–2% of flecks approach full sun, the rest are penumbral (Way and Pearcy 2012) [V]. Conifers give softer, more penumbral flecks [V].
- An oak–hornbeam floor in Slovakia: shade about 6 W m⁻², flecks 30–50 W m⁻² and more (Eliáš 2014) [V]. Flecks 10–100 times the shade (Chazdon and Pearcy 1991) [S].
- [calc] In the engine a fleck is the shadow-mapped sun plus the shade's sky. With the sky at 1–5% of open, a fleck from the morning sun is 15–60 times the shade; at 0.35 it was 3–5 times, which is the flatness the maintainer saw.

## 3. Exposure

- **A meter puts any scene at grey.** Frostbite warns that luminance metering renders a 10% and a 90% grey scene alike (Lagarde and de Rousiers 2014, §5.1) [V]. Ghost of Tsushima moved to an exposure based on illuminance for that reason (Patry 2021, slides 127–129) [V].
- **Compensation by scene level.** Unreal's auto exposure has an Exposure Compensation Curve, compensation in stops against the average scene EV100 [V, Epic's docs]; Unity HDRP's Curve Mapping maps the scene's exposure to the wanted one [V, its docs]. Reinhard's key falls with luminance after Krawczyk et al. 2005, `a = 1.03 − 2 / (2 + log10(L + 1))` [S], but it moves only 0.2 EV between a meadow and a forest [calc]: right shape, too weak.
- **Camera practice.** Open shade under a clear sky is EV 12 against 15 for full sun (the EV table on Wikipedia) [V]. Adams' Zone IV is "average dark foliage … landscape shadows", one stop under grey, Zone III the darkest textured shadow [V]. Woodland guides dial −0.3 to −1 EV from matrix metering [S].
- **Forest scene level** [calc]: forest shade is 1–5% of open sun, 4.3 to 6.6 EV down; flecks lift a 60th-to-95th-percentile band by about 1 EV, so a forest meters 2 to 5 EV under open ground.
- **Local exposure** (Patry 2021, slides 130–146) [V]: typical in-game settings are 75% contrast above the midpoint and 100% below it, detail 1.5 used sparingly. It pulls highlights in and leaves shadows alone, so it can stop flecks from clipping but cannot make shade darker.

## 4. Haze at forest range

[calc] from `AtmosphereDesc.Earth` [V]: sea-level extinction 10.2, 18.0 and 37.5 × 10⁻⁶ m⁻¹ in R, G and B, a Koschmieder visibility (`3.912 / β`) of 382, 217 and 104 km. Over 10, 30 and 100 m the air takes 0.01–0.04%, 0.03–0.11% and 0.10–0.38%; single-scattered in-scatter at 100 m is 0.2–0.6% of a sunlit grey and 1–5% of a shaded one by the angle to the sun. A clear day's visibility is 20–50 km [A], so the engine's air is at the clean end, if anything too clear. The composite fades the first froxel slice in linearly from the camera to 31 m and adds no floor of its own [V, `atmosphere.slang`]. **The aerial perspective is right at forest range and not the cause.** One caveat [A]: the froxels' in-scatter ignores the canopy, so shade at 30–100 m gains a 1–5% blue veil.

## 5. Reference Set

In the reference library's `scenes/forest-interior/`, each CC0 or public domain on its Commons page:

| Photograph | Shows | Author, licence |
| --- | --- | --- |
| [Stadtwald Marlow](https://commons.wikimedia.org/wiki/File:Stadtwald-Marlow-29-06-2008-01.jpg) | June beech pole stand in sun: trunks lit on one side, a green herb floor full of flecks | Botaurus, PD |
| [Teufelssee 071](https://commons.wikimedia.org/wiki/File:Laubwald-am-Teufelssee-bei-Thelkow-19-09-2008-071.jpg) | Beech interior in sun: shaded trunks near black against sunlit leaves, a dark litter floor with flecks | Botaurus, PD |
| [Teufelssee 028](https://commons.wikimedia.org/wiki/File:Laubwald-am-Teufelssee-bei-Thelkow-19-09-2008-028.jpg) | From deep shade towards a sunlit gap: several stops between them | Botaurus, PD |
| [Hinrichshagener Wald 01](https://commons.wikimedia.org/wiki/File:Hinrichshagener_Wald_05-07-2010_01.jpg) | July beech hall against the light: dark trunks, a shaded floor with bright flecks | Botaurus, PD |
| [Hinrichshagener Wald 08](https://commons.wikimedia.org/wiki/File:Hinrichshagener_Wald_05-07-2010_08.png) | The same wood in diffuse light: even, low contrast | Botaurus, PD |
| [Holma](https://commons.wikimedia.org/wiki/File:Spruce_forest_at_Holma.jpg), [Holma 2](https://commons.wikimedia.org/wiki/File:Spruce_forest_at_Holma_by_Gullmarn_2.jpg) | Old dense Norway spruce: dark trunks, moss lit only in patches, far shade grey-brown | W.carter, CC0 |
| [Gullmarsskogen clearing](https://commons.wikimedia.org/wiki/File:Clearing_with_tree_stump_in_Gullmarsskogen_ravine_2.jpg), [ravine](https://commons.wikimedia.org/wiki/File:Spruces_in_Gullmarsskogen_ravine.jpg) | Spruce in sun: bright flecks on moss between near-black trunks | W.carter, CC0 |
| [Birch trees in Finland](https://commons.wikimedia.org/wiki/File:Birch_trees_in_Finland.JPG) | Dense summer birch: a bright interior, light through a thin canopy | SeppVei, CC0 |
| [Endinger Bruch](https://commons.wikimedia.org/wiki/File:Endinger_Bruch_24-08-2008_062.jpg) | Birch wood in soft light: pale trunks, sky glinting through | Botaurus-stellaris, PD |
| [Varnabūdės giria](https://commons.wikimedia.org/wiki/File:Varnab%C5%AFd%C4%97s_giria,_1.JPG) | From inside a wood towards a sunlit track: the edge several stops above the interior | Šarūnas Šimkus, PD |

Across them [A, by eye]: shaded trunks under beech and spruce read near black, flecks and lit leaves several stops above; only birch is bright inside.

**Targets and what checks them:**

| Target | Value | Checked by |
| --- | --- | --- |
| Full cover's floor light, closed beech | 0.013 of the open sky, unbounced | `AtmosphereTests`, within 0.001 |
| The sample's mixed stand (45% beech, 30% spruce, 25% birch) | 0.055, the light-weighted mean of 0.013, 0.04 and 0.15 [calc] | the Interior sheet |
| Forest held below grey; open ground as before, at any hour | the sample's curve holds the exposure at the open ground's while the scene darkens up to 2 EV below the open light; a view of open ground with sky meters within 0.1 EV of before | `ExposureMeterTests`, `ExposureTests`; the Meadow stop's EV, the Edge and Interior sheets |
| Haze | unchanged | §4 |

## Sources

- Hagemeier M, Leuschner C (2019). Leaf and crown optical properties of five early-, mid- and late-successional temperate tree species. *Forests* 10:925. https://www.mdpi.com/1999-4907/10/10/925
- Marková I, Kubásek J (2013). Transmittance of young Norway spruce stand canopy for PAR. *Acta Univ. Agric. Silvic. Mendel. Brun.* 61:129. https://acta.mendelu.cz/pdfs/acu/2013/01/16.pdf
- Way DA, Pearcy RW (2012). Sunflecks in trees and forests. *Tree Physiology* 32:1066. https://publish.uwo.ca/~dway4/files/way-and-pearcy-2012.pdf
- Eliáš P (2014). Sunflecks in forest communities. http://www.cbks.cz/SbornikBrno14/Elias.pdf
- Validation of MODIS and GEOV1 fPAR products in a boreal forest site in Finland (2015). *Remote Sensing* 7:1359. https://www.mdpi.com/2072-4292/7/2/1359
- Rautiainen M et al. (2024). A spectral-structural characterization of European temperate, hemiboreal and boreal forests. *ESSD* 16:5069. https://essd.copernicus.org/articles/16/5069/2024/
- Chazdon RL, Pearcy RW (1991). The importance of sunflecks for forest understory plants. *BioScience* 41:760 [S].
- Lagarde S, de Rousiers C (2014). Moving Frostbite to PBR, §5.1. https://seblagarde.wordpress.com/wp-content/uploads/2015/07/course_notes_moving_frostbite_to_pbr_v32.pdf
- Patry J (2021). Real-Time Samurai Cinema. SIGGRAPH Advances. https://advances.realtimerendering.com/s2021/jpatry_advances2021/index.html
- Epic Games. Auto Exposure in Unreal Engine. https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine
- Unity. HDRP Exposure reference. https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/reference-override-exposure.html
- Krawczyk G, Myszkowski K, Seidel H-P (2005). Lightness perception in tone reproduction for HDR images [S].
- Wikipedia: Exposure value; Zone System; Visibility (Koschmieder).
