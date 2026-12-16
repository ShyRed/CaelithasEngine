# Reference-image tests in CI: speed and triage (CaelithasEngine) - 2026-12

Date: 2026-12-16. Legend: [V] = fetched and read this session; [M] = search snippet or memory only, re-verify; [A] = our analysis, not a source's claim.

Builds on [screenshots.md](screenshots.md) (Mesa trace checksums, `gpu-trace-perf`, CTS thresholds) and [ci-cd.md](ci-cd.md), which are not repeated here. Mesa's GitLab (gitlab.freedesktop.org) is behind a bot wall, so Mesa CI scripts were not read: Mesa facts come from docs and a Collabora article.

## 1. Where our 30 minutes go

Measured from the `gpu-tests` job of nightly run [49654063014](https://github.com/ShyRed/CaelithasEngine/actions/runs/49654063014) (29 min 41 s) and the TRX files of run [49781376837](https://github.com/ShyRed/CaelithasEngine/actions/runs/49781376837). [V]

| Part | Time |
| --- | --- |
| Checkout, .NET, NuGet cache | 13 s |
| Mesa lavapipe from Ubuntu's archive (no build from source) | 12 s |
| `dotnet restore` / `dotnet build` (Slang compiles at run time, not here) | 8 s / 81 s |
| LFS pull (cached) and cooking the sample's Pack | 16 s |
| Gpu tests, one project at a time: `Rendering.Tests` (40 tests) | 17 min 21 s |
| `CaelithasKingdoms.Tests` (4): the dawn Scripted Run alone | 9 min 42 s: 6 min 54 s |
| `UI.Tests` 13 s, `Platform.Tests` 1 s, ten projects with no Gpu test | 19 s |

- Everything is serial: `--max-parallel-test-modules 1` (one Xvfb display) and every Gpu class is in the `Serial` collection. The 27.5 min test step is the sum of its parts.
- Each Gpu test pays about 6 s to start: a window, a device under validation, Slang compiles into a per-test cache, and llvmpipe's JIT. The clear-colour test renders 3 Frames in 6.4 s. The slow ones are long runs: Impostor bake 76 s, foliage 63 s, terrain corners 60 s twice, the orbit-to-ground Scripted Run 60 s, five exposure scenes 40 to 49 s.
- A capture costs one full run, because screenshots are written only on failure and a test stops at its first failing golden. A test with several goldens can need one run per golden.
- Determinism: every golden in run 49781376837 matched with 0 pixels off and a worst channel of 0 (one of 1), on whatever runner it landed. In practice llvmpipe on GitHub's runner pool is bit-exact.

## 2. How Mesa shards and updates expectations

**Findings**
- Mesa shards by fraction: deqp-runner runs every n-th test, and jobs run on separate machines, keeping each to about 6 minutes. [V] [Collabora, Mesa CI](https://www.collabora.com/news-and-blog/blog/2024/10/08/mesa-ci-and-the-power-of-pre-merge-testing/)
- A job sets `DEQP_FRACTION` (for example 10) to run 1/10th of a list, and farms should keep a job under about 10 minutes. [V] [Mesa CI docs](https://docs.mesa3d.org/ci/index.html)
- Expected results live in per-driver `-fails.txt`, `-flakes.txt` and `traces-*.yml` files. Developers change them in ordinary merge requests, labelled `CI-Expectations`; I found no bot that rewrites them. [M] [search snippet on Mesa MRs](https://gitlab.freedesktop.org/mesa/mesa/-/merge_requests/30993)

**Answer**: Sharding by a fixed fraction of a stable, sorted list needs no coordination between shards. Mesa's expectation updates are human commits, reviewed like code. [A]

## 3. Gold: store digests, triage in a UI

**Findings**
- Skia Gold keeps baselines "outside of Git, but in lockstep with Git commits". Digests are Positive, Negative or Untriaged. Viewing is public, and triage needs a login. [V] [Skia Gold](https://skia.org/docs/dev/testing/skiagold/)
- In Chromium, a change's new images are approved in the Gold UI before landing and join the baselines on merge. [V] [Chromium docs](https://chromium.googlesource.com/chromium/src.git/+/master/docs/gpu/gpu_pixel_testing_with_gold.md)
- Exact matching is the default. Inexact matching is per test: `fuzzy_max_different_pixels` (count), `fuzzy_pixel_delta_threshold` (sum of channel deltas, 0 means exact) and a Sobel edge mask. [M] [goldctl imgmatching](https://pkg.go.dev/go.skia.org/infra/gold-client/go/imgmatching), [Chromium usage](https://chromium.googlesource.com/chromium/src/+/280abd8beb72729aa16d654211b6b09f938fc9ce%5E!/)

**Answer**: Gold needs a server and logins, so it is too heavy. Two ideas carry over: a per-test tolerance, and a record of every inexact pass (Chromium warns fuzzy matching can pass a wrong image). Our global rule is the same family as its fuzzy match. [A]

## 4. Other engines: who has what

**Findings**
- Godot: no built-in rendering reference test found in its `tests/` suite. A screenshot-comparison proposal is open and apparently unimplemented. [M] [godot-proposals #1760](https://github.com/godotengine/godot-proposals/issues/1760)
- Bevy: examples run on `ubuntu-latest` under `xvfb-run` with Mesa from the kisak PPA (`mesa-vulkan-drivers`). Lavapipe is not named. The run job uploads `screenshots-linux`. A second job calls a reusable workflow that sends them to the Pixel Eagle service. On failure, CI logs a link to a comparison page. The Linux run job skips pull requests; reviewers judge diffs by eye. [V] [example-run.yml](https://raw.githubusercontent.com/bevyengine/bevy/main/.github/workflows/example-run.yml)
- wgpu: `ComparisonType` is `Mean(f32)` or `Percentile { percentile, threshold }` over a FLIP error map (0 none, 1 maximum). Its doc suggests values in 0.01 to 0.1. [V] [wgpu tests/src/image.rs](https://raw.githubusercontent.com/gfx-rs/wgpu/trunk/tests/src/image.rs)
- wgpu has no update variable. If the reference is missing or unreadable, the test writes the output as the reference and returns. Each run writes `-actual.png` and a magma `-difference.png` next to it, named by backend, adapter and driver. [V] same file.
- wgpu CI sets `LVP_POISON_MEMORY=true`, so lavapipe fills new memory with non-zero values. [V] [wgpu testing.md](https://raw.githubusercontent.com/gfx-rs/wgpu/trunk/docs/testing.md)
- Filament renderdiff: goldens sit in a separate repo, `google/filament-assets`, keyed by platform and backend, and "rendered on Linux/aarch64"; other hosts are advisory. Desktop uses Mesa software rasterisers. [V] [renderdiff README](https://raw.githubusercontent.com/google/filament/main/test/renderdiff/README.md)
- Filament updates by a commit tag `RDIFF_ACCEPT_NEW_GOLDENS` (postsubmit regenerates and merges; "nothing verifies the new goldens"), a named goldens branch, or the presubmit artifact plus `update_golden.py`. [V] same README.

**Answer**: Nobody keeps goldens portable across hosts: Filament pins one host class, as we pin lavapipe. Filament's artifact route (CI renders, a human downloads, a commit lands) is the closest model. [A]

## 5. Determinism of llvmpipe and lavapipe

**Findings**
- Output can depend on the CPU. One project saw the same scenes pass on AMD Zen 3 and non-AVX-512 Intel, and fail with byte-identical numbers on an Ice Lake Xeon (AVX-512). It blames `lp_bld_misc.cpp` passing `+avx512*` to LLVM. Its own PR says the AVX-512 link is inferred, not shown by a byte comparison. [V] [trollshell #1320](https://github.com/vibec0re/trollshell/pull/1320)
- `LP_NATIVE_VECTOR_WIDTH=256` did not fix it. The workaround adopted was `GALLIUM_OVERRIDE_CPU_CAPS=avx`, which clears the AVX-512 flags and keeps AVX2 and FMA. It is untested on Ice Lake ("still a hypothesis"). [V] same PR.
- Mesa documents `GALLIUM_OVERRIDE_CPU_CAPS` as the replacement for the deprecated `GALLIUM_NOSSE`. [V] [llvmpipe docs](https://docs.mesa3d.org/drivers/llvmpipe.html)
- A second report ties lavapipe differences to AVX-512 on Sapphire Rapids and Zen 5. [M] [crucible #1760](https://github.com/codepawl/crucible/issues/1760)
- `LP_NUM_THREADS` sets rendering threads (default: CPU cores, 0 disables threading). No source ties it to output changes. [V] [Mesa env vars](https://docs.mesa3d.org/envvars.html), [A]
- Disk cache: Mesa documents `MESA_SHADER_CACHE_DIR`, `MESA_SHADER_CACHE_DISABLE`, a 1 GB default (`MESA_SHADER_CACHE_MAX_SIZE`) and `MESA_DISK_CACHE_SINGLE_FILE`. It lists no llvmpipe or lavapipe variable. [V] [Mesa env vars](https://docs.mesa3d.org/envvars.html)
- llvmpipe has had an on-disk cache since a Red Hat patch (JIT objects; page returned 403). A recent report says its key hashes CPU caps and the build IDs of the lavapipe and LLVM libraries, so a cache is valid only for the same CPU class and Mesa build. [M] [Phoronix](https://www.phoronix.com/scan.php?page=news_item&px=LLVMpipe-Disk-Shader-Cache), [r5os #5589](https://github.com/r5-operating-system/r5os/issues/5589)
- Our own `VkPipelineCache` blob is useless on lavapipe: Mesa 26.2.4 writes a header only. [V] [shader-pipeline.md](../design/shader-pipeline.md#open-questions)

**Answer**: Measured on our runs: lavapipe writes `MESA_SHADER_CACHE_DIR` (3 MB for `ViewTests`), but a warm cache did not speed that class up (93 s warm, 70 and 99 s cold), so we do not cache it. The same capture on an Intel Xeon Platinum 8573C with AVX-512 was byte-identical to the golden made on the usual pool, so we do not pin CPU caps; the job logs the CPU model and AVX-512 flags in case a pool ever flips. It did by vendor, not by AVX-512: `impostor-trees` drew one edge pixel differently on Intel (Xeon 8573C, 6975P-C) and AMD (EPYC 7763, 9V74, 9V45) runners, the same on every model of each. Dumping the baked atlas showed only its albedo differed: lavapipe's store to an `R8G8B8A8_SRGB` target rounded some colours one step apart, and BC7 carried that into a texel's coverage. Encoding sRGB in the shader into a UNORM target made the atlas byte-identical on both (PR 125). Prefer formula conversions over a target's or sampler's own when a golden's edges depend on them. [A] Local Docker or WSL2 output should match CI with the same Mesa and LLVM, but is unmeasured. [A]

## 6. GitHub Actions mechanics

**Findings**
- Events caused by `GITHUB_TOKEN` "will not create a new workflow run". `workflow_dispatch` and `repository_dispatch` are the exceptions. [V] [GITHUB_TOKEN](https://docs.github.com/en/actions/concepts/security/github_token)
- A matrix job can call a reusable workflow, with a different input per leg. [V] [Reuse workflows](https://docs.github.com/en/actions/how-tos/reuse-automations/reuse-workflows)
- `upload-artifact` uses the least common ancestor of all paths as the artifact root. v4 artifact names must be unique, one per matrix leg. [V] [upload-artifact](https://github.com/actions/upload-artifact)
- `gh run download <run-id> -n <name> -D <dir>`: with one name, files go straight into `<dir>`. With several, each gets a subdirectory by name. [V] [gh run download](https://cli.github.com/manual/gh_run_download)

**Answer**: Pushing goldens with `GITHUB_TOKEN` would not start the PR's checks; an artefact needs no push. Stage files at repo-relative paths and merge the shards' artefacts into one (`upload-artifact/merge`), so one `gh run download` lands them in the checkout. [A]

## 7. Options for us

| Option | Speed | Safety | Verdict |
| --- | --- | --- | --- |
| Capture job: dispatch, filter by class, capture mode, artefact laid out as the repo | One class in 3 to 4 min | Same tests and tolerance; a capture never verifies | **Take** |
| Shard the full set by namespace into four jobs | 10 min wall clock (measured), set by the dawn run | Same tests; `rest` takes whatever the others do not | **Take** |
| Run Gpu tests on pull requests, path-filtered, not a required check | No dispatch at all | Every push to a rendering PR is checked | **Take** |
| Cache Mesa's shader cache | None measured (section 5) | Harmless | Reject: no gain |
| Commit goldens back to the branch from CI | Saves one download | Skips the look by eye; `GITHUB_TOKEN` pushes start no checks, so it needs a stored token | Reject |
| Local capture in Docker or WSL2 with the pinned Mesa | No queue | Matches CI only on the same CPU caps (section 5); needs Docker or WSL2 installed by the maintainer | Later, if the queue hurts |
| Loosen the 16/255 rule | None | Weaker | Reject: evidence points to exact match, not looser |

Follow-ups: share one Slang cache across a project's Gpu tests to cut the 6 s start (a test-design change); pin `GALLIUM_OVERRIDE_CPU_CAPS` only if a runner pool ever flips goldens (it would change every golden). [A]
