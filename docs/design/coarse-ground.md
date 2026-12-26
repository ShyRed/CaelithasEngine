# Ground from a coarse map

Status: built (W2c) · Package: `CaelithasEngine.Procedural` (`CoarseSurface`) · Extends [terrain.md](terrain.md) and [planet-bake.md](planet-bake.md)

`CoarseSurface` is the ground of a generated body before its fine ground exists: one from the shape tier, then one from the coarse map. Research: [coarse-ground.md](../research/coarse-ground.md).

- **Height** is `map + strength · noise`: the map gives the large form, noise from two map cells down to about 150 m the rest: each octave 0.7 of the one before down to about 5 km, then 0.5. The strength follows the map's steepness, cell by cell, so mountains are rough and plains gentle.
- **Octaves have the same number at every map size,** so hills finer than both maps' cells stay in place when a finer map takes over. The bodies' [exact ground](exact-ground.md) goes on with the same octaves.
- **What a Recipe asks for holds:** an `OceanShare` of 1 has no land, one of 0 no liquid, also when the orbit gives it, and heights stay under half the radius.
- **It is for looking only** (`ISurface.IsForLookingOnly`): finer ground will take its place, so nothing may stand on it, be placed on it, collide with it or be saved with its height. Placing refuses it in `ScatterGround.Build`, the one way placement reads ground. Saving and collision don't exist yet and must ask the same. Every Surface has to answer, without a default, so that one that wraps another can't lose the answer. It is Visual Output for the same reason, though it holds heights ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)); its arithmetic (`MapGround`) is exact all the same, as exact ground uses it.
- **Limits:** one Level Error for the whole body, set by its steepest place. All ground below 0 is sea until lakes have levels of their own, so inland the noise is held to 0.7 m for each metre a cell stands above the sea. Beside the sea it isn't, as coasts would lose their inlets: there a lagoon can lie a cell inland.
