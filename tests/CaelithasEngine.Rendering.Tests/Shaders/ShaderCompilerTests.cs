using System.Buffers.Binary;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Shaders;

// Slang is a CPU compiler, so these tests compile real shaders without a GPU. The Asset Cache is real too, in a
// per-test temporary folder: the filesystem is the only edge, and the sources are in memory so a test can edit them.
public sealed class ShaderCompilerTests : IDisposable
{
    private const string Triangle = "shaders/triangle.slang";

    // A module whose constant a linked module supplies (link-time specialisation), as a Shading Preset's model is.
    private const string Scaled = "shaders/scaled.slang";
    private const string Half = "shaders/half.slang";
    private const string Quarter = "shaders/quarter.slang";

    private const string TriangleSource = """
        #include "tint.h"
        import lib.colour;
        struct VOut { float4 pos : SV_Position; float3 col : COLOR; };
        [[vk::push_constant]] cbuffer Push { float4x4 mvp; };
        Texture2D albedo;
        SamplerState linear;
        [[vk::binding(3, 2)]] StructuredBuffer<float4> tints[2];
        [shader("vertex")] VOut vs(float3 p : POSITION, float3 c : COLOR)
        {
            VOut o;
            o.pos = mul(mvp, float4(p, 1));
            o.col = tint(c) * TINT;
            return o;
        }
        [shader("fragment")] float4 fs(VOut i) : SV_Target
        {
        #if RED
            return float4(1, 0, 0, 1);
        #else
            return float4(i.col, 1) * albedo.Sample(linear, i.col.xy) * tints[1][0];
        #endif
        }
        """;

    private readonly TemporaryFolder _folder = new();
    private readonly MemorySource _source = new()
    {
        ["shaders/lib/colour.slang"] = """
            module colour;
            public float3 tint(float3 c) { return c * 0.5; }
            """,
        ["shaders/tint.h"] = "#define TINT 0.5\n",
        [Triangle] = TriangleSource,
        [Scaled] = """
            extern static const float Scale;
            [shader("fragment")] float4 fs() : SV_Target { return float4(Scale, 0, 0, 1); }
            """,
        [Half] = "export static const float Scale = 0.5;\n",
        [Quarter] = "export static const float Scale = 0.25;\n",
    };

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Compile_ModuleWithImportAndInclude_GivesSpirvAndItsLayout()
    {
        var shader = Compiler().Compile(new ShaderRequest(Triangle, "vs", "fs"));

        Assert.True(shader.Succeeded, shader.Diagnostics);
        Assert.Equal(0x07230203u, BinaryPrimitives.ReadUInt32LittleEndian(shader.Spirv.Span));
        Assert.Equal(
            [new ShaderEntryPoint("vs", ShaderStage.Vertex, default), new ShaderEntryPoint("fs", ShaderStage.Fragment, default)],
            shader.Layout.EntryPoints);
        Assert.Equal(
            [new ShaderBinding(0, 0, ShaderDescriptorKind.SampledImage, 1), new ShaderBinding(0, 1, ShaderDescriptorKind.Sampler, 1), new ShaderBinding(2, 3, ShaderDescriptorKind.StorageBuffer, 2)],
            shader.Layout.Bindings);
        Assert.Equal(64, shader.Layout.PushConstantBytes);
    }

    [Fact]
    public void CompileAll_InALaterRun_ReadsEveryShaderFromTheCacheWithoutSlang()
    {
        ShaderRequest[] requests =
        [
            new(Triangle, "vs", "fs"),
            new(Triangle, "vs", "fs") { Defines = [new("RED", "1")] },
            new(Triangle, "fs"),
            new(Triangle, "vs", "fs") { Floats = ShaderFloats.Precise },
            new(Scaled, "fs") { Links = [AssetName.Parse(Half)] },
            new(Scaled, "fs") { Links = [AssetName.Parse(Quarter)] },
        ];
        var first = Compiler(workers: 2).CompileAll(requests);

        var later = Compiler();
        var warm = later.CompileAll(requests);

        Assert.Equal(requests, warm.Select(shader => shader.Request));
        Assert.All(warm, shader => Assert.True(shader.FromCache));
        Assert.Equal(first.Select(shader => shader.Spirv.ToArray()), warm.Select(shader => shader.Spirv.ToArray()));
        Assert.Equal(new ShaderCompilerStats { CacheHits = 6 }, later.Stats);
        Assert.NotEqual(warm[0].Spirv.ToArray(), warm[1].Spirv.ToArray());
        Assert.NotEqual(warm[0].Spirv.ToArray(), warm[3].Spirv.ToArray());
        Assert.NotEqual(warm[4].Spirv.ToArray(), warm[5].Spirv.ToArray());
    }

    public enum Edit
    {
        IncludedHeader,
        ImportedModule,
        Module,
        ModuleWithWindowsLineEndings,
        PrecompiledModuleAdded,
        LinkedModule,
    }

    // A key that misses an input serves stale SPIR-V; one that sees line endings splits the cache per checkout.
    [Theory]
    [InlineData(Edit.IncludedHeader, 1)]
    [InlineData(Edit.ImportedModule, 1)]
    [InlineData(Edit.Module, 1)]
    [InlineData(Edit.ModuleWithWindowsLineEndings, 0)]
    [InlineData(Edit.PrecompiledModuleAdded, 1)]
    [InlineData(Edit.LinkedModule, 1)]
    public void Compile_AfterAnEdit_CompilesOnlyIfTheSourceChanged(Edit edit, int compiles)
    {
        var request = edit == Edit.LinkedModule ? new ShaderRequest(Scaled, "fs") { Links = [AssetName.Parse(Half)] } : new ShaderRequest(Triangle, "vs", "fs");
        Compiler().Compile(request);
        switch (edit)
        {
            case Edit.IncludedHeader:
                _source["shaders/tint.h"] = "#define TINT 0.25\n";
                break;
            case Edit.ImportedModule:
                _source["shaders/lib/colour.slang"] = "module colour;\npublic float3 tint(float3 c) { return c * 0.75; }\n";
                break;
            case Edit.Module:
                _source[Triangle] = TriangleSource.Replace("float4(1, 0, 0, 1)", "float4(0, 1, 0, 1)", StringComparison.Ordinal);
                break;
            case Edit.ModuleWithWindowsLineEndings:
                _source[Triangle] = TriangleSource.ReplaceLineEndings("\r\n");
                break;
            case Edit.PrecompiledModuleAdded:
                // Slang looked for this file first and didn't find it: now it shadows the import's source.
                _source["shaders/lib/colour.slang-module"] = "not a module";
                break;
            case Edit.LinkedModule:
                _source[Half] = "export static const float Scale = 0.75;\n";
                break;
        }

        var later = Compiler();
        var shader = later.Compile(request);

        Assert.True(shader.Succeeded, shader.Diagnostics);
        Assert.Equal(compiles, later.Stats.Compiled);
    }

    // Two workers hold two Slang global sessions: the bytes must not depend on which one compiled.
    [Fact]
    public void CompileAll_SameRequestOnTwoWorkers_GivesByteIdenticalSpirv()
    {
        var request = new ShaderRequest(Triangle, "vs", "fs");
        var compiler = Compiler(AssetCacheMode.Off, workers: 2);

        var shaders = compiler.CompileAll([request, request]);

        Assert.Equal(2, compiler.Stats.SlangStarts);
        Assert.True(shaders[0].Succeeded, shaders[0].Diagnostics);
        Assert.Equal(shaders[0].Spirv.ToArray(), shaders[1].Spirv.ToArray());
    }

    public enum Mistake
    {
        SyntaxError,
        MissingEntryPoint,
        MissingModule,
        MissingImport,
        UnreadableModule,
        UnreadableImport,
        LinkSharingAStem,
    }

    [Theory]
    [InlineData(Mistake.SyntaxError, "triangle.slang")]
    [InlineData(Mistake.MissingEntryPoint, "no entry point 'gs'")]
    [InlineData(Mistake.MissingModule, "shaders/missing.slang")]
    [InlineData(Mistake.MissingImport, "lib.absent")]
    [InlineData(Mistake.UnreadableModule, "only by ignoring case")]
    [InlineData(Mistake.UnreadableImport, "lib.colour")]
    [InlineData(Mistake.LinkSharingAStem, "has the stem of shaders/triangle.slang")]
    public void Compile_BrokenShader_FailsWithTheReasonAndCompilesOnceFixed(Mistake mistake, string reason)
    {
        var fixedSource = TriangleSource;
        var request = new ShaderRequest(Triangle, "vs", "fs");
        switch (mistake)
        {
            case Mistake.SyntaxError:
                _source[Triangle] = fixedSource.Replace("VOut o;", "VOut o", StringComparison.Ordinal);
                break;
            case Mistake.MissingEntryPoint:
                request = new ShaderRequest(Triangle, "vs", "gs");
                break;
            case Mistake.MissingModule:
                request = new ShaderRequest("shaders/missing.slang", "vs", "fs");
                break;
            case Mistake.MissingImport:
                _source[Triangle] = "import lib.absent;\n" + fixedSource;
                break;
            case Mistake.UnreadableModule:
                _source.Unreadable.Add(Triangle);
                break;
            case Mistake.UnreadableImport:
                _source.Unreadable.Add("shaders/lib/colour.slang");
                break;
            case Mistake.LinkSharingAStem:
                request = new ShaderRequest(Triangle, "vs", "fs") { Links = [AssetName.Parse("shaders/lib/triangle.slang")] };
                break;
        }

        var broken = Compiler().Compile(request);
        _source.Unreadable.Clear();
        _source[Triangle] = fixedSource;
        _source["shaders/missing.slang"] = fixedSource;
        var later = Compiler();
        var repaired = later.Compile(new ShaderRequest(request.Module.Value, "vs", "fs"));

        Assert.False(broken.Succeeded);
        Assert.Contains(reason, broken.Diagnostics, StringComparison.Ordinal);
        Assert.True(repaired.Succeeded, repaired.Diagnostics);
        Assert.Equal(1, later.Stats.Compiled);
    }

    [Fact]
    public void Prewarm_AfterARunSavedItsPermutations_ReadsThemAllFromTheCache()
    {
        var run = Compiler();
        run.CompileAll([
            new ShaderRequest(Triangle, "vs", "fs") { Defines = [new("RED", "1"), new("A", "2")] }, new ShaderRequest(Triangle, "fs"),
            new ShaderRequest(Scaled, "fs") { Links = [AssetName.Parse(Half)] }]);
        run.Compile(new ShaderRequest("shaders/missing.slang", "vs"));
        run.SavePermutations();

        var next = Compiler();
        var warmed = next.Prewarm();

        Assert.Equal(run.Permutations.ToHashSet(), warmed.Select(shader => shader.Request).ToHashSet());
        Assert.Equal(3, warmed.Count);
        Assert.Equal(new ShaderCompilerStats { CacheHits = 3 }, next.Stats);
    }

    private ShaderCompiler Compiler(AssetCacheMode mode = AssetCacheMode.Normal, int workers = 1) =>
        new(
            [_source],
            new AssetCache(new AssetCacheOptions { Directory = _folder.Path, Mode = mode }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance,
            new ShaderCompilerOptions { MaxWorkers = workers });
}
