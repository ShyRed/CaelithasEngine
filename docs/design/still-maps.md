# Still Maps

Status: **built** (M4, before the herd) · How the cached [Shadow Cascades](sun-shadows.md#refresh) keep what stands still apart from what moves, so that a moving body doesn't draw the forest around it again. Mechanics: `SunShadows.Split`, `StillMaps`, `ViewPass.Moves`, `CasterPart` and `still.slang`.

## The problem

A cached cascade draws its casters again wherever something changed. A deer that walks under trees changes little, but every tree, stone and piece of ground over its patch was drawn again each Frame, in every cascade it is in. In the sample's forest at Low, 20 bodies added 1.5 ms on an AMD integrated GPU (RDNA 2) that way, nearly all of it those shadows ([posed-meshes.md](posed-meshes.md#costs)).

## The split

A cached cascade that something moves in is **split**: a second map, its **Still Map**, holds only what stands still.

| Decision | Value | Why |
| --- | --- | --- |
| What goes where | The Still Map is cached as [before](sun-shadows.md#refresh), without what moves. Where something moves, the map that is read takes the Still Map's texels and draws only what moves over them | A mover's patch costs its texels and its own triangles, not its surroundings' |
| Same picture | Both maps share the cascade's grid, wrap and depth, and depth is copied bit for bit | The nearest depth wins in either order, so with the camera at rest the map that is read is the same to the bit as with all casters drawn there ([while it walks](#rounding), but for rounding) |
| Texels by drawing | A fragment shader writes the depth (`still.slang`) | The copy command needs the map that is read to be a transfer's target. On the integrated GPU it cost 0.27 ms more a Frame in the trial |
| Which cascades | Each for itself, those something moves in. Never cascade 0 where it sways, as it is drawn whole every Frame anyway | A walker far off doesn't touch the near map |
| Start | The Still Map starts as a copy of the map that is read, one cascade a Frame; only the patches under the movers are drawn again, without them | No cascade is redrawn whole, so the first step of a body makes no slow Frame |
| End | After 30 Frames without motion in a cascade (`SunShadows.RestFrames`) it goes on without its Still Map | The map that is read is whole at all times, so nothing is redrawn, and a scene at rest costs what it did without any of this |

## What moves

Not a kind of thing, but what it does: a `MeshInstance` whose place or pose changed twice within 30 Frames moves, until it has kept both for 30 Frames. So it serves walkers of stone, falling bodies, a player's own body, doors and wheels alike, and nothing has to be declared.

- **One change is no motion:** a thing that is put somewhere, a mesh that finishes loading or a new Detail Level is drawn into the Still Map, or into the only map, as before.
- **Changing sides:** a thing that starts to move is drawn out of the Still Map once, and one that has rested is drawn into it once: one patch each.
- **CPU Scatter groups and terrain** never move; their changes go through the Still Map.

## What makes a Still Map anew

A stale Still Map would show later, wherever something walks over it. So everything that dirties a cached cascade dirties its Still Map, by the same calls, and what is drawn there is always carried over in the same Frame:

- a scroll's strips, the rolling refresh, and every whole redraw (the sun's turn, a leap, a new texel or anchor, a Frame prepared but never recorded);
- a `MeshInstance` that stands still and is placed, turned, scaled or removed, or whose mesh changes; a thing that changes sides;
- a CPU Scatter group that arrives, leaves, moves or draws a mesh row that changed;
- a terrain Node that comes or goes, ground that fades, a body that moved;
- new shadow maps (another Shadow Quality), which drop the Still Maps with them.

A cascade that waits for its whole redraw draws neither map, and takes the change with that redraw.

## Rounding

A cached texel was drawn from where the cascade stood in that Frame. After a scroll the same caster rounds a little differently, so two caches that drew it in different Frames differ in the last digits; today's cache does so against itself, as its rolling refresh passes elsewhere. In the tests' walk Still Maps were off by at most 0.1 cm along the light, with no texel by more than 0.2 cm. The finished pictures of 3 s in the forest among 20 bodies differed no more from those without Still Maps than two runs without them did, at Low and High.

## Cost

The sample's forest on an AMD integrated GPU (RDNA 2), Low, 1280 × 720: GPU ms a Frame (p50) over the same scene without bodies, both ways in one launch [M].

| Bodies that all move | Camera | All drawn again | Still Maps |
| --- | --- | --- | --- |
| 20 | at rest | +1.54 | **+0.35** |
| 20 | walking | +1.65 | **+0.43** |
| 100 | at rest | +3.28 | **+1.65** |
| 100 | walking | +3.38 | **+1.73** |

- **The first and the last step** make no slow Frame: a lone body that starts and stops twice leaves the count of Frames over 29 ms as it was, 33 of some 1,235, all of them whole redraws for the sun's turn.
- **With nobody moving** there is no Still Map and no difference: walking, six rounds each way differ by −0.15 to +0.24 ms, by +0.01 on average.
- **At High on an RTX 5090** 20 bodies add 0.03 ms without and 0.02 with Still Maps: that GPU never felt the shadows drawn again.
- **The main thread** saves 0.1 ms with 20 bodies at Low, 0.2 at High.

## Memory

As much as the shadow maps' cached layers: 13 MB at Low (12 when the numbers below were taken), 48 MB from Medium up. Used GPU memory rises by that when they are made and falls by it when they are freed: 799.2 and 811.4 MB at Low on an AMD integrated GPU (RDNA 2), 1,928.8 and 1,976.8 at High on an RTX 5090 [M]. For that they have memory of their own: in the allocator's shared blocks they opened one of 256 MB, which stayed. They are made in the Frame after the first motion, and freed 10 s after the last (`StillMaps.KeepSeconds`), so a lone body that stops and goes on doesn't make them again. A game in which nothing moves never has them. They aren't made at load for a scene that has Moving Bodies, as most of those lie still.

If the GPU has no memory left for them within its budget, the cascades stay whole and draw as before. The log says so once, and the maps are asked for again every 10 s.

## Tests

- `SunShadowsTests`: the simulated cache holds both maps through random walks, leaps, sun turns, lost Frames, changes and a mover that rests and starts, texel by texel after every Frame.
- `ViewTests`: the same walk with Still Maps, without them, and with their memory refused gives the same shadow maps after every Frame, as at Low and as at High: to the bit while the camera rests, within 2 mm along the light while it walks. A lamp's shadows follow alike, and the Still Maps come and go as above. While only the camera moves there are none, and every Frame draws the same with and without them.
