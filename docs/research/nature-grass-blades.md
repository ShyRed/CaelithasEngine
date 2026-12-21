# Grass blades: shape, density, wind and cost

Research for slice N6b (2026-12-21). Builds on [grass-rendering.md](grass-rendering.md) (M3's Clumps, density by distance, cost), [nature-grass-field.md](nature-grass-field.md) (where grass grows), the Ghost of Tsushima parts of [visual-foundation-look.md](visual-foundation-look.md#ghost-of-tsushima-grass) and [visual-foundation-generators.md](visual-foundation-generators.md#4-grass-and-meadows), and the leaf optics of [nature-leaf-generator.md](nature-leaf-generator.md). None is repeated. Tags: [V] read at the source this session, [S] secondary source or search summary, [M] memory, [calc] our arithmetic, [A] our assumption or default. [V] from a page summariser keeps its numbers as the page gave them.

Fetch record: the GDC Vault talk (abstract only), the floras and the Jahrmann and Wimmer 2017 PDF could not be read, so their numbers stay [S] or open.

## 1. Ghost of Tsushima's blades

Already [V] from the slides: a compute pass per tile, jittered grid positions, distance, frustum and occlusion culls, type and height from a texture, indirect arguments from a second dispatch; 15 vertices near and 7 far; Voronoi clumps own facing and colour; rounded normals, specular anti-aliasing from the clump normal, constant translucency; no velocity for grass.

New this session:

- [V, secondary] A summary of the talk (https://www.tigerabrodi.blog/what-we-can-learn-from-grass-in-ghost-of-tsushima-renders):
  - A blade is a **cubic** Bézier: the base on the ground, the tip sets the lean, the two middle points the bend. It is rebuilt every Frame.
  - Short blades use 7 vertices, so the other 8 of the near budget build a second blade beside them.
  - Far tiles are twice the side of near ones with the same blade count. A near blade blends towards the far shape before the switch, and near grass drops 3 in 4 blades towards it.
  - Cull order: distance, frustum, occlusion, type, then zero height. One instanced draw.
  - About 83,000 blades on screen in about 2.5 ms (platform not stated).
- [V] Reimplementations agree on the rest:
  - wind as scrolling 2D Perlin noise driving the control points and facing (https://cainrademan.github.io/Unity-Grass/);
  - blades seen edge-on are widened in view space, and normals are bent across the width in the fragment shader (https://github.com/2Retr0/GodotGrass);
  - normals blend to the terrain's at distance, and far terrain takes the tip colour.
- **Open:** the absolute tile size, blades per tile, the PS4 time split, and how tilt sets the control points.

## 2. Other blade grass

- [V] GPUOpen's mesh-shader grass, after Jahrmann and Wimmer (https://gpuopen.com/learn/mesh_shaders/mesh_shaders-procedural_grass_rendering/):
  - a quadratic Bézier, tip offset 0.3 × height, width weights 1.0, 0.7, 0.3 towards the tip, 8 vertices and 6 triangles;
  - after wind moves the tip, the segments are rescaled so the arc keeps the blade's height. The arc estimate is `L = (2 L0 + L1) / 3`, with `L0` the chord and `L1` the control polygon;
  - blades per patch fall from 32 to 2 with distance (exponent 0.75), the survivors widened by the ratio.
- [S] Jahrmann and Wimmer cull by orientation, frustum and distance, and up to 75% of blades go with no visible change in density (the 2016 poster, through search; https://www.cg.tuwien.ac.at/research/publications/2017/JAHRMANN-2017-RRTG/ is abstract only).
- [S] Specular anti-aliasing: Toksvig 2005 (a shorter mean normal widens the lobe), Kaplanyan et al. 2016 (filter the normal distribution over the pixel footprint), Tokuyoshi and Kaplanyan, JCGT 2021 (stable at grazing angles, https://www.jcgt.org/published/0010/02/02/).
- [M] For a sub-pixel blade, adding the clump normal's spread across the footprint to roughness is the practical form.
- [S] Quad overshading: a sliver shades whole 2 × 2 quads (Fatahalian et al. 2010). No vendor gives thin-triangle costs. Keeping far blades at least about a pixel wide is the mitigation every source implies.

## 3. Botany: what a blade is

| Species | Blade length × width | Notes |
| --- | --- | --- |
| *Lolium perenne* | 10 to 30 cm × 2 to 4 mm (1 to 6) [S, FNA via search]; 5 to 20 cm × 3 to 6 mm [S, Flora of China] | Dark green. Underside glossy and keeled, upper face ridged [S] |
| *Dactylis glomerata* | 20 to 50 cm × up to 15 mm [V] https://en.wikipedia.org/wiki/Dactylis_glomerata | Grey-green, broad, flat |
| *Arrhenatherum elatius* | 4 to 10 mm wide [V] https://en.wikipedia.org/wiki/Arrhenatherum_elatius | Bright green, rough |
| *Poa pratensis* | to 20 cm × 3 to 5 mm [V] https://en.wikipedia.org/wiki/Poa_pratensis | Parallel-sided, boat-shaped tip |
| *Anthoxanthum odoratum* | 3 to 5 mm wide [V] https://en.wikipedia.org/wiki/Anthoxanthum_odoratum | Short, broad |
| *Festuca rubra* | needle-like, folded [V] https://en.wikipedia.org/wiki/Festuca_rubra; 0.5 to 1.5 mm [M] | Dull below [S] |

- **Shape:** parallel-sided for most of the length, then tapering to an acute tip over the last quarter to third [A, from the photographs and the floras' "linear"].
- **Density:** perennial ryegrass carries about 3 live leaves per tiller [S], and grazed pasture holds 2,000 to 6,200 tillers/m² [S, NZ and Australian trials]. So about 6,000 to 18,000 leaf blades/m² [calc]. Hay-meadow numbers are open.
- **Height:** grazed sward 16 to 22 cm [S, Irish trials]. The Grass Field's kinds are 0.30 to 0.75 m (N6a).
- **Angle:** grasses are erectophile [S, https://en.wikipedia.org/wiki/Leaf_angle_distribution]. No measured mean inclination was found.
- **Optics:** no grass-specific spectra were read. N5a's leaf ranges stand in [A]: front albedo linear 0.04 to 0.08 / 0.08 to 0.15 / 0.02 to 0.05, transmittance 0.03 to 0.07 / 0.08 to 0.15 / 0.01 to 0.04, roughness 0.45 to 0.6 on the upper face and 0.75 to 0.9 on the lower face. Ryegrass's glossy underside is the exception, at about 0.35 [A].

**For us** [A]: a drawn blade stands for several real leaves. Several hundred drawn blades/m² near the camera (the brief) is 2 to 5% of the real count, at 2 to 3 times the real width (6 to 12 mm). That is what Ghost's density implies too [calc: 83,000 blades on screen].

## 4. Wind in grass

- [S] Honami, the travelling waves over a crop, is an organised wave structure (Finnigan 1979, Boundary-Layer Meteorology 16). Its frequency and wavelength lock to the plants' own bending frequency (Py, de Langre and Moulia 2006, J. Fluid Mech. 568, https://www.cambridge.org/core/journals/journal-of-fluid-mechanics/article/a-frequency-lock-in-mechanism-in-the-interaction-between-wind-and-crop-canopies/2BCE3B780C200E56CC08A8B1DCA2AF29).
- [S] In a model wheat canopy, gusts travel well above the mean wind speed in and just above the canopy (Shaw et al. 1995).
- **Open:** the wave speed, the wavelength and a grass blade's natural frequency in numbers.

**For us** [A]: a 2D noise texture scrolled downwind at 1.5 × the wind speed, with features of about 4 to 8 m, sampled at each blade's root in a frame anchored to the ground. It sets the gust that bends the tip and the middle points. A per-blade sway of about 0.5 to 1 Hz rides on top. The clip is the check.

## 5. Design (N6b)

Blades generated per tile every Frame from the Grass Field, not stored, so thinning follows the camera. A stratified roll per candidate, so a far survivor is always a near survivor. Cubic Béziers of 15 or 7 vertices with a length correction, Voronoi clumps, normals bent across the width and blending to the clump's with distance, travelling gusts, and motion vectors from the previous Frame's clock. Results: [nature-results-grass.md](../plans/nature-results-grass.md).

## Reference Set

N6b's photographs are in the reference library under `flora/grass/`, outside the repository: `CLAUDE.local.md` names the folder. Each is CC0 or public domain as its own file page states. No photograph is committed. N6a's `scenes/meadow` and N9b's `scenes/contact-shadows` also apply.

### Photographs

| Shows | Source | Author | Licence |
| --- | --- | --- | --- |
| Broad lawn blades at 0.2 m: folded on the midrib, tips tapering over the last third, a soft sheen | [Grass_Blade_.jpg](https://commons.wikimedia.org/wiki/File:Grass_Blade_.jpg) | Kurt Kaiser | CC0 |
| One narrow blade lying flat: a pale midrib groove, parallel veins, a matte upper face | [Grass_blade_with_water_droplets.jpg](https://commons.wikimedia.org/wiki/File:Grass_blade_with_water_droplets.jpg) | GrassPhotos | CC0 |
| Ryegrass leaf held up: ribbed matte upper face, glossy keeled underside | [Lolium_perenne_showing_ligule_and_ribbed_leaf.JPG](https://commons.wikimedia.org/wiki/File:Lolium_perenne_showing_ligule_and_ribbed_leaf.JPG) | Blokenearexeter | Public domain |
| Cocksfoot from below against the sky: broad blades arching, twisting, lit through | [20170531Dactylis_glomerata4.jpg](https://commons.wikimedia.org/wiki/File:20170531Dactylis_glomerata4.jpg) | AnRo0002 | CC0 |
| A tuft about 0.5 m tall at 2 m: narrow arching blades, many bent over at mid-height | [Arrhenatherum_elatius_-_Berlin_Botanical_Garden_-_IMG_8563.JPG](https://commons.wikimedia.org/wiki/File:Arrhenatherum_elatius_-_Berlin_Botanical_Garden_-_IMG_8563.JPG) | Daderot | Public domain |
| One tussock at 1.5 m: blades fountain from the base, the outer ones near horizontal | [Arrhenatherum_elatius_Habitus_2010-6-08_DehesaBoyaldePuertollano.jpg](https://commons.wikimedia.org/wiki/File:Arrhenatherum_elatius_Habitus_2010-6-08_DehesaBoyaldePuertollano.jpg) | Javier martin | Public domain |
| Into a tussock: long blades crossing, curling and twisting, some dry | [Arrhenatherum_elatius_Enfoque_2010-6-08_DehesaBoyaldePuertollano.jpg](https://commons.wikimedia.org/wiki/File:Arrhenatherum_elatius_Enfoque_2010-6-08_DehesaBoyaldePuertollano.jpg) | Javier martin | Public domain |
| A meadow-grass bed at 2 m: closed sward 30 to 40 cm, blades leaning one way, lighter tips | [Poa_pratensis_-_Berlin_Botanical_Garden_-_IMG_8536.JPG](https://commons.wikimedia.org/wiki/File:Poa_pratensis_-_Berlin_Botanical_Garden_-_IMG_8536.JPG) | Daderot | Public domain |
| Unmown turf at 0.5 m: blades 2 to 4 mm, tips bent and crossing, no soil showing | [Poa_pratensis_1.jpg](https://commons.wikimedia.org/wiki/File:Poa_pratensis_1.jpg) | Sciencia58 | CC0 |
| A hay meadow at 1 to 10 m: grass 0.6 to 0.9 m leaning together downwind, green base to straw tips | [Arrhenatherum_elatius_-_16_June_2025.jpg](https://commons.wikimedia.org/wiki/File:Arrhenatherum_elatius_-_16_June_2025.jpg) | Aethonatic | CC0 |
| Mown lawn from above: a mat of blades in all directions, dark gaps between | [Mowed_fresh_green_seamless_healthy_lawn_grass_turf_texture.jpg](https://commons.wikimedia.org/wiki/File:Mowed_fresh_green_seamless_healthy_lawn_grass_turf_texture.jpg) | Sisters.seamless | CC0 |
| Lawn blades lit from behind: translucent yellow-green with bright rims | [Cesped.jpg](https://commons.wikimedia.org/wiki/File:Cesped.jpg) | ViajeroExtraviado | CC0 |
| Coastal grass backlit by a low sun: blades lit through, the shaded side much darker | [Backlit_grass_panicles_2.jpg](https://commons.wikimedia.org/wiki/File:Backlit_grass_panicles_2.jpg) | W.carter | CC0 |

### Targets

| Target | Value | Tolerance | Checked by |
| --- | --- | --- | --- |
| Drawn blades/m² within the full-density radius | 400 | 300 to 500 | the blade twin's property test; the `LocalGpu` walk's count over the near disc |
| Drawn blade width near, by kind | 6 to 12 mm (2 to 3 × the floras' 2 to 5 mm) | per kind | the species table's test |
| Blade height | the Grass Field's height × clump 0.7 to 1.3 | none | the blade twin's property test |
| Taper | parallel-sided to 0.7 of the length, then to a point | by eye | Preview's blade sheet |
| Colour and translucency | inside N5a's leaf ranges; tips lighter and yellower than bases, as the photographs show | by eye | the Meadow and Edge sheets beside the photographs |
| Bare ground at trunks and rocks | ragged, not circular (#158) | the 0.5-density radius varies over 10% around a footprint | GrassFieldTests |
