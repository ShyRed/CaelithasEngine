# Nature N8a: the far field's colour

Date: 2026-12-22. Part of the [nature foundation index](index-nature-foundation.md). Builds on [visual-foundation-look.md](visual-foundation-look.md) and [forest-review-terrain.md](forest-review-terrain.md). What was built: [terrain-materials.md](../design/terrain-materials.md#the-far-field).

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment.

## 1. How others colour terrain at range

- **Far Cry 5** (Moore, GDC 2018, https://media.gdcvault.com/gdc2018/presentations/TerrainRenderingFarCry5.pdf) [V]: each terrain node carries a baked normal map, albedo map and colour modulation map, 132 × 132 texels each. Far ground is shaded from those alone, and only near ground reads the splat map and its detail materials. The text does not give the distance where one takes over.
- **Battlefield 3** (Widmark, GDC 2012, https://media.gdcvault.com/gdc2012/slides/Programming%20Track/Widmark_Mattias_Terrain_in_Battlefield3a.pdf) [V]: detail splatting should stay within about 50 to 100 m. A low-resolution colour map lies over the splatting, with occlusion baked in to hide its blur. The sparsest trees sit at the terrain quadtree's root, so they draw furthest.
- **Horizon Zero Dawn and Ghost of Tsushima:** nothing on far ground colour found in a source we could read.
- [A] Both sources agree on the principle: past the detail, the ground is a colour of its own. Both bake it, because artists paint it. Ours follows from noise and the Scatter's masks, so it can be worked out per pixel, with no Asset and no memory.

## 2. Why per pixel here

- [calc] Terrain vertices at 1080p lie 21 m apart from 1.3 to 2.7 km, 41 m to 5.3 km, 83 m to 10.6 km and 166 m to 21 km. Patches of 110 to 220 m need at least two samples each, so a colour per vertex fails past about 5 km and would shift as Nodes morph.
- [calc] Gradient noise wrapped after 1,024 cells of 220 m repeats after 225 km along each axis.

## 3. The repeat came from the layers

[V, our stills] With only the patches added, slopes facing the eye still showed a grid. It came from two terms the sward keeps from its layers: the macro tint, which repeats every 28 m, and the fine detail, every 4 m. Mips do not remove them on a slope, as anisotropic filtering keeps them sharp along it. Both fade out where the patches fade in.

## 4. The Reference Set

Photographs outside the repo, in the reference library's `scenes/`:

| File | Licence | Used for |
| --- | --- | --- |
| `cloud-shadows/cloudshadows_valley_WilfredoRodriguezWilfred.jpg` | CC0 | A forested valley in sun and cloud shadow: crown texture and hue at range |
| `meadow/meadow_distance-slope_LeonhardLenz.jpg` | CC0 | A meadow slope at range: patches of kind and brightness |

Measured on the valley photograph, decoded from sRGB [V]: a photograph carries its camera's processing, so these are guides, not targets.

| Region | Red / green | Blue / green |
| --- | --- | --- |
| Near canopy in sun | 0.81 | 0.38 |
| Far slope in sun | 0.73 | 1.24 |
| Far slope in cloud shadow | 0.70 | 1.31 |

- The far shaded slope has 0.58 of the far sunlit one's luminance (0.075 against 0.129).
- [A] A far forest in cloud shadow is blue in the photograph too: haze adds blue light whatever the ground does.

No published figure was found for forest against meadow luminance, for dry against wet meadow, or for how much a meadow's green varies over 10 to 300 m.

## 5. Matching the canopy to the drawn trees

The same pixels were drawn once as Impostors and once as ground (the trees' reach set to 2 km and 1 km), with the wind off, facing 300° in the sunlit view [V]:

| | Luminance | Red / green | Blue / green |
| --- | --- | --- | --- |
| Shade: trees | 0.022 | 0.72 | 0.86 |
| Shade: canopy, first try, then built | 0.023, 0.024 | 0.59, 0.66 | 1.25, 1.08 |
| Sun: trees | 0.094 | 0.92 | 0.57 |
| Sun: canopy, first try, then built | 0.061, 0.081 | 0.83, 0.89 | 0.66, 0.53 |

- **The normal:** the hill's own faces the zenith, the bluest light in a cloud's shadow. Leaning it to the eye by 0.65, as the sides of crowns do, took the shaded blue / green from 1.24 to 1.10.
- **The haze:** drawn alone, it is 35% of the shaded canopy's green light and 20% of the trees'. Less it, both had a blue / green of 0.50 (split just before the last small change of colour), so what blue is left is the air's. The likely reason is that the ground seen past a tree lies further away than the tree.
- **Tried and dropped:** transmitted light (no change with the sun behind the camera), less sky light for the crowns' own shade (darker, no less blue), and a weaker sheen (darker in sun, hardly less blue).

## 6. Crowns that stand

[V, our stills] Noise on the ground reads as ripples: a grazing eye squashes it to streaks. A CPU prototype and then the shader took four height layers of one noise, shifted along the eye's ray, and kept the highest that the ray meets, as shell-textured fur does. The mean level stays at 0.43 to 0.44 from 3 to 20 degrees above the ground, so the colour holds for an eye near the ground. It falls to 0.37 at 45 degrees and 0.34 from overhead [calc], where the far forest is a tenth darker. The layers sit a quarter of a crown's height apart in 3D noise, so the upper ones differ from the lower: clumps that thin out upwards, not true cones.
