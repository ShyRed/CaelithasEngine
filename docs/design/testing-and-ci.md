# Testing and CI

Status: designed; the skeleton has the layering tests and a first CI workflow · Packages: `CaelithasEngine.Testing`, `tests/*`

A small, fast suite that tests behaviour gives more confidence than a large one that tests methods. This doc decides what we test, what we never test, how big and how fast the suite may get, and what CI runs when. It applies to people and AI agents equally. Agents get the short version in [AGENTS.md](../../AGENTS.md#tests). The CI workflows are in [ci-pipeline.md](ci-pipeline.md). The evidence is in [testing.md](../research/testing.md) and [ci-cd.md](../research/ci-cd.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Unit of test | One **behaviour** of a package's public interface, never one method or class | Tests survive refactors and read as requirements |
| Shape | Sociable tests through the package seam with real internals; fakes only at GPU, window, audio, microphone, network, clock and filesystem edges | Real code catches real bugs. Over-mocked tests only pin the current implementation |
| Mocks | State assertions and recording fakes. `Received()` only when an outbound effect is itself the behaviour | Interaction tests break on every refactor |
| Data-shaped contracts | One property test (CsCheck) or golden test instead of many examples | More cases in fewer tests |
| Coverage | No percentage gate. Nightly mutation testing (Stryker.NET) on changed code is the quality signal, tracked as a trend | Coverage targets get gamed. Surviving mutants show missing behaviour tests |
| PR suite | Small tests only, under 60 s for the whole solution, no single test over 1 s. `Gpu` fixture tests run beside it in their own sharded job | Fast feedback keeps people and agents running the suite |
| Slow work | `Gpu` tests in CI render single-digit Frames of fixed scenes, in the required PR tier; whole-game Scripted Runs are `LocalGpu`, real GPUs only; headless `Slow` runs nightly, `Fuzz` weekly; performance lives in the Bench tool, never in tests | A merge waits 10 min at most, and nothing is lost ([which tier](#which-tier-a-test-runs-in)) |
| Flaky tests | Fixed or quarantined (`Quarantine` trait plus an issue) within a day. No automatic retries | Retries hide real races. The retry extension's licence is also not MIT |
| CI | Tiers ([ci-pipeline.md](ci-pipeline.md#ci-tiers)): a required PR tier of 10 min or less (Linux, Gpu tests on rendering PRs); Windows when asked; full matrix, AOT and audit nightly; fuzz weekly; whole-game runs, budgets and visual approval on local GPUs; releases from tags | Merge on a green PR tier; a red nightly is fixed or reverted the next morning |
| Releases | Tag `v*` → pack once → attest → NuGet Trusted Publishing (OIDC, no stored API key) | No long-lived secrets, and provenance for every package |

## What we test

| Kind | Use it for | Lives in |
| --- | --- | --- |
| **Behaviour test** | What a package promises: "a Zone rebases without moving bodies", "Interest drops an entity past view distance plus margin" | `tests/<Package>.Tests/<Area>/` |
| **Property test** (CsCheck) | Laws that hold for all inputs: frame conversions round-trip, serialisers round-trip, Rails positions are continuous in time | Same, `…Properties.cs` |
| **Golden test** | Hashes of a Generator's Gameplay Output for fixed Recipes ([ADR 0006](../adr/0006-pure-deterministic-generators.md), [0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Visual Output gets `GoldenTest.CheckPure`, its property tests and Preview's FLIP Drift Bound instead ([generator-contract.md](generator-contract.md#checking-generator-output)). [Verify](https://github.com/VerifyTests/Verify) snapshots only where a human must read the diff, such as a generated shader header | Same |
| **Contract test** | Every fake we ship (loopback Transport, headless window, fake clock, null audio backend) passes the same suite as the real adapter, so fakes can't drift | `tests/<Package>.Tests/Contracts/` |
| **Allocation test** | "Zero bytes per frame, tick, entity, packet" for hot paths | Serial collection, small |
| **Scenario test** | Deterministic multi-tick simulations: a Session with bots on loopback, a Vehicle replayed against the Authority with lag | `Slow` if over 1 s |
| **Analyzer test** | A rule flags what it should and nothing else: rows of source strings compiled against `Core`, one theory per rule (`CaelithasEngine.Generators.Tests`) | `tests/CaelithasEngine.Generators.Tests/` |
| **Layering test** | Package references follow [architecture.md](architecture.md#package-layers) | `CaelithasEngine.Architecture.Tests` |
| **Scripted Run** | The sample game on a real GPU: screenshots, GPU timings, exit codes | `LocalGpu` for a whole-game walk; the menu's short runs are `Gpu` tests |
| **Fuzz** (SharpFuzz) | Parsers and network message readers: today the Pack table of contents, the KTX2 header, Ogg pages, cooked meshes (`MeshFile`), and glTF models (GLB, JSON and accessors) through Cook's importer (`tools/CaelithasEngine.Fuzz`) | Weekly `fuzz` job, crashes become regression tests |

### Which tier a test runs in

Traits decide it ([ci-pipeline.md](ci-pipeline.md#ci-tiers)). A test carries `[Trait("Category", …)]` on its class or method.

| Traits | Runs in | For |
| --- | --- | --- |
| none | PR tier, `build-test` | Small tests: under 1 s, no GPU |
| `Lfs` | PR tier, `lfs-assets` | Tests that read Git LFS content |
| `Gpu` | PR tier, `gpu` (sharded, when the path filter fires), and nightly | **Fixture tests** on lavapipe: a fixed scene built for the test, single-digit Frames (an allocation check's runs aside), a small window (64 × 48 to 320 × 320), under validation with synchronization validation; and the sample's short menu Scripted Runs |
| `Slow` | Nightly | A headless test over 1 s |
| `Gpu` + `LocalGpu` | A real GPU only, never CI | **Whole-game Scripted Runs** that stream a scene over many Frames, such as the morning and the forest walks (`DawnRunTests`); no goldens, screenshots for a person. A rendering or sample PR reports one ([smoke run](ci-pipeline.md#local-real-gpu-runs)) |
| `Fuzz` | Weekly | Fuzz-derived tests and AFL++ |
| `Quarantine` | Nightly report, never fails | A flaky test, with an issue, for a day at most |

- A new `Gpu` test is a fixture test: it builds its scene in place, without waiting for streaming, and draws a few Frames. When one grows past about 90 s on lavapipe, make it smaller (fewer Frames, a smaller window, a shared fixture). A test that has to play the game is `LocalGpu`.
- Moving a test between tiers is fine; deleting coverage is not, and neither is moving a test out because it fails.
- What a walk checks that is not a picture belongs in a headless test where the logic allows, such as the forest's density and streaming (`KingdomsTests`). The walks' goldens are retired (2026-12-17): a requirement change, the maintainer's, not a loosened test.

### Screenshot goldens

Decided in M1 slice 12 ([research](../research/screenshots.md)):

- **Per renderer, never across GPUs.** A golden lives at `tests/<Project>/Goldens/<renderer>/<name>.png`, next to the test that takes it, copied to the build output. The renderer key is the driver's first word from the timing report (`llvmpipe`, `nvidia`).
- **CI compares lavapipe with lavapipe only.** The Gpu tests fail when an `llvmpipe` golden is missing. A GPU without goldens saves its screenshot for a person to check and passes.
- **Renderer goldens draw fixture content:** meshes and maps frozen once from a Generator under `tests/<Project>/Fixtures/`, with their Provenance, and flat materials, so a Generator's Look Revision bump moves none of them. Exceptions: `materials-parallax` and `terrain-corner*` still draw the Material Texture Generator's 256-texel maps, about 1.5 MB to freeze ([#162](https://github.com/ShyRed/CaelithasEngine/issues/162)), and `terrain-far-field` its 64-texel ones, faint past 128 m; the sun's glare draws the PSF the renderer bakes from the Glare Generator, which belongs to the renderer, not to the art.
- **Scene goldens of sample content**, single-Frame fixed scenes of Generator art (none yet: the camera stops have none, the maintainer, 2026-12-19, as lavapipe draws too slowly), compare by FLIP within the Drift Bound or a bound the test records (`Goldens.AssertLooksLike`), and move with the art's Look Revision.
- **Rule:** decoded pixels, never PNG bytes. Fail when any channel is more than 16/255 off, or more than 0.1% of pixels are more than 2/255 off (×257 for 16-bit). Mesa's own trace CI is exact per device; we allow a little for llvmpipe's per-CPU code paths until nightlies show it is bit-exact, then tighten.
- **On failure** the screenshot goes to `artifacts/screenshots/<renderer>/`, and to its golden's path under `artifacts/goldens/`, which CI uploads as the `goldens` artefact. A golden changes in a reviewed commit, checked by eye; a Mesa bump updates every golden in one commit. How to capture and verify one: [ci-pipeline.md](ci-pipeline.md#capturing-goldens).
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

- **Small tests only in the PR suite:** one process, no sleeps, no real network, files only in a per-test temp folder, no GPU or audio device. Over 1 s means the `Slow` trait. `Gpu` tests are the exception, in their own job ([which tier](#which-tier-a-test-runs-in)).
- **No clock:** `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer (`tests/BannedSymbols.txt`). Use `Eventually.Until(condition)` and fake time. One place reads the real clock: `Eventually` itself, only to fail a wait that still goes on after two minutes, naming what it waited for, instead of hanging the run (#325). A test's result never depends on it.
- **Share expensive fixtures** (a generated Surface, a compiled shader set) through xUnit collection or assembly fixtures. Results that are pure can be cached on disk under `artifacts/test-cache/`, keyed like the Asset Cache.
- **Parallel by default.** Tests that measure allocations or use process-wide state go in one serial collection.
- **`Gpu` tests run one process at a time** on a machine (#206). A whole-solution `dotnet test` starts test projects at once, and GPU tests sharing a GPU failed validation and goldens that pass alone. Before its first `Gpu`-trait test, a test process takes a per-user, machine-wide named mutex and holds it until it exits (`GpuTestLockAttribute` in `tests/Common`). Tests outside the serial collection never wait, and the lock also holds between worktrees, which `--max-parallel-test-modules 1` cannot: that flag orders one run's modules only, and serialises the headless ones too. So a `Gpu` test goes in the serial collection and starts its GPU device and window inside the test method: xUnit runs constructors and fixtures before the lock is taken. The type's remarks give its limits: hang dumps, `TMPDIR` on Linux, other accounts.
- **Watch the clock:** CI prints the ten slowest tests. Any test that drifts over its size limit gets fixed or moved within a week.

## Native code

Our C and C++ shims ([native-code.md](native-code.md)) are tested twice. Their behaviour as the engine uses them is tested in C#, through `LibraryImport`, like any package. Each one also has a small native harness that `ci.yml`'s `native-test` job runs in the PR tier whenever native code changes. Sanitizers find memory and undefined-behaviour bugs only on the code paths that run ([Clang ASan](https://clang.llvm.org/docs/AddressSanitizer.html)), so the harness exists to run them.

- **Calls every exported entry point directly**, not through P/Invoke, on heap buffers of exactly the size its contract gives, so AddressSanitizer catches any read or write past them. An entry point that needs a GPU device gets its argument and error paths here; its GPU work is covered by the package's `Gpu` tests.
- **Asserts behaviours, as C# tests do:** round trips within a stated error bound, results that depend only on their inputs, empty input writing nothing. Never the bytes of one encoder version: the C# goldens pin those.
- **Plain C++ with CTest, no test framework:** a `main` that returns non-zero on failure, registered with `add_test`. It builds with the package's strict warnings.
- **Runs three ways:** GCC and Clang with ASan and UBSan, halting on the first report (`-fno-sanitize-recover=all`, [Clang UBSan](https://clang.llvm.org/docs/UndefinedBehaviorSanitizer.html); `float-cast-overflow` named, as GCC's `undefined` group leaves it out, [GCC](https://gcc.gnu.org/onlinedocs/gcc/Instrumentation-Options.html)), and MSVC without sanitizers. The harness fails to build if the sanitizers were asked for but are off.
- **Stays fast:** `texenc`'s builds and runs in under a minute a job. A harness over about 10 s of run time moves its slow cases to the nightly.

## CI and CD

The tiers, workflows, their triggers and budgets, the pipeline rules (build once, pinned actions, audit, LFS, SourceLink), the merge and nightly-failure rules and the open questions are in [ci-pipeline.md](ci-pipeline.md). In short: a required PR tier of 10 min or less is all a merge waits for; scene walks, the full matrix and the audit nightly; fuzz weekly; budgets and visual approval on local GPUs; releases from tags.

## Sources

[testing.md](../research/testing.md) · [ci-cd.md](../research/ci-cd.md) · [ci-pipeline.md](ci-pipeline.md) · [architecture.md](architecture.md#testing) · [ADR 0006](../adr/0006-pure-deterministic-generators.md)
