# Contributing to CaelithasEngine

Thanks for helping. The engine is in its design phase, so the most useful contributions right now are reviews of the design docs and spikes that answer their open questions.

## Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download) (11.0.100 or later, pinned in `global.json`)
- Windows x64 or Linux x64
- For running the sample: a Vulkan 1.3 GPU with current drivers. Optional: the Vulkan SDK (validation layers) and RenderDoc.
- For a NativeAOT publish (`dotnet publish -r win-x64` or `linux-x64`), the [NativeAOT prerequisites](https://aka.ms/nativeaot-prerequisites). On Windows that is Visual Studio or its Build Tools with the C++ workload, and `C:\Program Files (x86)\Microsoft Visual Studio\Installer` must be on `PATH`, or the linker lookup fails with "Platform linker not found". On Linux it is `clang` and `zlib1g-dev`.

## Workflow

1. Read [GLOSSARY.md](GLOSSARY.md) and the design doc for your area ([docs/README.md](docs/README.md)).
2. Open an issue or comment on the doc before large changes. A change to a decision updates its design doc or ADR in the same pull request.
3. `dotnet build` must pass, and so must the tests your change can affect ([what to run locally](docs/design/running-tests.md#what-to-run-locally)); CI runs the whole suite. Warnings are errors, and `.editorconfig` style is enforced in the build.
4. Commits follow [Conventional Commits](https://www.conventionalcommits.org/): `feat(rendering): add Hi-Z occlusion pass`.

## Dependencies

- All versions live in `Directory.Packages.props`. After changing one, run `dotnet restore --force-evaluate` and commit the lock files.
- A new dependency needs a reason in the pull request: what it does, why BRUTAL or the BCL doesn't cover it, and its licence. It must be AOT-compatible and allow commercial shipping.

## Code standards

See [AGENTS.md](AGENTS.md) ("Hard rules") and [docs/design/api-guidelines.md](docs/design/api-guidelines.md). AI-assisted contributions are welcome under the same rules.

## Licence

By contributing you agree that your contributions are licensed under the MIT licence of this repository.
