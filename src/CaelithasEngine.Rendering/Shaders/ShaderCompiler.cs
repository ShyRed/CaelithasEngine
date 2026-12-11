using System.Collections.Immutable;
using CaelithasEngine.Core.Assets;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Shaders;

/// <summary>How a <see cref="ShaderCompiler"/> runs.</summary>
public sealed record ShaderCompilerOptions
{
    /// <summary>
    /// The most compile workers at once. Each holds its own Slang global session of about 150 MiB while it works, so the
    /// default is a quarter of the cores, 1 to 4.
    /// </summary>
    public int MaxWorkers { get; init; } = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
}

/// <summary>What a <see cref="ShaderCompiler"/> did so far.</summary>
public readonly record struct ShaderCompilerStats
{
    /// <summary>Shaders read from the Asset Cache.</summary>
    public long CacheHits { get; init; }

    /// <summary>Shaders Slang compiled.</summary>
    public long Compiled { get; init; }

    /// <summary>Shaders that failed: a missing file, a compile error or Slang not loading.</summary>
    public long Failed { get; init; }

    /// <summary>Slang global sessions created: one per worker that had a cache miss.</summary>
    public long SlangStarts { get; init; }
}

/// <summary>Compiles Slang shaders to SPIR-V on workers, through the Asset Cache, so a warm start never loads Slang.</summary>
/// <remarks>
/// <para>
/// A hit needs two cache reads: the list of files the module included last time, then the compiled shader, keyed on
/// the Slang version, the compile options, the module, its entry points and defines and the content of the module and
/// every included file. Editing any of them misses, and Slang compiles on up to <see cref="ShaderCompilerOptions.MaxWorkers"/>
/// threads. Results are placed by index, so the output never depends on which worker finished first.
/// </para>
/// <para>
/// Each compiled permutation is recorded. <see cref="SavePermutations"/> stores the table at exit, and the next run's
/// <see cref="Prewarm"/> compiles (or reads) them all at load, before the first Frame needs one. Call it from one
/// thread at load time: a batch blocks until every shader is done.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var compiler = new ShaderCompiler(sources, game.Assets.Cache, logger);
/// var shaders = compiler.CompileAll([new ShaderRequest("shaders/triangle.slang", "vs", "fs")]);
/// </code>
/// </example>
public sealed partial class ShaderCompiler
{
    // Bump when anything the key does not see changes the SPIR-V: the target profile, a Slang option, the reflection.
    private const int OptionsVersion = 1;
    private const int WorkerStackBytes = 8 << 20;

    private readonly ShaderSources _sources;
    private readonly AssetCache _cache;
    private readonly ILogger _logger;
    private readonly ShaderCompilerOptions _options;
    private readonly HashSet<ShaderRequest> _permutations = [];
    private long _hits;
    private long _compiled;
    private long _failed;
    private long _slangStarts;

    /// <summary>Creates a compiler that reads modules from <paramref name="sources"/> and keeps results in <paramref name="cache"/>.</summary>
    /// <param name="sources">Where <c>.slang</c> files come from, first match wins, as in the <see cref="AssetLibrary"/>.</param>
    /// <param name="cache">The Asset Cache; its <c>--no-cache</c> and <c>--rebuild-cache</c> modes apply.</param>
    /// <param name="logger">Receives one warning per shader that fails, with Slang's diagnostics.</param>
    /// <param name="options">Worker count; the defaults suit a game.</param>
    public ShaderCompiler(IEnumerable<IAssetSource> sources, AssetCache cache, ILogger logger, ShaderCompilerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options ?? new ShaderCompilerOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxWorkers, 1, nameof(options));
        _sources = new ShaderSources([.. sources]);
        _cache = cache;
        _logger = logger;
    }

    /// <summary>What the compiler did so far.</summary>
    public ShaderCompilerStats Stats => new()
    {
        CacheHits = Interlocked.Read(ref _hits),
        Compiled = Interlocked.Read(ref _compiled),
        Failed = Interlocked.Read(ref _failed),
        SlangStarts = Interlocked.Read(ref _slangStarts),
    };

    /// <summary>Every permutation compiled or read so far this run, in no particular order.</summary>
    public IReadOnlyCollection<ShaderRequest> Permutations
    {
        get
        {
            lock (_permutations)
            {
                return [.. _permutations];
            }
        }
    }

    /// <summary>Compiles one shader, or reads it from the Asset Cache. Blocks until it is done.</summary>
    public CompiledShader Compile(ShaderRequest request) => CompileAll([request])[0];

    /// <summary>Compiles every request, reading what it can from the Asset Cache. Blocks until all are done.</summary>
    /// <returns>One result per request, at the request's index. A failed shader has <see cref="CompiledShader.Succeeded"/> false.</returns>
    public IReadOnlyList<CompiledShader> CompileAll(IReadOnlyList<ShaderRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var results = new CompiledShader[requests.Count];
        var misses = new List<Miss>();
        for (var i = 0; i < requests.Count; i++)
        {
            ArgumentNullException.ThrowIfNull(requests[i], nameof(requests));
            var outcome = Look(requests[i]);
            if (outcome.Result is { } found)
            {
                results[i] = found;
            }
            else
            {
                misses.Add(new Miss(i, requests[i], outcome.Root!, outcome.Lookup));
            }
        }

        if (misses.Count > 0)
        {
            CompileOnWorkers(misses, results);
        }

        lock (_permutations)
        {
            foreach (var result in results)
            {
                if (result.Succeeded)
                {
                    _permutations.Add(result.Request);
                }
            }
        }

        return results;
    }

    /// <summary>Compiles every permutation the last run saved with <see cref="SavePermutations"/>; at load, before the first Frame.</summary>
    /// <returns>The compiled shaders, for building their pipelines; empty when no run saved a table.</returns>
    public IReadOnlyList<CompiledShader> Prewarm()
    {
        if (!_cache.TryRead(PermutationsKey(), out var bytes) || !ShaderCacheFormat.TryReadPermutations(bytes, out var requests))
        {
            return [];
        }

        return CompileAll(requests);
    }

    /// <summary>Stores this run's <see cref="Permutations"/> in the Asset Cache for the next run's <see cref="Prewarm"/>.</summary>
    /// <remarks>Call it at a clean exit. Never throws for a disk problem, as the Asset Cache never does.</remarks>
    public void SavePermutations() => _cache.Write(PermutationsKey(), ShaderCacheFormat.WritePermutations(Permutations));

    private static AssetCacheKey PermutationsKey()
    {
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Shaders, "shader-permutations", producerVersion: 1);
        return builder.Build();
    }

    // The cache path, on the calling thread. Root is null only when the result is final.
    private (CompiledShader? Result, byte[]? Root, AssetCacheKey Lookup) Look(ShaderRequest request)
    {
        if (!_sources.TryRead(request.Module, out var root))
        {
            return (Fail(request, $"No Asset source has the shader module {request.Module}."), null, default);
        }

        if (!TryBuildTag(out var tag, out var reason))
        {
            return (Fail(request, reason), null, default);
        }

        var lookup = Key("slang-includes", tag, request, root, []);
        if (_cache.TryRead(lookup, out var list) && ShaderCacheFormat.TryReadIncludes(list, out var names)
            && TryReadIncludes(names, out var includes)
            && _cache.TryRead(Key("slang-spirv", tag, request, root, includes), out var entry)
            && ShaderCacheFormat.TryReadShader(entry, request, out var spirv, out var layout))
        {
            Interlocked.Increment(ref _hits);
            return (new CompiledShader(request, spirv, layout, "", fromCache: true), null, default);
        }

        return (null, root, lookup);
    }

    private bool TryReadIncludes(ImmutableArray<AssetName> names, out ImmutableArray<(AssetName Name, byte[] Content)> includes)
    {
        var files = ImmutableArray.CreateBuilder<(AssetName, byte[])>(names.Length);
        foreach (var name in names)
        {
            if (!_sources.TryRead(name, out var content))
            {
                includes = [];
                return false;
            }

            files.Add((name, content));
        }

        includes = files.MoveToImmutable();
        return true;
    }

    private void CompileOnWorkers(List<Miss> misses, CompiledShader[] results)
    {
        var next = -1;
        var threads = new Thread[Math.Min(_options.MaxWorkers, misses.Count)];
        for (var t = 0; t < threads.Length; t++)
        {
            threads[t] = new Thread(Work, WorkerStackBytes) { IsBackground = true, Name = $"Shader compiler {t}" };
            threads[t].Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        // The worker's Slang global session lives and dies on this thread, after its last compile.
        void Work()
        {
            using var slang = new SlangWorker();
            try
            {
                int index;
                while ((index = Interlocked.Increment(ref next)) < misses.Count)
                {
                    var miss = misses[index];
                    results[miss.Index] = CompileOne(slang, miss);
                }
            }
            finally
            {
                if (slang.StartedSlang)
                {
                    Interlocked.Increment(ref _slangStarts);
                }
            }
        }
    }

    private CompiledShader CompileOne(SlangWorker slang, Miss miss)
    {
        SlangOutput output;
        try
        {
            output = slang.Compile(miss.Request, miss.Root, _sources);
        }
#pragma warning disable CA1031 // A shader never fails a start: anything Slang or its native library throws fails this shader only.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return Fail(miss.Request, $"Slang failed: {exception.Message}");
        }

        if (!output.Succeeded)
        {
            return Fail(miss.Request, output.Diagnostics);
        }

        Interlocked.Increment(ref _compiled);
        LogCompiled(_logger, miss.Request);
        var tag = SlangBuild.Version.Tag!;
        _cache.Write(miss.Lookup, ShaderCacheFormat.WriteIncludes(output.Includes));
        _cache.Write(Key("slang-spirv", tag, miss.Request, miss.Root, output.Includes), ShaderCacheFormat.WriteShader(output.Spirv, output.Layout));
        return new CompiledShader(miss.Request, output.Spirv, output.Layout, output.Diagnostics, fromCache: false);
    }

    private static bool TryBuildTag(out string tag, out string reason)
    {
        (var version, reason) = SlangBuild.Version;
        tag = version ?? "";
        return version is not null;
    }

    private static AssetCacheKey Key(
        string producer, string tag, ShaderRequest request, byte[] root, ImmutableArray<(AssetName Name, byte[] Content)> includes)
    {
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Shaders, producer, producerVersion: 1);
        builder.Add(tag).Add(OptionsVersion).Add(request.Module.Value).Add(request.EntryPoints.Length);
        foreach (var entryPoint in request.EntryPoints)
        {
            builder.Add(entryPoint);
        }

        builder.Add(request.Defines.Length);
        foreach (var define in request.Defines)
        {
            builder.Add(define.Name).Add(define.Value);
        }

        builder.AddBytes(root).Add(includes.Length);
        foreach (var include in includes)
        {
            builder.Add(include.Name.Value).AddBytes(include.Content);
        }

        return builder.Build();
    }

    private CompiledShader Fail(ShaderRequest request, string reason)
    {
        Interlocked.Increment(ref _failed);
        LogFailed(_logger, request, reason);
        return CompiledShader.Failed(request, reason);
    }

    [LoggerMessage(1, LogLevel.Warning, "The shader {Request} failed, so its fallback draws: {Reason}")]
    private static partial void LogFailed(ILogger logger, ShaderRequest request, string reason);

    [LoggerMessage(2, LogLevel.Debug, "Compiled the shader {Request}")]
    private static partial void LogCompiled(ILogger logger, ShaderRequest request);

    // Slang's version can't change in a process, so it is read once, on first use: that loads the native library
    // (about 6 ms) but creates no global session.
    private static class SlangBuild
    {
        public static readonly (string? Tag, string Problem) Version = Read();

        private static (string? Tag, string Problem) Read()
        {
            try
            {
                return (SlangWorker.BuildTag(), "");
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return (null, $"Slang's native library could not be loaded, so no shader compiles: {exception.Message}");
            }
        }
    }

    private sealed record Miss(int Index, ShaderRequest Request, byte[] Root, AssetCacheKey Lookup);
}
