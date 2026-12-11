# Target .NET 11, not .NET 10 LTS

The engine targets `net11.0` only, built with the .NET 11 SDK. Before this decision, the plan was .NET 10 because it is the LTS release. .NET 11 is an STS release, but Microsoft's release index gives both the same end of support, 2028-11-14 ([releases-index.json](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json)). The engine therefore keeps the same support window and gains a newer runtime.

.NET 11 also removes two workarounds:

- **SourceLink works.** Only the .NET 11 SDK accepts the 64-character commit ids of this SHA-256 repository ([ci-cd.md](../research/ci-cd.md#5-sourcelink-on-sha-256-repos)). SourceLink was off before.
- **Fewer packages.** The Microsoft.Extensions abstractions, including `Microsoft.Extensions.Logging.Abstractions`, are part of the .NET 11 shared framework. `Core` no longer references them as a package.

## Consequences

- BRUTAL ships `net10.0` builds only, and a `net11.0` project uses them through normal forward compatibility. If BRUTAL adds `net11.0` builds, we take them.
- Games and tools that use the engine packages must target `net11.0` or later.
- The SDK's implicit ILLink and ILCompiler packages are pinned to an 11.0 patch in `Directory.Packages.props`. They move only on purpose, together with the lock files.
- The next move is to .NET 12, the next LTS, when it ships, as one change with its own ADR.
