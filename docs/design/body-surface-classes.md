# Surface Classes of a body

Status: the table, its Bake stage and its layer are built (W7a, part 1); `ISurface` answers with a class in part 2, and what reads it comes with W7b to W7d and M4 · Package: `CaelithasEngine.Procedural` (`SurfaceClasses`, `SurfaceClass`, `BodyRecipe.SurfaceClasses`)

What covers the ground at a place: a **Biome** where there is life, otherwise ice, lava or regolith. Sources of all borders, and how Earth's places come out: [surface-classes.md](../research/surface-classes.md).

## One table, the first row that fits

- **A row is a name and ranges** on what is known of a place: mean, coldest and warmest temperature, rain, wetness, snow, height, pressure, how young the ground is, and the liquid on it. The first row that fits wins.
- **One pure function for every tier.** The coarse map asks it at its cells. Exact ground will ask it at any point with that point's own height, so a class there needs no map of its own, and no Bake Region stores one.
- **It is Gameplay Output:** the restricted arithmetic only, with a golden hash, as creatures and walls will ask it as well as the look.
- **No filter and no noise.** A cell without a like neighbour stays, as smoothing would break the one function. How borders look is W7c's.

**`SurfaceClasses.Default`,** in this order: sea, lake, ice, lava, old lava, regolith (no air), polar desert, tundra, hot and cold desert, savanna, tropical seasonal forest, tropical rain forest, boreal forest, steppe, woodland, temperate rain forest, and temperate forest for all the rest.

- **Ice goes before lava:** glaciers lie on volcanoes that still grow.
- **A hollow is a lake only where rain falls.** The routing finds them on dry worlds too, where they are half of the land.
- **The sea keeps its class when it is frozen.** Sea ice joins with its reader (W6c).

## A developer's own

Nothing in the table is final. `SurfaceClasses.Lifeless` has rain and ice and nothing that grows; `[new SurfaceClass("salt")]` is one kind everywhere; `Default.Before("tundra", row)` adds one; up to 64 rows. There is no switch for life beside it: a table says it all.

**`SurfaceClasses.None`** means no layer and no class. Whatever asks for one gets "none" and falls back to what it did before there were any, as on a Surface without a Bake.

## Keys, and what a saved Recipe means

- **The table changes no other key.** The stage is the Bake's last, and nothing in the Bake reads its layer. Another table remakes it alone, in milliseconds, and solves no Bake Region again: a region's key hangs on the drainage stage, the last one it reads.
- **A Recipe writes its table only where it isn't the default one,** so a Recipe from before there were classes, or a file without the field, keeps its bytes and gets the default table.
- **So a saved Recipe without a table means "the default of this version of the engine".** When a later version changes that table, a place in a saved game can change its class. That is a change of a Generator's output like any other: the stage's `Version` rises, the golden hash moves with it, and the commit is marked as breaking. Heights, rivers and all other layers stay.
- **A game whose classes must never move stores the rows with its save** and gives them back in the Recipe. They are then a table like any other, whatever a later default says.

## What it costs, and a known limit

2 ms of a coarse map's Bake on 4 threads and 0.4 MB a body. **Known limit:** near the cube's corners classes change a little more often over a face's edge than beside it, as the rain has a faint seam there. It isn't seen on maps ([numbers](../research/surface-classes.md#3-our-own-bodies)).

## Not in the table

- **Which rock shows.** What covers the ground and what stone lies under it are two questions: a class says that rock shows, a layer of its own would say which. It belongs to whoever draws it (W5h).
- **What a row leads to.** Ground layers, density of plants, friction and footsteps join the row with their readers (W7b, W7d, M4).
