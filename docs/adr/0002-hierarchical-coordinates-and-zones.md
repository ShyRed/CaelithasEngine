# Hierarchical coordinates, with Zones as the only float space

A Universe Position is a chain of Reference Frames:

- Galaxy: 64-bit integer sectors plus a double offset.
- Star System: double metres.
- Orbital Body: double metres in a frame that rotates with the body.

Floats appear in only two places. One is a **Zone**, a bounded volume with its own origin, where Jolt physics and full simulation run. The other is camera-relative rendering.

We chose this over one global double space because a single double cannot span a galaxy at millimetre precision. We chose it over a single floating origin because a multiplayer Authority must simulate players on different Orbital Bodies at once. That rules out one shared origin, and BRUTAL's Jolt binding is single precision.

## Consequences

- Every system that stores positions stores Universe Positions or Zone-local positions, never floats in a global space.
- Zones split, merge and rebase as players move. This is the hardest part of the physics design and has its own tests.
