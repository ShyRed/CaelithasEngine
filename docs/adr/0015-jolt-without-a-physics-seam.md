# Physics is Jolt, with no abstraction layer

`CaelithasEngine.Physics` uses Jolt (through BRUTAL) directly. Its public types are engine types (bodies, characters, Vehicles, queries in Zone space), but there is no swappable physics backend.

A seam with one adapter would be hypothetical: it would add a layer and a lowest-common-denominator API for no real variation. Networking and audio have seams because they have several real adapters.
