# Testing and CI

Status: designed; the skeleton has the layering tests and a first CI workflow · Packages: `CaelithasEngine.Testing`, `tests/*`, `.github/workflows/*`

A small, fast suite that tests behaviour gives more confidence than a large one that tests methods. This doc decides what we test, what we never test, how big and how fast the suite may get, and what CI runs when. It applies to people and AI agents equally. Agents get the short version in [AGENTS.md](../../AGENTS.md#tests). The evidence is in [testing.md](../research/testing.md) and [ci-cd.md](../research/ci-cd.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Unit of test | One **behaviour** of a package's public interface, never one method or class | Tests survive refactors and read as requirements |
| Shape | Sociable tests through the package seam with real internals; fakes only at GPU, window, audio, microphone, network, clock and filesystem edges | Real code catches real bugs. Over-mocked tests only pin the current implementation |
| Mocks | State assertions and recording fakes. `Received()` only when an outbound effect is itself the behaviour | Interaction tests break on every refactor |
| Data-shaped contracts | One property test (CsCheck) or golden test instead of many examples | More cases in fewer tests |
| Coverage | No percentage gate. Nightly mutation testing (Stryker.NET) on changed code is the quality signal, tracked as a trend | Coverage targets get gamed. Surviving mutants show missing behaviour tests |
| PR suite | Small tests only, under 60 s for the whole solution, no single test over 1 s | Fast feedback keeps people and agents running the suite |
| Slow work | `Slow`, `Gpu` and `Fuzz` traits run nightly; performance lives in the Bench tool, never in tests | PRs stay fast, and nothing is lost |
| Flaky tests | Fixed or quarantined (`Quarantine` trait plus an issue) within a day. No automatic retries | Retries hide real races. The retry extension's licence is also not MIT |
| CI | Linux on every PR; Windows on main and when asked; full matrix, GPU, AOT and audit nightly; releases from tags | Under 5 minutes per PR without losing coverage |
| Releases | Tag `v*` → pack once → attest → NuGet Trusted Publishing (OIDC, no stored API key) | No long-lived secrets, and provenance for every package |

## What we test

| Kind | Use it for | Lives in |
| --- | --- | --- |
| **Behaviour test** | What a package promises: "a Zone rebases without moving bodies", "Interest drops an entity past view distance plus margin" | `tests/<Package>.Tests/<Area>/` |
| **Property test** (CsCheck) | Laws that hold for all inputs: frame conversions round-trip, serialisers round-trip, Rails positions are continuous in time | Same, `…Properties.cs` |
| **Golden test** | Generator output hashes for fixed Recipes ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). [Verify](https://github.com/VerifyTests/Verify) snapshots only where a human must read the diff, such as a generated shader header | Same |
| **Contract test** | Every fake we ship (loopback Transport, headless window, fake clock, null audio backend) passes the same suite as the real adapter, so fakes can't drift | `tests/<Package>.Tests/Contracts/` |
| **Allocation test** | "Zero bytes per frame, tick, entity, packet" for hot paths | Serial collection, small |
| **Scenario test** | Deterministic multi-tick simulations: a Session with bots on loopback, a Vehicle replayed against the Authority with lag | `Slow` if over 1 s |
| **Analyzer test** | A rule flags what it should and nothing else: rows of source strings compiled against `Core`, one theory per rule (`CaelithasEngine.Generators.Tests`) | `tests/CaelithasEngine.Generators.Tests/` |
| **Layering test** | Package references follow [architecture.md](architecture.md#package-layers) | `CaelithasEngine.Architecture.Tests` |
| **Scripted Run** | The sample game on a real GPU: screenshots, GPU timings, exit codes | Nightly `Gpu` job |
| **Fuzz** (SharpFuzz) | Parsers and network message readers: today the Pack table of contents, the KTX2 header, Ogg pages, cooked meshes (`MeshFile`), and glTF models (GLB, JSON and accessors) through Cook's importer (`tools/CaelithasEngine.Fuzz`) | Nightly `Fuzz` job, crashes become regression tests |

### Screenshot goldens

Decided in M1 slice 12 ([research](../research/screenshots.md)):

- **Per renderer, never across GPUs.** A golden lives at `tests/<Project>/Goldens/<renderer>/<name>.png`, next to the test that takes it, copied to the build output. The renderer key is the driver's first word from the timing report (`llvmpipe`, `nvidia`).
- **CI compares lavapipe with lavapipe only.** The nightly fails when an `llvmpipe` golden is missing. A GPU without goldens saves its screenshot for a person to check and passes.
- **Rule:** decoded pixels, never PNG bytes. Fail when any channel is more than 16/255 off, or more than 0.1% of pixels are more than 2/255 off (×257 for 16-bit). Mesa's own trace CI is exact per device; we allow a little for llvmpipe's per-CPU code paths until nightlies show it is bit-exact, then tighten.
- **On failure** the screenshot goes to `artifacts/screenshots/<renderer>/`, which the nightly uploads. A golden changes in a reviewed commit; a Mesa bump updates every golden in one commit.
- A test that screenshots also checks what it can compute: a known clear colour against `OutputColor`.

## What we never test

- Private or internal members reached around the public interface. Internal types are tested only where they form an internal seam with its own contract (a module's adapter); the test says so in its class summary.
- Trivial members: getters, setters, records, constructors, DTOs, enum `ToString`.
- Framework, BCL, BRUTAL or third-party behaviour, and generated code.
- "Does not throw" tests with no outcome, and tests whose only assertion is a mock call count.
- The same behaviour twice at two levels. If a behaviour test covers it, a lower-level test is deleted.
- Performance by timing. That is the Bench tool's job ([editor-and-tools.md](editor-and-tools.md)).

## Rules for every change

1. **New behaviour, new test; new code alone is not.** A new class or method is never by itself a reason for a test.
2. **Extend before adding.** Before writing a new test method, find the test for the nearest behaviour and add an `[InlineData]`/`MemberData` row or an assertion there.
3. **Budget.** About one new test method per behaviour changed. Theory rows are free. A PR adding more than five test methods explains why in its description.
4. **Bug fix = one regression test** that failed before the fix, at the highest seam where the bug is visible.
5. **The deletion test.** For each test you add or touch, ask: if this test were deleted, could a plausible bug get through that no other test catches? If no, delete it. Tests that break only on refactors (not on behaviour changes) are deleted, not patched.
6. **Never weaken a test to get green.** Don't skip, loosen or delete a failing test unless the requirement changed, and say so. Don't special-case test inputs in production code.
7. **Names read as requirements:** `Behaviour_Condition_Outcome`, such as `Interest_EntityBeyondMargin_IsRemoved`, never just a method name. If you can't phrase it as something a user or reviewer cares about, don't write it.
8. **Evidence.** Run the fast suite and include the summary line (`total / failed / succeeded`) in the hand-over or PR.

## Keeping it fast

- **Small tests only in the PR suite:** one process, no sleeps, no real network, files only in a per-test temp folder, no GPU or audio device. Over 1 s means the `Slow` trait.
- **No clock:** `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer (`tests/BannedSymbols.txt`). Use `Eventually.Until(condition)` and fake time.
- **Share expensive fixtures** (a generated Surface, a compiled shader set) through xUnit collection or assembly fixtures. Results that are pure can be cached on disk under `artifacts/test-cache/`, keyed like the Asset Cache.
- **Parallel by default.** Tests that measure allocations or use process-wide state go in one serial collection.
- **Watch the clock:** CI prints the ten slowest tests. Any test that drifts over its size limit gets fixed or moved within a week.

## CI and CD

| Workflow | Trigger | Runs | Budget |
| --- | --- | --- | --- |
| `ci.yml` | Pull requests, pushes to main | Path filter on pull requests (docs-only changes skip the build; pushes to main always build). Linux: locked restore, Release build with warnings as errors, fast tests (`Category!=Slow&Category!=Gpu&Category!=Fuzz&Category!=Quarantine&Category!=Lfs`) with hang dump and TRX. Windows: on main, or on PRs labelled `windows`. One always-on `ci-gate` job is the only required check | < 5 min warm |
| `nightly.yml` | Schedule and manual; one run per branch at a time | Both OSes, all traits but `Lfs`; `Gpu` tests and Scripted Runs on Mesa lavapipe under Xvfb, one test project at a time (they share the display), and the Khronos validation layer with synchronization validation (software Vulkan; "no adapter" and "no `Gpu` test ran" are failures, not skips); NativeAOT publish of the sample on both OSes, and on Linux the AOT Game playing the morning from the sample's cooked Pack on lavapipe; `gpu-tests` cooks the Pack too, for the dawn Scripted Run; `restore -p:AuditPipeline=true` (vulnerable packages fail here); Stryker.NET on code changed since the last run (once `stryker-config.json` exists); a report of quarantined tests; the `fuzz` job: `Fuzz`-trait tests, then AFL++ on SharpFuzz-instrumented Core and Cook for five minutes per target, seeded from the test fixtures, failing on any crash and uploading its inputs. A manual run with `-f fuzz=false` skips the fuzz job, to check a branch that changes no parser | About 40 min; about 10 min without fuzz |
| `texenc.yml` | Changes to the native block encoders, and manual | Builds `caelithas_texenc` with MSVC and GCC and runs Cook's and Procedural's tests on the fresh build, whose goldens must match the committed binaries' output; uploads both binaries ([asset-cook.md](asset-cook.md#texture-and-ogg-import-slice-9)) | < 5 min |
| `release.yml` | Tag `v*` | Full test, `dotnet pack` once with package validation, `actions/attest` provenance, push through NuGet Trusted Publishing from a protected `release` environment, GitHub Release with generated notes (prerelease when the tag has a `-`) | 10–15 min |
| Dependabot | Weekly | Grouped updates for GitHub Actions and NuGet (minor/patch), with lock files refreshed | — |
| CodeQL | Default setup: pushes to main, pull requests to main, weekly | `csharp` (`build-mode: none`) and `actions`, default query suite. Non-blocking: not a required check, so an alert never stops a merge | About 4 min |

Rules:

- **Build once.** Tests run with `--no-build` on the build output, and packs come from the tested build.
- **Pin actions by commit SHA** with the version in a comment. Least-privilege `permissions` per job. `concurrency` cancels superseded PR runs.
- **Fuzzing tools are an accepted supply-chain risk.** The `fuzz` job installs AFL++ from the runner's apt archive, unpinned, and the SharpFuzz tool is pinned by version in `dotnet-tools.json` and rolls forward to .NET 11. Both run only in that nightly job, on fuzz inputs, with read-only `permissions`; nothing they produce is built into a package or a release.
- **NuGet audit warnings stay warnings in normal builds** and fail only in the nightly audit job. Otherwise one new advisory would turn every PR red at once.
- **Real GPUs** stay out of CI for now. A self-hosted GPU runner is added only when lavapipe misses real bugs.
- **Trusted Publishing setup** is one-time and manual: a nuget.org policy naming this repository, `release.yml` and the `release` environment, plus a `NUGET_USER` repository variable. The steps are at the top of `release.yml`.
- **Git LFS** holds a sample's source Assets: `.glb`, `.bin`, `.png`, `.jpg`, `.ogg` and `.ktx2` under `samples/*/assets/`, and third-party test Assets, today the glTF importer's samples under `tests/*/Assets/gltf/` (`.gitattributes`). Nothing else uses LFS: engine Assets embedded in packages and own-work fuzz seeds stay in plain git. Tests that read LFS content have the `Lfs` trait. Jobs check out pointer files. `NoticeTests` checks Provenance against a pointer's oid, which is the content's SHA-256. Only `ci.yml`'s `lfs-assets` job and the nightly's `gpu-tests` and Linux `aot-publish` fetch the content (`git lfs pull`; `lfs-assets` then runs `fsck`), sharing one `.git/lfs` cache keyed on the list of oids. `Cook --check` needs no content: it reads a pointer's oid as the content's SHA-256, so `build-test` runs it on pointers, and `lfs-assets` cooks the sample's Pack, compares its lock with the committed one ([asset-cook.md](asset-cook.md#ci)), and runs the `Lfs`-trait tests.
- **SourceLink** is on. It needs the .NET 11 SDK, the first to accept SHA-256 commit ids ([ADR 0016](../adr/0016-target-dotnet-11.md), [ci-cd.md](../research/ci-cd.md#5-sourcelink-on-sha-256-repos)).

## Open questions

- ~~Does Stryker.NET's Microsoft.Testing.Platform runner work with xUnit v3?~~ Yes (M0 spike): Stryker.NET 5.2.0 with `test-runner: mtp`, still marked preview, mutated `Core` in about 17 s with no VSTest bridge. On Windows, a Visual Studio Build Tools install without .NET SDKs needs `MSBUILD_EXE_PATH` set to the SDK's `MSBuild.dll`. Linux is untested until the nightly job runs it. That job runs with `--since:main` and stays report-only until argument guards are ignored, because the policy doesn't test them.
- Do Dependabot, MinVer and artifact attestations all work on a SHA-256 git repository? (Smoke-test each before relying on it. Known so far: `dorny/paths-filter` fails on git-based diffs, so it runs only on pull requests.) CodeQL does: its first default-setup run (2026-12-14) analysed both languages on a 64-hex commit with no errors, 0 alerts.
- ~~How long does a lavapipe Scripted Run of the sample take?~~ 5 to 9 s (M1 slice 14, nightly on GitHub's `ubuntu-latest`, llvmpipe with LLVM 22.1.2): each `MainMenuRunTests` run starts the game, waits out the 3 s splash, walks every menu item and setting and quits in 240 to 430 Frames. The first run of the process takes longest (8.9 s, with empty pipeline and shader caches), the next ones 5.0 and 5.2 s; the project takes 23 s. That fits the nightly; it stays out of the pull-request jobs, which have no GPU.
- ~~How long does the dawn Scripted Run take on lavapipe?~~ 221 s for 544 Frames (M2 slice 20, nightly run 49176245751, the same llvmpipe): `DawnRunTests` plays the morning at 192 × 108 with a 0.25 s fake step, starting the game, warping through moonrise and sunrise, walking about 4 m and taking three screenshots. At about 0.4 s a Frame, the run stays small and the step coarse; the `gpu-tests` job takes about 9 min with it.
- Local `dotnet test` was reported to crash with an access violation (0xC0000005) in `Swapchain.EndFrame`, on main too, always while two or more `dotnet test` runs from different worktrees ran at once on one real GPU: several processes, each with its own Vulkan instance and windows, presenting together. Not reproduced on an RTX 5090 (driver 617.14): five full runs, four `Gpu`-only runs, nine `Gpu`-only runs three at a time and nine full runs three at a time all passed, and `EndFrame` hands `vkQueueSubmit2` and `vkQueuePresentKHR` only stack locals and live handles, so nothing points at the engine. If it comes back, run one `dotnet test` at a time, with `--max-parallel-test-modules 1` for `Gpu` tests as the nightly does, and keep the dump (`--crashdump`) to name the faulting module.

## Sources

[testing.md](../research/testing.md) · [ci-cd.md](../research/ci-cd.md) · [architecture.md](architecture.md#testing) · [ADR 0006](../adr/0006-pure-deterministic-generators.md)
