# AGENTS.md

Guidance for AI agents (and humans) working in this repository. Claude Code reads it through `CLAUDE.md`.

## Project

CaelithasEngine: a code-first 3D engine in C# (.NET 11, `net11.0` only, except the analyzer project) on the BRUTAL framework, for Windows x64 and Linux x64. It ships as NuGet packages `CaelithasEngine.*`. Its heart is generated content: planets, forests, rivers, animals and people come from **Recipes** that a game developer writes, and the sample game CaelithasKingdoms shows what the engine can do. Much of it is built and some packages are still empty: [docs/start-here.md](docs/start-here.md) says which. What comes next: `docs/design/roadmap.md`.

## Orientation

Three steps before your first change:

1. **Read [docs/start-here.md](docs/start-here.md)** once: the tour of the code, with the files to open for common tasks and the quickest way to see what you changed.
2. **Read the one design doc of your area** (`docs/README.md` is the index), and what it links for your question. `docs/design/architecture.md` too before a change that crosses packages or threads, `docs/design/api-guidelines.md` before adding public API.
3. **Search before you write** a helper, a mesher, a noise or a pattern: the engine has most of them, and a second copy is refused in review. Where no design doc owns the thing yet, research first how others solve it, with cited primary sources (`docs/research/`).

- **Vocabulary:** `GLOSSARY.md` is long, so look terms up (`grep -n -A4 "^\*\*Surface Chunk" GLOSSARY.md`) and don't read it whole. Use its bold terms in code, docs, commits and issues, never its _Avoid_ words. When a new term settles, add it there.
- **Decisions:** `docs/adr/`. Respect them. A change that contradicts one supersedes it with a new ADR in the same change.
- **When a doc and the code disagree,** the code is right about what is built, the doc about what was decided. Mend the doc in the same change.
- **Locating code:** `grep -n` plus line ranges, not whole files: some have 2,000 lines. Use an exploring subagent when orientation needs more than about five files.

## Hard rules

- **Package layers** (`docs/design/architecture.md`, "Package layers") are enforced by `tests/CaelithasEngine.Architecture.Tests`. Headless packages never touch GPU, window, audio or microphone code.
- **Hot paths allocate nothing:** per frame, tick, entity, packet or Surface Chunk. No LINQ, capturing lambdas, boxing, `params` or string building there. No `async`/`await` in the frame or tick.
- **One owner thread per piece of state.** Workers get immutable inputs and return results through queues.
- **AOT and trim safe:** no reflection, no `Reflection.Emit`, source-generated JSON and logging only.
- **Generators pause:** a run gives way to more urgent work at least every half second (`GenContext.PausePoint`, `For` or `ThrowIfCancelled`), never while holding a lock.
- **Generators are pure** (ADR 0006, 0029): output depends only on the Recipe, the Generator version and its Look Revision. Gameplay Output uses the restricted arithmetic, and a change in it bumps the version and updates its golden tests in the same change. A change in Visual Output only bumps the Look Revision.
- **Generated on the fly:** whatever a Generator makes can be made while the game plays, with no cache and nothing baked ahead, and play goes on meanwhile. The Asset Cache and data shipped with a game only save time: both are optional, the game decides over them, and the player may set the cache's size. So a slow start is mended in the generation first.
- **Stack memory is not zeroed** (`SkipLocalsInit` in every project): write or `Clear()` a `stackalloc` buffer before reading it.
- **BRUTAL conventions:** read `brutal-conventions.md` in the `ahwoo.brutal.core` NuGet package before touching BRUTAL types. `Ptr<T>` is a view and `PtrOwner<T>` owns. `[Fixed]` spans never escape. Use stock exception types only.
- **Licences:** add only dependencies and Assets whose licence lets games ship commercially. Record the Provenance of every shipped Asset. Never copy content from other games.
- **Native code** (`docs/design/native-code.md`): our C/C++ stays a thin shim over third-party code built from pinned upstream sources with pinned compilers, and every native package passes the native gates: strict warnings, a sanitized CTest harness, clang-format, clang-tidy and CodeQL.
- **Quality tiers:** never tone a visual down for the weakest GPU. Design it for High and Ultra at the best look their GPUs can afford, and give Low its own path (shader, drawing distance, density) where an integrated GPU can't carry it. Only heights and shapes that are Gameplay Output are the same at every Graphics Quality; how finely they are drawn may differ.
- **Shaders:** a new or changed shader is read before an AMD GPU draws it (`docs/design/gpu-tests.md`, "New shaders on an AMD GPU"), as a wrong address there can take the whole computer down. What a shader shares with C# changes in both in the same change.
- **GPU workarounds:** a workaround for one GPU vendor, driver or renderer gets a row in `docs/design/gpu-workarounds.md` in the same change, and its code comment names the row's issue.
- **Systems, not one-off solutions:** a feature is a configurable system a game can reuse and change, and what the sample shows is one starting Recipe of it. Its plan names the system, what a game sets and unlike uses; its first pull request proves a second, unlike one. A system with game rules, such as burning or damage, is optional: a game adds it itself, `UseGameDefaults()` never does, and without it nothing pays for it. A look never brings a rule along.
- **Reference Sets:** Generator and look work starts from real photographs and measured numbers, not memory (`docs/research/README.md`, "Reference Sets"). Photographs stay outside the repo. Their licence is looked up where the picture comes from, not only where it is mirrored.
- **Counts and tools are held against one real picture** of the game before anybody decides by them: the same radius, grid and distance, or they count something else.
- **Captures come from the engine:** stills and clips of the game come only from its own readback (the Scripted Run steps `--screenshot` and `--record`, at `--output-size` when the window can't be that size), never from a grab of the screen or a window, such as ffmpeg's `gdigrab` or `CopyFromScreen`. A grab records the desktop, other windows and the cursor. If the engine can't capture something, add the capture to the engine.

## Tests

Policy and reasons: `docs/design/testing-and-ci.md`. In short:

- Test **behaviours** of a package's public interface, never single methods or classes. Use real internals, and fakes only at GPU, window, audio, network, clock and filesystem edges. Assert on results, not calls.
- **Extend before adding:** add a theory row or an assertion to the nearest existing test first. Aim for about one new test method per behaviour changed. More than five in one change needs a stated reason.
- **Never test** private members, trivial getters, records or constructors, framework or BRUTAL behaviour, generated code, or "does not throw". Use one property or golden test instead of many examples.
- A bug fix gets one regression test at the highest seam where the bug can be made to show; where none can show it, say so in the pull request. Delete tests that only break on refactors.
- Never skip, loosen or delete a failing test to get green unless the requirement changed, and say so.
- Tests are small: no GPU, window, audio device, microphone, network or sleeps, and nothing over 1 s without the `Slow` trait. Never wait on the clock: use `Eventually.Until` and fake time.
- **Run only what your change can affect, locally:** its test projects or classes, in Release (`docs/design/running-tests.md`). `Slow` ones too, as the PR tier leaves them out. Never the whole suite: CI covers the rest. Quote the summary lines in the PR and name what CI covers.
- CI tiers (`docs/design/ci-pipeline.md`): merge on a green `ci-gate`, the PR tier, which runs `Gpu` tests too. Don't dispatch the nightly before a merge.
- CI `Gpu` tests on lavapipe render single-digit Frames of fixed scenes. Whole-game Scripted Runs are `LocalGpu`, real GPUs only. A PR that changes rendering, the sample game or a body's Bake stages reports one local smoke run in its body: `dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu`, after cooking the sample's Pack (`docs/design/gpu-tests.md`, "Local real-GPU runs"), with its summary line or a screenshot.

## Commands

On a computer with a queue (`CLAUDE.local.md`) each of these goes through it.

```bash
dotnet build                          # whole solution, warnings are errors
dotnet test -c Release --project tests/CaelithasEngine.Core.Tests   # one project; add --filter-class "*.AssetCacheTests" for a class
dotnet run --project samples/CaelithasKingdoms/CaelithasKingdoms.Game
dotnet run -c Release --project tools/CaelithasEngine.Bench -- --compare main   # performance: alternating runs, noise floors
dotnet restore --force-evaluate       # after changing Directory.Packages.props; commit the lock files
```

- Package versions live only in `Directory.Packages.props`. A `<PackageReference>` has no `Version`.
- Build output goes to `artifacts/`.
- `dotnet test` exits with code 8 when a test project has zero tests. That is intentional: add a test.

## Docs discipline

- Docs record decisions, constraints, reasons and budgets. Mechanics go in XML doc comments, and the doc names the type.
- Update the design doc or ADR in the same change as the code that changes a decision.
- Aim for docs under 12 KB, and split one that grows past 16 KB. `GLOSSARY.md` is exempt: it is one list and is never split or trimmed for size. Add any new file to `docs/README.md`, a plan, slice or results doc to `docs/plans/README.md`, or a research write-up as one row in its milestone's index, listed in `docs/research/README.md`.

## Git

- Conventional Commits: `<type>(<scope>): <description>`, with the package or area as scope, such as `feat(universe): add Kepler rails`.
- A `!` marks breaking changes, including Generator output changes.
- **Leftovers:** fix a small find in the same pull request when it needs no new design or measurement. File an issue, labelled with its area, only for a fault that a player or a game developer runs into, for a failed exit criterion, or when the maintainer asks. Search for an existing one first. At most one new issue per pull request; a second needs the orchestrator's yes, except for faults players see. Anything else is one line under "Left" in the pull request, or a known limit in the design doc, and nobody owes it.
- **Weak spots of a look** are one line in their area's collecting issue (`gh issue list --search "collecting issue in:title"`), never an issue of their own.
- **Milestones:** new issues go to the Backlog. A milestone in its exit run takes only what fails its exit criterion. When a milestone ends, every Backlog issue is picked for the next one or closed; the Backlog holds at most 30.
- **After joining main** look at `git diff --stat origin/main...HEAD`: you know every file in it and every line removed.

## Who decides

| You alone | The orchestrator, or the maintainer if they started you | Only the maintainer |
| --- | --- | --- |
| How it is built, names, tests, docs, commits, the pull request | Merging, on a green `ci-gate` after a reading · a second new issue · a bar that can't be reached · work outside your piece | Anything visible, at Low too · new default behaviour of the sample · downloads, new dependencies and their licences · deleting what isn't saved or merged · what comes next |

Never turn on auto-merge.

**A look** goes in only with the maintainer's yes on pictures, quoted in the pull request; with an orchestrator, that one asks. Show one sheet or one short film: before and after from the same place and light, High and Low, a real photograph beside it, the weak spots named. Look at it enlarged yourself first, and say what it does to brightness and to what moves, not only to what you meant to mend.

## How a piece of work goes

Size it first. A small change is done by one agent from start to end. A larger or risky one goes through **scout, plan, critic, build, review, proof**, each step with the model and effort it needs; the skill `slice` (`.claude/skills/slice/SKILL.md`) says which step when, and `.claude/agents/` holds the roles.

| Role | Model and effort | Does |
| --- | --- | --- |
| `scout`, `runner` | smallest (Haiku), low | Finds and reports facts with lines; runs a long command and reports its summary |
| `builder` | middle (Sonnet), medium | Builds a part that the plan has settled, mechanical edits, docs to a brief |
| `critic`, `reviewer` | strongest (Opus), high | Attacks a risky plan before it is built; attacks the finished change before anything is measured |
| You | the session's own | Plan, design judgement, integration, hard diagnosis, and what takes longer to explain than to do |

Pick the lower level when unsure, and rerun one level higher only if the result fails review. Heavy jobs (build, tests, bench, game) never run at the same time, unless the machine's own rules in `CLAUDE.local.md` say how.
