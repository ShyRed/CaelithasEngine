# AOT- and trimming-ready from the first commit

Every engine library sets `IsAotCompatible`, which turns on the trim and AOT analyzers, with warnings as errors. Runtime reflection, `Reflection.Emit` and reflection-based serializers are not used. Instead:

- Source generators produce component tables, Replication serializers, settings binding, service wiring and JSON contexts.
- Logging uses `LoggerMessage` generators.

We chose this because retrofitting AOT readiness later means rewriting every reflective subsystem. NativeAOT also gives fast start-up for Dedicated Servers and tools.

## M0 spike result

All 25 BRUTAL packages in `Directory.Packages.props` (2026.10 train) publish as NativeAOT on Windows x64 and Linux x64 with zero trim and AOT warnings in reachable code, and every native library loads and works in the AOT exe without a GPU, window or audio device. Rooting every BRUTAL assembly shows 21 latent warnings in code we don't call yet: Jolt's `Managed*` callback classes, `VertexInput.GetFieldLayout` in Vulkan.Abstractions, load tracing in Texture, and JSON pretty-printing in Localization. The Jolt one matters: see [physics.md](../design/physics.md#gotchas-we-design-around). A full publish is about 64 MB, 40 MB of it Slang's native compiler, which a Dedicated Server should not ship.
