# Networking and architecture research (CaelithasEngine)

Date: 2026-12-11. Legend: [V] = page fetched and checked during this research; [M] = from author knowledge of the cited primary source, re-verify before you rely on it for a hard decision (version numbers, licence thresholds, API names).

## 1. Netcode model

### Findings
- Three families. Deterministic lockstep sends only inputs; it needs bit-exact simulation and waits for the slowest player, so Gaffer recommends it for about 2-4 players and says cross-platform float determinism is hard [V] https://gafferongames.com/post/snapshot_interpolation/ , https://gafferongames.com/post/deterministic_lockstep/
- Snapshot interpolation: server sends whole visual state, clients run no simulation and render about 3x the send interval in the past (about 300 ms at 10 Hz, 150 ms at 30 Hz, 85 ms at 60 Hz). Extrapolation is unreliable for rigid bodies [V] https://gafferongames.com/post/snapshot_interpolation/
- State synchronisation: send the state of only the objects that matter, with priority accumulators and delta compression, and let clients run the physics locally (used for Gaffer's networked-physics demo) [M] https://gafferongames.com/post/state_synchronization/ , https://gafferongames.com/post/snapshot_compression/ , https://gafferongames.com/post/networked_physics_in_virtual_reality/
- Valve Source: server-authoritative, client sends user commands, server sends snapshots at a configurable tick, client interpolates (default about 100 ms), prediction for the local player, and lag compensation (server rewinds hitboxes) [M] https://developer.valvesoftware.com/wiki/Source_Multiplayer_Networking , https://developer.valvesoftware.com/wiki/Lag_compensation
- Overwatch (GDC 2017, Timothy Ford): ECS gameplay with a deterministic fixed-tick command-frame model, client prediction with rollback and replay of input, input buffering and server-side clock-sync adjustment so inputs arrive just in time [M] https://www.gdcvault.com/play/1024001/-Overwatch-Gameplay-Architecture-and
- Prediction plus reconciliation: the client applies its input immediately, tags each input with a sequence number, and on each server state discards acknowledged inputs and re-simulates the rest. Primer: https://www.gabrielgambetta.com/client-side-prediction-server-reconciliation.html [M]
- Dead reckoning / extrapolation: acceptable for remote vehicles or projectiles with a short horizon and smoothing on correction; avoid for collisions-heavy bodies (Gaffer above).
- Vendor products map onto the same models. Photon Fusion offers Server/Host mode (authoritative with prediction) and Shared mode; Photon Quantum is deterministic with prediction and rollback [M] https://doc.photonengine.com/fusion/current/getting-started/fusion-intro , https://doc.photonengine.com/quantum/current/quantum-intro
- Unreal moved from per-actor relevancy to the Replication Graph (spatial, node-based) and now Iris (new replication system with filtering and prioritisation) [M] https://dev.epicgames.com/documentation/en-us/unreal-engine/replication-graph-in-unreal-engine , https://dev.epicgames.com/documentation/en-us/unreal-engine/introduction-to-iris-in-unreal-engine
- Bandwidth tools: quantise positions to fixed-point with known bounds, "smallest three" quaternion encoding, bit-packing, delta against the last acknowledged snapshot, and per-entity dirty masks (Gaffer, snapshot_compression above).
- Interest management for unbounded player counts: spatial hash or grid cells per client with hysteresis, relevancy radius, priority accumulator per entity, and per-class update rate. Replication Graph's grid node and Iris filters are the reference designs (links above). RakNet itself ships a ReplicaManager3 and a "Grid2D / interest" style plugin but the engine should own this layer instead [M].
- NAT punchthrough: RakNet includes NatPunchthroughServer/Client and UPNP plugins plus a relay fallback; requires a public facilitator server [M] https://www.jenkinssoftware.com/raknet/manual/natpunchthrough.html . RakNet is BSD-licensed and archived by Meta (no active upstream) [M] https://github.com/facebookarchive/RakNet ; the SLikeNet fork is also dormant [M] https://github.com/SLikeSoft/SLikeNet
- Transport alternatives: LiteNetLib (MIT, pure C#) https://github.com/RevenantX/LiteNetLib ; ENet (MIT, C) https://github.com/lsalzman/enet ; Valve GameNetworkingSockets (BSD-3, reliable plus unreliable messages, encryption, relays via SDR on Steam) https://github.com/ValveSoftware/GameNetworkingSockets ; System.Net.Quic (needs msquic; I could not confirm RFC 9221 unreliable-datagram exposure in .NET 10, so treat QUIC as stream-only and re-check) https://learn.microsoft.com/dotnet/fundamentals/networking/quic/quic-overview [M]

### Recommendation
1. Default model: server-authoritative fixed-tick state replication (snapshot interpolation for remote entities, prediction + reconciliation for the owning client, lag compensation as an opt-in). Do not make lockstep the default; offer it later as an optional deterministic module, because Jolt is not guaranteed cross-platform deterministic [M] (Jolt docs "Deterministic Simulation": https://jrouwe.github.io/JoltPhysics/#deterministic-simulation ).
2. "Host" and "dedicated" are the same server code: a listen server is a dedicated server run in-process with a local loopback transport for the host player.
3. Define a small `ITransport` (connect, listen, send channel reliable/unreliable/sequenced, disconnect, MTU, per-peer stats) in `Caelithas.Net.Abstractions`; ship RakNet (BRUTAL) as one backend, LiteNetLib as the pure-managed, AOT-friendly one, and a loopback backend for tests/host. Keep NAT traversal as an optional `INatTraversal` capability, not part of the transport contract.
4. Replication layer on top: component-level dirty bits, source-generated serializers (no reflection), quantisation attributes (`[Quantized(min,max,bits)]`), baseline-ack deltas, a relevancy interface `IInterestPolicy` with a spatial-grid default.
5. Scale: shard by world region/instance; per-client bandwidth budget with priority accumulator, not a hard player cap.

### Gotchas
- RakNet has no upstream; you own the native build and security fixes. Keep it behind the abstraction.
- Interpolation delay must adapt to the measured send rate and jitter (Gaffer: buffer sized for two lost packets).
- Prediction needs deterministic-enough local simulation: fix the tick, order systems, avoid wall-clock reads in gameplay code.
- Never trust client timestamps or positions; validate commands against movement limits.
- A reliable-ordered channel carrying frequent state causes head-of-line blocking; keep state on unreliable channels, events on reliable.

## 2. ECS for C# NativeAOT

### Findings
| Library | Licence | AOT | Notes |
|---|---|---|---|
| Arch | Apache-2.0 [V] | "AOT friendly" [V] | Archetype ECS; Arch.System.SourceGenerator generates query code [M]; fast structural changes; own benchmarks only [V] https://github.com/genaray/Arch |
| Friflo.Engine.ECS | MIT [V] | Lists Native AOT, Unity IL2CPP [V] | Query generator exists in v3.6 [V]; author-run benchmark ranks itself first, no methodology on page [V]; no networking features [V] https://github.com/friflo/Friflo.Engine.ECS |
| Flecs.NET | MIT [V] | Supported with PublishAot plus FlecsStaticLink [V] | Wraps C flecs; precompiled natives for Windows/macOS/Linux/iOS/WASM [V]; relationships, queries, observers https://github.com/BeanCheeseBurrito/Flecs.NET |
| DefaultEcs | MIT [M] | Reflection in some paths [M] | Simple API, slower development pace https://github.com/Doraku/DefaultEcs |

### Recommendation
Hide the ECS behind your own thin world API and depend on it only in one backend package at first. Order of preference: Friflo (MIT, managed, AOT stated) or Arch (Apache-2.0, large community) as default backend; Flecs.NET as optional backend if relationships are wanted. Writing your own is justified only if replication needs deep hooks (dirty bits per component, stable entity ids, snapshot/rollback of whole worlds). Write a 1-day spike measuring: AOT publish with warnings as errors, 100k entity iteration, add/remove component churn, world snapshot/restore speed (needed for rollback). Do not trust the vendors' benchmark tables.

### Gotchas
- Component registration via reflection breaks trimming; require explicit or generated registration.
- Native deps (Flecs) complicate NuGet RIDs and static linking.
- Replication wants stable component ids across builds; generate them from a hash of the type name, not from registration order.

## 3. NuGet package architecture

### Findings
- Abstractions + implementation split is the Microsoft.Extensions pattern (e.g. Microsoft.Extensions.Logging.Abstractions vs providers); libraries reference only abstractions [M] https://learn.microsoft.com/dotnet/core/extensions/logging-providers . Microsoft.Extensions.AI uses the same split (IChatClient) https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai [M]
- `IsAotCompatible` (SDK 8+) turns on trim, AOT and single-file analyzers; `IsTrimmable` marks the assembly for trimming [M] https://learn.microsoft.com/dotnet/core/deploying/native-aot/ , https://learn.microsoft.com/dotnet/core/deploying/trimming/prepare-libraries-for-trimming
- Central Package Management: `Directory.Packages.props` with `ManagePackageVersionsCentrally` [M] https://learn.microsoft.com/nuget/consume-packages/central-package-management
- SourceLink + deterministic build: `PublishRepositoryUrl`, `EmbedUntrackedSources`, `ContinuousIntegrationBuild=true` on CI, snupkg symbols [M] https://github.com/dotnet/sourcelink
- Analyzers/generators ship inside the package under `analyzers/dotnet/cs`, target netstandard2.0, use `IIncrementalGenerator`, and set `IncludeBuildOutput=false` [M] https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.md
- Reflection-free serialisation: System.Text.Json source generation (`JsonSerializerContext`; set `JsonSerializerIsReflectionEnabledByDefault=false`) [M] https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/source-generation ; MemoryPack has a source-generated binary format with AOT support [M] https://github.com/Cysharp/MemoryPack . For DI, `Microsoft.Extensions.DependencyInjection` works with AOT but open generics and keyed reflection can warn; compile-time DI alternatives exist (Jab, Pure.DI) [M]. For engine services prefer explicit construction plus a small generated registry.
- Versioning: SemVer 2 https://semver.org ; MinVer (tag-based) https://github.com/adamralph/minver or Nerdbank.GitVersioning https://github.com/dotnet/Nerdbank.GitVersioning [M]
- Public API tracking: Microsoft.CodeAnalysis.PublicApiAnalyzers with `PublicAPI.Shipped.txt`/`PublicAPI.Unshipped.txt` (RS0016/RS0017) https://github.com/dotnet/roslyn-analyzers/blob/main/src/PublicApiAnalyzers/PublicApiAnalyzers.Help.md [M]; add `EnablePackageValidation` to catch breaking changes vs the last release https://learn.microsoft.com/dotnet/fundamentals/apicompat/package-validation/overview [M]

### Recommendation
Packages (all `net10.0`, one lockstep version, one repo):
- `Caelithas.Core` (math, memory, logging abstractions, ids), `Caelithas.Ecs` + `Caelithas.Ecs.Friflo|Arch`, `Caelithas.Net` (+ `.RakNet`, `.LiteNetLib`), `Caelithas.Physics` + `.Jolt`, `Caelithas.Audio` + `.OpenAL|.Fmod|.SteamAudio`, `Caelithas.Windowing` + `.Sdl|.Glfw`, `Caelithas.Rendering`, `Caelithas.UI.ImGui`, `Caelithas.Editor` (optional), `Caelithas.Generators` (analyzers; referenced as a dependency of Core), and a `Caelithas` meta-package.
- Abstractions packages have zero native dependencies; backend packages carry natives under `runtimes/<rid>/native`.
- Every library: `IsAotCompatible=true`, warnings-as-errors for IL2xxx/IL3xxx, CI job that runs `dotnet publish -p:PublishAot=true` on a sample and a trim-test app.
- Use MinVer (simple, tag-driven) in one lockstep version; use PublicApiAnalyzers on abstractions packages from day one; Central Package Management plus `Directory.Build.props` for all shared properties.

### Gotchas
- Generators must be netstandard2.0 and must not take dependencies that are not packed beside them.
- `ContinuousIntegrationBuild` set locally breaks debugging paths; set only on CI.
- Native assets with the wrong RID layout silently fail at runtime; test restore from a clean feed.
- Lockstep versioning forces all backends to release with Core, so mismatched pre-release versions are the usual user pain; include a runtime version check.

## 4. Hot reload and editor toggling

### Findings
- `[assembly: MetadataUpdateHandler(typeof(T))]` with `static void ClearCache(Type[]? updatedTypes)` and `static void UpdateApplication(Type[]? updatedTypes)`; ClearCache runs for all handlers first, then UpdateApplication; visibility does not matter; null means any type may have changed [V] https://learn.microsoft.com/dotnet/api/system.reflection.metadata.metadataupdatehandlerattribute
- Hot reload applies IL deltas in a running JIT process (`dotnet watch` or debugger); it is not available under NativeAOT, and "rude edits" such as changing type layout require restart [M] https://learn.microsoft.com/visualstudio/debugger/hot-reload
- Runtime toggling vs compile time: trimming feature switches are `RuntimeHostConfigurationOption` items with `Trim="true"` (written to runtimeconfig and substituted by ILLink so dead branches are removed), read via `AppContext.TryGetSwitch`; since .NET 9 `[FeatureSwitchDefinition]` lets a static property act as a switch for analyzers [M] https://learn.microsoft.com/dotnet/core/deploying/trimming/trimming-options and https://learn.microsoft.com/dotnet/core/runtime-config/

### Recommendation
- Treat hot reload as dev-only: gameplay systems expose `OnCodeReloaded(Type[] types)` through one engine-level MetadataUpdateHandler that rebuilds system lists and clears reflection/serializer caches; no reflection in shipping paths, so ClearCache has little to do.
- Editor: ship it as `Caelithas.Editor` (ImGui). Enable it by (a) a package reference condition (`Condition="'$(Configuration)'=='Debug'"`) and (b) a `Caelithas.EditorEnabled` feature switch declared via `RuntimeHostConfigurationOption Trim="true"` so Release/AOT builds trim the whole editor out. Runtime toggling (hotkey) only works when the switch is true; default it to false in Release.
- Keep editor code behind `IEditorHost` in Core so Core never references the editor assembly.

### Gotchas
- Feature switches only prune code when the guard is a static property read directly from `AppContext`; wrapping it in an interface or instance field defeats ILLink.
- Hot reload keeps old type instances; component layout edits are rude edits, so store data in ECS, not in closures.
- Source generators rerun on hot reload only in IDE/`dotnet watch`; generated registries can go stale.
