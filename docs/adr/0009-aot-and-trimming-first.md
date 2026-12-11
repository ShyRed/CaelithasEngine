# AOT- and trimming-ready from the first commit

Every engine library sets `IsAotCompatible`, which turns on the trim and AOT analyzers, with warnings as errors. Runtime reflection, `Reflection.Emit` and reflection-based serializers are not used. Instead:

- Source generators produce component tables, Replication serializers, settings binding, service wiring and JSON contexts.
- Logging uses `LoggerMessage` generators.

We chose this because retrofitting AOT readiness later means rewriting every reflective subsystem. NativeAOT also gives fast start-up for Dedicated Servers and tools.
