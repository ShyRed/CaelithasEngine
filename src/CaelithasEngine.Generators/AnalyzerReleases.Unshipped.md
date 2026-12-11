; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
CE0002 | CaelithasEngine.Performance | Warning | An allocation in a [HotPath] method
CE0003 | CaelithasEngine.Determinism | Warning | A non-deterministic API in [Deterministic] code
