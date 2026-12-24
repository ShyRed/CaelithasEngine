# Picking the Graphics Quality at the first start

Date: 2026-12-24. Question: how do shipped engines and games choose a preset for the player's GPU, and what fits ours? Input for [#400](https://github.com/ShyRed/CaelithasEngine/issues/400), which holds the maintainer's decision and hardware levels. Reading only: nothing was built or measured.

Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source or in our code, [S] a search summary, [calc] our arithmetic, [A] our assessment.

## In short

- **Engines use four signals:** the device's kind, its memory, a list of GPUs, or a short benchmark. Each fails in a known way, and the sources agree on one thing: the player must be able to override the result.
- **Kind alone finds the bare minimum.** An integrated GPU gets Low. That needs no list and no timing, and `DeviceInfo.Kind` already has it.
- **Kind cannot tell High from Ultra.** Memory is a weak stand-in; a short timing is the reliable way.
- **Proposal [A]:** the engine reports facts, and the sample holds the rule, runs it once when no Quality is saved, and takes the lower preset when unsure.

## What others do

| Who | Signal | How | Tag |
| --- | --- | --- | --- |
| Unreal, desktop | Benchmark | A short CPU and GPU test gives an index, where 100 is an average good part. Thresholds per setting (`PerfIndexThresholds_*`) turn it into levels. The game calls it, then applies the result; it freezes the game briefly ([Looman](https://tomlooman.com/unreal-engine-optimal-graphics-settings/)) | [V] |
| Unreal, Android | GPU list | The first matching rule on GPU family, model or version picks a device profile. Generic Low, Mid and High profiles catch the rest ([Epic](https://dev.epicgames.com/documentation/en-us/unreal-engine/customizing-device-profiles-and-scalability-in-unreal-engine-projects-for-android)) | [V] |
| Intel's `gpudetect` | GPU list | A file maps device IDs to Low, Medium or High. An unknown device gets the lowest. Archived in April 2025 ([GitHub](https://github.com/GameTechDev/gpudetect)) | [V] |
| Unity's URP sample | Memory | Up to 2,048 MB, up to 4,096 MB, or more, read once in the first Scene, because switching costs performance for a moment ([Unity](https://docs.unity.com/en-us/engine/6000.5/manual/render-pipelines/universal-render-pipeline/urp-quality-settings/quality-settings-through-code)) | [V] |
| Godot | Kind | Its docs call the adapter type a basis for automatic settings, "not always true", so players need an override ([Godot](https://docs.godotengine.org/en/stable/classes/class_renderingserver.html)) | [V] |

No source was found that describes what a named shipped game does at its first start. The table is what engines offer and vendors advise.

## Where each signal fails

- **Kind:** some integrated GPUs beat older discrete ones, and it says nothing within the discrete ones.
- **Memory:** it measures capacity, not speed. A slow card can carry 16 GB. On an integrated GPU the figure is shared system memory, so it must never lift one above Low [A].
- **GPU list:** it ages. Intel's is no longer maintained, and a new GPU is always missing from it.
- **Benchmark:** Intel's guide to Unreal ([chapter 2](https://www.intel.com/content/www/us/en/developer/articles/technical/unreal-engine-optimization-chapter-2.html)) [V] warns that:
  - the stock thresholds are far too low, so integrated GPUs can land in High or Epic;
  - the first run can score low, and Development and Test builds differ widely;
  - it should not run at every start, nor overwrite what the player changed.

## What we have

- `Renderer.Gpu.Info` (`DeviceInfo`) gives the name, `Kind`, `DeviceLocalBytes` and `Features` [V].
- `KingdomsGraphics.Quality` defaults to High on every GPU (`GraphicsSettings.cs:48`) [V].
- Settings store only values that differ from their default ([app-host.md](../design/app-host.md)) [V]. **So a player who picks High leaves nothing in the file,** and the next start would look like a first start. The rule needs an "automatic" value, or a null, that differs from every real choice.
- High costs about 2.3 ms on the RTX 5090 and 5.2 times that on the laptop RTX 3070, about 12 ms ([nature-calibration.md](nature-calibration.md)) [calc].

## A rule to weigh [A]

| Device | Start with | Why |
| --- | --- | --- |
| `Integrated` | Low | The bare minimum, whatever its memory |
| `Discrete`, under 8 GB | Medium | Older or entry cards |
| `Discrete`, 8 GB or more | High | The laptop RTX 3070 has 8 GB, so compare against about 7.5 to allow for rounding |
| `Discrete`, 24 GB or more | Ultra | Reaches the RTX 5090 (32 GB). Crude: a slow card with much memory would land here too |
| `Virtual`, `Other` | Low | Unsure, so the lower one |
| `Cpu` | Unchanged | CI's runs name Lavapipe themselves |

The memory limits are placeholders. To replace the last two discrete rows by something sounder, time High for a second or two once the first Scene stands and the pipelines are warm, and move up or down one preset by the GPU's median. That is the real workload, so it avoids Unreal's threshold problem; its cost is a visible change of preset, or a longer first load. **Start with the table, and add timing only if real players' cards land wrong.**

**Who does what:**

- **Engine:** facts only, which it has. A helper that times a few Frames could come later, and a game would call it or not. The engine never changes a setting by itself.
- **Sample:** the rule, as a pure function from `DeviceInfo` to `GraphicsQuality`, so a headless test can cover it with a row per device.
- **Player:** any choice wins for good. The settings screen can offer "Automatic" to go back.
- **Runs that must repeat:** a Scripted Run, a test or CI that names its Quality gets exactly that, and never the rule.
- **A changed GPU:** while the setting is automatic, the rule reads the current device at each start, so new hardware needs no special case. A Quality the player chose stays.

## What is uncertain

- Whether Low is playable on the integrated GPU: its target is still open ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205), [nature-igpu-levers.md](nature-igpu-levers.md)).
- Output size: the rule ignores it, yet 4K costs far more than 1080p. A laptop at High in 4K may need Medium.
- What `DeviceLocalBytes` reports on the three test machines. One start-up log from each settles it.
- Strong integrated GPUs: they get Low and would manage more. The player can raise it; the opposite mistake, a slide show at the first start, is worse.
