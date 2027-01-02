# Generated bodies: design docs

How the ground, water and climate of a planet or moon are made from a Recipe, and how a game asks for one. Start with [planet-runtime.md](planet-runtime.md) for the principle, then [planet-bake.md](planet-bake.md) for the order of stages. Part of the [docs index](../README.md); a new doc of this area gets its row here.

| Doc | Covers |
| --- | --- |
| [planet-bake.md](planet-bake.md) | The Bake of each Orbital Body: how Stamps work, the Body Map, order of stages, River Network, Biomes and Surface Classes, timing and tiers |
| [exact-ground.md](exact-ground.md) | The ground a generated body is stood on: how a Bake Region is solved and mixed, failures, what is drawn meanwhile, order on the pool, memory |
| [coarse-ground.md](coarse-ground.md) | The ground of a generated body before its fine ground: map plus noise by steepness, for looking only, limits |
| [planet-plates.md](planet-plates.md) | Plates: continents, ocean basins and belts from one break-up in closed form, its two stages and layers, the sea level, limits |
| [planet-drainage.md](planet-drainage.md) | Where water goes on a body: outlets, the flood over basins, lakes, the factors against the grid's eight directions, the erosion of the whole body and of a region |
| [lakes.md](lakes.md) | How full a body's lakes are: the balance of what comes and what the air takes, dry basins and their beds; shores and salt flats |
| [walkable-ice.md](walkable-ice.md) | Ice on sea, lakes and rivers that is ground to stand on: where, how thick, what it carries, how its edge goes down into the water |
| [river-banks.md](river-banks.md) | How a river swells and narrows, why it is shallow where it is wide, which rivers split around islands, and what a game sets (`Rivers`) |
| [river-network.md](river-network.md) | Rivers as curves: water, width, depth, level and bends, the smallest river; `RiverField` (designed) |
| [The water of a body's rivers](river-water.md) | Why no river goes on with less water than came: where small rivers join large ones, inside a region and from one to the next, with what is left and how it is counted |
| [Rivers from far above](river-lines.md) | How a far Node is told of its rivers, so that they are whole lines from space: which ones, how straight, and where side rivers and arms end |
| [planet-runtime.md](planet-runtime.md) | Generating any body while the game runs: the principle, what a player waits for, tiers, many bodies, body types, the Seed corpus |
| [body-recipes.md](body-recipes.md) | Bodies made to order: `BodyRecipe` parameters, starting points, checks, adding, replacing and removing bodies during play, how they are drawn, `BodyScreen` |
| [body-screen.md](body-screen.md) | `BodyScreen`: picking a planet, changing it by rows, having it made and going there |
| [body-surface-classes.md](body-surface-classes.md) | Surface Classes of a body: one table in the Recipe, the first row that fits; the default rows, a developer's own, keys and saved Recipes |
| [ground-patches.md](ground-patches.md) | One ground on another in patches: snow on ice, sand on rock; its share, width and edge, and what it looks like from afar |
| [body-landforms.md](body-landforms.md) | Landforms as optional building blocks: rules, kinds and their order; volcanoes and old ranges built |
| [body-ranges.md](body-ranges.md) | Old worn ranges, and young ones with walls, crests and ribs |
| [body-craters.md](body-craters.md) | Craters of a body by the age of its ground: what a game sets, how they are placed and worn, bounds, error and cost |
| [lookouts.md](lookouts.md) | Lookouts: places worth looking from, found on any generated body by a game's own wishes, on the map first and then on exact ground |
| [body-scatter.md](body-scatter.md) | What lies and grows on a body: `BodyLook.Scatter`, stones by `StoneRecipe`, scree below steeper ground |
| [climate-and-weather.md](climate-and-weather.md) | Climate from star flux, tilt and spin: temperature, seasons, prevailing wind and rain, built; the decisions on weather at a glance |
| [weather.md](weather.md) | Weather Systems, Weather Kinds, wind, the Gameplay weather fields, overrides, lightning and forecasts: the core is built |
| [wind.md](wind.md) | The wind at a spot: gusts that every reader shares, height, roughness, slopes, the two clocks of a gust |
| [gust-map.md](gust-map.md) | The gusts round each camera on the GPU: a map that the processor fills once and that only scrolls |
