# M1 slices: UI and the sample

Status: slices 12 and 13 done; 9 next · Slices 9 to 14 of the [M1 plan](m1-first-light.md); slices 1a to 4 are in [m1-slices.md](m1-slices.md) and slices 5 to 8 in [m1-slices-rendering-and-ui.md](m1-slices-rendering-and-ui.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 9. UI kit and Skins

- `Ui` controls (`Button`, `Toggle`, `Slider`, `Dropdown`, `List`, `Dialog`, `Tooltip`, `Tabs`) that draw only from the Skin and register focus twins. The usability rules except 6, as revised by [ui-accessibility.md](../research/ui-accessibility.md): an input mode that hides the cursor on pad input, focus restored on back, Cancel-focused dialogs for destructive actions. Light and Dark Skins, UI scale, fonts pre-warmed at Skin load.
- Tests drive headless ImGui with fake input: a focus graph proves every control reachable by pad, keyboard and mouse.
- Answers: the body font and rasterizer. FreeType is not in our packages, and assets.md's allowed licences exclude OFL, which most UI fonts use. Also 7:1 or 4.5:1 contrast for Light and Dark.
- Measured: contrast and text size for both Skins; zero bytes per menu Frame.
- Research first: whether BRUTAL's FreeType adapter loads under NativeAOT; spatial navigation rules in ImGui's nav and where game menus override them.

### 10. Glyphs

- Shapes for Xbox, PlayStation, Switch, generic pad and keyboard and mouse, drawn with ImGui draw lists, never console logos. Family from SDL3's gamepad type, plus the override setting. Keycaps named by keyboard layout. Confirm and Back labels follow the family and the swap setting.
- The `"{Interact} Open"` formatter, cached per string, family and language, and `Ui.Prompt`.
- Measured: a cached prompt allocates nothing; a screenshot per family.
- Research first: what trademark rules allow for console-style face-button symbols; SDL3's labels for Switch and PlayStation face buttons.

### 11. Splash and credits

- The BRUTAL logo before gameplay, scaled but unaltered and legible, with its Provenance recorded. The licence sets no duration; research suggests every launch, skippable after a 1.5 s hold. The opt-out names the written permission it holds ([ADR 0001](../adr/0001-build-on-brutal.md)).
- `Credits` from the packages' notices and the Provenance manifest, whose test fails on a missing entry or a disallowed licence. `NOTICE.txt` and licence texts copied into publish output.
- Measured: the publish output contains every notice (a test on a published sample).
- Research first: the logo files and size rules on BRUTAL's branding page; how shipped games lay out third-party notices.

### 12. Screenshots and Scripted Runs

- A step runner per [editor-and-tools.md](../design/editor-and-tools.md#scripted-runs): `--screenshot`, `--gpu-timing`, `--quit`, `--timeout`, and input steps through the scripted input source. Exit codes 0, 1, 2 and 3.
- Screenshots read the final pass's input into a lazy per-slot buffer and encode on a worker: 8-bit PNG in SDR, 16-bit PQ PNG with a cICP chunk in HDR. Goldens per renderer; CI compares lavapipe with lavapipe.
- Tests: exit codes and step order with a fake renderer; a `Gpu` test screenshots a known clear colour.
- Answers: where steps live, so a Dedicated Server gets `--quit` and `--timeout` too.
- Research first: Mesa's own screenshot tolerance rules; a permissive PNG encoder against our own on `ZLibStream`.
- **Result:** steps live in the host (`Core`): `GameContext.ScriptedRun` reads them after every Feature started and runs them before each Frame's input poll, or before each Tick in an app without a client, so a Dedicated Server gets `--quit`, `--wait` and `--timeout` ([editor-and-tools.md](../design/editor-and-tools.md#scripted-runs), [app-host.md](../design/app-host.md#scripted-runs-and-exit-codes)). Core adds `--wait`, `--press <input>` (through the run's own `ScriptedInput`), `--quit` and `--timeout`; Features add steps with `AddStep`, and Rendering adds `--screenshot` and `--gpu-timing`. `EngineApp.Run()` now returns the exit code (0, 1, 2, 3), so `Main` ends with `return app.Run();`; during a Scripted Run a crash returns 3 instead of throwing. Screenshots read the encoded swapchain image, not the final pass's input as planned: slice 7 moved the UI composite into the final pass, so its input has no UI ([render-graph.md](../design/render-graph.md#screenshots)). A `RenderPhase.Capture` pass copies into a per-slot buffer made at the first request, and a Streaming worker writes the PNG from an immutable `Screenshot`, our own encoder, while `TakeScreenshot` returns a `ScreenshotHandle` to poll (no `Task` in the Frame): 8-bit sRGB (`cICP` 1/13/0/1, `sRGB`) or 16-bit Rec. 2020 PQ (`cICP` 9/16/0/1, measured `cLLI`). Research in [screenshots.md](../research/screenshots.md): Mesa's trace CI compares exact hashes per device and the CTS uses per-channel thresholds, so goldens are per renderer, compared as decoded pixels with the 0.1% / 2 / 16 rule, and CI requires them for `llvmpipe` only ([testing-and-ci.md](../design/testing-and-ci.md#screenshot-goldens)). ImageSharp's licence needs payment above 1M USD revenue and stb writes 8-bit without colour chunks, so the encoder is ours (about 100 lines, CRC by table, no new dependency).
- **Measured:** the clear-colour Scripted Run (`--wait 2 --screenshot --gpu-timing --quit --timeout 60`) exits with 0 and decodes to 139/181/223, the `OutputColor` value, on the RTX 5090 (driver 617.14) and on lavapipe (Mesa 26.2.4, nightly), with zero synchronization-validation errors; the lavapipe screenshot is the first `llvmpipe` golden. With the screenshot pass idle, a Frame allocates nothing (20 Frames, both GPUs). On the RTX 5090 (Debug) the run took 16 Frames; the screenshot pass costs 0.5 to 2.3 µs (its barriers, and the copy of a 64 × 48 image). Encoding a 1920 × 1080 UI-like image on one worker (Release): 4.8 ms SDR, 16 ms HDR10 and 160 ms scRGB, which converts every pixel to PQ. ffprobe 9.0.1 reads our HDR PNG as `rgb48be`, BT.2020, SMPTE 2084, full range. Five new test methods: three in Core (client steps and exit codes with a fake renderer, Dedicated Server steps, bad steps failing `Build()`), the PNG encoding of nine swapchain formats against a separate decoder, and the `Gpu` run.

### 13. UI analyzers

- `CE0005` flags non-literal format strings to BRUTAL's printf-style ImGui calls. A new rule flags raw `ImGui.*` calls in screens. Each gets a page in `docs/analyzers/` and analyzer tests on source strings.
- Answers: what counts as a screen for the raw-call rule.
- Research first: how analyzers find call sites through `using static` and aliases without false positives.
- **Result:** `CE0005` and `CE0008` are built in `CaelithasEngine.Generators`, with pages in `docs/analyzers/` and research in [roslyn-analyzers.md](../research/roslyn-analyzers.md). Both match bound symbols resolved once per compilation, so `using static`, aliases and `ImGui.Internal` match and a user type named `ImGui` does not. BRUTAL.ImGui 2026.10 formats the text of twelve wrappers plus `Internal.TextFormatted`; `ImGui.Text` is unformatted and allowed. `CE0005` also flags literals with a lone `%` when the call passes no format arguments. The answer: a Screen is a type that implements `IScreen` (new in `CaelithasEngine.UI`, no members yet; slice 9 adds the drawing member), directly, through a base type, or by being nested in one. An interface fails closed where an attribute fails open. `UI` now runs the analyzers on its own code. Core's package used to put them in `analyzers/dotnet/cs`, which NuGet does not pass on, so a game that got Core through `UI` or `CaelithasEngine` had no rules at all. They now ship through Core's `buildTransitive` targets. With packed packages, a direct and a transitive consumer each got `CE0002` once. Two theory tests (31 rows) on source strings, compiled headless against a stub `IScreen`; mutating either analyzer turns them red.

### 14. Main menu sample

- `CaelithasKingdoms.Game` on `UseGameDefaults()`: splash, then a main menu with Play focused (a placeholder until M2), Settings (Skin, HDR mode with a calibration screen for paper white and peak, UI scale, confirm swap, reduced motion, rebinding with Glyphs), Credits and Quit.
- The exit criterion's Scripted Runs in the nightly `gpu-tests` job, the Game in `aot-publish`, and the HDR checklist.
- Answers ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)): how long a lavapipe Scripted Run of the sample takes.
- Research first: how shipped games lay out HDR calibration screens, and Microsoft's HDR calibration guidance.
