# Exact ground, region by region

Status: built headless (W2d); drawing it comes next (W2e) · Packages: `CaelithasEngine.Procedural` (`BodyRegions`, `BodyGround`), `CaelithasEngine.Universe` (`IExactGround`, `GroundAhead`) · Extends [planet-runtime.md](planet-runtime.md) and [coarse-ground.md](coarse-ground.md)

Exact ground is what a generated body may be stood on, built on and saved with. It is made a Bake Region at a time from the coarse map, where somebody needs it ([ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)).

- **One object for all bodies.** A game makes one `BodyRegions` beside its `BodyBakes`. Each body's `BodyGround` is told every Tick which Nodes are needed and how much (`Want`), and says of each Node whether it is `Missing`, `Exact` or `Failed`. Any thread may read; one thread asks.
- **Others see `IExactGround`,** which lives in Universe. So Physics can ask for ground without knowing Procedural.
- **A Node is exact or it isn't.** It is exact when every solve that shares in it is done, and its bits never change after that. A Node larger than a region is never exact. Asked for ground it doesn't have, a Surface throws.

## How a region is made

1. **A solve** runs the region's stages one after another, over the region and its margin. It reads the coarse map and nothing of its neighbours. Until erosion (W5c) the only stage, `region-height`, is the coarse ground itself: the map with the two broadest octaves of its noise, which the fine cells can hold.
2. **The region is mixed** from its own solve and its neighbours' by fixed weights.
3. **Its Surface adds the rest of the same noise,** at the coarse map's strength. So hills smaller than about 20 km on an Earth-size body are the same hills on coarse and exact ground, and stay where they are when one replaces the other.

**Level Error.** One table for the whole body, worked out from the coarse map alone, so no region has to be looked at first and neighbours choose their Nodes alike. **A stage that moves heights must say by how much at most** within 8 fine cells, and be held to it; the table then adds that. Erosion is the first.

**What everybody must agree on.** Each stage has a version. `BodyRegions.Version` covers what no stage holds: the noise added live, how regions are cut and how they are mixed. A server and its clients need the same, and saved places depend on it.

## Never a hole

A solve that fails must not leave somebody waiting for ever, and must not make two machines disagree.

- **A later stage fails or gives a height that isn't finite:** that whole solve is `region-height`'s plain ground, and the log says so whenever that solve is made. Read back from the cache, it is silent.
- **That is the same on every machine only if the failure is.** A stage may read nothing but its inputs, so it fails for the same regions everywhere, and a stage that fails on one machine alone is a fault to fix, as a wrong height would be. Running out of memory is not such a failure: it is never answered with plain ground, only with `Failed`, until the game forgets that ground and asks anew.
- **`region-height` itself fails:** the Nodes that need that solve are `Failed`, and the log says why. Nobody waits for them; the others are not touched. The same holds when a coarse map can't be laid out or solves can't be mixed.

## Asking in time

`GroundAhead` is somebody who needs ground: a player, a Zone that simulates, or a landing place once it is chosen, which stands still. It turns a position and a velocity into the Nodes to ask for.

- **First the near reach,** 2 km around them [A], in small Nodes, so that a border farther off asks for nothing urgent. A landing in the middle of a region needs one solve, near an edge two, at a corner up to four. On a body of a few tens of kilometres the near reach itself spans several regions: at 20 km radius a landing needs some 20 solves, unless the game sets a smaller reach.
- **Then what comes:** all ground within the near reach and an eighth of a region's side, 16 fine rows, of the way they make in 20 s. On an Earth-size body that is 158 km, and twice that in low orbit. A region needs its neighbour's solve from 16 rows before the edge, so that solve is asked for some 330 to 420 km before the edge in a glider, over two hours, and 480 to 570 km before it in low orbit, 60 to 75 s [calc]. The way counts at most one region's side, so a fast ship doesn't ask for half the body.
- **The priority is the time until somebody's near reach could get there,** at their speed or at a walk, so several people's Nodes compare.
- **Placed means the near reach is exact** ([Readiness](progressive-content.md)). It comes late when solves are slow, never too early, and nothing in the game waits for it. `StateIn` tells `Failed` from not yet.
- **The game decides who asks.** Somebody far too high to land needs no exact ground; the terrain draws coarse ground there.

## Order, cache and memory

- **On the pool** a solve goes ahead of the bodies' Bakes, whatever priorities a game gives, and behind Surface Chunks. It runs on several threads, the first ahead of placements and the others behind ([threading.md](threading.md#runs-that-take-several-threads)). Reading the cache and mixing take milliseconds and go with the Surface Chunks.
- **Each solve has the priority of the most urgent Node that needs it,** so the ground under a landing comes before its neighbours' solves.
- **The Asset Cache keeps solves, not regions.** A region is always mixed, from fresh solves or from read ones, so there is one way to read it. An entry's key names the coarse map, the region, every stage with its version and parameters, and `BodyRegions.Version`.
- **What isn't asked for during 5 s is no longer made** [A]. So pacing over a border throws nothing away. During those seconds it comes after everything still named.
- **Solves go first.** They are held only while a wanted region still lacks one. Mixing a region again needs all its solves again, so a server without a cache makes some twice: give it one. Regions stay, up to 64 a body [A], and then the longest unwanted goes. A wanted one never does.

| Held [calc] | Now | With erosion's layers, 20 bytes a cell |
| --- | --- | --- |
| 9 regions, as around one player | 0.8 MB | 4 MB |
| 64 regions | 6 MB | 27 MB |
| One solve | 0.2 MB | 1 MB |

The sample's Tile Pool takes 221 MB beside it. A budget over all bodies is W2g's.
