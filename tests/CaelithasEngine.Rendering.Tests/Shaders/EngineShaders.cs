using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Shaders;

// Every shader of the engine, for tests that hold for all of them.
internal static class EngineShaders
{
    // Compiled on the processor, or read from the Asset Cache at a folder.
    public static IReadOnlyList<CompiledShader> Compile(string cache) => Compile(cache, Requests());

    // The noise probe's, which Compile leaves out: it asks by what the GPU offers, and takes no address. In both forms.
    public static IReadOnlyList<CompiledShader> CompileNoiseProbe(string cache) => Compile(
        cache,
        [NoiseProbe("probeMain", ShaderFloats.Precise), NoiseProbe("probeMain", ShaderFloats.PreciseKeepDenormals),
            NoiseProbe("timeMain", ShaderFloats.Precise), NoiseProbe("timeMain", ShaderFloats.PreciseKeepDenormals)]);

    private static ShaderRequest NoiseProbe(string entry, ShaderFloats floats) => new("engine/shaders/noise-probe.slang", entry) { Floats = floats };

    private static IReadOnlyList<CompiledShader> Compile(string cache, List<ShaderRequest> requests)
    {
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = cache }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        var shaders = compiler.CompileAll(requests);
        Assert.All(shaders, shader => Assert.True(shader.Succeeded, shader.Diagnostics));
        return shaders;
    }

    // What a pipeline's stage gets of a shader. Slang names an entry point that has its module to itself "main".
    public static ReadOnlyMemory<byte> Alone(CompiledShader shader, ShaderEntryPoint entry) =>
        SpirvEntryPoint.Only(shader.Spirv, Encoding.UTF8.GetBytes(shader.Layout.EntryPoints.Length == 1 ? "main" : entry.Name));

    // Every request that a pass of the renderer names, and no shader of the engine left out.
    private static List<ShaderRequest> Requests()
    {
        var requests = new List<ShaderRequest>();
        foreach (var field in typeof(Renderer).Assembly.GetTypes().SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
        {
            if (field.FieldType == typeof(ShaderRequest))
            {
                requests.Add((ShaderRequest)field.GetValue(null)!);
            }
            else if (field.FieldType == typeof(ImmutableArray<ShaderRequest>))
            {
                requests.AddRange((ImmutableArray<ShaderRequest>)field.GetValue(null)!);
            }
        }

        // The noise probe is CompileNoiseProbe's.
        var source = new EmbeddedAssetSource(typeof(Renderer).Assembly);
        var named = requests.Select(request => request.Module).Append(AssetName.Parse("engine/shaders/noise-probe.slang")).ToHashSet();
        foreach (var module in source.List().Where(name => name.Value.EndsWith(".slang", StringComparison.Ordinal) && !named.Contains(name)))
        {
            Assert.True(source.TryRead(module, out var bytes));
            Assert.False(Encoding.UTF8.GetString(bytes).Contains("[shader(\"", StringComparison.Ordinal), $"No request names {module}, so its forms go unseen.");
        }

        return requests;
    }
}
