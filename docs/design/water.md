# Water

Status: designed, not built (M4's boat may need it first, [roadmap.md](roadmap.md)) · Moved from [rendering.md](rendering.md) · Package: `CaelithasEngine.Rendering`

Water comes from the body's `ISurface` liquid layer (sea level and water bodies, [universe.md](universe.md)), so rendering, buoyancy and audio read one source.

- **Ocean and lakes**: an FFT spectrum ocean near the camera or Gerstner sums on weaker GPUs, cascaded and blended to a flat plane with distance. Wave parameters come from `Wind`; the CPU evaluates the same wave function for buoyancy ([gameplay.md](gameplay.md)).
- **Look**: Fresnel, planar reflection for small lakes, screen-space reflection plus the sky probe elsewhere, refraction from a copy of the opaque colour and depth, depth-based absorption and foam at the shoreline and on wave crests.
- **Rivers**: flow maps baked per Surface Chunk from the terrain Generator's river network ([procedural.md](procedural.md#terrain-generator)) scroll normals and foam along the flow.
- **Underwater**: volume fog and caustics below the surface; audio switches to its underwater snapshot.

The depth pre-pass's normals and depth ([depth-prepass.md](depth-prepass.md)) are what screen-space reflection and refraction will read.
