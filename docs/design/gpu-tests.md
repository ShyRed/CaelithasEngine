# Gpu tests, goldens and local GPU runs

Status: in force · Packages: `tests/*`, `.github/workflows/gpu-tests.yml`

How the `Gpu` tests run in CI, how a session captures goldens, and what it runs on a real GPU. Split out of [ci-pipeline.md](ci-pipeline.md), which has the tiers and the workflows. How a golden is compared is in [testing-and-ci.md](testing-and-ci.md#screenshot-goldens).

## In CI

Decided in the fast-goldens change ([research](../research/reference-image-ci.md)) and with the [CI tiers](ci-pipeline.md#ci-tiers).

- **Shards.** `gpu-tests.yml` runs every `Gpu` test but the `LocalGpu` ones in twelve jobs, each with its own runner and Xvfb display, split by `Rendering.Tests` namespace, class and method. Each shard takes 3 to 5.5 min of tests after about 2.5 min of setup. Inside a job, test projects run one at a time. Each job prints its ten slowest tests.

  | Shard | Tests |
  | --- | --- |
  | `views` | `Views`, but for the classes below |
  | `motion` | `MotionTests`, and `Terrain`'s ground read through hexagons, as it has the most room |
  | `impostors` | `ImpostorTests`: the bakes |
  | `far` | `Far_*` of `Terrain`, and `ImpostorTests`' trees at the switch distance |
  | `terrain` | `Terrain`, but for the methods in `motion`, `far`, `ground`, `surface-classes` and `sea` |
  | `ground` | `Terrain`'s ground layers |
  | `surface-classes` | `Terrain`'s Surface Classes, 3.5 min of one test and growing with their number |
  | `sea` | `Terrain`'s sea, narrow rivers and textures on rising ground |
  | `bodies` | `Bodies`, `GpuScatterTests` |
  | `exposures` | `Exposures`, `Noise` |
  | `skies` | `Atmospheres`, `Materials` |
  | `rest` | Every other `Gpu` test in any project, the sample's menu runs among them, so a new namespace always runs; then `TemporalAaTests` |

- **Speed varies with the runner's CPU**: a test took up to 1.8 times as long on one of GitHub's runner models as on another ([research](../research/ci-tiers.md#1-where-the-waiting-went)), so budgets leave that headroom.
- **Goldens artefact.** A missing or failing golden is saved at its path in the repository under `artifacts/goldens/` (`Goldens.AssertMatches`), and the run merges the shards' copies into one `goldens` artefact.
- **Capture mode** (`-f capture=true`, which sets `CAELITHAS_GOLDENS_CAPTURE=1`) saves a missing or differing golden instead of failing, so one run captures every golden of a test; every other assertion still fails the test. A capture run never verifies: the commit's own PR tier does.
- **A person still looks at every golden** before it is committed. CI never commits goldens: a `GITHUB_TOKEN` push starts no checks, and the look by eye is the review.

## Capturing goldens

What a rendering session runs, from its branch, pushed:

1. `gh workflow run gpu-tests.yml --ref <branch> -f classes="FoliageTests" -f capture=true` (short class names, space-separated; about 4 min). Leave `classes` empty to capture across every shard (about 10 min).
2. `gh run list --workflow gpu-tests.yml --branch <branch> -L 1`, then `gh run watch <run>`.
3. `gh run download <run> -n goldens -D .` writes each new golden to `tests/<Project>/Goldens/llvmpipe/`. No `goldens` artefact means every golden matched.
4. Look at each PNG, add its row to that folder's `README.md` (the run id and why), commit, push.
5. The push's PR tier verifies them. When it fails on a golden, its `goldens` artefact holds the new screenshot: step 3 again.

## Local real-GPU runs

Whole-game Scripted Runs carry the `LocalGpu` trait and run only on a real GPU. A PR that changes rendering, the sample game, or the stages of a body's Bake reports one local smoke run in its body: this command and its summary line, or a screenshot from `artifacts/screenshots/kingdoms/`.

```bash
git lfs pull
dotnet run -c Release --project tools/CaelithasEngine.Cook -- samples/CaelithasKingdoms/assets --out artifacts/packs/caelithaskingdoms.cpack
dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu
```

It plays the morning and walks into the full-density forest under validation, about 2 min on a desktop RTX GPU: zero validation errors, allocation-free Frames, the forest's draw counts within M3's bars, and the screenshots kept for a person.

**On an AMD GPU too.** A PR that changes the terrain's, the grass's or the shadows' shaders also runs those tests there, where one is at hand, and quotes the summary line. Two faults of AMD's shader compiler lay in main for days, as lavapipe can't show them and nobody ran these tests on it ([gpu-workarounds.md](gpu-workarounds.md)). The Vulkan loader picks the driver; the tests need no change:

```bash
VK_LOADER_DRIVERS_SELECT="*amd*" dotnet test -c Release --project tests/CaelithasEngine.Rendering.Tests --filter-class "*.TerrainRenderingTests" "*.GpuScatterTests" "*.GrassInteractionTests"
```

About 3 min on an AMD integrated GPU (RDNA 2).

## After a lost GPU

**The first loss ends the test process, and no GPU test starts on that machine until a person allows it.** On 2026-12-31 a test hung an AMD integrated GPU (RDNA 2) with a new shader, the tests went on, and half a minute later the whole computer restarted. The likeliest reason, not proven, is a second hang of a GPU still recovering from the first.

- **What counts:** a lost device, or a wait for the GPU that runs out ([limits](device-and-swapchain.md#when-the-gpu-hangs)), in any test that starts a renderer.
- **What happens:** the process ends at once with **exit code 91**, without its exit handlers, as a hung driver may never let them return. With `--crashdump` or `--hangdump`, as in CI, `dotnet test` itself returns 7 and names the 91. It leaves the mark `artifacts/gpu-lost.txt` with the time, what the engine knows of the loss and the test. No Crash Report is written.
- **The mark comes first:** the engine puts the loss on the disk before it asks the driver about it, as that question may hang too. What the driver says and the test follow as lines of their own.
- **Where the mark lies:** in the repository's own checkout, also for a test in a worktree, so all worktrees of a machine share it. CI's machines start clean each time.
- **While it is there,** every `Gpu` and `LocalGpu` test of every project fails before it starts and says why. Headless tests run as ever.
- **A person deletes it** once the cause is known and the computer was restarted. A script or an agent never does.
- **Automated runs of the game** take part when their script names the file in `CAELITHAS_GPU_LOST_MARK`: a run that loses the GPU writes the mark and ends as ever, with its Crash Report and exit code 3, and none starts while the file is there: `Build()` fails and says why, and so does `GpuDevice.Create`. The tests then use that file too. A player's game has no such variable and never sees any of it. The Preview and Bench use no GPU.
- **What it doesn't cover:** a computer that goes down at the first hang, before the wait runs out, leaves no mark.
- **How:** `GpuLostMark` writes and refuses, in the engine, wherever that variable is set; `GpuTestLockAttribute` sets it for the tests. The engine then calls what it finds under `CaelithasEngine.GpuLost` in `AppContext`'s data, which in a GPU test's process is `GpuLoss` and ends it. A test that fakes a loss sets both to its own meanwhile (`PresentTests`).

## Sources

[ci-pipeline.md](ci-pipeline.md) · [testing-and-ci.md](testing-and-ci.md) · [running-tests.md](running-tests.md) · [reference-image-ci.md](../research/reference-image-ci.md) · [ci-tiers.md](../research/ci-tiers.md)

## New shaders on an AMD GPU

Before a new or changed shader **of any pass** draws on an AMD GPU for the first time, compute shaders too, let its driver compile it and read the machine code. On 2026-12-31 a changed grass shader drew there without this, as the rule then named terrain, water and Effects only: the driver hung and the machine restarted. The GPU does no work in this test, as every submit is refused, so nothing can lose the device:

```bash
VK_LOADER_DRIVERS_SELECT="*amd*" dotnet test -c Release --project tests/CaelithasEngine.Rendering.Tests --filter-class "*.ShaderCodeTests"
```

- **What it covers:** every form of the terrain's and the water's pipelines, what the Views draw meshes and leaves with, the grass's, the Effects', a reader of the gust map, and what a renderer makes at its start; all without MSAA. **Another pass is not covered** until the test makes it (`ShaderCode` sees every pipeline of the device) and names its stages in an assertion: do that first.
- **The first draw** comes after it, alone: one process, one scene, nothing else on that GPU. A lost device or a hang ends it; it isn't repeated.
- **What it finds:** the two address faults in [gpu-workarounds.md](gpu-workarounds.md) that lost the device or drew nonsense, and registers spilled to scratch memory. `AmdMachineCode` says what they look like. Nothing found is no proof: the first draw is still one process and one scene, with [careful submits](device-and-swapchain.md#when-the-gpu-hangs): `--careful-submits` for a Scripted Run, `CAELITHAS_CAREFUL_GPU=1` for tests. Prefer the Scripted Run: its Run Log has the pass on the disk even if the computer goes down, and tests keep no Run Log.
- **`SHADER_CODE=<folder>`** keeps the machine code, one file a stage.
- **When it finds something:** the line is the driver's fault, not the shader's. Change how the shader comes to that address until the machine code is right, and note it in gpu-workarounds.md.
