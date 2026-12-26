# Ground that changes while it is drawn

Status: built (W2e) · Package: `CaelithasEngine.Rendering` (`TerrainInstance.ChangeTo`, `TerrainOptions.CanChange`, `ChangeSeconds`; internal `TerrainStreamer`, `FadingGround`) · Extends [terrain-streaming.md](terrain-streaming.md) and [exact-ground.md](exact-ground.md)

A generated body's ground gets better while it is drawn ([exact-ground.md](exact-ground.md#what-is-drawn-meanwhile)). `TerrainInstance.ChangeTo` takes one step of it at a time.

## Built again, then faded

- **All of it changes together.** Neighbours of the old and the new ground would part by up to hundreds of metres. So the Nodes in use that differ are built again while the old ground is drawn. Once none is missing, all go from the old to the new ground by one weight, over 2 s [A].
- **A Node built again holds both:** how it is, and by how much each point is higher than before with its normal then. Until the fade begins the shader draws it as it was, to a rounding error, so rebuilt Nodes beside old ones don't show.
- **That needs a third more memory for each slot,** 36 KB, in a buffer of its own that only terrains with `TerrainOptions.CanChange` have. Packing it into the point's spare 16 bits would save it, but rounds heights to 8 to 125 mm, which near ground would jump by, and leaves no room for the normals.
- **Ground that can't change pays nothing, and in the pre-pass and shading only Nodes that hold both grounds do.** The shader's test per vertex, for ground that never changes, took an AMD integrated GPU (RDNA 2) from 27.5 to 28.6 ms standing at the sample's `close` and from 25.8 to 27.0 ms turning there (Low, 1280 × 720, p50 of the GPU Frame, three alternating launches each). So a specialization constant leaves the code out: 27.9 and 27.8 ms standing, 26.0 and 25.7 turning, in a build without the fade and one with it. Nodes with both grounds are drawn in a batch of their own by pipelines of their own, made ahead of the first terrain that can change, on a thread of their own ([body-recipes.md](body-recipes.md#how-they-are-drawn)).
- **It takes a new slot,** as the Frame's draws still read the old one. That one is free from the next Frame on.
- **A step always ends.** Nodes asked for after it began are built in the new form, so the old ones in use only get fewer. Builds under way when it starts are cancelled where they differ. A Node whose build fails is let go and its parent drawn. A terrain that isn't drawn changes at once.
- **It doesn't push ordinary streaming aside:** Nodes built again are asked for last, with half of the buffers at most, and don't count towards the pool's budget.
- **Old Nodes nobody uses are let go** when the fade begins, and built again when they are wanted.
- **Selection follows without a hitch:** the bounds of the new ground are worked out Node by Node as they arrive, not all in the Frame that switches.
- **Whoever stands on the ground moves with it.** The weight moves at a Frame's end, and during a fade `TerrainInstance.Surface` is the ground in between, so the game finds the ground where the next Frame draws it. A camera set on it each Frame rides along. Placed content doesn't move: place on exact ground, once `BodyGround.IsDrawnExact` holds.
- **The next step waits** until the fade is over, and takes along what was made meanwhile.

- **All of the ground may differ.** A body's first shape turns into its coarse map, or one body into the one that replaces it, by a step between any two Surfaces of the same radius and liquid (`WholeStep`). Their Level Errors may differ: Nodes go by the ground's before until the step is over.

## What the weight moves

- **Heights, before the morph.** Two Nodes that share a vertex hold the same two heights for it, so it has the same bits from both at any weight. Normals go between the two stored ones.
- **Water** keeps its level; its depth follows the drawn ground.
- **Colours don't follow the height.** A trial's ground rose by 2.5 km, and snow begins within 400 m: by height, grass would have turned white in a third of a second. So the weights of the ground's layers, of snow and of the sea floor go from those before to those after, over the whole fade. Taking the old or the new colour pixel by pixel was tried first: TAA didn't always hide the pattern. Known limit: the far forest's colour (`TerrainMaterial.FarField`) still goes by the drawn height and slope, as no ground that changes has one yet.
- **Textures stay on the ground.** They are fixed to the body, so ground that rises with the eye on it slid under the eye: by 4 m on flat land where no place moved by more than 0.2 px in the picture, and TAA smeared the grass into streaks. So fading ground keeps the textures of its place before, and those of its place after dissolve in over them. Sampling both would take the integrated GPU too long. Under the half grid, which Low uses for it, the ground reads one set at a time: it goes out of focus for about a second, is swapped half way and comes back.
- **Shadows take turns.** Redrawing every cached cascade in every Frame took the integrated GPU 11 to 14 ms. So of the cascades that moving ground reaches, one redraws a Frame, whole, and remembers how far the ground was. The others wait before they would scroll and are read as last drawn, and the ground looks its shadow up where it was then: without that, sinking ground lies in the shadow of its own past. A step ends four Frames after its last move, once every cascade has followed. The trade: a shadow lags the ground by up to three Frames, and water beside ground that sinks can stay dark as long.
- **Shadows follow in steps:** a cached cascade's Node is drawn again whenever it has moved by another 10 cm, so ground that hardly changes costs nothing. That is less than what hides a texel's error in the nearest cascade where that one is cached too (Low, some 15 cm).
- **Motion:** the pre-pass places each vertex with last Frame's weight too, so TAA follows ground that moves under a still camera. The fade's last Frame draws the new ground with the way it came.
- **Bounds:** each Node's spheres before and after are mixed by the weight. Every point lies between its two places by that share, so the mixed sphere holds them all. How fine the ground under the camera gets goes by the ground in between too. A sphere around both would split four times as many Nodes near the eye.

## Seen in the picture

[Results](../plans/worlds-results-ground.md#w2e-fine-ground-replaces-coarse-drawn). Ground that is asked for in time changes 400 km below the eye, by less than a pixel. The fade is for ground that comes late.

## What it costs

The GPU Frame in ms on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720, in the 2 s of a real fade (`--body 47:fresh`, with [erosion](planet-drainage.md#erosion-of-a-region)), the worst of three launches. The goal is 30 fps, so 33.3 ms at p95.

| Before mountains (`belt`) | At rest | p50 | p95 | Longest |
| --- | --- | --- | --- | --- |
| Standing, the first step | 20.7 | 26.1 | 28.3 | 29.0 |
| Standing, a second step after it | 20.7 | 28.2 | 30.3 | 30.9 |
| Turning there, 60° a second, the first step | 23.7 | 30.0 | 33.2 | 33.9 |
| Turning, a second step | 23.8 | 30.4 | **34.7** | 35.1 |

- **Turning misses 30 fps by 1.4 ms** for a second, when a fade falls together with the direction that shows the most ground. "At rest" is that direction without a fade. The stand-in there was before erosion faded while the eye looked elsewhere, so 29.0 ms was noted here; but its dearest two seconds, with both grounds held just before the fade and in that direction, took 35.4 ms.
- **On flat land** (`inland`) a fade took 24.1 ms at p95, with the stand-in.
- **The pre-pass takes most of it,** some 4 ms: two heights for each of a vertex's three samples, and last Frame's place. It grows from the moment Nodes are built again, over 2 to 4 s before the fade. Holding the textures takes 1 ms, shadows 0.7 ms and 1.6 at p95.
- **When a body's first shape turns into its coarse map, everything fades,** and it costs less than that: p95 is 24.5 ms from orbit and 24.8 at a coast, one launch each on that GPU.
- **Trees would cost more.** With all the home's ground swinging by 60 m under its forest (`--ground swing:2`), a stress test, p95 at `close` is 37.6 ms, as each cascade redraws the trees in it. No real fade does that: trees stand on exact ground only, which no step moves.
