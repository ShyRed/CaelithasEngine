# Star Systems, Pins and constraint checks

Status: built in M2 slice 5 · Package: `CaelithasEngine.Universe` (headless; depends on Core only), namespaces `CaelithasEngine.Universe.Stars` and `CaelithasEngine.Universe.Systems`

Split out of [universe.md](universe.md), next to [universe-rails.md](universe-rails.md). This doc holds what kind of star a Seed gives, how a Star System is laid out around it, how a System Brief pins values and asks for constraints, and how the constraint checks report. Types: `Star`, `MainSequence`, `StellarPopulation`, `HabitableZone`, `StarId`, `SystemBrief`, `SkyFeature`, `StarSystemRecipe`, `StarSystemGenerator`, `StarSystem`, `OrbitalBodyDesc`, `ConstraintResult`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Main sequence | Eker et al. 2018's six-piece mass–luminosity, quadratic radius to 1.5 M☉ and temperature above, each break blended, ±0.01 to ±0.06 dex | Fitted to 509 eclipsing binaries; unblended, luminosity drops 15% at 0.72 M☉ and 12% at 2.4 |
| Population | Kroupa 2001 masses from 0.08 to 150 M☉, ages uniform over 10 Gyr: giant for 15% of the main-sequence life, then white dwarf or remnant | The age draw is the lifetime weighting, and it gives giants and remnants for the Galaxy's sky; 15% brings its count to magnitude 6.5 to the naked eye's ([universe-galaxy.md](universe-galaxy.md#the-galaxy)) |
| Habitable Zone | Kopparapu et al. 2013's erratum coefficients, runaway to maximum greenhouse, 2,600 to 7,200 K on the main sequence | The arXiv version holds the uncorrected numbers ([research](../research/star-systems.md)) |
| Layout | The home and its moon first, then planets 10 to 20 mutual Hill radii apart inward and outward from the home | The constraints are about the home; the rest is spacing |
| Pins | `SystemBrief`'s nullable values: `null` derives, a value wins | [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) |
| Checks | Roche limit, Hill stability, rising in the east, Habitable Zone: held, broken by a named Pin, or unmet after 16 seeded attempts per check. A Pin is named only if deriving it instead lets the check hold | A game decides which outcomes are errors |

## Stellar population

`MainSequence.Of(mass)` gives luminosity, radius and temperature in SI units from Eker's relations, extended past their 0.179 to 31 M☉ range; a test holds the Sun within 3%. Each break is blended over the narrowest width that keeps luminosity and radius from falling as mass grows (±0.06 dex at 2.4 M☉, where the radius takes the luminosity's drop), and a property test with a dense sweep from 0.08 to 150 M☉ and around 2.4 M☉ holds them to that. Temperature still dips 0.34% between 0.43 and 0.45 M☉, inside Eker's first piece. `StellarPopulation.Sample(seed)` draws the initial mass by inverting Kroupa's two segments (α = 1.3 below 0.5 M☉, 2.3 above) and an age uniform over 10 Gyr. A star past `MainSequence.Lifetime` (10 Gyr · M^−2.5) is a giant for 15% of that (`StellarPopulation.GiantShare`), at least the red clump's 50 L☉ and 4,600 K (3,800 K above 8 M☉), then a 0.6 M☉, 0.0125 R☉ white dwarf fading by Mestel's law, or a neutron star or black hole above 8 M☉. Giants are coarse on purpose: the sky count of slice 6 calibrated their share, from a tenth. A 200,000-sample test matches the model's share per mass band and stage, integrated independently, and a nightly million-sample run holds the Galaxy's Star Tiers to it within 1%.

`HabitableZone.Of(star)` returns the two edges in metres and `IsModelled`, false for giants, white dwarfs and stars outside 2,600 to 7,200 K, whose edges come from the nearer end of the range. The Sun's are 0.98 and 1.69 AU, within 2% of the erratum's printed 0.97 and 1.67.

`StarId(sector, index).SeedIn(galaxySeed)` is the star's Seed, the same for the Galaxy's sky and its Star System, so a save stores the id and the Generator Version only. The index names the star's Star Tier, `tier · 2^24 + j`, and `GalaxyGenerator.StarOf(galaxySeed, id)` gives the star: the one the sky draws ([universe-galaxy.md](universe-galaxy.md)).

## Generating a Star System

`StarSystemGenerator.Generate(StarSystemRecipe(galaxySeed, starId, brief))`:

1. **Star:** the Galaxy's star from its Seed and Star Tier (Generator Version 2; Version 1 sampled the population directly), or with `StarMass` pinned a main-sequence star of that mass at an age inside its lifetime.
2. **Home and moon,** one configuration. The home has 0.5 to 2 Earth masses, a Chen and Kipping 2017 radius, a semi-major axis inside the Habitable Zone, eccentricity up to 0.05, tilt up to 30° and a sidereal day of 10 to 40 hours, unless Gladman et al. 1996's despin time by the star is shorter than the star's age: then it is tidally locked. Its moon has 0.1% to 2% of its mass at 3,000 to 3,500 kg/m³, and sits at the distance its angular size asks, or log-uniformly between 1.1 times the Roche limit and 0.9 times 0.4 Hill radii. Moons lock to their planet by the same despin time.
3. **Checks and attempts:** the checks run in order (Roche, Hill, east, Habitable Zone if asked). For each that fails, up to 16 configurations are drawn from `Seed.At(check · 16 + attempt)`, and the first that meets it without breaking an earlier check that held is kept. A configuration whose moon would touch the home is skipped, and the first one is drawn again from spare Seeds.
4. **Planets:** inward from the home while above the inner limit (four stellar radii or 0.01 AU) and outward to 15 to 45 AU · √(M/M☉), at most 12. Neighbours sit `K` mutual Hill radii apart, `K` from 10 to 20, so `a₂ = a₁ (1 + s)/(1 − s)` with `s = K x / 2` and `x = ((m₁ + m₂)/3M)^⅓`. Two giants too heavy for that are spaced at a ratio of 4 (`s` at most 0.6). Inside the frost line, `2.7 √(L/L☉)` AU, planets are 0.1 to 4 Earth masses; beyond it seven in ten are giants of 10 to 1,000.
5. **Other moons:** a rocky planet has one three times in ten, a giant up to four of 0.001% to 0.01% of its mass, spaced like planets between the Roche limit and 0.4 Hill radii.

Every value comes from Seeds and `DetMath`, and every draw is taken whether a Pin replaces it or not, so a Pin never shifts the values drawn after it. A sun-like star gets about 20 bodies. `StarSystem.HomeSky(refraction)` hands the home, its moon and the star to [the home sky and Rise Search](universe-rails.md#the-home-sky).

## Pins

| Pin | Derived when `null` |
| --- | --- |
| `StarMass` | The Star Id's star |
| `HomeSemiMajorAxis`, `HomeEccentricity`, `HomeInclination` | Inside the Habitable Zone; up to 0.05; up to 2° |
| `HomeMass`, `HomeRadius` | 0.5 to 2 Earth masses; Chen and Kipping |
| `HomeDayLength` | The solar day: from a 10 to 40 h sidereal day, or tidal lock. A pinned day is never locked |
| `HomeAxialTilt` | Up to 30° |
| `MoonAngularSize` | From radius and distance, `2 asin(R / (a − R_home))` |
| `MoonSemiMajorAxis`, `MoonPeriod` | Roche to 0.4 Hill radii; Kepler's third law (a pinned period makes a pinned `Orbit`) |
| `MoonMass`, `MoonRadius`, `MoonEccentricity`, `MoonInclination` | 0.1% to 2% of the home; from mass and density; up to 0.06; up to 6° |

Size, distance and radius tie together, so a Brief pins at most two of them and the third follows. A pinned size replaces a Sky Feature's. The day is pinned as the solar day, sunrise to sunrise, because that is what a player sees; the sidereal day follows for a prograde spin. Pins out of range throw, and so do Pins that leave the moon touching its planet in each of 17 draws: those are errors in the Recipe, not choices. A moon that touches only for some drawn home radii is drawn again, so whether `Generate` throws never depends on the star.

A **Sky Feature** (`SkyFeature(Home, Moon, size)`) asks for the size with physical values: its checks are retried, and one still failing is `Unmet`. A Pin states the size outright, and a check it breaks reports it by name.

No check compares a pinned period with Kepler's third law: a pinned `MoonPeriod` always wins, and a game that cares can tell from `Orbit.IsPinned`.

## Constraint checks

| Check | Holds when | Pins that can be named, in order |
| --- | --- | --- |
| `RocheLimit` | Moon periapsis ≥ `2.44 R_home (ρ_home/ρ_moon)^⅓`, the fluid limit | Moon semi-major axis, size, eccentricity, radius, mass; home radius, mass |
| `HillStability` | Moon apoapsis ≤ 0.4 of the home's Hill radius at the home's periapsis | Moon semi-major axis, size, eccentricity, radius, mass; home semi-major axis, eccentricity, radius, mass; star mass |
| `RisesInEast` | The moon's mean motion along the home's pole is slower than the home's sidereal spin | Moon period, semi-major axis, size; day length; moon inclination; tilt; home inclination; moon radius, mass; home radius, mass, semi-major axis; star mass |
| `HabitableZone` | The home's semi-major axis is inside the zone and the star is modelled | Home semi-major axis; star mass |

A failed check names the first of its set Pins that, derived instead with the same draws or the check's 16 attempts, lets it hold (ADR 0023's "broken by a pinned value"). If none does alone but deriving them all together does, it names the first; otherwise it is `Unmet`, so a Pin the check does not hinge on, such as an Earth-mass home under a 25° Sky Feature, is never blamed. `StarSystem.ConstraintsHold` is true when no check is `Unmet`. A realistic game can also refuse `BrokenByPin`; the sample accepts it. The 0.4 is Domingos et al. 2006's 0.49 for circular prograde moons with a margin for eccentricity.

## The physical moon and the sample's

Measured over 10,000 sun-like stars (main sequence, 0.85 to 1.15 M☉), with a Sky Feature and no Pins: every check holds for every Star System up to 5°, 99.86% at 6° and 92.6% at 8°, where the moon starts to outrun a 10-hour day and rise in the west. Roche and Hill never fail: a moon of 0.1% to 2% of its planet's mass at 8° is still outside its Roche limit. So the 2° to 4° the M2 plan named is not where these checks stop. The limit is tides, which no check here covers: Gladman's despin time of the planet by its moon scales as `θ^−6` at a fixed angular size, whatever the moon's radius, from 7.7 Gyr for our moon to about 0.15 Gyr at 1°. A large physical moon stands beside a young planet or a tidally locked one, while tides push it outward, which the fixed-distance formula ignores ([research](../research/star-systems.md)).

Those figures are for sun-like stars. Over 18,784 main-sequence stars of every mass (Release sweep, not a test), the physical Recipe (a 2.5° Sky Feature) holds for 12%:

| Stars | Constraints hold | What fails |
| --- | --- | --- |
| Below 0.5 M☉ | 0.4% | A home in the zone of a dim star is tidally locked, so its day is its year and the moon outruns it (`RisesInEast`) |
| 0.5 to 0.85 M☉ | 51% | The same, for the half that lock within the star's age |
| 0.85 to 1.5 M☉ | 100% | Nothing |
| Above 1.5 M☉ | 39% | The Habitable Zone is not modelled above 7,200 K |

Kroupa masses are mostly M dwarfs, so a game that wants a physical moon rising in the east picks a K, G or F star, or pins the day. The sample's Recipe holds for 99.5% of main-sequence stars, failing only above 1.5 M☉.

The sample pins a 5° moon, our moon's sidereal month of 27.3 days and a 24-hour day. No check breaks: Roche and Hill hold for every seed, and the moon rises in the east. What the Pins do break is Kepler: such a moon would circle in about a day, so its pinned `Orbit` carries a gravitational parameter 400 to 4,000 times smaller than the home's mass gives, by the moon's drawn radius ([universe-rails.md](universe-rails.md#orbits)). Positions, phase and the Rise Search stay consistent because they all read that one orbit.

## Threads and cost

`StarSystemGenerator` is pure and stateless, safe on any thread. `StarSystem` is immutable. Bench (Ryzen 7 9800X3D): 6.1 µs a Star System for the physical Recipe (`Universe.StarSystem`) and for the pinned one (`Universe.StarSystemPinned`), around the Galaxy's sun-like stars since slice 6 (14 and 9.7 µs before, around other stars), allocating about 13.4 KB: a working list of bodies, its copy as the output array, the checks and the `StarSystem`. Golden hashes pin the Star System with no Brief, the physical Recipe and the sample's, on Windows for CI's Linux run.

## Not yet

- A check for the planet despun by its moon, and tidal migration.
- `TidalLock(body)` in the Brief: the lock comes from the despin time, and only a pinned day turns it off.
- `Conjunction`, `Ring` and `GasGiantInSky` constraints ([universe.md](universe.md#star-system-generation-and-art-direction)), and resonant periods.
- Pins for bodies other than the home and its moon, more than one home moon, and moons in their planet's equatorial plane.
- Binary stars.

## Sources

[star-systems.md](../research/star-systems.md) · [orbits-and-star-systems.md](../research/orbits-and-star-systems.md) section 3 · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) · [M2 slice 5 result](../plans/m2-slices-universe.md#5-star-system-generation)
