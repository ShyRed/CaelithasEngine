# Local lights: torch, campfire and the light grid (2026-12-28)

For M7's clustered lights, whose first part comes forward ([plan](../plans/local-lights.md), [design](../design/local-lights.md)). [V] page read, [S] only a search extract read, [K] read in our code, [C] reckoned, [A] judgement.

## 1. Real fire

| | Value | Source |
| --- | --- | --- |
| Hand torch, juniper branches with resin or fat | Five torches: 1.6 to 3.5 cd, 10 to 22 lux at 40 cm; their light reaches zero on the meter 2.5 to 3.6 m off; they burn 19 to 61 minutes | [V] Medina-Alcaide et al. 2021, table 1. https://pmc.ncbi.nlm.nih.gov/articles/PMC8208548/ |
| Small hearth, 0.9 kg of juniper and oak | 3.07 cd, 19.2 lux at 40 cm, 3.3 m | [V] the same |
| Fat lamp of stone | 0.5 cd | [V] the same |
| Campfire | 19 lux at 40 cm, 3 lux at 2 m | [S] Proc. R. Soc. B 293:20260602 (2026), closed to our tool. https://royalsocietypublishing.org/rspb/article/293/2078/20260602/483174 |
| Candle | 12.57 lm, 1 cd, about 1,900 K | [S] Unity HDRP's table. https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@14.0/manual/Physical-Light-Units.html |

- **A fire is no point from near** [C]: the campfire's 19 lux at 40 cm give 3 cd, its 3 lux at 2 m give 12. The far value is the one for light at a distance, so the torches' candela, all taken at 40 cm, are likely low too.
- **A large campfire: no measurement found.** 0.1 to 0.3 lumens a watt [S] would give 80 to 240 cd for 10 kW [C].
- **Colour:** 1,000 to 2,000 K is given as a range for firelight [V] (Medina-Alcaide), not measured. No spectrum of a wood flame found.
- **Flicker:** puffing at 1.5 / √D Hz for a flame D metres wide [S] (Cetegen and Ahmed 1993, as quoted by a 2022 paper in *Flow*): 4.7 Hz at 10 cm, 2.1 Hz at 50 cm [C]. A campfire was measured at 2.7 Hz [S]. How deep a flame's light flickers: not found.
- **Safety** [V]: no more than three general flashes a second, a flash being two opposing changes of 10% or more of the greatest relative luminance with the darker below 0.80, unless they cover less than a quarter of 10° of view. WCAG 2.2, 2.3.1. https://www.w3.org/WAI/WCAG22/Understanding/three-flashes-or-below-threshold.html

**In our night** [C]: at EV100 −4 a surface of albedo 0.2 shows as Middle Grey under 0.21 lux.

| Strength | Grey at | Three stops under it at | As bright as a full moon (0.25 lux) at |
| --- | --- | --- | --- |
| 3 cd | 3.8 m | 11 m | 3.5 m |
| 10 cd | 6.9 m | 19 m | 6.3 m |
| 150 cd | 27 m | 75 m | 25 m |

## 2. The light grid

- **Doom 2016** cuts the screen into 16 × 8 tiles and 24 slices of depth, with at most 256 lights a cell [S]. https://www.adriancourreges.com/blog/2016/09/09/doom-2016-graphics-study/, https://simoncoenen.com/blog/programming/graphics/DoomEternalStudy
- **Call of Duty** keeps a bit for each light in a tile, and a second mask by depth [S]. Drobot 2017. https://www.advances.realtimerendering.com/s2017/2017_Sig_Improved_Culling_final.pdf
- **Godot** allows 512 lights, decals and probes in view by default [V]. https://github.com/godotengine/godot-docs/blob/master/tutorials/3d/lights_and_shadows.rst
- **What costs:** on a 10 W integrated GPU a hobby engine measured 0.15 ms for the grid and 31 ms for shading some 15 lights a pixel; fetching their records cost more than the arithmetic [V]. https://github.com/lobinuxsoft/kooch/issues/823
- **Falloff** [V]: `I / max(d², r²) · (1 − d⁴ / R⁴)²`, Karis's window as Filament has it. https://google.github.io/filament/Filament.md.html

## 3. Shadows of a light that shines all around

- **Red Dead Redemption 2** draws a cube for the lantern and the campfire; fixed lamps keep a cube made in advance, and only near ones are drawn anew [V]. https://imgeself.github.io/posts/2020-06-19-graphics-study-rdr2/
- **Godot** leaves a map alone until something that affects it changes, and draws a cube by default: two paraboloids are quicker but bend [V].
- **Two paraboloids** are only as true as the meshes are fine [S]. Our distant trees are coarse, so a cube.

## 4. In our renderer

- Every lit draw takes its light from `lightsAt` and `lightSurface` [K], so one function adds local light everywhere.
- At night the moon casts through the same cascades as the sun by day [K]. Night saves nothing there.
- `photorealDirect` reads the DFG table through an address, and Anime's step takes a screen derivative [K]. Neither belongs in a loop over a cell's lights.

## Reference Set

In the reference library under `scenes/night-fire`. Both are under the Pexels licence, not CC0; the maintainer allowed them by name on 2026-12-28.

| Photograph | Shows | Author |
| --- | --- | --- |
| [Torch in a dark wood](https://www.pexels.com/photo/hand-holding-torch-in-forest-10664298/) | The flame by day: two to three times as tall as the torch's head, yellow-white in its middle, orange at its edges, tongues tearing off | Viacheslav Kan |
| [Torch in the snow](https://www.pexels.com/photo/a-woman-holding-a-torch-in-the-forest-6644222/) | At dusk: a flame burnt out to white, deep orange light on skin and wool, dark far sides, blue snow a few metres on | Ilya Andrianov |

**Missing:** a wood lit by a torch in full night, and a campfire with ground and trunks around it.
