# Universe

Status: designed; positions, frames, Universe Time and Zones built (M2 slice 3, [universe-frames.md](universe-frames.md)); the Surface seam, cube-sphere, Nodes and Detail Level selection built (M2 slice 13, [universe-surfaces.md](universe-surfaces.md)); Rails, rotation and the home sky built (M2 slice 4, [universe-rails.md](universe-rails.md)); Star Systems and the Galaxy built (M2 slices 5 and 6, [universe-systems.md](universe-systems.md), [universe-galaxy.md](universe-galaxy.md)) · Packages: `CaelithasEngine.Universe` (headless; depends on Core only; Surface and Atmosphere implementations live in `CaelithasEngine.Procedural`, which depends on Universe)

The Universe package gives a game one coordinate model from Galaxy to blade of grass, Galaxies where every star is a real Star System, Orbital Bodies on Rails, and two plug-in seams (Surface and Atmosphere) so each body can look and play differently. It decides where things are and what exists; it never draws or simulates physics ([rendering.md](rendering.md) and [physics.md](physics.md) consume it).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Positions, frames, time, Zones | `UniversePosition` (frame + `double3`, Sectors at Galaxy scale), the frame chain from the root to Zones, `long` microsecond Universe Time, Zones of 2 km core: [universe-frames.md](universe-frames.md) | One double cannot span a Galaxy ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)); one Authority simulates players on different bodies |
| Rails | Kepler orbits as a pure function of Universe Time, physical or pinned, Danby's solver and `DetMath`: [universe-rails.md](universe-rails.md) | Warp, saves and multiplayer agree for free ([ADR 0006](../adr/0006-pure-deterministic-generators.md), [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) |
| Galaxy | One Seed; discs, bulge and arms as a density; stars drawn per Star Tier over Sector Blocks; a sky of 16-byte Sky Objects in lux: [universe-galaxy.md](universe-galaxy.md) | Every star is visitable; nothing stored; the sky shows the stars a Sector holds |
| Real stars | Only through the `StarCatalog` data-pack seam | Catalog licences clash with MIT ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)) |
| Star System placement | Home and moon first with up to 16 seeded attempts per failing check, then planets spaced 10 to 20 mutual Hill radii; Pins win and checks report: [universe-systems.md](universe-systems.md) | Art direction (a moon filling the sky) without breaking determinism ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) |
| Surface | `ISurface`: Node-based on S2's cube-sphere, one plug-in per body (implementations in Procedural), same data feeds render, physics and gameplay, including the liquid layer. Mapping, Nodes and Detail Level selection: [universe-surfaces.md](universe-surfaces.md) | Visuals and collision can never disagree |
| Travel between scales | Zone re-parenting. Warp, jump and travel between Galaxies are game features built on `Universe.Travel` | The engine supplies the mechanism, not the fiction |

## Goals and non-goals

- Millimetre precision where a player stands, on any body, with no seams.
- Any Star System regenerates from `(sector, index)` alone. No stored Universe.
- Non-goals: n-body gravity, real catalogs in the repository, physics here, a built-in warp drive.

## Design

### Positions, frames and Zones

Moved to [universe-frames.md](universe-frames.md): Universe Positions and the precision budget, the Reference Frame chain and its conversion rules and costs, body-fixed `Spin`, Universe Time and Zones.

### Rails

Moved to [universe-rails.md](universe-rails.md): the Kepler solver, physical and pinned orbits, rotation with tilt and tidal lock, the sun and moon seen from the surface, and the rise search. In short: an orbit is a pure function of Universe Time, a moon is on Rails around its planet and that planet around its star, and nothing is simulated, so a moon does not feel its parent physically. Unattended spacecraft in orbit convert to Rails and back when a Zone needs them ([physics.md](physics.md)).

### Galaxy generation

Moved to [universe-galaxy.md](universe-galaxy.md): the Galaxy's shape, Star Tiers and Sector Blocks, photometry and dust, the sky query, glow tiles and the colour table. In short: `GalaxyGenerator` draws a Sector's stars from the density, a Star Id `(sector, tier · 2^24 + j)` names each, and `StarSystemGenerator` builds the same star from that Id, so saves store only the Id and the Generator Version. `GalaxySky.Query(position, magnitudeLimit, Span<SkyObject>)` returns glow tiles, then each star brighter than the limit as a direction, log₁₀ lux after dust and a colour index, so the renderer applies only exposure and the atmosphere. Stars are never placed at true distance; Orbital Bodies in the current Star System come from Rails instead. A `StarCatalog` pack may override a Sector's stars (not built yet).

### Star System generation and art direction

`StarSystemGenerator` turns `(star id, GenVersion, SystemBrief)` into the star and its Orbital Bodies on Rails. The stellar population, the layout, the Pins, the constraint checks and the measured physical moon range are in [universe-systems.md](universe-systems.md). The `SystemBrief` holds optional **art-direction constraints**, met with physical values, and Pins, which win:

| Constraint | Meaning |
| --- | --- |
| `SkyFeature(Home, Moon, angularSize)` | A moon of the home body appears that large from its surface. Physical values reach about 5° around a sun-like star; above, pin `MoonAngularSize` (built in slice 5) |
| `HabitableHome` | Home sits in the star's Habitable Zone (built in slice 5) |
| `Conjunction(A, B, maxSeparation, period)` | Two bodies pass within a few degrees as seen from the home body each period |
| `Ring`, `GasGiantInSky(minAngularSize)` | Ringed or gas body visible from home |
| `TidalLock(body)` | Sets the lock flag. Not yet: slice 5 derives the lock from the despin time, and a Brief cannot ask for it |

Each failing check gets up to 16 attempts with child Seeds, then reports `Unmet`, or names the Pin that broke it. Constraints bend realism; they never break determinism.

### Orbital Body and the Surface seam

An Orbital Body is Rails, mass and radius, an `ISurface`, an optional `IAtmosphere`, and a `GravityField` (mass, radius). `ISurface` is created from a Recipe by a Generator and is pure ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); the built-in kinds live in `CaelithasEngine.Procedural`. It speaks in cube-sphere Nodes `NodeId(face, level, x, y)`: a **Surface Chunk** is the data for one Node, whose level is its Detail Level, and voxel and gas Surfaces map their own structures onto the same ids.

| `ISurface` provides | For | Notes |
| --- | --- | --- |
| `Radius`, `Bounds(NodeId)` | Selection, streaming | Reference radius; a `HeightRange` per Node, cheap. `CubeSphere.Bounds` makes the sphere |
| `Estimate(NodeId)` | Far Detail Levels | Mean height, albedo, water fraction without full generation |
| `Build(NodeId, SurfaceChunk)` | Renderer | Heights only for now: a 65×65 tile plus border, into a caller-owned `SurfaceChunk`. Slice 14 adds the normal tile; voxel meshes and gas volumes need their own buffers later |
| `Build(NodeId, SurfaceChunk)` at `CubeSphere.ContactLevel` | Physics | Collision uses the render Node's own points and diagonal, as a mesh. No call of its own; a material for each triangle comes with footsteps |
| `Sample(direction)` | Gameplay, audio, pathfinding | Height and normal now; material and water depth later. Pure, thread-safe |
| `SampleLiquid(direction)`, `BuildLiquid(NodeId, samples)` | Physics and audio; rendering | The liquid layer: level, Liquid Kind and flow, at one point or for a whole Node with the same bits. None by default. One source for water rendering, buoyancy and underwater audio ([water.md](water.md#the-liquid-seam)). Lakes, and rivers with a sloped level, join with the Bake ([planet-bake.md](planet-bake.md)) |
| `Scatter` hooks | Procedural | Biome and Surface Class per node, from the Body Map ([planet-bake.md](planet-bake.md), [procedural.md](procedural.md)) |

Slice 13 built `Radius`, `Bounds`, `Estimate`, `Build` and `Sample`; the Worlds phase's W1a the liquid queries; the rest join with their slices. Detail Levels are Node levels; `DetailSelector` keeps neighbours within 1 and flags the edges the shader's Morph must snap ([universe-surfaces.md](universe-surfaces.md)). Noise is sampled by unit-sphere direction in double, and the ground points are kept exact in double ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)). The Generation scheduler runs `Build` nearest first (paused when the Authority falls behind). Collision Chunks within a Zone's core have top priority, and an entity waits "pending" until its collision exists. Gas bodies return no collision; physics treats them as a deep Atmosphere.

### Atmosphere seam

`IAtmosphere` is a pure description: `AtmosphereDesc` ([atmosphere-and-sky.md](atmosphere-and-sky.md)), `Density(altitude)` and `Wind(direction, altitude, time)`. The air is still unless the implementation has weather (`WeatherAtmosphere`) or a wind of its own (`SteadyWind`). The time is a `WindTime`, from `UniverseClock.WindNow`: the weather's instant with the seconds that gusts pass in. `AtmosphereDesc` also lists the body's cloud layers with their altitudes. `Wind` is Gameplay Output: Climate's prevailing winds, Weather Systems, terrain effects and turbulence. Rendering builds sky tables from the description, physics reads density and wind, audio the speed of sound, so the horizon, drag and muffling agree. Weather is a pure function of Seed and Universe Time, so it costs no bandwidth; only Weather Overrides and lightning strikes replicate ([ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md), [weather.md](weather.md)).

### Travel between scales

- **Leaving a body**: above the Atmosphere top (or 100 km for airless bodies) the Zone's frame changes from body-fixed to the body's inertial frame, with velocity converted by `ω × r`. Beyond the body's sphere of influence (Laplace, `a·(m/M)^(2/5)`) it re-parents to the Star System frame.
- **Between stars and Galaxies**: `Universe.Travel(zone, target)` is the one mechanism. It pre-generates the destination Star System and its nearest Surface Chunks on the Generation scheduler, then re-parents the Zone. A game implements warp, jump gates or a slow cruise on top; Sky Objects update because the observer's Universe Position changed.
- **Landing** is the reverse; the Zone picks the body-fixed frame when inside the Atmosphere top.

### What the renderer and physics consume

| Consumer | Reads |
| --- | --- |
| Rendering | Frame chain (camera-relative offsets in double), Sky Object queries, `Bounds`/`Estimate`/`Build`/`BuildLiquid` per node, `AtmosphereDesc`, body positions and rotations |
| Physics | Zone frames, `Build`, `IExactGround`, `Sample`, `SampleLiquid`, `GravityField`, `Density`, `Wind` |
| Networking | Zone and frame ids for Interest; Universe Positions in Voice Chat frames |
| Audio, Gameplay | `Sample`, `SampleLiquid`, `Density`, speed of sound |

## API sketch

```csharp
var universe = game.CreateUniverse(seed: 42, galaxy: Galaxies.Spiral);
var star = universe.Galaxy.Sector(new long3(10, -3, 2)).Stars[0].Id;   // a Star Id the Galaxy holds
var system = universe.Systems.Get(star, new SystemBrief()
    .HabitableHome()
    .SkyFeature(Home, Moon, angularSize: 6.degrees()));

var home = system.Home;                         // OrbitalBody
home.Surface = new TerrainSurface(recipe);      // Procedural; or VoxelSurface, GasSurface
var spawn = home.SurfacePoint(latitude: 12.5, longitude: 44.1);

var zone = universe.Zones.CreateAt(spawn);
var sky = universe.Sky.Query(spawn, magnitudeLimit: 6.5f, buffer);   // renderer
universe.Travel(zone, universe.Systems.Get(nextStar, brief).Home);   // game-level jump
```

## Gotchas we design around

- Narrowing to float before subtracting jitters the camera: subtract in double, then convert.
- Float RNG and `Math.Sin` differ across platforms: integer hashing, exact trig, `GenVersion` in every save.
- Generating Orbital Bodies for every star in range is too slow: only Star Systems inside a Sector's inner radius generate bodies; others are only Sky Objects.
- Visiting millions of Sectors for one sky is too slow: bright Star Tiers are drawn over large Sector Blocks, and a sky keeps each Tier's stars until the observer moves away ([universe-galaxy.md](universe-galaxy.md#the-sky)).
- Physics and render from different samplers make players sink: both read the same `ISurface` data.
- Kepler solver stalls near `e = 1`: capped iterations and a fallback bisection.

## Debug Views and tests

Editor views: Zones, frame chain, Rails paths and sphere of influence, Sky Object Sectors, Node quadtree, unmet constraints.

Tests: golden hashes for Sectors and Star Systems per `GenVersion`; the sky against the Generator's stars and the naked-eye count; Kepler round trip with exact trig on every CI OS; a frame-conversion property test (round trip under 1 µm inside a Star System); a Zone create/split/merge/rebase script; constraint satisfaction over 10,000 seeds (target above 95%); allocation tests on `Sample` and frame conversion.

## Open questions

- Does the Atmosphere need a per-node override (cave, interior), or is a Zone-level one enough?
- Can the sphere-of-influence handoff avoid velocity discontinuities for fast ships?
- How should a Zone cover a kilometre-long ship that straddles the core radius?

## Sources

[universe-frames.md](universe-frames.md) · [universe-surfaces.md](universe-surfaces.md) · [universe-systems.md](universe-systems.md) · [universe-galaxy.md](universe-galaxy.md) · [large-worlds.md](../research/large-worlds.md) sections 1, 3, 4, 5, 6 · [ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md) · [ADR 0015](../adr/0015-jolt-without-a-physics-seam.md) · [Kepler's equation](https://en.wikipedia.org/wiki/Kepler%27s_equation) · [UE5 large world coordinates](https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5)
