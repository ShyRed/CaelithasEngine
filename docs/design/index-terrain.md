# Terrain: design docs

The terrain Surface and how it is selected, streamed and drawn. What a generated body's ground is made from is in [index-bodies.md](index-bodies.md). Start with [terrain.md](terrain.md) for the Surface, then [terrain-rendering.md](terrain-rendering.md) for how it is drawn. Part of the [docs index](../README.md); a new doc of this area gets its row here.

| Doc | Covers |
| --- | --- |
| [terrain.md](terrain.md) | Gradient noise and fBm, the terrain Surface, its bounds and Surface Chunks, Generation and Integration, the selection budget |
| [terrain-rendering.md](terrain-rendering.md) | Drawing terrain: the shared grid mesh, the Tile Pool, skirts, the Ground Camera |
| [terrain-morph.md](terrain-morph.md) | How a Node slides onto its parent's ground, and how Nodes meet at edges and corners without cracks or pops |
| [terrain-culling.md](terrain-culling.md) | Which selected terrain Nodes each View draws: frustum and horizon on the CPU, two Hi-Z phases on the GPU |
| [terrain-detail.md](terrain-detail.md) | How near a terrain Node must be to split: each level's measured error, balancing, the finest level under the camera, the contact level, counts and pops |
| [terrain-materials.md](terrain-materials.md) | Ground layers by height and slope with height blending, Body-fixed Triplanar coordinates without a seam, whiteout normals, parallax on the dominant plane, preset lighting |
| [terrain-light.md](terrain-light.md) | Light Tiles: rough ground lit by normals twice as fine as its points; who gets one, how it meets other levels |
| [terrain-classes.md](terrain-classes.md) | Ground by Surface Class: what a game sets for each, four classes a Node, colours alone from far |
| [texture-repeat.md](texture-repeat.md) | Textures without a visible repeat: hex tiling and patches on bare ground, what each Quality does, and what fits large surfaces such as cliffs and walls |
| [terrain-change.md](terrain-change.md) | A terrain's ground going from coarse to exact while it is drawn: Nodes built again, one fade for all, what the weight moves, cost |
| [terrain-streaming.md](terrain-streaming.md) | Streaming terrain: the selector's gate, integration, eviction by priority, budget scaling, pool sizes, the force-split trial |
