; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
CE0002 | CaelithasEngine.Performance | Warning | An allocation in a [HotPath] method
CE0003 | CaelithasEngine.Determinism | Warning | A non-deterministic API in [Deterministic] code, outside [VisualOutput]
CE0005 | CaelithasEngine.UI | Warning | Text passed as an ImGui format string
CE0007 | CaelithasEngine.Entities | Error | A [Component] struct can't get a stable id
CE0008 | CaelithasEngine.UI | Warning | A raw ImGui call in a screen
CE0009 | CaelithasEngine.Generation | Warning | A Generator's pause point inside a lock
