# Scripted Runs

Status: built (M1 slice 12); the SDR default and `--hdr` from N10c (#251) · Code: `ScriptedRun` (`CaelithasEngine.Core.Hosting`), `RenderingFeature`

A Scripted Run is a command line of steps with meaningful exit codes: the base for human QA and for AI agents checking their work. Split from [editor-and-tools.md](editor-and-tools.md), which keeps the Editor and the other tools.

```text
game --press Key/Down --press Key/Enter --wait 30 --screenshot out/a.png --gpu-timing out/t.json --quit --timeout 60
```

## Where steps live

In the host (M1 slice 12). `GameContext.ScriptedRun` reads them after every Feature started, so every app has them, a Dedicated Server included. A game runs them before each Frame, ahead of input polling, on the main thread; an app without a client runs them before each Tick, on the Authority thread. Steps run in command-line order, one at a time, and a finished step lets the next start in the same Frame.

## Steps

Core's: `--wait N` (Frames, or Ticks without a client), `--press <input>` (a key, mouse button or pad button written as in settings, `Key/Enter`; down one Frame, up the next, through the run's own `ScriptedInput`; a pad that sends input counts as connected; as the last step it may stop the app itself, as a menu's Quit does, and passes), `--hold <input>` and `--release <input>` (down from the Frame the step runs before until released, to walk or steer for a number of Frames), `--quit` (must be last: stop, exit 0). `--timeout S` is a limit, not a step: S seconds on the app's clock from the first Frame or Tick, checked before each one on the steps' thread (never by a timer, whose thread would decide which Frame the run ends at); the first Frame or Tick that starts at or after it ends the run with exit 2 and still runs, so a run times out one Frame or Tick after the limit passes. A step that waits on work outside the Frames, such as streaming, returns `StepStatus.Waiting`; a test's fake clock that moves a fixed step a Frame stands still while `ScriptedRun.IsWaiting`, so in fake time the budget covers deterministic Frames only, while on the real clock a stuck wait still times out. A Feature adds its own steps in `Start` (`AddStep`): Rendering adds `--screenshot`, `--gpu-timing` and `--expect-resident <name>` (a `.mesh` or `.ktx2` Asset fully on the GPU, [gpu-upload.md](gpu-upload.md#pack-at-runtime)); the UI kit adds `--point <text>` (a scripted pointer onto the control that shows that text, making the mouse the Active Device, for runs by mouse alone, since injected input has no pointer and Xvfb no mouse; a Screen higher than the window scrolls to it; it holds until the real mouse moves, which only a run with `--input live` hears, and a motion event without movement, which a window system sends when the pointer crosses into the window, does not count) and `--expect-focus <text>` (fails the run, naming what has focus, unless focus lands there); both count only Frames that draw a Screen, so they wait out the splash; `--exec`, `--pose` and `--audio-capture` come with their Features. A bad step fails `Build()` naming the flag and the fix. So does an output path (`--screenshot`, `--record`, `--gpu-timing`, the sample's `--measure`) that Windows would complete by itself, `/x/run.json` or `C:run.json`: it would land on whatever drive or folder the run happens to be on, and Git Bash leaves `/x/…` as it is after a prefix such as `3000f:`. A step that writes a file checks its path with `ScriptedRun.OutputPath`. Other arguments are the game's.

## Input

A run hears its own steps and nothing else: the machine's keyboard, mouse and gamepads reach neither Actions nor the UI nor `Client.Events`, whether its window has the focus or not, and the window opens without taking it, on Windows below all others. Closing the window ends the run, with exit 1 when steps were left. So a run can go on while somebody works at the machine. `--input live` turns the devices on again, for a run somebody steers once its steps have brought it somewhere. `--input scripted`, the default of a run, also makes an app deaf that has no steps, such as one with `--frames 300` alone. How: [platform.md](platform.md#deaf-in-a-scripted-run).

## Exit codes

`EngineApp.Run()` returns them, so `Main` ends with `return app.Run();`. 0 pass (also any normal stop), 1 a step failed or the run stopped before its steps finished, 2 timeout, 3 crash. With steps or a timeout on the command line, a Frame or Tick exception is logged and returns 3 instead of being rethrown. A Frame that never returns is not caught, unless it waits for the GPU; the caller's own timeout is the backstop.

**For a new shader's first draw** `--careful-submits` sends one pass at a time and names each in the log first ([device-and-swapchain.md](device-and-swapchain.md#when-the-gpu-hangs)).

## Screenshots

Screenshots come from the renderer's own frames: the encoded swapchain image after the final pass, with the UI, read back by a pass at `RenderPhase.Capture` ([render-graph.md](render-graph.md#screenshots)). Not the final pass's input, which has no UI. SDR is an 8-bit sRGB PNG (`cICP` 1/13/0/1, `sRGB`); HDR is a 16-bit Rec. 2020 PQ PNG (`cICP` 9/16/0/1) with a measured `cLLI`, written by our own encoder ([research](../research/screenshots.md)).

**SDR by default** (#251). A Scripted Run renders SDR whatever the settings say, unless code sets `Renderer.Hdr` itself: a PQ still is a different image, which the tone mapper fits to the display's headroom, and can't be turned back into the SDR one. `--hdr sdr|hdr|auto` pins the mode for the whole run; `hdr` captures 16-bit PQ for the [HDR checklist](hdr-checklist.md) and fails on a display without HDR, and `auto` takes whatever the display gives. The pin never changes `RenderingSettings`, so the settings file keeps the player's own mode. An HDR file must be named `…-hdr.png` and an SDR one must not: a name that says otherwise fails `Build()` when `--hdr` fixes the mode, else the step at capture. Each capture logs its depth, transfer and primaries (`RenderingFeature`).

**A Scripted Run never saves the player's settings file** (#271). A run's steps and `--measure` segments change settings in memory that the player never chose, and one saved run once dropped a player's `Hdr`. The sample's `KingdomsGame.Run` skips its final `Settings.Save()` whenever the run has steps or a `--timeout`; the Settings screen still saves when the player returns from it, so a run that walks it and checks the file (`MainMenuRunTests`) needs no opt-in. Tests give the run an in-memory settings store, never the player's file.

## Timing and goldens

- GPU pass timing is `GpuTimings` JSON, written once a Frame was measured. Canned settings skip first-run dialogs. The sample's `--measure` walks measure several settings in one launch ([sample-measuring.md](sample-measuring.md)).
- Goldens are kept per renderer, never one threshold across GPUs ([testing-and-ci.md](testing-and-ci.md#screenshot-goldens)).

## Open questions

- Should a watchdog end a run whose Frame hangs, past `--timeout`? A Frame that waits for the GPU ends by itself ([device-and-swapchain.md](device-and-swapchain.md#when-the-gpu-hangs)).
