using System.Diagnostics.CodeAnalysis;
using System.Text;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// A cold start's shaders: eight permutations of five modules (mesh, tonemap, blur, UI and a shared import) compiled
/// by Slang on the default number of workers, each worker creating and releasing its own Slang global session. The
/// Asset Cache is in rebuild mode, so every start compiles and writes, as a first start does.
/// </summary>
internal sealed class ShaderColdStart : Benchmark
{
    private ShaderBench? _bench;

    public override string Name => "Shaders.ColdStart";

    public override void Setup(BenchContext context) => _bench = new ShaderBench(AssetCacheMode.Rebuild);

    public override void Invoke() => _bench!.Start(expectCacheHits: false);

    public override void Dispose()
    {
        _bench?.Dispose();
        base.Dispose();
    }
}

/// <summary>
/// A warm start's shaders: the same eight permutations read from the Asset Cache, two reads each (the include list,
/// then the SPIR-V and layout) plus hashing every source file. Slang's native library loads once for its version, but
/// no global session is created.
/// </summary>
internal sealed class ShaderWarmStart : Benchmark
{
    private ShaderBench? _bench;

    public override string Name => "Shaders.WarmStart";

    public override void Setup(BenchContext context)
    {
        _bench = new ShaderBench(AssetCacheMode.Normal);
        _bench.Start(expectCacheHits: false);
    }

    public override void Invoke() => _bench!.Start(expectCacheHits: true);

    public override void Dispose()
    {
        _bench?.Dispose();
        base.Dispose();
    }
}

// The eight permutations, their sources and a cache folder of their own on the machine's temporary folder: compare
// runs on one machine only.
internal sealed class ShaderBench : IDisposable
{
    private static readonly ShaderRequest[] Requests =
    [
        new("shaders/mesh.slang", "vs", "fs"),
        new("shaders/mesh.slang", "vs", "fs") { Defines = [new("ALPHA_TEST", "1")] },
        new("shaders/tonemap.slang", "vs", "fs") { Defines = [new("OUTPUT", "0")] },
        new("shaders/tonemap.slang", "vs", "fs") { Defines = [new("OUTPUT", "1")] },
        new("shaders/tonemap.slang", "vs", "fs") { Defines = [new("OUTPUT", "2")] },
        new("shaders/blur.slang", "main") { Defines = [new("RADIUS", "4")] },
        new("shaders/blur.slang", "main") { Defines = [new("RADIUS", "8")] },
        new("shaders/ui.slang", "vs", "fs"),
    ];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "caelithas-bench", Guid.NewGuid().ToString("N"));
    private readonly AssetCache _cache;
    private readonly IAssetSource _source = new ShaderFiles();

    public ShaderBench(AssetCacheMode mode) =>
        _cache = new AssetCache(new AssetCacheOptions { Directory = _folder, Mode = mode }, NullLogger.Instance, TimeProvider.System);

    public IReadOnlyList<CompiledShader>? Last { get; private set; }

    public void Start(bool expectCacheHits)
    {
        var compiler = new ShaderCompiler([_source], _cache, NullLogger.Instance);
        Last = compiler.CompileAll(Requests);
        foreach (var shader in Last)
        {
            if (!shader.Succeeded || shader.FromCache != expectCacheHits)
            {
                throw new InvalidOperationException(
                    $"The benchmark's shader {shader.Request} {(shader.Succeeded ? "came from the wrong place" : "failed")}: {shader.Diagnostics}");
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Left to the system's temporary-folder cleanup.
        }
    }

    private sealed class ShaderFiles : IAssetSource
    {
        private static readonly Dictionary<string, byte[]> Files = new(StringComparer.Ordinal)
        {
            ["shaders/lib/common.slang"] = Encoding.UTF8.GetBytes("""
                module common;
                public float luminance(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
                public float3 srgbToLinear(float3 c) { return select(c <= 0.04045, c / 12.92, pow((c + 0.055) / 1.055, 2.4)); }
                public struct FullscreenOut { public float4 pos : SV_Position; public float2 uv : TEXCOORD; };
                public FullscreenOut fullscreen(uint id)
                {
                    FullscreenOut o;
                    o.uv = float2((id << 1) & 2, id & 2);
                    o.pos = float4(o.uv * 2 - 1, 0, 1);
                    return o;
                }
                """),
            ["shaders/mesh.slang"] = Encoding.UTF8.GetBytes("""
                import lib.common;
                struct VIn { float3 pos : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD; };
                struct VOut { float4 pos : SV_Position; float3 normal : NORMAL; float2 uv : TEXCOORD; };
                [[vk::push_constant]] cbuffer Push { float4x4 viewProjection; float4x4 model; };
                Texture2D albedo;
                SamplerState linear;
                [shader("vertex")] VOut vs(VIn v)
                {
                    VOut o;
                    o.pos = mul(viewProjection, mul(model, float4(v.pos, 1)));
                    o.normal = mul((float3x3)model, v.normal);
                    o.uv = v.uv;
                    return o;
                }
                [shader("fragment")] float4 fs(VOut i) : SV_Target
                {
                    float4 c = albedo.Sample(linear, i.uv);
                #if ALPHA_TEST
                    if (c.a < 0.5) discard;
                #endif
                    float light = saturate(dot(normalize(i.normal), normalize(float3(0.3, 1, 0.2))));
                    return float4(srgbToLinear(c.rgb) * (0.1 + light), c.a);
                }
                """),
            ["shaders/tonemap.slang"] = Encoding.UTF8.GetBytes("""
                import lib.common;
                Texture2D scene;
                SamplerState point;
                [[vk::push_constant]] cbuffer Push { float exposure; float paperWhite; };
                [shader("vertex")] FullscreenOut vs(uint id : SV_VertexID) { return fullscreen(id); }
                float3 pq(float3 c)
                {
                    float3 p = pow(c / 10000, 0.1593017578125);
                    return pow((0.8359375 + 18.8515625 * p) / (1 + 18.6875 * p), 78.84375);
                }
                [shader("fragment")] float4 fs(FullscreenOut i) : SV_Target
                {
                    float3 c = scene.Sample(point, i.uv).rgb * exposure;
                    c = c / (1 + luminance(c));
                #if OUTPUT == 1
                    c = pq(c * paperWhite);
                #elif OUTPUT == 2
                    c = c * paperWhite / 80;
                #endif
                    return float4(c, 1);
                }
                """),
            ["shaders/blur.slang"] = Encoding.UTF8.GetBytes("""
                Texture2D<float4> source;
                RWTexture2D<float4> target;
                [shader("compute")] [numthreads(8, 8, 1)]
                void main(uint3 id : SV_DispatchThreadID)
                {
                    float4 sum = 0;
                    for (int x = -RADIUS; x <= RADIUS; x++)
                        sum += source.Load(int3(int2(id.xy) + int2(x, 0), 0));
                    target[id.xy] = sum / (2 * RADIUS + 1);
                }
                """),
            ["shaders/ui.slang"] = Encoding.UTF8.GetBytes("""
                struct VIn { float2 pos : POSITION; float2 uv : TEXCOORD; float4 colour : COLOR; };
                struct VOut { float4 pos : SV_Position; float2 uv : TEXCOORD; float4 colour : COLOR; };
                [[vk::push_constant]] cbuffer Push { float2 scale; float2 offset; };
                Texture2D font;
                SamplerState linear;
                [shader("vertex")] VOut vs(VIn v)
                {
                    VOut o;
                    o.pos = float4(v.pos * scale + offset, 0, 1);
                    o.uv = v.uv;
                    o.colour = v.colour;
                    return o;
                }
                [shader("fragment")] float4 fs(VOut i) : SV_Target { return i.colour * font.Sample(linear, i.uv); }
                """),
        };

        public string Description => "the benchmark's shader files";

        public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes) => Files.TryGetValue(name.Value, out bytes);

        public IEnumerable<AssetName> List() => Files.Keys.Select(AssetName.Parse);
    }
}
