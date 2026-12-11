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

// What one compile produced, and every file Slang read for it besides the root, sorted by name.
internal sealed record SlangOutput(byte[] Spirv, ShaderLayout Layout, string Diagnostics, ImmutableArray<(AssetName Name, byte[] Content)> Includes)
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

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private IGlobalSession? _global;

    public bool StartedSlang { get; private set; }

    public static string BuildTag() => Slang.GetBuildTagString();

    public SlangOutput Compile(ShaderRequest request, byte[] root, ShaderSources sources)
    {
        if (_global is null)
        {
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
            var components = new IComponentType[request.EntryPoints.Length + 1];
            components[0] = module;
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
                components[i + 1] = entryPoint;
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

            return new SlangOutput(spirv, layout, diagnostics.ToString().Trim(), fileSystem.Includes(request.Module));
        }
        finally
        {
            // Children before parents: code, linked program, composite, entry points, module, session.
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

    private static ISession CreateSession(IGlobalSession global, ShaderRequest request, nint fileSystem)
    {
        var strings = new List<nint>();
        try
        {
            var target = new TargetDesc
            {
                StructureSize = ByteSize.Of<TargetDesc>(),
                Format = CompileTarget.Spirv,
                Profile = global.FindProfile(Utf8(Profile, strings)),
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
        return new SlangOutput([], ShaderLayout.Empty, text, []);
    }
}

// Serves Slang's file reads from the Asset sources and records each file it read, so the cache key can hash exactly
// the bytes Slang compiled. One per compile, used on one worker thread.
[GeneratedComClass]
internal sealed unsafe partial class ShaderFileSystem(ShaderSources sources) : ISlangFileSystem
{
    private const int NotFound = unchecked((int)0x80004005);

    private readonly Dictionary<AssetName, byte[]> _read = [];

    public ImmutableArray<(AssetName Name, byte[] Content)> Includes(AssetName root) =>
        [.. _read.Where(file => file.Key != root).OrderBy(file => file.Key.Value, StringComparer.Ordinal).Select(file => (file.Key, file.Value))];

    public Result LoadFile(byte* path, out ISlangBlob outBlob)
    {
        outBlob = null!;
        var text = Marshal.PtrToStringUTF8((nint)path);
        if (text is null || !ShaderSources.TryName(text, out var name))
        {
            return new Result(NotFound);
        }

        try
        {
            if (!_read.TryGetValue(name, out var content))
            {
                if (!sources.TryRead(name, out content))
                {
                    return new Result(NotFound);
                }

                _read.Add(name, content);
            }

            outBlob = new ManagedBlob(content);
            return new Result(Constants.Ok);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Result(NotFound);
        }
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
