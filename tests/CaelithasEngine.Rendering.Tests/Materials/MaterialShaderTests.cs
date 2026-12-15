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
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_material_record_and_the_brdf_constants_match_their_slang_twins_field_for_field()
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
        Assert.Equal(MaterialRecord.CutoffShift, int.Parse(constants["CutoffShift"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.MinPerceptualRoughness, float.Parse(constants["MinPerceptualRoughness"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.SpecularAaVariance, float.Parse(constants["SpecularAaVariance"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.SpecularAaThreshold, float.Parse(constants["SpecularAaThreshold"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.MinNoV, float.Parse(constants["MinNoV"], CultureInfo.InvariantCulture));
        Assert.Equal(Brdf.DfgSize, int.Parse(constants["DfgSize"], CultureInfo.InvariantCulture));
    }

    // Every Shading Preset's model links into mesh.slang, so each preset's pipelines can be built.
    [Fact]
    public void The_views_pass_shaders_compile_for_every_shading_preset_with_the_push_constants_the_pass_sends()
    {
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = _folder.Path }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        var shaders = compiler.CompileAll(
            [ViewPass.CompactShader, ViewPass.CullShader, TerrainDraw.CullShader, ViewEdges.Shader, ImpostorBaker.BakeShader, ImpostorBaker.ResolveShader, GpuScatter.Shader, .. ViewPass.Shaders, .. ViewPass.ImpostorShaders]);
        foreach (var shader in shaders)
        {
            Assert.True(shader.Succeeded, shader.Diagnostics);
        }

        // CompactPush: eight addresses and the command count; CullPush: nine, the area, the planes and three counts,
        // padded to 16 bytes; TerrainDraw.CullPush: the projection, five addresses, the area and four counts;
        // ViewEdges: the View's area and near plane, padded; the Impostor bake: the materials' address, a row and four
        // vectors; its resolve: two addresses and four counts; the GPU Scatter's: eight addresses and the base quaternion,
        // for both entry points; ViewPass.DrawPush, per preset: seven device addresses,
        // and the Impostor's the same and the mesh table.
        Assert.Equal(72, shaders[0].Layout.PushConstantBytes);
        Assert.Equal(112, shaders[1].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[2].Layout.PushConstantBytes);
        Assert.Equal(32, shaders[3].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[4].Layout.PushConstantBytes);
        Assert.Equal(32, shaders[5].Layout.PushConstantBytes);
        Assert.Equal(80, shaders[6].Layout.PushConstantBytes);
        Assert.Equal(ShadingPreset.All.Length * 2, shaders.Count - 7);
        Assert.All(shaders.Skip(7).Take(ShadingPreset.All.Length), shader => Assert.Equal(56, shader.Layout.PushConstantBytes));
        Assert.All(shaders.Skip(7 + ShadingPreset.All.Length), shader => Assert.Equal(64, shader.Layout.PushConstantBytes));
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
