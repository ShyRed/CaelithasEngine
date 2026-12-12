# Reference frames research (M2 slice 3)

Date: 2026-12-12. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory or proposed, re-verify.

Feeds slice 3 (`UniverseTime`, `UniversePosition`, the Reference Frame chain, Zones). Floating origin in general is in [large-worlds.md](large-worlds.md); error budgets in [precision-and-rebasing.md](precision-and-rebasing.md). Decisions: [universe-frames.md](../design/universe-frames.md#reference-frame-chain).

## 1. Kerbal Space Program

The "official API docs" here are the community mirror of Squad's XML docs (anatid.github.io). The kerbalspaceprogram.com/api pages returned 404, so nothing rests on them.

- **Time**: `Planetarium.GetUniversalTime()` returns a `double`, seconds since the save started [V] https://anatid.github.io/XML-Documentation-for-the-KSP-API/class_planetarium.html . `Orbit.epoch` is a double UT [V] https://anatid.github.io/XML-Documentation-for-the-KSP-API/class_orbit.html .
- **Fixed axes**: `Planetarium.right`, `up`, `forward` define the fixed celestial frame; LAN is measured from `right`; since 0.23.5 all planet rotation axes align with `up` [V] class_planetarium.html. So KSP has no per-body pole.
- **Handedness**: the world is left-handed; "AliceWorld" flips y and z and is right-handed [V] class_orbit.html. Fix one handedness at the API edge.
- **Orbits and re-parenting**: Kepler elements plus `referenceBody`; patches carry `StartUT`, `EndUT` and ENCOUNTER, ESCAPE, MANEUVER transitions; `UpdateFromStateVectors(pos, vel, refBody, UT)` rebuilds an orbit around a new body [V] class_orbit.html. Re-parenting is a state-vector hand-over at one UT.
- **Body spin**: `CelestialBody` has `rotationPeriod` (double s), `initialRotation`, `inverseRotation`, `inverseRotThresholdAltitude` (float), `sphereOfInfluence` (double m), `angularVelocity` [V] https://anatid.github.io/XML-Documentation-for-the-KSP-API/class_celestial_body.html .
- **Rotating vs inertial physics frame**: `Planetarium.FrameIsRotating()` says whether physics uses a rotating frame; below an altitude tied to `inverseRotThresholdAltitude` it does. The summary is cut off in the mirror [V, partial] class_planetarium.html. Static `Planetarium.Rotation` and `InverseRotAngle` exist, undocumented [V].
- **Krakensbane**: `GetFrameVelocity()` returns the velocity-frame offset; `ResetVelocityFrame()` zeroes it; `MaxV` is an undocumented public float [V] https://anatid.github.io/XML-Documentation-for-the-KSP-API/class_krakensbane.html . Players report a 750 m/s default [S] https://forum.kerbalspaceprogram.com/index.php?/topic/104538-avoiding-quotghost-forcesquot-below-750-ms/ (search summary only).
- **Floating origin**: the mirror has no page for it (404); the shift distance is unverified. A forum recollection says a public `threshold` field exists [S] search summary only.
- **Thresholds were tuned**: the official dev blog says drift near the ground came from thresholds that were "quite high"; they were lowered to one value everywhere, and Krakensbane skips engaging when landed, unpacked vessels are nearby [V] https://kerbaldevteam.tumblr.com/post/150703936094/devnote-tuesday-12-pre-release-the-bug-hunt-and .
- **KSP2 note**: Krakensbane keeps the active vessel in a constant-velocity inertial frame [S] https://forum.kerbalspaceprogram.com/topic/203961-developer-insights-10-%E2%80%93-collisions/ (403; search summary).

## 2. Kitten Space Agency

Little is public on frames. No developer post on coordinates or time was found.

- **Doubles**: the community-run FAQ says the game is mainly simulated in 64-bit doubles, and the camera sits at "zero" to keep float error out of view [V] https://kittenspaceagency.wiki.gg/wiki/Frequently_asked_questions (wiki.gg, so [S] for authorship). Orbits are patched conics; no n-body in the base game [V] same.
- **Camera-relative rendering**: in a trade interview a RocketWerkz developer describes "first-order floating origin": positions resolve relative to the camera late, and the GPU gets a pair of numbers acting as a double [V] https://www.gamedeveloper.com/programming/rocketwerkz-ceo-predicts-frameworks-not-engines-will-be-future-of-game-development .
- **Not found**: frame chain, time type, rotation convention, rebase threshold. Do not infer them. A claim of local-origin physics contexts is [S] from a search summary, not opened.

## 3. ICRF

- **ICRS**: origin at the solar system barycentre, axes "space fixed" (kinematically non-rotating); epochless [V] https://arxiv.org/pdf/astro-ph/0602086 (USNO Circular 179).
- **Axes**: fixed by adopted positions of extragalactic radio sources assumed to have no measurable proper motion [S] https://aa.usno.navy.mil/faq/ICRS_doc .
- **ICRF3**: effective 1 Jan 2019; 4,536 sources, 303 defining, noise floor 0.030 mas [V] same USNO page. The 2018 IAU resolution text and IERS Conventions (2010) ch. 2 and 5 were not reachable [M].
- **J2000 relation**: ICRS agrees with the J2000.0 mean equator and equinox to about 0.02 arcsecond; "J2000.0 system" is technically wrong for the ICRS [V] Circular 179. WGCCRE says "well under 0.1 arcsecond" [V] https://aa.usno.navy.mil/downloads/reports/Archinaletal2011a.pdf . Tens of mas is the IERS frame bias [M].
- **For a game**: "inertial" means axes that do not rotate and do not follow the star. The game defines its own axes, so the bias only matters against real ephemerides.

## 4. IAU WGCCRE body-fixed frames

Sources: the 2009 report (Archinal et al. 2011, 109:101) [V] Archinaletal2011a.pdf (text extracted). The 2015 report (130:22) PDF could not be decoded; its summary says Earth and Moon expressions were dropped [S] https://www.usgs.gov/media/files/report-iau-working-group . 2015 formulas are unverified.

- **Pole and W**: pole from α0, δ0 (ICRF equatorial, J2000.0); W is measured easterly along the body's equator from node Q at RA 90°+α0; the equator is inclined 90°−δ0 [V] 2009 report.
- **Time**: T is Julian centuries (36525 d), d is days (86400 SI s) from JD 2451545.0 TDB; W = W0 + Ẇ·d [V] 2009 report. Rising W is direct (prograde) [V].
- **North pole**: for planets and satellites, the pole on the north side of the invariable plane (pole near α 273.85°, δ 66.99°) [V] 2009 report.
- **Positive pole**: for dwarf planets, minor planets, their satellites and comets, 2009 chose the right-hand rule, and longitude always increases by the right-hand rule [V] 2009 report.
- **Longitude**: planetocentric is east-positive. Planetographic increases with time as seen from inertial space, so it is west-positive for direct rotators; Earth, Sun and Moon are exceptions [V] 2009 report.
- **Matrix**: the report writes the ICRF to Moon ME transform as `Rz·Rx·Rz` with right-handed matrices [V, structure] 2009 report eq. 3 (angle glyphs did not extract). The full form `Rz(W)·Rx(90°−δ0)·Rz(90°+α0)`, ICRF to body-fixed, follows the node geometry above [M]. Check that body +z maps to the pole and W=0 puts Q on +x.
- **Earth (2009)**: α0 = 0.00 − 0.641T, δ0 = 90.00 − 0.557T, W = 190.147 + 360.9856235d [V] 2009 report; same in https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/pck00011.tpc [V].
- **Moon (2009)**: α0 = 269.9949 + 0.0031T − 3.8787 sin E1 − …; δ0 = 66.5392 + 0.0130T + 1.5419 cos E1 + …; W = 38.3213 + 13.17635815d − 1.4e-12 d² + 3.5610 sin E1 − … [V] 2009 report. The sin and cos terms are libration series.

## 5. Consequences for M2

Line numbers are universe.md's before slice 3 moved positions, frames, time and Zones to [universe-frames.md](../design/universe-frames.md).


- **Time type**: `UniverseTime` as `long` microseconds contradicts [universe.md](../design/universe.md) line 67 (`double` seconds). Change that line in the same commit. KSP's double UT needed later threshold tuning (section 1); an integer is exact at any warp.
- **Spin as data**: store a unit pole direction (or α0, δ0), W0 and the rate, not "tilt about up" (KSP's limit). Reduce phase in integers first, `(t − t0) mod period`, then convert to radians. This refines line 69 (`phase + 2πt/period`), which loses precision at large t.
- **Convention**: right-handed axes; every body has a positive pole by the right-hand rule (the 2009 dwarf-planet rule); W rises with time. A retrograde body gets a flipped pole, not a negative rate. Longitude is east-positive in code; west-positive display is a UI choice.
- **Matrix**: build `Rz(W)·Rx(90°−δ0)·Rz(90°+α0)` with Core's exact trig (ADR 0006). One golden test per convention (pole to +z, W=0 puts Q on +x) and an Earth theory row at J2000.
- **Inertial frames**: star-system frames are non-rotating and barycentric; no ICRF/J2000 bias term. This confirms line 45 and the rule never to compose through the root.
- **Re-parenting**: KSP rebuilds an orbit from a state vector at one UT. Rails bodies keep their parent; entities and ships re-parent through a `UniversePosition` converted at the common ancestor, as line 32 says.
- **Frame switch**: KSP toggles its physics frame by altitude. Our Zones are body-fixed (surface) or inertial (space), line 54, and change frame by split, merge or retire. A Zone that must cross needs hysteresis, as for the 2 km / 4 km rule (line 61).
- **Rebase threshold**: KSP found high thresholds caused drift. Keep 1 km (line 56), well under Jolt's comfort limit ([jolt-rebasing.md](jolt-rebasing.md)); never raise it, and rebase at one fixed point per tick.
- **Rendering**: KSA's camera-relative drawing matches the renderer split in [large-worlds.md](large-worlds.md); nothing public from either game contradicts the design.
- **Unverified**: KSP floating-origin and Krakensbane numbers (750 m/s is [S]), the IAU 2015 formulas, the matrix angle glyphs, the IERS bias numbers.

## 6. Slice 3 results

- **Convention checked**: `Spin.FromPole` builds `Rz(α0 + 90°) · Rx(90° − δ0)`, the inverse of the matrix above; a test confirms body +z lands on (α0, δ0) and W = 0 puts +x at right ascension α0 + 90° for Earth's J2000 pole, the Moon's (no libration terms) and an arbitrary one. This checks our code against the geometry the 2009 report states, not the glyphs that did not extract.
- **Precision** (measured): with plain dot products and quaternion-built matrices, round trips through rotated frames 1e9 m out lost up to 1.2 µm; the matrices' non-orthogonality dominated. Building entries in double-double brought the worst case to 0.34 µm over 200,000 chains (0.42 µm once the chain gained a Zone in open space and a Star System in the next Sector); compensated dot products on top gave 0.26 µm at 12 times the cost, so they were left out.
- **Rebase**: kept at 1 km, at one fixed point per Tick, as section 5 says.

