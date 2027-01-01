# Structures

Status: the dry stone wall is built and stands in the sample (B1); stone buildings and their ruins are built, and a ruined tower stands in the sample (B7); roofs and timber are not · Packages: `CaelithasEngine.Procedural` (`Structures/`), the sample's `HomeWall`, `HomeTower` and `HomeStructures` · Research: [structure-generators.md](../research/structure-generators.md) · Plan: [m4-bodies-in-motion.md](../plans/m4-bodies-in-motion.md)

A structure is something somebody built, made by a Generator from a Recipe like a tree or a rock: a dry stone field wall, or a stone building, whole or as a ruin.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | Stone by stone, from one layout for the whole structure | The joints and the uneven courses are what one believes; every Detail Level and the far look come from the same stones |
| Stones | The rock Generator's, unchanged: 28 flat ones and 12 for the cope, scaled to the place each fits best | Tried against stones carved from Voronoi cells: those look like crazy paving and take six times the triangles |
| Ground | The Recipe carries the ground's heights along the line; no ground is changed | The Generator stays pure, and exact ground is never moved by what stands on it |
| Kinds | One Generator for all stone buildings; a watchtower and a cottage are its Starting Recipes | A new building is a new Recipe, never new code |
| Ruin and growth | Parts of the Recipe a game adds; without them a building is whole and clean, and they write nothing into the key | Any building can fall and grow over the same way |
| Pieces | A Mesh Bundle for each stretch or panel of at most 4 m | Stretches pick their own Detail Level; the renderer needs nothing new |
| Colliders | Boxes from the line or ground plan, the openings and what still stands | Gameplay Output must not depend on which stones were picked |
| Grass | `GrassStrip`: none under the wall, longer blades beside it | Nobody treads or mows there |

## The wall

`WallGenerator` turns a `WallRecipe` into a `WallBundle`: stretches, and the list of stones.

1. **The line** (`WallLine`): points at most 2 m apart with the ground's height, its slope across, and how much of the wall still stands there. A gap is two walls, each with a built end; a wall that falls away is one whose `Standing` runs out.
2. **The layout** (`WallLayout`): courses shared by both faces, large stones low; each stone keeps its joints 5 cm from those below; some places take two or three small stones and some stones rise into the next course; a through stone about every metre at half height; stones across the whole width at a built end; a cope on edge; fallen stones where the wall is broken. The [measured numbers](../research/structure-generators.md#dry-stone-field-wall) are its tests.
3. **The meshes** (`WallMason`): each stone takes the rock whose shape fits best, turned one of four ways. What lies more than 10 cm behind the face is left out. A stretch with more stones than a level can show takes coarser rocks, then flat pieces; it never fails. A dark core stands behind the joints, so no daylight shows through.

| Level | Shows | Triangles for 4 m, at most |
| --- | --- | --- |
| 0 to 2 | The stones at falling budgets | 40,000, 14,000 and 5,000 |
| 3 | One flat piece a stone, tinted alike, from the same layout | 1,600 |

**Ladder and Readiness** ([progressive-content.md](progressive-content.md)): one rung, as the whole wall takes about as long as a few trees. It has no Stand-in: grass grows beside its line from the start, and it shows once it and its stone's maps are made. Its colliders come from the Recipe alone, so nothing that needs them has to wait for the meshes once physics reads them (PC3).

**Colour word:** R faces up, G is cavity and depth in the joint, B the stone's own tint, A the height as a share of the wall's. The game turns them into colours: moss, dark joints, a damp foot, lichen on the cope.

## Stone buildings

`StoneBuildingGenerator` turns a `StoneBuildingRecipe` into a `StoneBuildingBundle`: panels, and the list of stones. `StoneBuildings` holds the Starting Recipes, with [measured sizes](../research/structure-generators.md#small-ruined-tower).

1. **The plan** (`BuildingPlan`): walls between the corners, their thickness from floor to floor, their courses, how high each still stands, and the mound of what fell. It is exact, and both the colliders and the stones read it. So ruin never depends on which stones a wall has. A ruined wall is in pieces of 0.3 to 1 m, each ending on the joint of a course; the colliders and the broken edge both step from piece to piece. Where a lintel has lost what it lay on, what stood over the opening is gone too.
2. **The layout** (`BuildingLayout`): the courses run round the building and come level with sills, lintels and floors. Corners and the sides of openings get stones long and short in turn; openings get lintels and a sill through the wall; floors a ledge and beam holes. A niche, such as a hearth, is an opening that doesn't go through.
3. **Ruin** (`StoneRuin`): a stone stays if its piece of the wall reaches the stone's top, and none that stays moves. The rough inside shows at the break. A share of what fell lies as a mound one can walk over. A doorway stays clear of it, or a lintel over a mound leaves no room for a head: where an opening goes through the wall from the floor on, is wide and high enough for a child, and the wall still stands at one side of it, nothing lies in it or for 1 m before and behind it. The mound runs down to that way by its own slope of 1 in 2, as if somebody had pushed it aside (`BuildingPlan.FromDoorway`); its peaks carry this, so the stones, the sod and the colliders all keep out. No value turns this off: a mound never reliably blocked a door, so a game that wants one shut puts something in it.
4. **Growth** (`StoneGrowth`): lichen in crusts as large as a hand, moss, and sod on broken tops and on the mound.
5. **The meshes** (`BuildingMason`): lime stands nearly flush between the stones, so a stone needs only its front. What the lime, the ground, the mound or the wall itself hides is left out. In a dry building the dark inside lies 12 cm deep, as in the wall. Budgets and levels are the wall's. Corner stones, the sides of openings and lintels take squared rocks, the faces rough ones.

Triangles by rule, not measured on a GPU. Those from a distance are the whole building's, before the renderer drops what is hidden or behind the camera:

| Building | Stones | Level 0 to 3 | From 10 m | From 76 m | Vertices and indices on the GPU |
| --- | --- | --- | --- | --- | --- |
| Watchtower | 5,600 | 484,000, 252,000, 108,000, 16,000 | 265,000 | 16,000 | 39 MiB |
| Watchtower, ruined | 3,800 | 464,000, 220,000, 89,000, 20,000 | 266,000 | 21,000 | 35 MiB |
| The sample's ruined tower | 3,000 | 378,000, 183,000, 78,000, 17,000 | 215,000 | 26,000 | 29 MiB, 15 of it Level 0 |
| Cottage | 1,660 | 161,000, 81,000, 35,000, 5,000 | 101,000 | 5,000 | 12 MiB |

The plan had estimated 400,000 triangles and 25 MB for the tower from the field wall's rates, within a factor of 2. It has more stones than guessed, 5,600 for 5,000, and Levels 1 to 3 together take as much memory as Level 0. Near by the detail is wanted, and only the nearest panels draw it, so the budgets stay as they were.

**In memory the whole time:** a generated mesh is uploaded with all its levels and stays until the game disposes it, at Low too and with nobody near. Only cooked meshes are streamed. Twenty cottages would hold 240 MiB, about half of it Level 0. A game can leave the finest levels out: `Renderer.CreateMesh` takes the `finestLevel` to upload. Without Level 0 about half the memory is saved and Level 1 draws in its place; where the coarser levels take over and which of them cast shadows stays the same. The sample sets it per Quality (`QualityLevel.BuildingLevel`): Low leaves Level 0 of buildings out (maintainer, 2026-12-29), High and Ultra keep it. The field wall keeps it at Low too: from 2 m its stones would get visibly sharper corners. A village needs Level 0 streamed by distance ([#552](https://github.com/ShyRed/CaelithasEngine/issues/552)).

**Shared with the wall:** `Coursing` fills any face with stones and asks what stands; `StoneRock` fits a rock into any place. The wall's own look is unchanged by this. It takes over the thinner stones and the lichen later, as one new look.

**Slots and colour word:** 0 stone, 1 lime or dark inside, 2 sod (`StoneBuildingSlots`). R moss, G hollows, B the stone's own tint, A lichen.

**What a Recipe can't ask for yet:** walls meet at right angles only, so an L is possible and a round tower is not. Two walls are equally high where they meet, so a gable can't rise above the eaves as a parapet. An opening keeps a wall's thickness from the corners. A corner is a record of its own and every optional part writes its own letter into the key, so other angles and round walls can join without changing the key of a Recipe of today.

**What a later house adds:** a roof and its timber, wooden floors and stairs, door and window frames, plaster, a chimney above the roof, rooms, and streaming of Level 0 for a village.

## Costs

**The field wall.** One run each on 2026-12-28, the home's wall, about 72 m long, against the same views without it, GPU p50 of a Frame:

| View | High, RTX 5090, 1080p | Low, AMD integrated GPU (RDNA 2), 720p from 50%, two launches each |
| --- | --- | --- |
| From the start, 18 m away | +0.10 ms on 2.83 | -0.13 ms on 18.80 |
| 2 m away | +0.04 ms on 1.93 | +0.24 ms on 26.60 |
| At the gap | +0.17 ms on 2.94 | -0.17 ms on 20.17 |

At Low two launches of one build differ by up to 0.3 ms, so only the view from 2 m may show a cost; the RTX 5090's times spread about as much as these differences. A stretch of 4 m holds about 2 MB of vertices and indices in its four levels, 100 m about 50 MB, most of it Level 0; a village's walls would want that streamed. Making 20 m takes one worker 0.23 s (`Wall.Generate20m`, the RTX 5090's machine).

While the wall appears no Frame is slower than the slowest without it: over the first 25 s of play at High on the RTX 5090 the main thread's worst is 17 to 18 ms against 16 to 18 ms, two launches each, but 12 and 13 Frames take over 8 ms where 9 and 8 did.

**The ruined tower.** Three launches each on 2026-12-29 at Low on an AMD integrated GPU (RDNA 2), 720p from 50%, all at one speed of the GPU, against main with the field wall alone, GPU p50 of a Frame:

| View | Main | All levels | Without Level 0, as the sample draws it |
| --- | --- | --- | --- |
| From the start, 76 m away | 18.85 ms | +0.27 ms | +0.27 ms |
| 10 m away | 18.94 ms | +0.20 ms | +0.14 ms |
| 2 m away | 18.91 ms | +0.37 ms | -0.05 ms |

Launches of one build differ by up to 0.15 ms. Close up the tower hides grass and water, which pays for most of it. Its cost at High and Ultra is not measured.

## In the sample

`HomeWall` pins where the wall runs, seen from the morning's start. A search found the place, on gentle ground clear of trees, shrubs and rocks at the Scatter's full density, and `HomeWallTests` holds it to that. So no placement moves, and a new home gets a new place by the same rules.

`HomeTower` pins a ruined watchtower beyond the wall by the same rules: 76 m from the start, 11 m high at its highest corner, on ground that falls less than 27% from side to side. The maintainer chose the place from three on 2026-12-28. From the start one sees its outline, a window and the broken edge over the wall. The corner towards the start's right has come down, one walks in over its rubble or through the door, and in the lee of the high corner is a place for a campfire (`--light fire:tower`), which shows through the door. The fire is an Effect, `EffectRecipes.Campfire` at `HomeTowerPlace.Fire`; three tenths of the wind reach it there ([effects.md](effects.md)). It lies on six logs ([wood.md](wood.md)). Behind it, before the back wall, a bench is a plank on two logs (`HomeBench`), and a clay jug stands beside it ([vessels.md](vessels.md)). No grass grows under the walls, about the fire, at the jug or under the bench.

Both share one stone and one lime (`HomeStructures`). They stand in a game started plainly, or with `--structures`. So does the banner on the tower's mast ([banners.md](banners.md)): `--banner 0`, `1` or `2` hangs another pattern, `--banner off` takes it down. A run started with other flags goes without, so stills and measurements from before them still compare.

## Limits

- No roof and no timber; see [above](#stone-buildings).
- Trees and rocks don't keep off a structure; its place has to be clear, and tests hold the sample's two to that. A village will need the Scatter to keep out.
- The far end of the wall has no Impostor: Level 3 is the last.
- Sod on a broken wall top ends in straight edges, which shows from above.
- At Low, close up, stones are flat with sharp corners. Levels switch by a panel's size on screen, so a small rest of a wall takes Level 3, square blocks, sooner than the whole panels beside it.
