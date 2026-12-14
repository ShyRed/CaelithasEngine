# CI/CD research: fast, cheap, trustworthy pipeline

2026-12-11. [V] = fetched this session, [M] = memory (verify). Repo is public: standard runners (4 vCPU/16 GB, no GPU) are free, so "cheap" = wall-clock + upkeep [V][runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners).
Current `ci.yml` [V, local]: good (`contents: read`, locked restore, build once, `test --no-build`, fetch-depth 0 for MinVer); missing: concurrency, timeouts, NuGet cache, hang dumps/TRX, SHA pins (uses setup-dotnet@v4), PR/main matrix split, release workflow.

## 1. Actions for .NET
- setup-dotnet is v6; `global-json-file` needs a fully qualified `sdk.version` (ours 10.0.300 is fine). `cache: true` hashes `packages.lock.json` in the repo root, caches only global-packages, errors if no root lock file; use `cache-dependency-path: "**/packages.lock.json"` for ours (option V, glob M). May need `DisableImplicitNuGetFallbackFolder=true` if NU1403 appears [V][README](https://raw.githubusercontent.com/actions/setup-dotnet/main/README.md). Locked mode already forced by `CI=true` in Directory.Build.props.
- `concurrency: {group: ${{github.workflow}}-${{github.ref}}, cancel-in-progress: true}`; the flag accepts an expression so main can be exempt [V][syntax](https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-syntax).
- Path filters: `paths-ignore` skips only if all files match; ignored for tag pushes. **A path-skipped workflow leaves required checks Pending and blocks merge** [V]. So: always-on `changes` job + `if:` on heavy jobs + one aggregate gate job as the only required check.
- SHA-pin actions (comment the tag), per-job permissions, read-only default; pinned SHAs raise no Dependabot alerts, so use Dependabot version updates [V][secure use](https://docs.github.com/en/actions/reference/security/secure-use). Dependabot supports `github-actions` and `nuget`, `groups`, default 3-day `cooldown` (not for security) [V][options](https://docs.github.com/en/code-security/dependabot/working-with-dependabot/dependabot-options-reference). Lock-file regeneration under CPM and SHA-256 repo support: not verified, test on first PR. Renovate is the fallback.
- Set `timeout-minutes` everywhere (default 360 [M]); PR jobs 15.
- Gotcha: caches are branch-scoped (PRs read main's) [M]; never cache `obj/`/`bin/`.

## 2. Test speed
- MTP `dotnet test` (SDK 10) runs modules in parallel; `--max-parallel-test-modules` defaults to core count, leave it. Useful: `--no-build`, `--results-directory`, `--minimum-expected-tests N` (exit 9 if discovery silently shrinks), `--no-progress`. `--timeout` and `--maximum-failed-tests` are .NET 11 only [V][dotnet test](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp).
- Dumps: packages `Microsoft.Testing.Extensions.HangDump` (`--hangdump --hangdump-timeout 5m --hangdump-type Mini`; default timeout 30 min) and `...CrashDump` (`--crashdump`, `--crash-report-if-supported` for cross-OS command line) [V][dumps](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-crash-hang-dumps).
- xUnit v3 [V][xunit](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform): `--report-xunit-trx`, `--filter-trait`/`--filter-not-trait`, `--parallel`, `--max-threads`, `--long-running <s>`; v4+ needs MTP v2 packages; default parallelism per-collection, threads = CPUs [V][parallel](https://xunit.net/docs/running-tests-in-parallel).
- Retry extension (`--retry-failed-tests N`, with `-max-tests` cap) exists, but ships under the restrictive "Microsoft.Testing.Platform Tools" license, not MIT [V][retry](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-extensions-retry). Avoid for an MIT repo; prefer quarantine.
- Impact analysis: `dotnet test --affected-tests` is experimental, .NET 11, env-flag gated, no parallel modules [V]. `dotnet-affected` (traversal proj from `--from origin/main`, exit 166 if nothing changed) works [V][repo](https://github.com/leonardochaia/dotnet-affected) but isn't worth it until tests exceed ~5 min. Sharding: not needed; split by OS and trait first.
- Plan: traits `Slow`, `Gpu` (lavapipe), `GpuHardware` (manual), `Quarantine`; PR excludes all four.

## 3. Cheap gates
- Warnings-as-errors + `EnforceCodeStyleInBuild` (already on) covers style at build time; add only `dotnet format whitespace --verify-no-changes` (seconds) [M].
- **Risk:** `TreatWarningsAsErrors` + audit level `low` means a new advisory (NU1901-1904) reds every PR overnight. Documented fix: `WarningsNotAsErrors` for NU190x by default, `WarningsAsErrors` only with `-p:AuditPipeline=true` in a scheduled job [V][audit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages). `NuGetAuditMode=all` is the net10 default anyway.
- Trim/AOT: `IsAotCompatible=true` enables trim/single-file/AOT analyzers at build time for free; real `dotnet publish -r <rid>` of the sample needs clang (Linux) / C++ workload (Windows) and takes minutes: nightly + release only [V][AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/).
- Package validation: `EnablePackageValidation` after Pack; `PackageValidationBaselineVersion` vs a released version (CP0002 etc.), `CompatibilitySuppressions.xml` for intended breaks [V][baseline](https://learn.microsoft.com/en-us/dotnet/fundamentals/apicompat/package-validation/baseline-version-validator). Enable now; set baseline after first stable. PublicApiAnalyzers (`PublicAPI.Shipped/Unshipped.txt`, RS0016) [V][help](https://github.com/dotnet/roslyn-analyzers/blob/main/src/PublicApiAnalyzers/PublicApiAnalyzers.Help.md): high upkeep over 19 pre-1.0 packages, adopt later.
- CodeQL: default setup (pushes and PRs to main, weekly), never a required PR check. **Verified 2026-12-14:** runs on our SHA-256 repo with SDK 11.0.100; C# uses `build-mode: none` (`dotnet restore` fails under it, but the extractor downloads packages itself: 0 unresolved references); first run ~4 min, 0 alerts [V].

## 4. Release / CD
- **NuGet Trusted Publishing is live**: policy (owner/repo/workflow file name only/optional environment), job `id-token: write`, `NuGet/login@v1` gives a 1-hour single-use key, then `dotnet nuget push --api-key`. Private repos get a 7-day provisional policy; ours is public [V][docs](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing). Use a `release` environment with reviewer and name it in the policy. First push of a brand-new package ID under a glob scope: verify [M].
- Flow: tag `v*` -> full build+test -> `dotnet pack --no-build` once (MinVer from tag, needs fetch-depth 0 [M]) -> artifact -> attest -> environment-gated publish job pushes those exact files (never rebuild) -> `gh release create --generate-notes`.
- Symbols: `snupkg` [M]; less useful without SourceLink (embedded PDBs alternative). Determinism already on (`ContinuousIntegrationBuild` in CI).
- Attestations: `actions/attest-build-provenance` v4+ wraps `actions/attest` (use that for new work); free on public repos [V][repo](https://github.com/actions/attest-build-provenance); needs `id-token` + `attestations: write` [M]. SBOM: `microsoft/sbom-tool` (SPDX 2.2/3.0, .NET tool) [V][repo](https://github.com/microsoft/sbom-tool): low value for libraries now.
- Previews: GitHub Packages NuGet needs auth to read [M]: skip; tag `-preview.N` to nuget.org if needed. Author signing: needs a paid cert, skip.

## 5. SourceLink on SHA-256 repos
- `Unsupported repository extension 'objectformat'`: **fixed in SDK 10.0.200**; older workarounds `SuppressImplicitGitSourceLink=true` / `EnableSourceControlManagerQueries=false` [V][#1097](https://github.com/dotnet/sourcelink/issues/1097).
- 64-hex commit id rejected by `GetSourceLinkUrl` (#1772): fixed by PR #1774 (merged 2026-10-12), backported to **release/11.0.1xx** only as far as I could see; no 10.0.x backport found [V][#1774](https://github.com/dotnet/sourcelink/pull/1774). So `EnableSourceLink=false` in Directory.Build.props is still correct on SDK 10; retest each servicing release.
- **Verified 2026-12-11 with SDK 11.0.100:** the build writes a SourceLink mapping to `raw.githubusercontent.com/<owner>/<repo>/<64-hex>/*`, and GitHub serves files at that URL (HTTP 200) [V]. The engine moved to .NET 11 partly for this (ADR 0016).
- Manual workaround [M, untested]: generate a sourcelink JSON mapping to `raw.githubusercontent.com/<owner>/<repo>/<64-hex>/*` and pass via the `SourceLink` property; unverified that GitHub serves 64-hex raw URLs. Low priority until outside users need it.
- GitHub SHA-256 is in public preview (2026-12-01); `actions/checkout` reportedly fine; `github.sha` is 64 chars; irreversible per repo [V][discussion](https://github.com/orgs/community/discussions/214481). CodeQL verified 2026-12-14 (section 3); Dependabot, attestations, MinVer: **unverified, smoke-test first**.

## 6. GPU in CI
- No GPU on hosted runners; GPU needs paid larger runners [V]. Self-hosted on a public repo: only for `push`/`schedule`/`workflow_dispatch`, never fork PRs [M].
- Lavapipe on ubuntu-latest: `apt install mesa-vulkan-drivers libvulkan1 vulkan-tools`, pin `VK_DRIVER_FILES` to `lvp_icd.x86_64.json`, fail early if `vulkaninfo --summary` shows no llvmpipe, ~240 MB; x64 only (ARM runners' older Mesa changed pixels); make "no adapter" a failure, not a skip [V via public-repo examples: [photocraft](https://github.com/storytold/photocraft/pull/7975), [styletto](https://github.com/MalpenZibo/styletto/pull/67)].
- Realistic scope: instance/device creation, shader/pipeline validation, offscreen render + readback with tolerance compare. Not perf, swapchain, vendor-driver bugs.

## 7. Flakiness
- No blanket retries. `Quarantine` trait excluded from required runs, run nightly non-blocking, each with issue+owner. Retry only infra steps (apt/network). Always upload TRX/dumps `if: failure()`, short retention. With `--no-restore` keep `obj` state and packages folder, or use `--test-modules` on built dlls [V].

## Recommended pipeline
1. **ci.yml** (pull_request, push main, merge_group; cancel superseded PR runs): `changes` -> `build-test-linux` (ubuntu; setup-dotnet v6+cache; build Release warnings-as-errors; whitespace format check; `dotnet test --no-build --minimum-expected-tests N` with fast filter, TRX, hangdump 5m, crashdump) budget <5 min warm / 8 cold -> `build-test-windows` (push to main, or PR label `windows`/Win-path changes; ~8 min) -> `ci-gate` (`if: always()`, only required check; skipped-by-filter counts as pass). Windows-after-merge trades earlier detection for speed.
2. **nightly.yml** (cron + dispatch): both OSes, all traits, lavapipe GPU tests, NativeAOT publish of sample, `restore -p:AuditPipeline=true`, quarantine job that files issues. 20-30 min.
3. **release.yml** (tag `v*`): test -> pack once (+package validation) -> attest -> `release` environment publish via Trusted Publishing -> GitHub Release. 10-15 min.
4. Dependabot weekly (actions group, nuget minor/patch group); CodeQL default setup, non-blocking.
Order: harden ci.yml; smoke-test SHA-256 compatibility (Dependabot, CodeQL, attest, MinVer); nightly; release; retest SourceLink per SDK update.
