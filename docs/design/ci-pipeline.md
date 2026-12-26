# CI pipeline

Status: designed; `ci.yml`, `gpu-tests.yml`, `nightly.yml`, `texenc.yml`, `codeql.yml` and `release.yml` exist · Packages: `.github/workflows/*`

What CI runs, when, and how long it may take, with the answered and open questions about the pipeline. Split out of [testing-and-ci.md](testing-and-ci.md), which keeps the test policy: what to test, what never to test, which tier a test runs in. The evidence is in [ci-cd.md](../research/ci-cd.md), [reference-image-ci.md](../research/reference-image-ci.md) and [ci-tiers.md](../research/ci-tiers.md).

## CI tiers

Decided 2026-12-17: waiting on slow CI, mostly lavapipe scene walks and capture runs at 20 to 30 min, was the biggest drag on development. The maintainer then took multi-Frame scene runs out of CI altogether: lavapipe draws a scene of the sample at about 1.5 s a Frame, and settling one takes hundreds of Frames ([research](../research/ci-tiers.md#7-scene-runs-on-lavapipe)). Comparable projects split "safe to merge" from "did anything drift" the same way ([research](../research/ci-tiers.md#2-how-comparable-projects-tier-ci)).

| Tier | Answers | Runs | Budget |
| --- | --- | --- | --- |
| **PR, required** | Is this safe to merge? | `ci.yml`: build with warnings as errors, headless tests on Linux (architecture tests and Gameplay Output golden hashes among them), `Cook --check`, `Preview --check` (hashes, and FLIP's Drift Bound for pictures), LFS checks, the [docs lint](#ci-and-cd); when native C or C++ changes, `native-lint` and `native-test` ([native code](native-code.md)); when the path filter fires, every `Gpu` test but `LocalGpu` ones (fixed scenes over a few Frames, under synchronization validation, and the menu's short Scripted Runs) on lavapipe, sharded | **10 min wall at most**; 6 min 52 s measured (run 50086076108); the only thing a merge waits for |
| **On demand** | Give me new goldens | `gpu-tests.yml` dispatched: a capture run, or chosen classes; the Windows build with the `windows` label | Started by the session that needs it |
| **Nightly** (main) | Did anything drift or break broadly? | `nightly.yml`: every PR-tier `Gpu` test again; all tests on both OSes, `Slow` ones included; NativeAOT; audit; mutation; quarantine report | As long as needed; 6 min 24 s measured (run 50086072112) |
| **Weekly** | Deep robustness | Sunday's nightly adds the `fuzz` job (about 40 min); a full mutation run once Stryker runs at all | Long |
| **Local, real GPUs** | Fast, and looks right? | One [full run a night](running-tests.md#the-nightly-run-on-a-real-gpu), started by the orchestrator; whole-game Scripted Runs (`LocalGpu`: the morning and the full-density forest walks), and the smoke run a rendering or sample PR reports ([below](#local-real-gpu-runs)); budgets with the Bench and `--measure` on the maintainer's desktop and laptop GPUs; the [HDR checklist](hdr-checklist.md); the maintainer's look at every golden and sample screenshot | Never in CI |

Rules:

- **Merge on a green PR tier.** `ci-gate` is the only required check; it passes when every PR-tier job passed or was skipped by the path filter. No nightly runs before a merge: a session does not dispatch one to check its branch.
- **CI runs the broad suite, sessions don't.** Locally a session runs only the tests its change can affect ([running-tests.md](running-tests.md#what-to-run-locally)); the PR tier covers the rest before the merge, and the nightly `Slow` tests and Windows.
- **A failing nightly** becomes a fix-or-revert task the next morning. Find the change: the commits since the last green nightly, then the failing class on each with `gpu-tests.yml -f classes=…` if needed. **Revert first** when the fix is not quick (about an hour), then reland the change with its fix through the PR tier. A flaky test is fixed or quarantined within a day ([testing-and-ci.md](testing-and-ci.md#decisions-at-a-glance)).
- **Keep the PR tier at 10 min.** Each test job has a [time budget](running-tests.md#the-time-budget) that fails it. A `Gpu` test in CI renders single-digit Frames of a fixed scene; a whole-game Scripted Run is `LocalGpu`, named in its PR, never moved because it fails ([which tier](testing-and-ci.md#which-tier-a-test-runs-in)).
- **The walks' goldens are retired** (2026-12-17, the maintainer's decision): `morning-night`, `morning-moonrise`, `morning-sunrise`, `forest-edge` and `forest-inside` went with the walks out of CI. That is a requirement change, not a loosened test: the walks keep their other assertions, run locally, and keep their screenshots for a person.
- **No paid larger runners and no self-hosted runners** (the repository is public); revisit larger runners if the shards cannot fit.

## CI and CD

| Workflow | Trigger | Runs | Budget |
| --- | --- | --- | --- |
| `ci.yml` | Pull requests, pushes to main, merge groups | The PR tier. Docs-only pull requests skip the build. Linux: locked restore, Release build, the fast tests (no `Slow`, `Gpu`, `Fuzz`, `Quarantine` or `Lfs` trait) with hang dump and TRX, `Cook --check`, `Preview --check`; Windows with the `windows` label; `lfs-assets` (below); `gpu`, calling `gpu-tests.yml` when `src/`, `samples/`, `tests/Common/` or a project with `Gpu` tests changes; when native C or C++, `cmake/` or the lint configs change (always on main): `native-lint` (clang-format, then clang-tidy over every native package configured with Clang) and `native-test` (every native package with strict warnings and its CTest harness, under ASan and UBSan with GCC and Clang, and with MSVC); `ci-gate` | About 7 min (10 at most) |
| `gpu-tests.yml` | Called by `ci.yml` and the nightly; manual | `Gpu` tests on Mesa lavapipe under Xvfb and the Khronos validation layer, in shards (below); "no adapter" and "no `Gpu` test ran" are failures, not skips. Uploads every missing or differing golden as one `goldens` artefact | 4 to 8 min a shard; one class about 4 min |
| `nightly.yml` | Daily at 02:17 UTC (Sundays with `fuzz`), manual; one run per branch at a time | Both OSes, all traits but `Gpu`, `Fuzz`, `Quarantine` and `Lfs`; `gpu-tests.yml`; NativeAOT publish on both OSes, twenty starts of a NativeAOT process that compiles shaders on four workers (`.github/native-aot/shader-start.cs`, #317), and on Linux the AOT Game loading the cooked Pack, then starting cold three times; `restore -p:AuditPipeline=true`; Stryker.NET on the last day's changes (once `stryker-config.json` exists); quarantined tests; glTF-Validator. Sundays, or `-f fuzz=true`: the `fuzz` job, `Fuzz`-trait tests then AFL++ on SharpFuzz-instrumented Core and Cook, five minutes a target, failing on any crash | About 7 min, set by the Linux AOT job; Sundays about 40, the fuzz job's |
| `texenc.yml` | Changes to the native block encoders or `cmake/`, and manual | Builds `caelithas_texenc` with pinned compilers ([native-code.md](native-code.md#pinned-compilers): MSVC from Build Tools 18.12.1, GCC from `ubuntu-26.04`) and runs Cook's and Procedural's tests on the fresh build, whose goldens must match the committed binaries' output; uploads both binaries ([asset-cook.md](asset-cook.md#texture-and-ogg-import-slice-9)) | About 5 min, the Build Tools install about 1 |
| `release.yml` | Tag `v*` | Full test, `dotnet pack` once with package validation, `actions/attest` provenance, push through NuGet Trusted Publishing from a protected `release` environment, GitHub Release with generated notes (prerelease when the tag has a `-`) | 10–15 min |
| Dependabot | Weekly | Grouped updates for GitHub Actions and NuGet (minor/patch), with lock files refreshed | — |
| `codeql.yml` | Pushes to main, pull requests to main, Mondays, manual | Advanced setup (default setup until 2026-12-18): `actions` and `csharp` (`build-mode: none`), and `c-cpp` from a manual CMake build of every native package, with results in third-party code dropped before upload ([why](native-code.md#codeql)). Default query suite and threat model. Non-blocking: not a required check, so an alert never stops a merge | About 4 min |

Rules:

- **Build once.** Tests run with `--no-build` on the build output, and packs come from the tested build.
- **Native code passes the same bar as C#** ([native-code.md](native-code.md)): warnings as errors on our sources only, sanitizers, clang-tidy, CodeQL. The native jobs find every `src/*/native/CMakeLists.txt`, so a new native package is gated from its first PR. Their tools are pinned: clang-format and clang-tidy by version and hash in `.github/native-tools/requirements.txt`; the compilers are the runner image's.
- **Pin actions by commit SHA** with the version in a comment. Least-privilege `permissions` per job. `concurrency` cancels superseded PR runs.
- **apt packages** install through [apt-install.sh](../../.github/scripts/apt-install.sh): timed downloads, retried from another mirror (#360).
- **Fuzzing tools are an accepted supply-chain risk.** AFL++ comes unpinned from the runner's apt archive, SharpFuzz pinned in `dotnet-tools.json`; both run only in the `fuzz` job, with read-only `permissions`, and nothing they produce ships.
- **NuGet audit warnings stay warnings in normal builds** and fail only in the nightly audit job. Otherwise one new advisory would turn every PR red at once.
- **Trusted Publishing setup** is one-time and manual: a nuget.org policy naming this repository, `release.yml` and the `release` environment, plus a `NUGET_USER` repository variable. The steps are at the top of `release.yml`.
- **Git LFS** holds a sample's source Assets (`samples/*/assets/`) and third-party test Assets (`tests/*/Assets/gltf/`); engine Assets, own fuzz seeds and renderer fixture content (`tests/*/Fixtures/`) stay in plain git ([.gitattributes](../../.gitattributes)). Jobs check out pointers, whose oid is the content's SHA-256, which `NoticeTests` and `Cook --check` read. Only `lfs-assets` and the nightly's Linux `aot-publish` fetch content, sharing one `.git/lfs` cache keyed on the oids. `lfs-assets` runs `git lfs fsck`, cooks the Pack, compares its lock ([asset-cook.md](asset-cook.md#ci)) and runs the `Lfs`-trait tests.
- **SourceLink** is on. It needs the .NET 11 SDK, the first to accept SHA-256 commit ids ([ADR 0016](../adr/0016-target-dotnet-11.md), [ci-cd.md](../research/ci-cd.md#5-sourcelink-on-sha-256-repos)).
- **The analyzer's Roslyn follows the SDK.** `Microsoft.CodeAnalysis.CSharp` and `.Workspaces` stay at the Roslyn version the SDK pinned in `global.json` ships (5.12 for 11.0.1xx): an analyzer cannot reference a newer compiler than the one that loads it (CS9057). A change that moves the SDK to a new feature band raises them in the same change; Dependabot ignores their major and minor updates.
- **Docs lint** (`lfs-assets`, every pull request): a doc, Markdown under `docs/` or at the root, over 16 KiB fails and a changed one over 12 KiB warns, per AGENTS.md's Docs discipline (`GLOSSARY.md` exempt); a doc already over 16 KiB is allow-listed in [lint-docs.py](../../.github/scripts/lint-docs.py) with the issue that splits it. A text file committed with CRLF or mixed line endings fails unless [.gitattributes](../../.gitattributes) marks it `-text`. It reads what git committed, so a Windows checkout's `autocrlf` cannot hide a slip (#216).

## Gpu tests and goldens

Decided in the fast-goldens change ([research](../research/reference-image-ci.md)) and the CI tiers above.

- **Shards.** `gpu-tests.yml` runs every `Gpu` test but the `LocalGpu` ones in nine jobs, each with its own runner and Xvfb display, split by `Rendering.Tests` namespace, class and method: `motion` (`MotionTests`, `TemporalAaTests`), `impostors` (`ImpostorTests`, `GpuScatterTests`), `views` (the rest of `Views`), `ground` (the far hills and ground layers of `Terrain`), `change` (its sea, and ground that changes), `terrain` (its rest, `Bodies`), `exposures` (`Exposures`, `Noise`, `Materials`), `skies` (`Atmospheres`) and `rest`: every other `Gpu` test in any project, the sample's menu runs among them, so a new namespace always runs. Each shard takes 2 to 5 min of tests after about 2.5 min of setup. Inside a job, test projects run one at a time. Each job prints its ten slowest tests.
- **Speed varies with the runner's CPU**: a test took up to 1.8 times as long on one of GitHub's runner models as on another ([research](../research/ci-tiers.md#1-where-the-waiting-went)), so budgets leave that headroom.
- **Goldens artefact.** A missing or failing golden is saved at its path in the repository under `artifacts/goldens/` (`Goldens.AssertMatches`), and the run merges the shards' copies into one `goldens` artefact.
- **Capture mode** (`-f capture=true`, which sets `CAELITHAS_GOLDENS_CAPTURE=1`) saves a missing or differing golden instead of failing, so one run captures every golden of a test; every other assertion still fails the test. A capture run never verifies: the commit's own PR tier does.
- **A person still looks at every golden** before it is committed. CI never commits goldens: a `GITHUB_TOKEN` push starts no checks, and the look by eye is the review.

### Capturing goldens

What a rendering session runs, from its branch, pushed:

1. `gh workflow run gpu-tests.yml --ref <branch> -f classes="FoliageTests" -f capture=true` (short class names, space-separated; about 4 min). Leave `classes` empty to capture across every shard (about 10 min).
2. `gh run list --workflow gpu-tests.yml --branch <branch> -L 1`, then `gh run watch <run>`.
3. `gh run download <run> -n goldens -D .` writes each new golden to `tests/<Project>/Goldens/llvmpipe/`. No `goldens` artefact means every golden matched.
4. Look at each PNG, add its row to that folder's `README.md` (the run id and why), commit, push.
5. The push's PR tier verifies them. When it fails on a golden, its `goldens` artefact holds the new screenshot: step 3 again.

### Local real-GPU runs

Whole-game Scripted Runs carry the `LocalGpu` trait and run only on a real GPU. A PR that changes rendering or the sample game reports one local smoke run in its body: this command and its summary line, or a screenshot from `artifacts/screenshots/kingdoms/`.

```bash
git lfs pull
dotnet run -c Release --project tools/CaelithasEngine.Cook -- samples/CaelithasKingdoms/assets --out artifacts/packs/caelithaskingdoms.cpack
dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu
```

It plays the morning and walks into the full-density forest under validation, about 2 min on a desktop RTX GPU: zero validation errors, allocation-free Frames, the forest's draw counts within M3's bars, and the screenshots kept for a person.

## Open questions

- ~~Does Stryker.NET's Microsoft.Testing.Platform runner work with xUnit v3?~~ Yes (M0 spike): Stryker.NET 5.2.0 with `test-runner: mtp` (preview) mutated `Core` in about 17 s. On Windows, Build Tools without .NET SDKs need `MSBUILD_EXE_PATH` set to the SDK's `MSBuild.dll`. Linux is untested until the nightly job runs it, report-only until argument guards are ignored.
- Do Dependabot, MinVer and artifact attestations all work on a SHA-256 git repository? (Smoke-test each before relying on it. Known so far: `dorny/paths-filter` fails on git-based diffs, so it runs only on pull requests.) CodeQL does: its first default-setup run (2026-12-14) analysed both languages on a 64-hex commit with no errors.
- ~~How long do lavapipe Scripted Runs of the sample take?~~ A main menu run 5 to 9 s (M1 slice 14), fine in the PR tier; the dawn morning 221 s for 544 Frames (M2 slice 20, run 49176245751) and 469 s by M3: whole-game walks, so local only since the CI tiers.
- ~~Local `dotnet test` was reported to crash (0xC0000005 in `Swapchain.EndFrame`) while runs from several worktrees shared one real GPU; not reproduced on an RTX 5090.~~ Test processes no longer share a GPU: each takes a machine-wide lock before its first `Gpu` test (#206, [running-tests.md](running-tests.md#keeping-it-fast)). The likely cause was an overlay's hook, worked around since (#429, [gpu-workarounds.md](gpu-workarounds.md)). If the crash comes back, keep the dump (`--crashdump`).

## Sources

[testing-and-ci.md](testing-and-ci.md) · [ci-cd.md](../research/ci-cd.md) · [reference-image-ci.md](../research/reference-image-ci.md) · [ci-tiers.md](../research/ci-tiers.md) · [ADR 0016](../adr/0016-target-dotnet-11.md)
