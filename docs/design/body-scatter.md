# What lies and grows on a body

Status: placing on a body's exact ground, `ScatterBelow`, `StoneRecipe` and `BodyLook.Scatter` built (W5h) · Packages: `CaelithasEngine.Procedural` (`Scatter/`, `Rocks/StoneRecipe`), `CaelithasEngine.Rendering` (`Bodies/BodyScatter`, `StoneScatter`) · Extends [procedural-content.md](procedural-content.md#scatter)

A game lists what lies and grows on a generated body: `BodyLook.Scatter`, empty unless set. `BodyDrawing` places it around the first View. Stones are its first source; plants by Surface Class (W7b, W7d) come through the same list.

## Decisions

- **A look, not a part of the body.** Scatter changes no ground, so it isn't in `BodyRecipe` and has no row in `BodyScreen`. A body without any pays nothing.
- **On exact ground alone.** A Node waits until all the ground it reads is exact (`SurfaceScatter.StateOf`), so nothing hangs or sinks when finer ground comes. What can't be made isn't waited for.
- **Only where it can be seen.** A View farther above all ground around than a Scatter reaches gets nothing placed, and what was placed goes. On a fast flight at most four Nodes a Scatter are being built, and one out of reach before its turn is skipped.
- **Every Quality has the same instances.** Which stone lies where follows from Seed and layers. A Quality sets how far they are shown (`BodyScatter.Reach`, and the share of the screen's height where one ends) and may leave out the small ones.
- **One list per body for now.** Density by Surface Class comes with W7b and W7d.

## Below steeper ground

`ScatterLayer.Below` keeps a layer to the foot of steep ground, for any layer: scree, debris of a ruin, damp-loving plants. The density holds where ground of at least `Steeper` degrees stands right above, and falls evenly to none at `Reach`, at most 200 m.

- **The same from both sides of an edge.** Each Node has a grid of 9 × 9 shares, worked out from the ground around that Node alone. A candidate asks the grid of the Node it lies in, whichever Node is being placed. So the reach may be longer than a Node, and the ground may belong to another Bake Region or cube face.
- **A Surface Class can ask the same** (`SurfaceClass.Below`), and the default table's `scree` does with the numbers of `StoneRecipe.Scree`, so gravel lies where its stones do.
- **Read every 5 to 8 m:** a cliff narrower than that may be missed.
- **Unset, it writes nothing into the Recipe's key,** as do `MinSlope` and `Clumps`: no placement or key from before them moves.
- **Not on GPU layers,** as their shader reads one Node's ground.

**River beds** are to be the next such rule, once small rivers are in the ground.

## Leaning with the ground

`ScatterLayer.Lean` says how far each variant of a CPU layer leans: 0, the default, upright, 1 square to its own triangle, between them part of the way.

- **Worked out once,** where the triangle is at hand for the sink, and kept beside the instances: 4 B for each of a leaning layer. Taken again from the ground by whoever draws or collides, the two could drift apart. Layers that stand upright pay nothing.
- **`ScatterChunk.TurnOf` gives drawing and colliders the same whole turn.** No shader knows of it: the GPU's record holds a whole rotation anyway.
- **It sinks along its own axis,** and a footprint counts only the slope that is left.
- **Limits:** later layers keep clear of the instance's point, not its outline, and the grass's bare spot stays round. An Impostor has no view from below its own horizon.

## Stones

`StoneRecipe` says which kinds, how large, how much of the ground they cover and where: slope, clumps, below steeper ground. A body can have several.

- **Sizes as measured.** Stones of diameter D and larger cover `k · exp(−q · D)` of the ground, with `q = 1.79 + 0.152 / k` and k the cover of all of them: measured at the Viking landers and on stony ground on Earth ([Golombek and Rapp 1997](https://doi.org/10.1029/96JE03319), as [Golombek et al. 2012](http://www.marsjournal.org/contents/2012/0001/files/golombek_mars_2012_0001.pdf) give it). So a game sets the cover, and the few large and many small follow. `Falloff` sets q by hand.
- **A layer for each halving of the size,** its spacing and `ScatterLayer.PerSquareMetre` worked out from the cover. `Density` can't say it: it is a share of the most candidates there can be, which depends on the spacing.
- **Scree lies at 32 to 38°** ([Evans and Hungr 1993](https://doi.org/10.1139/t93-054)), so `StoneRecipe.Scree` lies from 12° to 42°, below ground of 40° and more. More level ground has none, as looking uphill from all of it would cost too much for the gravel under it. `Rockfall` goes on past that. On photographs of it blocks of 0.2 to 0.6 m close the ground, so it covers all of it at the foot. `Rockfall` adds the few large blocks that roll out farther, as real scree is sorted.
- **Slabs lie along the ground,** boulders stand as they are: `StoneKind.Lean`, 1 for the slabs of `StonyDesert` and `Scree` and 0 unless set.
- **Colour is the game's to give,** best the ground's own rock.

| Starting Recipe | Where | Used by the sample |
| --- | --- | --- |
| `StonyDesert` | everywhere up to 45°, in clumps | on warm deserts |
| `Scree` | within 30 m below steep ground, close together | not yet: green worlds are to have it |
| `Rockfall` | within 110 m below steep ground, few and large | with `Scree` |

**Large stones will carry gameplay.** From 0.7 m across one can climb them and hide behind them, so they are to get colliders. They have none yet. Placement is ready for it: they come from CPU Scatter, and no Quality leaves out one that large, only shows it less far.

## Not done

- Colliders, and stones that can be picked up or moved.
- An apron of debris: scree lies on the ground as it is, and doesn't heap it up.
- A texture on stones: they are shaded by vertex colours. A field wall's stones have one, by texture coordinates projected on their sides and stored with their vertices; scattered ones can take the same way.

## Ground that Nodes share

Each Node is placed from the Surface Chunks of itself and the eight around it. Alone every Node builds its nine, so a forest builds each chunk about eight times over: in the sample 22,700 builds for 2,800 chunks, 98 % of what placing it cost. `SharedGround` keeps them for the Nodes around. Whoever places many Nodes gives one to each `ScatterGround`: `BodyScatterPlacer` does for all Scatters of a body, and the sample's `ForestStreamer` for its forest.

- **The same to the bit,** as a chunk is what its Surface and its Node make it. A chunk that was built is only read from then on.
- **Memory:** the owner sets the most chunks, 145 KB each. A disc of Nodes placed from the middle out builds none twice with about 17 for each Node of its radius, by a replay of the sample's order: 470 at High's 2,000 m. Chunks that all nine have asked for go first, then those nobody asked for the longest. The owner sets it lower at rest, when a walk needs few, and up again when many Nodes wait.
- **Waiting:** a thread builds one chunk at a time and waits for none meanwhile, so whoever waits for a chunk waits for that one build, and never in a circle. It first takes all that nobody is at.
