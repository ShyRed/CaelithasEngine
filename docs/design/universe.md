# Universe

Status: designed, nothing built yet · Packages: `CaelithasEngine.Universe` (headless; depends on Core only; Surface and Atmosphere implementations live in `CaelithasEngine.Procedural`, which depends on Universe)

The Universe package gives a game one coordinate model from Galaxy to blade of grass, Galaxies where every star is a real Star System, Orbital Bodies on Rails, and two plug-in seams (Surface and Atmosphere) so each body can look and play differently. It decides where things are and what exists; it never draws or simulates physics ([rendering.md](rendering.md) and [physics.md](physics.md) consume it).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Position | `UniversePosition` = Reference Frame id + `double3`. At galaxy scale the frame is a Sector (`long3`, 8 ly edge) | One double cannot span a galaxy ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)) |
| Float space | Only inside a Zone or camera-relative | Jolt and GPUs are single precision |
| Frame chain | Universe root → Galaxy → Star System → planet inertial → moon inertial → body-fixed → Zone. Max depth 7 (a Zone on a moon); 5 steps inside a Star System | Conversions stay ~100 flops, cached per tick; per-entity conversion is one transform |
| Zones | Sphere, 2 km core + 1 km margin, created and merged by the Authority | One Authority simulates players on different bodies |
| Rails | Kepler orbits as a pure function of Universe Time, exact trig from Core | Warp, saves and multiplayer agree for free ([ADR 0006](../adr/0006-pure-deterministic-generators.md)) |
| Galaxy | One Seed, per-Sector integer hash, density from disc, bulge and arms | Every star is visitable; nothing stored |
| Real stars | Only through the `StarCatalog` data-pack seam | Catalog licences clash with MIT ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)) |
| Star System placement | Constraint-first with bounded seeded retries, then fill | Art direction (a moon filling the sky) without breaking determinism |
| Surface | `ISurface`: node-based, one plug-in per body (implementations in Procedural), same data feeds render, physics and gameplay, including the liquid layer | Visuals and collision can never disagree |
| Travel between scales | Zone re-parenting. Warp, jump and travel between Galaxies are game features built on `Universe.Travel` | The engine supplies the mechanism, not the fiction |

## Goals and non-goals

- Millimetre precision where a player stands, on any body, with no seams.
- Any Star System regenerates from `(sector, index)` alone. No stored Universe.
- Non-goals: n-body gravity, real catalogs in the repository, physics here, a built-in warp drive.

## Design

### Universe Position and the precision budget

A `UniversePosition` names a Reference Frame and a `double3` offset in it. Adding or comparing two of them walks both chains to the common ancestor, subtracts there in double, and only then narrows to float.

| Scale | Frame | Unit | Spacing of the offset | Use |
| --- | --- | --- | --- | --- |
| Galaxy | Sector (`long3`, 8 ly) + `double3` | m | ~8 m at the edge | Star placement, sky queries |
| Star System | Star barycentre, inertial | m | ~30 µm at 1 AU, ~1 mm at Neptune | Rails, ship navigation |
| Orbital Body | Body-fixed (rotates with body) | m | sub-µm at 10,000 km | Surface Zones, buildings |
| Zone | Zone origin | m, `float` | ~0.06 mm at 1 km, ~1 mm at 10 km | Physics, animation, render offsets |

Float spacing: [large-worlds.md](../research/large-worlds.md#1-coordinates). `int64` Sectors reach about 7e19 ly, enough for many Galaxies. The Sector edge is a save-format constant (`GenVersion`).

### Reference Frame chain and conversion costs

A `ReferenceFrame` holds a parent id, a `double3` translation, a `doubleQuat` rotation and (for moving frames) a `double3` velocity and angular velocity. The chain, top down: **Universe root** (places each Galaxy; travel between Galaxies is a game-level feature on `Universe.Travel`), Galaxy, Star System, planet inertial, moon inertial, body-fixed, Zone. A ship is a frame under the inertial frame it flies in. The Sector is the coarsest step of a Universe Position, not a frame. The Authority refreshes all Rails-driven frames once per tick and caches them. A conversion inside one Star System is at most five rotate-and-translate steps (~100 flops). Rules: compose from the nearer frame upward and never through the Galaxy or Universe root; each Zone caches its `Zone ← body-fixed` transform, so per-entity conversion stays one transform.

### Zones

A Zone is a Reference Frame with a float origin, a physics scene and a set of entities. The Authority owns them; clients mirror them.

| Rule | Default |
| --- | --- |
| Shape | Sphere, 2 km core radius plus 1 km margin for physics and streaming |
| Frame | Surface Zones: body-fixed. Space Zones: the body's inertial frame or a ship's frame |
| Create / join | An entity outside every core makes a new Zone centred on it; inside a core it joins that Zone |
| Rebase | Origin moves to the entities' centroid when it drifts 1 km, at one fixed point in the tick. Holds: bodies stay within 3 km, where single-precision Jolt is stable ([physics.md](physics.md#scenes-zones-and-rebasing)) |
| Split | When two groups are more than 4 km apart, each gets its own Zone |
| Merge | When two Zones' cores are less than 2 km apart and their frames match |
| Retire | A Zone with no player and no awake entity for 30 s is serialised and frozen |

The 2 km / 4 km gap is hysteresis, so players walking apart do not thrash. Players on different bodies are in different Zones with different frame chains; the Authority runs Zones in parallel on the `Simulation` scheduler, one owner per Zone per tick ([threading.md](threading.md)). Cross-Zone interaction goes through Universe Positions.

### Rails

An Orbital Body stores `(parent, a, e, i, Ω, ω, M0, epoch)`, rotation period, axial tilt and rotation phase. Position is a pure function of Universe Time: `M = M0 + n(t − t0)`, Newton on Kepler's equation (start `E=M` for `e<0.8`, else π; tolerance 1e-12; max 8 iterations; hyperbolic variant for `e>1`), then perifocal to parent frame. Nesting handles moons: a moon is Kepler around its parent body, that body Kepler around the star. Nothing is simulated, so a moon does not feel its parent physically.

- **Universe Time** is `double` seconds since the Universe epoch, owned by the Authority and replicated. Warp scales its rate. Warp above 1x is allowed only when no Zone holds simulated bodies that need real time.
- Rails use Core's exact trig ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); the result drives gravity and rendering, so it must agree across machines.
- **Rotation**: body-fixed angle `= phase + 2πt/period` about the tilted axis. **Tidal lock** is a per-body flag that sets the rotation period to the orbital period (same face to the parent).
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

An Orbital Body is Rails, mass and radius, an `ISurface`, an optional `IAtmosphere`, and a `GravityField` (mass, radius). `ISurface` is created from a Recipe by a Generator and is pure ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); the built-in kinds live in `CaelithasEngine.Procedural`. It speaks in cube-sphere nodes `NodeId(face, level, x, y)`: a **Surface Chunk** is the data for one node id at one Detail Level, and voxel and gas Surfaces map their own structures onto the same ids.

| `ISurface` provides | For | Notes |
| --- | --- | --- |
| `Bounds(NodeId)` | Renderer, streaming | Height range and bounding sphere, cheap |
| `Estimate(NodeId)` | Far Detail Levels | Mean height, albedo, water fraction without full generation |
| `Build(NodeId, DetailLevel, ref NodeBuffer)` | Renderer | Height tiles (65×65 + border) for terrain, voxel meshes, a volume descriptor for gas. Writes into a caller-owned buffer |
| `BuildCollision(NodeId, ref CollisionBuffer)` | Physics | Same samples and positions as the render node. Heightfield or mesh, plus per-triangle `MaterialId` |
| `Sample(direction, ref SurfaceSample)` | Gameplay, audio, pathfinding | Height, normal, material, water depth, slope. Pure, thread-safe |
| `Liquid` | Rendering, physics, audio | The liquid layer: sea level and water bodies (lakes, rivers as level plus extent), liquid kind, wave parameters. One source for water rendering, buoyancy and underwater audio |
| `Scatter` hooks | Procedural | Biome and density per node ([procedural.md](procedural.md)) |

Detail Levels are node levels; neighbours differ by at most 1, with geomorphing in the shader ([rendering.md](rendering.md)). Noise is sampled by unit-sphere direction in double and emitted as float relative to a node origin. The Generation scheduler runs `Build` nearest first (paused when the Authority falls behind). Collision Chunks within a Zone's core have top priority, and an entity waits "pending" until its collision exists. Gas bodies return no collision; physics treats them as a deep Atmosphere.

### Atmosphere seam

`IAtmosphere` is a small pure description: `AtmosphereDesc` (top radius, scale heights, Rayleigh, Mie and ozone coefficients, sea-level density, temperature, speed of sound), `Density(altitude)` and `Wind(position, time)`. Rendering turns it into scattering tables, physics reads density for drag and lift, audio reads speed of sound and density, so the horizon, the drag and the muffling agree. Weather is a pure function of seed and Universe Time, so it costs no bandwidth.

### Travel between scales

- **Leaving a body**: above the Atmosphere top (or 100 km for airless bodies) the Zone's frame changes from body-fixed to the body's inertial frame, with velocity converted by `ω × r`. Beyond the body's sphere of influence (Laplace, `a·(m/M)^(2/5)`) it re-parents to the Star System frame.
- **Between stars and Galaxies**: `Universe.Travel(zone, target)` is the one mechanism. It pre-generates the destination Star System and its nearest Surface Chunks on the Generation scheduler, then re-parents the Zone. A game implements warp, jump gates or a slow cruise on top; Sky Objects update because the observer's Universe Position changed.
- **Landing** is the reverse; the Zone picks the body-fixed frame when inside the Atmosphere top.

### What the renderer and physics consume

| Consumer | Reads |
| --- | --- |
| Rendering | Frame chain (camera-relative offsets in double), Sky Object queries, `Bounds`/`Estimate`/`Build` per node, `Liquid`, `AtmosphereDesc`, body positions and rotations |
| Physics | Zone frames, `BuildCollision`, `Sample`, `Liquid`, `GravityField`, `Density`/`Wind` |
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

Editor views: Zones, frame chain, Rails paths and sphere of influence, Sky Object Sectors, node quadtree, unmet constraints.

Tests: golden hashes for Sectors and Star Systems per `GenVersion`; Kepler round trip with exact trig on every CI OS; a frame-conversion property test (round trip under 1 µm inside a Star System); a Zone create/split/merge/rebase script; constraint satisfaction over 10,000 seeds (target above 95%); allocation tests on `Sample` and frame conversion.

## Open questions

- Is an 8 ly Sector the best size? Measure Sky Object query cost.
- Does the Atmosphere need a per-node override (cave, interior), or is a Zone-level one enough?
- Can the sphere-of-influence handoff avoid velocity discontinuities for fast ships?
- How should a Zone cover a kilometre-long ship that straddles the core radius?

## Sources

[large-worlds.md](../research/large-worlds.md) sections 1, 3, 4, 5, 6 · [ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md) · [ADR 0015](../adr/0015-jolt-without-a-physics-seam.md) · [Kepler's equation](https://en.wikipedia.org/wiki/Kepler%27s_equation) · [UE5 large world coordinates](https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5)
