using CaelithasEngine.Bench.Benchmarks;

namespace CaelithasEngine.Bench;

/// <summary>Every benchmark the tool knows, in the order the report lists them.</summary>
internal static class BenchmarkCatalog
{
    /// <summary>Creates the benchmarks. Each call returns new instances.</summary>
    public static Benchmark[] Create() =>
    [
        new JobGraphChain(),
        new JobGraphWaves(),
        new EcsQuery(),
        new EmptyTick(),
        new AssetCacheHit(),
        new StreamingRead1GiB(),
        new GenerationRequest64(),
        new PacksOpenCpack(),
        new PacksOpenZip(),
        new PacksReadCpack(),
        new PacksReadZip(),
        new ShaderColdStart(),
        new ShaderWarmStart(),
        new ImGuiDemoFrame(),
        new UiMenuFrame(),
        new UiPromptsFrame(),
        new UiNewContext(),
        new UiSkinLoad(),
        new FrameConversionTick(perEntity: false),
        new FrameConversionTick(perEntity: true),
        new SurfaceSelect20Levels(terrain: true),
        new SurfaceSelect20Levels(terrain: false),
        new SurfaceSelectMoving(),
        new SurfaceSelectAfterTeleport(),
        new SurfaceBuildChunk(),
        new SurfaceTerrainBounds(),
        .. BodyMapReads.All(),
        .. BodyBakeWhole.All(),
        new ScatterForestNode(corner: false),
        new ScatterForestNode(corner: true),
        new GrassFieldNode(place: false),
        new GrassFieldNode(place: true),
        .. NoiseSample.All(),
        .. LeafGenerate.All(),
        .. MaterialGenerate.All(),
        .. BarkGenerate.All(),
        .. TwigGenerate.All(),
        .. TwigRung.All(),
        .. RockGenerate.All(),
        .. SmallFloraGenerate.All(),
        .. TreeGenerate.All(),
        new KeplerSolve(),
        new OrbitPositions(),
        new RiseSearchOnce(),
        new StarSystemGenerate(pinned: false),
        new StarSystemGenerate(pinned: true),
        new GalaxySkyQuery(jump: false),
        new GalaxySkyQuery(jump: true),
        new GalaxySkyQuery(jump: false, inner: true),
        new GalaxySectorGenerate(),
        .. MathFunctions.All(),
        .. AtmosphereTable.All(),
    ];
}
