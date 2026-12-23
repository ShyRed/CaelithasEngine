# Drawing a sea on the terrain's Nodes

Question (Worlds slice W1b): how does an opaque sea on a CDLOD planet get its shoreline, its colour and its reflection, and what should it measure? Wave spectra, tides, rivers and ice are in [planet-water-bodies.md](planet-water-bodies.md). Decisions: [water.md](../design/water.md).

Tags: [S] read in the source, [S*] only its abstract or a summary, [M] from memory, unverified, [calc] worked out here, [A] assumed.

## Recommendations

1. Draw the terrain's Nodes a second time at the liquid's level, with the same morph, and let the depth test find the shore.
2. Look the sky up along the mean ray of the facets that can be seen, with the reflectance of a rough sea: about 0.3 at the horizon, not 1.
3. Turn ripples too fine for a pixel into roughness.
4. Work the colour out from absorption, back-scatter and the known floor. Give the water a little algae: pure water is nearly violet.
5. Hold the picture to ratios inside one photograph, as exposure cancels there.

## Where the surface comes from

| Way | Shoreline | Cost | Known from |
| --- | --- | --- | --- |
| Terrain's Nodes again at the level | Per pixel by depth; moves with the morph, without a pop | A second draw near shores; far out the ground's own draw goes away | Outerra reuses terrain patches [S]; Andrei 2012 shares quadtree nodes and reports depth fighting from high up [S*] |
| Clamp the ground's grid to the level | On triangle edges, or a height lookup per pixel | One layer | none found |
| A mesh of its own around the camera | Where two unlike grids cross; it needs a mask | Water over land too; one level only | Unreal's Water [S] |

Far Cry 5 writes water into a pre-pass with depth and G-buffer [S]. CDLOD's morph avoids stitching strips, which would be drawn twice under transparent water [S].

**Precision** [calc]: a reversed-Z float step is 0.07 mm at 1 km and 0.9 mm at 10 km, whatever the near plane, so the level needs no bias. The sag of a flat quad matters more: L²/(8R), which on an Earth is 0.46 mm at 153 m a side, 7.3 mm at 611 m and 1.9 m at 9.8 km.

## Reflection

Flat water, n = 1.333 [calc]: 0.020 straight down, 0.060 at 60°, 0.35 at 80°, 0.58 at 85°. Schlick is 15 % low at 60° and 15 % high at 80°.

**Slope variance** by wind speed U in m/s: 0.003 + 0.00512 U (Cox and Munk 1954, through a review [S]). GGX's alpha is about its square root, 0.13 at 3 m/s [A].

**A rough sea's mean reflectance** (Monte Carlo over the slopes, exact Fresnel, no shadowing, about ±20 % [calc]):

| U | 60° | 80° | 85° | 89° |
| --- | --- | --- | --- | --- |
| 3 m/s | 0.067 | 0.26 | 0.31 | 0.33 |
| 7 m/s | 0.069 | 0.21 | 0.25 | 0.28 |
| 12 m/s | 0.066 | 0.18 | 0.21 | 0.24 |

A second Monte Carlo over the normals GGX lets the eye see gives 0.31 to 0.34 at the horizon for alpha 0.13, with the reflected light coming from 15° up on average (13° at 0.10, 17.5° at 0.18) [calc]. The DFG table holds the same reflectance; the 15° are what the shader's sky lookup needs.

**Clouds.** The Sky-View Table holds none, and under a half-covered sky they are most of what the sea reflects. The mean of the drawn sky from 5° to 25° up was compared with what the shader looks up, both measured in the engine's own stills at `coast`. The clear table alone gave 0.13 against 0.23 towards the sun's side and 0.11 against 0.15 away from it. With the clouds' share and hue from the harmonics overhead and their brightness from the harmonics sideways it comes to within about 6 % in brightness in the display's values. In linear light it was about 20 % too dark, and reddish: the clouds' traced change leaves out the blue air in front of them. Photoreal now sums the traced change in three bands of height with that air in it, and is within 1 % and 3 % of the drawn sky in the two directions compared.

**A cloudless horizon** is darker than in the photographs: 0.18 of the sky just above it against 0.38 to 0.40. The water returns about 0.4 of the sky it reflects, some 14° up, as it should, but that sky is half as bright as the band at the horizon.

**Ripples** [calc]: phase speed is 0.40 m/s at 10 cm, 1.25 at 1 m and 2.8 at 5 m. Surface tension matters below 5 cm only.

## Colour

Reflectance under the surface is 0.33 b / (a + b), with a the absorption and b the back-scatter (Morel and Maritorena 2001 [S]). Above it is 0.51 R / (1 - 0.48 R) [calc]. Over a floor the difference between floor and deep water fades by exp(-(a + b) · path) (the shape of Maritorena, Morel and Gentili 1994 [S*]).

| | Red | Green | Blue |
| --- | --- | --- | --- |
| Pure water's absorption at 610, 550, 450 nm, per m (Pope and Fry 1997 [S]) | 0.2644 | 0.0565 | 0.00922 |
| Its back-scatter, half its scattering (Smith and Baker 1981, from a table that cites it [S]; the half [M]) | 0.00066 | 0.00095 | 0.00225 |
| Deep pure water from above, at those wavelengths [calc] | 0.0004 | 0.0028 | 0.034 |
| The same over the whole spectrum, to linear Rec.709 [calc] | -0.002 | 0.002 | 0.042 |
| With 0.3 mg/m³ of chlorophyll [calc, on an absorption and particle shape from memory] | -0.003 | 0.006 | 0.018 |
| Pure water over sand at 0.3 m, 3 m and 10 m [calc] | 0.24, 0.04, 0 | 0.24, 0.16, 0.06 | 0.18, 0.17, 0.14 |

A fit to the chlorophyll row over pure water's absorption is 0.0015, 0.0022, 0.0011 per metre. `LiquidKind.Backscatter`'s default is six times that, a choice for the look: a coast's water with fine particles. Red goes within 3 m, so bright shallows turn cyan, then blue.

**Foam:** whitecaps reflect 0.22 ± 0.11 (Koepke 1984 [S*]), dense foam 0.4 to 0.55 [S*]. **Wet sand** loses 10 % of its albedo when bright and 35 % when dark (Zhang and Voss 2006 [S]).

## Photographs

Seventeen CC0 photographs from Wikimedia Commons, ten of coasts and seven of calm seas, kept outside the repository. They are uncalibrated camera pictures, some of them graded, so these are ranges, not radiances.

| Ratio of luminance | Range | Use |
| --- | --- | --- |
| Water just under the horizon to the sky just over it | clear days 0.38 and 0.40; glassy sea 0.79 to 0.86; overcast and fog 0.46 to 0.95 | Always darker than the sky; the horizon stays a line |
| Near water to the same sky | 0.14 to 0.73, one at 1.02 | Too wide for a target |
| Sun's path to the same sky | 2.9 in the one usable picture; 7 to 8 % of the width | Narrow, made of facets; the water beside it is dark |
| Shallow water to dry sand | 0.37 to 0.78; 0.14 over a dark floor | Shallows are darker than the beach |
| Foam at a calm shore | under 1 % of the width, to 3 to 5 % where it breaks | A line, not a band |

No CC0 picture of a temperate beach with clear turquoise water was found.

## Not verified

The equation of Maritorena 1994, the half in the back-scatter in Morel 1974, the algae's spectral shape, and the shorelines of Horizon Forbidden West, Frostbite and Kerbal Space Program. Bruneton, Neyret and Holzschuch 2010 fit the mean Fresnel of a sea in closed form; their paper could not be read, and the engine doesn't use the fit.

## Sources

- Cox and Munk 1954, through https://arxiv.org/pdf/2210.05456
- Morel and Maritorena 2001, https://genius.ucsd.edu/Public/MorelMaritorena/Morel_and_Maritorena_JGR_01.pdf
- Maritorena, Morel and Gentili 1994, https://ioccg.org/bibliography/maritorena-s-morel-a-and-gentili-b-1994/
- Scattering table, https://svante.mit.edu/~stephdut/FOR_FRANCESCO/input_ecco/abw25par_new_April2012.txt
- Bruneton, Neyret and Holzschuch 2010, https://inria.hal.science/inria-00443630
- Koepke 1984, https://scilit.com/publications/d02e8fb48e351aa7a4b6391ef50b0338; NASA on whitecaps, https://oceancolor.gsfc.nasa.gov/data/reprocessing/r2009/whitecap
- Zhang and Voss 2006, https://web3.physics.miami.edu/~voss/ken/RefPapers/056_ZV_AO_2006.pdf
- CDLOD, https://github.com/fstrugar/CDLOD
- Unreal's Water, https://dev.epicgames.com/documentation/en-us/unreal-engine/water-meshing-system-and-surface-rendering-in-unreal-engine
- Far Cry 5, https://www.advances.realtimerendering.com/s2018/The%20Challenges%20of%20Rendering%20an%20Open%20World%20in%20Far%20Cry%205%20(With%20Notes).pdf
- Outerra, https://outerra.blogspot.com/2011/02/ocean-rendering.html
- Andrei 2012, https://history.siggraph.org/learning/efficient-terrain-ocean-rendering-for-a-real-size-planet-by-andrei-and-ellyn
