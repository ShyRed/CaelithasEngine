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
| PR suite | Small tests only, under 60 s for the whole solution, no single test over 1 s | Fast feedback keeps people and agents running the suite |
| Slow work | `Slow` and `Fuzz` traits run nightly; `Gpu` runs sharded on PRs that can change a picture and nightly; performance lives in the Bench tool, never in tests | PRs stay fast, and nothing is lost |
| Flaky tests | Fixed or quarantined (`Quarantine` trait plus an issue) within a day. No automatic retries | Retries hide real races. The retry extension's licence is also not MIT |
| CI | Linux on every PR; Windows on main and when asked; GPU on rendering PRs and nightly; full matrix, AOT and audit nightly; releases from tags | Under 5 minutes per PR without losing coverage |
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
- **CI compares lavapipe with lavapipe only.** `gpu-tests.yml` fails when an `llvmpipe` golden is missing. A GPU without goldens saves its screenshot for a person to check and passes.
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

- **Small tests only in the PR suite:** one process, no sleeps, no real network, files only in a per-test temp folder, no GPU or audio device. Over 1 s means the `Slow` trait.
- **No clock:** `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer (`tests/BannedSymbols.txt`). Use `Eventually.Until(condition)` and fake time.
- **Share expensive fixtures** (a generated Surface, a compiled shader set) through xUnit collection or assembly fixtures. Results that are pure can be cached on disk under `artifacts/test-cache/`, keyed like the Asset Cache.
- **Parallel by default.** Tests that measure allocations or use process-wide state go in one serial collection.
- **Watch the clock:** CI prints the ten slowest tests. Any test that drifts over its size limit gets fixed or moved within a week.

## CI and CD

The workflows, their triggers and budgets, the pipeline rules (build once, pinned actions, audit, LFS, SourceLink) and the open questions are in [ci-pipeline.md](ci-pipeline.md). In short: Linux on every PR, the slow traits, the full matrix and the audit nightly, releases from tags.

## Sources

[testing.md](../research/testing.md) · [ci-cd.md](../research/ci-cd.md) · [ci-pipeline.md](ci-pipeline.md) · [architecture.md](architecture.md#testing) · [ADR 0006](../adr/0006-pure-deterministic-generators.md)
