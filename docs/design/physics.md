# Physics

Status: scene, ground, fixed things, bodies a game moves, Characters (M4, B3) and Long Bodies (B9) built; the rest designed · Packages: `CaelithasEngine.Physics` (headless; depends on Universe; Jolt through BRUTAL, single precision)

Physics gives a game one Jolt scene per Zone, a character controller that works on a spherical Orbital Body, a simple flight model, and Vehicles and Mounts that share one Seat model. Generated machines and creatures arrive with their physics data attached. Orbital Bodies are never simulated here: they move on Rails, and physics only reads where they are.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Engine | Jolt used directly, no seam ([ADR 0015](../adr/0015-jolt-without-a-physics-seam.md)) | One real adapter |
| Precision | Single: BRUTAL ships only a single-precision build, not cross-platform deterministic. Never positions beyond a Zone | Zones keep floats near their origin ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)) |
| Scenes | One `PhysicsSystem` per Zone | Players on different bodies simulate at once |
| Origin shift | `SetPosition` on every body, static Surface Chunks included, then one `OptimizeBroadPhase`, between steps | Jolt has no shift API; 0.15 ms for 700 bodies (M2 spike) |
| Gravity | Jolt's own gravity is zero; we apply a field per body from the nearest 1-2 Orbital Bodies | Spherical, varies across a body |
| Character | `CharacterVirtual` with a per-step up vector | Works on a sphere, rides moving ground |
| Collision ground | A `MeshShape` a Surface Chunk, a body each, at one level for the whole body (`CubeSphere.ContactLevel`), from exact ground only | What Scatter stands on and terrain draws near the eye; no catching at borders ([spike 3](../plans/m4-bodies-in-motion.md#spikes)) |
| Optional | No Feature makes a scene, and `UseGameDefaults()` has none. Rules such as falling damage stay the game's | A game without bodies pays nothing |
| Layers | A thing is on layers, a Character asks for some; both go into Jolt's own table | No call into C# for each contact, and none for NativeAOT to drop |
| Flight | Per-surface lift and drag tables, density from the Atmosphere, `Realism` slider 0..1 | Simple, robust, tunable arcade to sim |
| Vehicles and Mounts | Rigid body plus pure force functions, one Seat model | One prediction path |
| Generated content | Generators return a `PhysicsDescription` (a Physics type) with their mesh; Procedural depends on Physics | Mass, hulls, wheels and wings are never guessed afterwards |
| Prediction | Fixed 60 Hz steps (decided; two per 30 Hz tick); vehicle steps are pure functions outside the character step | Same code on client and Authority ([networking.md](networking.md)) |
| Orbital bodies | Kinematic, driven by Rails. Unattended ships in orbit go back on Rails | Float velocities lose precision at orbital speed |

## Goals and non-goals

- Walk, drive, sail, fly and ride across body-sized Surfaces without float jitter.
- Same step code on client and Authority, with replay correction.
- Non-goals: n-body or orbital physics in Jolt, a swappable physics backend, bit-exact cross-machine determinism, soft-body flight models.

## Design

### Scenes, Zones and rebasing

Each Zone ([universe-frames.md](universe-frames.md#zones)) owns one Jolt `PhysicsSystem`, stepped on the `Simulation` scheduler by the Authority thread that owns the Zone. Rebase: when a Zone's origin moves, the owner thread calls `SetPosition(…, DontActivate)` on every body through the no-lock body interface, static Surface Chunk bodies included, then `OptimizeBroadPhase` once, between steps. The M2 Jolt spike measured 0.15 ms for 500 dynamic and 200 static bodies, a first step 1.2x the median, no managed allocations, and rotations, velocities and sleep unchanged ([result](../plans/m2-slices.md#1b-spike-jolt-rebasing)). Without the optimize call, Jolt rebuilds the bloated tree one layer per step: queries stay up to 10x slower for about 10 steps, and the first step is up to 3x the median. Statics are shifted, never rebuilt: their shapes are relative to the chunk origin, and rebuilding 200 meshes took 23 ms. O(bodies) holds with the broadphase counted (0.7 ms at 2,200 bodies). The 1 km rebase holds: bodies stay within about 3 km, where the spike lost 0.34% of a 1 m/s motion and 2.5% of a 5 cm/s creep; slow creep lost 12% at 5 km, and a box stack fell at 100 km. A Zone's frame has a double velocity that physics tracks outside Jolt, so bodies hold small relative velocities (a ship in orbit sits in a Zone moving with it). Merging Zones converts velocities by the difference of frame velocities and the `ω × r` term for rotating frames. Size Jolt body, constraint and contact budgets from a 500-awake-body Zone (to measure).

### Gravity from nearby bodies

At tick start the Universe supplies each Zone the one or two Orbital Bodies with the strongest pull (usually parent body plus moon or star), as position in Zone space (double to float), mass and radius. For each awake body physics adds `m·g`, `g = GM/r²`, with `r` clamped to the body radius inside the Surface. Gravity direction is toward the body centre. Across a Zone's 4 km core diameter on a 6,000 km body "up" differs by only about 0.0007 rad (0.04°), so on large bodies a Zone-wide constant gravity vector is the default fast path (used when the Zone radius is under 0.1% of the body radius), while each character still takes its own radial up. Radial gravity matters on small bodies (a 10 km asteroid differs by radians). Other bodies are ignored (no n-body).

### Character controller

One `CharacterVirtual` per character, advanced in the shared fixed step. Each step sets up-direction to local radial up, applies gravity, uses stick-to-floor and slope limits, and reads the ground body's velocity so characters ride Vehicles, rafts and rotating ship interiors. Orientation is relative to local up, so walking around a body needs no special case. What is built is in [characters.md](characters.md). Seats take a character out of the controller (disabled while seated; pose follows the Seat anchor). Characters push dynamic bodies through impulses, with a mass cap.

### Flight model

An aircraft is a rigid body plus `AeroSurface` entries (wings, flaps, stabilisers, fuselage, rotors). Per surface per step: relative air velocity `v` = body velocity at the surface minus `Wind`; angle of attack from the surface normal; `CL(α)` and `CD(α)` come from 16-sample tables with a soft stall; dynamic pressure `q = ½ρv²` with `ρ = Atmosphere.Density(altitude)`; force `q·S·C` applied at the surface point, so moments come out of geometry. Control surfaces rotate the surface normal by deflection. Thrust: props and jets scale with density (`ρ^0.7`), rockets do not. Because density goes to zero in vacuum, the same model flies a spacecraft with no special case; spacecraft add thrusters and reaction wheels.

`Realism` (0 arcade to 1 sim) blends: auto-leveling and yaw damping torques, stall softening, pitch assist, and a force limit of `k·m·g` per surface that keeps explicit integration stable at high `q`. Default 0.6. Airships use buoyant lift `(ρ_air − ρ_gas)·V·g` in the same loop. All of it is pure functions of `(state, input, environment)`.

### Vehicles, Mounts and the Seat model

| Kind | Mechanism |
| --- | --- |
| Wheeled | Jolt `VehicleConstraint` with `WheeledVehicleController`; Jolt's `WheelSettings`/`WheelSettingsWV` are filled from our engine type `WheelDescription` (radius, suspension, friction, motor and brake links) |
| Boat | Rigid body plus buoyancy sample points (8-32 per hull): force `ρ_w·g·V_submerged` per point from the water height at that point (`ISurface.SampleLiquid` plus the deterministic Gameplay wave sum, not the drawn FFT ocean: [water.md](water.md)), plus drag and rudder |
| Aircraft, airship | The flight model above |
| Spacecraft | Thrusters and RCS in vacuum; aero terms vanish by density |
| Mount | A Long Body (built, [long-bodies.md](long-bodies.md)), told which way and how fast; leg motion is visual only ([animation.md](animation.md)) |

A **Seat** is `(anchor, role, controls, camera, exit points)`: the same type for a driver's chair, a gunner's turret or a saddle. Controls are an Action map the Vehicle or Mount reads. A character in a Seat sends input to the owning entity's pure step instead of its own. How a body gets onto one, sits there and gets off is built, for things too: [seats.md](seats.md). Role, controls and camera come with the first Mount.

### Physics data from Generators

Vehicle and creature Generators ([procedural.md](procedural.md)) return a `PhysicsDescription` next to their mesh: mass and inertia (computed from colliders and material densities), colliders (boxes, capsules and convex hulls of at most 64 vertices, from a simplified mesh and never the render mesh), wheels, `AeroSurface` list, buoyancy points, thrusters and Seats. It is part of the Recipe's output, so it caches and golden-tests with the visual ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). A creature's gait table (speed to stride, turn rate) lives there too.

### Prediction and fixed step

Physics steps at a fixed 60 Hz (two steps per default 30 Hz Authority tick); the Zone step order is fixed: apply inputs, character steps, vehicle and mount force functions, Jolt step, collect contacts. Vehicle and mount steps are separate pure functions dispatched outside the character step, so no branch sits in the hot path. The client predicts only the local character and the occupied Vehicle or Mount, replays pending inputs after each correction and smooths small errors; bit-exactness across machines is not required, since the Authority corrects. The client runs a private prediction scene with those entities and the static collision Chunks; replicated other bodies enter as kinematic from interpolated poses. Parameters that change forces (for example `Realism`, a Vehicle's loaded mass) arrive before the state that uses them.

### Queries

Built: `PhysicsScene.CastSphere` ([follow-camera.md](follow-camera.md#casting-a-ball)). Designed: `Raycast`, `ShapeCast`, `Overlap` and `GroundHeight`, all in Zone space with a `LayerMask`, run on the owner of that scene: the Authority for simulation, the client's prediction scene for camera and audio. Audio ([audio.md](audio.md)) queries the client scene on the main thread through `RayMaterials(Span<Hit>)`, which returns every crossed `MaterialId` so Audio can sum losses; default budget 32 Emitters at about 5 Hz each, sharing nearby traces. Pathfinding reads `ISurface.Sample` rather than physics.

### Simulation tiers

| Tier | When | Rate |
| --- | --- | --- |
| Active | Zone has a player or a body inside a player's Interest | 60 Hz |
| Idle | Awake bodies, no player nearby (an unseen Zone still runs) | 15 Hz, coarse contacts |
| Dormant | No player and no dynamic body awake for 30 s | Frozen and serialised; Jolt sleeping inside Zones |

A Zone empty of players and dynamic bodies sleeps; any other unseen Zone runs the Idle tier, as [networking.md](networking.md) assumes. Parked Vehicles sleep. Collision Chunks are requested only inside Active Zones; the entity waits "pending" until its Chunk arrives ([universe.md](universe.md#orbital-body-and-the-surface-seam)).

## API sketch

```csharp
var zone = universe.Zones.CreateAt(spawn);
var scene = physics.SceneOf(zone);

var plane = scene.Spawn(Vehicles.Biplane(recipe), spawn.Above(20));      // PhysicsDescription from the Generator
plane.Flight.Realism = 0.4f;                                            // arcade to sim
character.Sit(plane.Seats.Pilot);                                       // controls now drive the plane

var hit = scene.Raycast(eye, forward, 100f, Layers.Solid);
float ground = scene.GroundHeight(character.Position);
Span<RayHit> crossed = stackalloc RayHit[8];
int n = scene.RayMaterials(listener, emitter, crossed);                 // audio occlusion
```

## Gotchas we design around

- No automatic origin shift in Jolt: our rebase moves everything at one fixed point, with a test that compares before and after poses to half an ULP of the new coordinate (0.06 mm under 2 km, 0.12 mm to 4 km). Removing and re-adding bodies instead also works, but loses activation and contact caches and allocates a managed `BodyAddBatch`.
- Float velocities at orbital speed lose precision: Zone frames carry the big velocity in double, Jolt holds relative velocity.
- Explicit aero forces blow up at high dynamic pressure: per-surface force limit and angular damping floor.
- Collision from another sampler makes wheels sink: collision comes from the same `ISurface` data as the render node.
- Different `PhysicsSystem` allocator or defines between BRUTAL and our build break saves: pin one binary and check on start (`Jolt.VerifyJoltVersionID`, and `Jolt.GetConfigurationString` starts with "Single precision"). Without `JPH_CROSS_PLATFORM_DETERMINISTIC`, Windows and Linux may step differently; the Authority corrects.
- Character on a rotating ship interior drifts: use the ground body's velocity and a fixed reference step.
- Jolt's own worker threads can fight engine workers: see open questions.
- BRUTAL's Jolt `Managed*` callback classes (filters, listeners) find overrides by reflection. Under NativeAOT a subclass is a trim warning, and with the warning ignored the callback is silently never called. Each subclass needs `[DynamicDependency(All, typeof(...))]` and a targeted suppression, pinned by a NativeAOT test that the callback fires ([ADR 0009](../adr/0009-aot-and-trimming-first.md#m0-spike-result)). So far nothing uses one: layers are bits in Jolt's table (`ObjectLayers`), and what a Character met is read from it afterwards.
- Every handle of the binding carries a reference of its own, created ones too: dispose it once, never `AddRef` it (checked with `GetRefCount`, 2026.10.4). Both spikes leaked every shape that way.

## Debug Views and tests

Debug Views: collision shapes, contacts, Zone bodies and sleep state, gravity vectors and the contributing bodies, aero forces per surface, buoyancy points, wheel contacts, prediction error per entity, physics tier per Zone.

Tests: rebase invariance (pose before and after), a character circling a body of 1,000 km radius, aircraft trim scripts (level flight at three altitudes and densities), buoyancy float and sink, Vehicle replay against the Authority with injected lag and loss, zero-allocation checks on the Zone step, golden hashes for `PhysicsDescription` of built-in Generators, and a bench for the Jolt step at 500 awake bodies.

## Open questions

- Jolt job system versus engine workers: use Jolt's own pool with a core share carved from `Simulation`, run Jolt single-threaded and parallelise across Zones, or plug a custom job system (can BRUTAL's binding expose one)? Measure oversubscription with both an Authority and client in one process.
- Should the prediction scene include nearby dynamic bodies as dynamic, not kinematic?
- Can a kilometre-scale ship share one Zone with a surface Zone, or does it need its own frame?
- What is the cost and accuracy of state-vector to Kepler elements for ships that go back on Rails?

## Sources

[large-worlds.md](../research/large-worlds.md) sections 1 and 6 · [jolt-rebasing.md](../research/jolt-rebasing.md) · [networking-and-architecture.md](../research/networking-and-architecture.md) · [ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0015](../adr/0015-jolt-without-a-physics-seam.md) · [Jolt architecture](https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md)
