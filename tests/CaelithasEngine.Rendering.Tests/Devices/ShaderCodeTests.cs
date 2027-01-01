using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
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
    internal const long NoiseProbeScratch = 48_896;

    // The faults as the driver wrote them (26.12.1), and a read as it has to be. Those without the instructions' bits are written by hand in its form: a 0 on
    // one path of an if, right on both, a 0 that no thread reads through, two pointers' halves, a half as an offset, a loop, and numbers. Then scalar loads: through
    // half of another pointer, 0, the driver's own tables, which are right, and a pointer with such a table's high half. Last, a way to memory the reader doesn't know.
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
        	global_load_dword v4, v44, s[2:3] offset:144 ;  dc308090 0402002c
        """,
        null)]
    [InlineData(
        """
        	v_cmp_gt_f32_e32 vcc_lo, 0, v2
        	s_and_saveexec_b32 s13, vcc_lo
        	s_cbranch_execz _L18
        	v_mov_b32_e32 v32, 0
        	v_mov_b32_e32 v33, 0
        _L18:
        	s_andn2_b32 exec_lo, s13, exec_lo
        	v_mov_b32_e32 v32, s10
        	v_mov_b32_e32 v33, s11
        	s_mov_b32 exec_lo, s13
        	global_load_dwordx4 v[37:40], v[32:33], off offset:112
        """,
        "11: global_load_dwordx4 v[37:40], v[32:33], off offset:112 reads near address 0 on one path")]
    [InlineData(
        """
        	v_cmp_gt_f32_e32 vcc_lo, 0, v2
        	s_and_saveexec_b32 s13, vcc_lo
        	s_cbranch_execz _L18
        	v_mov_b32_e32 v32, s4
        	v_mov_b32_e32 v33, s5
        _L18:
        	s_andn2_b32 exec_lo, s13, exec_lo
        	v_mov_b32_e32 v32, s10
        	v_mov_b32_e32 v33, s11
        	s_mov_b32 exec_lo, s13
        	global_load_dwordx4 v[37:40], v[32:33], off offset:112
        """,
        null)]
    [InlineData(
        """
        	s_mov_b64 s[12:13], exec
        	v_mov_b32_e32 v33, 0
        	v_cmpx_gt_f32_e32 0, v2
        	s_cbranch_execz _L20
        	global_load_dwordx2 v[32:33], v1, s[10:11] offset:96
        	global_load_dword v5, v[32:33], off
        _L20:
        	s_mov_b64 exec, s[12:13]
        	v_mov_b32_e32 v7, v33
        """,
        null)]
    [InlineData(
        """
        	s_load_dwordx4 s[4:7], s[0:1], 0x10
        	v_mov_b32_e32 v8, s4
        	v_mov_b32_e32 v9, s7
        	global_store_dword v[8:9], v3, off
        """,
        "4: global_store_dword v[8:9], v3, off reads or writes through half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[2:3], s[0:1], 0x7c
        	v_mov_b32_e32 v13, s2
        	global_load_dword v4, v13, s[2:3] offset:144
        """,
        "3: global_load_dword v4, v13, s[2:3] offset:144 reads or writes through half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[2:3], s[0:1], 0x7c
        	v_mov_b32_e32 v8, s2
        	v_mov_b32_e32 v9, s3
        	s_mov_b32 s12, exec_lo
        _L10:
        	v_readfirstlane_b32 s4, v8
        	v_readfirstlane_b32 s5, v9
        	v_cmpx_eq_u32_e64 s4, v8
        	global_load_dwordx2 v[8:9], v1, s[4:5] offset:8
        	s_andn2_wrexec_b32 s12, s12
        	s_cbranch_execnz _L10
        	s_endpgm
        """,
        null)]
    [InlineData(
        """
        	v_mul_f32_e32 v8, v1, v2
        	v_mul_f32_e32 v9, v1, v3
        	global_load_dword v4, v[8:9], off
        """,
        "3: global_load_dword v4, v[8:9], off can't be followed")]
    [InlineData(
        """
        	s_load_dwordx4 s[4:7], s[0:1], 0x10
        	s_mov_b32 s5, s7
        	s_load_dwordx2 s[8:9], s[4:5], null
        """,
        "3: s_load_dwordx2 s[8:9], s[4:5], null reads or writes through half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	s_mov_b32 s5, 0
        	s_load_dword s8, s[4:5], 0x10
        """,
        "3: s_load_dword s8, s[4:5], 0x10 reads near address 0")]
    [InlineData(
        """
        	s_getpc_b64 s[8:9]
        	s_mov_b32 s1, s9
        	s_load_dword s8, s[0:1], 0x40
        	s_load_dwordx8 s[16:23], s[8:9], null
        """,
        null)]
    [InlineData(
        """
        	s_getpc_b64 s[8:9]
        	s_mov_b32 s1, s9
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	s_mov_b32 s5, s9
        	s_load_dword s6, s[4:5], null
        """,
        "5: s_load_dword s6, s[4:5], null reads or writes through half of another pointer")]
    [InlineData(
        """
        	scratch_store_dword off, v0, s12
        	scratch_load_dword v2, v26, off
        	scratch_load_dword v3, v27, off
        	global_load_dword v1, v[2:3], off
        """,
        "4: global_load_dword v1, v[2:3], off can't be followed")]
    [InlineData(
        """
        	flat_load_dword v1, v[2:3]
        """,
        "1: flat_load_dword v1, v[2:3] can't be followed")]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	v_writelane_b32 v37, s4, 7
        	v_writelane_b32 v37, s5, 8
        	s_mov_b64 s[4:5], 0
        	v_readlane_b32 s2, v37, 7
        	v_readlane_b32 s3, v37, 8
        	global_store_dword v32, v88, s[2:3]
        """,
        null)]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	v_writelane_b32 v37, s4, 7
        	v_writelane_b32 v37, s4, 8
        	v_readlane_b32 s2, v37, 7
        	v_readlane_b32 s3, v37, 8
        	global_store_dword v32, v88, s[2:3]
        """,
        "6: global_store_dword v32, v88, s[2:3] reads or writes through half of another pointer")]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	v_writelane_b32 v37, s4, 7
        	v_writelane_b32 v37, s5, 8
        	v_mov_b32_e32 v37, 0
        	v_readlane_b32 s2, v37, 7
        	v_readlane_b32 s3, v37, 8
        	global_store_dword v32, v88, s[2:3]
        """,
        "7: global_store_dword v32, v88, s[2:3] can't be followed")]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	s_add_u32 s24, s4, s24
        	s_mul_i32 s60, s6, 0x140
        	s_addc_u32 s25, s5, 0
        	global_load_dword v28, v19, s[24:25]
        """,
        null)]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	s_add_u32 s24, s4, s24
        	s_cmp_eq_u32 s6, 0
        	s_addc_u32 s25, s5, 0
        	global_load_dword v28, v19, s[24:25]
        """,
        "5: global_load_dword v28, v19, s[24:25] reads or writes through half of another pointer")]
    [InlineData(
        """
        	s_movk_i32 s9, 0x1
        	s_load_dwordx8 s[16:23], s[8:9], 0x40
        """,
        null)]
    [InlineData(
        """
        	s_load_dwordx2 s[4:5], s[0:1], 0x7c
        	s_movk_i32 s5, 0x1
        	s_load_dwordx8 s[16:23], s[4:5], 0x40
        """,
        "3: s_load_dwordx8 s[16:23], s[4:5], 0x40")]
    [InlineData(
        """
        	s_movk_i32 s9, 0x0
        	s_load_dwordx8 s[16:23], s[8:9], 0x40
        """,
        "2: s_load_dwordx8 s[16:23], s[8:9], 0x40 reads near address 0")]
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
        var recording = new PipelineRecording();
        var code = new ShaderCode { CompilesOnly = true, Attached = recording.Attach };
        using var folder = new TemporaryFolder();
        using var host = Start(folder, code);
        var extras = MakePipelines(host);

        Assert.All(code.Modules, module => Assert.Equal(1, module.EntryPoints));

        // So the test below reads the machine code of all of them on an AMD GPU. What is missing here: let Renderer.MakeEveryPipeline make it. A shader
        // linked with each Shading Preset counts once: what doesn't depend on the preset is made from the first one's alone.
        var made = code.Modules.Select(module => module.Hash).ToHashSet();
        var shaders = EngineShaders.Compile(folder.Combine("cache"));
        var missing = shaders
            .SelectMany(shader => shader.Layout.EntryPoints, (shader, entry) => (shader, entry))
            .GroupBy(s => $"{s.shader.Request.Module} {s.entry.Name} {string.Join(' ', s.shader.Request.Defines)}".TrimEnd())
            .Where(entry => !entry.Any(s => made.Contains(Convert.ToHexString(SHA256.HashData(EngineShaders.Alone(s.shader, s.entry).Span)))))
            .Select(entry => entry.Key)
            .ToList();
        Assert.True(missing.Count == 0, $"No pipeline used:\n{string.Join('\n', missing)}");

        // Written down for a machine with AMD's driver (NullDeviceTests), and whole: this device makes all of them again from the recording alone.
        var extraHashes = Stages(extras).Select(stage => stage.Hash).Distinct().ToList();
        var (written, count, forms) = (PipelineRecording.WithExtras(recording.ToArray(), extraHashes), recording.Count, new List<string>());
        var (pipelines, stages, refused) = PipelineRecording.Replay(written, host.Game.Rendering.Gpu.Device, forms.Add);
        TestContext.Current.TestOutputHelper?.WriteLine($"{pipelines} pipelines of {stages} stages recorded, {written.Length >> 20} MiB:\n{string.Join('\n', forms)}");
        Assert.Empty(refused);
        Assert.Equal(count, pipelines);

        // The noise probe takes the form that the GPU offers, and an AMD GPU offers what CI's software renderer doesn't. So its other form goes into the file unmade here.
        var probes = Stages(EngineShaders.CompileNoiseProbe(folder.Combine("cache")).Where(shader => shader.Layout.EntryPoints[0].Name == "probeMain")).ToList();
        var taken = probes.Single(form => made.Contains(form.Hash));
        written = PipelineRecording.WithForm(written, taken.Hash, probes.Single(form => form.Hash != taken.Hash).Spirv.Span);
        Assert.Equal(stages + 1, PipelineRecording.StagesOf(written).Count);
        var output = Path.Combine(ArtifactsFolder(), "pipelines", "pipelines.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllBytes(output, written);

        // A pass makes another form of its shaders by a constant. One that only ever has one value here is a form that nobody made.
        var files = Stages(shaders.Concat(EngineShaders.CompileNoiseProbe(folder.Combine("cache"))).Concat(extras)).DistinctBy(stage => stage.Hash).ToDictionary(stage => stage.Hash);
        var strangers = PipelineRecording.StagesOf(written).Count(stage => !files.ContainsKey(stage.Module));
        Assert.True(strangers == 0, $"{strangers} stages have a shader that neither EngineShaders nor MakePipelines names.");
        var single = PipelineRecording.StagesOf(written)
            .SelectMany(stage => SpecializationConstants(files[stage.Module].Spirv.Span), (stage, constant) =>
                (File: files[stage.Module].Module, constant.Id, Value: stage.Constants.GetValueOrDefault(constant.Id, constant.Default)))
            .GroupBy(used => (used.File, used.Id), used => used.Value)
            .Where(values => values.Distinct().Count() < 2)
            .Select(values => $"{values.Key.File}, constant {values.Key.Id}: only {values.First()}")
            .ToList();
        Assert.True(single.Count == 0, $"Let Renderer.MakeEveryPipeline make the other forms too:\n{string.Join('\n', single)}");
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
    }

    // The ids of a module's 32-bit specialization constants and what each is when a pipeline leaves it out.
    private static List<(int Id, uint Default)> SpecializationConstants(ReadOnlySpan<byte> spirv)
    {
        const uint opSpecConstant = 50;
        const uint opDecorate = 71;
        const uint specId = 1;
        var words = MemoryMarshal.Cast<byte, uint>(spirv);
        var ids = new Dictionary<uint, int>();
        var found = new List<(int, uint)>();
        for (var at = 5; at < words.Length; at += (int)(words[at] >> 16))
        {
            if ((words[at] & 0xFFFF) == opDecorate && words[at + 2] == specId)
            {
                ids.Add(words[at + 1], (int)words[at + 3]);
            }
            else if ((words[at] & 0xFFFF) == opSpecConstant && ids.TryGetValue(words[at + 2], out var id))
            {
                found.Add((id, words[at + 3]));
            }
        }

        return found;
    }

    private static string ArtifactsFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && folder.Name != "artifacts")
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? Path.GetTempPath();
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

    private static IEnumerable<(AssetName Module, ReadOnlyMemory<byte> Spirv, string Hash)> Stages(IEnumerable<CompiledShader> shaders) =>
        shaders.SelectMany(shader => shader.Layout.EntryPoints, (shader, entry) => (shader.Request.Module, Spirv: EngineShaders.Alone(shader, entry)))
            .Select(stage => (stage.Module, stage.Spirv, Convert.ToHexString(SHA256.HashData(stage.Spirv.Span))));

    // Every pipeline of the engine, and a reader of the gust map, which whoever bends or blows will be; a renderer's start makes the rest.
    // Returns the shaders of tests among them, which no list of the engine's names.
    private static IReadOnlyList<CompiledShader> MakePipelines(TestHost host)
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
        var gusts = GustMapGpuTests.Compile(host.Game.Assets.Cache);
        GustMapGpuTests.Destroy(renderer.Gpu, GustMapGpuTests.MakePipeline(renderer.Gpu, gusts));
        return [gusts];
    }

    private sealed class NoUi : IUiSource
    {
        public void Build(IUiRecorder recorder)
        {
        }
    }
}
