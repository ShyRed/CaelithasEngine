# Run logs, crash reports, memory snapshots and lost GPUs

Date: 2026-12-25. Legend: [V] = read in its source this session; [T] = tried here, on Windows 11 with .NET 11.0.1, JIT and NativeAOT; [M] = not verified.

What a game can still say when it crashes, for [run-logs.md](../design/run-logs.md) and [ADR 0033](../adr/0033-the-next-start-reports-what-a-crash-could-not.md). Runtime sources are read at tag `v11.0.0`.

## 1. What still runs when a .NET 11 process dies

| Death | JIT | NativeAOT | `UnhandledException` | `ProcessExit` |
| --- | --- | --- | --- | --- |
| Exception nothing catches, any thread | Prints it, then ends | The same | Yes, on the thread that failed | No [T] |
| Access violation inside native code | Prints `0xC0000005` and the managed stack | **Prints nothing** | No | No [T] |
| `Environment.FailFast`, stack overflow | Prints | Prints | No | No [T] |
| `Environment.Exit` | | | No | Yes [T] |
| Killed from outside | | | No | No [T] |

- On the JIT, `finally` blocks of the main thread still ran **after** the event; on NativeAOT they did not [T]. So an app may be disposed after its crash was reported, or not at all, and code must cope with both.
- `ExceptionHandling.SetFatalErrorHandler`, which would run at every fatal error, is **not in .NET 11**. It is approved for .NET 12 and its change is still open [V] https://github.com/dotnet/runtime/issues/101560 , https://github.com/dotnet/runtime/pull/136953 .
- Since .NET 10 the runtime no longer handles SIGTERM or a closed console, so `ProcessExit` does not run for them unless the app registers a `PosixSignalRegistration` [V] https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/sigterm-signal-handler . Without that, closing a server's console would look like a crash.
- `UnobservedTaskException` comes from a finalizer, late or never, and does not end the process [V] https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.taskscheduler.unobservedtaskexception?view=net-11.0 .

**What cannot work under NativeAOT:** no managed code runs at a native fault, no trace is printed for one, and `createdump` is neither published with the app nor used at all on Windows.

## 2. What survives the process

- Bytes handed to the operating system by a write stay there when the process dies; only the computer stopping can lose them [V] https://learn.microsoft.com/en-us/windows/win32/fileio/file-caching , https://man7.org/linux/man-pages/man2/write.2.html (the conclusion is ours). `FileStream`'s own 4 KiB buffer does not survive.
- Pages of a memory-mapped file belong to the operating system too. A byte written there was in the file after each death in section 1, with no system call at the write [T].
- A store into a hole of a sparse mapped file on a full disk raises SIGBUS on Linux, so the file must be written in full once [V] https://man7.org/linux/man-pages/man2/mmap.2.html .
- `FileShare` is a lock: on Windows by the system, on Linux by an advisory `flock` [V] https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/Microsoft/Win32/SafeHandles/SafeFileHandle.Unix.cs . The system drops it with the process [T, Windows].

## 3. What other engines do

| Engine | Log files | An unclean end |
| --- | --- | --- |
| Unreal | `Saved/Logs`, about 10 files, 5 days; a second instance writes `name_2` [V, needs Epic's source access] https://github.com/EpicGames/UnrealEngine/blob/release/Engine/Config/BaseEngine.ini | A separate CrashReportClient [V] https://dev.epicgames.com/documentation/unreal-engine/crash-reporting-in-unreal-engine |
| Unity | `Player.log` in LocalLow [V] https://docs.unity.com/en-us/engine/current/manual/get-started/project-configuration/log-files ; the previous run in `Player-prev.log` [M] | [M] |
| Godot | `user://logs/godot.log`, 5 files; release builds flush at exit or a crash only [V] https://docs.godotengine.org/en/stable/tutorials/scripting/logging.html | The docs suggest searching the last log for crash text [V] |
| Bevy | None by default [V] https://github.com/bevyengine/bevy/blob/main/crates/bevy_log/src/lib.rs | None |
| Sentry (native) | | One run folder and one lock file per process; a lock the next start can take means that run is dead [V] https://github.com/getsentry/sentry-native/blob/master/src/sentry_database.c |

Sentry's lock per run is the one that copes with two instances at once, so we use that idea.

Folders: logs are per machine, so `%LOCALAPPDATA%`, not the roaming `%APPDATA%` [V] https://learn.microsoft.com/en-us/windows/win32/shell/knownfolderid . The XDG specification puts logs under `$XDG_STATE_HOME`, `~/.local/state` by default [V] https://specifications.freedesktop.org/basedir/latest/ . .NET has no name for that folder.

## 4. BRUTAL's monitor

[editor-and-tools.md](../design/editor-and-tools.md) planned crash dumps with `Brutal.Monitor`. The package is `Ahwoo.BRUTAL.Monitor.Host` 2026.10.3 (BRUTAL License); the engine did not reference it. Read at BRUTAL's commit 4ac91e10 [V] https://github.com/ahwootech/BRUTAL :

- It has a background log writer, a ring of the last lines in a mapped file, and a helper process that writes dumps.
- The helper dumps **on request**, and the request comes from the `UnhandledException` event. So it writes no dump at a fault in a driver, the case we lack most. The helper's source is not in that repository, so whether it does more is [M].
- It adds a 2.6 MB program per platform to every app that gets `Core`, reads the system clock itself, and writes no header, run state or step.

## 5. Native faults: the module, and memory snapshots

**What Windows keeps by itself** (tried with a small program that crashes on purpose, about ten times):

- Windows Error Reporting files a report of each native crash, which any user's program can read later: `WerStoreOpen`, `WerStoreQueryReportMetadataV2`, from Windows 10 1703 [V] https://learn.microsoft.com/en-us/windows/win32/api/werapi/nf-werapi-werstoreopen , https://learn.microsoft.com/en-us/windows/win32/api/werapi/ns-werapi-wer_report_metadata_v2 . It holds the program, its link time stamp, the module, the code and the offset, but no process id [T].
- NativeAOT: the right module, for a fault in a call from C# and on a thread of a native library [T]. JIT: right on a native thread, `coreclr.dll` for a call from C# [T].
- A process started with `SEM_NOGPFAULTERRORBOX` in its error mode gets no report, and it inherits that mode [V, T] https://learn.microsoft.com/en-us/windows/win32/api/errhandlingapi/nf-errhandlingapi-seterrormode . Git Bash starts programs so. Other launchers are [M].
- `WerRegisterAppLocalDump` is for packaged apps [V] https://learn.microsoft.com/en-us/windows/win32/api/werapi/nf-werapi-werregisterapplocaldump ; in an ordinary one it returned success and no file was found [T].
- The event log has the process id as well, but one computer's log could not be read [T], so we do not rely on it.
- `LocalDumps` keeps 10 snapshots in one folder for all programs and deletes the oldest, so crashing on purpose can cost someone theirs [V, T].

**A handler of our own**, which we do without:

- Microsoft advises calling `MiniDumpWriteDump` from another process if at all possible, since the dying one may hold the loader's lock [V] https://learn.microsoft.com/en-us/windows/win32/api/minidumpapiset/nf-minidumpapiset-minidumpwritedump . Crashpad is built that way (Apache-2.0) [V] https://chromium.googlesource.com/crashpad/crashpad/+/HEAD/doc/overview_design.md .
- On the JIT a native fault ends in `RaiseFailFastException`, which skips an in-process filter. NativeAOT on Windows lets it pass on to the system's unhandled filter, and there a filter does see it, but not on the JIT for a call from C# [V, T] https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/nativeaot/Runtime/EHHelpers.cpp . Shipped games are NativeAOT.
- On Linux only async-signal-safe calls are allowed in a handler, which rules managed code out [V] https://man7.org/linux/man-pages/man7/signal-safety.7.html .
- `DOTNET_DbgEnableMiniDump` is read from the environment as the process starts, so a game cannot turn it on for itself; for NativeAOT it works on Linux only and writes full dumps, of gigabytes for a game [V] https://learn.microsoft.com/en-us/dotnet/core/diagnostics/collect-dumps-crash .
- Windows' own `LocalDumps` needs an administrator [V] https://learn.microsoft.com/en-us/windows/win32/wer/collecting-user-mode-dumps .
- Even a small dump holds every thread's stack and the modules' paths, so it can hold personal data [V] https://learn.microsoft.com/en-us/windows/win32/api/minidumpapiset/ne-minidumpapiset-minidump_type .

## 6. A lost GPU

| | NVIDIA | AMD, Windows | AMD, RADV | lavapipe |
| --- | --- | --- | --- | --- |
| `VK_EXT_device_fault` | Yes | Yes | Yes | No |
| `VK_KHR_device_fault` (March 2026, replaces it) | Since spring 2026 | Not seen | Yes | No |
| `VK_AMD_buffer_marker` | Yes, since 2022 | Yes | Yes | No |
| `VK_NV_device_diagnostic_checkpoints` | Yes | No | No | No |

User reports at https://vulkan.gpuinfo.org , so "not seen" is no proof [V]. BRUTAL's bindings have all four.

- Device fault gives fault addresses and vendor codes after a loss, never a pass's name [V] https://docs.vulkan.org/features/latest/features/proposals/VK_EXT_device_fault.html .
- Buffer markers name the pass on all three GPU vendors' main drivers. Passes overlap, so both ends of each pass need one: the passes begun but not finished are the suspects (our inference) [V] https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/copies.adoc .
- After a loss mapped memory may still be read, but the specification calls its contents poison, values without a defined meaning, so every marker is a best effort [V] https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/devsandqueues.adoc .
- NVIDIA's Aftermath may ship inside a game but not be sublicensed, which makes it doubtful in an engine package [V] https://docs.nvidia.com/nsight-aftermath/CopyrightAndLicenses/index.html . AMD's Radeon GPU Detective is a tool a developer runs, not a library [V] https://gpuopen.com/manuals/rgd_manual/ .
- Others keep markers to development builds: Godot's are, while its device-fault print is in every build [V] https://github.com/godotengine/godot/blob/master/drivers/vulkan/rendering_device_driver_vulkan.cpp . One project measured its markers: 0.02 ms a Frame on an RX 9070 XT [V] https://github.com/Gabriel-Barney/Empire-at-war-Vulkan/pull/2113 .
- The first synchronization scope of a marker is the work before it, its second is the marker alone: nothing after it waits. The specification warns that very many may slow the GPU, as only a limited number can be in flight [V] https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/copies.adoc .
- AMD's caches may hold a marker back when the GPU stops, so vkd3d-proton puts them in `VK_AMD_device_coherent_memory`'s uncached memory where it is offered [V] https://github.com/HansKristian-Work/vkd3d-proton/blob/master/libs/vkd3d/breadcrumbs.c .
- `vkGetDeviceFaultInfoEXT` may be called only on a lost device. `VK_KHR_device_fault` may be asked at any time, but returns each report once, and AMD's Windows driver 26.12.1 does not offer it [V] https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/debugging.adoc .

## Recommendation

1. Our own small Run Log in `Core`, written by a thread of its own, with the newest lines and the current step in mapped memory.
2. A report at once where managed code still runs, and by the next start where it does not.
3. Then, separately, the module of a native fault from Windows' own report, with no handler and no snapshot of ours, and buffer markers with device fault for a lost GPU.
