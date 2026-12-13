---
status: accepted
---

# Surface Chunks hold exact ground points

M2 slices 14 and 15 stored each Surface Chunk's ground points as floats relative to its Node's double Origin, and the GPU added a hi/lo camera offset per Node. Slice 15's crack property then found a seam: two Nodes round the same shared point against different Origins, by up to |v| 2^-24 each (0.5 mm measured for level-8 Nodes). Skirts hid it, but the mesh was closed only by tolerance ([research](../research/watertight-terrain-edges.md)).

## Decision

- **The Surface Chunk holds exact points.** `SurfaceChunk.Points` are the ground points in metres from the body's centre, in the body-fixed frame, as doubles. There is no per-Node Origin or float vertex. A point two Nodes share has the same bits in both, as its direction and height already did.
- **The renderer encodes each point on its own.** The Tile Pool stores every point as whole units, as floats (1 m up to bodies of 8,388 km radius, a larger power of two beyond), plus three 16-bit fractions of a unit, 15 µm on Earth-sized bodies. That is 24 bytes per sample with the normal, against 16. The eye is encoded the same way once per View.
- **The shader uses no per-Node input to place a vertex.** It subtracts high from high and low from low, which is exact near the eye, adds the two, and morphs the camera-relative results. Only then does it turn them into the camera frame's axes. Shared vertices therefore come out bit-identical from every Node that draws them, at any morph factor.

Generator output changed, so the terrain Generator's Version went from 1 to 2 (ADR 0006).

## Why not the alternatives

- **Origins snapped to a power-of-two grid.** For a Node's float offsets to be exact, its quantum must cover its reach, about 0.4 m at level 0. A point on a level-0 edge is also on level-20 edges, so one grid must serve all levels, and the fine Nodes inherit the coarse quantum.
- **Edge points relative to a shared edge origin.** No engine was found that does this. It needs per-edge origins and branches in the shader, and a coarser neighbour spans two edges.
- **64-bit integers in the shader.** `shaderInt64` is optional, and the float split needs no wider type.
- **Keeping Skirts as the fix.** The seam was far below a pixel, but a closed mesh does not depend on Skirts being drawn, deep enough or unoccluded. Later passes, such as shadows or a depth pre-pass, need the same guarantee.

## Consequences

- The Tile Pool needs 50 % more memory: 105 MiB for the default 1,024 slots. Terrain GPU time rose about 25 % in the ground test on an RTX 5090.
- Skirts stay for T-junctions, where a finer Node's odd vertex is snapped onto a coarser Node's edge as a float midpoint.
- Every pass that draws terrain must place vertices with the same shader function. Identity comes from identical inputs and instructions, not from `precise`.
- A CPU consumer of Surface Chunks, such as collision, reads the exact points and agrees along shared edges.
