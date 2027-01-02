# Surface Classes of a body

Status: the table, its Bake stage and `ISurface.SampleClass` are built (W7a), the classes of a whole Node, and the terrain draws them (W7b); what else reads them comes with W7c, W7d and M4 · Packages: `CaelithasEngine.Universe` (`SurfaceClass`, `ISurface.SampleClass`), `CaelithasEngine.Procedural` (`SurfaceClasses`, `BodyRecipe.SurfaceClasses`)

What covers the ground at a place: a **Biome** where there is life, otherwise ice, lava or regolith. Sources of all borders, and how Earth's places come out: [surface-classes.md](../research/surface-classes.md).

## One table, the first row that fits

- **A row is a name and ranges** on what is known of a place: mean, coldest and warmest temperature, rain, wetness, snow, height, pressure, how young the ground is, how steep, how far above a river and from its water, how far above the sea, whether the sea is near, whether it is a steep volcano's flank, the foot of steeper ground, a hollow or a ridge, [patches](ground-patches.md) of it, how far inside a [lake's bed](lakes.md#dry-beds), and the liquid on it. The first row that fits wins.
- **One pure function for every tier.** The coarse map asks it at its cells, and ground at any point with that point's own height, so a class there needs no map of its own, and no Bake Region stores one.
- **It is Gameplay Output:** the restricted arithmetic only, with a golden hash, as creatures and walls will ask it as well as the look.
- **Borders are ragged, by one noise** (`ClassEdges`, data of the table): each place counts as up to 1.5 K warmer and drier or colder and wetter than it is, so tongues of one class reach into the next, from 6 km wide down to some 20 m. What is finer than a Node's points blends the two, and so does a point next to a border: with one class at each point the border ran in steps along the grid, 1.2 m wide at a player's feet. The map's cells have none of it.

**`SurfaceClasses.Default`,** in this order: water ice (a frozen sea, lake or river, [for a body that asks](walkable-ice.md)), shallows (the sea down to 6 m), sea, lake, river bed (under a river's water), lava scree, volcano scree and scree (12° to 40°, within 30 m below ground of 40° and more, where no ice lasts), lava rock, volcano rock and rock (35° and steeper; scree and rock each in five kinds by climate), ice, snow, beach, dry shore, lava, old lava, ash (a steep volcano's flank), mud flat and salt flat (a dry basin's floor: mud at its edge, salt from a tenth of the way in), river bank (up to 3 m above it, and a fifth of its width from it), regolith (no air), polar desert, tundra, sand (hollows of dry land), hot and cold desert, savanna, tropical seasonal forest, tropical rain forest, boreal forest, steppe, woodland, temperate rain forest, and temperate forest for all the rest.

- **A river's bed goes before both,** as its banks can be steep too.
- **A river's bank goes by its width** (`SurfaceClass.FromWater`). By its height alone level ground was bare for 110 m to both sides of a brook of 13 m. A river leaves its mud inside its bends, so there a distance counts for a quarter and outside for four times as much: 0.2 widths beside a straight stretch, 0.8 inside a strong bend, 0.05 outside ([photographs](../research/river-shapes.md#photographs)). Above its spring it has none, though its level goes on there. Where a Node's points lie farther apart than the river is wide its bed and bank thin out, and from six widths on there are none, as its water is thinner than a pixel there.
- **Scree goes before rock,** as it lies at up to 38°, where the rock around it shows already.
- **Rock and its scree come in five kinds by climate:** `rock` where it is mild, `wet`, `ochre` (dry grass land), `dry` (desert) and `cold`, which also takes what no other does, such as a world without air. Real rock is grey, dark, ochre or brown by it ([measured](../research/rock-colours.md)); the one kind there was before was red-brown on every green world.
  - **By rain, not by wetness.** That changes with the warmth, so with the height, and drew a line like a contour across each high wall. One mountain keeps one rock. Only mild and cold rock, two greys close to each other, part at 0 °C.
  - **They fade into each other** (`SurfaceClass.Fades`): where the Climate alone decides between two rows that both fade, a point is of both by how near the border lies, over half of the edges' noise to both sides. A point holds two classes, so where three meet the third's part is taken off the other two: which two they are changes only where the second is gone, and no mix jumps. Two colours of one kind of ground with a ragged border looked like patches on a map. Off by default; `SampleClass` names one, by the place's own noise.
  - **`rock` and `scree` are the first of their five,** so a row put before either by its name goes before all five.
- **On a volcano rock and gravel are rows of their own,** `lava` where the ground is young and `volcano` on a steep one's flank, so that they can be drawn dark beside its ash. A body without volcanoes has none of the four, and every place there keeps the class it has without them.
- **Rock goes before ice, and ice before lava:** a steep face holds neither soil nor enough snow, and glaciers lie on volcanoes that still grow.
- **Sand lies in the hollows of dry land,** 0.4 m and more below the ground within 200 m, on slopes under 10°. On High Desert, where half of all ground slopes by less than 0.7°, that is about a fifth. A planet's own table can leave it out or ask for more: `new SurfaceClass("sand") { Wetness = (null, 0.5) }` before it is a sea of sand.
- **A hollow is a lake only where rain falls.** The routing finds them on dry worlds too, where they are half of the land.
- **On ground a lake is where its water stands,** not the whole hollow it could fill: that ends with the map's cells, some 40 km wide, and would show as straight edges. Until W5g there is none.
- **A dry basin's floor** (`SurfaceClass.LakeBed`) is salt or mud in any Climate, as it was left by water and not by rain. It goes before the river's bank, as that is as far up as 3 m over any water, and after lava and ash, which bury it. On the map a bed that lies above today's water is `salt flat`, no longer `lake`.
- **Snow is not ice:** ice lasts, as more falls than melts. Snow lies for most of the year where the mean is under 0 °C and at least half as much falls as could melt. By the mean alone Yakutsk's forest would be white; with it, peaks of the Alps are that thaw in summer ([numbers](../research/surface-classes.md#snow-and-why-not-by-the-mean-alone)).
- **A beach** ends where plants begin, up to 4.6 m above the sea, and 80 m from the water at most. On dry coasts bare ground goes on as `dry shore`, to 8 m and 150 m: **both assumed.**
- **The sea keeps its class when it is frozen,** unless its [lasting ice](walkable-ice.md) is ground.

## At a point

`ISurface.SampleClass(direction)` gives the row itself, or null where there is none. Exact, drawn and coarse ground answer it, any thread may ask, and it allocates nothing. It costs a few reads of the coarse map on top of a sample of the ground and one of its liquid.

- **Only ground knows how steep a place is, how far above a river, where a steep volcano's flank ends, and what stands above it.** A row that asks for what isn't known is passed over, so the coarse map, whose cells are 40 km wide, never picks scree, rock, a river bank or ash.
- **Climate is read smoothly between the map's cells,** so classes change along lines. About four places in five have the class of the map's cell; the others lie at a border, or higher or lower than their cell.
- **Ground for looking only answers too,** for the look. Decisions ask exact ground.

## Below steeper ground

`SurfaceClass.Below` keeps a row to the foot of steep ground, as `ScatterLayer.Below` does for what lies there. **Both ask one function** (`UphillGround`), so gravel and its stones lie in the same places: see [body-scatter.md](body-scatter.md#below-steeper-ground) for the rule.

- **All of the ground right below, evenly less down to none at the reach.** A Node's points blend by that share. `SampleClass` names the row up to half of the reach, where it is the stronger one.
- **Only asked where it could change the answer:** the table is asked with and without its rules first, and `scree` starts at 12°. So level ground pays next to nothing. Uphill, every fourth point is looked at first, and a tile of ground is read in full only where that comes within 15° of the slope asked for. Measured with `scree` alone, it added 0.1 ms to a Node's classes on an Earth-like planet, and up to 1.8 on a steep volcano's flank.
- **The same on both sides of a Bake Region's edge.** A region's ground is exact for a cell past each of its Nodes, some 10 km on an Earth-sized body, and a cell has the same bits in every region. On a body so small that a rule would read past that (a radius under some 90 km for a reach of 30 m), it holds nowhere. A game gives such a moon its gravel by `Slope`.
- **Seen from farther off** the rule reads ground at the points that are drawn, or it would read more the larger a Node is. A Node whose points lie as far apart as a rule reaches has no such ground.

## In hollows and on ridges

`SurfaceClass.Hollow` keeps a row to ground that lies so many metres lower than the mean of all ground within a reach, or higher where the number is less than 0: for what wind and water carry into hollows or blow off ridges, such as sand, snow, damp ground and moss, or bare stone.

| Topic | Decision | Why |
| --- | --- | --- |
| The mean | Of the ground in the middle of each cell of one grid on the body, whose cells are half to all of the reach wide. Worked out at the cells' corners and blended between (`HollowGround`) | The same from every Node and both sides of an edge. By a Node's own points sand would come and go as ground gets finer |
| Heights | Summed as whole numbers | Two faces of the cube add the same ground in another order, and fractions would differ in the last digit |
| Border | From half the depth to one and a half times it the two rows blend, over 35 m of ground at least, and the edges' noise moves that by up to 0.6 of the depth | On gentle ground that is some ten metres wide. With less noise the outlines were smooth and closed, like a cow's. Each point is also moved a little by chance, as the 16 steps of a share ran beside each other like the lines of a map |
| Points too far apart to show a hollow | Every place counts as one by its usual share, a fifth unless the row says otherwise. Over two levels in between, hollows grow in | A desert keeps its colour from afar, and near by it resolves into plain and sand. Without the levels in between, patches ended in a ring |
| Cost | Only blocks whose climate and slope fit the row ask, and a Node takes from its own points what heights it can. A table without such a row pays nothing | Most of a desert's Nodes do ask |

It is known where `Below` is: not on a body's map, nor on a body so small that it would read past a Bake Region's exact ground.

## For a whole Node

The look needs a class for each of a Node's 65 × 65 points. `SurfaceChunk.BuildClasses` works them out after the Node is built, two bytes a point; a Surface without a table has none. The terrain draws them ([terrain-classes.md](terrain-classes.md)).

- **A point holds up to two classes and how much of the second,** 6, 6 and 4 bits. Where a row begins at a slope, the two blend over 5° to both sides, and below steeper ground by the rule's share. Where three meet, the weakest is left out. With one class a point, rock on a steep wall seen from far would break into teeth, as the slope between far points crosses the limit back and forth. `SampleClass` keeps its one answer: who asks for a name wants one.
- **Where points lie over 60 m apart** the slope is read over the neighbours too, for the same reason.
- **The Climate is read at 81 points and blended,** as it changes over tens of kilometres; a Node so large that it doesn't fit reads it everywhere. Height, slope and liquid are the Node's own.
- **Block by block of 8 × 8 quads,** the table is asked first which rows could be the first to fit anywhere between the block's coldest and warmest, driest and wettest point, with the most the borders' noise could add. Most blocks have one row left, or a few that the ground alone decides, and pay for no noise. The answer is the same bit for bit. With the noise's waves worked out eight at a time (`EightNoises`), a Node's classes took 1.0 ms on ordinary land and 1.2 on mountains, against 2.7 at each point by itself and 0.5 and 0.7 with straight borders (one desktop core, alone). With everything added since, the walls in the sea below among it, they take 1.24 ms on ordinary land, 1.42 on mountains and 1.83 on Thousand Islands' steep ones; the Node itself takes 2.2.
- **Where every second point alone is drawn** (Low) each stands for a cliff right beside it too, from 45° on: else what grows on top hung down over its edge by half the way between two points, up to 51 m on Thousand Islands. No other planet of the sample has land as steep.
- **At the foot of a wall in the sea** a point under water is of what the wall is, where the next one drawn rises out of the sea at more than 30°. Else the sea floor's look climbed cliffs by half the way between two points: up to 30 m on Thousand Islands, where Low draws them 19 m apart. No other planet of the sample has coasts as steep.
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

- **What the rock is made of.** Its kinds go by climate alone. A planet of red or black stone is a look (`GroundByClass.WithRock`), and stone that changes from range to range would be a layer of its own.
- **What a row leads to.** Each reader keeps a table of its own by the rows' names: ground layers (`GroundByClass`), wind (`WeatherRecipe.Roughness`), friction ([`GroundFriction`](ground-friction.md)).
