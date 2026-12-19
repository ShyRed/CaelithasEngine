# Nature foundation: how each session runs

Status: **accepted**, runs before M4 · The working rules for every session of the [nature foundation](nature-foundation.md) phase. The session briefs: [rendering core](nature-foundation-sessions-core.md) (N1, N2, N4), [determinism and leaves](nature-foundation-sessions-content.md) (N3, N5), [grass](nature-foundation-sessions-grass.md) (N6), and [trees, terrain, light, sky and exit](nature-foundation-sessions-world.md) (N7 to N11). Risks: [nature-foundation-risks.md](nature-foundation-risks.md).

## The loop

As in M3, each session is one slice and one pull request:

1. **Research first.** The brief's "Research first" line names what is still open. Research it with the `research` skill, against primary sources, tagged [V], [S], [M], [calc] or [A] as in [visual-foundation.md](../research/visual-foundation.md). Add the write-up to `docs/research/` as one row of [index-nature-foundation.md](../research/index-nature-foundation.md), or extend the write-up the brief names. Every Generator or look slice also gathers its [Reference Set](../research/README.md#reference-sets): photographs, measured numbers and targets. Then write a short plan in the session's notes.
2. **Build test-first** where the behaviour is headless, under [AGENTS.md](../../AGENTS.md) and [testing-and-ci.md](../design/testing-and-ci.md).
3. **Measure** what the brief's "Done when" names. GPU numbers come from the local RTX 5090 and only while the session holds the GPU (below).
4. **Visual checkpoint** for every slice that changes what a player sees: the approval artefact (below), approved by the maintainer before merge.
5. **Review** by an Opus session at high effort, adversarially, then fix what it names.
6. **File follow-ups** as GitHub issues before the pull request is ready: labelled `follow-up` and its area, on the phase's milestone, naming the slice that should absorb it when one fits. The pull request body lists the issue numbers, and results docs link them. Close the issues the brief's "Absorbs" line names, or say in the pull request why each stays open.
7. **Merge on a green PR tier** (`ci-gate`), with no nightly before merge: the nightly is the safety net, and a red one is fixed or reverted the next morning ([ci-pipeline.md](../design/ci-pipeline.md#ci-tiers)). A slice that changes rendering or the sample reports one local real-GPU smoke run in its PR body ([the command](../design/ci-pipeline.md#local-real-gpu-runs)).

Each slice marks its own row done in the plan's table and writes its measured result into a results doc, `nature-results-<area>.md`, created by the first slice in that area and added to [docs/README.md](../README.md).

## Conventions every brief inherits

M3's lessons.

- **Two GPU queues.** The **desktop queue** is the RTX 5090 and the AMD integrated GPU, which share one CPU. The **laptop queue** is a laptop RTX 3070 (115 W), reached through a Remote Control session; it is independent of the desktop's. Before any GPU benchmark, check that no other Bench, game or `--measure` window is open on that machine, on the GPU or minimised. A throttled window doubles Frame intervals and voids the run. Within a queue, slices marked **M** (measurement-heavy) never run at the same time, and runs on the integrated GPU count as M: it shares the CPU, so nothing heavy runs beside them. **L** marks a run on the laptop queue. Slices marked **C** (capture) take the GPU for short eye checks and captures only, between an M slice's runs, after asking the orchestrator. Slices marked **–** use no local GPU.
- **Measure no more than the question needs** (maintainer, 2026-12-18). Most of a measured run is start-up, not measurement, so:
  - **runs:** one per side for a difference over about 10%; two, alternating A/B/A/B, for a normal comparison; three only for a number recorded as a baseline or tripwire;
  - **walk length:** about 3,000 measured Frames, so 10–20 s on the RTX 5090 and the laptop and up to 60 s on the integrated GPU. A baseline compared with an earlier 60 s walk keeps 60 s;
  - **one launch:** measure several settings in one process, warming up once: `--measure-segment high:Quality=High --measure-segment medium:Quality=Medium --measure-repeat 2 --measure-warm-up 10 --measure 20:out/quality.json` runs A/B/A/B after one discarded warm-up ([sample-measuring.md](../design/sample-measuring.md));
  - **report:** the pull request gives each hold's wall time.
- **Goldens:** capture through CI, never locally:
  - `gh workflow run gpu-tests.yml --ref <branch> -f classes="<Classes>" -f capture=true`;
  - `gh run download <run> -n goldens -D .`;
  - check every new image by eye before committing it.

  The pull request's `gpu (…)` shards then verify. A slice that rebases over another slice's golden change recaptures its own classes rather than merging PNGs by hand.
- **Lavapipe bakes are byte-identical** on Intel and AMD runners. Encode sRGB explicitly, never through a format conversion the driver chooses ([PR #125](https://github.com/ShyRed/CaelithasEngine/pull/125)).
- **Point-placing shaders** (Scatter, Grass Field reads, anything a CPU twin checks) compile with `ShaderFloats.Precise`.
- **Every indirect draw in the Views pass is counted** in the draw and triangle counts that the forest walk asserts on the local GPU (`LocalGpu`).
- **`discard` only in cut-out or fade draws.** After N1a, shading draws test depth `EQUAL` and never discard.
- **The Scene Target** keeps its FP16 cap, turns NaN into 0 before it can spread through history or bloom, and treats alpha as coverage.
- **The depth target is D32S8.** The stencil carries Anime's line mask. A new target that needs depth shares it.
- **Both Shading Presets.** Every rendering slice runs Photoreal and Anime, and adds or updates an Anime golden when Anime's pixels change.
- **Hot paths allocate nothing,** per Frame, tick, instance or Surface Chunk. Every new per-Frame path gets an allocation assertion in its Gpu test or Scripted Run.
- **Docs stay under 12 KB.** Split a doc before it passes 16 KB. Mechanics go in XML doc comments.
- **Generators:** under ADR 0006 until N3a lands, then under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md), accepted. Gameplay Output keeps exact hashes and bumps `Version`. Visual Output bumps its Look Revision, keeps its property tests and refreshes its Contact Sheets with `preview --update`.
- **Shared files** merge one at a time (the plan lists them). `preview.lock.json` and golden PNGs are regenerated after a rebase, never merged by hand.
- **Never** commit reference photographs, scans or Megascans content. CC0 photographs may sit beside a sheet as a yardstick, outside the repository.

## Visual checkpoints with the maintainer

The maintainer is the best check of the look: sparse grass, floating rocks, rootless trees, blurry leaves and pixelation were all seen in runs, not in tests. So every look slice (N5 to N10, and N2 for shimmer) stops before merge for an approval.

**Camera stops.** All sheets use the same four stops of the sample's walk, Photoreal, at the walk's sun angle, High:

| Stop | Where |
| --- | --- |
| Meadow | Slice 23's start still: open ground with the forest edge ahead |
| Edge | Slice 23's forest-edge still |
| Interior | 30 m into the forest, looking along the slope |
| Close | 1 m from a Level 0 Leaf Cluster and a trunk, at eye height |

Until N4b fixes them as named poses in the measuring run, a session reaches them with the sample's warp, `--face` and settle arguments, and records the arguments it used.

**The approval artefact:**

- **Sheet:** one PNG per stop, before on the left, after on the right, at 1920 × 1080 each, same Seed, same time of day, same exposure. Every sheet adds the Reference Set's photographs beside them. Labels name the slice, the branch's commit and the settings.
- **Capture:** a clip of at most 20 s (MP4 or WebM, under 25 MB) when the slice changes something that moves: TAA, wind, grass, Detail Level fades, clouds and shadows. A walk or a slow orbit through the stops.
- **Contact Sheets** from Preview for Generator slices, across at least eight Seeds.
- **Where it lives:** in `artifacts/approvals/<slice>/`, which git ignores. The session shows it, then sends it to the maintainer through the orchestrator (D4). Nothing large is committed. The pull request body lists the files with their SHA-256, the stops, the settings, and the maintainer's verdict quoted with its date.
- **Outcomes:** approve, approve with a follow-up (filed as a `follow-up` issue), or reject with what to change. Two rejections of the same slice trigger that slice's descope criterion in the risk register.

N4b's three scene goldens are approved the same way, from CI's `goldens` artefact, and later look slices update them in the same pull request as the art.

## Spikes first

### N0a. Spike: the leaf and bark comparison sheet (1 day, C)

- **Question:** are the blurry close-range leaves content or renderer? N5 gets its yardstick from the answer.
- **What:**
  - today's leaf-cluster atlas and bark at the Close stop, rendered three ways: as the walk draws them; at 16 samples per pixel, standing in for what TAA converges to; and as Preview's flat Contact Sheet;
  - beside them, CC0 photographs of the sample's three species' leaves, twigs and bark, kept outside the repository;
  - per species, reference statistics read from the photographs and from cited botany: leaf length, aspect, serration count, vein order, twig spacing, furrow spacing and plate size.
- **Writes:** `docs/research/nature-leaf-reference.md`, with the statistics table and the photographs' sources and licences, but not the images.
- **Answers:** how much of the gap supersampling closes (renderer) and how much remains (content), and the statistics that N5's Recipes name.
- **Depends on:** nothing.

### N0b. Spike: mid-range and low-spec calibration (1 to 2 days, M and L)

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

### HDR checks on the laptop

The laptop's DisplayHDR panel (2560 × 1600), where the engine picks an scRGB FP16 swapchain, is the first real HDR panel at hand. The maintainer runs the [HDR checklist](../design/hdr-checklist.md) there, by eye: M1's screens, M2's dawn and M3's forest at noon. It runs again after N2a, which moves bloom, Glare and exposure after the TAA resolve, and in N11. A session drives the runs on the laptop queue; the verdict goes in the results doc.

## ADR 0029's acceptance step

Done: the maintainer accepted [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) on 2026-12-17 (**D1**). Grass, the Grass Field included, is Visual Output; bending and trampling come from an interaction field (N6d) that reads the replicated contacts of characters and Vehicles. FLIP bounds start at a mean of 0.02 and a 99th percentile of 0.3, tuned in N3b; `preview.lock.json` keeps the Contact Sheet images; N3a names the `CE0003` opt-out attribute. N3a to N3c implement the ADR, with `procedural.md` and `testing-and-ci.md`; until N3a merges, Generators follow ADR 0006's hashes.
