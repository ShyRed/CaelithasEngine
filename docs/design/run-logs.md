# Run Logs and Crash Reports

Status: built · Packages: `CaelithasEngine.Core` (`CaelithasEngine.Core.Logging`), facts and steps from `CaelithasEngine.Rendering`

Every run of a game writes a log file, and a run that crashes gets a report that says where it went down. Why it works this way: [ADR 0033](../adr/0033-the-next-start-reports-what-a-crash-could-not.md), [research](../research/crash-reporting.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Default | On, in every app the host builds, Dedicated Servers included | A crash nobody prepared for is the one that matters |
| Privacy | The files stay on the computer. Nothing is sent | The player's data is theirs |
| Folder | `%LOCALAPPDATA%\<Game>\logs`; `$XDG_STATE_HOME/<game>/logs` (`~/.local/state`) on Linux | Logs belong to one machine, so not the roaming folder the settings use |
| Kept | The newest 10 runs, and the newest 5 with a Crash Report however many clean ones follow, 8 MiB of log each: **at most about 120 MiB** (`Runs`, `CrashedRuns`, `MaxBytes`) | Playing on must not delete the report of a crash |
| A crash we see | The report is written at once, on the thread that failed | Its stack and steps are still there |
| A crash we don't | The next start writes the report | No managed code runs at a fault in a driver |
| Which library | Read at the next start from Windows' own report of the crash, and only when it can be no other run's | Nothing of ours runs in the dying process, so nothing can make its end worse |
| Memory snapshot | The engine writes none. If Windows kept one, the report names it | It can hold anything the game had in memory, so it is the choice of whoever sets up the computer |
| A lost GPU | The GPU notes each pass it reaches and finishes, and its driver is asked what went wrong | The CPU only knows which pass it was recording, a Frame or two later |
| Hot paths | A step is a copy of a name into mapped memory: no allocation, no lock, no system call | Every Frame marks a few dozen |

## The files

Each file of a run starts with when the run began, in local time, and its process id, such as `2026-12-25_12-03-04_12345`. So the folder sorts by age, and two instances of a game never share a file.

| File | Holds |
| --- | --- |
| `….log` | The run's facts, then every line the console gets, at the same levels. Past a quarter of its bytes it goes on in `….2.log` and so on; the first part and the newest three stay |
| `….crash.txt` | The Crash Report: what happened, where, the run's facts, the last 16 KiB of log |
| `….run` | The run's record, 260 KiB, only while the run lasts or after it died. The next start deletes it |

Only files named like this are ever deleted.

**What they hold:** versions and commits, the operating system, CPU, memory, GPU and driver, the names of the command line's flags, what the engine and the game log, and exceptions with their stacks. **What they leave out:** the values of flags, since one may be a password; user and computer names; the home folder, which reads `~`. A game's own log lines are its own: it must not log secrets, and an exception's message can hold what the game put in it.

## For a game

Nothing to do. The folder takes the program's name. To choose:

```csharp
builder.RunLogFolder(RunLogOptions.DefaultFolder("Caelithas Kingdoms")); // or
builder.RunLog = new RunLogOptions { Runs = 20, MaxBytes = 32 << 20 };   // or
builder.RunLog = null;                                                   // no files

game.RunLog.SetFact("Graphics Quality", "High");    // shown in the log and a Crash Report
game.RunLog.Frame.Detail("streaming the forest");   // what a Frame System is at, in a Hot Path too
```

- **On the command line:** `--run-log <folder>` and `--no-run-log` win over the game's choice, for servers and for Scripted Runs that should not use up the player's ten. On Windows a rooted folder without its drive fails `Build()`, as a Scripted Run's output path does (`ScriptedRun.OutputPath`).
- **Tests and tools:** the MSBuild item `<RuntimeHostConfigurationOption Include="CaelithasEngine.RunLog" Value="false" />` turns the default off for a program. This repository's tests and tools set it, and a game's tests should.
- **No folder**, a full disk or no rights: one warning, and the game runs without files. If only the old runs' files can't be deleted, it warns and logs all the same.

## How it works

- **Log lines** come through a provider of the app's logger factory (`RunLogProvider`). The logging thread formats the line into the record's ring, 256 KiB of a memory-mapped file, under a short lock. A thread of its own, `Run Log`, copies the ring to the log file with unbuffered writes. No other thread touches the disk. `RunLog.FlushToDisk()` waits until the disk has every line, for work that may take the computer down ([careful submits](device-and-swapchain.md#when-the-gpu-hangs)). When the thread falls 256 KiB behind, lines are dropped and counted in the log.
- **Why mapped memory:** the pages belong to the operating system, so lines not yet in the file survive the process. The next start appends them.
- **Steps** (`RunStep`): the host's (`starting`, `running`, `disposing` and which Feature or service), the Frame's and the Tick's: number, system, detail. The client and the Authority enter each system. Rendering adds the pass it records and the driver call it makes (`vkQueueSubmit2`), which is what a crash inside a driver leaves to read.
- **Facts** live in the record too. Rendering adds the GPU, its driver and, when the device is lost, the call that saw it, how far the GPU got and what its driver says. `Core` knows only names and values, so it stays headless.
- **A crash the engine sees:** an exception out of a Frame, a Tick or `Build()`, or one that no thread catches (`AppDomain.UnhandledException`). The first one writes the report, whatever else fails after it. Exceptions of forgotten tasks are logged as errors; they end nothing.
- **How a run ended:** its record says running, reported or ended. `EngineApp.Dispose()` deletes it; `Environment.Exit`, Ctrl+C, SIGTERM and a closed console mark it ended. A next start takes over each record it can lock, and warns once for each that is not marked ended. Of two starts at the same moment, the lock lets one take it over; the other leaves it alone. The warning says "did not end normally", never "crashed", since a debugger's stop looks the same.
- **The library that faulted** (`SystemCrashes`): when a start finds a run that ended without a word, a thread of its own asks Windows for its crash reports (`WerStoreOpen`, Windows 10 1703 and later, no rights needed) and adds the module, its version, the code and the offset to the Crash Report, which is written by then. It gives up after 5 s. 193 reports took 0.4 s.
  - **Whose crash it was:** Windows' reports hold no process id. So the program's file name and link time stamp must be the run's, which its record keeps, and the crash must be later than the run's last log line. If two crashes fit, if it could be another dead run's, or if another run has reported a crash since, the report says nothing: a wrong name is worse than none.
  - **When Windows knows nothing:** its reports can be switched off for the computer, or for one process by what started it, which the run's facts then say. The Crash Report stays as it was.
  - **Under JIT** Windows names `coreclr.dll` for a fault in a call from C#, as the runtime ends the process itself. The report says so. NativeAOT games get the library.
- **What a lost GPU was at** (`GpuMarks`): around each pass and each Frame's uploads, the GPU writes two numbers into memory the CPU can read, one when it reaches the pass's commands and one when it and all before it are done. The Crash Report then says `Frame 812: finished shadows, was in views. Frame 813: not begun`. Passes overlap, so it may name several.
  - **Cost:** 40 marks a Frame. No barrier goes with one, and nothing is read while the game runs. Timed between small buffer fills on the RTX 5090, a mark took about 1.1 µs of GPU time, so some 0.04 ms a Frame; on an AMD integrated GPU (RDNA 2) it did not show. Recording them takes about 2 µs. Marks between the parts of the Views pass, 36 more, were tried and dropped for that price (#440). `RenderingOptions.TraceDeviceLoss` or `--no-loss-trace` turns it off, for a driver that misbehaves with it.
  - **The driver's word** (`GpuFault`, `VK_EXT_device_fault`): a description, addresses and the vendor's codes, each text cut to 160 characters, without paths or the user's and the computer's names. The vendor's binary dump is not asked for, as only the vendor can tell what is in it. The driver is asked last, when everything else is written, and only about a real loss: a GPU that merely stopped answering has its marks read alone.
  - **Where:** NVIDIA's and AMD's drivers have both extensions; on AMD the marks also go past the GPU's caches (`VK_AMD_device_coherent_memory`, for this one buffer). Lavapipe has neither, so its reports say what they did before.
- **Who may read the record's memory:** its writer thread, any thread under the log's lock, and a crash or a signal that holds it (`TryHold`), since those read it for longer than a lock should last. `Close()` lets no new one in and waits up to 2 s for those that hold it, then as long for the writer, which runs at normal priority from then on. Whoever is done with the record last takes it away, so one stuck on the disk keeps the memory mapped only while it reads it (#673). Reading memory that is gone would end a clean stop as a crash.

## What a Crash Report can't say

- For a fault in native code: its stack. On Linux also which library, see below. Where a fault showed need not be its cause.
- Whether a run that ended without a word crashed, was ended by someone, or lost its power.
- For certain, what a lost GPU was at: Vulkan promises nothing about memory after a loss, so the marks may be missing or old. If the driver ends the whole process at the loss, nothing reads them. Without the extensions, the only pass named is the one the CPU was recording.
- For a crash after SIGTERM that no managed code sees: anything, as the run counts as ended.
- Line numbers, in a NativeAOT game without its symbols: the stack has method names only.

## A memory snapshot, for developers

A debugger can read the stacks of a native crash from a snapshot. The engine never makes one or turns one on; the system can, from outside the dying process:

- **Windows:** an administrator adds the key `HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\<Game>.exe` ([Microsoft](https://learn.microsoft.com/en-us/windows/win32/wer/collecting-user-mode-dumps)). Snapshots then go to `%LOCALAPPDATA%\CrashDumps`, and the Crash Report of the next start names the run's own. A small one of a game is some 50 MB. **Windows keeps 10 in that folder for all programs together and deletes the oldest,** so set `DumpFolder` and `DumpCount` for a game crashed often on purpose; the report finds snapshots in the default folder only.
- **Linux** with systemd-coredump: `coredumpctl info <process id>` shows the signal and the stack, with each library. The process id is the last number in the run's file names. Reading that into the report is a follow-up (#448).

## Tests

`RunLogTests` (Core) covers a clean run, each kind of crash, a run that died, a log closed while a crash is being written, what Windows noted and whose it was, retention and an unusable folder, on real temporary folders. A dead process is a copy of a live run's files, and Windows' reports are made up. Real native crashes are tried by hand, on Windows; on Linux none have been. `ClientTests` pins that Frames with a Run Log allocate nothing, `PresentTests` the GPU's facts and a lost device, with a made-up answer from the driver. `GpuTrailTests` covers what marks mean. `GpuMarksTests` (`LocalGpu`) holds the second half of a pass back on a real GPU, which sits idle meanwhile, and reads that it is in that pass. No test loses a real device, so what a driver answers then is untried.

## Open questions

- Should a game offer the player a Screen after a crash, with a button that opens the folder?
