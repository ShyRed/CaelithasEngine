# Universe Positions, frames, time and Zones

Status: built in M2 slice 3 (no velocities yet) · Package: `CaelithasEngine.Universe` (headless; depends on Core only)

Split out of [universe.md](universe.md), which covers Rails, Galaxies, Star Systems and the Surface and Atmosphere seams. This doc holds the coordinate model every other system stands on: where a thing is, in which Reference Frame, at which Universe Time, and which Zone simulates it. Types: `UniverseTime`, `UniverseClock`, `UniversePosition`, `ReferenceFrames`, `FrameTransform`, `Spin`, `Rotation`, `Zones`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Universe Time | `UniverseTime`: `long` microseconds since the Universe epoch, owned by the Authority; `UniverseClock` advances it per Tick at an integer warp rate | `double` seconds step 3.8 µs after 1,000 years; `long` µs is exact for 292,000 years ([research](../research/orbits-and-star-systems.md)) |
| Angles from time | Reduce in integers first: `PhaseOf(period, epoch)`, then divide | Precision never decays with age |
| Position | `UniversePosition` = Reference Frame id + `double3`. In a Galaxy or the root, plus a `long3` Sector (8 ly edge), offset from the Sector's centre | One double cannot span a Galaxy ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)) |
| Float space | Only inside a Zone or camera-relative | Jolt and GPUs are single precision |
| Frame chain | Universe root → Galaxy → Star System → planet inertial → moon inertial → body-fixed → Zone | Max depth 7 (a Zone on a moon) |
| Conversion | Through the two frames' nearest common ancestor, never the root; Sectors add as integers | Precision depends only on the frames involved |
| Caching | Body-fixed frames turn once per Tick (`Update`); placements apply at once; recent pair transforms are cached | Per-entity conversion is one `FrameTransform` |
| Body rotation | `Spin`: IAU WGCCRE pole, prime meridian W and period; right-hand positive pole | Matches every published body ([research](../research/reference-frames.md)) |
| Zones | Origin + members. 2 km core, 1 km rebase, split above 4 km, merge below 2 km, retire after 30 s idle | Single-precision Jolt stays within 3 km ([jolt-rebasing.md](../research/jolt-rebasing.md)) |

## Universe Time

The Authority owns one `UniverseClock` and replicates its `Now`. `Tick()` adds `ticks × 1,000,000 × warp / tickRate` microseconds since the last warp change, rounded down once, so 30 Hz never drifts. Warp is an integer, 0 to pause. Warp above 1x is allowed only when no Zone holds simulated bodies that need real time; the game enforces that, not the clock. Periods are stored as whole microseconds, so `PhaseOf` gives an exact phase at any age; Rails ([universe-rails.md](universe-rails.md)) and `Spin` both use it.

## Universe Position and the precision budget

A `UniversePosition` names a Reference Frame and a `double3` offset in it. Hold it in the nearest frame. Comparing or subtracting two positions converts one into the other's frame through their common ancestor, in double, and only then narrows to float.

| Scale | Frame | Unit | Spacing of the offset | Use |
| --- | --- | --- | --- | --- |
| Galaxy | Sector (`long3`, 8 ly) + `double3` from its centre | m | 8 m at half an edge | Star placement, sky queries |
| Star System | Star barycentre, inertial | m | ~30 µm at 1 AU, ~1 mm at Neptune | Rails, ship navigation |
| Orbital Body | Body-fixed (rotates with body) | m | ~2 nm at 10,000 km | Surface Zones, buildings |
| Zone | Zone origin | m, `float` | ~0.06 mm at 1 km, ~1 mm at 10 km | Physics, animation, render offsets |

Float spacing: [large-worlds.md](../research/large-worlds.md#1-coordinates). The Sector edge, 8 light-years of 9,460,730,472,580,800 m, is a save-format constant (`UniversePosition.SectorEdge`); `int64` Sectors reach about 7e19 ly. A conversion into a Galaxy or the root returns a whole Sector and an offset within half an edge.

## Reference Frame chain

`ReferenceFrames` holds every frame: its kind, its parent, and its placement there (position, rotation, and a Sector when the parent is a Galaxy or the root). The kinds fix the parents: a Galaxy sits in the root, a Star System in a Galaxy, a body's inertial frame in a Star System or in its planet's inertial frame, a body-fixed frame in its inertial frame, and a Zone in a body-fixed frame (surface), a body inertial frame or a Star System (space). A Galaxy is never rotated in the root, so Sector sums stay exact. A ship is a frame under the inertial frame it flies in (a later slice).

- **Never through the root.** A conversion turns the point into the common ancestor's axes, adds the offset between the two frames there, and turns it into the target's axes. A Zone on a moon and a Zone on its planet meet at the planet's inertial frame, so where the Star System sits never enters the sum; a test checks that the bits do not change when the Star System moves across the Galaxy. Inside a Star System that is at most six steps a side.
- **Precision.** Rotations compose as quaternions, normalised once, and their matrices are built in double-double, orthogonal to an ulp. Round trips between frames whose common ancestor is within 1e9 m lose at most 0.42 µm over 200,000 random chains, which include a Zone in open space and a Star System in the next Sector. The planet and moon frames alone lose 0.34 µm, against 1.2 µm with plainly rounded matrices. Through a Star System frame at 1 AU, double spacing alone costs ~30 µm, which is why positions live in the nearest frame.
- **Cached per Tick.** Each frame keeps its placement as a ready matrix. Rails place moving frames, then `Update(now)` turns every body-fixed frame to Universe Time with `DetMath`. `Place` applies at once. An eight-entry cache keeps recent pair transforms until anything changes.
- **Cost** (Bench, Ryzen 7 9800X3D): one Tick of 1,000 entities from a planet's Zone into its moon's, turning both body-fixed frames, composing the pair and applying it per entity, takes 2.45 µs (`Universe.ConvertTick1000`); converting each Universe Position on its own takes 9.2 µs (`Universe.ConvertEach1000`). Neither allocates.
- **Body-fixed rotation.** `Spin` is the IAU WGCCRE model: the body's +z is its positive pole (right-hand rule) and +x its prime meridian; body-fixed to inertial is `Pole · Rz(W)`, with `W = W0 + 2π · PhaseOf(P, epoch) / P`. `Spin.FromPole(α0, δ0, W0, P, epoch)` builds `Pole = Rz(α0 + 90°) · Rx(90° − δ0)`. A retrograde body flips its pole. Tilt from the orbit and tidal lock are built from the body's orbit ([universe-rails.md](universe-rails.md#rotation-tilt-and-tidal-lock)).
- **Threads.** The Authority thread owns the chain. Workers get `FrameTransform` values.
- **Not yet:** frame velocities and angular velocities, which [physics.md](physics.md) needs to merge moving Zones, and sphere-of-influence handoff ([universe.md](universe.md#travel-between-scales)).

## Zones

A Zone is a Reference Frame with no rotation: an origin in its parent frame and the members simulated around it. The Authority owns them; clients mirror them. `Zones` handles membership and the rules; physics reports each member's Zone-local position and follows the events.

| Rule | Default (`ZoneRules`) |
| --- | --- |
| Shape | 2 km core radius plus 1 km margin for physics and streaming |
| Frame | Surface Zones: body-fixed. Space Zones: a body's inertial frame, a Star System, later a ship's frame |
| Create / join | An entity farther than 2 km from every origin in its frame makes a new Zone centred on it; nearer, it joins the nearest |
| Rebase | The origin moves to the members' centroid once that is 1 km away; event `Rebased` gives the shift. Bodies stay within 3 km, where single-precision Jolt is stable ([physics.md](physics.md#scenes-zones-and-rebasing)) |
| Split | Groups whose nearest members are more than 4 km apart each get a Zone. The biggest group keeps it; between equals, the group with the oldest member |
| Merge | Zones in the same frame whose nearest members are less than 2 km apart merge into the bigger; between equals, the older |
| Retire | A Zone with no player and nothing awake for 30 s, counted in whole Ticks (900 at 30 Hz), retires; an empty Zone retires at once. Its members are handed back to be saved and frozen, each with its Universe Position in the Zone's parent frame |

`Update` runs at one fixed point in the Tick: retire, split, merge (until none is left), rebase. The 2 km / 4 km gap is hysteresis, so players walking apart do not thrash. Members keep their Universe Position through every change (a property test over random walks checks it to 1 µm, with every rule). A rebase or split moves members back by exactly what the origin moved once rounded, so a Zone at 1 AU loses nothing over 20,000 rebases. Players on different bodies are in different Zones with different frame chains. `Zones` and `ReferenceFrames` belong to the Authority thread, and their caches are not thread-safe. Work on Zones in parallel on the `Simulation` scheduler gets `FrameTransform` values, which are immutable copies ([threading.md](threading.md)). Cross-Zone interaction goes through Universe Positions. A steady `Update` allocates nothing. Splitting compares every pair in a Zone, but only once a member is more than 2 km from the origin.

## Sources

[ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [reference-frames.md](../research/reference-frames.md) · [precision-and-rebasing.md](../research/precision-and-rebasing.md) · [jolt-rebasing.md](../research/jolt-rebasing.md) · [orbits-and-star-systems.md](../research/orbits-and-star-systems.md) · [M2 slice 3 result](../plans/m2-slices-universe.md#3-positions-time-and-frames)
