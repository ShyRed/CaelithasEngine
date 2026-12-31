using System.Security.Cryptography;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Tests.Shaders;

namespace CaelithasEngine.Rendering.Tests.Devices;

/// <summary>Reads what AMD's driver makes of every pipeline of the engine, with no chip (docs/design/gpu-tests.md, "New shaders on an AMD GPU").</summary>
/// <remarks>
/// AMD's Windows driver offers a null device when its process was started with <c>AMDVLK_NULL_GPU</c>: it compiles, tells its machine code and draws nothing. It loads
/// AMD's driver all the same, so it runs only when a person asks for it by name, never with the other tests.
/// </remarks>
public sealed unsafe class NullDeviceTests
{
    [Fact(Explicit = true)]
    [Trait("Category", "LocalGpu")]
    [Trait("Category", "Gpu")]
    public void Every_pipeline_of_the_engine_has_right_addresses_on_AMDs_null_device()
    {
        // The driver and the loader read them when the process starts, so setting them here would come too late.
        var wanted = Set("AMDVLK_NULL_GPU");
        Assert.True(wanted != "ALL", "AMDVLK_NULL_GPU must name one null device.");
        Assert.Equal("*amd*", Set("VK_LOADER_DRIVERS_SELECT"));
        Assert.Equal("~all~", Set("VK_LOADER_LAYERS_DISABLE"));
        var output = Set("SHADER_CODE");
        var recording = File.ReadAllBytes(Set("PIPELINES"));

        // On the processor, before anything of Vulkan is loaded: the recording is of the very shaders that are checked out here.
        using var folder = new TemporaryFolder();
        var here = EngineShaders.Compile(folder.Combine("cache")).Concat(EngineShaders.CompileNoiseProbe(folder.Combine("cache")))
            .SelectMany(shader => shader.Layout.EntryPoints, (shader, entry) => Convert.ToHexString(SHA256.HashData(EngineShaders.Alone(shader, entry).Span)))
            .ToHashSet();
        var strange = PipelineRecording.ModulesOf(recording).Count(module => !here.Contains(module));
        Assert.True(strange == 0, $"{strange} shaders of the recording aren't those of this checkout: record it again.");
        Directory.CreateDirectory(output);
        var report = Path.Combine(output, "report.txt");
        Say($"the recording is of this checkout's shaders, {wanted} is wanted, no Vulkan yet");
        if (Environment.GetEnvironmentVariable("PIPELINES_DRY") is { Length: > 0 })
        {
            return;
        }

        var name = stackalloc byte[] { (byte)'n', (byte)'u', (byte)'l', (byte)'l', 0 };
        var instance = Vulkan.CreateInstance(new Instance.CreateInfo
        {
            AppInfo = new VkApplicationInfo { ApplicationName = name, EngineName = name, ApiVersion = (int)VulkanHelpers.Api.VERSION_1_3 },
            EnabledExtensions = new HashSet<string>(StringComparer.Ordinal),
            EnabledLayers = new HashSet<string>(StringComparer.Ordinal),
        });

        // A null device names itself as the variable does, a real card by its product. Nothing is made on anything else.
        var names = instance.PhysicalDevices.ToArray().Select(device => VulkanDeviceInfo.GetDeviceName(device.GetProperties())).ToArray();
        Say($"devices: {string.Join(" | ", names)}");
        Assert.True(names.Length == 1 && names[0] == wanted, $"Stopped before a device was made: the driver offers {string.Join(" | ", names)}, not only {wanted}.");
        var physical = instance.PhysicalDevices[0];
        Say($"driver: {DeviceQuery.Driver(physical)}, version 0x{physical.GetProperties().DriverVersion:X}");
        Assert.True(physical.SupportsExtension("VK_AMD_shader_info"u8), "The null device tells no machine code.");

        // Each stage is saved and read right after its pipeline, so that a driver that falls over leaves everything before it.
        var code = new ShaderCode { CompilesOnly = true };
        var device = CreateDevice(physical);
        code.Attach(device, hasExtension: true);
        var (read, found) = (0, new List<string>());
        var (pipelines, stages, refused) = PipelineRecording.Replay(recording, device, pipeline =>
        {
            ReadStages();
            File.AppendAllText(report, $"{pipeline}\n");
        });
        ReadStages();
        Say($"done: {pipelines} pipelines, {read} of {stages} stages told, {refused.Count} refused, {found.Count} findings, {code.Refused} submits");
        refused.ForEach(Say);
        Assert.Empty(refused);
        Assert.Equal(stages, read);
        Assert.True(found.Count == 0, string.Join('\n', found));

        void ReadStages()
        {
            var all = code.Stages;
            for (; read < all.Length; read++)
            {
                var stage = all[read];
                File.WriteAllText(Path.Combine(output, $"{read:D3} {stage.Name}.isa"), stage.Text);
                var faults = AmdMachineCode.Faults(stage.Text).Select(fault => $"{read:D3} {stage.Name}, line {fault}").ToList();
                if (stage.ScratchBytes is not (0 or ShaderCodeTests.NoiseProbeScratch))
                {
                    faults.Add($"{read:D3} {stage.Name} spills {stage.ScratchBytes} bytes");
                }

                faults.ForEach(Say);
                found.AddRange(faults);
            }
        }

        void Say(string line)
        {
            File.AppendAllText(report, line + "\n");
            TestContext.Current.TestOutputHelper?.WriteLine(line);
        }
    }

    private static string Set(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : throw new InvalidOperationException($"{variable} must be set before the process starts.");

    // With what the engine's shaders need of a device (GpuDevice), but no queue where there is none: nothing is ever submitted.
    private static Device CreateDevice(PhysicalDevice physical)
    {
        var v13 = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true, ShaderDemoteToHelperInvocation = true };
        var v12 = new VkPhysicalDeviceVulkan12Features
        {
            Next = &v13,
            TimelineSemaphore = true,
            BufferDeviceAddress = true,
            RuntimeDescriptorArray = true,
            DescriptorBindingPartiallyBound = true,
            DescriptorBindingSampledImageUpdateAfterBind = true,
            DescriptorBindingStorageImageUpdateAfterBind = true,
            DescriptorBindingStorageBufferUpdateAfterBind = true,
            DrawIndirectCount = true,
            ShaderSampledImageArrayNonUniformIndexing = true,
        };
        var v11 = new VkPhysicalDeviceVulkan11Features { Next = &v12, Multiview = true, ShaderDrawParameters = true };
        var features = new VkPhysicalDeviceFeatures2 { Next = &v11 };
        features.Features.MultiDrawIndirect = true;
        features.Features.DrawIndirectFirstInstance = true;
        features.Features.SamplerAnisotropy = true;
        features.Features.ShaderInt64 = true;
        features.Features.TextureCompressionBC = true;
        features.Features.ImageCubeArray = true;
        features.Features.FillModeNonSolid = true;
        features.Features.DepthClamp = true;

        var priority = 1f;
        var queue = new VkDeviceQueueCreateInfo { QueueFamilyIndex = 0, QueueCount = 1, QueuePriorities = &priority };
        return physical.CreateDevice(new Device.CreateInfo
        {
            Extensions = new HashSet<string>(StringComparer.Ordinal) { ShaderCode.Extension },
            QueueCreateInfos = new ReadOnlySpan<VkDeviceQueueCreateInfo>(&queue, physical.GetQueueFamilyProperties_Count() > 0 ? 1 : 0),
            Next = &features,
        });
    }
}
