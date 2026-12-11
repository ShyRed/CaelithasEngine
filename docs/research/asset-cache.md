# Asset Cache files and shipped Assets research (M1 slice 3)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Goes deeper than [shader-cache.md](shader-cache.md) section 5. Design: `docs/design/assets.md`.

## 1. Atomic replace with File.Move

**Findings**
- Windows: `File.Move(src, dst, overwrite)` calls `Interop.Kernel32.MoveFile`, which calls `MoveFileExW` with `MOVEFILE_COPY_ALLOWED` always set and `MOVEFILE_REPLACE_EXISTING` added when `overwrite` is true. No `FILE_RENAME_INFO`, no POSIX-semantics rename in this path; failures throw `Win32Marshal.GetExceptionForLastWin32Error()`. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/IO/FileSystem.Windows.cs (`MoveFile`, about lines 231-237) and https://github.com/dotnet/runtime/blob/main/src/libraries/Common/src/Interop/Windows/Kernel32/Interop.MoveFileEx.cs
- `MOVEFILE_REPLACE_EXISTING` replaces the destination's contents; an existing directory is an error. Across volumes `COPY_ALLOWED` simulates the move by copy plus delete. The page makes no atomicity promise, and `MOVEFILE_WRITE_THROUGH` is not set by .NET. [V] https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-movefileexw
- Unix: with `overwrite: true`, one `Interop.Sys.Rename` (rename(2)); on `EXDEV` it falls back to `CopyFile` plus `DeleteFile`, any other errno throws. With `overwrite: false` it uses `rename` only if the destination is absent, else `LinkOrCopyFile` (link, copy on `EXDEV`/`EACCES`/`EPERM`/...) then `DeleteFile`. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/IO/FileSystem.Unix.cs (`MoveFile`, about lines 185-236)
- rename(2): an existing `newpath` is "atomically replaced", so no point exists where another process finds it missing; `EXDEV` when the paths are on different mounts. [V] https://man7.org/linux/man-pages/man2/rename.2.html
- Reader sharing: `File.ReadAllBytes` opens `FileMode.Open`, `FileAccess.Read`, `FileShare.Read` (plus `SequentialScan` on Windows). `FileStream` constructors without a `FileShare` default to `FileShare.Read`. Neither includes `FileShare.Delete`. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/IO/File.cs (`ReadAllBytes`, about lines 300-310); https://learn.microsoft.com/en-us/dotnet/api/system.io.filestream.-ctor
- So on Windows a reader that holds the file open without `FileShare.Delete` makes the replace fail (sharing violation or access denied, surfacing as `IOException` or `UnauthorizedAccessException`). [M] mapping of exact Win32 code. Docs: `File.Move` overwrite throws `UnauthorizedAccessException` when exclusive access cannot be had. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.file.move

**Recommendation**
- Writer: temp file in the same directory, flush, close, `File.Move(overwrite: true)`. Same directory means same volume, so no copy fallback.
- Readers open with `FileShare.ReadWrite | FileShare.Delete` (or read to a `byte[]` and close at once). This is what lets a Windows replace succeed under a concurrent reader.
- Retry the move a few times with short backoff on `IOException` and `UnauthorizedAccessException`, then treat as "no cache" and carry on (matches shader-cache.md section 5).

**Gotchas**: Unix flock is advisory (`FileShare.None` is `LOCK_EX`, else `LOCK_SH`, only `EWOULDBLOCK` throws), so a rename never blocks on readers; NTFS atomicity of replace and journaling of the rename are [M]. `File.Move` with `overwrite: false` on Unix is link plus unlink, not rename; do not use it for replace. Never hold a memory map of a cache file across a replace (Windows).

## 2. Flush and durability

**Findings**
- `FileStream.Flush(true)` reaches `FileStreamHelpers.FlushToDisk` only when `CanWrite`; on Windows that is `FlushFileBuffers` (ignoring `ERROR_ACCESS_DENIED` for read-only handles), on Unix `fsync` (ignoring `EROFS`, `EINVAL`, `ENOTSUP`). [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/IO/Strategies/OSFileStreamStrategy.cs ; .../FileStreamHelpers.Windows.cs ; .../FileStreamHelpers.Unix.cs
- ext4 `auto_da_alloc` (default on) detects replace-via-rename (`open foo.new`, write, close, `rename foo.new foo`) and replace-via-truncate, and forces the new file's data blocks out before the rename commits, giving about ext3 `data=ordered` guarantees. The doc does not mention directory fsync. [V] https://www.kernel.org/doc/html/latest/admin-guide/ext4.html
- `fsync` on a file does not necessarily persist its directory entry; an explicit `fsync` on the directory descriptor is needed. [V] https://man7.org/linux/man-pages/man2/fsync.2.html

**Recommendation**
- A cache is disposable and every read validates a content hash, so durability is not required, only "never a torn file read as good". Call `Flush(true)` before the move (cheap, avoids the zero-length-file case on non-ext4 and `noauto_da_alloc`), skip directory fsync, skip `WRITE_THROUGH`. A crash can cost an entry; the hash check turns that into a miss.


## 3. Access times and LRU

**Findings**
- NTFS: `NtfsDisableLastAccessUpdate` is a bitfield since Windows 10 1803: `0x1` disabled, `0x2` system managed, `0x80000000` initialised. System managed on clients enables updates only when the boot volume is at or below a size threshold (Windows 10 before 2004: 128 GB); on servers, or when no condition holds, updates are off. Upgrades from a disabled setting become system managed. [V] https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior and https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-fsa/4e3695bd-7574-4f24-a223-b4679c065b63 (thresholds via a search summary: [M])
- Linux: `relatime` is the default since 2.6.30: atime updates only if the old atime is not after mtime or ctime, or is more than one day old. `noatime` and `lazytime` also exist. [V] https://man7.org/linux/man-pages/man8/mount.8.html

**Recommendation**
- Do not rely on atime. A cache that wants LRU or "recently used" eviction must record use itself: `File.SetLastWriteTimeUtc` on a hit (throttled, for example at most once per entry per hour or per run), and evict by write time. Failure to touch is ignored.
- Alternative for M1: evict by size cap with oldest write time first, and do no touching.


## 4. Where the cache lives

**Findings**
- .NET `LocalApplicationData` is "application-specific data used by the current, non-roaming user"; on Windows it is `%LOCALAPPDATA%`. [V] https://learn.microsoft.com/en-us/dotnet/api/system.environment.specialfolder
- On Unix .NET maps `LocalApplicationData` to `$XDG_DATA_HOME` if set, absolute and non-empty, else `~/.local/share`; `ApplicationData` to the config dir. `XDG_CACHE_HOME` is not read anywhere, and `InternetCache` is only handled on macOS. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/Environment.GetFolderPathCore.Unix.cs
- XDG: `$XDG_CACHE_HOME` holds "user-specific non-essential data files"; unset or empty means `$HOME/.cache`; relative paths must be ignored; create a missing directory with mode `0700`. [V] https://specifications.freedesktop.org/basedir/latest/

**Recommendation**
- Windows: `%LOCALAPPDATA%\<Company>\<Game>\Cache` via `Environment.GetFolderPath(LocalApplicationData)`.
- Linux: `$XDG_CACHE_HOME/<game>` if absolute, else `$HOME/.cache/<game>`, resolved by our own code from `Environment.GetEnvironmentVariable`; never `LocalApplicationData` (that is the data dir and tools may back it up).


## 5. Shipping engine Assets (font, logo)

**Findings**
- `contentFiles` (PackageReference, NuGet 4.0+): files under `contentFiles/{codeLanguage}/{TxM}/...`; nuspec `<contentFiles><files include=... buildAction=... copyToOutput=... flatten=.../></contentFiles>`. `copyToOutput` defaults to false and copies to "the build (or publish) output folder"; `buildAction` accepts `EmbeddedResource`, `None`, `Content`. [V] https://learn.microsoft.com/en-us/nuget/reference/nuspec
- `PrivateAssets` default is `contentfiles;analyzers;build`: contentFiles do not flow to a project that references the consuming project; `build` is also private by default, but `buildTransitive` is the folder meant to flow to every consumer. [V] https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files and https://learn.microsoft.com/en-us/nuget/concepts/msbuild-props-and-targets
- Native AOT limits: no dynamic loading, no `Reflection.Emit`; trimming required; single file implied. The single-file guide says to find loose files with `AppContext.BaseDirectory` (not `Assembly.Location`, which is empty) and "to avoid shipping loose files entirely, consider using embedded resources". Copied content lands next to the executable. [V] https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ and https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview
- Embedded resources under Native AOT: the old CoreRT code, carried into the runtime, builds `new UnmanagedMemoryStream(pBlob + resourceInfo.Index, resourceInfo.Length)` over the resource-data blob read from the executable image, so there is no managed copy. [V] https://github.com/dotnet/runtime/blob/main/src/coreclr/nativeaot/System.Private.Reflection.Execution/src/Internal/Reflection/Execution/ExecutionEnvironmentImplementation.ManifestResources.cs (reads the image; "no copy" is inference). CoreCLR's `ManifestResourceStream` also derives from `UnmanagedMemoryStream`. [V] https://github.com/dotnet/runtime/blob/main/src/coreclr/System.Private.CoreLib/src/System/Reflection/RuntimeAssembly.cs
- ILC keeps manifest resources in the executable, and removes them only through explicit resource-removal substitutions; the macios PRs hit 36 MB of unwanted embedded resources. [V, secondary] https://github.com/dotnet/runtime/pull/80896 and https://github.com/dotnet/macios/pull/26985 . The trimming docs list no switch that strips manifest resources; `UseSystemResourceKeys` only strips `System.*` exception text. [V] https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/trimming-options . Whether the ILC dependency analysis drops a resource nobody references by name: [M], test it.

**Recommendation**
- Embed the default font and logo in `CaelithasEngine.*` as `<EmbeddedResource LogicalName="assets/...">` and read them with `typeof(X).Assembly.GetManifestResourceStream(name)`. They travel with the DLL through build, publish, single file and Native AOT, need no consumer MSBuild and never go missing. The lookup is by string, not reflection over types, so it is trim and AOT safe.
- Read them through one source, and test that every embedded name resolves.
- Do not use `contentFiles` or `buildTransitive` copying for these: it needs a consumer path convention, behaves differently across `build`, `publish`, single file and AOT, and can silently leave the game without a font. Keep `buildTransitive` for large, optional or replaceable Assets (and games' own content), where the consumer may override the file.


## Consequences for M1 slice 3

What the slice built from this, in `AssetCache` and `EmbeddedAssetSource`:
- Writes: `<entry>.<pid>.<random>.tmp` in the entry's folder, `FlushToDisk`, close, `File.Move(overwrite: true)`. No retry loop: content entries are immutable, so when a reader blocks the replace on Windows, the copy already there is kept.
- Reads: `FileShare.Read | FileShare.Delete` (no writer ever opens an entry for writing), header and content hash checked, bad entries deleted.
- LRU by write time, stamped on a run's first write or read of an entry; entries a run used are never evicted in it.
- Cache folder resolved by our own code; XDG folder created with mode 0700.
- Engine Assets: embedded resources named `assets/<Asset name>` ([ADR 0019](../adr/0019-engine-assets-are-embedded-resources.md)).

**Still open**
- Exact Win32 error when a replace hits an open entry (the concurrent-writer test passes either way).
- Does ILC keep an embedded resource no code names by a literal? Could not check locally (no C++ linker for NativeAOT); the first embedded engine Asset checks it in the nightly AOT publish.
- fsync cost on CI filesystems (tmpfs, overlayfs).
