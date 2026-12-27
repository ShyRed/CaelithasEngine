# Worlds sessions: generating a body during play

Status: **proposed**, none started · Session briefs W2a to W2i of the [Worlds phase](worlds.md). Rules every session follows: [worlds-order.md](worlds-order.md#how-sessions-run). Design: [planet-runtime.md](../design/planet-runtime.md).

These nine slices build the runtime path first, with simple content: height from today's continent noise. Plates, Climate and rivers then fill it stage by stage. So from W2f on, every later slice can be tried on a random world, and one that is too slow for play shows at once. The briefs assume that W0b finds regions workable. If not, W2a and W2d are rewritten for the [fallback](../design/planet-runtime.md#can-a-region-be-baked-without-the-whole-fine-map) the gate picks.

## W2a. The Body Map and its tiers

- **Goal:** the grids every stage writes and every Surface Chunk reads: shape, coarse map, Bake Region.
- **Scope:** `Procedural`, a new `Bodies` folder: layers over 6 faces at a chosen size; the neighbour table across face edges and corners; a smooth read at any direction with its gradient; lowest and highest values for `Bounds`; a region's grid with its margin, and the weights that mix neighbours ([ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)); bytes for the Asset Cache. Docs: `planet-bake.md`, and the ADR for the tiers, with W0b's answer.
- **Research first:** a read that is smooth across face edges and still a function of the direction alone, with one fixed rule for the face, or two Nodes would see different bits at a shared point ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)).
- **Done when:** a read is continuous in value and gradient across faces within a stated bound; two neighbouring regions work out equal bits along their edge from the same solves, in any order; real sizes per layer replace the estimates in the design.
- **Tests:** those as properties, edges and corners oversampled; lowest and highest contain every read; the cache round trip is exact; a golden hash on both OSes; reads allocate nothing.
- **Depends on:** W0b · **Laptop:** – · **Days:** 4.

## W2b. The Bake on the Generation pool, during play

- **Goal:** a Bake that a playing game does not notice: started at any time, paused, cancelled, resumed at the last finished stage, kept in the cache.
- **Scope:** `Core/Generation` (chains of stages, pause points inside a stage, a limit on the threads all Bakes hold, giving them back when Generation is busy ([#378](https://github.com/ShyRed/CaelithasEngine/issues/378)), priorities that change while queued), `Procedural/Bodies` (a first `BodyRecipe` with Seed and radius, which the stage slices extend as they land; the first stage, height from today's noise), Bench. Docs: `planet-bake.md`, `generator-contract.md`, `threading.md`, `progressive-content-kinds.md`.
- **Prerequisite:** [#291](https://github.com/ShyRed/CaelithasEngine/issues/291), the same problem.
- **Keys:** a stage's key includes the full key of the stage before it; a region's includes the coarse map's. It holds only the parameters the stage reads, not the whole Recipe. A Recipe nested in another does not carry the inner Generator's Version, so stale stages would stay in the cache.
- **Decide first:** each stage a Generator that reads the one before, or one Generator with stages (O1 in [worlds-order.md](worlds-order.md#open-design-decisions)).
- **Research first:** how a stage runs parallel parts, such as separate catchments, within the thread limit, if W0a found that it needs them.
- **Done when:** a second launch runs no stage; a cancelled Bake resumes after its last finished stage; a changed late stage reuses the early ones, and a Version bump in an early one remakes the rest; no stage goes over 0.5 s without a pause point on the laptop; with a Bake running, Surface Chunks are built as fast as without, within the spread.
- **Tests:** those behaviours with fake stages and fake time in the existing scheduler test class. The Seed corpus starts here with one stage, so that each later slice only adds its checks.
- **Depends on:** W2a · **Laptop:** B · **Days:** 4.

## W2c. Ground from the coarse map

- **Goal:** a body can be drawn, near and from space, from its shape tier and then its coarse map: the map gives the large form, noise finer than about two cells the rest, stronger where the map is steep.
- **Scope:** `Procedural/Terrain` (`Sample`, `Build`, `Bounds`, `LevelError`, `Estimate` over a map), a mark that says "for looking only", and a sample run option that opens a baked body. Docs: `terrain.md`, `terrain-detail.md`.
- **Prerequisite:** [#281](https://github.com/ShyRed/CaelithasEngine/issues/281), or a flaky terrain-streaming test hides real failures here.
- **Research first:** the Level Error of an interpolated map; what noise the joint needs so that neither a smooth nor a doubled band shows.
- **Done when:** Recipes without a Bake keep their golden hashes and cache keys; the body draws at `orbit` and on the ground without cracks; Node counts are recorded against the unbaked body; coarse ground cannot be reached through the seams that placement, saving and later collision read.
- **Tests:** the existing Surface properties (samples in `Bounds`, triangles in `LevelError`, normals, no allocation) gain a coarse-map row; one golden at 64² a face.
- **Depends on:** W1a, W2b · **Laptop:** B, C · **Days:** 4.

## W2d. Fine ground, region by region

- **Goal:** exact ground exists where someone goes, the same whatever was visited before. Headless.
- **Scope:** `Procedural/Bodies` (regions as their own chain on the pool, with the rules for an edge), `Universe/Surfaces` (which regions a set of Nodes needs, asked for ahead of the player's movement; Readiness: Placed means the regions in the near reach are done). Docs: `planet-runtime.md`, `terrain-streaming.md`.
- **Decided in the design:** each tier is an immutable Surface of its own, with its own `Bounds`, Level Error and `Estimate`. A Node is exact when every solve that shares in it is done, else coarse, never a mixture; Nodes larger than a region are always coarse.
- **Research first:** how far ahead to ask, from W0b's time per region and the speed of a glider and of low orbit.
- **Done when:** the ground is the same whichever of nine regions is made first; height and slope agree across every edge; with regions slowed tenfold, the headless game still ticks and reports Placed late, not wrongly.
- **Tests:** order of regions against golden hashes; a Surface Chunk across an edge equals its neighbour's points to the bit; each tier passes the Surface properties by itself.
- **Depends on:** W2c · **Laptop:** B · **Days:** 3.

## W2e. Fine ground replaces coarse, drawn

- **Goal:** the player sees ground get sharper, never jump or crack.
- **Scope:** `Rendering/Terrain` (the Nodes of a region swap together with the arrival fade; borders between coarse and exact Nodes, and between the always-coarse large Nodes and their children), sample: a descent for clips. Docs: `terrain-rendering.md`.
- **Research first:** whether shadows, the Ground Cover map and Scatter follow the swap; what each large Node's Level Error must add for the difference between the tiers.
- **Done when:** a descent from orbit shows no crack and no outline moving over 2 pixels [A]; walking across a region's edge shows no line; neither the rim beside a missing region nor its change is seen ([#388](https://github.com/ShyRed/CaelithasEngine/issues/388)); with regions slowed tenfold, the game runs and shows coarse ground.
- **Tests:** the swap with a Generator that finishes only when told, as in PC2's tests.
- **Depends on:** W2d · **Laptop:** M · **Days:** 3.

## W2i. Bodies made to order

- **Goal:** a game says in a few lines what world it wants, and adds or removes it while running ([body-recipes.md](../design/body-recipes.md)).
- **Scope:** `Procedural/Bodies` (`BodyRecipe` gains relief, ocean share and what the orbit gives; `Check` with a result type for bodies; the starting points its parameters allow so far; stages left out or replaced; `Add`, `Replace`, `Remove`), `Rendering` (draws every body in the list). Docs: `body-recipes.md`, `universe.md`.
- **Research first:** where a body's handle lives, since `StarSystem` is immutable and Universe can't see Procedural; what a Pin does to the keys of early stages.
- **Done when:** the design's sketch, as far as its parameters exist, compiles as a doc test with final names; 0% and 100% ocean measure as asked; a fake replaced stage changes the key and its own output only; removal frees the memory.
- **Tests:** those, headless, with checks for the three outcomes.
- **Later slices** add their parameters here (W3a, W4a, W4b, W5d, W7a), to every starting point that needs them.
- **Depends on:** W2d · **Laptop:** – · **Days:** 3.

## W2f. Another world during play, and `BodyScreen`

- **Goal:** the runtime path as something to play with: pick a Seed or set a few parameters, keep walking, go there, come back.
- **Scope:** `UI`: [`BodyScreen`](../design/body-recipes.md#in-the-game-bodyscreen), which works for any game; sample: opens it, and keeps the last worlds visited; the request starts when a Recipe is chosen, not when the player leaves; a cut to the new body's orbit, then the descent; the way home. A Scripted Run step that asks for a body by Recipe, or by the commit's hash. `--measure` gains the three waits, stage times, and Bake activity per Frame. The body's Recipe comes from a rocky body of a generated Star System, so any such body can be asked for. Docs: `sample-game.md`, `sample-measuring.md`.
- **Research first:** what the sample keeps of the home body while away; where a player lands before W5f can choose a good place (flat land near the coast by a simple search, and the sea's surface where there is no land); which parameters have landed, since the Screen shows those.
- **Done when:** exit part 1 runs on today's walk with simple bodies, and its numbers are recorded as the baseline that every later stage is measured against; the maintainer has flown to a few random worlds and accepts how it feels.
- **Tests:** `BodyScreen` by pad and keys in the UI kit's focus test; choosing, cancelling and returning as one Scripted Run (`LocalGpu`); a rules test that a second visit runs no stage.
- **Depends on:** W1c, W2e, W2i · **Laptop:** M · **Look:** OK, for the feel and not for the ground · **Days:** 4.

## W2g. Many bodies

- **Goal:** hundreds of bodies fit, on a client and on a Dedicated Server.
- **Scope:** `Core` (a share of the Asset Cache for bodies, eviction within the share), `Procedural/Bodies` (a memory budget over all bodies, one for a client and one for a server; order of requests; eviction by distance and last use), the Dedicated Server's use of it. Docs: `planet-runtime.md` (measured sizes), `assets.md`, `networking.md`.
- **Research first:** which layers a running game needs in memory after the Bake; how well coarse maps and regions compress, losslessly, with the Zstandard the Packs already use.
- **Done when:** 200 bodies asked for in turn, then the first again, stay inside the memory and cache budgets on the laptop; a server with 32 players on 32 bodies, and with 100 on one, stays inside its own; an evicted region comes back with the same bits; a landing request overtakes twenty guesses already queued; the size of each tier, raw and in the cache, is in the design.
- **Tests:** those at 64² with fake sizes and time; two separate headless pools, one set up as a server and one as a client, make the same region with equal hashes. That only the Recipe crosses the network is M5's test, as no Networking exists yet.
- **Depends on:** W2d · **Laptop:** B · **Days:** 3.

## W2h. Per-Node splits

- **Goal:** a deep, narrow channel refines the Nodes it lies in and no others.
- **Scope:** `Universe/Surfaces` (the selector reads an error per Node beside the one per level), `Rendering/Terrain` (per-level morph ranges; built with one per Node), as [terrain-detail.md](../design/terrain-detail.md#per-node-splits) describes. With [#204](https://github.com/ShyRed/CaelithasEngine/issues/204), since both decide Node counts.
- **Why:** Level Error is one value per level for the whole body, so a river's depth in it would refine the whole planet.
- **Done when:** on fixture ground with one trench, only Nodes that touch it split deeper; Node counts and terrain cost on today's ground stay within the spread; a clip shows no crack where depths differ.
- **Tests:** the existing selection and crack properties gain the trench as a row.
- **Depends on:** W2e · **Laptop:** M · **Days:** 3.
