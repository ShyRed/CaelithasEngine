# Nature N8b: ground without a visible repeat, and rocks that sit on slopes

Date: 2026-12-22. Part of the [nature foundation index](index-nature-foundation.md). Builds on [pom-and-terrain-texturing.md](pom-and-terrain-texturing.md), [nature-far-field.md](nature-far-field.md) and [forest-review-terrain.md](forest-review-terrain.md).

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment.

## 1. Stochastic tiling

**Heitz and Neyret 2018**, High-Performance By-Example Noise using a Histogram-Preserving Blending Operator (https://eheitzresearch.wordpress.com/722-2/). We read the abstract there; the paper's own host refuses automated readers, so its details come from the papers below.

- [V, abstract] The output is split on a triangle grid, and each triangle blends three randomly placed patches of the input.
- [V, in Burley 2019] Blending independent samples loses variance. For a Gaussian input, scaling about the mean by the root of the sum of the squared weights restores it. Other inputs are first made Gaussian, and a look-up table turns the blend back.
- [V, in Burley 2019] The original preparation took several minutes for a 256 × 256 texture.

**Deliot and Heitz 2019** (https://eheitzresearch.wordpress.com/738-2/, abstract; https://unity.com/blog/engine-platform/procedural-stochastic-texturing-in-unity):

- [V] Three one-dimensional transforms in a decorrelated colour space replace the three-dimensional one, and pre-filtering the table fixes the colour of coarse mips.
- [V] Three texture samples and one table fetch per fragment. It suits moss, rust and bark, and fails on precise geometric shapes.

**Burley 2019**, On Histogram-Preserving Blending for Randomized Texture Tiling (https://jcgt.org/published/0008/04/02/paper-lowres.pdf):

- [V] Raising the blend weights to a power and renormalising reduces ghosting, with or without histogram preservation. A power of 4 works for most textures and costs two multiplies.
- [V] Preserving the histogram of luminance alone is mostly indistinguishable from preserving each colour channel, and avoids odd hues.
- [V] A texture of red flowers in green grass can still turn some flowers green.

**Mikkelsen 2022**, Practical Real-Time Hex-Tiling (https://jcgt.org/published/0011/03/05/paper-lowres.pdf):

- [V] Samples the source texture directly, with no histogram step, so it fits any shader. Three samples a texture, by `SampleGrad`.
- [V] Weights are the barycentric ones to the power 7, times a term from each sample's luminance (or, for normals, its slope), then an S-curve. He recommends a curve setting of 0.65 to 0.75 for colour and none for normals.
- [V] The lattice is 2√3 cells to a repeat. Each tile may be rotated too, which hides features that all point one way.
- [V] He finds the results close to histogram preservation for normal maps, and an acceptable step down for colour.
- [V] The paper gives no timings and does not skip samples of small weight.

**Quilez, texture repetition** (https://iquilezles.org/articles/texturerepetition/) [V]: random offsets per square tile, four fetches; a smooth Voronoi blend, nine; or eight virtual copies picked by a slow noise, two fetches plus the noise.

[A] The two-fetch variant is the cheapest, but its copies blend along the noise's contours, so a wide area shows one copy with its repeat intact.

## 2. The hex tiling we designed, and did not build

Fading the detail to its mean, the last point below, removed the stripes by itself (section 4), and no repeat was seen near the eye, so the rest was not built.

- [A] **Hex tiling on the source textures,** with Burley's power of 4 and the variance-preserving scale about the mean. The shader reads each texture's mean already, and the ground's use of it, a sward's brightness, is close to Gaussian after filtering. No table, so nothing new to cook or stream.
- [calc] **Samples of small weight are skipped.** Taking 0.05 off each weight and renormalising leaves on average 1.62 samples a texture at a power of 4, 1.41 at 6 and 1.31 at 8, against 3.
- [calc] **A lattice that wraps with the texture origin.** The origin is the eye's position less whole repeats, so tile ids must survive that shift. The true lattice's rows stand √3/2 of an edge apart, which no whole shift matches. Rows 7/8 apart, 1% more, repeat after 448 texture repeats (1.8 km at 4 m), and the ids agreed in all of 180,000 checks.
- [calc] **No tiling by random offset where a pixel is longer than a tile.** The tile is picked per pixel and no filter averages the choice. From an eye 1.7 m over level ground, at 1080p and a render scale of 67%, a pixel covers 1.7 m along the view at 41 m, a whole row of 2 m tiles, and 17 m at 128 m. Beyond that the choice is noise, so the texture's detail has to fade to its mean by the pixel's length along the view first.

## 3. Biplanar mapping

**Quilez** (https://iquilezles.org/articles/biplanar/) [V]: keeps the two planes best aligned with the normal, remaps their weights so the dropped plane is at zero where the choice switches (from 1/√3), and takes gradients before choosing. Two fetches instead of three for some arithmetic. It differs visibly near the eight directions where all three planes meet. The article gives no timings.

[calc] Our triplanar weights already drop planes. Level ground uses:

| | One plane | Two | Three |
| --- | --- | --- | --- |
| Anywhere on the sphere | 38% | 51% | 11% |
| At latitude 40°, over all longitudes | 0% | 72% | 28% |

So biplanar mapping can only help on the last column.

## 4. Where the middle distance's stripes come from

- [V, our stills] At the Meadow stop, between the last blades and about 128 m, rays converge on the horizon about 45 pixels apart at 1920 wide.
- [calc] With a focal length of 848 pixels, 4 m at 75 m spans 45 pixels: one repeat of the ground texture.
- Confirmed by captures of the sample (2026-12-22): with the 4 m detail at its mean the rays at the Meadow and the fine stripes on the sunlit slope are gone, and with the 28 m macro tint off instead they stay. The macro tint leaves faint broad streaks on the slope.
- [A] Along a texture axis the filter averages each column of the texture over its length. The column means differ, and the same ones return every repeat. Nearer than a pixel's length of one tile, random offsets leave no column to follow; farther off, only fading the detail does (section 2).

## 5. Rocks and shrubs on slopes

[forest-review-terrain.md](forest-review-terrain.md) proposed a sink of a constant plus the footprint's radius times the slope's tangent. Which radius matters. [calc] For rocks centred on their ground point, a constant of 0.08 m, on a 30° slope, with heights square to it and base radii of 0.52 m and 0.30 m:

| | Constant only | Radius of the base | Widest radius |
| --- | --- | --- | --- |
| Slab, 1.4 × 0.35 m | base 0.15 m above the ground along its length | base in the ground at every turn, 0.06 m shows | nothing shows |
| Boulder, 1.0 × 0.75 m | 0.34 m shows | 0.19 m shows | 0.09 m shows |

- [A] Flat rocks float and round ones hardly do, since a round rock's underside curves away from its widest part. The footprint is therefore the base's radius, set per variant.
- Stills of the sample (2026-12-22): sunk by their whole base, 0.52 m, upright slabs were all but buried at 25° and showed little at 15°. At 0.30 m they stay visible, in the ground up to 20°, with a corner at most 5 cm clear at 27° at scale 1, the steepest a rock stands on within 5 km of the start (the maintainer's choice of depth). Lying along the slope is the real answer, and what they do since 2027-01-01 ([#315](https://github.com/ShyRed/CaelithasEngine/issues/315)): of the 12,500 slabs in the Nodes within 2.5 km of the start none has an edge clear of the ground, each is in it by 10 cm or more, and 97 % of their tops show instead of 50 % on 10 to 20° [M].
- [calc] A slab's corner reaches further than its half-length, and turns are random. Measured on the sample's three slab meshes, with the 0.08 m constant, the radius that keeps the underside in the ground at every turn is 0.42 to 0.44 m at 30°, 0.49 to 0.51 m at 35°, 0.58 to 0.59 m at 45° and 0.68 m at 60°. A radius that holds at 45° leaves almost nothing showing at 30°. Slabs on steep ground need a tilt, not a deeper sink.
- [calc] The boulders' undersides need no radius up to 35°, and up to 0.10 m at 45°. Theirs, 0.30 m, is for the flank that would overhang.
- [calc] The slope comes from the ground triangle itself. The Scatter's slope mask treats the lattice's axes as square, and near a cube corner, where they meet at 120°, that understates the tangent by up to 1.41.

## 6. Reference Set

In the reference library's `scenes/ground/`, beside the distances already in `scenes/meadow/` (`distance-sun`, `distance-overcast`, `distance-slope`) and the boulders in `scenes/forest-floor/`. Each is CC0 or public domain by its own Commons page. We found no free photograph of loose rocks on a grassy slope.

| File | Shows | Author, licence | Source |
| --- | --- | --- | --- |
| `ground_grassclose_AngelaHuster.jpg` | Straight down on dense June meadow grass at 1,600 m in full sun: broad blades fanning out from many tufts, dark gaps between them, no bare soil and no repeat | Angela Huster, CC0 | https://commons.wikimedia.org/wiki/File:Gras_im_Juni.jpg |
| `ground_grassshort_Apoyon.jpg` | Straight down on short cut grass with a clover patch: bright green, straw-coloured cut blades and small thin patches at irregular spacing | Apoyon, Public domain | https://commons.wikimedia.org/wiki/File:Grass_and_clovers.JPG |
| `ground_mossclose_Z3lvs.jpg` | Close on a carpet of star-shaped moss shoots: bright tips over dark brown gaps, density varying from closed to about half open within the frame | Z3lvs, CC0 | https://commons.wikimedia.org/wiki/File:Moss,_close-up,_Portland_Japanese_Garden.jpg |
| `ground_mosssoil_Mmukwa59.jpg` | Eye height, about 2 to 15 m: a moss mat breaking up into irregular islands on bare trodden soil, a few flat stones lying in the soil, scattered leaves | Mmukwa59, CC0 | https://commons.wikimedia.org/wiki/File:Stones_indicating_the_different_shrines_for_different_clans_inside_the_Tewo_Nyakiriga_shrine.jpg |
| `ground_mossslope_Z3lvs.jpg` | A slope covered in low leafy plants and some moss beside a waterfall, mottled in patches of several sizes, no two alike | Z3lvs, CC0 | https://commons.wikimedia.org/wiki/File:Multnomah_Falls_from_the_base,_with_green_moss_and_ferns.jpg |
| `ground_soilclose_0x0077BE.jpg` | Close on loose brown earth under tree shade: crumbs, clods and small cracks of many sizes, a few dry stalks | 0x0077BE, CC0 | https://commons.wikimedia.org/wiki/File:Dirt_and_Mud_001_-_Loose_Dirt.jpg |
| `ground_soilclods_TitusTscharntke.jpg` | Straight down on dry tilled earth in low sun: pale clods from grains to fist-sized over darker fines, unevenly spread | Titus Tscharntke, Public domain | https://commons.wikimedia.org/wiki/File:Earth_texture.jpg |
| `ground_soildistance_NationalOceanicandAtmosp.jpg` | Bare cracked soil from the feet to a shore some hundreds of metres away: separate clods near, an even brown with faint broad bands past the middle distance | National Oceanic and Atmospheric Administration, Public domain | https://commons.wikimedia.org/wiki/File:California_Drought_Dry_Lakebed_2009.jpg |

What they agree on [A]:

- No ground repeats, and none is even: patches of density and tone come in several sizes at once, from a hand's width to metres.
- With distance the fine texture goes first and the broad patches stay. The lake bed is clods near the feet and an even brown with faint bands past the middle distance; the meadows are blades to about 20 to 30 m, then one green with light streaks.
- Moss breaks up over soil in islands with ragged edges, not in a blend.
- Stones lie in the soil, not on it.

### Targets

| Target | Checked by |
| --- | --- |
| No repeat seen at the Meadow stop or in the sunlit views, near or in the middle distance | The slice's sheet, beside these photographs |
| Between 40 and 128 m the broad variation stays: no flat paint | The same sheet, and a slow pan for shimmer |
| Every base's rim in the ground on every slope its layer allows | `ScatterTests`, against the Surface itself |
| Every rock mesh's underside in the ground at the steepest slope, at any turn | The sample's rock test |
