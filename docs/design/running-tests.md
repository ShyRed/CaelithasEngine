# Running tests

Status: in force · Packages: `tests/*`

What a session runs on its own machine, and what keeps the suite fast. Split out of [testing-and-ci.md](testing-and-ci.md), which decides what to test and which tier a test runs in. What CI runs is in [ci-pipeline.md](ci-pipeline.md).

## What to run locally

The maintainer's rule of 2026-12-23, for people and agents:

- **Run what the change can affect,** in Release: the changed package's test project, or only the classes that cover the changed code (`--filter-class "*.ImpostorTests"`), and the projects of the packages that use what changed. After a wide change, such as one in `Core`'s public behaviour, pick the classes closest to it and leave the breadth to CI.
- **Rendering or sample changes add the `LocalGpu` smoke run** ([command](ci-pipeline.md#local-real-gpu-runs)).
- **CI covers the rest.** Before every merge the PR tier runs every small test, and the `Gpu` tests on lavapipe when the change can reach them. `Slow` tests and Windows wait for the nightly, so run the `Slow` tests your change can affect ([which tier](testing-and-ci.md#which-tier-a-test-runs-in)). No session runs the whole suite locally, not even once at the end.
- **The PR says both:** the summary line of each local run, and what was left to CI.

## The nightly run on a real GPU

One full run a night on the laptop's GPU catches what only a real GPU shows, such as a driver's validation errors. The orchestrator starts it by hand, when no session needs the machine:

```bash
git lfs pull
dotnet run -c Release --project tools/CaelithasEngine.Cook -- samples/CaelithasKingdoms/assets --out artifacts/packs/caelithaskingdoms.cpack
dotnet test -c Release --filter-not-trait Category=Quarantine
```

A failure is fixed or reverted the next morning, as for a red nightly ([ci-pipeline.md](ci-pipeline.md#ci-tiers)). Lavapipe may not show it, so look for the change by rerunning the failing class on that GPU.

## Keeping it fast

- **Small tests only in the PR suite:** one process, no sleeps, no real network, files only in a per-test temp folder, no GPU or audio device. Over 1 s means the `Slow` trait. `Gpu` tests are the exception, in their own job ([which tier](testing-and-ci.md#which-tier-a-test-runs-in)).
- **No clock:** `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer (`tests/BannedSymbols.txt`). Use `Eventually.Until(condition)` and fake time. One place reads the real clock: `Eventually` itself, only to fail a wait that still goes on after two minutes, naming what it waited for, instead of hanging the run (#325). A test's result never depends on it.
- **Share expensive fixtures** (a generated Surface, a compiled shader set) through xUnit collection or assembly fixtures. Results that are pure can be cached on disk under `artifacts/test-cache/`, keyed like the Asset Cache.
- **Parallel by default.** Tests that measure allocations or use process-wide state go in one serial collection.
- **`Gpu` tests run one process at a time** on a machine (#206). A whole-solution `dotnet test` starts test projects at once, and GPU tests sharing a GPU failed validation and goldens that pass alone. Before its first `Gpu`-trait test, a test process takes a per-user, machine-wide named mutex and holds it until it exits (`GpuTestLockAttribute` in `tests/Common`). Tests outside the serial collection never wait, and the lock also holds between worktrees, which `--max-parallel-test-modules 1` cannot: that flag orders one run's modules only, and serialises the headless ones too. So a `Gpu` test goes in the serial collection and starts its GPU device and window inside the test method: xUnit runs constructors and fixtures before the lock is taken. The type's remarks give its limits: hang dumps, `TMPDIR` on Linux, other accounts.
- **Watch the clock:** CI prints the ten slowest tests. Any test that drifts over its size limit gets fixed or moved within a week.

## Sources

[testing-and-ci.md](testing-and-ci.md) · [ci-pipeline.md](ci-pipeline.md) · [ci-tiers.md](../research/ci-tiers.md)
