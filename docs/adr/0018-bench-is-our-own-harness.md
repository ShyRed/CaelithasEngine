# The Bench is our own small harness, not BenchmarkDotNet

`tools/CaelithasEngine.Bench` measures with its own small timing harness instead of BenchmarkDotNet. It runs each benchmark in a Release process, writes JSON, and for `--compare` it alternates whole runs of a baseline commit (built in a git worktree) and the working tree.

## Constraints

- Compare two commits of this repository, not two versions of a package or two runtimes ([editor-and-tools.md](../design/editor-and-tools.md#toolscaelithasenginebench)).
- Alternate baseline and candidate runs, so slow drift (thermal throttling, a background job) lands on both.
- Fixed seeds, Release only, JSON output, medians with noise floors, and bytes allocated per operation.
- An agent must be able to add a benchmark by writing one class, and to run the tool with one command and read one exit code.
- Licence: the tool and its dependencies must allow commercial use. The tool is never shipped in a package or a game.

## Options

| Option | Licence | Fits the constraints? |
| --- | --- | --- |
| [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet) | MIT | Partly. Its statistics, warm-up and allocation measurement are mature. But it generates and builds a separate project per benchmark and finds benchmarks by reflection, its baseline support compares jobs or runtimes inside one run (`Baseline = true`), and its result comparison tool compares two finished result folders, never alternating. Two commits of this repository would mean building the baseline anyway, then running one side fully before the other |
| Own harness | MIT, ours | Yes. The tool is a plain console app that references `Core` directly. Alternation is a loop over child processes |

## Why our own

- **Alternation is the deciding point.** The question that matters in this repository is "did this commit make `JobGraph` slower?" BenchmarkDotNet compares configurations it builds itself and runs one job after the other. Fitting a git worktree of another commit into it means writing the worktree, build and alternate-and-merge steps ourselves, around a tool that wants to own the build and the run order. Writing the loop directly is shorter.
- **The measurement we need is small.** Warm up for a fixed time, pick how many invokes make a 20 ms sample, take 30 samples, report the median, the noise and `GC.GetAllocatedBytesForCurrentThread` per operation. All of it fits one class (`Sampler`). The statistics are medians, so one stray sample cannot move them.
- **Each run is a fresh process**, as it is in BenchmarkDotNet, so the JIT, the heap and the scheduler start clean and a round's numbers don't depend on the round before.
- **Small to adopt.** A benchmark is one class with `Setup` and `Invoke`; the tool adds no build step and no generated projects. Slices that bring new engine areas add their benchmarks in one line of the catalog.

## Looser rules for a tool, and where we don't use them

[ADR 0009](0009-aot-and-trimming-first.md) governs what we ship. The Bench is a developer tool, not packed and not published, so reflection would be allowed in it. This decision does **not** rely on that: the harness uses no reflection, the benchmarks are listed in code, and the JSON is source-generated like everywhere else. BenchmarkDotNet would have been acceptable under the looser rule. We chose against it for the reasons above.

## Consequences

- We maintain the harness. What it lacks that BenchmarkDotNet has: hardware counters, disassembly, statistical tests and outlier modelling. The noise floor is a conservative stand-in (see [editor-and-tools.md](../design/editor-and-tools.md#toolscaelithasenginebench)). If a question needs more, run BenchmarkDotNet by hand in a scratch project. Nothing here stops that.
- The allocation count covers the measuring thread only. A benchmark whose work runs on other threads reports their time but not their allocations. Pin those with an allocation test in the owning package.
- `--compare <git-ref>` needs the baseline commit to contain the Bench. For older commits, compare against a saved JSON report. That comparison isn't alternated and says so.
- Revisit if the hand-written statistics prove too noisy to separate a 5% change on the CI machines, or if a benchmark needs hardware counters.
