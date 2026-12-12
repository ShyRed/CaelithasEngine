---
status: accepted
---

# Physics derives defaults; artistic overrides win

The engine serves games that want a believable real sky and games that want a fantasy one. CaelithasKingdoms is a fantasy world drawn photoreal ([sample-game.md](../design/sample-game.md)). Its moon is far larger than any stable real moon would look, yet it moves across the sky at the pace of ours. The M2 research ([orbits-and-star-systems.md](../research/orbits-and-star-systems.md)) showed that a physical Star System cannot hold such a moon. It would sit near its Roche limit, and past the synchronous orbit it would rise in the west.

## Decision

Every quantity the engine can derive from physics is derived by default, and a Recipe can pin any of them to a chosen value. A pinned value wins, and the engine stops deriving it. There is one model and one code path, with optional overrides, not a "realistic" and an "artistic" mode.

- **Rails.** An orbit is defined either from masses and semi-major axis (Kepler's third law gives the period), or with its period and size pinned directly. Both are pure functions of Universe Time.
- **Generator constraints are checks, not walls.** Roche limit, Hill stability, orbital period against the body's spin, and habitable zone are each reported as a result: met, or broken by a pinned value. A realistic game can treat any of them as an error. The sample's Recipe accepts them.
- **Brightness keeps physical units with multipliers.** Moonlight, starlight and the galaxy glow are computed in lux and cd/m², then scaled by Recipe multipliers. So a large moon's extra light is a choice, not an accident, and exposure and HDR keep working.
- **Sky content is parametric.** Star density and magnitude limit, galaxy glow, Atmosphere coefficients, day length, axial tilt and orbit inclination are Recipe parameters. Atmosphere clamps guard the numbers against breaking down, not against looking unreal.

## What overrides never change

- **Determinism and precision:** Generators stay pure ([ADR 0006](0006-pure-deterministic-generators.md)) and positions keep their precision budget. These protect the engine, not realism.
- **Internal consistency:** light comes from where the sun and moon are drawn, moon phase follows the moon's position, and shadows follow the light. A pinned orbit moves the moon; everything that depends on it follows.
- **Gameplay physics reads what a Recipe states.** Surface gravity is a Recipe value (M4), not derived from a pinned body's mass and radius, so an artistic moon has no hidden side effects.

## Consequences

- `SystemBrief` and the orbit types take optional pinned values. Each constraint result names whether it held, or which pin broke it.
- Golden tests cover a physical Recipe and a pinned one. The 10,000-seed constraint test runs both.
- Debug Views show which values a body has pinned (M8).
- M2 slices 4, 5, 6, 18 and 20 carry this out ([M2 plan](../plans/m2-a-world-to-stand-on.md)).
