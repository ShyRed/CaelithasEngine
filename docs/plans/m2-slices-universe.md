# M2 slices: Universe

Status: all done (slices 3 to 6) · Slices 3 to 6 of the [M2 plan](m2-a-world-to-stand-on.md). Other slices: 1a to 2 in [m2-slices.md](m2-slices.md), 7 to 8b in [m2-slices-assets.md](m2-slices-assets.md), 9 to 11 in [m2-slices-import.md](m2-slices-import.md), 12 to 16 in [m2-slices-rendering.md](m2-slices-rendering.md), and 17 to 20 in [m2-slices-sky.md](m2-slices-sky.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 3. Positions, time and frames

- In `Universe`, headless:
  - `UniverseTime`: `long` microseconds, owned by the Authority, with a time-warp rate.
  - `UniversePosition`: a frame id plus `double3`, with a `long3` Sector at galaxy scale.
  - The Reference Frame chain: root, Galaxy, Star System, planet inertial, moon inertial, body-fixed, then Zone. Conversions are composed from the nearer frame and cached per Tick.
  - Zones: create, rebase at 1 km drift, split, merge and retire, with no physics. A Zone is its origin and its members.
- Creates `tests/CaelithasEngine.Universe.Tests`.
- Measured:
  - a frame round trip under 1 µm;
  - frame conversion allocates nothing;
  - a Zone script test;
  - conversion cost per Tick for 1,000 entities, in Bench.
- Research first: how Kitten Space Agency and Kerbal Space Program document their frame chains; the ICRF and body-fixed rotation conventions (IAU WGCCRE).

**Result:** in `Universe`, headless, recorded in [universe-frames.md](../design/universe-frames.md): `UniverseTime` (`long` µs, `PhaseOf` reduces in integers) and `UniverseClock` (integer warp, rounded down once per warp segment); `UniversePosition` with a `long3` Sector offset from the Sector's centre; `ReferenceFrames` with `FramePlacement`, `FrameTransform` and `Spin` (IAU pole and prime meridian, `Spin.FromPole`); `Zones` with `ZoneRules` and `ZoneEvent`s. A conversion turns into the common ancestor's axes, adds the offset there and turns out, and Sectors add as integers. [Research](../research/reference-frames.md): neither game publishes its frame chain; KSP's UT is a `double`, its axes fix every pole to one "up", and its thresholds were tuned down after drift; the IAU's `Rz(W)·Rx(90°−δ0)·Rz(90°+α0)` is checked by a test (pole to +z, W = 0 puts the meridian at the node). Merge is read as nearest members under 2 km, which keeps the 2 km / 4 km hysteresis (core distances would merge a fresh split straight back). Also fixed: DetMath's tables were span properties, which allocate on every read in Debug builds.

- **Measured:** round trips between frames whose common ancestor is within 1e9 m, with random rotations on every frame, lose at most 0.42 µm over 200,000 chains through planet and moon frames, a Zone in open space and a Star System in the next Sector. The planet and moon frames alone lose 0.34 µm: 1.2 µm before rotation matrices were built in double-double, 0.26 µm with compensated dot products as well, at 12 times the cost. Converting a Zone-on-planet point to a Zone on its moon is bit-identical wherever the Star System sits. A body turns exactly once per period even after 27,000 years. Frame update and conversion, and a steady Zone `Update` with rebases, allocate nothing. The Zone script (create, retire after exactly 900 Ticks with each member's position handed back, rebase at 1 km, split past 4 km, merge under 2 km) and a property test over random walks pass. A Zone at 1 AU rebases 20,000 times without drift. A golden hash of 2,000 conversions is pinned on Windows for CI's Linux run. Bench (Ryzen 7 9800X3D): a Tick of 1,000 entities across that chain, frames turned and pair composed, 2.45 µs; converting each position alone, 9.2 µs. Not done: frame velocities and angular velocities, ship frames, a Universe Feature that ticks the clock, frames and Zones on the Authority, and the warp-allowed rule.

### 4. Rails

- In `Universe`:
  - `KeplerSolver`: Danby's quartic with a start of `M + 0.85e·sign(sin M)`, `|dE| < 1e-12`, a cap of 12 iterations and a bisection fallback. A hyperbolic branch starts from `asinh`. It rejects `0.999 < e < 1.001`. Budget: under 200 ns per body, in Bench.
  - Physical or pinned orbits, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md). A physical orbit takes masses and semi-major axis, and Kepler's third law gives the period. A pinned orbit states its period and size directly. Both are pure functions of Universe Time.
  - Body rotation, axial tilt and tidal lock.
  - The local altitude and azimuth of the sun and moon from a surface point.
  - The moon phase angle.
  - A rise search: find a place and time where the moon rises a set time before the sun.
- Measured:
  - the Kepler residual under 1e-14 over `e` from 0 to 0.999;
  - a hash of 1e5 positions equal on every CI OS;
  - energy conserved to 1e-12 over 1,000 years;
  - an equatorial zero-tilt sunrise at a quarter day ± 2 min;
  - the rise search lands within 1e-4° of the horizon, for a physical and a pinned orbit.
- Research first: check the JPL approximate-positions terms of use before using them as golden orbits; refraction and the sun's semi-diameter in the rise condition.

**Result:** in `Universe` (namespace `CaelithasEngine.Universe.Rails`), headless, recorded in [universe-rails.md](../design/universe-rails.md): `KeplerSolver` (Danby, clamped start, safeguarded by a bracket, hyperbolic from `asinh`, refuses `0.999 < e < 1.001`); `Orbit.Physical` / `Orbit.Pinned` with `OrbitElements` and `OrbitState`, a pinned orbit's `μ` derived from its period; `Spin.FromOrbit` (axial tilt, equinox at the orbit's node) and `Spin.TidallyLocked`; `HomeSky` with `At` (altitude, azimuth, angular radius), `MoonPhaseAngle`, `TryFindRise` and `TryFindMoonriseBeforeSunrise` (`RisePlan`). [Research](../research/rails.md): JPL's approximate elements state no licence; as facts with attribution they serve as test data, here the Earth–Moon barycentre's sidereal year. USNO's rise is the upper limb with 34′ of refraction; Danby's 0.85 start needed bisection in 38% of solves at `e = 0.5` until steps out of the bracket halved it instead.

- **Measured:** Kepler residual under 1e-14 for `e` from 0 to 0.999 (2.2 to 3.8 steps on average, at most 9, no bisection), and hyperbolic under 1e-14 of `M`. A hash of 1e5 positions over 1,000 random physical and pinned orbits is pinned on Windows for CI's Linux run. Energy holds to 1e-12 over 1,000 years, physical and pinned, for `e` up to 0.998; above that measuring `v²/2 − μ/r` itself costs about 1e-15 (1 + e)/(1 − e), 2e-12 at 0.999, which is the bound there (measured 7.9e-13). That took a fix after CI caught 1.1e-12 at `e` = 0.992: `cos E − e` and `1 − e cos E` cancelled near periapsis, costing up to 3.4e-10 at 0.999; they now use `1 − e` and `1 − cos E = sin²E / (1 + cos E)`, and the test samples periapsis on purpose. A physical orbit from JPL's `a` gives the sidereal year within 0.005 d. An equatorial zero-tilt sunrise on an airless body comes 1.06 min before a quarter day, within the ± 2 min; with 34′ of refraction it comes 3.3 min before, as the limb and refraction predict, and a second row checks that. The rise search puts both limbs within 3e-9° of the horizon and the lead within 10 µs, for a physical moon and the sample's pinned 5° moon, from 20 starts 11 days apart and for leads from 5 min to 23 h 40 min: it unwraps the moonrise-to-sunrise gap, which wraps by a day once a synodic month, after review found plans missed across the wrap; that moon is a 2% crescent at 45 minutes before sunrise (the physical one under 1%). A locked moon keeps its face to 1e-9 rad on a circle and within its libration on our moon's eccentricity. Rails placing frames, a sky read and conversions in a Tick allocate nothing. Bench (Ryzen 7 9800X3D): 70 ns a solve (`Universe.Kepler`), 107 ns a body (`Universe.OrbitPosition`), 2.4 ms a rise search (`Universe.RiseSearch`). Not done: a Universe Feature that places frames each Tick, barycentres, more than one moon or planets in the home sky, refraction scaled by pressure, hyperbolic Rails.

### 5. Star System generation

- A stellar population module, shared with slice 6:
  - Kroupa IMF with lifetime weighting and giants;
  - Eker 2018 mass–luminosity, radius and temperature relations.
- `StarSystemGenerator` from `(star id, GenVersion, SystemBrief)`:
  - Kopparapu habitable zone.
  - Planets spaced 10 to 20 mutual Hill radii apart.
  - Moons between the Roche limit and 0.4 Hill radii.
- Pins, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md): `SystemBrief` can pin any derived value, such as a moon's apparent size, orbital period, inclination, a body's day length or tilt. A pinned value wins.
- Constraint checks: Roche limit, Hill stability, a moon's period against the body's sidereal day (so it rises in the east), and the habitable zone. Each result says the check held, or names the pin that broke it. A game decides which broken checks are errors.
- `SkyFeature(Home, Moon, size)`: physically the moon can reach 2°–4°. The sample's Recipe pins about 5° and our moon's sidereal period of 27.3 days, and accepts the Roche and Hill checks it breaks. Up to 16 seeded attempts per constraint, then the unmet constraint is reported.
- Measured:
  - a golden Star System hash per `GenVersion`;
  - the constraints hold for at least 95% of 10,000 seeds, for a physical Recipe and for the sample's pinned one (a `Slow` test);
  - a golden hash for each of those two Recipes;
  - generation time per system, in Bench.
- Updates [universe.md](../design/universe.md) (pins, constraint checks, the physical moon range) and [sample-game.md](../design/sample-game.md) (pre-dawn moonrise).
- Research first: check Kopparapu's coefficients and the tidal-locking timescale formula (Gladman 1996) at their sources; how other engines and tools with procedural systems (Space Engine, Universe Sandbox) let authors override physics.

**Result:** in `Universe`, headless, recorded in [universe-systems.md](../design/universe-systems.md): `MainSequence` (Eker 2018, breaks blended over ±0.01 to ±0.06 dex so luminosity and radius never fall), `StellarPopulation` (Kroupa masses, ages over 10 Gyr giving giants, white dwarfs and remnants), `HabitableZone` (Kopparapu's erratum), `StarId.SeedIn`, and `StarSystemGenerator` with `SystemBrief` (15 Pins, `HabitableHome`, `SkyFeature`) and `ConstraintResult`s that hold, name a Pin whose derived value would let them hold, or are unmet after 16 attempts per check; `StarSystem.HomeSky` feeds slice 4's Rise Search. [Research](../research/star-systems.md): the published Kopparapu coefficients were corrected by an erratum (ApJ 770, 82), whose Sun edges are 0.98 and 1.69 AU; Gladman's formula and Domingos' 0.49 Hill radii are checked only at secondary sources; SpaceEngine lets a stated value win and derives the rest, as ADR 0023 does.

- **Measured:** over 10,000 sun-like stars (0.85 to 1.15 M☉), every check holds for 100% of Star Systems with the physical Recipe (a 2.5° Sky Feature) and the sample's pinned one (5°, 27.3 days, 24-hour day), whose Pins break no check. Over main-sequence stars of every mass, the physical Recipe holds for 12%: 0.4% below 0.5 M☉ and 51% from 0.5 to 0.85, because a home in the zone of a K or M dwarf is tidally locked and the moon outruns its day; 100% from 0.85 to 1.5; 39% above, where the zone is not modelled. The sample's holds for 99.5%. Around sun-like stars, physical values hold up to 5°, 99.86% at 6° and 92.6% at 8°, where the moon outruns a 10-hour day; Roche and Hill never fail, so the 2°–4° above is not where these checks stop. What limits a large physical moon is tides: the planet's despin time by its moon scales as θ^−6, 0.15 Gyr at 1°, and no check covers it yet. The sample's 5° moon would circle in about a day, so its pinned orbit carries a gravitational parameter 400 to 4,000 times smaller than the home's mass gives. The Sun from `MainSequence` is within 3%; 200,000 population samples match the model per mass band and stage; golden hashes pin the Star System without a Brief and both Recipes. Bench (Ryzen 7 9800X3D): 14 µs a Star System (`Universe.StarSystem`), 9.7 µs pinned (`Universe.StarSystemPinned`), 12.8 KB allocated per Star System, working list included. Not done: a check for the planet despun by its moon, `Conjunction` and rings, Pins for other bodies, binary stars.

### 6. Galaxy and sky query

- `GalaxyGenerator`:
  - **Sectors:** 8 ly cubes, seeded by `hash64`.
  - **Density:** an exponential disk plus a bulge, with spiral arms as a density modulation, as [universe.md](../design/universe.md) designs.
  - **Counts:** Poisson per Sector.
  - **Population:** slice 5's stellar population module.
- `GalaxySky.Query(position, magLimit, Span<SkyObject>)`:
  - applies a bolometric correction and extinction;
  - turns far Sectors into glow tiles;
  - takes Recipe parameters for star density, magnitude limit and glow strength, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md), so a game can ask for a richer sky than the physical one;
  - stores each star in 16 bytes: direction, log flux at the observer and colour index. [universe.md](../design/universe.md) said absolute magnitude, so this slice updates it.
- An offline 64-entry blackbody-to-linear-colour table, from CIE 1931 and Planck's law, with a test that regenerates it.
- Measured:
  - golden Sector hashes;
  - with physical parameters, the all-sky count to magnitude 6.5 is within ±20% of 9,100;
  - 5,772 K comes out near white and 3,000 K red-dominant;
  - a 1e6-sample IMF histogram is within 1% of Kroupa's segment masses;
  - a query takes under 1 ms, in Bench.
- Answers ([universe.md](../design/universe.md#open-questions)): is 8 ly the right Sector size? Measure the query cost.
- Research first: Milky Way disk and bulge scale lengths and heights from a primary survey paper; a simple dust model for extinction along the disk.

**Result:** in `Universe`, headless, recorded in [universe-galaxy.md](../design/universe-galaxy.md): `GalaxyShape.MilkyWay`, `GalaxyGenerator` (Version 1), `StarTiers` (28 Tiers, Sector Blocks of 1 to 1,024 Sectors), `Photometry`, `BlackbodyColour`, and `GalaxySky` with `SkyParameters`, 16-byte `SkyObject`s in log₁₀ lux and 1,536 glow tiles. A Star Id's index now names its Star Tier, so `StarSystemGenerator` went to Version 2, and giants last 15% of the main-sequence life, not 10%. [Research](../research/galaxy-and-sky.md): Gaia's 0.081 main-sequence stars per pc³; the CIE's tables are CC BY-SA, so the colours use Wyman's fit.

- **Measured:** 9,798 stars to 6.5 from the Sun's place (9,712 to 9,916 over five seeds), 45% giants; the giants' share was tuned to this count, so it is no independent check. 5,772 K is within 25% of white and 3,000 K red. Star Tiers match Kroupa per mass band within 1% over a million samples (nightly), and their light matches the population's within 0.002 dex. Bench: 0.23 ms a query from the Sun's place (`Universe.GalaxySky`), 0.96 ms from 190 pc off the centre (`Universe.GalaxySkyInner`), 10.6 ms after a 64-Sector jump, 4.4 µs a Sector, allocating nothing. A new sky's first query: 33 ms at the Sun's place, 142 ms at the centre. The 1 ms holds because each Star Tier keeps its stars until the observer moves away, culled by the least dust any nearby observer sees. The output's length bounds the rest: whole Tiers, brightest first, then `Truncated`; limits stop at magnitude 12. 8 ly Sectors stay: halving or doubling the Blocks made a jump 35% and 5% dearer. Review found a non-finite position hung or poisoned the caches; it is now refused and tested. Not done: a `StarCatalog` pack, binaries, clusters, dust clouds, Tiers refilled on a worker, a glow from outside.
