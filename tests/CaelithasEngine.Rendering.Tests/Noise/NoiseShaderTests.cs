using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Noise;

// The shader copy of the noise, without a GPU: its hand-written constants equal C#'s bit for bit, and Slang compiles it
// so no driver may fuse or reorder its float operations, with none of the operations whose GPU results are not
// correctly rounded. Together with the parity probe, that is what lets a GPU match the float twin exactly.
public sealed partial class NoiseShaderTests : IDisposable
{
    private const string Probe = "engine/shaders/noise-probe.slang";

    // SPIR-V opcodes and enumerants (SPIR-V 1.6 specification, sections 3.20 and 3.49).
    private const int OpExtInstImport = 11;
    private const int OpExtInst = 12;
    private const int OpExecutionMode = 16;
    private const int OpTypeFloat = 22;
    private const int OpTypeVector = 23;
    private const int OpDecorate = 71;
    private const int NoContraction = 42;
    private const int DenormPreserve = 4459;

    // Float arithmetic that rounds: each must carry NoContraction.
    private static readonly Dictionary<int, string> Rounding = new() { [127] = "OpFNegate", [129] = "OpFAdd", [131] = "OpFSub", [133] = "OpFMul", [142] = "OpVectorTimesScalar" };

    // Never in noise: not correctly rounded on a GPU, or a fused multiply-add.
    private static readonly Dictionary<int, string> Forbidden = new()
    {
        [136] = "OpFDiv", [140] = "OpFRem", [141] = "OpFMod", [143] = "OpMatrixTimesScalar", [144] = "OpVectorTimesMatrix",
        [145] = "OpMatrixTimesVector", [146] = "OpMatrixTimesMatrix", [148] = "OpDot",
    };

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Constants_SlangFile_EqualsNoiseConstantsBitForBit()
    {
        Assert.True(new EmbeddedAssetSource(typeof(Renderer).Assembly).TryRead(AssetName.Parse("engine/shaders/noise-constants.slang"), out var bytes));
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var slang = new Dictionary<string, string>();
        foreach (Match match in Constant().Matches(text))
        {
            slang.Add(match.Groups["name"].Value, match.Groups["value"].Value);
        }

        // C#'s public constants by the shader's names: Version is NoiseVersion there, as Slang has no class scope.
        var csharp = typeof(NoiseConstants).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .ToDictionary(field => field.Name == "Version" ? "NoiseVersion" : field.Name, field => field.GetRawConstantValue()!);
        Assert.Equal(csharp.Keys.Append("Gradients").Order(), slang.Keys.Order());
        foreach (var (name, value) in csharp)
        {
            var written = slang[name].TrimEnd('u');
            switch (value)
            {
                case float f:
                    Assert.True(BitConverter.SingleToUInt32Bits(f) == BitConverter.SingleToUInt32Bits(float.Parse(written, CultureInfo.InvariantCulture)), $"{name}: {written} is not {f}");
                    break;
                case uint u:
                    Assert.True(u == uint.Parse(written, CultureInfo.InvariantCulture), $"{name}: {written} is not {u}");
                    break;
                default:
                    Assert.True(Convert.ToInt64(value, CultureInfo.InvariantCulture) == long.Parse(written, CultureInfo.InvariantCulture), $"{name}: {written} is not {value}");
                    break;
            }
        }

        var gradients = slang["Gradients"].Trim('{', '}', ' ', '\r', '\n').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(NoiseConstants.Gradients.ToArray().Select(g => (int)g), gradients.Select(g => int.Parse(g, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("probeMain", ShaderFloats.Precise)]
    [InlineData("timeMain", ShaderFloats.Precise)]
    [InlineData("probeMain", ShaderFloats.PreciseKeepDenormals)]
    public void ProbeShader_Precise_EveryFloatOperationIsUncontractedAndNoneIsForbidden(string entryPoint, ShaderFloats floats)
    {
        var compiler = new ShaderCompiler(
            [new EmbeddedAssetSource(typeof(Renderer).Assembly)],
            new AssetCache(new AssetCacheOptions { Directory = _folder.Path }, NullLogger.Instance, TimeProvider.System),
            NullLogger.Instance);
        var shader = compiler.Compile(new ShaderRequest(Probe, entryPoint) { Floats = floats });
        Assert.True(shader.Succeeded, shader.Diagnostics);

        var words = MemoryMarshal.Cast<byte, uint>(shader.Spirv.Span).ToArray();
        var decorated = new HashSet<uint>();
        var floatTypes = new HashSet<uint>();
        var glsl = uint.MaxValue;
        var extended = new List<uint>();
        var rounding = new List<(uint Result, string Op)>();
        var forbidden = new List<string>();
        var denormals = false;
        for (var at = 5; at < words.Length;)
        {
            var count = (int)(words[at] >> 16);
            var op = (int)(words[at] & 0xFFFF);
            switch (op)
            {
                case OpDecorate when words[at + 2] == NoContraction:
                    decorated.Add(words[at + 1]);
                    break;
                case OpExecutionMode when words[at + 2] == DenormPreserve:
                    denormals = words[at + 3] == 32;
                    break;
                case OpTypeFloat:
                    floatTypes.Add(words[at + 1]);
                    break;
                case OpTypeVector when floatTypes.Contains(words[at + 2]):
                    floatTypes.Add(words[at + 1]);
                    break;
                case OpExtInstImport:
                    glsl = words[at + 1];
                    break;
                case OpExtInst when words[at + 3] == glsl:
                    extended.Add(words[at + 4]);
                    break;
                default:
                    if (Rounding.TryGetValue(op, out var name) && floatTypes.Contains(words[at + 1]))
                    {
                        rounding.Add((words[at + 2], name));
                    }
                    else if (Forbidden.TryGetValue(op, out var bad))
                    {
                        forbidden.Add(bad);
                    }

                    break;
            }

            at += count;
        }

        var bare = rounding.Where(r => !decorated.Contains(r.Result)).ToList();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{entryPoint} {floats}: {rounding.Count} rounding float operations, {bare.Count} without NoContraction; GLSL.std.450 instructions {string.Join(", ", extended.Distinct())}");
        Assert.NotEmpty(rounding);
        Assert.True(bare.Count == 0, $"Without NoContraction: {string.Join(", ", bare.Take(10))}");
        Assert.Empty(forbidden);

        // GLSL.std.450 Floor (8) only: no Sqrt, InverseSqrt, FMin, FMax, FClamp, FMix or Fma.
        Assert.All(extended, instruction => Assert.Equal(8u, instruction));
        Assert.Equal(floats == ShaderFloats.PreciseKeepDenormals, denormals);
    }

    [GeneratedRegex(@"static const \w+ (?<name>\w+)(\[\d+\])? = (?<value>[^;]+);", RegexOptions.Singleline)]
    private static partial Regex Constant();
}
