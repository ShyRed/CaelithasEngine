# Nature foundation: spikes and the HDR checks

Status: **done** (N0a, N0b) · Split out of [nature-foundation-sessions.md](nature-foundation-sessions.md), which holds the loop every session follows.

## N0a. Spike: the leaf and bark comparison sheet (1 day, C)

- **Question:** are the blurry close-range leaves content or renderer? N5 gets its yardstick from the answer.
- **What:**
  - today's leaf-cluster atlas and bark at the Close stop, rendered three ways: as the walk draws them; at 16 samples per pixel, standing in for what TAA converges to; and as Preview's flat Contact Sheet;
  - beside them, CC0 photographs of the sample's three species' leaves, twigs and bark, kept outside the repository;
  - per species, reference statistics read from the photographs and from cited botany: leaf length, aspect, serration count, vein order, twig spacing, furrow spacing and plate size.
- **Writes:** `docs/research/nature-leaf-reference.md`, with the statistics table and the photographs' sources and licences, but not the images.
- **Answers:** how much of the gap supersampling closes (renderer) and how much remains (content), and the statistics that N5's Recipes name.
- **Depends on:** nothing.

## N0b. Spike: mid-range and low-spec calibration (1 to 2 days, M and L)

- **Question:** what one millisecond on the 5090 at 1080p costs on a 3060-class GPU, per pass, replacing the budget's 5.0 ratio; and what the walk costs on a low-spec GPU. Three points:
  - **A laptop RTX 3070 (115 W): the mid-range reference, measured.** It is roughly a desktop RTX 3060's class. It runs on the laptop queue, through a Remote Control session.
  - **An AMD integrated GPU (RDNA): the low-spec reference, measured,** and the first cross-vendor check: an AMD driver and RDNA, never tested before.
  - **No other point** (maintainer's rule, 2026-12-17): the test points are the RTX 5090, the AMD integrated GPU and the laptop RTX 3070 only. No session changes any GPU's clocks, power limits or driver settings, or emulates another GPU class, so the planned locked-clock 5090 cross-check is dropped.
- **What:** slice 23's 60 s walk with `--measure`, unchanged, at 1920 × 1080 output, High, MSAA off, on each point; then Low on the iGPU at 720p and 1080p. Three runs each, the median per pass. On the laptop and the 5090, terrain streaming start-up too, cold and warm (as in N4a). One pass of the Gpu test classes on the iGPU under validation, recording any vendor difference as a finding.
- **The laptop:** plugged in, at its highest performance power mode, warmed by one discarded run so thermal limits settle; GPU clock and power recorded over each run; GPU time, not Frame intervals, compared, since its 165 Hz panel paces presents. It has the Vulkan SDK and its validation layer (installed by the maintainer, 2026-12-17), so validation runs there too.
- **Picking the iGPU:** `DeviceChoice` prefers a discrete device unless `RenderingSettings.Device` names part of another's name. The spike checks that the sample's runs can set it from the command line, and adds an option if not. Docs name only "an AMD integrated GPU (RDNA)" and a laptop RTX 3070 (115 W), never the machines. It also checks the iGPU can present to the window; if not, it measures offscreen.
- **Caveats beside every iGPU number:** it shares system memory, its bandwidth and the CPU's power limit, so main-thread and Generation work slow it. It measures with the CPU otherwise idle, on the desktop queue like any M slice.
- **Writes:** a calibration section in [visual-foundation-budget.md](../research/visual-foundation-budget.md): the laptop's per-pass factors against the 5090, the iGPU's numbers and class, and a proposed **Low target** for the iGPU ([the exit criterion](nature-foundation.md#exit-criterion)) that N4a fixes with the maintainer.
- **Depends on:** nothing. Its desktop runs fit between M slices, before N1a measures.

## HDR checks on the laptop

The laptop's DisplayHDR panel (2560 × 1600), where the engine picks an scRGB FP16 swapchain, is the first real HDR panel at hand. The maintainer runs the [HDR checklist](../design/hdr-checklist.md) there, by eye: M1's screens, M2's dawn and M3's forest at noon. It runs again after N2a, which moves bloom, Glare and exposure after the TAA resolve, and in N11. A session drives the runs on the laptop queue; the verdict goes in the results doc.
