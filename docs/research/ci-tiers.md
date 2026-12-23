# CI tiers: what a merge waits for (CaelithasEngine) - 2026-12

Date: 2026-12-17. Legend: [V] = fetched and read this session; [M] = search snippet or memory only, re-verify; [A] = our analysis, not a source's claim.

Builds on [reference-image-ci.md](reference-image-ci.md) (sharding, capture runs, llvmpipe determinism) and [ci-cd.md](ci-cd.md). The decision it supports is in [ci-pipeline.md](../design/ci-pipeline.md#ci-tiers).

## 1. Where the waiting went

Measured on GitHub's `ubuntu-latest` (4 vCPUs) with Mesa 26.2.4 lavapipe, from job timings and TRX files. [V]

- **What sessions waited for.** The nightly took about 40 min (37 of them the fuzz job, runs 49807994992 and 50010310548), or about 10 min with `-f fuzz=false`. A full capture run took 10 to 45 min: slice 23's capture job ran 44 min (run 50032252621), of which the forest Scripted Run alone took 1537 s for 564 Frames on an EPYC 9V74.
- **The PR's Gpu shards** (run 50032392349, not required) took 5.1 to 9.1 min each, about 2 min of it setup. The `kingdoms` shard was set by the dawn morning: 206 to 300 s here, 594 s for 747 Frames in another run.
- **A fixed start dominates the fixtures.** Every `Gpu` test pays about 11 s before its first Frame (window, device under validation, shaders, llvmpipe's JIT): the nine `ViewTests` rows take 11 to 12.5 s each. 56 `Gpu` tests not marked `Slow` sum to about 16 min, about 10 of them this start.
- **The runner's CPU sets the speed.** One shard ran on an AMD EPYC 7763, 9V45 or 9V74, or an Intel Xeon 6973P-C, 6975P-C, 8370C or 8573C. `FoliageTests` took 126 s on an EPYC 7763 and 72 s on an EPYC 9V45; the Impostor bake 126 s and 80 s (runs 50037438686 and 50037444603). A budget needs that 1.8 times of headroom.

## 2. How comparable projects tier CI

**Findings**
- **Mesa** runs pre-merge CI only once a merge request is assigned to the merge bot (Marge), and aims for pipelines of 20 to 30 min, test-farm jobs under 15 min and about 10 min of deqp-runner time, kept short by running a fraction of each list per job (`DEQP_FRACTION`). Post-merge testing covers what lands on `main`. [V] [Mesa CI](https://docs.mesa3d.org/ci/index.html)
- **Bevy**: `ci.yml` runs build and tests on pull requests. The heavy jobs (wasm and Android builds, Linux Vulkan on Mesa under Xvfb and Windows DX12 example runs, screenshot comparison) skip pull requests and run on the merge queue and on pushes to `main`; a pull request runs only the macOS Metal example. [V] [ci.yml](https://raw.githubusercontent.com/bevyengine/bevy/main/.github/workflows/ci.yml), [validation-jobs.yml](https://raw.githubusercontent.com/bevyengine/bevy/main/.github/workflows/validation-jobs.yml), [example-run.yml](https://raw.githubusercontent.com/bevyengine/bevy/main/.github/workflows/example-run.yml)
- **wgpu** runs its GPU tests on software devices (Mesa lavapipe on Linux, WARP on Windows) in pull-request CI with 30 min job limits, and the same workflow also runs daily (`0 6 * * *`); some Windows jobs run only on that schedule. [V] [ci.yml](https://raw.githubusercontent.com/gfx-rs/wgpu/trunk/.github/workflows/ci.yml)
- **Godot** runs one umbrella workflow on pull requests, building each platform only when sources changed; no scheduled workflow was found. [V] [runner.yml](https://raw.githubusercontent.com/godotengine/godot/master/.github/workflows/runner.yml)
- **Chromium**: the Commit Queue runs a curated set of suites on a curated set of platforms; slow or expensive tests run only on post-commit CI builders, which catch failures after landing. [V] [cq.md](https://chromium.googlesource.com/chromium/src/+/main/docs/infra/cq.md) When a sheriff reports a failure, the author is told to revert first and ask questions later. [V] [commit_checklist.md](https://chromium.googlesource.com/chromium/src/+/master/docs/commit_checklist.md) ChromiumOS sheriffs ask for a revert when a fix takes more than a few minutes. [M] [sheriff FAQ](https://chromium.googlesource.com/chromiumos/docs/+/163a39e6eb1fead15c683e390cc027668ad503da/sheriff_faq.md)
- **LLVM** prefers reverting to green over fixing forward: revert, investigate offline, reland. [V] [Developer Policy, patch reversion](https://llvm.org/docs/DeveloperPolicy.html)

**Answer**: Everyone splits "safe to merge" from "did anything drift". The pre-merge set is curated and kept to minutes (Mesa about 10 min of tests per job, Chromium's CQ, Bevy's PR set); the slow, broad set runs after landing (Chromium's waterfall, Bevy's merge queue and `main`, wgpu's daily run), and a post-merge failure is answered by a revert first. [A] Our version: a required PR tier of 10 min or less, the slow scene walks nightly on `main`, fuzz weekly, budgets on local GPUs.

## 3. GitHub Actions mechanics

**Findings**
- A job skipped by its job-level `if` reports success and does not block a required check; a whole workflow skipped by a path filter leaves its checks pending, which blocks a merge if it is required. A job that `needs` a failed job is skipped unless its `if` uses `always()`. [V] [Control jobs with conditions](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-jobs-with-conditions), [Troubleshooting required checks](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/collaborating-on-repositories-with-code-quality-features/troubleshooting-required-status-checks)
- `schedule` takes five-field cron in UTC, day of week 0 to 6; it runs on the default branch only, and `github.event.schedule` holds the cron string that fired. Scheduled workflows in a public repository stop after 60 days without activity. [V] [Events that trigger workflows](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows)
- Free plan: 20 concurrent jobs on standard runners; a public repository's `ubuntu-latest` has 4 vCPUs and 16 GB. [V] [Limits](https://docs.github.com/en/actions/reference/limits), [GitHub-hosted runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
- A reusable workflow is called as a job (`uses: ./.github/workflows/x.yml`, at the caller's commit) and takes `needs` and `if` like any job. [V] [Reuse workflows](https://docs.github.com/en/actions/using-workflows/reusing-workflows) That a failed called job fails the caller's job is not stated in words. [M] We saw it in the nightly: a failing `gpu-tests` shard fails its `gpu-tests` job. [A]

**Answer**: Call `gpu-tests.yml` from `ci.yml` as a job gated by a path-filter output, and let the always-on `ci-gate` accept `success` or `skipped`; a separate path-filtered workflow could never be required. Two crons in one nightly workflow give one run a day and let the fuzz job pick Sunday's by `github.event.schedule`. [A]

## 4. Synchronization validation and resolution in the walks

**Findings**
- Synchronization validation checks the memory accesses of recorded commands against the barriers, events, render pass dependencies and semaphores between them, which costs CPU time at record time. [V] [Khronos, syncval usage](https://github.com/KhronosGroup/Vulkan-ValidationLayers/blob/main/docs/syncval_usage.md)
- A/B in one job, so one CPU: the same classes four times, synchronization validation on, off, on, off (`VK_EXT_validation_features` left out for "off"; the core checks stay). [V] Seconds:

| Classes (runner) | on, cold | off | on, warm | off |
| --- | --- | --- | --- | --- |
| `DawnRunTests`, the morning walk (Xeon 6973P-C) | 267.4 | 259.2 | 254.3 | 251.9 |
| `FoliageTests`, `ImpostorTests` (Xeon 8573C) | 277.1 | 268.4 | 268.7 | 268.5 |
| `ExposureTests`, `TerrainRenderingTests` (EPYC 9V74) | 375.7 | 364.0 | 362.8 | 362.3 |
| `ViewTests`, `AtmosphereTests` (EPYC 7763) | 186.7 | 175.8 | 178.8 | 176.2 |

- The warm passes differ by 1% at most, the dawn walk's by 0.9%; the first pass of a job is 3 to 5% slower whatever the mode (cold caches). [V]
- The forest at full density was not measured: its A/B run was cancelled 28 min into its first pass. It records about 216 indirect commands a Frame (DrawCounts, run 50032252621); lavapipe's time there goes to its 5.4 million triangles. [A]
- The walks already draw at 192 × 108, and the forest's counts do not depend on the window size (slice 23). [V]

**Answer**: Synchronization validation costs the walks next to nothing, so they keep it: turning it off would lose hazard checks in the scenes no fixture builds and save under 1%. A lower resolution has nothing left to give. What costs is lavapipe drawing the scenes, which only fewer Frames or a smaller scene would cut. [A] If the forest walk ever needs cutting, A/B it first: an environment switch around `VK_EXT_validation_features` in `GpuDevice.Create` on a throwaway branch, both modes in one job.

## 5. Options for us

| Option | PR wait | Coverage | Verdict |
| --- | --- | --- | --- |
| Gpu tests (not `LocalGpu`) in the required gate, five shards, path-filtered | 6 min 52 s for the whole PR tier (section 6) | Every fixture test on every rendering PR, now blocking | **Take** |
| Scene walks nightly only | Saves the dawn run's 7 to 9 min | The nightly's Gpu tests take 32 min, and a walk near its hang limit on a slow runner still fails runs | Superseded: walks leave CI (section 7) |
| A small fixed scene of the sample in the PR tier | 4 to 7 min for one shard (section 7) | Streaming, cut-out foliage, Impostors, shadows, both presets | Reject: too slow on lavapipe, and near the budget on a slow runner |
| Whole-game walks on real GPUs only (`LocalGpu`), a smoke run reported in each rendering PR | None | Lavapipe keeps fixed scenes over a few Frames; walk checks that are not pictures go headless | **Take** (the maintainer's decision) |
| Synchronization validation off in the long walks only | None | Loses hazard checks in the walks' scenes for under 1% (section 4) | Reject |
| Lower the walks' resolution | None | They already draw at 192 x 108 | Nothing to take |
| Fuzz weekly | None | Parsers change rarely; a dispatch can ask for it | **Take** |
| Merge queue (Bevy) | None | Catches merge skew before `main` | Later: one maintainer and few parallel merges |
| Share the 11 s start across a class's tests (one device or one Slang cache) | Up to 10 of the 16 min of fixture time | Same tests | Follow-up: a test-design change |
| Larger or self-hosted runners | Faster shards | — | Out: the maintainer's call; self-hosted is unsafe on a public repository |

## 6. The PR tier as built

Measured on PR #132's first run with five shards (run 50055651862), before the walks left CI: **7 min 33 s** from the pull request event to `ci-gate`. [V]

| Job | Wall | Tests |
| --- | --- | --- |
| `build-test` | 3.2 min | Build, headless tests, `Cook --check`, `Preview --check` |
| `lfs-assets` | 1.4 min | |
| `gpu (rest)` | 4.5 min | 20, 2.4 min |
| `gpu (views)` | 5.1 min | 10, 3.1 min |
| `gpu (impostors)` | 5.9 min | 3, 3.8 min (the Impostor bake 133 s) |
| `gpu (exposures)` | 5.9 min | 11, 3.6 min |
| `gpu (terrain)` | 7.0 min | 12, 4.6 min (on a Xeon 8573C) |

Each Gpu job spends about 2.4 min before its tests: checkout, .NET, Mesa from apt, restore and build. The `changes` job before and `goldens` and `ci-gate` after add about 20 s. [V]

Without the walks (run 50086076108, `main` with #135), the PR tier took **6 min 52 s**: shards 5.1 to 5.6 min, `build-test` 2.9 min. The nightly took **6 min 24 s** (run 50086072112), its Gpu tests 5.8 min and the Linux AOT job 6.3 min. With the walks in its `full` run it had taken 32 min 24 s (run 50057113657), and before the tiers, with the forest, about 44 min (run 50032252621). [V]

## 7. Scene runs on lavapipe

Tried on PR #132 before the maintainer's decision, then dropped. `ForestSceneTests` played the sample as wired: Play, jump to 30 min after sunrise, face the forest's edge, settle and screenshot in Photoreal, then in Anime. It used one individual per species, a few hundred trees, shrubs and rocks within 150 m, and sparse grass, at 256 x 144. [V]

- **Each Frame costs about 1.4 s** on GitHub's lavapipe, whatever the window: the terrain alone is about 2.1 million triangles, as the sample clamps its pixel error for small windows. [V]
- **Settling takes over 200 Frames.** About 100 to 180 wait on streaming, which per-Frame budgets bound (terrain integration, uploads, Nodes and meshes a Frame), and about 50 more go to the exposure closing in from night after the time jump. [V]
- **The run took 242 to 456 s** (runs 50070772332, 50073025425, 50075562813, 50079771692), set more by the runner's CPU (an EPYC 7763 is the slowest) than by a warm Asset Cache, which saved about a minute. The PR tier took 7 min 50 s to 10 min 33 s with it. [V]
- The morning walk itself ran past the 15-minute hang limit on PR #134, which changed no Generator output. [V]

**Answer**: multi-Frame scenes of the sample cost minutes on lavapipe however small the content, so the maintainer took them out of CI. Lavapipe keeps fixtures that build their scene in place and draw a few Frames; whole-game runs are local, on a real GPU, and each rendering or sample PR reports one. A single-Frame picture of the sample would need a way to pre-place its scene without streaming, which does not exist yet. [A]

## 8. What a Gpu test's start costs

Measured 2026-12-23 with a probe in the test hosts, on lavapipe (runs 51356533132 and 51360749644) and on a laptop RTX 3070 (115 W), validation on. Seconds for one Renderer that draws a View: [V]

| Part | Lavapipe, cold | Lavapipe, shaders shared | RTX 3070, cold | RTX 3070, shaders shared |
| --- | --- | --- | --- | --- |
| Compile 34 shaders | 8 to 13.6 | 0.01 | 5.2 to 5.9 | 0.02 |
| Create 58 to 95 pipelines | 3.6 to 9 | the same | 3.9 to 6.9 | the same |
| Check the GPU's noise | 0.7 to 1.2 | 0.3 to 0.6 | 0.5 | 0.02 |
| Window, device, swapchain and the rest | about 0.2 | about 0.2 | about 0.6 | about 0.6 |

- **The pipelines' cost is the validation layer.** With it off, the same pipelines take 0.6 to 0.8 s instead of 3.7 to 4.1 on an EPYC 9V45, and 0.4 to 0.7 s instead of 3.9 to 17 on the RTX 3070 (17 s for the 150 pipelines of `MotionTests`' still scene). [V] Its shader checks run again at each pipeline; we did not look for the cause inside the layer. [A]
- **Sharing the driver's pipeline cache saves nothing worth having.** Lavapipe stores no pipelines (its blob is 20 bytes), and on the RTX 3070 the pipelines took 3.7 to 5.5 s with a shared blob against 3.9 to 6.9 s without. [V]
- **The runner's CPU** makes the same tests take 1.7 times as long on a Xeon 8573C as on an EPYC 9V45, and 1.3 times as long as on a Xeon 6975P-C. [V]
- **The order of the tests does not matter to their result.** With collections, classes, methods and cases all reversed (run 51366265712), the 83 `Gpu` tests passed with their goldens but for `NoiseProbeTests`, which also fails on its own on `main` (run 51367806011): the start-up noise check times out in the first Renderer of a process (#358, fixed since). [V]
- **A broken shader still fails.** A syntax error in `taa.slang` failed all three tests that use TAA, although other tests had run before them in the process (run 51364351732), and a changed Fresnel term failed the sunrise goldens (run 51364380003). [V]
- **The budget fails a slow run.** With sharing off and the old `views` shard, the same tests took 11.7 min on an EPYC 9V74 and the job failed with the slowest tests named (run 51364163001). [V]

**Answer**: share the compiled shaders between the tests of a process, and nothing else. What a start still costs is validation, which stays on, so only fewer Renderers would save more. [A]
