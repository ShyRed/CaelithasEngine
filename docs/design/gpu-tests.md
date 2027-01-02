# Gpu tests, goldens and local GPU runs

Status: in force · Packages: `tests/*`, `.github/workflows/gpu-tests.yml`

How the `Gpu` tests run in CI, how a session captures goldens, and what it runs on a real GPU. Split out of [ci-pipeline.md](ci-pipeline.md), which has the tiers and the workflows. How a golden is compared is in [testing-and-ci.md](testing-and-ci.md#screenshot-goldens).

## In CI

Decided in the fast-goldens change ([research](../research/reference-image-ci.md)) and with the [CI tiers](ci-pipeline.md#ci-tiers).

- **Shards.** `gpu-tests.yml` runs every `Gpu` test but the `LocalGpu` ones in thirteen jobs, each with its own runner and Xvfb display, split by `Rendering.Tests` namespace, class and method. Each shard takes 3 to 4.5 min of tests on an ordinary runner, after about 2.5 min of setup, so one that is 1.5 times slower stays within the [budget](running-tests.md#the-time-budget) of 7. Inside a job, test projects run one at a time. Each job prints its ten slowest tests.

  | Shard | Tests |
  | --- | --- |
  | `views` | `Views`, but for the classes below |
  | `motion` | `MotionTests` |
  | `impostors` | `ImpostorTests`: the bakes |
  | `far` | `Far_*` of `Terrain`, and `ImpostorTests`' trees at the switch distance |
  | `terrain` | `Terrain`, but for the methods in `far`, `ground`, `surface-classes`, `sea` and `passes` |
  | `ground` | `Terrain`'s ground layers and narrow rivers; `Noise` |
  | `surface-classes` | `Terrain`'s Surface Classes, 3.5 min of one test and growing with their number, its ground read through hexagons, and the shadows of ground out of view |
  | `sea` | `Terrain`'s sea and textures on rising ground |
  | `bodies` | `Bodies`, `GpuScatterTests` |
  | `exposures` | `Exposures`, but for the step in `passes` |
  | `skies` | `Atmospheres`, `Materials` |
  | `passes` | Passes over the whole picture: `TemporalAaTests`, `AmbientOcclusionTests`, `Terrain`'s Anime lines and the auto-exposure's light step |
  | `rest` | Every other `Gpu` test in any project, the sample's menu runs among them, so a new namespace always runs |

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

Before a new or changed shader, of any pass, **draws on an AMD GPU for the first time**, let AMD's driver compile it and read the machine code. That needs no AMD chip: the driver offers a **null device**, which compiles and can't draw. The engine can't start on one, as it has no surface, so its pipelines are recorded on CI and compiled from the recording:

1. **CI records.** `ShaderCodeTests` writes every pipeline down on the software renderer, makes all of them again from the recording alone, and leaves it as the artefact `pipelines-rest` (`pipelines-selected` for a run of chosen classes).
2. **A machine with AMD's Windows driver compiles it,** with `NullDeviceTests`. It never runs with the other tests, only by name (`-explicit only`), as it loads AMD's driver. These are set before its process starts:

| Variable | Value |
| --- | --- |
| `AMDVLK_NULL_GPU` | `RAPHAEL:gfx1036` for RDNA 2, `NAVI10:gfx1010` for RDNA 1 |
| `VK_LOADER_DRIVERS_SELECT`, `VK_LOADER_LAYERS_DISABLE` | `*amd*`, `~all~` |
| `PIPELINES` | The recording |
| `SHADER_CODE` | A folder for the machine code and `report.txt` |
| `AMD_VK_PIPELINE_CACHE_PATH` | A folder for the driver's own cache, else it writes to the user's |

It stops before anything of Vulkan is loaded if the recording's shaders aren't those of the checkout, and before a device is made if the driver offers anything but the one named. `PIPELINES_DRY=1` ends it after the first of these.

- **What it covers:** every entry point of the engine's shaders, in every form of the terrain's and the water's pipelines, and with one and four samples per pixel for the Views' meshes. `Renderer.MakeEveryPipeline` makes them. The noise probe is there in both forms, as an AMD GPU takes the one that CI's software renderer can't make. CI fails when an entry point is left out, or when a specialization constant only ever has one value, which is a form that nobody made. A game's own shaders aren't covered.
- **The first draw** comes after it, alone: one process, one scene, nothing else on that GPU. A lost device or a hang ends it; it isn't repeated. On 2026-12-31 a changed grass shader drew without this check, as the rule then named other passes only: the driver hung and the machine restarted.
- **What it finds:** every load and store whose address isn't both halves of one 64-bit address on every path that leads there, which is what lost the device or drew nonsense in [gpu-workarounds.md](gpu-workarounds.md), and registers spilled to scratch memory. A false finding is mended in the reader, with a row in `ShaderCodeTests`, not put on a list: main had 171 of them at first, and has none now. `AmdMachineCode` says how it follows them; what it can't follow it reports too, for a person to read. It doesn't look at indices or offsets. Nothing found is no proof: the first draw is still one process and one scene, with [careful submits](device-and-swapchain.md#when-the-gpu-hangs): `--careful-submits` for a Scripted Run, `CAELITHAS_CAREFUL_GPU=1` for tests. Prefer the Scripted Run: its Run Log has the pass on the disk even if the computer goes down, and tests keep no Run Log.
- **On the real chip,** `ShaderCodeTests` does the same reading while a renderer is there, with every submit refused (`VK_LOADER_DRIVERS_SELECT="*amd*"`).
- **When it finds something:** the line is the driver's fault, not the shader's. Change how the shader comes to that address until the machine code is right, and note it in gpu-workarounds.md.
