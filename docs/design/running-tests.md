# Running tests

Status: in force · Packages: `tests/*`

What a session runs on its own machine, and what keeps the suite fast. Split out of [testing-and-ci.md](testing-and-ci.md), which decides what to test and which tier a test runs in. What CI runs is in [ci-pipeline.md](ci-pipeline.md).

## What to run locally

The maintainer's rule of 2026-12-23, for people and agents:

- **Run what the change can affect,** in Release: the changed package's test project, or only the classes that cover the changed code (`--filter-class "*.ImpostorTests"`), and the projects of the packages that use what changed. After a wide change, such as one in `Core`'s public behaviour, pick the classes closest to it and leave the breadth to CI.
- **Changes of rendering, the sample or a body's Bake stages add the `LocalGpu` smoke run** ([command](gpu-tests.md#local-real-gpu-runs)).
- **CI covers the rest.** Before every merge the PR tier runs every small test, and the `Gpu` tests on lavapipe when the change can reach them. `Slow` tests and Windows wait for the nightly, so run the `Slow` tests your change can affect ([which tier](testing-and-ci.md#which-tier-a-test-runs-in)). No session runs the whole suite locally, not even once at the end.
- **A run can go on while somebody works at the machine:** Scripted Runs and the tests' own windows hear no mouse, keyboard or gamepad and take no focus ([platform.md](platform.md#deaf-in-a-scripted-run)). Timings still need the machine for themselves.
- **The PR says both:** the summary line of each local run, and what was left to CI.

## Checking main on a real GPU

CI has no real GPU, so a change can be green there and still break the game. No rule names every such change beforehand: #531 drew nothing, skipped the smoke run, and broke it with one more Bake stage. So main itself is checked, by the orchestrator, no more than this (maintainer, 2026-12-28: "a good practice and not overdo it"):

| When | What | Takes |
| --- | --- | --- |
| After a group of merges that touched `src/`, `samples/` or `tests/`, at most every two hours | The [smoke run](gpu-tests.md#local-real-gpu-runs) | A few minutes |
| Once a night, if main has changed since the last time | Every `Gpu` and `LocalGpu` test, then the terrain and grass classes [on an AMD GPU](gpu-tests.md#local-real-gpu-runs) | Longer; at most an hour, or it gets shorter |

```bash
dotnet test -c Release --filter-trait Category=Gpu --filter-trait Category=LocalGpu
```

- **The rest stays with CI:** its nightly runs every headless test on both systems, so none of them runs here again.
- **It waits its turn** behind the sessions' own runs, and never beside a measured one.
- **A failure is fixed or reverted the same day,** before more is merged into the same area. Lavapipe may not show it, so look for the change by rerunning the failing class on that GPU.
- **On which machine:** the laptop, or the desktop while the laptop is away.

## Keeping it fast

- **Small tests only in the PR suite:** one process, no sleeps, no real network, files only in a per-test temp folder, no GPU or audio device. Over 1 s means the `Slow` trait. `Gpu` tests are the exception, in their own job ([which tier](testing-and-ci.md#which-tier-a-test-runs-in)).
- **No clock:** `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer (`tests/BannedSymbols.txt`). Use `Eventually.Until(condition)` and fake time. One place reads the real clock: `Eventually` itself, only to fail a wait that still goes on after two minutes, naming what it waited for, instead of hanging the run (#325). A test's result never depends on it.
- **A test that starts a Renderer takes `folder.GpuCache()` as its cache root** (`TemporaryFolder` in `tests/Common`), not a folder of its own. Every Renderer compiles the engine's whole shader set at start, 5 to 13 s with an empty Asset Cache, so the tests of one process share the compiled shaders. Nothing else is shared: Generator output, Impostors and the driver's pipeline cache stay each test's own, because a test must not see that another ran. Shaders are safe to share because their key holds every input of the compile, and because a failed compile is never stored. The shared folder is empty when the process starts, so a changed shader is always compiled from this build's sources. Tests of a cold start, the Asset Cache or the pipeline cache keep a folder of their own (`folder.Combine("cache")`).
- **What is left of a start is validation.** Creating the 58 to 95 pipelines of a Renderer that draws a View takes 4 to 9 s, about 85 % of it the validation layer's shader checks, on lavapipe and on an RTX 3070 alike, and a stored pipeline cache saves none of it ([measured](../research/ci-tiers.md#8-what-a-gpu-tests-start-costs)). Validation stays on, so the way to save it is fewer Renderers: a new assertion joins an existing test before it gets a start of its own.
- **Bake a small Impostor** unless the test looks at its texels: `FixtureContent.WithSmallImpostor`. On lavapipe the default atlas, 144 views of a tree's Level 0 at 2048 texels, took 21 to 35 s of each test that waited for it (#369). A change of MSAA in a test costs too: 10 s of new pipelines each way.
- **Share other expensive fixtures** (a generated Surface) through xUnit collection or assembly fixtures; Body Maps through `SharedBodies` in `Procedural.Tests`. Results that are pure can be cached on disk under `artifacts/test-cache/`, keyed like the Asset Cache.
- **Parallel by default.** Tests that measure allocations or use process-wide state go in one serial collection, in a small class of their own (`ScatterAllocationTests` beside `ScatterTests`). A class put there whole for one such test makes all its tests wait: it cost `Procedural.Tests` half of its run on one core. The reason: when a collection of the oldest generation passes, `GC.GetAllocatedBytesForCurrentThread` counts what is left of the thread's block of 8 KB as allocated, even round no work at all [M], and other tests bring such collections. A test that must stay among the others does the same work again and counts only what allocates each time (`ParallelAllocations`, `GustMapTests`).
- **A pool in a test runs at normal priority:** `new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal })`. A bare `new GenerationPool()` is a game's, below normal priority, and gives a Bake one thread. A nightly runs several test projects at once on four cores, and Windows then gives such threads next to nothing: a shape that takes 2 s wasn't there after 120 s. Linux ignores the priority, but there a whole Bake on one thread took over 120 s too.
- **`Gpu` tests run one process at a time** on a machine (#206). A whole-solution `dotnet test` starts test projects at once, and GPU tests sharing a GPU failed validation and goldens that pass alone. Before its first `Gpu` or `LocalGpu` test, a test process takes a per-user, machine-wide named mutex and holds it until it exits (`GpuTestLockAttribute` in `tests/Common`). Tests outside the serial collection never wait, and the lock also holds between worktrees, which `--max-parallel-test-modules 1` cannot: that flag orders one run's modules only, and serialises the headless ones too. So a `Gpu` test goes in the serial collection and starts its GPU device and window inside the test method: xUnit runs constructors and fixtures before the lock is taken. The wait counts into the test's own time: one of 23 s was reported with 287 s beside another worktree's smoke run, so run a slow `Gpu` test alone before looking for the cause. The type's remarks give its limits: hang dumps, `TMPDIR` on Linux, other accounts. If GPU tests fail at once and name `artifacts/gpu-lost.txt`, an earlier one lost the GPU ([what to do](gpu-tests.md#after-a-lost-gpu)).
- **Watch the clock:** every CI test job prints its ten slowest tests. Any test that drifts over its size limit gets fixed or moved within a week.

## The time budget

Each CI test job has a budget for the wall time of its tests, checked by [test-budget.py](../../.github/scripts/test-budget.py) from the TRX files. Over it the job fails, and so does `ci-gate`, with a message that names the slowest tests; over 80 % of it the job only warns.

| Job | Budget | Measured, slowest runner seen |
| --- | --- | --- |
| `gpu`, each shard | 7 min | 5.5 min on an EPYC 7763; about 6.4 worked out for the slowest runner of 333 jobs, which took 1.23 times as long (2026-12-29) |
| `build-test`, Linux, each [part](ci-pipeline.md#ci-and-cd) | 2.5 min | 2.0 min for `bodies` on the slowest runner of 17 runs, which took 1.7 times as long to build as the fastest (2027-01-01); `procedural` 1.2, `rest` 1.1, the slowest of three runs (2026-12-29) |
| `build-test`, Windows, each part | 5 min | 2.3 min for `bodies` and `procedural` together, before they were two; `rest` 1.0 |
| `lfs-assets` | 1 min | a few seconds |
| Nightly `full-tests`, each [part](ci-pipeline.md#ci-and-cd) | 15 min | 15.9 min for `bodies` and `procedural` together, before they were two (2026-12-31, on Windows); `bodies` took two thirds of their work |

Seven minutes is what fits: with about 2.5 min of setup before the tests, a shard at its budget still ends within the PR tier's 10 min. GitHub's CPUs differ by up to 1.8 times, and one model by about 1.35 times between runs. So the headroom, 1.5 times, is counted from the slowest run seen, not from an ordinary one: a slow runner alone warns at most. The `gpu` shards have less, about 1.1 times: more shards would cost 2.5 min of a runner each on every pull request, and a pull request's jobs already wait up to 4 min for one when several run.

**When a job goes over,** in this order:

1. **Look at the named tests.** If one grew by accident, such as a Renderer with a cache folder of its own, more Frames than the behaviour needs, or a larger picture, fix that.
2. **If a new feature's tests are worth their time,** put them in the shard with the most room, or split a shard in `gpu-tests.yml`. A shard costs about 2.5 min of setup and no waiting.
3. **If one test alone is the problem,** draw fewer Frames or a smaller scene, and show that the test still fails when its behaviour breaks.
4. **Raise a budget last,** in its own commit with the measured times, and never a `gpu` shard's above 7 min: that breaks the 10 min promise. Never skip or loosen a test to get under one.

## Sources

[testing-and-ci.md](testing-and-ci.md) · [ci-pipeline.md](ci-pipeline.md) · [ci-tiers.md](../research/ci-tiers.md)
