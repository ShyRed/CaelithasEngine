# Rails, rotation and the home sky

Status: built in M2 slice 4 · Package: `CaelithasEngine.Universe` (headless; depends on Core only), namespace `CaelithasEngine.Universe.Rails`

Split out of [universe.md](universe.md), next to [universe-frames.md](universe-frames.md). This doc holds how Orbital Bodies move on Rails, how they turn, and what the home body's sky looks like from its surface. Types: `KeplerSolver`, `Orbit`, `OrbitElements`, `OrbitState`, `Spin.FromOrbit`, `Spin.TidallyLocked`, `HomeSky`, `HorizontalPosition`, `RisePlan`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Kepler solve | Danby's quartic step from `M + 0.85e·sign(sin M)`, safeguarded by a bracket, `|dE| < 1e-12`, at most 12 steps, then bisection. Hyperbolic from `asinh(M/e)`. `0.999 < e < 1.001` refused | Newton from `E = M` fails at `e ≥ 0.99` ([research](../research/orbits-and-star-systems.md)); near `e = 1` no double holds the answer ([research](../research/rails.md)) |
| Orbits | `Orbit.Physical(parentMass, bodyMass, a, elements)` or `Orbit.Pinned(a, period, elements)`, one code path | [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md): physics derives, a Recipe pins |
| Time to angle | Mean anomaly from `UniverseTime.PhaseOf(period, epoch)`, whole microseconds | Precision never decays with age |
| Consistency | `μ` is `(n·a)²·a` with `n = 2π/P`, the `4π²a³/P²` of the period used: a pinned orbit's stated one, a physical one's rounded to a microsecond | Position, velocity and energy agree to rounding |
| Rotation | `Spin.FromOrbit` tilts the pole from the orbit normal, equinox at the orbit's ascending node; `Spin.TidallyLocked` turns once per orbit facing the parent | Seasons and lock follow the Rails, not a second set of numbers |
| Sky | `HomeSky`: sun and moon altitude, azimuth and angular radius from a body-fixed point, from exact topocentric vectors | Parallax and the moon's large size need no formulas |
| Rise | Upper limb on the horizon: `altitude = −semi-diameter − refraction`; refraction 34′ under an Atmosphere, 0 airless | USNO's definition ([research](../research/rails.md)) |
| Rise search | Walk moonrises at longitude 0, unwrap the gap to the next sunrise, then slide west between two moonrises and bisect the longitude | The unwrapped gap is smooth in longitude and passes every lead once a synodic month |

## Kepler solver

`KeplerSolver.Solve(M, e)` returns the eccentric anomaly for `0 ≤ e ≤ 0.999` and the hyperbolic one for `e ≥ 1.001`, and throws in between, and for an open mean anomaly so large that `sinh H` would overflow. A bound solve works on `|M|` reduced to `[0, π]`, where the root lies in `[M, min(M + e, M/(1 − e), π)]`. Danby's start is clamped into that bracket, every step narrows it, and a step that would leave it bisects instead. An open solve brackets `H` in `[0, asinh(|M|/(e − 1))]`. Every transcendental is `DetMath`; `asinh` is built from its `Log`.

Measured (200,000 samples per `e`, half of them within a milliradian of periapsis): 2.2 to 3.8 steps on average, at most 9, and no fall back to bisection. Falling back to a whole bisection whenever a step left the bracket did so in 38% of solves at `e = 0.5`, because the start overshoots near periapsis; halving the bracket and clamping the start to `M/(1 − e)` removed every fallback. Residual under 1e-14 from `e = 0` to 0.999. Bench: 70 ns a solve (`Universe.Kepler`), 107 ns a body for a full position (`Universe.OrbitPosition`), against a 200 ns budget.

## Orbits

An `Orbit` holds the semi-major axis, the period in microseconds, `μ`, whether it is pinned, and `OrbitElements`: eccentricity, inclination, ascending node, argument of periapsis, mean anomaly at an epoch. Angles are in the parent's inertial axes, its xy plane the reference plane. The perifocal basis is built once, so `PositionAt(t)` is one solve and two `DetMath` calls; `StateAt(t)` adds the velocity. Both are relative to the parent's centre: a star sits at its planets' focus, and a moon's orbit is around its planet. Rails place each body's inertial frame every Tick with `frames.Place(frame, FramePlacement.At(orbit.PositionAt(now)))`, then `frames.Update(now)` turns the body-fixed frames.

Near periapsis `cos E − e` and `1 − e cos E` would cancel all but the last digits of `1 − e`, and energy, which multiplies that by `(1 + e)/(1 − e)`, lost up to 3.4e-10 at `e` = 0.999. Both are worked from `1 − e` (exact for `e ≥ 0.5`) and the versine `1 − cos E = sin²E / (1 + cos E)`, and `b` from `(1 − e)(1 + e)`. What is left is rounding in the state, which `v²/2 − μ/r` amplifies by `(1 + e)/(1 − e)` near periapsis: there each term is that many times the energy. The perifocal basis alone, built from `DetMath` sines and cosines, has a norm off by up to 5 ulp, and renormalising in doubles does not help. `μ` is `(n·a)²·a` and the velocity scales the same `n·a`, so the two share its rounding. Taking `μ` as `4π²a³/P²` apart from `n` cost up to 1.6e-15 (1 + e)/(1 − e); sharing `n·a` brings that to 1.4e-15, measured over 1.2 million states, a third near periapsis. Energy therefore holds to 1e-12 over 1,000 years up to `e` = 0.996, and to 2e-15 (1 + e)/(1 − e) above that, 4e-12 at 0.999. Measured on 2,000 samples, the earlier bound of 1e-15 (1 + e)/(1 − e) looked like it held to 0.998. CsCheck seed `7tyI8DWXgBy3` broke it at `e` = 0.9983 with 1.28e-12, and 1.1e-12 turned up at 0.9971.

Rails hold only bound orbits (`e ≤ 0.999`): a body with no period has no Rails. The hyperbolic solve is there for ships and comets.

## Rotation, tilt and tidal lock

`Spin` (IAU pole, W and period, [universe-frames.md](universe-frames.md)) gains two builders from the body's own orbit:

- `Spin.FromOrbit(orbit, axialTilt, period, W0)`: the pole is `Rz(Ω) · Rx(i) · Rx(−tilt)` in the parent's axes. The equator crosses the orbit plane at the orbit's ascending node, the body's +x at W = 0, so W counts from the equinox. The pole leans toward 90° past the node: northern midsummer comes 270° past it. A tilt above 90° is a retrograde spin. For an orbit in the parent's xy plane the node only places the equinox, so a Recipe sets the seasons with it and keeps periapsis free.
- `Spin.TidallyLocked(orbit)`: no tilt, the orbit's period, `W0 = ω + M0 + π`, so +x faces the parent at periapsis and apoapsis. On an eccentric orbit the parent swings about +x by up to `2e`: libration, as on our moon.

## The home sky

`HomeSky` is the sky of one Orbital Body with one moon: its `Orbit` around the star, its `Spin`, its radius, the star's radius, the moon's `Orbit` and radius, and `Refraction` (`HomeSky.StandardRefraction`, 34′, or 0 airless). `SurfacePoint(latitudeDegrees, longitudeDegrees)` gives a body-fixed point. `At(body, point, t)` turns the sun's and moon's positions into the body-fixed frame and returns `HorizontalPosition(Altitude, Azimuth, SemiDiameter)`: geometric altitude of the centre, azimuth from north through east, angular radius. Up is away from the centre and north toward the positive pole. `MoonPhaseAngle(t)` is the angle at the moon between the sun and the home body; the lit fraction is `(1 + cos i)/2`. The renderer does not read it: it takes the phase from the sun's and moon's directions it draws, so lighting and position always agree (slice 18, `SkyMoon`). From the surface, parallax moves that angle by up to 1° for a moon like ours.

A body rises when its upper limb clears the horizon. Refraction is a constant 34′ for now; real refraction varies by minutes of arc with temperature, pressure and inversions ([research](../research/rails.md)), more than any formula would claim to fix. At the equator on a body without tilt, sunrise comes 3.3 min before a quarter day after midnight with refraction, and 1.07 min before without: the limb and refraction over the sun's 15′ a minute, which a test checks to 0.05 min.

## Rise search

`TryFindRise(body, point, from, within, out rise)` samples every 5 minutes and bisects a crossing to a microsecond: the limb lands within 1e-8° of the horizon. A body above the horizon for less than 5 minutes, near a pole, can be missed.

`TryFindMoonriseBeforeSunrise(latitudeDegrees, lead, from, within, out plan)` finds a place on a latitude and a time where the moon rises `lead` before the sun. At longitude 0 it walks moonrises; the gap to the next sunrise shrinks by 40 to 75 minutes a moonrise for a moon like ours (and grows for one that rises in the west), and wraps by a day once a synodic month. Unwrapped, it passes every lead once a synodic month, so where the moon rises daily a month plus two days from any start holds a plan. Between the two moonrises whose unwrapped gaps straddle the lead (or the lead plus or minus a day, where the wrap falls between them), moving west by a fraction `u` of a turn slides both rises later by about `u` of the way to the next pair, so the gap changes smoothly with longitude. Bisecting `u`, with each gap unwrapped toward the interpolation, makes it the lead within 10 µs; a bisection that closes on a jump instead reports no plan there and the walk goes on. It returns `RisePlan(latitude, longitude, moonrise, sunrise)`, so a sample can store the place and time in its Recipe or find them at start-up. A property test starts 20 times, 11 days apart, with leads from 5 minutes to 23 h 40 min, at three latitudes, for a physical and a pinned moon. Cost: 2.4 ms for a 45-minute lead (`Universe.RiseSearch`).

The moon that rises 45 minutes before the sun is a thin crescent, phase angle 162° to 170° (0.8% to 2.4% lit), which is what a pre-dawn moonrise looks like ([M2 plan](../plans/m2-a-world-to-stand-on.md)).

## Threads and cost

Everything here is a pure function of its inputs: `Orbit`, `Spin` and `HomeSky` are immutable values, safe on any thread. Nothing allocates (allocation test: Rails placing frames, a sky read and conversions in one Tick).

## Not yet

- A Universe Feature that places every body's frame each Tick on the Authority.
- Barycentres: a star sits at the focus of its planets' orbits, and a planet at its moon's.
- More than one moon, a moon's own sky, and planets in the sky: `HomeSky` covers the M2 scene.
- Refraction scaled with an Atmosphere's pressure and temperature.
- Hyperbolic Rails, sphere-of-influence handoff and frame velocities ([universe.md](universe.md#travel-between-scales)).

## Sources

[rails.md](../research/rails.md) · [orbits-and-star-systems.md](../research/orbits-and-star-systems.md) sections 1 and 2 · [reference-frames.md](../research/reference-frames.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) · [M2 slice 4 result](../plans/m2-slices-universe.md#4-rails)
