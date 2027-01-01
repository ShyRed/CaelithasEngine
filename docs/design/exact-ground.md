# Exact ground, region by region

Status: built (W2d, W2e) · Packages: `CaelithasEngine.Procedural` (`BodyRegions`, `BodyGround`), `CaelithasEngine.Universe` (`IExactGround`, `GroundAhead`, `IGroundStep`) · Extends [planet-runtime.md](planet-runtime.md) and [coarse-ground.md](coarse-ground.md)

Exact ground is what a generated body may be stood on, built on and saved with. It is made a Bake Region at a time from the coarse map, where somebody needs it ([ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)).

- **One object for all bodies.** A game makes one `BodyRegions` beside its `BodyBakes`. Each body's `BodyGround` is told every Tick which Nodes are needed and how much (`Want`), and says of each Node whether it is `Missing`, `Exact` or `Failed`. Any thread may read; one thread asks.
- **Others see `IExactGround`,** which lives in Universe. So Physics can ask for ground without knowing Procedural.
- **A Node is exact or it isn't.** It is exact when every solve that shares in it is done, and its bits never change after that. A Node larger than a region is never exact. Asked for ground it doesn't have, a Surface throws.

## How a region is made

1. **A solve** runs the region's stages one after another, over the region and its margin. It reads the coarse map and nothing of its neighbours. The first stage, `region-height`, is coarse ground itself on the finer cells; the second is [erosion](planet-drainage.md#erosion-of-a-region). What all solves of a body share, its held waters above all, is worked out once, before the first of them. **What the solve keeps is its change:** the last stage's height less the first's.
2. **The changes are mixed** from the region's own solve and its neighbours' by fixed weights.
3. **Exact ground is coarse ground with the mixed change in it.** Its small hills, the rivers' beds and their water are worked out live from the smooth ground, the change and the body's rivers ([`RiverField`](river-network.md#riverfield)). So where the stages change nothing it is coarse ground to the bit, asks for no more Nodes, and its hills stay where they are. A body without rain, or with `Valleys` at 0, keeps hills of noise and the change on top.
4. **It waits for its rivers.** Where the large ones end takes 0.2 to 0.4 s once a body, in pieces beside the first solves. The small ones and dry valleys near a Node follow from the solves up to 26 cells around it ([rules](river-network.md#a-regions-rivers)). Ground given out before would move.

**Why the change and not the height** (since `BodyRegions.Version` 2; before, a region held heights). A solve that isn't there counts as no change, and so the ground can be drawn while it is made ([below](#what-is-drawn-meanwhile)). Three things follow for later stages:

- Slopes, hollows and shores are measured on the Surface, not on a solve's cells: where a stage flattens the ground, coarse hills less their spline leave about 9% of the two broadest octaves [calc].
- The level of a river lies over the sum, so it can't be put into the change: `RiverField` gives it with the height. So is a lake's ([lakes.md](lakes.md#lakes-in-the-ground)).
- A stage says how far it moves heights at most (`ChangeLimit`): at all, and between cells up to four apart. A solve that goes beyond counts as failed.

**Level Error.** One table for the whole body, from the coarse map, the stages' limits and what hills and valleys are off by at most, so no region has to be looked at first and neighbours choose their Nodes alike. That last part is found by a search and not proven (`ValleyLimits`), and so are the `Bounds` of small Nodes: from the height of a Node's middle outwards. It goes by the hills' height, so on a body whose highest hills stay under 320 m (`Relief` up to about 0.05) a river's own bed and banks count as well, in `NodeError` and `Bounds`: there flat, rainy land asks for about as many Nodes as Earth's. All others keep theirs.

**What everybody must agree on.** Each stage has a version. `BodyRegions.Version` covers what no stage holds: the noise added live, how regions are cut and how they are mixed. A server and its clients need the same, and saved places depend on it.

## Never a hole

A solve that fails must not leave somebody waiting for ever, and must not make two machines disagree.

- **A later stage fails or gives a height that isn't finite:** that whole solve is `region-height`'s plain ground, and the log says so whenever that solve is made. Read back from the cache, it is silent.
- **That is the same on every machine only if the failure is.** A stage may read nothing but its inputs, so it fails for the same regions everywhere, and a stage that fails on one machine alone is a fault to fix, as a wrong height would be. Running out of memory is not such a failure: it is never answered with plain ground, only with `Failed`, until the game forgets that ground and asks anew.
- **`region-height` itself fails:** the Nodes that need that solve are `Failed`, and the log says why. Nobody waits for them; the others are not touched. The same holds when a coarse map can't be laid out or solves can't be mixed. If only what erosion shares can't be made, the whole body's ground is plain, and the log says so once.

## Asking in time

`GroundAhead` is somebody who needs ground: a player, a Zone that simulates, or a landing place once it is chosen, which stands still. It turns a position and a velocity into the Nodes to ask for.

- **First the near reach,** 2 km around them [A], in small Nodes, so that a border farther off asks for nothing urgent. A landing in the middle of a region needs one solve, near an edge two, at a corner up to four. With rivers, "near" is 42 of a region's 128 rows, else 16. On a body of a few tens of kilometres the near reach itself spans several regions: at 20 km radius a landing needs some 20 solves, unless the game sets a smaller reach.
- **Then what comes:** all ground within the near reach and an eighth of a region's side, 16 fine rows, of the way they make in 20 s. On an Earth-size body that is 158 km, and twice that in low orbit. A region needs its neighbour's solve from 16 rows before the edge, 42 with rivers, so that solve is asked for some 330 to 420 km before the edge in a glider, over two hours, and 480 to 570 km before it in low orbit, 60 to 75 s; with rivers 250 km sooner [calc]. The way counts at most one region's side, so a fast ship doesn't ask for half the body.
- **The priority is the time until somebody's near reach could get there,** at their speed or at a walk, so several people's Nodes compare.
- **Placed means the near reach is exact** ([Readiness](progressive-content.md)). It comes late when solves are slow, never too early, and nothing in the game waits for it. `StateIn` tells `Failed` from not yet.
- **The game decides who asks.** Somebody far too high to land needs no exact ground; the terrain draws coarse ground there.

## What is drawn meanwhile

**Until the body's rivers are laid out coarse ground has hills of noise,** as nobody should wait for them. Then all of it goes over to the hills and valleys of water in one step, by the same fade. Such ground is never exact. A body that isn't drawn yet starts with the newest ground there is, without a fade.

Built headless (W2e, first part): `BodyRegions.IsDrawn`, `BodyGround.Drawn` and `TryStep`, and `IGroundStep` in Universe. The terrain follows the steps ([terrain-change.md](terrain-change.md)), by a fade.

- **The drawn ground is coarse ground with the changes of the solves there are.** It is made from a set of solves and nothing else. Every place's weights add up to one, the missing solves' too, so the ground is smooth everywhere: beside a missing neighbour a region's change runs out over the 32 rows in which the two would be mixed. No rim has to fade ([#388](https://github.com/ShyRed/CaelithasEngine/issues/388)).
- **It is for looking only,** and it is a mixture on purpose. That a Node is exact or it isn't holds for exact ground alone. It answers for Nodes larger than a region too, so they and their children don't differ.
- **It goes in steps.** A step leads from one set of solves to the next, with all that came in between. It says which Nodes may change and by how much. One weight for the whole terrain can take the old ground to the new one, and neighbours stay together at any weight.
- **What is final stays.** Once every solve a Node needs is in the drawn ground, no later step changes it, to the bit, as long as somebody wants it, and it is the exact ground (`BodyGround.IsDrawnExact`). So for ground **Placed** means that the exact ground is there, and **Visible** that a step with it has ended. **A server lets bodies stand and players land at Placed, a client at Visible.** The reason: Physics has exact ground at once, while the drawn one may still move by tens of metres. From Visible on both are the same, so nobody sinks in or floats, and no later change can lift somebody who stands there.
- **A region let go** takes its solve out in a step like any other. One that somebody wants never goes, and when it is wanted again before the terrain took that step, the step is dropped.

## Order, cache and memory

- **On the pool** a solve goes ahead of the bodies' Bakes, whatever priorities a game gives, and behind Surface Chunks. It runs on several threads, the first ahead of placements and the others behind ([threading.md](threading.md#runs-that-take-several-threads)). Reading the cache and mixing take milliseconds and go with the Surface Chunks.
- **Each solve has the priority of the most urgent Node that needs it,** so the ground under a landing comes before its neighbours' solves.
- **The Asset Cache keeps solves, not regions.** A region is always mixed, from fresh solves or from read ones, so there is one way to read it. An entry's key names the coarse map, the region, every stage with its version and parameters, and `BodyRegions.Version`.
- **What isn't asked for during 5 s is no longer made** [A]. So pacing over a border throws nothing away. During those seconds it comes after everything still named.
- **Solves go first.** They are held only while a wanted region still lacks one. Mixing a region again needs all its solves again, so a server without a cache makes some twice: give it one. Regions stay, up to 64 a body [A], and then the longest unwanted goes. A wanted one never does.
- **Where the ground is drawn,** the solves of all regions there are stay, 0.6 MB each. Drawing needs only their change; the rivers' ways in them are for a region's smaller rivers.

| Held [calc] | Now | With erosion's layers, 20 bytes a cell |
| --- | --- | --- |
| 9 regions, as around one player | 0.8 MB | 4 MB |
| 64 regions | 6 MB | 27 MB |
| One solve | 0.6 MB, a third of it the change | 1 MB |
| Drawn as well: 25 solves and the changes of 49 regions around one player | 19 MB | 19 MB |

The sample's Tile Pool takes 221 MB beside it. A budget over all bodies is W2g's.
