using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Brutal;
using Brutal.SlangApi;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Shaders;

// The files Slang looked for besides the module, sorted by name: those it read, with their content, and those no source
// had, such as its probe for a precompiled ".slang-module". A file that later appears could change the output.
internal sealed record ShaderFiles(ImmutableArray<(AssetName Name, byte[] Content)> Read, ImmutableArray<AssetName> Missing)
{
    public static readonly ShaderFiles None = new([], []);
}

// What one compile produced, and the files Slang looked for.
internal sealed record SlangOutput(byte[] Spirv, ShaderLayout Layout, string Diagnostics, ShaderFiles Files)
{
    public bool Succeeded => Spirv.Length > 0;
}

// One compile worker's Slang global session (docs/research/shader-cache.md). Slang is not thread safe and a global
// session holds about 150 MiB, so each worker thread creates its own on its first miss and releases it on the same
// thread when the batch is done. BRUTAL's proxies are never released by the GC: every object is released here, children
// before parents, and the global session last (Slang issue 6344, still open as 6480 in 2026.7).
internal sealed unsafe class SlangWorker : IDisposable
{
    private const string Profile = "spirv_1_6";

    // SLANG_FP_DENORM_MODE_PRESERVE in slang.h's SlangFpDenormalMode (ANY = 0, PRESERVE = 1, FTZ = 2).
    private const int PreserveDenormals = 1;

    private static readonly Lock BindLock = new();
    private static bool s_bound;

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private IGlobalSession? _global;

    public bool StartedSlang { get; private set; }

    public SlangOutput Compile(ShaderRequest request, byte[] root, ShaderSources sources)
    {
        if (_global is null)
        {
            BindLibrary();
            _global = Slang.CreateGlobalSession(Constants.ApiVersion);
            StartedSlang = true;
        }

        var diagnostics = new StringBuilder();
        var fileSystem = new ShaderFileSystem(sources);
        var fileSystemPointer = Slang.GetComInstance<ISlangFileSystem>(fileSystem);
        var created = new Stack<object>();
        try
        {
            var session = CreateSession(_global, request, fileSystemPointer);
            created.Push(session);
            var path = request.Module.Value;
            var module = session.LoadModuleFromSource(Path.GetFileNameWithoutExtension(path), path, new ManagedBlob(root), out var loadDiagnostics);
            Collect(loadDiagnostics, diagnostics);
            if (module is null)
            {
                return Failed(diagnostics, $"Slang could not load {path}.");
            }

            created.Push(module);
            var links = request.Links.Length;
            var components = new IComponentType[request.EntryPoints.Length + links + 1];
            components[0] = module;

            // Linked modules come through the file system, so the cache key records their content as it does an include.
            // Slang knows a module by its file's stem, which an import names, so two with one stem in different folders
            // would be one module to it.
            for (var i = 0; i < links; i++)
            {
                var link = request.Links[i];
                var stem = Path.GetFileNameWithoutExtension(link.Value);
                for (var j = -1; j < i; j++)
                {
                    var other = j < 0 ? path : request.Links[j].Value;
                    if (string.Equals(stem, Path.GetFileNameWithoutExtension(other), StringComparison.Ordinal))
                    {
                        return Failed(diagnostics, $"The linked module {link} has the stem of {other}, and Slang names modules by stem: rename one.");
                    }
                }

                if (!fileSystem.TryRead(link, out var source))
                {
                    return Failed(diagnostics, $"No Asset source has the linked module {link}.");
                }

                var linkModule = session.LoadModuleFromSource(stem, link.Value, new ManagedBlob(source), out var loadLinkDiagnostics);
                Collect(loadLinkDiagnostics, diagnostics);
                if (linkModule is null)
                {
                    return Failed(diagnostics, $"Slang could not load the linked module {link}.");
                }

                created.Push(linkModule);
                components[i + 1] = linkModule;
            }

            for (var i = 0; i < request.EntryPoints.Length; i++)
            {
                if (!TryFindEntryPoint(module, request.EntryPoints[i], out var entryPoint))
                {
                    Keep(entryPoint, created);
                    return Failed(
                        diagnostics,
                        $"{path} has no entry point '{request.EntryPoints[i]}'. Mark it with [shader(\"vertex\")] or another stage.");
                }

                created.Push(entryPoint);
                components[links + i + 1] = entryPoint;
            }

            var composite = session.CreateCompositeComponentType(components, out var compositeDiagnostics);
            Collect(compositeDiagnostics, diagnostics);
            if (composite is null)
            {
                return Failed(diagnostics, "Slang could not combine the entry points.");
            }

            created.Push(composite);
            // An output Slang sets is released even when the call failed.
            var linkResult = composite.TryLink(out var linked, out var linkDiagnostics);
            Collect(linkDiagnostics, diagnostics);
            Keep(linked, created);
            if (linkResult.IsFailure || linked is null)
            {
                return Failed(diagnostics, "Slang could not link the program.");
            }

            var codeResult = linked.TryGetTargetCode(0, out var code, out var codeDiagnostics);
            Collect(codeDiagnostics, diagnostics);
            Keep(code, created);
            if (codeResult.IsFailure || code is null)
            {
                return Failed(diagnostics, "Slang could not generate SPIR-V.");
            }

            // The blob's memory dies with the blob, so copy it out before the release below.
            var spirv = code.AsSpan().ToArray();
            // Precise floats also hold the vertex position invariant, so pipelines that place a vertex by the same
            // expressions agree to the bit, as the Views pass's depth EQUAL shading needs (SpirvInvariance).
            if (request.Floats != ShaderFloats.Default)
            {
                spirv = SpirvInvariance.Decorate(SpirvFloats.Decorate(spirv));
            }

            var programLayout = linked.GetLayout(0, out var layoutDiagnostics);
            Collect(layoutDiagnostics, diagnostics);
            if (programLayout.IsNull())
            {
                return Failed(diagnostics, "Slang gave no layout for the program.");
            }

            if (!SlangLayoutReader.TryRead(programLayout, request, out var layout, out var problem))
            {
                return Failed(diagnostics, problem);
            }

            return new SlangOutput(spirv, layout, diagnostics.ToString().Trim(), fileSystem.Files(request.Module));
        }
        finally
        {
            // Children before parents: code, linked program, composite, entry points, linked modules, module, session.
            while (created.Count > 0)
            {
                Slang.Release(created.Pop());
            }

            Marshal.Release(fileSystemPointer);
        }
    }

    public void Dispose()
    {
        if (_global is null)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId != _thread)
        {
            throw new InvalidOperationException("A Slang global session must be released on the thread that created it.");
        }

        Slang.Release(_global);
        _global = null;
    }

    // The process's first call into Slang's library, on one thread while the other workers wait. NativeAOT binds a library
    // on its first call, and when threads race there, each loser frees the handle it got (InteropHelpers.FixupModuleCell).
    // BRUTAL's resolver hands every thread one shared handle, so a loser unloaded Slang under the winner: no later call
    // found its entry point, or the process crashed inside it (#317). A bound library is never freed.
    private static void BindLibrary()
    {
        lock (BindLock)
        {
            if (!s_bound)
            {
                _ = Slang.PInvoke.spGetBuildTagString();
                s_bound = true;
            }
        }
    }

    private static ISession CreateSession(IGlobalSession global, ShaderRequest request, nint fileSystem)
    {
        var strings = new List<nint>();
        try
        {
            // Precise floats: Slang's -fp-mode precise, and NoContraction on every float operation added after the compile,
            // since the Slang we pin emits none (SpirvFloats). Denormals kept only when asked, as only some devices offer
            // DenormPreserve.
            var options = stackalloc CompilerOptionEntry[2];
            options[0] = new CompilerOptionEntry
            {
                Name = CompilerOptionName.FloatingPointMode,
                Value = new CompilerOptionValue { Kind = CompilerOptionValueKind.Int, IntValue0 = (int)FloatingPointMode.Precise },
            };
            options[1] = new CompilerOptionEntry
            {
                Name = CompilerOptionName.DenormalModeFp32,
                Value = new CompilerOptionValue { Kind = CompilerOptionValueKind.Int, IntValue0 = PreserveDenormals },
            };
            var target = new TargetDesc
            {
                StructureSize = ByteSize.Of<TargetDesc>(),
                Format = CompileTarget.Spirv,
                Profile = global.FindProfile(Utf8(Profile, strings)),
                FloatingPointMode = request.Floats == ShaderFloats.Default ? FloatingPointMode.Default : FloatingPointMode.Precise,
                CompilerOptionEntries = options,
                CompilerOptionEntryCount = request.Floats switch { ShaderFloats.Precise => 1u, ShaderFloats.PreciseKeepDenormals => 2u, _ => 0u },
            };
            var macros = stackalloc PreprocessorMacroDesc[Math.Max(request.Defines.Length, 1)];
            for (var i = 0; i < request.Defines.Length; i++)
            {
                macros[i] = new PreprocessorMacroDesc { Name = Utf8(request.Defines[i].Name, strings), Value = Utf8(request.Defines[i].Value, strings) };
            }

            var description = new SessionDesc
            {
                StructureSize = ByteSize.Of<SessionDesc>(),
                Targets = &target,
                TargetCount = 1,
                PreprocessorMacros = macros,
                PreprocessorMacroCount = request.Defines.Length,
                FileSystem = fileSystem,
            };
            return global.CreateSession(ref description);
        }
        finally
        {
            foreach (var text in strings)
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
    }

    private static bool TryFindEntryPoint(IModule module, string name, [NotNullWhen(true)] out IEntryPoint? entryPoint)
    {
        var text = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            return module.TryFindEntryPointByName((byte*)text, out entryPoint).IsSuccess && entryPoint is not null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static byte* Utf8(string text, List<nint> strings)
    {
        var pointer = Marshal.StringToCoTaskMemUTF8(text);
        strings.Add(pointer);
        return (byte*)pointer;
    }

    private static void Keep(object? created, Stack<object> toRelease)
    {
        if (created is not null)
        {
            toRelease.Push(created);
        }
    }

    private static void Collect(ISlangBlob? blob, StringBuilder diagnostics)
    {
        if (blob is null)
        {
            return;
        }

        diagnostics.Append(Encoding.UTF8.GetString(blob.AsSpan()));
        Slang.Release(blob);
    }

    private static SlangOutput Failed(StringBuilder diagnostics, string reason)
    {
        var text = diagnostics.Length > 0 ? $"{reason}\n{diagnostics.ToString().Trim()}" : reason;
        return new SlangOutput([], ShaderLayout.Empty, text, ShaderFiles.None);
    }
}

// Serves Slang's file reads from the Asset sources and records each file it looked for, found or not, so the cache key
// covers exactly what Slang compiled and the files that could change it. One per compile, on one worker thread.
[GeneratedComClass]
internal sealed unsafe partial class ShaderFileSystem(ShaderSources sources) : ISlangFileSystem
{
    private const int NotFound = unchecked((int)0x80004005);

    private readonly Dictionary<AssetName, byte[]> _read = [];
    private readonly HashSet<AssetName> _missing = [];

    public ShaderFiles Files(AssetName root) => new(
        [.. _read.Where(file => file.Key != root).OrderBy(file => file.Key.Value, StringComparer.Ordinal).Select(file => (file.Key, file.Value))],
        [.. _missing.OrderBy(name => name.Value, StringComparer.Ordinal)]);

    public Result LoadFile(byte* path, out ISlangBlob outBlob)
    {
        outBlob = null!;
        var text = Marshal.PtrToStringUTF8((nint)path);

        // A path that is no Asset name can never be served, so it can't change the output either.
        if (text is null || !ShaderSources.TryName(text, out var name))
        {
            return new Result(NotFound);
        }

        if (!TryRead(name, out var content))
        {
            return new Result(NotFound);
        }

        outBlob = new ManagedBlob(content);
        return new Result(Constants.Ok);
    }

    // Reads a file and records it, found or not. A source that fails to read is reported as missing: Slang then names
    // the file in its diagnostics, and the failed shader is not cached.
    public bool TryRead(AssetName name, out byte[] content)
    {
        if (_read.TryGetValue(name, out content!))
        {
            return true;
        }

        if (!sources.TryRead(name, out var read, out _))
        {
            _missing.Add(name);
            content = [];
            return false;
        }

        content = read;
        _read.Add(name, content);
        return true;
    }

    public void* CastAs(ref Uuid guid) => null;
}

// Bytes handed to Slang, kept alive by Slang's reference to the COM wrapper and pinned so the pointer stays valid.
[GeneratedComClass]
internal sealed unsafe partial class ManagedBlob : ISlangBlob
{
    private readonly byte[] _bytes;

    public ManagedBlob(byte[] bytes)
    {
        _bytes = GC.AllocateUninitializedArray<byte>(bytes.Length, pinned: true);
        bytes.CopyTo(_bytes, 0);
    }

    public void* GetBufferPointer() => Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_bytes));

    public ByteSize GetBufferSize() => ByteSize.Of(_bytes.AsSpan());
}
