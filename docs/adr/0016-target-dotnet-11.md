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

## Analyzers target netstandard2.0

`src/CaelithasEngine.Generators` targets `netstandard2.0`, the one project that is not `net11.0`. Roslyn loads analyzers and source generators into the compiler's process, in Visual Studio and Rider as well as the `dotnet` SDK, and only `netstandard2.0` is loadable in all of them. A `net11.0` analyzer would not load in an older IDE host.

- **It ships inside `CaelithasEngine.Core`'s package**, never as a package of its own and never as a reference. Games get the rules through `Core`, directly or through any engine package. The assembly sits in `buildTransitive/analyzers`, and Core's `buildTransitive` targets add it as an `Analyzer`. Under `analyzers/dotnet/cs` it would reach only projects that reference `Core` directly, because NuGet's default `PrivateAssets` stops analyzers from flowing on ([roslyn-analyzers.md](../research/roslyn-analyzers.md#4-best-practice-settings-and-delivery)).
- **Its one dependency is Roslyn** (`Microsoft.CodeAnalysis.CSharp`, MIT), marked `PrivateAssets="all"` and not shipped: the compiler already has it.
- **It is still a normal repository project:** central package versions, lock files, `SkipLocalsInit` (the attribute is declared inside the project, because `netstandard2.0` lacks it), warnings as errors and the banned-API list. It is excluded only from the AOT and trim analyzers (`IsAotCompatible`), because it runs in the compiler and never in a game.
- **The layering test** lists it with the headless packages, so it can never reference a window, GPU or audio assembly.
- **Analyzer tests** run on the .NET 11 test host against a compilation of source strings; the tests project is `net11.0` like all others.
