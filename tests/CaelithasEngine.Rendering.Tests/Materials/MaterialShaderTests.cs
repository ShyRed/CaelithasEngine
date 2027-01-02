using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Materials;

// The material path's two sides agree: the record the CPU writes is the struct the shader reads, the shared constants
// are equal, and the Views pass's shaders compile with the push constants the pass sends. No GPU: Slang runs on the CPU.
public sealed partial class MaterialShaderTests : IDisposable
{
    // Its GpuCache keeps what one test compiled for the next: two of them read the same shaders.
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_material_record_and_the_brdf_wind_and_shadow_constants_match_their_slang_twins_field_for_field()
    {
        var materials = Read("engine/shaders/materials.slang");
        var body = Record().Match(materials);
        Assert.True(body.Success, "materials.slang has no struct MaterialRecord");

        // Every field 4 or 16 bytes and 16-byte fields first, so scalar and std430 layouts agree on the offsets.
        var offset = 0;
        var fields = typeof(MaterialRecord).GetFields(BindingFlags.Public | BindingFlags.Instance);
        var slangFields = Field().Matches(body.Groups["body"].Value);
        Assert.Equal(fields.Length, slangFields.Count);
        for (var i = 0; i < fields.Length; i++)
        {
            var (type, name) = (slangFields[i].Groups["type"].Value, slangFields[i].Groups["name"].Value);
            Assert.Equal(fields[i].Name, char.ToUpperInvariant(name[0]) + name[1..]);
            Assert.Equal(offset, (int)Marshal.OffsetOf<MaterialRecord>(fields[i].Name));
            offset += type == "float4" ? 16 : 4;
        }

        Assert.Equal(MaterialRecord.Bytes, offset);
        Assert.Equal(MaterialRecord.Bytes, Marshal.SizeOf<MaterialRecord>());

        var constants = Constants(materials).Concat(Constants(Read("engine/shaders/brdf.slang"))).ToDictionary();
        Assert.Equal((uint)MaterialRecord.Bytes, uint.Parse(constants["MaterialRecordBytes"], CultureInfo.InvariantCulture));
        Assert.Equal(MaterialRecord.NoTexture, Convert.ToUInt32(constants["NoTexture"], 16));
        Assert.Equal(MaterialRecord.AlphaModeBits, Convert.ToUInt32(constants["AlphaModeBits"], 16));
        Assert.Equal(MaterialRecord.DoubleSidedBit, Convert.ToUInt32(constants["DoubleSidedBit"], 16));
        Assert.Equal(MaterialRecord.FoliageBit, Convert.ToUInt32(constants["FoliageBit"], 16));
        Assert.Equal(MaterialRecord.ThinBit, Convert.ToUInt32(constants["ThinBit"], 16));
        Assert.Equal(MaterialRecord.CutoffShift, int.Parse(constants["CutoffShift"], CultureInfo.InvariantCulture));
        Assert.Equal(MaterialRecord.HeightScaleShift, int.Parse(constants["HeightScaleShift"], CultureInfo.InvariantCulture));
        Assert.Equal(MaterialRecord.HeightScaleBits, Convert.ToUInt32(constants["HeightScaleBits"], 16));
        Assert.Equal("1.0 / 16384.0", constants["HeightScaleUnit"]);
        Assert.Equal(1f / 16384, MaterialRecord.HeightScaleUnit);
        Assert.Equal(Brdf.MinPerceptualRoughness, float.Parse(constants["MinPerceptualRoughness"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.SpecularAaVariance, float.Parse(constants["SpecularAaVariance"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.SpecularAaThreshold, float.Parse(constants["SpecularAaThreshold"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.MinNoV, float.Parse(constants["MinNoV"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.DfgSize, int.Parse(constants["DfgSize"], CultureInfo.InvariantCulture));

        // FoliageWind mirrors wind.slang.
        var wind = Constants(Read("engine/shaders/wind.slang")).ToDictionary();
        float Float(string name) => float.Parse(wind[name], CultureInfo.InvariantCulture);
        Assert.Equal(FoliageWind.Period, Float("WindPeriod"));
        Assert.Equal(FoliageWind.MainBend, Float("WindMainBend"));
        Assert.Equal(FoliageWind.MaxLean, Float("WindMaxLean"));
        Assert.Equal(FoliageWind.BranchSway, Float("WindBranchSway"));
        Assert.Equal(FoliageWind.Flutter, Float("WindFlutter"));
        Assert.Equal(FoliageWind.GustA, Float("WindGustA"));
        Assert.Equal(FoliageWind.GustB, Float("WindGustB"));
        Assert.Equal(FoliageWind.Trunk, Float("WindTrunk"));
        Assert.Equal(FoliageWind.BranchBig, Float("WindBranchBig"));
        Assert.Equal(FoliageWind.BranchSmall, Float("WindBranchSmall"));
        Assert.Equal(FoliageWind.Bob, Float("WindBob"));
        Assert.Equal(FoliageWind.Leaf, Float("WindLeaf"));
    }

    // Every Shading Preset's model links into mesh.slang, so each preset's pipelines can be built.
    [Fact]
    public void The_views_pass_shaders_compile_for_every_shading_preset_with_the_push_constants_the_pass_sends()
    {
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = _folder.GpuCache() }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        var shaders = compiler.CompileAll(
            [ViewPass.CompactShader, ViewPass.CullShader, TerrainDraw.CullShader, ViewEdges.Shader, ImpostorBaker.BakeShader, ImpostorBaker.ResolveShader, GpuScatter.Shader, GroundCover.Shader, InteractionField.Shader, .. ViewPass.Shaders, .. ViewPass.ImpostorShaders, .. TerrainDraw.Shaders, .. GrassDraw.Shaders]);
        foreach (var shader in shaders)
        {
            Assert.True(shader.Succeeded, shader.Diagnostics);
            HoldsEachEntryPointAlone(shader);
        }

        // CompactPush: nine addresses and the command count, padded; CullPush: nine, the area, the planes and three counts,
        // padded to 16 bytes; TerrainDraw.CullPush: the projection, five addresses, the area and four counts;
        // ViewEdges: the View's area and near plane, padded; the Impostor bake: the materials' address, a row and four
        // vectors; its resolve: two addresses and four counts; the GPU Scatter's: eight addresses and the base quaternion,
        // for both entry points; the Ground Cover map's: two addresses, two vectors, its two bands and its shift, and the flower cover, padded; the
        // grass's Interaction Field: three addresses, three places, two counts, the rectangle's corner, the last rectangle and the rise; ViewPass.DrawPush, per preset: eight device addresses, the last the mesh table, and the
        // Impostor's the same; TerrainDraw.DrawConstants, per preset with and without Light Tiles: the full 128 bytes.
        Assert.Equal(80, shaders[0].Layout.PushConstantBytes);
        Assert.Equal(112, shaders[1].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[2].Layout.PushConstantBytes);
        Assert.Equal(32, shaders[3].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[4].Layout.PushConstantBytes);
        Assert.Equal(32, shaders[5].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[6].Layout.PushConstantBytes);
        Assert.Equal(112, shaders[7].Layout.PushConstantBytes);
        Assert.Equal(96, shaders[8].Layout.PushConstantBytes);
        Assert.Equal((ShadingPreset.All.Length * 4) + GrassDraw.Shaders.Length, shaders.Count - 9);
        Assert.All(shaders.Skip(9).Take(ShadingPreset.All.Length), shader => Assert.Equal(64, shader.Layout.PushConstantBytes));
        Assert.All(shaders.Skip(9 + ShadingPreset.All.Length).Take(ShadingPreset.All.Length), shader => Assert.Equal(64, shader.Layout.PushConstantBytes));
        Assert.All(shaders.Skip(9 + (ShadingPreset.All.Length * 2)).Take(2 * ShadingPreset.All.Length), shader => Assert.Equal(128, shader.Layout.PushConstantBytes));
    }

    // Camera-relative positions are exact differences or hi + lo sums, and hold on a GPU only if its compiler adds and
    // multiplies as written. One free to reassociate or fuse rounds them at the scale of the body or the group's origin:
    // on an RTX 5090 terrain.slang added a point's fraction to its whole units, where floats step by half a metre, and
    // the ground near the eye rose into a grid of pyramids. Slang emits no NoContraction for `precise`, so each request
    // that places points asks for ShaderFloats.Precise and the compiler decorates every float operation itself. A
    // vertex shader's position is Invariant too: the depth pre-pass and the shading draws place a vertex in different
    // pipelines, and their depth EQUAL test needs the same bits from both.
    [Theory]
    [InlineData("terrain")]
    [InlineData("terrain-cull")]
    [InlineData("cull")]
    [InlineData("mesh")]
    [InlineData("impostor")]
    [InlineData("scatter")]
    public void Shaders_that_place_points_reach_the_GPU_with_every_float_operation_as_written(string name)
    {
        ShaderRequest[] requests = name switch
        {
            "terrain" => [.. TerrainDraw.Shaders],
            "terrain-cull" => [TerrainDraw.CullShader],
            "cull" => [ViewPass.CullShader],
            "mesh" => [.. ViewPass.Shaders],
            "impostor" => [.. ViewPass.ImpostorShaders],
            _ => [GpuScatter.Shader],
        };
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = _folder.GpuCache() }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        foreach (var request in requests)
        {
            var shader = compiler.Compile(request);
            Assert.True(shader.Succeeded, shader.Diagnostics);

            // SPIR-V 1.6, sections 3.20 and 3.49: OpTypeFloat, OpTypeVector, OpDecorate with NoContraction, and the float
            // operations that round: OpFNegate, OpFAdd, OpFSub, OpFMul, OpFDiv, OpVectorTimesScalar, OpDot.
            int[] rounding = [127, 129, 131, 133, 136, 142, 148];
            var words = MemoryMarshal.Cast<byte, uint>(shader.Spirv.Span).ToArray();
            var floats = new HashSet<uint>();
            var decorated = new HashSet<uint>();
            var results = new List<uint>();
            var positions = new HashSet<(uint, uint)>();
            var invariant = new HashSet<(uint, uint)>();
            for (var at = 5; at < words.Length; at += (int)(words[at] >> 16))
            {
                var op = (int)(words[at] & 0xFFFF);

                // OpDecorate and OpMemberDecorate with BuiltIn Position (11, 0) or Invariant (18).
                var (target, decoration) = op == 71 ? ((words[at + 1], uint.MaxValue), at + 2) : op == 72 ? ((words[at + 1], words[at + 2]), at + 3) : (default, 0);
                if (decoration > 0 && words[decoration] == 11 && words[decoration + 1] == 0)
                {
                    positions.Add(target);
                }
                else if (decoration > 0 && words[decoration] == 18)
                {
                    invariant.Add(target);
                }

                if (op == 22 || (op == 23 && floats.Contains(words[at + 2])))
                {
                    floats.Add(words[at + 1]);
                }
                else if (op == 71 && words[at + 2] == 42)
                {
                    decorated.Add(words[at + 1]);
                }
                else if (rounding.Contains(op) && floats.Contains(words[at + 1]))
                {
                    results.Add(words[at + 2]);
                }
            }

            Assert.NotEmpty(results);
            var bare = results.Count(result => !decorated.Contains(result));
            Assert.True(bare == 0, $"{request.Module}: {bare} of {results.Count} float operations may be fused or reordered.");
            Assert.True(name is not ("terrain" or "mesh" or "impostor") || positions.Count > 0, $"{request.Module}: no vertex position.");
            Assert.True(positions.IsSubsetOf(invariant), $"{request.Module}: a vertex position is not Invariant.");
        }
    }

    // What a pipeline's stage gets: a module with its entry point and no other, as AMD's compiler loses addresses beside others (docs/research/amd-shader-compiler.md),
    // and every other word as Slang wrote it, so no shader's result changes.
    private static void HoldsEachEntryPointAlone(CompiledShader shader)
    {
        // OpEntryPoint, OpExecutionMode and OpExecutionModeId; an entry point names its function in its third word, a mode in its second.
        var whole = Instructions(shader.Spirv);
        var rest = Rest(whole);
        foreach (var entry in shader.Layout.EntryPoints)
        {
            // Slang names an entry point that has its module to itself "main".
            var name = System.Text.Encoding.UTF8.GetBytes(shader.Layout.EntryPoints.Length == 1 ? "main" : entry.Name);
            var cut = Instructions(SpirvEntryPoint.Only(shader.Spirv, name));
            var only = Assert.Single(cut, i => (i[0] & 0xFFFF) == 15);
            Assert.True(MemoryMarshal.AsBytes(only.AsSpan(3)).StartsWith(name), $"{shader.Request.Module}: not {entry.Name}");
            Assert.Equal(Modes(whole).Where(mode => mode[1] == only[2]), Modes(cut));
            Assert.True(rest.AsSpan().SequenceEqual(Rest(cut)), $"{shader.Request.Module}: {entry.Name} alone isn't the shader that Slang wrote.");
        }

        static IEnumerable<uint[]> Modes(List<uint[]> instructions) => instructions.Where(i => (i[0] & 0xFFFF) is 16 or 331);

        static uint[] Rest(List<uint[]> instructions) => [.. instructions.Where(i => (i[0] & 0xFFFF) is not (15 or 16 or 331)).SelectMany(i => i)];

        static List<uint[]> Instructions(ReadOnlyMemory<byte> spirv)
        {
            var words = MemoryMarshal.Cast<byte, uint>(spirv.Span);
            var all = new List<uint[]> { words[..5].ToArray() };
            for (var at = 5; at < words.Length; at += (int)(words[at] >> 16))
            {
                all.Add(words.Slice(at, (int)(words[at] >> 16)).ToArray());
            }

            return all;
        }
    }

    private static string Read(string name)
    {
        Assert.True(new EmbeddedAssetSource(typeof(Renderer).Assembly).TryRead(AssetName.Parse(name), out var bytes));
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static IEnumerable<KeyValuePair<string, string>> Constants(string text) =>
        Constant().Matches(text).Select(m => KeyValuePair.Create(m.Groups["name"].Value, m.Groups["value"].Value.TrimEnd('u').Replace("0x", "", StringComparison.Ordinal)));

    [GeneratedRegex(@"struct MaterialRecord\s*\{(?<body>[^}]*)\}", RegexOptions.Singleline)]
    private static partial Regex Record();

    [GeneratedRegex(@"^\s*(?<type>\w+) (?<name>\w+);", RegexOptions.Multiline)]
    private static partial Regex Field();

    [GeneratedRegex(@"static const \w+ (?<name>\w+) = (?<value>[^;]+);")]
    private static partial Regex Constant();
}
