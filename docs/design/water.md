# Water

Status: designed, not built (M4's boat may need it first; rivers and lakes come with the Worlds phase, [roadmap.md](roadmap.md)) · Moved from [rendering.md](rendering.md) · Packages: `CaelithasEngine.Rendering` (drawing), `CaelithasEngine.Procedural` (`RiverField`, wave sum)

Water comes from the body's `ISurface` liquid layer (sea level and water bodies, [universe.md](universe.md)), so rendering, buoyancy and audio read one source.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Two wave models | Boats feel a deterministic Gerstner-style sum of about 32 components (Gameplay Output). The FFT ocean is Visual Output only | The FFT cannot be exact on every machine; buoyancy must be ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) |
| Swell | From the Weather Systems' storm list by deep-water dispersion | Distant storms send long waves ahead of themselves |
| Wind for waves | Smoothed wind, fetch and storm age from Weather ([climate-and-weather.md](climate-and-weather.md)) | One source for sky, foliage and sea |
| Shoreline | Only the crossing of terrain height and liquid level | No separate coast mesh to disagree with collision |
| Tides | Equilibrium tide from Rails plus a per-coast amplification; off by default | Cheap and deterministic; most games do not want them |
| Liquid Kind | `LiquidKind` carries density, viscosity, refractive index, absorption and freezing point from the start; only water is built in v1 | Alien presets later need no new seam |
| Rivers | From the River Network through `RiverField`, with a sloped level profile, not one level | Rivers fall downstream; a flat level floods the banks ([planet-bake.md](planet-bake.md)) |
| Ice | Lake ice is walkable in v1; sea ice is visual | Walking needs collision, sea ice would need drift |

Research: [planet-water-bodies.md](../research/planet-water-bodies.md), [erosion-and-hydrology.md](../research/erosion-and-hydrology.md).

## Design

- **Ocean and lakes**: an FFT spectrum ocean near the camera or Gerstner sums on weaker GPUs, cascaded and blended to a flat plane with distance (Visual Output). Its spectrum takes wind, fetch and storm age from Weather. Buoyancy and swimming read the Gameplay sum of about 32 Gerstner-style components, which the same wind and swell drive; the two agree in amplitude and period, not in detail ([gameplay.md](gameplay.md)).
- **Look**: Fresnel, planar reflection for small lakes, screen-space reflection plus the sky probe elsewhere, refraction from a copy of the opaque colour and depth, depth-based absorption and foam at the shoreline and on wave crests.
- **Rivers**: `RiverField` gives each point its discharge, width, flow direction and water level on a monotone profile, so `ISurface.Liquid`, collision and buoyancy agree. Flow maps baked per Surface Chunk scroll normals and foam along the flow (Visual Output). Waterfalls sit at flagged hard-rock steps.
- **Lakes and endorheic basins**: level records from the Bake; an arid basin's level is evaporation-limited.
- **Liquid Kind fields**: the `Liquid` layer returns the kind with the level, so density, viscosity and absorption reach buoyancy, drag and the look.
- **Underwater**: volume fog and caustics below the surface; audio switches to its underwater snapshot.

The depth pre-pass's normals and depth ([depth-prepass.md](depth-prepass.md)) are what screen-space reflection and refraction will read.

## Tests

- The Gameplay wave sum has golden values on Windows and Linux.
- River levels never rise downstream, and a point inside a river reads the river's level at three Detail Levels.
- Shoreline: the liquid crossing equals the height and level crossing.

## Open questions

- How many of the 32 components does a small boat need, and does a ship need more?
- Does a swell's arrival time need to match a forecast to the minute, or only its direction and period?
