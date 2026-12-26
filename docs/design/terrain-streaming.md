# Terrain streaming

Status: built in M2 slice 15; eviction by priority and the force-split trial in M3 slice 13 · Package: `CaelithasEngine.Rendering` (`TerrainOptions`, `TerrainStats`; internal `TerrainStreamer`, `TilePool`) · Split out of [terrain-rendering.md](terrain-rendering.md)

How a terrain's Surface Chunks get into the Tile Pool and leave it: which Nodes the Views want, how many integrate a Frame, which slot a full pool gives up, and how selection coarsens when the pool runs short. Drawing and culling are in [terrain-rendering.md](terrain-rendering.md), selection and balancing in [universe-surfaces.md](universe-surfaces.md#selection). Research: [terrain-culling.md](../research/terrain-culling.md#6-eviction-in-shipped-streamers).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Streaming | The streamer is the selector's `IDetailGate`: a Node splits only once its four children are resident | What is drawn is always resident, balanced and crack-free; no fallback draws |
| Out of view | A Node splits only within 2.5 of its radii of the view, so levels ramp down around it | Balancing needs same-level neighbours, whose parents lie up to 1.12 radii on: that asks for at least 2.24 radii ([why 2.5](#out-of-view)) |
| Integration | At most 8 Surface Chunks a Frame, none while the pool's uploads wait for a recorded Frame | Bounded upload per Frame; a skipped Frame never loses data |
| Eviction | Among Nodes no View touched this Frame or held: the least wanted in any View, its level's reach over its distance, then the least recently used; never a root | Trades far detail for near; split Nodes stay touched, so merging back never shows a hole |
| Hold | A Node selected but culled, or a resident child of a Node held whole out of view, stays safe one Frame more | A View turning back or a Node at the frustum's edge does not thrash |
| Budget | Above 90 % of the pool in use, the scale coarsens 10 % a Frame, up to eight times; below 60 % it refines back 5 % a Frame. It multiplies the pixel error and divides the reach's side floor, down to 0.85 sides; each step past that sheds the deepest level selection goes to | Uniform quality instead of missing detail under the camera. On smooth ground the floor sets the reach, and below about 0.8 sides balancing stops short of the camera, so depth gives way instead ([terrain-detail.md](terrain-detail.md)) |
| Balance | Refuse a split whose neighbours are missing; forced splits tried and not adopted (below) | The side floor keeps every neighbour a split needs inside the reach |
| Upload | A per-frame-slot host-visible staging buffer per terrain, copied in the Views pass before its rendering scope | Not the Staging Ring, which uploads into fresh resources through an ownership transfer; the pool is updated in place under Frames reading its other slots. Moving it needs slot retirement two Frames late |

## Streaming

`TerrainStreamer` belongs to the main thread. Per Frame, `TerrainDraw.Prepare` (before the image is acquired) runs `BeginFrame`, then `Select` once per View, then `EndFrame`:

- **Select** runs `DetailSelector.Select` with the streamer as gate. Each selected Node that is resident and in the frustum and above the horizon goes to the GPU cull ([terrain-culling.md](terrain-culling.md)); one that is not resident is wanted.
- **MaySplit** wants the Node itself and its missing children, at priority distance over the Node's reach, plus 2 when the Node is out of view (in the margin around the frustum), and touches what is resident. It refuses unless all four children are resident. A Node wanted twice in a Frame keeps the best priority any View gave.
- **EndFrame** cancels what no View wanted this Frame, requests the Frame's new wants best first into the room the in-flight cap (`TerrainOptions.Chunks`, 64) leaves, integrates up to 8 Surface Chunks through `SurfaceChunkScheduler`, then adjusts the budget.

**Order (PC1, risk 12).** New wants wait for `EndFrame` because the cap binds at start-up: the laptop held 64 in flight ([nature-results-baseline.md](../plans/nature-results-baseline.md#start-up)). Requested as selection met them, the cap filled with whatever came first, margin Nodes out of view included. Now Nodes in view go first, nearest first. Surface Chunks build on the host's Generation pool in its Ground band, ahead of every Scatter Node and Generator ([progressive-content.md](progressive-content.md)), on as many threads as the pool runs, where they had two of their own.

A request is refused while the pending and touched Nodes would fill the pool. The budget scaling then raises the pixel error until what the Views keep fits. `TerrainStats.PixelError` reports the error in use.

**Exact ground of a generated body isn't asked for here.** The streamer wants what the Views see, and a Dedicated Server has none. Who stands or lands somewhere asks through `GroundAhead`, with the time until they get there as priority ([exact-ground.md](exact-ground.md#asking-in-time)). The streamer draws it once it is there, as below.

## Ground that changes

Built in W2e. A generated body's ground gets better while it is drawn ([exact-ground.md](exact-ground.md#what-is-drawn-meanwhile)). `TerrainInstance.ChangeTo` takes one step of it at a time.

- **All of it changes at once.** Neighbours of the old and the new ground would part by up to hundreds of metres. So the Nodes in use that differ are built again while the old ground is drawn, and the first Frame in which none is missing ends the step.
- **A Node built again holds both:** how it is, and by how much each point is higher than before with its normal then. Until the step ends the shader draws it as it was, to a rounding error, so rebuilt Nodes beside old ones don't show. Colours by height, water and shore follow the drawn ground.
- **That needs a third more memory for each slot,** 36 KB, in a buffer of its own that only terrains with `TerrainOptions.CanChange` have. Packing it into the point's spare 16 bits would save it, but rounds heights to 8 to 125 mm, which near ground would jump by, and leaves no room for the normals.
- **Only a terrain that is changing pays for it.** The shader's test per vertex, for ground that never changes, took an AMD integrated GPU (RDNA 2) from 27.5 to 28.6 ms standing at the sample's `close` and from 25.8 to 27.0 ms turning there (Low, 1280 × 720, p50 of the GPU Frame, three alternating launches each). So a specialization constant leaves the code out: 27.5 and 27.4 ms standing, 25.9 and 26.0 turning, before and after. A terrain that goes through a step takes pipelines of its own, made when the first terrain that can change is added.
- **It takes a new slot,** as the Frame's draws still read the old one. That one is free from the next Frame on.
- **A step always ends.** Nodes asked for after it began are built in the new form, so the old ones in use only get fewer. Builds under way when it starts are cancelled where they differ. A Node whose build fails is let go and its parent drawn. A terrain that isn't drawn changes at once.
- **It doesn't push ordinary streaming aside:** Nodes built again are asked for last, with half of the buffers at most, and don't count towards the pool's budget.
- **Old Nodes nobody uses are let go** when the step ends, and built again when they are wanted.
- **Selection follows without a hitch:** the bounds of the new ground are worked out Node by Node as they arrive, not all in the Frame that switches.
- **Whoever stands on the ground moves with it.** The step ends with a Frame, so the game finds `TerrainInstance.Surface` changed before the next one and can move its camera. Placed content doesn't move: place on exact ground, once `BodyGround.IsDrawnExact` holds.

## Out of view

A Node out of view stays whole, but one in view splits only beside four neighbours of its level. So the Nodes around the view must split a little beyond it. How far follows from the levels: with a margin of `m` radii at one level, the next coarser needs `1.12 + m / 2`, as a neighbour's parent has its centre up to 1.12 of its radii away. That closes at 2.24, and Nodes that aren't square need a little more: at 2.4, 4 of 2,100 views were still held back. **The margin is 2.5.**

**Until then it was two,** and in some directions the ground under the eye stayed at level 5 to 16 where 17 was asked, with triangles up to hundreds of metres wide and walls between levels. Turning round freed it. Counted 1.7 m up, for views in any direction, level, up and down:

| Ground, settings | Views | Coarser in view at 2 | At 2.5 | At 3 | Nodes selected, mean: 2 / 2.5 / 3 |
| --- | --- | --- | --- | --- | --- |
| The dawn sample's, High | 12,000 | 2,011 | 0 | 0 | 487 / 553 / 553 |
| 14 octaves from 25 km, 1.5 km high, High | 2,000 | 391 | 0 | 0 | 547 / 631 / 631 |
| 16 octaves from 25 km, 3 km high, High | 800 | 194 | 45 | 3 | 894 / 1,097 / 1,156 |
| The same, Low's half grid | 800 | 226 | 76 | 47 | 1,132 / 1,451 / 1,592 |

- **On the roughest ground some Nodes in view stay coarser even so,** never the one under the eye. There the error decides how far a level reaches, not the Node's side.
- **It wants more slots there:** about 30% more for hills of 60 m every 200 m on the half grid (1,698 to 2,238). A game with such ground raises `TerrainOptions.PoolSlots`, or a full pool coarsens all of it ([terrain-detail.md](terrain-detail.md#node-counts-and-pops)). The sample's ground stays far below its pool.
- **Letting Nodes near the eye split instead,** with the margin left at 2, does nothing up to one of their radii: the Nodes that hold others back lie farther off.

**It costs the GPU nothing measurable,** as the added Nodes are out of view. Before and after in alternating launches, p95 of the GPU Frame at Low, 1280 × 720, on an AMD integrated GPU (RDNA 2): 28.7 and 28.6 ms standing at the sample's `close`, 27.0 and 26.6 walking from `edge`, and 32.4 and 31.4 turning at `close` at 60 degrees a second (means of two, two and six windows). That was at 3, which selects the same Nodes there as 2.5. High on an RTX 5090, walking from `edge`: 5.2 and 5.1 ms.

## Eviction

A full pool integrates into the slot of the Node with the lowest priority among those it may give up: a Node no View touched this Frame (selected, split, or a child kept while its siblings load), that nothing holds, and that is not a root. Its priority is how much the Views want it split, its level's reach over the distance to its bounds, the most any of this Frame's Views gives (selection splits it above 1); ties go to the least recently used. A selected Node's ancestors were touched by the selection that split them, so they are never victims.

Shipped streamers evict by recency alone: CesiumJS, cesium-native and Unreal's virtual textures are least recently used, and id Tech's virtual textures give up the finest level first ([research §6](../research/terrain-culling.md#6-eviction-in-shipped-streamers)). Our order is that finest-first idea measured per View: after a teleport the old place's finest Nodes go first, and its coarse Nodes stay for the way back. Every shipped system meets oversubscription by coarsening requests, as our budget does; the order only picks among what no View needs now.

A Node the frustum or horizon culls, and a resident child of a Node refused for being out of view, is held for the next Frame too. Without it, a Node at the frustum's edge could be evicted the Frame it leaves and wanted again the next.

## Level of detail and pool size

The selector's balancing splits a Node only when its four same-level neighbours exist ([universe-surfaces.md](universe-surfaces.md#selection)). Under the spacing rule, below a projection scale of about 50 per pixel of error, the neighbours' parents failed the error test and selection stopped refining at level 9 or shallower, however close the camera was. Each level's reach is now at least one of its Node sides ([terrain-detail.md](terrain-detail.md)), so refinement reaches `FinestLevel` at any window size and error, unless a full pool shrinks the floor.

The tables below were measured under the spacing rule. Measured error at 8 px keeps 834 to 862 slots resident at 1080p on the dawn sample's ground, against 1,530 to 1,862 ([terrain-detail.md](terrain-detail.md#gpu)), so the default 1,024 slots no longer coarsen it.

Slots needed on the ground at 1.7 m, settled with a pool large enough that the budget never acts (a Surface of 3 continent and 10 detail octaves, 60° field of view):

| View | Pixel error | Drawn | Selected | Resident |
| --- | --- | --- | --- | --- |
| 1080p | 4 | 950 | 1,833 | 2,470 |
| 1080p | 6 | 544 | 1,188 | 1,606 |
| 1080p | 8 (default) | 394 | 915 | 1,278 |
| 1440p | 8 | 544 | 1,188 | 1,702 |
| 2160p | 8 | 950 | 1,833 | 2,618 |

Halving the error about doubles the Nodes near the ground. About a quarter of what is resident is split Nodes kept for merging back, and over half of what is selected lies just outside the view. That table is M2's. Slice 13 widened each Node's bounds by its skirt ([terrain-culling.md](terrain-culling.md)), which brings Nodes nearer and adds 6 to 13 %:

| View | Pixel error | Pool | Drawn | Selected | Resident | Settled error |
| --- | --- | --- | --- | --- | --- | --- |
| 1080p | 8 | 8,192 | 434 | 1,029 | 1,370 | 8 |
| 1440p | 8 | 8,192 | 626 | 1,335 | 1,778 | 8 |
| 2160p | 8 | 8,192 | 1,075 | 2,028 | 2,702 | 8 |
| 1080p | 8 | 1,024 | 229 | 660 | 1,024 | 14.2 |
| 1440p | 8 | 1,024 | 282 | 744 | 1,024 | 16 (the cap) |

So with the default 1,024 slots, 1080p on the ground coarsens to 14.2 px, 1440p to the cap of twice the option, and 4K at 8 px wants `PoolSlots` 3,072.

## Forced splits

Forcing a coarser neighbour to split, instead of refusing, lifts the projection-scale floor above. Slice 13 tried it on the same Surface and camera: the propagating form ([research §5](../research/terrain-culling.md#5-keeping-the-21-balance)), where a refused split forces the missing neighbours' parents through the error test and selection repeats to a fixed point.

- At 8 px, at 1080p, 1440p and 2160p, with 8,192 or 1,024 slots, forcing changed nothing: the same Nodes were drawn, selected and resident, within 2 slots. Above the floor every neighbour a split needs already passes the error test, so nothing is refused.
- At 1440p and 32 px, below the floor, it lifted selection from level 10 to the finest, level 20: 164 Nodes drawn and 614 resident instead of 59 and 234. That fits the default pool.

It fits the default pool at 1440p, the plan's condition, but it is **not adopted**: at the default 8 px it does nothing, and the budget, then capped at twice the option, never coarsened 8 px to the floor (about 18 px at 1080p, 25 px at 1440p). It only helps a View whose option is set near or past the floor, and it costs one more selection pass per round on the main thread. The refusal rule stays, and the gotcha below stands. Adopt it when a small View or a coarse option needs the depth; the trial's form is enough, though saturation would avoid the repeated passes.

## Tests

- CPU, a real terrain Surface and real Generation threads, faking only the upload: streaming draws only resident Nodes that never overlap, integrates at most 8 a Frame and settles on the error target and on the depth an ungated selection reaches.
- After a jump to new ground, on a one-thread pool whose builds wait for permits: every Node split for the view builds before any in the margin out of view.
- The same, with a small pool: selection coarsens, and every evicted Node was neither drawn nor an ancestor of a drawn Node, nor a root, and showed no more error than any resident Node kept but not in use; settled, selection still refines to the finest level it keeps under the camera.

## Gotchas

- Under a full pool the ground under the camera draws coarser than the Scatter's level once levels are shed, so objects may float or sink there. The side floor never goes below 0.85 sides, as balancing needs about 0.8.
- The ground golden depends on the Generation threads only through what settles; tests use a pool large enough that budget scaling never acts.
