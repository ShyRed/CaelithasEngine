# Universe

Status: designed; positions, frames, Universe Time and Zones built (M2 slice 3, [universe-frames.md](universe-frames.md)); the Surface seam, cube-sphere, Nodes and Detail Level selection built (M2 slice 13, [universe-surfaces.md](universe-surfaces.md)) · Packages: `CaelithasEngine.Universe` (headless; depends on Core only; Surface and Atmosphere implementations live in `CaelithasEngine.Procedural`, which depends on Universe)

The Universe package gives a game one coordinate model from Galaxy to blade of grass, Galaxies where every star is a real Star System, Orbital Bodies on Rails, and two plug-in seams (Surface and Atmosphere) so each body can look and play differently. It decides where things are and what exists; it never draws or simulates physics ([rendering.md](rendering.md) and [physics.md](physics.md) consume it).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Positions, frames, time, Zones | `UniversePosition` (frame + `double3`, Sectors at Galaxy scale), the frame chain from the root to Zones, `long` microsecond Universe Time, Zones of 2 km core: [universe-frames.md](universe-frames.md) | One double cannot span a Galaxy ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)); one Authority simulates players on different bodies |
| Rails | Kepler orbits as a pure function of Universe Time, exact trig from Core | Warp, saves and multiplayer agree for free ([ADR 0006](../adr/0006-pure-deterministic-generators.md)) |
| Galaxy | One Seed, per-Sector integer hash, density from disc, bulge and arms | Every star is visitable; nothing stored |
| Real stars | Only through the `StarCatalog` data-pack seam | Catalog licences clash with MIT ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)) |
| Star System placement | Constraint-first with bounded seeded retries, then fill | Art direction (a moon filling the sky) without breaking determinism |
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

An Orbital Body stores `(parent, a, e, i, Ω, ω, M0, epoch)`, rotation period, axial tilt and rotation phase. Position is a pure function of Universe Time: `M = M0 + n(t − t0)`, Newton on Kepler's equation (start `E=M` for `e<0.8`, else π; tolerance 1e-12; max 8 iterations; hyperbolic variant for `e>1`), then perifocal to parent frame. Nesting handles moons: a moon is Kepler around its parent body, that body Kepler around the star. Nothing is simulated, so a moon does not feel its parent physically.

- **Universe Time** is `long` microseconds since the Universe epoch, owned by the Authority and replicated; warp scales its rate ([universe-frames.md](universe-frames.md#universe-time)). Periods are whole microseconds, and `M = M0 + 2π · PhaseOf(P, t0) / P` reduces in integers first, so precision does not decay with age.
- Rails use Core's exact trig ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); the result drives gravity and rendering, so it must agree across machines.
- **Rotation**: a body-fixed frame's `Spin` (IAU pole, `W = W0 + 2π · PhaseOf(P, epoch) / P`). **Tidal lock** is a per-body flag that sets the rotation period to the orbital period (same face to the parent).
- Unattended spacecraft in orbit convert to Rails and back when a Zone needs them ([physics.md](physics.md)).

### Galaxy generation

`GalaxyGenerator` is a Generator (Core's `Generator<TRecipe, TOutput>` framework) whose Recipe is the galaxy seed plus shape parameters. Per Sector: `seed = hash64(galaxySeed, sx, sy, sz)`, counter-based RNG, integer arithmetic only. Star count is Poisson from density: exponential disc plus bulge plus log-spiral arm modulation, tuned to ~0.004 stars per ly³ near the Sun. Mass from a Kroupa IMF; luminosity, temperature and colour from main-sequence relations (cited in code). A star's id is `(sector, index)`; `StarSystemGenerator` takes that id and a `GenVersion`, so saves store only the id.

**Sky Object queries** are what the renderer consumes: `GalaxySky.Query(position, magnitudeLimit, Span<SkyObject>)` returns direction, absolute magnitude and colour; the renderer derives apparent magnitude. Sectors inside the limit radius are enumerated nearest first; far Sectors return aggregated glow tiles (direction, summed flux, colour). Default cut: apparent magnitude 6.5 for point stars, adaptive. Stars are never placed at true distance; Orbital Bodies in the current Star System come from Rails instead. A `StarCatalog` pack may override a Sector's stars.

### Star System generation and art direction

`StarSystemGenerator` turns `(star id, GenVersion, SystemBrief)` into a list of Orbital Body Recipes. The `SystemBrief` holds optional **art-direction constraints**:

| Constraint | Meaning |
| --- | --- |
| `SkyFeature(Home, Moon, angularSize: 4°–12°)` | A moon of the home body appears that large from its surface |
| `Conjunction(A, B, maxSeparation, period)` | Two bodies pass within a few degrees as seen from the home body each period |
| `Ring`, `GasGiantInSky(minAngularSize)` | Ringed or gas body visible from home |
| `HabitableHome` | Home sits in the star's habitable zone |
| `TidalLock(body)` | Sets the lock flag |

Algorithm: (1) place the star and a plausible set of bodies by a seeded, physically shaped process (frost line, spacing ratios); (2) per constraint, up to 16 attempts with child seeds `hash(seed, constraintIndex, attempt)` nudge orbit radius, size and phase inside plausibility limits (semi-major axis within 2x, radius within 1.5x); (3) choose resonant periods so conjunctions repeat; (4) if all fail, keep the plain result and report an unmet constraint. Constraints bend realism; they never break determinism.

### Orbital Body and the Surface seam

An Orbital Body is Rails, mass and radius, an `ISurface`, an optional `IAtmosphere`, and a `GravityField` (mass, radius). `ISurface` is created from a Recipe by a Generator and is pure ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); the built-in kinds live in `CaelithasEngine.Procedural`. It speaks in cube-sphere Nodes `NodeId(face, level, x, y)`: a **Surface Chunk** is the data for one Node, whose level is its Detail Level, and voxel and gas Surfaces map their own structures onto the same ids.

| `ISurface` provides | For | Notes |
| --- | --- | --- |
| `Radius`, `Bounds(NodeId)` | Selection, streaming | Reference radius; a `HeightRange` per Node, cheap. `CubeSphere.Bounds` makes the sphere |
| `Estimate(NodeId)` | Far Detail Levels | Mean height, albedo, water fraction without full generation |
| `Build(NodeId, SurfaceChunk)` | Renderer | Heights only for now: a 65×65 tile plus border, into a caller-owned `SurfaceChunk`. Slice 14 adds the normal tile; voxel meshes and gas volumes need their own buffers later |
| `BuildCollision(NodeId, ref CollisionBuffer)` | Physics | Same samples and positions as the render node. Heightfield or mesh, plus per-triangle `MaterialId` |
| `Sample(direction)` | Gameplay, audio, pathfinding | Height and normal now; material and water depth later. Pure, thread-safe |
| `Liquid` | Rendering, physics, audio | The liquid layer: sea level and water bodies (lakes, rivers as level plus extent), liquid kind, wave parameters. One source for water rendering, buoyancy and underwater audio |
| `Scatter` hooks | Procedural | Biome and density per node ([procedural.md](procedural.md)) |

Slice 13 built `Radius`, `Bounds`, `Estimate`, `Build` and `Sample`; the rest join with their slices. Detail Levels are Node levels; `DetailSelector` keeps neighbours within 1 and flags the edges the shader's geomorph must snap ([universe-surfaces.md](universe-surfaces.md)). Noise is sampled by unit-sphere direction in double and emitted as float relative to a Node origin. The Generation scheduler runs `Build` nearest first (paused when the Authority falls behind). Collision Chunks within a Zone's core have top priority, and an entity waits "pending" until its collision exists. Gas bodies return no collision; physics treats them as a deep Atmosphere.

### Atmosphere seam

`IAtmosphere` is a pure description: `AtmosphereDesc` ([atmosphere-and-sky.md](atmosphere-and-sky.md)), `Density(altitude)` and, later, `Wind(position, time)`. Rendering builds sky tables from it, physics reads density, audio the speed of sound, so the horizon, drag and muffling agree. Weather will be a pure function of seed and Universe Time: no bandwidth.

### Travel between scales

- **Leaving a body**: above the Atmosphere top (or 100 km for airless bodies) the Zone's frame changes from body-fixed to the body's inertial frame, with velocity converted by `ω × r`. Beyond the body's sphere of influence (Laplace, `a·(m/M)^(2/5)`) it re-parents to the Star System frame.
- **Between stars and Galaxies**: `Universe.Travel(zone, target)` is the one mechanism. It pre-generates the destination Star System and its nearest Surface Chunks on the Generation scheduler, then re-parents the Zone. A game implements warp, jump gates or a slow cruise on top; Sky Objects update because the observer's Universe Position changed.
- **Landing** is the reverse; the Zone picks the body-fixed frame when inside the Atmosphere top.

### What the renderer and physics consume

| Consumer | Reads |
| --- | --- |
| Rendering | Frame chain (camera-relative offsets in double), Sky Object queries, `Bounds`/`Estimate`/`Build` per node, `Liquid`, `AtmosphereDesc`, body positions and rotations |
| Physics | Zone frames, `BuildCollision`, `Sample`, `Liquid`, `GravityField`, `Density` (`Wind` later) |
| Networking | Zone and frame ids for Interest; Universe Positions in Voice Chat frames |
| Audio, Gameplay | `Sample`, `Liquid`, `Density`, speed of sound |

## API sketch

```csharp
var universe = game.CreateUniverse(seed: 42, galaxy: Galaxies.Spiral);
var star = universe.Galaxy.StarAt(sector: new long3(10, -3, 2), index: 0);
var system = universe.Systems.Get(star, new SystemBrief()
    .HabitableHome()
    .SkyFeature(Home, Moon, angularSize: 6.degrees()));

var home = system.Home;                         // OrbitalBody
home.Surface = new TerrainSurface(recipe);      // Procedural; or VoxelSurface, GasSurface
var spawn = home.SurfacePoint(latitude: 12.5, longitude: 44.1);

var zone = universe.Zones.CreateAt(spawn);
var sky = universe.Sky.Query(spawn, magnitudeLimit: 6.5f, buffer);   // renderer
universe.Travel(zone, universe.Galaxy.StarAt(sector, 1).Home);        // game-level jump
```

## Gotchas we design around

- Narrowing to float before subtracting jitters the camera: subtract in double, then convert.
- Float RNG and `Math.Sin` differ across platforms: integer hashing, exact trig, `GenVersion` in every save.
- Generating Orbital Bodies for every star in range is too slow: only Star Systems inside a Sector's inner radius generate bodies; others are only Sky Objects.
- Physics and render from different samplers make players sink: both read the same `ISurface` data.
- Kepler solver stalls near `e = 1`: capped iterations and a fallback bisection.

## Debug Views and tests

Editor views: Zones, frame chain, Rails paths and sphere of influence, Sky Object Sectors, Node quadtree, unmet constraints.

Tests: golden hashes for Sectors and Star Systems per `GenVersion`; Kepler round trip with exact trig on every CI OS; a frame-conversion property test (round trip under 1 µm inside a Star System); a Zone create/split/merge/rebase script; constraint satisfaction over 10,000 seeds (target above 95%); allocation tests on `Sample` and frame conversion.

## Open questions

- Is an 8 ly Sector the best size? Measure Sky Object query cost.
- Does the Atmosphere need a per-node override (cave, interior), or is a Zone-level one enough?
- Can the sphere-of-influence handoff avoid velocity discontinuities for fast ships?
- How should a Zone cover a kilometre-long ship that straddles the core radius?

## Sources

[universe-frames.md](universe-frames.md) · [universe-surfaces.md](universe-surfaces.md) · [large-worlds.md](../research/large-worlds.md) sections 1, 3, 4, 5, 6 · [ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md) · [ADR 0015](../adr/0015-jolt-without-a-physics-seam.md) · [Kepler's equation](https://en.wikipedia.org/wiki/Kepler%27s_equation) · [UE5 large world coordinates](https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5)
