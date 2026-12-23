# Nature foundation: how each session runs

Status: **accepted**, runs before M4 · The working rules for every session of the [nature foundation](nature-foundation.md) phase. The session briefs: [rendering core](nature-foundation-sessions-core.md) (N1, N2, N4), [determinism and leaves](nature-foundation-sessions-content.md) (N3, N5), [grass](nature-foundation-sessions-grass.md) (N6), and [trees, terrain, light, sky and exit](nature-foundation-sessions-world.md) (N7 to N11). Risks: [nature-foundation-risks.md](nature-foundation-risks.md).

## The loop

As in M3, each session is one slice and one pull request. The order matters: review comes before every GPU run, capture and sheet, so its fixes never void them (maintainer, 2026-12-19, from a retrospective of 12 slice PRs that found 47 rework events, 15 of them review findings that voided measured or captured work).

1. **Research first.** The brief's "Research first" line names what is still open. Research it with the `research` skill, against primary sources, tagged [V], [S], [M], [calc] or [A] as in [visual-foundation.md](../research/visual-foundation.md). Add the write-up to `docs/research/` as one row of [index-nature-foundation.md](../research/index-nature-foundation.md), or extend the write-up the brief names. Every Generator or look slice also gathers its [Reference Set](../research/README.md#reference-sets): photographs, measured numbers and targets. An integration of third-party native code first builds the bare SDK on both CI OSes with the pinned compilers, and settles which tier its tests run on.
2. **Plan** in the session's notes, under four headings, each filled or marked "none": the edge states (first Frame after a cut, empty history, inset or split Views, failure paths), the goldens and Contact Sheets the change touches, the property or calibration tests to write first, and the measurement settings (resolution, Render Scale, Quality, present mode, cold or warm). A bar in the brief that the plan cannot reach goes to the orchestrator now, not after building.
3. **Plan critique,** only where code is expensive to redo: new state or concurrency, a native seam, a temporal or rendering invariant, or Gameplay Output. A fresh read-only Opus subagent at high effort, about 15 minutes, checks the plan against the ADRs, the design docs and the code it touches. Its findings become test rows or plan lines.
4. **Build test-first** where the behaviour is headless, under [AGENTS.md](../../AGENTS.md) and [testing-and-ci.md](../design/testing-and-ci.md). Run only the test projects or classes the change can affect, in Release; CI runs the whole suite ([the rule](../design/running-tests.md#what-to-run-locally), maintainer, 2026-12-23). A Generator or look slice checks its output's numbers against the Reference Set's measured range before freezing the look.
5. **Review** by an Opus subagent at high effort, adversarially, then fix what it names. The reviewed commit, plus any rebase, is the **freeze**.
6. **Smoke run before measuring:** one short run, outside any hold, whose `--measure` header shows the plan's settings: present mode, no 60 Hz cap, thread counts, Settled reached, a wall-clock timer and a cooked Pack.
7. **Measure, capture and sheet once, on the frozen commit:** what the brief's "Done when" names, the CI goldens and the approval artefact. Measured, captured and sheet commits all equal the reviewed one. A fix that measurement forces gets a short review of its own delta, and only the runs it affects run again. Runs go to the laptop queue or a desktop hold (below).
8. **Visual checkpoint** for every slice that changes what a player sees: the approval artefact (below), approved by the maintainer before merge.
9. **File follow-ups** as GitHub issues before the pull request is ready: labelled `follow-up` and its area, on the phase's milestone, naming the slice that should absorb it when one fits. The pull request body lists the issue numbers, and results docs link them. Close the issues the brief's "Absorbs" line names, or say in the pull request why each stays open. A number deferred to the RTX 5090 or the AMD integrated GPU is a row in [#221](https://github.com/ShyRed/CaelithasEngine/issues/221), not an issue of its own (maintainer, 2026-12-19).
10. **Merge on a green PR tier** (`ci-gate`), with no nightly before merge: the nightly is the safety net, and a red one is fixed or reverted the next morning ([ci-pipeline.md](../design/ci-pipeline.md#ci-tiers)). A slice that changes rendering or the sample reports one local real-GPU smoke run in its PR body, at the final head ([the command](../design/ci-pipeline.md#local-real-gpu-runs)), beside the affected tests' summary lines.

Still iterative, whatever the order: the maintainer's verdict on a look, performance that shows only by running, and driver or toolchain quirks.

Each slice marks its own row done in the plan's table and writes its measured result into a results doc, `nature-results-<area>.md`, created by the first slice in that area and added to [docs/README.md](../README.md).

## Conventions every brief inherits

M3's lessons.

- **Two GPU queues.** The **desktop queue** is the RTX 5090 and the AMD integrated GPU, which share one CPU. The **laptop queue** is a laptop RTX 3070 (115 W), reached through a Remote Control session; it is independent of the desktop's. Since 2026-12-19 the desktop is reserved for the maintainer: sessions measure relatively on the laptop, against its World share of 11.5 ms, and defer desktop numbers to [#221](https://github.com/ShyRed/CaelithasEngine/issues/221). Before any GPU benchmark, check that no other Bench, game or `--measure` window is open on that machine, on the GPU or minimised. A throttled window doubles Frame intervals and voids the run. Within a queue, slices marked **M** (measurement-heavy) never run at the same time, and runs on the integrated GPU count as M: it shares the CPU, so nothing heavy runs beside them. **L** marks a run on the laptop queue. Slices marked **C** (capture) take the GPU for short eye checks and captures only, between an M slice's runs, after asking the orchestrator. Slices marked **–** use no local GPU.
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

| Stop | Where | Pose from the start |
| --- | --- | --- |
| Meadow | Slice 23's start still: open ground | The start's heading, towards the moonrise |
| Edge | Slice 23's forest-edge still | Facing 255° |
| Interior | Inside the forest, looking along the slope | Facing 255°, 100 m on |
| Close | Close to Leaf Clusters and trunks, at eye height | Facing 255°, 120 m on |

A run reaches a stop with `--stop meadow`, `edge`, `interior` or `close` and then `--settle` (`CameraStop`, N4b): the stop's place and sunrise+150m at once, with no warp or walk. Sheets and measurements name the stop, not hand-rolled arguments.

**The approval artefact:**

- **Sheet:** one PNG per stop, before on the left, after on the right, at 1920 × 1080 each, same Seed, same time of day, same exposure. Every sheet adds the Reference Set's photographs beside them. Labels name the slice, the branch's commit and the settings.
- **Capture:** a clip of at most 20 s (MP4 or WebM, under 25 MB) when the slice changes something that moves: TAA, wind, grass, Detail Level fades, clouds and shadows. A walk or a slow orbit through the stops, made with `--record` ([how](../design/sample-measuring.md#output-size-and-clips)).
- **Contact Sheets** from Preview for Generator slices, across at least eight Seeds.
- **Where it lives:** in `artifacts/approvals/<slice>/`, which git ignores. The session shows it, then sends it to the maintainer through the orchestrator (D4). Nothing large is committed. The pull request body lists the files with their SHA-256, the stops, the settings, and the maintainer's verdict quoted with its date.
- **Outcomes:** approve, approve with a follow-up (filed as a `follow-up` issue), or reject with what to change. Two rejections of the same slice trigger that slice's descope criterion in the risk register.

There are no scene goldens of the stops (the maintainer, 2026-12-19): lavapipe draws slowly, so CI keeps only the renderer's per-feature goldens on fixture content, and the look is judged on these sheets from a real GPU. Whoever changes a shader checks it on their own GPU.

## Spikes first

N0a, N0b and the HDR checks on the laptop: [nature-foundation-sessions-spikes.md](nature-foundation-sessions-spikes.md).

## ADR 0029's acceptance step

Done: the maintainer accepted [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) on 2026-12-17 (**D1**). Grass, the Grass Field included, is Visual Output; bending and trampling come from an interaction field (N6d) that reads the replicated contacts of characters and Vehicles. FLIP bounds start at a mean of 0.02 and a 99th percentile of 0.3, tuned in N3b; `preview.lock.json` keeps the Contact Sheet images; N3a names the `CE0003` opt-out attribute. N3a to N3c implement the ADR, with `procedural.md` and `testing-and-ci.md`; until N3a merges, Generators follow ADR 0006's hashes.
