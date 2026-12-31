using System.Security.Cryptography;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Tests.Shaders;
using CaelithasEngine.Rendering.Tests.Views;
using CaelithasEngine.Rendering.Ui;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Rendering.Tests.Devices;

// AMD's shader compiler has left out or mixed up device addresses, which lost the device or drew nonsense, where every other GPU was right.
// Its machine code shows that before anything is drawn.
public sealed class ShaderCodeTests
{
    // What the start-up noise probe spills, in bytes. It has since it was made, and works.
    private const long NoiseProbeScratch = 48_896;

    // The faults as the driver wrote them (26.12.1), and a read as it has to be.
    [Theory]
    [InlineData(
        """
        	v_mov_b32_e32 v14, 0                    ;  7e1c0280
        	v_mad_u32_u16 v12, v11, 0x1a0, 0        ;  d773000c 0201ff0b 000001a0
        	v_add_nc_u32_e32 v13, 0x98, v12         ;  4a1a18ff 00000098
        	global_load_dword v12, v[13:14], off    ;  dc308000 0c7d000d
        """,
        "4: global_load_dword v12, v[13:14], off reads near address 0")]
    [InlineData(
        """
        	s_load_dwordx2 s[2:3], s[0:1], 0x7c     ;  f4040080 fa00007c
        	v_add_co_u32 v69, vcc_lo, v44, s2       ;  d70f6a45 0000052c
        	v_add_co_ci_u32_e64 v70, vcc_lo, v45, 0, vcc_lo ;  d5286a46 01a9012d
        	global_load_dword v12, v[69:70], off    ;  dc308000 0c7d0045
        """,
        "2: v_add_co_u32 v69, vcc_lo, v44, s2 adds half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[2:3], s[0:1], 0x7c     ;  f4040080 fa00007c
        	s_add_u32 s6, s2, 0x470                 ;  8006ff02 00000470
        	v_add_co_u32 v29, vcc_lo, v44, s6       ;  d70f6a1d 00000d2c
        	v_add_co_ci_u32_e64 v30, vcc_lo, v45, 0, vcc_lo ;  d5286a1e 01a9012d
        """,
        "3: v_add_co_u32 v29, vcc_lo, v44, s6 adds half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[2:3], s[0:1], 0x7c     ;  f4040080 fa00007c
        	v_mov_b32_e32 v14, 0                    ;  7e1c0280
        	v_add_co_u32 v13, vcc_lo, v44, s2       ;  d70f6a0d 0000052c
        	v_add_co_ci_u32_e64 v14, vcc_lo, 0, s3, vcc_lo ;  d5286a0e 01a80680
        	global_load_dword v12, v[13:14], off    ;  dc308000 0c7d000d
        	global_load_dword v4, v13, s[2:3] offset:144 ;  dc308090 0402000d
        """,
        null)]
    public void A_wrong_device_address_is_found_in_the_machine_code_and_a_right_one_is_not(string code, string? fault)
    {
        var found = AmdMachineCode.Faults(code);

        Assert.Equal(fault is null ? 0 : 1, found.Count);
        Assert.StartsWith(fault ?? "", found.FirstOrDefault() ?? "", StringComparison.Ordinal);
    }

    // AMD's compiler loses device addresses in a module that holds other entry points too (docs/research/amd-shader-compiler.md). Every GPU gets the same modules.
    [Fact]
    [Trait("Category", "Gpu")]
    public void Every_entry_point_of_the_engine_reaches_Vulkan_in_a_module_of_its_own()
    {
        var code = new ShaderCode { CompilesOnly = true };
        using var folder = new TemporaryFolder();
        using var host = Start(folder, code);
        MakePipelines(host);

        Assert.All(code.Modules, module => Assert.Equal(1, module.EntryPoints));

        // So the test below reads the machine code of all of them on an AMD GPU. What is missing here: let Renderer.MakeEveryPipeline make it. A shader
        // linked with each Shading Preset counts once: what doesn't depend on the preset is made from the first one's alone.
        var made = code.Modules.Select(module => module.Hash).ToHashSet();
        var missing = EngineShaders.Compile(folder.Combine("cache"))
            .SelectMany(shader => shader.Layout.EntryPoints, (shader, entry) => (shader, entry))
            .GroupBy(s => $"{s.shader.Request.Module} {s.entry.Name} {string.Join(' ', s.shader.Request.Defines)}".TrimEnd())
            .Where(entry => !entry.Any(s => made.Contains(Convert.ToHexString(SHA256.HashData(EngineShaders.Alone(s.shader, s.entry).Span)))))
            .Select(entry => entry.Key)
            .ToList();
        Assert.True(missing.Count == 0, $"No pipeline used:\n{string.Join('\n', missing)}");
    }

    // Run it on an AMD GPU before a new or changed shader draws there for the first time: the GPU does no work here, so nothing can lose the device.
    // SHADER_CODE names a folder for the machine code. LocalGpu: only AMD's driver tells it.
    [Fact]
    [Trait("Category", "Gpu")]
    [Trait("Category", "LocalGpu")]
    public void No_pipeline_reads_from_a_wrong_address_or_spills_on_an_AMD_GPU()
    {
        var code = new ShaderCode { CompilesOnly = true };
        using var folder = new TemporaryFolder();
        using var host = Start(folder, code);
        var renderer = host.Game.Rendering;
        Assert.SkipUnless(code.IsSupported, $"{renderer.Gpu.Info.Name} has no {ShaderCode.Extension}: hide the other drivers with VK_LOADER_DRIVERS_SELECT=\"*amd*\".");

        MakePipelines(host);
        var stages = code.Stages;
        if (Environment.GetEnvironmentVariable("SHADER_CODE") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            for (var i = 0; i < stages.Length; i++)
            {
                File.WriteAllText(Path.Combine(output, $"{i:D3} {stages[i].Name}.isa"), stages[i].Text);
            }
        }

        var faults = stages.SelectMany(stage => AmdMachineCode.Faults(stage.Text).Select(fault => $"{stage.Name}, line {fault}"))
            .Concat(stages.Where(stage => stage.ScratchBytes is not (0 or NoiseProbeScratch)).Select(stage => $"{stage.Name} spills {stage.ScratchBytes} bytes"))
            .ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine($"{stages.Length} stages on {renderer.Gpu.Info.Name}, at most {stages.Max(stage => stage.VectorRegisters)} vector registers; {code.Refused} submits refused");
        Assert.True(faults.Length == 0, string.Join('\n', faults));
        Assert.Contains(stages, stage => stage.Name.StartsWith("texturedFragment 0=1 1=1 2=1 3=1 4=1", StringComparison.Ordinal));
        Assert.Contains(stages, stage => stage.Name.StartsWith("placeParticles", StringComparison.Ordinal));

        // Grass, all of it in every preset; its Interaction Field is one of the "main" stages. Then leaves (vertex kind 1): shaded, before that, and their shadow.
        string[] made =
        [
            "grassTiles", "grassDispatch", "grassBlades", "grassDraws", "grassCards", "grassPress", "bladeFragment", "bladePrepass", "cardFragment", "cardPrepass",
            "gustProbe", "meshFragment 0=1", "prepassFragment 0=1", "prepassFragmentFaded 0=1", "prepassFragmentMasked 0=1", "shadowFragmentMasked 0=1",
        ];
        Assert.All(made, name => Assert.Contains(stages, stage => stage.Name.StartsWith(name, StringComparison.Ordinal)));
    }

    private static TestHost Start(TemporaryFolder folder, ShaderCode code) => TestHost.Start(builder => builder
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
        .UseRendering(new RenderingOptions
        {
            NoBrutalSplash = "Engine test, not distributed",
            MainWindow = new WindowOptions { Title = nameof(ShaderCodeTests), Size = new int2(64, 48) },
            ShaderCode = code,
        }));

    // Every pipeline of the engine, and a reader of the gust map, which whoever bends or blows will be; a renderer's start makes the rest.
    private static void MakePipelines(TestHost host)
    {
        var renderer = host.Game.Rendering;
        var place = new UniversePosition(new ReferenceFrames().Root, default);
        renderer.AddView(new Camera { Position = place });
        renderer.AddAtmosphere(AtmosphereDesc.Earth, place);
        renderer.AddGrass(place);
        renderer.AddEffect(EffectRecipes.Torch, place);
        renderer.AddUi(new NoUi());
        renderer.AutoExposure = new AutoExposure();
        renderer.PostEffects = renderer.PostEffects with { LocalExposureHighlights = 0.5f };
        renderer.Settings = renderer.Settings with { TemporalAa = true, LocalExposure = true, Mist = MistQuality.High };
        renderer.MakeEveryPipeline();
        GustMapGpuTests.Destroy(renderer.Gpu, GustMapGpuTests.MakePipeline(renderer.Gpu, GustMapGpuTests.Compile(host.Game.Assets.Cache)));
    }

    private sealed class NoUi : IUiSource
    {
        public void Build(IUiRecorder recorder)
        {
        }
    }
}
