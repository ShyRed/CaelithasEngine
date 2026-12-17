# CI pipeline

Status: designed; `ci.yml`, `gpu-tests.yml`, `nightly.yml`, `texenc.yml` and `release.yml` exist · Packages: `.github/workflows/*`

What CI runs, when, and how long it may take, with the answered and open questions about the pipeline. Split out of [testing-and-ci.md](testing-and-ci.md), which keeps the test policy: what to test, what never to test, and the budgets. The evidence is in [ci-cd.md](../research/ci-cd.md).

## CI and CD

| Workflow | Trigger | Runs | Budget |
| --- | --- | --- | --- |
| `ci.yml` | Pull requests, pushes to main | Path filter on pull requests (docs-only changes skip the build; pushes to main always build). Linux: locked restore, Release build with warnings as errors, fast tests (`Category!=Slow&Category!=Gpu&Category!=Fuzz&Category!=Quarantine&Category!=Lfs`) with hang dump and TRX. Windows: on main, or on PRs labelled `windows`. One always-on `ci-gate` job is the only required check | < 5 min warm |
| `gpu-tests.yml` | Pull requests that touch `src/`, `samples/` or a test project with Gpu tests (not a required check); called by the nightly; manual | `Gpu` tests and Scripted Runs on Mesa lavapipe under Xvfb and the Khronos validation layer with synchronization validation, in four shards (below); "no adapter" and "no `Gpu` test ran" are failures, not skips. Uploads every missing or differing golden as one `goldens` artefact | About 10 min; one class about 4 min |
| `nightly.yml` | Schedule and manual; one run per branch at a time | Both OSes, all traits but `Lfs`; `gpu-tests.yml` with `full: true`, which adds the `Slow` Gpu tests: M3's full-density forest Scripted Run; NativeAOT publish of the sample on both OSes, and on Linux the AOT Game playing the morning from the sample's cooked Pack on lavapipe; `restore -p:AuditPipeline=true` (vulnerable packages fail here); Stryker.NET on code changed since the last run (once `stryker-config.json` exists); a report of quarantined tests; the `fuzz` job: `Fuzz`-trait tests, then AFL++ on SharpFuzz-instrumented Core and Cook for five minutes per target, seeded from the test fixtures, failing on any crash and uploading its inputs. A manual run with `-f fuzz=false` skips the fuzz job, to check a branch that changes no parser | About 40 min; about 10 min without fuzz |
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

## Gpu tests and goldens

Decided in the fast-goldens change ([research](../research/reference-image-ci.md)). The single `gpu-tests` job took 30 min, 27.5 of them running tests one at a time, and capturing a golden took one such run per golden.

- **Shards.** `gpu-tests.yml` splits the `Gpu` tests by namespace into jobs, each with its own runner and Xvfb display: `views` (`Rendering.Tests.Views`), `exposures` (`Exposures`, `Noise`, `Materials`), `kingdoms` (`CaelithasKingdoms.Tests`, the morning Scripted Run alone about 10 min since M3 slice 23, most of it generating the forest's Assets into an empty Asset Cache) and `rest`: every other `Gpu` test in any project, so a new namespace always runs. Inside a job, test projects still run one at a time. Rebalance when a shard passes about 8 min.
- **Slow Gpu tests** run only when the workflow gets `full: true`, as the nightly passes it and `-f full=true` does by hand. Today that is M3's exit-criterion run, `DawnRunTests`' full-density forest: lavapipe draws it at about 4 s a Frame under validation, so with its Asset generation it takes more than the 15-minute hang limit. It runs in the `kingdoms` shard after the others, in its own `dotnet test` with a 60-minute hang limit, a generous first bound to tighten once nightlies record its duration, and in a full run every shard's job limit rises from 30 to 90 min. Both of the kingdoms shard's `dotnet test` processes read and write one Asset Cache (`CAELITHAS_TEST_ASSET_CACHE`), so the forest's Assets generate once. Pull requests skip it; they still play the morning, whose dawn scene holds the forest at the Lavapipe quality's 35% density.
- **Pull requests** run it when they touch `src/`, `samples/` or a test project with `Gpu` tests, so a rendering change needs no nightly dispatch. It is not a required check: `ci-gate` stays the only one, and the reviewer reads its result.
- **Measured** on PR #121's first run: about 10 min wall clock instead of 30 (shards 6:52, 8:29, 9:02 and 9:25, each about 2 min of setup), and capturing `views-depth` for one class in 3 min 18 s from dispatch to artefact, byte-identical to the committed golden on an AMD and an AVX-512 Intel runner alike. Mesa's shader cache is not cached: lavapipe writes one (3 MB), but a warm run of that class was no faster (93 s against 70 and 99 s cold).
- **Goldens artefact.** A missing or failing golden is saved at its path in the repository under `artifacts/goldens/` (`Goldens.AssertMatches`), and the run merges the shards' copies into one `goldens` artefact.
- **Capture mode** (`-f capture=true`, which sets `CAELITHAS_GOLDENS_CAPTURE=1`) saves a missing or differing golden instead of failing, so one run captures every golden of a test; every other assertion still fails the test. A capture run never verifies: the commit's own run does.
- **A person still looks at every golden** before it is committed. CI never commits goldens: a `GITHUB_TOKEN` push starts no checks, and the look by eye is the review.

### Capturing goldens

What a rendering session runs, from its branch, pushed:

1. `gh workflow run gpu-tests.yml --ref <branch> -f classes="FoliageTests" -f capture=true` (short class names, space-separated; about 4 min). Leave `classes` empty to capture across every shard (about 10 min). Add `-f full=true` for a `Slow` Gpu test's goldens, such as the forest's.
2. `gh run list --workflow gpu-tests.yml --branch <branch> -L 1`, then `gh run watch <run>`.
3. `gh run download <run> -n goldens -D .` writes each new golden to `tests/<Project>/Goldens/llvmpipe/`. No `goldens` artefact means every golden matched.
4. Look at each PNG, add its row to that folder's `README.md` (the run id and why), commit, push.
5. The push's pull-request run of `gpu-tests.yml` verifies, with the full set. When it fails on a golden, its `goldens` artefact holds the new screenshot: step 3 again.

## Open questions

- ~~Does Stryker.NET's Microsoft.Testing.Platform runner work with xUnit v3?~~ Yes (M0 spike): Stryker.NET 5.2.0 with `test-runner: mtp`, still marked preview, mutated `Core` in about 17 s with no VSTest bridge. On Windows, a Visual Studio Build Tools install without .NET SDKs needs `MSBUILD_EXE_PATH` set to the SDK's `MSBuild.dll`. Linux is untested until the nightly job runs it. That job runs with `--since:main` and stays report-only until argument guards are ignored, because the policy doesn't test them.
- Do Dependabot, MinVer and artifact attestations all work on a SHA-256 git repository? (Smoke-test each before relying on it. Known so far: `dorny/paths-filter` fails on git-based diffs, so it runs only on pull requests.) CodeQL does: its first default-setup run (2026-12-14) analysed both languages on a 64-hex commit with no errors, 0 alerts.
- ~~How long does a lavapipe Scripted Run of the sample take?~~ 5 to 9 s (M1 slice 14, nightly on GitHub's `ubuntu-latest`, llvmpipe with LLVM 22.1.2): each `MainMenuRunTests` run starts the game, waits out the 3 s splash, walks every menu item and setting and quits in 240 to 430 Frames. The first run of the process takes longest (8.9 s, with empty pipeline and shader caches), the next ones 5.0 and 5.2 s; the project takes 23 s. That fits the nightly; it stays out of the pull-request jobs, which have no GPU.
- ~~How long does the dawn Scripted Run take on lavapipe?~~ 221 s for 544 Frames (M2 slice 20, nightly run 49176245751, the same llvmpipe): `DawnRunTests` plays the morning at 192 × 108 with a 0.25 s fake step, starting the game, warping through moonrise and sunrise, walking about 4 m and taking three screenshots. By M3 it took 469 s for 537 Frames (run 49654063014), which sets the `kingdoms` shard's time.
- Local `dotnet test` was reported to crash with an access violation (0xC0000005) in `Swapchain.EndFrame`, on main too, always while two or more `dotnet test` runs from different worktrees ran at once on one real GPU: several processes, each with its own Vulkan instance and windows, presenting together. Not reproduced on an RTX 5090 (driver 617.14): five full runs, four `Gpu`-only runs, nine `Gpu`-only runs three at a time and nine full runs three at a time all passed, and `EndFrame` hands `vkQueueSubmit2` and `vkQueuePresentKHR` only stack locals and live handles, so nothing points at the engine. If it comes back, run one `dotnet test` at a time, with `--max-parallel-test-modules 1` for `Gpu` tests as the nightly does, and keep the dump (`--crashdump`) to name the faulting module.

## Sources

[testing-and-ci.md](testing-and-ci.md) · [ci-cd.md](../research/ci-cd.md) · [reference-image-ci.md](../research/reference-image-ci.md) · [ADR 0016](../adr/0016-target-dotnet-11.md)
