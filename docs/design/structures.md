# Structures

Status: the dry stone wall is built (B1); ruins and houses are not · Packages: `CaelithasEngine.Procedural` (`Structures/`), the sample's `HomeWall` and `FieldWall` · Research: [structure-generators.md](../research/structure-generators.md) · Plan: [m4-bodies-in-motion.md](../plans/m4-bodies-in-motion.md)

A structure is something somebody built, made by a Generator from a Recipe like a tree or a rock. The first is a dry stone field wall.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | Stone by stone, from one layout for the whole structure | The joints and the uneven courses are what one believes; every Detail Level and the far look come from the same stones |
| Stones | The rock Generator's, unchanged: 28 flat ones and 12 for the cope, scaled to the place each fits best | Tried against stones carved from Voronoi cells: those look like crazy paving and take six times the triangles |
| Ground | The Recipe carries the ground's heights along the line; no ground is changed | The Generator stays pure, and exact ground is never moved by what stands on it |
| Pieces | A Mesh Bundle for each stretch of at most 4 m | Stretches pick their own Detail Level; the renderer needs nothing new |
| Colliders | A box about every metre, from the line and the sizes alone | Gameplay Output must not depend on which stones were picked |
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

## Costs

One run each on 2026-12-28, the home's wall, about 72 m long, against the same views without it, GPU p50 of a Frame:

| View | High, RTX 5090, 1080p | Low, AMD integrated GPU (RDNA 2), 720p from 50%, two launches each |
| --- | --- | --- |
| From the start, 18 m away | +0.10 ms on 2.83 | -0.13 ms on 18.80 |
| 2 m away | +0.04 ms on 1.93 | +0.24 ms on 26.60 |
| At the gap | +0.17 ms on 2.94 | -0.17 ms on 20.17 |

At Low two launches of one build differ by up to 0.3 ms, so only the view from 2 m may show a cost; the RTX 5090's times spread about as much as these differences. A stretch of 4 m holds about 2 MB of vertices and indices in its four levels, 100 m about 50 MB, most of it Level 0; a village's walls would want that streamed. Making 20 m takes one worker 0.23 s (`Wall.Generate20m`, the RTX 5090's machine).

While the wall appears no Frame is slower than the slowest without it: over the first 25 s of play at High on the RTX 5090 the main thread's worst is 17 to 18 ms against 16 to 18 ms, two launches each, but 12 and 13 Frames take over 8 ms where 9 and 8 did.

## In the sample

`HomeWall` pins where the wall runs, seen from the morning's start. A search found the place, on gentle ground clear of trees, shrubs and rocks at the Scatter's full density, and `HomeWallTests` holds it to that. So no placement moves, and a new home gets a new place by the same rules.

It stands in a game started plainly, or with `--wall`. A run started with other flags goes without, so stills and measurements from before it still compare.

## Limits

- No mortar, no openings, no roof: those come with the ruin (B7).
- Trees and rocks don't keep off a structure; its place has to be clear. The Scatter gets a keep-out with the ruin.
- The far end of the wall has no Impostor: Level 3 is the last.
