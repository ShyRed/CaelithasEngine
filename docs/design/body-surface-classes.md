# Surface Classes of a body

Status: the table, its Bake stage and `ISurface.SampleClass` are built (W7a), and the classes of a whole Node (W7b's first part); what reads them comes with the rest of W7b to W7d and M4 · Packages: `CaelithasEngine.Universe` (`SurfaceClass`, `ISurface.SampleClass`), `CaelithasEngine.Procedural` (`SurfaceClasses`, `BodyRecipe.SurfaceClasses`)

What covers the ground at a place: a **Biome** where there is life, otherwise ice, lava or regolith. Sources of all borders, and how Earth's places come out: [surface-classes.md](../research/surface-classes.md).

## One table, the first row that fits

- **A row is a name and ranges** on what is known of a place: mean, coldest and warmest temperature, rain, wetness, snow, height, pressure, how young the ground is, how steep, how far above a river, whether it is a steep volcano's flank, and the liquid on it. The first row that fits wins.
- **One pure function for every tier.** The coarse map asks it at its cells, and ground at any point with that point's own height, so a class there needs no map of its own, and no Bake Region stores one.
- **It is Gameplay Output:** the restricted arithmetic only, with a golden hash, as creatures and walls will ask it as well as the look.
- **No filter and no noise.** A cell without a like neighbour stays, as smoothing would break the one function. How borders look is W7c's.

**`SurfaceClasses.Default`,** in this order: sea, lake, rock (35° and steeper), ice, lava, old lava, ash (a steep volcano's flank), river bed (under a river's water), river bank (up to 3 m above it), regolith (no air), polar desert, tundra, hot and cold desert, savanna, tropical seasonal forest, tropical rain forest, boreal forest, steppe, woodland, temperate rain forest, and temperate forest for all the rest.

- **Rock goes before ice, and ice before lava:** a steep face holds neither soil nor enough snow, and glaciers lie on volcanoes that still grow.
- **A hollow is a lake only where rain falls.** The routing finds them on dry worlds too, where they are half of the land.
- **The sea keeps its class when it is frozen.** Sea ice joins with its reader (W6c).

## At a point

`ISurface.SampleClass(direction)` gives the row itself, or null where there is none. Exact, drawn and coarse ground answer it, any thread may ask, and it allocates nothing. It costs a few reads of the coarse map on top of a sample of the ground and one of its liquid.

- **Only ground knows how steep a place is, how far above a river, and where a steep volcano's flank ends.** A row that asks for what isn't known is passed over, so the coarse map, whose cells are 40 km wide, never picks rock, a river bank or ash.
- **Climate is read smoothly between the map's cells,** so classes change along lines. About four places in five have the class of the map's cell; the others lie at a border, or higher or lower than their cell.
- **A lake covers what lies below its level within its own coarse cells,** as for the rivers. Until W5g no water stands there, so `SampleLiquid` has none.
- **Ground for looking only answers too,** for the look. Decisions ask exact ground.

## For a whole Node

The look needs a class for each of a Node's 65 × 65 points. `SurfaceChunk.BuildClasses` works them out after the Node is built, two bytes a point; a Surface without a table has none. Nothing calls it yet but tests: the terrain does from W7b's next part on.

- **A point holds up to two classes and how much of the second,** 6, 6 and 4 bits. Where a row begins at a slope, the two blend over 5° to both sides. With one class a point, rock on a steep wall seen from far would break into teeth, as the slope between far points crosses the limit back and forth. `SampleClass` keeps its one answer: who asks for a name wants one.
- **Where points lie over 60 m apart** the slope is read over the neighbours too, for the same reason.
- **The Climate is read at 81 points and blended,** as it changes over tens of kilometres; a Node so large that it doesn't fit reads it everywhere. Height, slope and liquid are the Node's own.
- **So a border may lie a little beside `SampleClass`'s.** A test holds the two together.

## A developer's own

Nothing in the table is final. `SurfaceClasses.Lifeless` has rain and ice and nothing that grows; `[new SurfaceClass("salt")]` is one kind everywhere; `Default.Before("tundra", row)` adds one; up to 63 rows, as one number stands for no class. There is no switch for life beside it: a table says it all.

**`SurfaceClasses.None`** means no layer and no class. Whatever asks for one gets "none" and falls back to what it did before there were any, as on a Surface without a Bake. A map whose layers can't be read, as a game's own stage may leave them, gives its places no class either: the ground is made all the same, and the log says why.

## Keys, and what a saved Recipe means

- **The table changes no other key.** The stage is the Bake's last, and nothing in the Bake reads its layer. Another table remakes it alone, in milliseconds, and solves no Bake Region again: a region's key hangs on the drainage stage, the last one it reads.
- **A Recipe writes its table only where it isn't the default one,** so a Recipe from before there were classes, or a file without the field, keeps its bytes and gets the default table.
- **So a saved Recipe without a table means "the default of this version of the engine".** When a later version changes that table, a place in a saved game can change its class. That is a change of a Generator's output like any other: the stage's `Version` rises, the golden hash moves with it, and the commit is marked as breaking. Heights, rivers and all other layers stay.
- **A game whose classes must never move stores the rows with its save** and gives them back in the Recipe. They are then a table like any other, whatever a later default says.

## What it costs

2 ms of a coarse map's Bake on 4 threads and 0.4 MB a body.

## Not in the table

- **Which rock shows.** What covers the ground and what stone lies under it are two questions: a class says that rock shows, a layer of its own would say which. It belongs to whoever draws it (W5h).
- **What a row leads to.** Ground layers, density of plants, friction and footsteps join the row with their readers (W7b, W7d, M4).
