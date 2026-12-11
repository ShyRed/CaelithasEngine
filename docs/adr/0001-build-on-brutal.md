# Build on BRUTAL, accept its attribution terms

CaelithasEngine is built on the BRUTAL framework (C#, .NET, Vulkan, native bindings; the .NET version is [ADR 0016](0016-target-dotnet-11.md)) instead of Silk.NET or a C++ engine. BRUTAL gives us allocation-free foundations and maintained bindings for Vulkan, Slang, Jolt, RakNet, OpenAL and ImGui. Kitten Space Agency proves real-scale space on it, and we have shipped-quality experience with its gotchas.

BRUTAL's licence (BRUTAL License v1.0) is MIT-based but adds duties for every distributed product built with it: credit BRUTAL, show the unaltered BRUTAL logo before gameplay, and ship `NOTICE.txt` and the per-package third-party licences. The engine's own code is MIT. Games built with it inherit BRUTAL's duties, so the engine fulfils them by default: a splash, a credits registry, and notice files copied into the publish output.

## Consequences

- We consume BRUTAL only through NuGet (`Ahwoo.BRUTAL.*`) and follow its conventions and analyzers.
- BRUTAL leaves these gaps for us to fill: a job dependency graph, a render graph and swapchain, a shader cache, input mapping, an HDR-capable ImGui renderer, large-world physics via Zones (BRUTAL's Jolt is single precision), OpenXR bindings, an ImGui SDL backend, and gizmos.
