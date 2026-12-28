# Structure Generators: what to build first, and how

Date: 2026-12-27. Question: how should the engine generate its first buildings and walls, photoreal, on generated ground, from a 2-CU integrated GPU upwards?

Tags: [V] opened at the source this session (tool extraction or PDF text); [S] secondary source or search summary; [M] memory; [C] calculated; [A] assumption or judgement.

Not repeated here: the building grammar ([procedural.md](../design/procedural.md)), rocks and meshes ([rock-generators.md](rock-generators.md), [mesh-ops.md](mesh-ops.md)), Detail Levels and materials ([procedural-content.md](../design/procedural-content.md), [material-generators.md](material-generators.md)), Stamps ([body-landforms.md](../design/body-landforms.md#the-rules)), the Frame budget ([nature-ultra-budget.md](nature-ultra-budget.md)).

## Answer in short

- **Build a dry stone field wall first.** It has no interior, follows the ground, shows generated stone at arm's length and reads as a line across a meadow. [A]
- **A ruined tower is second.** It reuses the wall's stone layout and adds openings, mortar and a broken top. [A]
- **It is only half a continuation of the rock Generator.** Field, mesher, levels and shading carry over. A layout that fits stones against each other is new. [A]
- **One stone is one instance** of a few variants. A 100 m wall is about 8,000 stones, too many for one unique mesh. [C]
- **Past 30 to 40 m draw a shell:** one lumpy wall mesh with baked normals and ragged cope. [A]
- **Don't flatten terrain yet.** Choose gentle places, step the footings, reach below the ground. A Recipe "pad" can come later. [A]
- **No enterable hut yet.** Without an indoor light term a room is lit like a meadow. [A]
- **Low is the risk:** about 2 to 5 ms on the 2-CU GPU for a small group, within a factor of three at best. [C]

## 1. Methods

Far Cry 5 draws cliffs and fences from splines and masks in Houdini ([rock-generators.md](rock-generators.md)). Infinigen Indoors lays out rooms with a solver, offline [[V]](https://arxiv.org/abs/2406.11824); useful when we furnish.

| Method | What it gives a team of one plus agents |
| --- | --- |
| Split and shape grammars (Wonka 2003; CGA, Müller 2006) [[S]](https://dl.acm.org/doi/10.1145/1179352.1141931) | Code-first and testable; each style is new rules and parts [A] |
| Spline grammar (Unreal PCG) [[V]](https://dev.epicgames.com/documentation/en-us/unreal-engine/using-shape-grammar-with-pcg-in-unreal-engine) | Sized modules fill a spline, stretching the leftover. Fits fences; repeats show [A] |
| Modular kits (Skyrim) [[S]](http://blog.joelburgess.com/2013/04/skyrims-modular-level-design-gdc-2013.html) | 2 kit artists and 8 level designers made 400+ interior cells; reuse brings "art fatigue". Wants modelling hours we lack [A] |
| Wave function collapse (Townscaper, Bad North) [[V]](https://github.com/mxgmn/WaveFunctionCollapse) | Fits modules to neighbours; the work is the module set [A]. Later, for villages |
| Brick by brick (Tiny Glade) [[S]](https://reducer.xgoose.org/items/11316) | Every brick and shingle an instance, up to about a million; the coarsest brick a 6-triangle box. Proves the instancing route |
| Stone patterns (Miyata 1990) [[S]](https://dl.acm.org/doi/10.1145/97880.97921) | Joint network, then height maps: a far or Low texture [A] |
| Rock piles by aperiodic tiling (Peytavie et al. 2009) [[S]](https://onlinelibrary.wiley.com/doi/abs/10.1111/j.1467-8659.2009.01557.x) | Touching stones carved as Voronoi cells, no physics; used for walls too. Best lead for rubble [A] |

## 2. The first structure

| Candidate [A] | With today's Generators | New materials | Ground, interior | Work |
| --- | --- | --- | --- | --- |
| Standing stones | Rock Slabs as they are; landmark only | None | Sunk; none | Very small |
| **Dry stone wall** | Yes, with a new layout; guides the eye | None | Follows it; none | Medium |
| **Ruined tower or wall** | Mostly; strong landmark | Mortar, rubble core | Stepped footing; open | Medium, after the wall |
| Wooden fence | Partly; modest | Split wood | Follows it; none | Small |
| Arched bridge | Partly; needs drawn rivers | Mortar, arch stones | Both banks; none | Medium |
| Log hut | Bark helps | End grain, planks, roof | Level floor; **yes** | Large |

**Is the wall a continuation of the rock Generator?** [A]

- **Carries over:** the field, mesher, simplifier, mesh checks, moss mask, variants and instancing.
- **Texture:** the sample's rocks have none, only vertex colours; just the terrain's shader is triplanar. Wall stones seen at arm's length need box-projected texture coordinates and the Rock material's maps.
- **Does not:** rock shapes are loose, rounded stones. Wall stones need a flat face, a bed and a set length and height. Packing (courses, crossed joints, through stones, cope, ends) is new, and so is one collider per stretch of wall.

Scaled boulders would leave daylight and "letterbox" holes, which wallers count as faults [[V]](http://www.dswales.org.uk/files/StoneworkPDF24.pdf). So add a `WallStone` shape class (flat face, flat bed), lay cells course by course, fit a variant to each cell by a small non-uniform scale, and fill behind with a dark core mesh. Spike this against Voronoi-carved stones.

A ruin is different masonry: two faced skins with rubble fill [[S]](https://historicengland.org.uk/education/training-skills/training/webinars/recordings/structural-conservation-ruins-masonry-walls-pt1/). Its broken top shows that core, and may carry a "soft cap" of turf [[S]](https://historicengland.org.uk/advice/technical-advice/monuments-and-sites/soft-capping/), which our grass and moss could draw.

## 3. Targets

### Dry stone field wall

| Measure | Target | Source |
| --- | --- | --- |
| Height with cope | 1.0 to 1.4 m | 1.0 to 1.2 m Cotswold [[V]](https://thestonetrust.org/wp-content/uploads/2018/02/cotswold-spec-updated-2009-1.pdf); levelled for copes at about 1.15 m [[V]](https://www.dswa.org.uk/wp-content/uploads/2018/07/What-is-a-dry-stone-wall.pdf) |
| Width at base / under cope | 0.60 to 0.70 / 0.35 to 0.40 m | Both of the above [V] |
| Batter, each side | 1:6 to 1:10, default 1:7 (1:12 only with flat stone) | [[V]](http://www.dswales.org.uk/files/StoneworkPDF24.pdf); Cotswold 1:9 to 1:12 [V] |
| Footing trench | 0.10 to 0.20 m deep, about 0.7 m wide | Cotswold and DSWA sheets [V] |
| Courses | Big stones low, thinner upward; one on two, two on one | [V] both |
| Face stone | 0.05 to 0.30 m high, 0.1 to 0.5 m long | 0.25 to 0.30 m is large [V]; range [A] |
| Running joints | None through more than two courses | Technical guide [V] |
| Through stones | One per 1 m at half height; above 1.2 m two rows at 1/3 and 2/3, staggered | [V] |
| Cope | Stands on edge, spans the top, no gaps; 0.35 to 0.45 m across; 0.15 to 0.30 m high | Width [V]; height [A] |
| On slopes | Footing stepped level; above 20% courses horizontal; the line follows the land | Cotswold sheet [V] |

### Small ruined tower

| Measure | Target | Source |
| --- | --- | --- |
| Plan, outside | 9 × 7 to 12 × 9 m; a lesser watchtower may be 6 × 6 m [A] | Dryhope about 10 × 7 m [[V]](https://portal.historicenvironment.scot/apex/f?p=1505%3A300%3A%3A%3A%3A%3AVIEWTYPE%2CVIEWREF%3Adesignation%2CSM6161); Smailholm 12.1 × 9.4 m [[V]](https://en.wikipedia.org/wiki/Smailholm_Tower); Isle 8.9 × 6.7 m [[V]](https://en.wikipedia.org/wiki/Isle_Tower) |
| Wall thickness | 1.0 to 1.6 m (up to 2.4 m for a strong tower) | Isle 1.0 m, Dryhope 1.6 m, Smailholm 2.4 m [V] |
| Storey height | About 3 m | Plunton: 10.7 m for three storeys and an attic [[S]](https://en.wikipedia.org/wiki/Plunton_Castle) [C] |
| Door | 0.9 to 1.2 m wide, 1.7 to 2.0 m high, narrower inside | 0.91 m threshold [[S]](https://journals.socantscot.org/index.php/psas/article/download/9066/9034/9020); 1.2 m out, 0.7 m in [[S]](http://www.wosas.net/wosas_site.php?id=7105); height [A] |
| Ground-floor opening | About 0.45 m wide; loops 0.5 × 0.15 m | Isle [V] |
| Arrow slit | 0.08 to 0.12 × 0.8 to 1.1 m, splayed to about 0.8 m inside | Popular sites [[S]](https://heritage-atlas.co.uk/arrow-loop-meaning-the-narrow-slit-that-protected-archers/) |
| Coursing | Rubble, courses 0.15 to 0.35 m; larger squared corner stones | [A] |
| Ruin | Corners stand highest (Isle [V]); floors and vault gone; a grassy mound at the foot, few loose stones (Ardstinchar) | |

Check both against photographs.

## 4. Sitting on generated ground

- **Now:** choose gentle places by slope rules, as Scatter masks do. [A]
- **Now:** walls conform and footings step; steep slopes keep courses level. [A]
- **Now:** foundations reach 0.3 to 0.5 m below the lowest exact height. This also hides coarse ground at range. [A]
- **Later, when houses need level floors:** a pad.

**A pad**, if built [A]: an optional list in the body's Recipe, like a pinned Stamp. Centre, outline, finite reach, falloff. Target height comes from the unpadded height at the centre, so it stays pure. `height = lerp(base, target, weight)`; overlaps combine by an order-free rule. A Recipe naming none writes nothing and moves no golden hash, as the [rules](../design/body-landforms.md#the-rules) ask. It is not deformation by play. Bounds and Node Level Error must include it.

**Published:** Ghost Recon Wildlands reshapes terrain under generated villages [[S]](https://icode.best/i/17001944127531). Far Cry 5 roads stop terrain deformation nearby, and houses are placed by hand [[S]](https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/). No Man's Sky players report ground and grass returning inside bases [[S]](https://steamcommunity.com/app/275850/discussions/0/1746720717330759372).

**Grass and paths.** The Grass Field already bares a disc at each instance, with a ragged rim ([procedural-content.md](../design/procedural-content.md#grass-field)). Structures need a capsule or polygon footprint, floor litter inside, and paths as polylines that lower grass density and raise a soil weight. All are Visual Output. Scatter must keep out of the same outline, which is Gameplay Output. [A]

## 5. Large surfaces without a repeat

Stones as geometry break most repeats; give each instance its own texture offset and tint [A].

| Technique | Use, cost and limit |
| --- | --- |
| Hex tiling (Heitz and Neyret 2018; Deliot and Heitz 2019) [[V]](https://unity.com/blog/engine-platform/procedural-stochastic-texturing-in-unity) | Plaster, soil, moss. 3 samples per map, up to 9 with triplanar [C]. Stochastic textures only, not brick patterns |
| Hex tiling without histogram tables (Mikkelsen 2022) [[V]](https://jcgt.org/published/0011/03/05/) | Easier to add; slightly less faithful colour |
| Macro variation, detail normal, wear | Damp foot and grain in a few operations; pale edges and dirty joints baked into vertex colour [A] |
| Decals; trim sheets | Cracks and stains (none yet, M7); beams and planks (need UVs) [A] |

Parallax here fades out by 15 m ([materials.md](../design/materials.md#parallax)) and changes no outline, so it cannot be the far wall.

## 6. Detail Levels, far look and interiors

At 1080p and 60° vertical view, a 2 cm joint is one pixel at about 19 m, a 0.25 m stone at 230 m, and a 1.1 m wall is 10 px at 100 m. [C]

| Range [A] | Wall | Per metre [C] |
| --- | --- | --- |
| 0 to 15 m | Stones at 150 to 400 triangles | 12k to 32k |
| 15 to 40 m | Stones at 50 | 4k |
| 40 to 250 m | Shell segment, baked normal and colour, cope kept in the outline | about 100 |
| Beyond | Merged coarse shell, then none | under 20 |

- **Stones per metre:** about 2 m² of face over 0.03 m² a stone, plus copes: about 80. [C]
- **One mesh for 100 m** would be about 1.2 million triangles at 150 a stone, so instance. Instances at 16 bytes: 128 KB. [C]
- **The shell is generated from the same layout,** so outlines agree. Cross-fade by the existing dither. [A]
- **Whole buildings:** merge a far group into one proxy, as Unreal's HLOD does to cut draws [[V]](https://dev.epicgames.com/documentation/en-us/unreal-engine/hierarchical-level-of-detail-in-unreal-engine). Impostors suit towers; a long thin wall fills an atlas badly. We have no Nanite. [A]
- **The CPU** handles segments, never stones. [A]

**Interiors**

- **Seen through windows:** interior mapping ray-casts fake rooms in the pixel shader. In van Dongen's test a building took 10 polygons against 158, won from about 100 buildings, and depth-first drawing raised the frame count 44% [[V]](https://www.proun-game.com/Oogst3D/CODING/InteriorMapping/InteriorMapping.pdf). Small deep medieval openings mostly need only a dark reveal. [A]
- **A hut you can enter** needs sky light stopped indoors ([sky ambient](../design/sky-ambient.md) has only short-range GTAO and a canopy map), a hearth light and bounce light (M7), no grass inside, and portal culling. [A]
- **A cheap first step:** the Generator knows its geometry, so it can bake sky visibility per vertex. That also serves tower interiors and wall crevices. [A]

## 7. Cost of a small group

Scene [A]: 100 m of wall and six small ruins or huts, buildings covering a quarter of the screen. Triangles include one shadow redraw.

| Quality, GPU, render size | Drawing | Triangles [C] | GPU ms [C] |
| --- | --- | --- | --- |
| Low, 2-CU integrated, 640 × 360 | Shells only, no parallax | about 50k | 2 to 5 |
| High, RTX 5090, 1707 × 960 | Stones to 40 m | about 0.9 M | about 0.25 (about 1.3 on the laptop RTX 3070) |
| Ultra, RTX 5090, 2560 × 1440 | Stones to 60 m, fuller near | about 2.3 M | about 0.6 |

Assumed [A]: 0.3 ms per million shaded pixels and 0.14 ms per million triangles on the 5090, twice the unshaded rate of the Scatter spike ([measured here](../design/procedural-content.md#gpu-scatter)). Laptop 5.2 times slower ([measured here](nature-calibration.md)); the integrated GPU 26 times slower again by shader rate ([C](nature-calibration.md)). Geometry on it may scale quite differently. Ultra and High sit within the 0.8 ms at 1440p that [nature-ultra-budget.md](nature-ultra-budget.md#what-later-content-needs) set aside for villages.

## Open, for a spike

1. Variants fitted to course cells, against Voronoi-carved stones, on 10 m of wall.
2. The distance where the shell can replace stones unseen.
3. Shell against instanced stones on the integrated GPU.
4. Whether shadows and GTAO give the joints depth.
5. Baked sky visibility inside a roofless tower.
6. "Structure" and "Pad" for the [Glossary](../../GLOSSARY.md), which has neither.

## Not found

Tiny Glade's brick layout method; Ghost of Tsushima or Far Cry 6 building tools; Horizon or Witcher 3 terrain under houses; a measured cope height; medieval door heights; per-building triangle budgets; CC0 close-ups of moss on a wall.

## Reference Set

Twelve photographs, fetched 2026-12-28 into the reference library's `structures/` ([Reference Sets](README.md#reference-sets)). Each licence is as its file page states.

| File | Shows | Author, licence |
| --- | --- | --- |
| [Inisheer](https://commons.wikimedia.org/wiki/File:Inisheer-Dry_Stone_Walls.jpg) | Walls across fields to 500 m | Sonja1982, CC0 |
| Yorkshire [01](https://commons.wikimedia.org/wiki/File:Dry_stone_wall_01.JPG), [02](https://commons.wikimedia.org/wiki/File:Dry_stone_wall_02.JPG) | Wall faces from 2 m, lichen | Immanuel Giel, public domain |
| [Ardstinchar](https://commons.wikimedia.org/wiki/File:Ardstinchar_Castle_ruins.jpg) | One high corner, core laid bare, grassy mound | Unoquha, CC0 |
| [White House 01](https://commons.wikimedia.org/wiki/File:Jun2024._White_House,_County_Down,_Northern_Ireland_01.jpg), also 03, 04, 06, 08 and 09 of the series | Lime, openings, broken edges, low sun | Ridiculopathy, CC0 |
| [Skipness](https://commons.wikimedia.org/wiki/File:Skipness_castle_IW.jpg) | Turf on a wall top | Ingo Wölbern, public domain |
| [Leienfels](https://commons.wikimedia.org/wiki/File:Burgruine_Leienfels01.jpg) | Low ruin among trees | Sven-121, CC0 |

By eye: stones are about three times as long as high; lime lies nearly flush and takes about a quarter of the face; broken edges step along the courses.

Still wanted: wall ends, a wall on a slope, a broken wall's core close by, a tower at 200 m.
