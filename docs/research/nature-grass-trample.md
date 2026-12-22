# Grass under feet: trample fields and real stems

Research for slice N6d (2026-12-22): grass blades and flower heads bend away from and are pushed down under characters and Vehicles, and recover over seconds. Builds on [nature-grass-blades.md](nature-grass-blades.md) and [nature-grass-field.md](nature-grass-field.md). Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source this session, [S] secondary source or search summary, [M] memory, [calc] our arithmetic, [A] our assumption or game choice.

Fetch record: the GDC Vault slides could not be read, so every studio claim is an abstract or a blog line. No source gave a texture size for a shipped game.

## 1. How games do it

| Source | What it says |
| --- | --- |
| Ghost of Tsushima | [S] "Particle grass displacement" pushes grass aside for the player and the horse ([PlayStation Blog](https://blog.playstation.com/2021/01/12/how-stunning-visual-effects-bring-ghost-of-tsushima-to-life/)). Wohllaib's [talk](https://gdcvault.com/play/1027214) covers blades; nothing on a field layout was found |
| God of War (Feeley, GDC 2019) | [V] The [abstract](https://gdcvault.com/play/1026036/Interactive-Wind-and-Vegetation-in) lists "ground vegetation character interaction with swaying settle" next to mip-chain flood-fill and sparse 3D flow. Texel size, extent and decay are not public |
| Horizon, BotW, TotK | None found. Guerrilla's vegetation talk is members-only; no write-up covers player bending |
| The Riftbreaker | [V] [Game Developer](https://gamedeveloper.com/design/creating-a-vegetation-system-that-reacts-to-the-environment-2): a bending component per mech, enemy and rocket, weakening with distance; a weighted average of wind, bend and shockwave; recovery time and damping tuned per model |
| Unreal practice | [V] [Kodeco tutorial](https://www.kodeco.com/6314-creating-interactive-grass-in-unreal-engine-4): a top-down scene capture of particle brushes into a vector field. Direction in red and green, remapped to 0..1, neutral (0.5, 0.5). Particles live 5 s on a linear alpha fade, 150 units across, 20 a second. The newest brush must draw on top |
| Unity practice | [V] A [spring buffer](https://thuleanx.github.io/graphics/grass): each texel holds displacement and velocity. A compute pass stamps a sphere falloff, strength squared, direction from the offset, then a damped spring recovers it. A [glossary](https://www.seeles.ai/game-glossary/grass-interaction) example uses a 0.4 s half-life |

What the sources agree on:

- **Per texel:** a 2D bend vector, so strength and direction in one value. Spring variants add a velocity or flattening channel [V].
- **Decay:** per-Frame fade, a lifetime, or a spring. Decay should use elapsed time, not Frame count [V, seeles].
- **Contacts:** a falloff stamp, direction from the offset or the motion [V].
- **World lock:** store in world space so camera motion does not drag old marks [V, seeles].
- **Motion vectors:** no source covers them. Ghost gives grass no velocity at all (see [nature-grass-blades.md](nature-grass-blades.md#1-ghost-of-tsushimas-blades)).

What goes wrong [V unless marked]:

- Distance to the current contact alone has no memory, so grass snaps up behind the walker.
- Overlapping footsteps double the push, and wind on top overshoots the blade length: blend and cap.
- [calc] **8-bit decay stalls.** At 60 Hz and a 2 s half-life the Frame factor is 0.9943. In a UNORM8 texel, `round(v × 0.9943)` stops changing below about 87/255 (0.5 / 0.0057), so a third of the trail never fades. Use 16-bit texels (the stall is at 0.13%).

## 2. Real grass under a foot

**Not published:** a single step's flattened fraction, the lie direction, the track width, and the seconds-scale recovery. Trampling ecology counts 25 to 3000 passes, measures at 2 weeks and 1 year, and never films one step. What exists:

| Finding | Tag, source |
| --- | --- |
| One pass is a one-way walk at natural gait, a walker of about 75 ± 10 kg in lug-soled boots, 25 to 500 passes per lane | [V] [Cole 1995, INT-RN-425](https://www.umt.edu/media/leopold/pubs/258.pdf) |
| Four forb, herb and shrub types, mean of 25 to 500 passes: height 29% of control after trampling with lug boots (34% in running shoes), 69% (72%) after 1 year. Heavier tramplers (77 against 59 kg) cut height more | [V] same |
| A sedge turf's height falls at low use but stays above 50% at 500 passes; a graminoid Kobresia type keeps 39% after 200; a forb meadow keeps 29% after 25 and 2% after 500. After one year the sedge turf's recovery was "virtually complete" | [V] [Cole 1993, INT-464](https://archive.org/details/tramplingeffects464cole) (OCR text, tables garbled) |
| A cereal stem lodged at a lower internode can return upright by over-bending; its rate depends on how early the lodging was. Mature stems cannot elongate and do not recover | [S] [J. Crop Sci.](https://www.jstage.jst.go.jp/article/jcs1927/18/2-4/18_2-4_147/_article/-char/en) abstract; [Alberta](https://www1.agric.gov.ab.ca/$department/deptdocs.nsf/ba3468a2a8681f69872569d60073fde1/6e7f64b97d4d253a87256a71006d8545!OpenDocument) |
| Turf wear trials rate recovery in days and weeks, never hours; lawn stripes last days, unmeasured | [S] Rutgers and Michigan State trials; lawn-care pages |

So, for the engine:

- **Two time scales [calc].** An elastic part (a blade pressed below its yield bounces back, damped) is seconds. A plastic part (a bent node, a broken blade, a stem that must re-erect by growth) is hours to days for living stems, none for mature ones. The engine models only the first, and no number for it was found: Lolium leaf stiffness could not be found, and [S] Vincent 1983 only says dry leaves are over seven times stiffer.
- **Photographs** (below): a track in tall grass looks shorter, flatter and ragged-edged, with a fringe of leaning stems over about 0.2 to 0.3 m. Its brightness follows the lay and the light, not a constant tint.

## 3. Suggested starting ranges [A]

Real blades cannot lie out beyond their own length, so the geometry of the Grass Field's 0.30 to 0.75 m heights bounds the reach [calc].

| Quantity | Person walking | Vehicle | Reasoning |
| --- | --- | --- | --- |
| Contact radius (full effect) | 0.30 to 0.45 m | half its width plus 0.2 m | A foot is 0.1 m wide [M], but legs push tall grass; photographed tracks are 0.3 to 1.5 m wide |
| Falloff to zero | 1.5 to 2 × the radius | the same | A soft edge of 0.2 to 0.3 m matches the photographs |
| Flattening under the foot (height left) | 0.25 to 0.45 of standing for tall grass, 0.5 to 0.7 for turf | 0.15 to 0.3 | Cole's multi-pass 29 to 34% sets the floor, one step leaves more |
| Reach of the outward bend past the contact | 0.15 to 0.4 m (up to 0.5 × the blade length) | 0.3 to 0.6 m | A blade tip travels at most its length |
| Attack (time to full) | 0.06 to 0.15 s | 0.1 to 0.25 s | At least 4 Frames at 60 Hz, so no pop; a foot's contact is about 0.3 s |
| Recovery (half-life) | 1.5 to 3 s, almost gone by 8 to 12 s | 3 to 6 s, gone by 15 to 25 s | Seconds. Seeles' 0.4 s is too brisk [V]. The hours-long plastic part is out of scope |
| Direction | blend of radial from the contact and the velocity, velocity weighted 0.5 to 0.7 | the same | Lay direction under a foot is not published. The lodged-swathe photograph shows swirling lay [A] |

**Texture:**

- **Texel 0.1 to 0.125 m, extent 25 to 32 m (256² texels)**, centred on the camera and locked to the world. It scrolls by whole texels, and the new edge rows are cleared. A 0.4 m radius is 3 to 4 texels, enough for a bilinear tent.
- **Formats:** 16 bits per channel, ping-pong (the second copy is also the previous Frame's field).
- **Motion vectors [A]:** sample the previous Frame's field at the previous scroll offset to get the blade's previous tip. A stamp's attack moves a tip by 5 cm a Frame, which smears under TAA.
- **Fast contacts [calc]:** at 60 Hz a runner at 8 m/s moves 0.13 m a Frame (radius 0.3 m), a Vehicle at 30 m/s 0.5 m (radius over 1 m), so points leave no gaps there; a 0.3 m wheel at 30 m/s and 30 fps moves 1 m and does.

## 4. What N6d takes

- **Taken:** a contact radius of 0.45 m for the sample's walker, the wide end of the range, that fades out by 1.9 radii; the way it goes under it and outwards at its rim; a texel of 0.125 m; recovery by elapsed time, gone at 20 s.
- **Not taken:** 256² texels, as 32 m each way at 0.125 m needs 512², of which each Frame writes only what is trodden; points, as a small fast wheel leaves gaps, so a contact sweeps back over its Frame; 16-bit texels, as the press is a float.
- **Changed by the look batches:** recovery was 8 s at first, by the half-life below. The maintainer saw 8 and 12 s on the Meadow and asked for 18 to 20, so it is 20 s and half risen after about 9.5 s, past the target's 1.5 to 3 s. A blade lies nearly flat at a weight of 1; half down hardly read as a trail.

## Reference Set

N6d's photographs are in the reference library under `flora/trampled-grass/`, outside the repository. Each is CC0 or public domain as its own file page states; none is committed. Commons holds few of this subject, so the set is four.

| Shows | Source | Author | Licence |
| --- | --- | --- | --- |
| A bare path about 1 m wide in 0.5 to 0.7 m dry grass, edge leaning in | [Dirt_trail_between_tall_dry_grasses…](https://commons.wikimedia.org/wiki/File:Dirt_trail_between_tall_dry_grasses_on_the_Santa_Rosa_Plateau,_California.jpg) | Z3lvs | CC0 |
| A worn track 0.3 to 0.5 m wide in 0.6 m grass, a flatter fringe, edge soft over 0.2 to 0.3 m | [Footpath_curving_through_tall_dry_grass…](https://commons.wikimedia.org/wiki/File:Footpath_curving_through_tall_dry_grass_under_cloudy_sky,_Potawatomi_State_Park,_Wisconsin.jpg) | Z3lvs | CC0 |
| A 1.5 m track in 1.2 to 1.5 m prairie grass: short green mat inside, bright tan outside, no edge line | [Tall_grasses_along_the_hiking_trails…](https://commons.wikimedia.org/wiki/File:Tall_grasses_along_the_hiking_trails_in_the_fall_(f11d769c-1dd8-b71b-0b50-f925ccfbcb28).jpg) | NPS | Public domain |
| A lodged swathe: flat layered mats, lay turning 60 to 90° over about a metre, brighter than the standing crop, a sharp edge | [TRAMPLED_FIELD_ALONG_SPOON_RIVER_ROAD…](https://commons.wikimedia.org/wiki/File:TRAMPLED_FIELD_ALONG_SPOON_RIVER_ROAD_-_NARA_-_552504.jpg) | Arthur Greenberg (NARA) | Public domain |

### Targets

| Target | Value | Tolerance | Checked by |
| --- | --- | --- | --- |
| Contact radius for a walker | 0.3 to 0.45 m | none | the sample's constant |
| Height left under a foot, tall grass | 0.25 to 0.45 of standing | ±0.1 | by eye, on the Meadow stills |
| Edge softness | 0.2 to 0.3 m | by eye | the Meadow stills beside the photographs |
| Recovery half-life, walker | 1.5 to 3 s | ±20% | a fake-time test on the decay |
| Field decays to zero | no texel stuck over 0.5% after 30 s | none | the same test, at 60 Hz |
| Scrolling | a stamped lane does not change when the camera moves | none | a camera-step test |
