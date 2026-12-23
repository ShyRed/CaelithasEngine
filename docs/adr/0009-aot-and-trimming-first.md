# AOT- and trimming-ready from the first commit

Every engine library sets `IsAotCompatible`, which turns on the trim and AOT analyzers, with warnings as errors. Runtime reflection, `Reflection.Emit` and reflection-based serializers are not used. Instead:

- Source generators produce component tables, Replication serializers, settings binding, service wiring and JSON contexts.
- Logging uses `LoggerMessage` generators.

We chose this because retrofitting AOT readiness later means rewriting every reflective subsystem. NativeAOT also gives fast start-up for Dedicated Servers and tools.

## M0 spike result

All 25 BRUTAL packages in `Directory.Packages.props` (2026.10 train) publish as NativeAOT on Windows x64 and Linux x64 with zero trim and AOT warnings in reachable code, and every native library loads and works in the AOT exe without a GPU, window or audio device. Rooting every BRUTAL assembly shows 21 latent warnings in code we don't call yet: Jolt's `Managed*` callback classes, `VertexInput.GetFieldLayout` in Vulkan.Abstractions, load tracing in Texture, and JSON pretty-printing in Localization. The Jolt one matters: see [physics.md](../design/physics.md#gotchas-we-design-around). A full publish is about 64 MB, 40 MB of it Slang's native compiler, which a Dedicated Server should not ship.

## The host under NativeAOT (M0 slice 10)

The first publish of a real app, the headless Dedicated Server, showed one warning source the spike did not: `Collections.Pooled`, Arch's dependency, marks its collections with `[JsonConverter]` attributes. As soon as an app formats an enum, which the console logger does for every `LogLevel`, ILC keeps custom attributes and compiles the converters behind them. Their reflection-based `System.Text.Json` calls give 37 IL2026 and IL3050 warnings, which are errors here.

We cut it at the root, not with a blanket `NoWarn`: `CaelithasEngine.Core` ships `buildTransitive/CaelithasEngine.Core.targets`, which passes ILC a substitution that removes the body of `PooledEnumerableJsonConverter.CreateConverter`. Nothing serialises Pooled collections, so no behaviour is lost, and the analysis of every other assembly stays on. Samples import the same file from `Directory.Build.targets`. `IlcScanReflection=false` also silenced the warnings but broke `LoggerFactory.Create`, which needs that analysis for its dependency injection, so it is not an option.

## The minimum processor (2026-12-23)

**The engine and the sample leave `IlcInstructionSet` unset**, so a NativeAOT game runs on every x64 processor .NET 11 itself supports: [x86-64-v2](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements), with SSE4.2 and POPCNT. The maintainer decided this from these numbers:

- **The gain is small today.** Building the sample for x86-64-v3 (AVX2, FMA, BMI) took about 0.5 s off a cold start of 47.5 s (#349).
- **The cost is players.** 97.39% of Windows PCs on Steam have AVX2, 99.89% SSE4.2 ([survey](https://store.steampowered.com/hwsurvey/?platform=pc), November 2026). Age alone doesn't tell: Intel still sold [desktop Pentiums and Celerons without AVX](https://www.phoronix.com/review/celeron-pentium-cometlake) in 2020.

**A game may decide otherwise.** It raises its own minimum in the project file of its executable:

```xml
<IlcInstructionSet>x86-64-v3</IlcInstructionSet>
```

What a game should know before it does:

- **It sets the minimum PC.** On a processor without these instructions the game [prints an error and aborts](https://github.com/smares/encspect/pull/149) at start. State it in the system requirements, and don't raise it after release: players who could play no longer can.
- **`Avx2.IsSupported` is no way around it.** NativeAOT [answers it while compiling](https://github.com/sandrohanea/whisper.net/issues/538), from this setting, so without it AVX2 code behind such a check is left out ([dotnet/runtime#68110](https://github.com/dotnet/runtime/issues/68110)). Under the JIT the same check asks the processor, so a development run can take a path players never get.
- **To serve both,** publish the game twice and let a small launcher pick, or put one heavy calculation into a native library that asks the processor itself.
- **Gameplay Output should stay the same,** since .NET never fuses `a * b + c` on its own ([deterministic-maths.md](../research/deterministic-maths.md)). W0a's spike compared the two builds on one body at 256²: equal bits in every stage. Compare a game's own golden hashes before players of both builds share a Session.

**Making a body doesn't reopen this.** The bar was a gain of 10%; the Worlds phase's first spike measured 0.7% (95% interval 0.0 to 1.8%, [W0a](../plans/worlds-results-bake.md#nativeaot-for-x86-64-v3)). Its code is scalar, so a stage written with AVX2 in mind would need its own comparison.
