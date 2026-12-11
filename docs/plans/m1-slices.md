# M1 slices

Status: slices 1a, 1b, 2, 3 and 13 done; 4 and 6 next · The detail of each slice of the [M1 plan](m1-first-light.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 1a. Spike: SDL3

- `spikes/m1-sdl3/`: an SDL3 window, Vulkan surface and a minimal ImGui platform backend over it, beside the same app on GLFW. BRUTAL ships a backend only for GLFW. Upstream's SDL3 one is about 900 lines and main-viewport only, so ours should be a thin adapter over `Platform` and Actions, not a port.
- Windows runs locally. Linux runs in a temporary workflow on the spike branch with lavapipe and Xvfb: start-up, one frame and NativeAOT, with SDL's virtual joysticks for pad types. No real pads or HDR there.
- Answers ([ui-and-input.md](../design/ui-and-input.md#open-questions)): does SDL3 become the default? Measure pad type accuracy on the pads at hand, HDR queries, text-input areas, backend size and AOT warnings. Research: GLFW suffices for M1; SDL3 is better for rumble, sensors and pad types.
- Research first: Steam Input's interplay with SDL hints; GLFW's GUID byte layout per OS; Joy-Con pairs under each.

**Result:** SDL3 becomes the default, and [ADR 0020](../adr/0020-sdl3-for-platform.md) supersedes ADR 0014. Both apps ran on Windows (RTX 5090) and as NativeAOT under Xvfb with lavapipe. SDL3 typed every pad correctly: a real Xbox Series pad over Bluetooth, and five virtual pads with real VID/PIDs on both OSes. GLFW saw the Xbox pad only as an XInput GUID with no VID/PID. ImGui's IME callback set SDL's text-input area and the spike read it back; injected UTF-8 text reached the field. GLFW has no text-input area API. SDL3 exposes the SDR white level and HDR headroom, but HDR did not decide it: paper white and peak follow [hdr-output.md](../design/hdr-output.md#paper-white-and-peak). Our ImGui adapter is 273 lines, against about 1,800 for BRUTAL's GLFW one. AOT gave 0 warnings for either backend on either OS. SDL3's native library is 2.7 MB on Windows and 4.2 MB on Linux, against 0.23 and 0.45 MB for GLFW. Warm start-up was the same for both: about 50 ms on Linux and 0.6 to 0.7 s on Windows. Not measured: a real IME, PlayStation and Switch hardware, Steam Input live, and Wayland (the headless KWin job did not start). SDL3 is zlib-licensed, and its HIDAPI code ships under the original HIDAPI licence. The spike code was never merged, and its branch was deleted.

### 1b. Spike: HDR swapchain

- `spikes/m1-hdr/`: raw Vulkan on BRUTAL's bindings. Ranks the surface's formats and colour spaces, presents a PQ test pattern at known nits in scRGB and HDR10, and falls back to SDR.
- Windows runs locally; HDR colour spaces appear only with Windows HDR on, so the session asks the user whether an HDR display is attached. Linux: a temporary workflow proves the SDR fallback on Xvfb. Real Linux HDR needs an HDR display and a colour-managed Wayland compositor; without one the answer is "unverified, SDR fallback".
- Answers: paper white and peak per OS. GLFW reports neither; Windows has DisplayConfig and DXGI; Linux has no portable source.
- Research first: Wayland colour management in current KWin, GNOME and Mesa releases, and NVIDIA's driver; SDL3's Windows white-level code; Wayland's 80 versus 203 nit reference white.

**Result:** answered in [hdr-output.md](../design/hdr-output.md), split out of `rendering.md`, with sources in the [research](../research/hdr-output.md). HDR is chosen only from the surface's colour-space list. Windows ranks scRGB, HDR10, then SDR; Linux ranks HDR10, scRGB, then SDR. SDR swapchains are UNORM with the final pass encoding sRGB: `_SRGB` swapchains failed validation on NVIDIA. Paper white on Windows is `DISPLAYCONFIG_SDR_WHITE_LEVEL` / 1000 × 80 nits, the source SDL3 uses too; peak comes from DXGI `GetDesc1`. Linux has no portable source, so both are settings, defaulting to 203 and 1000 nits. Measured on Windows (RTX 5090, driver 617.14): no HDR display was attached, so only sRGB formats were listed. The SDR fallback presented with validation clean, and the white level (80 nits) and the default DXGI peak (270 nits) were read. Windows HDR output is unverified. Linux, in a temporary workflow: Xvfb + lavapipe listed only sRGB, and a forced HDR10 mode fell back to SDR. Under headless KWin 6.8.4 (Mesa 26.2.8 lavapipe) both PQ and scRGB swapchains presented; under mutter 51.2 only PQ was offered, as the sources predicted. Real Linux HDR on a panel is unverified. The spike code was never merged, and its branch was deleted.

### 2. Actions

- In `Core`, headless: Action kinds, Action Maps with blocking rules, Bindings per device family stored as physical keys, the context stack, the axis chain with dead zones 0.2 (sticks) and 0.1 (triggers), Toggle as a per-Action option, held inputs cleared on focus loss, and a `TextEntry` Map.
- Device input arrives as plain structs defined here; slice 4 produces them. One Local Player owns all devices.
- Rebinding rules without UI: listen for the next input, reserved keys, conflicts, differences saved as Settings with a version.
- Measured: sampling Actions allocates nothing per Frame; a property test of the axis chain.
- Research first: how Unity, Unreal and Godot resolve one input bound in two live Action Maps; repeat delay and rate for held directions.

**Result:** `CaelithasEngine.Core.Actions`, headless. `PlayerInput` is the one deep module: context stack, Bindings, Toggle, repeat, listen and rebind, `ActionSettings`. `DeviceEvent` is the seam slice 4 produces into, with keys as physical positions (`Key`, W3C `code` names), sticks normalised y up, up to 8 pads. Research answers ([input-and-actions.md](../research/input-and-actions.md), sections 1 and 8): Unity lets every enabled Map see a shared control, Unreal ranks contexts by priority with a per-Action consume flag and no tie rule, Godot's polling ignores "handled". So stack order alone decides: the top Map takes what it binds and `MapBlocking` (`None`, `Keyboard`, `All`) decides the rest. Repeat 0.4 s then 0.1 s, between ImGui nav (about 0.2 s and 0.04 s) and Unity UI (0.5 s and 0.1 s). Decisions moved into [ui-and-input.md](../design/ui-and-input.md#actions-core).
Measured: two Frames of every input kind plus reads allocate 0 bytes over 100 runs after warm-up (`ActionAllocationTests`). The axis chain property test (`AxisChainProperties`, random chains and stick pushes) holds: zero inside the dead zone, full past the outer zone, monotonic along a push, direction kept, never above the scale. It found tiny inputs losing their direction to float underflow, so lengths are computed in double. Open for later slices: modifier Bindings (Shift+B), last-used Device Family for Glyphs, honouring the OS key repeat, per-part dead zones in pad composites.

### 3. Asset Cache

- `AssetName`, `Handle<T>` with fallback until ready, the loose-file source. Packs, import and streaming wait for M2.
- The cache per [assets.md](../design/assets.md#asset-cache): keys, header validation, temp file plus rename, a per-GPU section, LRU budget, `--no-cache` and `--rebuild-cache`, and it never fails a start.
- Answers: how engine-shipped Assets (default font, BRUTAL logo) reach a game: embedded resources or files copied by `buildTransitive` targets.
- Measured: golden keys; corrupt, foreign and concurrent writes rebuild; a cache hit in the Bench.
- Research first: replace and flush semantics of `File.Move` on NTFS and ext4; what NuGet packages do to ship content files to a game's output.
- **Result:** built in `Core` (`CaelithasEngine.Core.Assets`): `AssetName`, `Handle<T>`, `IAssetLoader<T>`, loose-file and embedded sources, `AssetLibrary` (`game.Assets`, `UseAssets()`) on two `Streaming` workers, finished loads applied once per Frame by `Apply`, and the `AssetCache`. Research in [asset-cache.md](../research/asset-cache.md). Engine-shipped Assets are embedded resources, overridable by a loose file ([ADR 0019](../adr/0019-engine-assets-are-embedded-resources.md)). Whether NativeAOT keeps a resource no code names is unverified: this machine has no linker, so the first embedded Asset (slice 10) checks it in the nightly AOT publish. Slice 4's Frame must call `game.Assets.Apply()`.
- **Measured:** a golden key, computed apart in Python from the documented layout, plus a property test that different input lists never share a key. Seven kinds of damage (truncated, a flipped content or header bit, zero fill, appended bytes, empty, another key's entry) each miss, delete and rebuild without a warning. Eight caches writing and reading one 64 KiB key at once leave one valid entry and no temporary file, and no read is torn. An uncreatable folder runs without a cache and logs once. LRU eviction keeps entries this run used (even with a stale stamp), young temporary files and any file outside the entry layout, such as a game's saves. A loose file that matches only by ignoring case fails on Windows as on Linux. `Apply` allocates nothing. Bench `AssetCache.Hit64K`: about 130 µs on Windows (280 µs before stamping only a run's first use), 64 KiB allocated per hit, the entry itself. Fourteen new test methods (theory rows aside): this slice adds a module with two public seams, the cache and the library.

### 4. Platform and the Frame

- `IPlatform` with the adapter slice 1a chose: windows, displays (size, refresh, scale, HDR state, paper white, peak), keyboard, mouse and gamepads into slice 2's structs, key labels for the player's layout, text input with an input area. Microphones, clipboard and file dialogs wait.
- A headless fake platform and a scripted input source ship in the package. One contract suite runs against the fake (PR CI) and the real adapter (`Gpu`, nightly).
- The main-thread Frame loop, `FrameContext` and `ProcessRoles.Client`. Answers: does the loop live in `Core`, so `TestHost` can step Frames, or in `Platform`? Recorded in [app-host.md](../design/app-host.md).
- Measured: polling and translating device input allocates nothing per Frame.
- Research first: SDL3 key labels per keyboard layout and focus-loss key releases per OS; how SDL3 reports DPI scale changes.
- **Result:** the Frame loop lives in `Core` ([app-host.md](../design/app-host.md#the-client-and-the-frame)): `UseClient(maps)` adds `game.Client` with the Local Player's `PlayerInput`, Frame Systems, `FrameContext`, `--frames N` and `ProcessRoles.Client`. `TestHost.RunFrame` steps Frames on fake time, and each Frame calls `game.Assets.Apply()`. `CaelithasEngine.Platform` has `IPlatform` and `IWindow`, the internal SDL3 adapter, `FakePlatform` and `UsePlatform()` ([platform.md](../design/platform.md), split out of `ui-and-input.md`). `ScriptedInput` went to `Core`, not the Platform package as planned, because it needs no OS and `TestHost` uses it without a client package. Research answers, with sources, in [sdl3-platform.md](../research/sdl3-platform.md). Labels: `SDL_GetKeyFromScancode` at modifier level 0, then `SDL_GetKeyName`, rebuilt on start, `KEYMAP_CHANGED` and the first focus gain, since the initial keymap sends no event. Focus loss: SDL sends key-ups on all three OSes but never releases mouse buttons, and pads fall silent, so the engine releases everything on `FocusLost`. DPI: window units are pixels on Windows and X11 and points on Wayland; the swapchain follows the pixel size and UI follows `SDL_GetWindowDisplayScale`.
- **Measured:** a Frame with scripted input, Actions and two Frame Systems allocates 0 bytes over 100 runs after warm-up (`ClientTests`). A poll that translates key, mouse, wheel, pad and text events allocates 0 bytes on `FakePlatform` and on the SDL3 adapter (`PlatformContract`, on Windows and in the nightly `gpu-tests` job on Linux under Xvfb). The contract suite passes on both platforms with SDL virtual gamepads of real vendor and product ids. Fifteen new test methods: the slice adds two public seams, the client in `Core` (5, one a regression test for disposing during `Run()`) and `IPlatform` (8 contract methods, each run against both platforms, plus 2 for the Feature). Open: who creates the main window and its Vulkan surface (slice 5), Frame pacing comes from present (no frame cap yet), input from several windows goes to one Local Player, the IME composition string waits for the UI kit's text field, and Windows HDR values are unverified on an HDR display.

### 5. Device and swapchain

- Device choice per [rendering.md](../design/rendering.md#vulkan-baseline-and-device): a pure function over the capabilities rejects a device, naming the gap. VMA within the memory budget.
- A swapchain per window, recreated on resize, out-of-date and HDR toggle. FIFO, 2 frames in flight, render-finished semaphores per swapchain image, present fences where `swapchain_maintenance1` exists. HDR modes from slice 1b.
- The first `Gpu` tests present to an Xvfb window on lavapipe under validation. The nightly job installs the validation layers and stops accepting exit code 8.
- Answers: do BRUTAL's bindings cover Vulkan 1.4, `EXT_mesh_shader`, `EXT_hdr_metadata` and `swapchain_maintenance1`?
- Measured: acquire and present allocate nothing per Frame; time to first present.
- Research first: the spec's rule for the acquire semaphore after a failed acquire; what the nightly's lavapipe supports (sync2, dynamic rendering, sync validation).

### 6. Shader cache

- Slang compiled at run time. One global session per worker, created and released there in Slang's fixed order: BRUTAL's binding never releases on its own. SPIR-V and reflection stored in the Asset Cache under a key of compiler version, target, entry points, defines and every include's hash.
- The pipeline-cache blob wrapped in our header (adding pointer size and driver version) and validated as pure byte logic. Monolithic pipelines in M1. The permutation table recorded and replayed.
- Tests: a double compile checks that SPIR-V is byte-stable.
- Measured: cold and warm start of a shader set in the Bench.
- Research first: whether the pinned Slang fixes issues 6344 and 6480 (release order); a global session's memory, to cap workers.
- **Result:** built in `Rendering` ([shader-pipeline.md](../design/shader-pipeline.md), split out of rendering.md): `ShaderCompiler` with `ShaderRequest`, `CompiledShader` and `ShaderLayout`; `PipelineCacheBlob` and `GpuIdentity`; a new `CaelithasEngine.Rendering.Tests` project. Research in [shader-cache.md](../research/shader-cache.md). Slang 2026.7 does not fix the release order: 6344 was closed by a docs change and 6480 is open, so every Slang object is released explicitly, the global session last, on its worker thread. A global session costs 140 to 220 ms and about 150 MiB, so workers are capped at a quarter of the cores (1 to 4) and release their sessions when a batch ends. Our `ISlangFileSystem` records every file Slang read or looked for in vain, so the key covers imports, includes and shadowing files without parsing them. The key's Slang version is the pinned native package version, baked in at build, so a warm start loads no Slang. Engine-shipped shaders, the pipeline state in the permutation table and `vkCreatePipelineCache` wait for slice 7.
- **Measured:** the same request on two workers gives byte-identical SPIR-V (PR CI, Linux), and three processes on Windows gave one hash. Editing an include, an import or the module recompiles, and so does adding a `.slang-module` that shadows an import; `\r\n` line endings don't. A source that throws fails only its shader. A warm start reads every shader with no global session. A blob header against golden bytes computed apart in Python, and thirteen kinds of damage or foreign GPU each rejected. Bench on Windows, 16 cores, eight permutations of five modules: `Shaders.ColdStart` about 0.72 s on four workers, `Shaders.WarmStart` about 1.6 ms (two cache reads per permutation), so SHA-256 stays the Asset Cache's hash. Nine new test methods (theory rows aside), more than five because the slice adds two public modules: six behaviours of the compiler, three of the blob.

### 7. Render graph and GPU timings

- A pure plan (order, culled passes, barriers, lifetimes) compiled from declared reads and writes, and an executor that walks it each Frame with static pass callbacks. One graphics queue, pooled targets, the swapchain image imported. Rebuilt only on feature, View count or size class changes.
- The FP16 scene target and the final pass that encodes to sRGB, scRGB or HDR10, with AgX as the default tonemapper unless its HDR fit fails.
- One timestamp query pool per frame slot, read two frames later through availability bits, never waiting. Timing JSON names the GPU, driver and timestamp period.
- Tests: a hazard simulator replays random plans as a property test, the CPU twin of sync validation. A fake recorder pins zero allocations. CPU-computed PQ and scRGB references check the encode.
- Measured: allocation test of recording; pass timings on the local GPU.
- Research first: whether UI composites into the FP16 target before encoding or after it at paper white; AgX parameters for peaks of 400 to 4000 nits.

### 8. ImGui renderer

- Per [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md) and ImGui 1.92's texture protocol: dynamic rendering, persistent mapped buffers per frame in flight, texture ids as bindless indices, uploads without idling the queue. The vertex shader converts sRGB to linear and applies paper white (1.0 in SDR). The ImGui platform backend adapts `Platform` and Actions.
- Tests run ImGui headless in our own harness, not ImGui's Test Engine (native C++, paid above a turnover), and record draw data on a fake recorder.
- Measured: zero bytes per UI Frame; GPU and CPU cost of the ImGui demo window on the local GPU.
- Research first: whether blending in linear thins text; how 1.92's dynamic atlas behaves at first use of a size.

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
