using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Devices;

/// <summary>How to create the <see cref="GpuDevice"/>.</summary>
public sealed record GpuOptions
{
    /// <summary>Whether to run under the Khronos validation layer, with synchronization validation, when it is installed.</summary>
    public bool Validation { get; init; }

    /// <summary>Part of the name of the device to prefer, ignoring case, such as "RTX"; empty for the best device.</summary>
    public string PreferredDevice { get; init; } = "";

    /// <summary>
    /// Part of the name of the device to render with, ignoring case, such as "Radeon"; empty for none. Unlike
    /// <see cref="PreferredDevice"/>, it never falls back: creation fails, naming every device, when no acceptable device's
    /// name contains it. It wins over <see cref="PreferredDevice"/>.
    /// </summary>
    public string RequiredDevice { get; init; } = "";

    /// <summary>The app's name, as drivers and tools see it.</summary>
    public string AppName { get; init; } = "CaelithasEngine";

    /// <summary>Whether uploads may use a transfer-only queue when the device has one. False forces the graphics queue, the path a device with one queue family takes.</summary>
    public bool TransferQueue { get; init; } = true;

    /// <summary>Whether the GPU notes which pass it is at and the driver is asked about a device loss, on a device that can (<see cref="DeviceFeatures.BufferMarkers"/>, <see cref="DeviceFeatures.DeviceFault"/>).</summary>
    public bool TraceDeviceLoss { get; init; } = true;

    /// <summary>How long anything waits for the GPU before the device counts as lost; null for <see cref="DefaultWaitLimit"/>.</summary>
    public TimeSpan? WaitLimit { get; init; }

    /// <summary>The limit where none is set: 60 s on a software renderer (<see cref="DeviceKind.Cpu"/>), which may take that long, and 10 s on every other device.</summary>
    /// <remarks>Windows resets a GPU that makes no progress for 2 s, so no Frame that will ever finish takes 10.</remarks>
    public static TimeSpan DefaultWaitLimit(DeviceKind kind) => TimeSpan.FromSeconds(kind == DeviceKind.Cpu ? 60 : 10);

    // Collects what an AMD driver makes of every pipeline; null, as always but in a test, for nothing.
    internal ShaderCode? ShaderCode { get; init; }
}

/// <summary>The Vulkan instance, the chosen device, its graphics queue and its memory allocator.</summary>
/// <remarks>
/// <para>
/// One per app, created on the main thread, which owns it and every <see cref="Swapchain"/> it makes. The device comes
/// from <see cref="DeviceChoice"/>; a machine with no acceptable device fails with every device's gap in the message.
/// One graphics queue that can present to the first window serves everything until async compute (M3), except uploads,
/// which use a transfer-only queue when the device has one (<see cref="HasTransferQueue"/>).
/// </para>
/// <para>
/// With <see cref="GpuOptions.Validation"/>, the Khronos layer runs with synchronization validation, and its errors are
/// logged and counted in <see cref="ValidationErrorCount"/>, so tests and Scripted Runs can demand zero.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var gpu = GpuDevice.Create(platform, window, new GpuOptions { Validation = true }, logger);
/// using var swapchain = gpu.CreateSwapchain(window, HdrMode.Auto);
/// </code>
/// </example>
public sealed unsafe partial class GpuDevice : IDisposable
{
    private const string ValidationLayer = "VK_LAYER_KHRONOS_validation";

    // What the engine calls once a device of this process is lost, with what is known of it: an Action<string> in AppContext's data.
    // The engine's own GPU tests end their process there. By name and not by type, so that it needs no reference to this package.
    private const string LostHook = "CaelithasEngine.GpuLost";

    // A wait is made in parts this long, and the limit counts the parts: while the computer sleeps or a debugger holds the process
    // the driver's clock may run on, and that takes one part instead of the whole limit.
    private const long WaitPartNanoseconds = 1_000_000_000;

    // The empty instances that keep the layers loaded, without and with the validation layer (KeepLayersLoaded).
    private static readonly Instance?[] Kept = new Instance?[2];

    private readonly ILogger _logger;
    private readonly ValidationLog? _validation;
    private readonly VkDebugUtilsMessengerEXT _messenger;
    private readonly int _deviceLocalHeaps;
    private (IWindow Window, VkSurfaceKHR Surface)? _firstSurface;
    private volatile bool _lost;
    private readonly long _waitNanoseconds;

    // One for each queue, for WaitIdle.
    private readonly VkFence[] _idle = [];
    private RunLog? _runLog;
    private bool _disposed;
    private readonly VkBuffer _zeroBuffer;
    private readonly VmaAllocation _zeroMemory;

    private GpuDevice(
        Instance instance, ValidationLog? validation, VkDebugUtilsMessengerEXT messenger, ILogger logger,
        PhysicalDevice physical, DeviceInfo info, int queueFamily, IWindow window, VkSurfaceKHR surface, string? swapchainMaintenance, GpuOptions options)
    {
        Instance = instance;
        _validation = validation;
        _messenger = messenger;
        _logger = logger;
        Physical = physical;
        Info = info;
        QueueFamily = queueFamily;
        _firstSurface = (window, surface);
        WaitLimit = options.WaitLimit ?? GpuOptions.DefaultWaitLimit(info.Kind);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(WaitLimit, TimeSpan.Zero, nameof(options));
        _waitNanoseconds = Math.Min(WaitLimit.Ticks, long.MaxValue / 100) * 100;

        var optional = info.Features & (DeviceFeatures.HdrMetadata | DeviceFeatures.SwapchainMaintenance1 | DeviceFeatures.TextureCompressionBc | DeviceFeatures.ImageCubeArray | DeviceFeatures.FillModeNonSolid | DeviceFeatures.DepthClamp | DeviceFeatures.SeparateDepthStencilLayouts | DeviceFeatures.DualSourceBlend);
        if (options.TraceDeviceLoss)
        {
            optional |= info.Features & (DeviceFeatures.BufferMarkers | DeviceFeatures.DeviceFault);

            // Only the marks use it: the allocator leaves such memory alone unless it is told of it.
            optional |= (info.Features & DeviceFeatures.BufferMarkers) != 0 ? info.Features & DeviceFeatures.DeviceCoherentMemory : 0;
        }

        EnabledFeatures = DeviceChoice.Required | optional;
        var granularityHeight = 1;
        TransferFamily = options.TransferQueue ? DeviceQuery.TransferFamily(physical, queueFamily, out granularityHeight) : -1;
        TransferGranularityHeight = granularityHeight;
        var limits = physical.GetProperties().Limits;
        // Vulkan's limits are uint32, which the bindings expose as signed ints: 0xFFFFFFFF ("no limit") would read as -1.
        MaxImageDimension2D = (int)Math.Min((uint)limits.MaxImageDimension2D, int.MaxValue);
        MaxImageDimensionCube = (int)Math.Min((uint)limits.MaxImageDimensionCube, int.MaxValue);
        MaxImageArrayLayers = (int)Math.Min((uint)limits.MaxImageArrayLayers, int.MaxValue);
        var readsCode = options.ShaderCode is not null && physical.SupportsExtension("VK_AMD_shader_info"u8);
        Device = CreateDevice(physical, queueFamily, TransferFamily, optional, swapchainMaintenance, readsCode);
        options.ShaderCode?.Attach(Device, readsCode);
        try
        {
            Queue = Device.GetQueue(queueFamily, 0);
            TransferQueue = TransferFamily >= 0 ? Device.GetQueue(TransferFamily, 0) : Queue;
            if ((optional & DeviceFeatures.BufferMarkers) != 0)
            {
                Marks = new GpuMarks(Device, physical.GetMemoryProperties(), queueFamily, TransferFamily, (optional & DeviceFeatures.DeviceCoherentMemory) != 0);
            }

            _idle = new VkFence[TransferFamily >= 0 ? 2 : 1];
            for (var i = 0; i < _idle.Length; i++)
            {
                _idle[i] = Device.CreateFence(new VkFenceCreateInfo(), null);
            }

            Allocator = Device.CreateVmaAllocator(new VmaAllocatorCreateInfo
            {
                Flags = VmaAllocatorCreateFlags.ExtMemoryBudgetBit | VmaAllocatorCreateFlags.BufferDeviceAddressBit,
                PhysicalDevice = physical.Handle,
                Device = Device.Handle,
                Instance = instance.Handle,
                VulkanApiVersion = (uint)VulkanHelpers.Api.VERSION_1_3,
            });
            (_zeroBuffer, _zeroMemory) = CreateZeroBuffer(out var zeros);
            Zeros = Clear(zeros);
        }
        catch
        {
            // Create destroys the surface and the instance. What was made last goes first; destroying what was never made is a no-op.
            DestroyAllocator();
            DestroyIdleFences();
            Marks?.Dispose();
            Device.Dispose();
            throw;
        }

        var memory = physical.GetMemoryProperties();
        for (var i = 0; i < memory.MemoryHeapCount; i++)
        {
            if ((memory.MemoryHeaps[i].Flags & VkMemoryHeapFlags.DeviceLocalBit) != 0)
            {
                _deviceLocalHeaps |= 1 << i;
            }
        }
    }

    /// <summary>What the chosen device offers.</summary>
    public DeviceInfo Info { get; }

    /// <summary>The features enabled on the device: every required one, and the optional ones it offers.</summary>
    public DeviceFeatures EnabledFeatures { get; }

    // The address of ZeroBytes of zeros, for an address in a record or push constants when there is nothing it could point at: a number or a flag says so,
    // never a 0 in its place. A shader's branch that keeps from a null address isn't enough, as AMD's compiler may read through it before the branch
    // (docs/design/rendering.md).
    // - No shader writes here. What one writes gets the real buffer, or Scratch.
    // - Such an early read comes with the index the shader worked out, however large. So this is only for reads that end within ZeroBytes; where a real
    //   buffer of that size exists, hand that over.
    // - A record that holds addresses itself is never read from here: its own would be 0.
    internal ulong Zeros { get; }

    internal const int ZeroBytes = 64 * 1024;

    // The address of ScratchBytes for an address that a shader writes, where no code of that shader comes to the write. A write that comes all the same
    // spoils nothing that anybody reads. What it holds isn't known, and nothing may rest on it.
    internal ulong Scratch => Zeros + ZeroBytes;

    internal const int ScratchBytes = 256;

    // Whether an address is null: also one that an offset was added to, where no buffer is. No device has memory in the first 64 KB.
    internal static bool IsNull(ulong address) => address < NullBytes;

    private const ulong NullBytes = 64 * 1024;

    /// <summary>Whether the validation layer runs.</summary>
    public bool IsValidating => _validation is not null;

    /// <summary>How many errors the validation layer reported, synchronization hazards included.</summary>
    public int ValidationErrorCount => _validation?.Errors ?? 0;

    /// <summary>Whether the device is lost: a submit, present, acquire or wait returned <c>VK_ERROR_DEVICE_LOST</c>, or the GPU did not finish its work within <see cref="WaitLimit"/>.</summary>
    /// <remarks>
    /// Nothing signals on a lost device, and some drivers never return from an unbounded wait on one, so every later
    /// wait is skipped: the next Frame throws, and disposing destroys the objects without waiting for the GPU.
    /// If the environment variable <c>CAELITHAS_GPU_LOST_MARK</c> names a file, the loss is written there at once, and
    /// <see cref="Create"/> fails with that variable while the file is there. Then the engine calls the
    /// <c>Action&lt;string&gt;</c> in <see cref="AppContext"/>'s data under <c>CaelithasEngine.GpuLost</c>, if there is one, with
    /// what is known of the loss, on the thread that saw it.
    /// </remarks>
    public bool IsLost => _lost;

    /// <summary>How long anything waits for the GPU before the device counts as lost (<see cref="GpuOptions.WaitLimit"/>).</summary>
    public TimeSpan WaitLimit { get; }

    internal Instance Instance { get; }

    // What an upscaler plug-in records with (Renderer.AddUpscaler): the raw handles and the loader's vkGetInstanceProcAddr.
    internal UpscalerDevice UpscalerDevice => new(
        (nint)Instance.Handle.VkHandle, (nint)Physical.Handle.VkHandle, (nint)Device.Handle.VkHandle, (nint)Vulkan.GetInstanceProcAddr.Invoke, EnabledFeatures);

    internal PhysicalDevice Physical { get; }

    internal Device Device { get; }

    internal Queue Queue { get; }

    internal int QueueFamily { get; }

    /// <summary>Whether uploads go through a queue of their own, a transfer-only family, rather than the graphics queue.</summary>
    public bool HasTransferQueue => TransferFamily >= 0;

    // The transfer-only family, or -1 when uploads use the graphics queue; then TransferQueue is Queue.
    internal int TransferFamily { get; }

    internal Queue TransferQueue { get; }

    // minImageTransferGranularity.height of the transfer family, in BC blocks: 1 on the graphics queue.
    internal int TransferGranularityHeight { get; }

    // The device's limits on the images textures create.
    internal int MaxImageDimension2D { get; }

    internal int MaxImageDimensionCube { get; }

    internal int MaxImageArrayLayers { get; }

    internal VmaAllocator Allocator { get; }

    // Where the GPU is, for a Crash Report; null on a device without markers, or when the game wants none.
    internal GpuMarks? Marks { get; }

    /// <summary>Creates the instance, makes <paramref name="window"/>'s surface and chooses a device that can present to it.</summary>
    /// <param name="platform">The platform, for the instance extensions its surfaces need.</param>
    /// <param name="window">The main window: the chosen device must present to it.</param>
    /// <param name="options">Validation and the preferred device.</param>
    /// <param name="logger">Receives the device choice and validation messages.</param>
    /// <exception cref="NotSupportedException">No device is acceptable; the message names each one's gap.</exception>
    /// <exception cref="InvalidOperationException">Vulkan or the platform failed, or an earlier run left the mark of a lost GPU (<see cref="IsLost"/>); the message says how.</exception>
    public static GpuDevice Create(IPlatform platform, IWindow window, GpuOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        if (GpuLostMark.Refusal() is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        var available = InstanceExtensions(default);
        var extensions = new HashSet<string>(platform.VulkanInstanceExtensions, StringComparer.Ordinal);
        foreach (var name in (ReadOnlySpan<string>)["VK_EXT_swapchain_colorspace", "VK_KHR_get_surface_capabilities2"])
        {
            if (available.Contains(name))
            {
                extensions.Add(name);
            }
        }

        // Present fences need the surface maintenance extension of the same family as the device's swapchain one, and
        // the device is not chosen yet: enable both families the instance offers.
        var surfaceMaintenanceKhr = available.Contains("VK_KHR_surface_maintenance1");
        var surfaceMaintenanceExt = available.Contains("VK_EXT_surface_maintenance1");
        if (surfaceMaintenanceKhr)
        {
            extensions.Add("VK_KHR_surface_maintenance1");
        }

        if (surfaceMaintenanceExt)
        {
            extensions.Add("VK_EXT_surface_maintenance1");
        }

        var layers = new HashSet<string>(StringComparer.Ordinal);
        ValidationLog? validation = null;
        var syncValidation = false;
        if (options.Validation && VulkanHelpers.Validation.IsSupported)
        {
            layers.Add(ValidationLayer);
            extensions.Add("VK_EXT_debug_utils");
            syncValidation = InstanceExtensions("VK_LAYER_KHRONOS_validation\0"u8).Contains("VK_EXT_validation_features");
            if (syncValidation)
            {
                extensions.Add("VK_EXT_validation_features");
            }

            validation = new ValidationLog(logger);
        }
        else if (options.Validation)
        {
            LogNoValidationLayer(logger);
        }

        var appName = Marshal.StringToCoTaskMemUTF8(options.AppName);
        var userData = validation is null ? default : GCHandle.Alloc(validation);
        try
        {
            var messengerInfo = MessengerInfo(userData);
            var enables = stackalloc VkValidationFeatureEnableEXT[1];
            enables[0] = VkValidationFeatureEnableEXT.SynchronizationValidationEXT;
            var features = new VkValidationFeaturesEXT { EnabledValidationFeatureCount = 1, EnabledValidationFeatures = enables };
            if (syncValidation)
            {
                messengerInfo.Next = &features;
            }

            var instance = Vulkan.CreateInstance(new Instance.CreateInfo
            {
                AppInfo = new VkApplicationInfo
                {
                    ApplicationName = (byte*)appName,
                    EngineName = (byte*)appName,
                    ApiVersion = (int)VulkanHelpers.Api.VERSION_1_3,
                },
                EnabledExtensions = extensions,
                EnabledLayers = layers,
                Next = validation is null ? null : &messengerInfo,
            });

            var messenger = default(VkDebugUtilsMessengerEXT);
            var surface = default(VkSurfaceKHR);
            var hasSurface = false;
            try
            {
                if (validation is not null)
                {
                    messengerInfo.Next = null;
                    var result = instance.PInvoke.vkCreateDebugUtilsMessengerEXT.Invoke(instance.Handle, &messengerInfo, null, &messenger);
                    Check(result, "vkCreateDebugUtilsMessengerEXT");
                    validation.Handle = userData;
                    userData = default;
                }

                surface = new VkSurfaceKHR(window.CreateVulkanSurface(instance.Handle.VkHandle));
                hasSurface = true;
                var devices = new DeviceInfo[instance.PhysicalDevices.Length];
                var families = new int[devices.Length];
                for (var i = 0; i < devices.Length; i++)
                {
                    devices[i] = DeviceQuery.Read(instance.PhysicalDevices[i], surface, out families[i]);
                }

                var required = options.RequiredDevice;
                var chosen = string.IsNullOrWhiteSpace(required) ? DeviceChoice.Choose(devices, options.PreferredDevice) : DeviceChoice.Find(devices, required);
                if (chosen < 0)
                {
                    throw new NotSupportedException(string.IsNullOrWhiteSpace(required) ? NoDeviceMessage(devices) : NoMatchMessage(devices, required));
                }

                for (var i = 0; i < devices.Length; i++)
                {
                    if (i != chosen && DeviceChoice.Gap(devices[i]) is { } gap)
                    {
                        LogRejected(logger, devices[i].Name, gap);
                    }
                }

                var info = devices[chosen];
                var physical = instance.PhysicalDevices[chosen];
                var maintenance = SwapchainMaintenance(physical, surfaceMaintenanceKhr, surfaceMaintenanceExt);
                if (maintenance is null)
                {
                    info = info with { Features = info.Features & ~DeviceFeatures.SwapchainMaintenance1 };
                }

                var gpu = new GpuDevice(instance, validation, messenger, logger, physical, info, families[chosen], window, surface, maintenance, options);
                var version = info.ApiVersion.ToString(3);
                var validationState = validation is null ? "off" : syncValidation ? "on, with synchronization validation" : "on, without synchronization validation";
                var uploads = gpu.HasTransferQueue ? $"transfer queue family {gpu.TransferFamily} (granularity height {gpu.TransferGranularityHeight})" : "the graphics queue";
                LogChosen(logger, info.Name, info.Kind, version, info.DeviceLocalBytes >> 20, gpu.EnabledFeatures, uploads, validationState);
                return gpu;
            }
            catch
            {
                if (hasSurface)
                {
                    instance.DestroySurfaceKHR(surface, null);
                }

                // Destroying a messenger that was never created is a no-op: its handle is still null.
                DestroyInstance(instance, messenger, validation);
                throw;
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(appName);
            if (userData.IsAllocated)
            {
                userData.Free();
            }
        }
    }

    /// <summary>Reads how much device-local memory is used and allowed now.</summary>
    /// <remarks>Allocates nothing, so a Frame may call it; the numbers change only as often as the driver refreshes them.</remarks>
    public GpuMemoryBudget MemoryBudget()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Span<VmaBudget> budgets = stackalloc VmaBudget[16];
        budgets.Clear();
        Allocator.GetHeapBudgets(budgets);
        ulong used = 0, budget = 0;
        for (var i = 0; i < budgets.Length; i++)
        {
            if ((_deviceLocalHeaps & (1 << i)) != 0)
            {
                used += budgets[i].Usage;
                budget += budgets[i].Budget;
            }
        }

        return new GpuMemoryBudget(used, budget);
    }

    /// <summary>Creates the swapchain of <paramref name="window"/>, in the best format the surface offers for <paramref name="mode"/>.</summary>
    /// <remarks>One swapchain per window. Dispose it before the window, and before this device.</remarks>
    /// <exception cref="NotSupportedException">The device cannot present to this window.</exception>
    public Swapchain CreateSwapchain(IWindow window, HdrMode mode)
    {
        ArgumentNullException.ThrowIfNull(window);
        ObjectDisposedException.ThrowIf(_disposed, this);
        VkSurfaceKHR surface;
        if (_firstSurface is { } first && ReferenceEquals(first.Window, window))
        {
            surface = first.Surface;
            _firstSurface = null;
        }
        else
        {
            surface = new VkSurfaceKHR(window.CreateVulkanSurface(Instance.Handle.VkHandle));
            if (!Physical.GetSurfaceSupportKHR(QueueFamily, surface))
            {
                Instance.DestroySurfaceKHR(surface, null);
                throw new NotSupportedException($"{Info.Name} cannot present to this window from its graphics queue.");
            }
        }

        return new Swapchain(this, window, surface, mode, _logger);
    }

    /// <summary>Waits for the GPU, unless the device is lost, then destroys the allocator, the device and the instance.</summary>
    /// <remarks>The process's first device leaves an empty instance behind until the process ends, and so does the first with validation: an overlay can crash the next device otherwise.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        WaitIdle();
        if (_firstSurface is { } first)
        {
            Instance.DestroySurfaceKHR(first.Surface, null);
        }

        DestroyAllocator();
        DestroyIdleFences();
        Marks?.Dispose();
        Device.Dispose();
        DestroyInstance(Instance, _messenger, _validation);
        if (_validation is { Errors: > 0 } validation)
        {
            LogValidationTotal(_logger, validation.Errors);
        }
    }

    // Under validation, that a record handed to a shader has no null address and none of the zeros' that it writes. Costs a comparison without.
    [HotPath]
    internal void CheckAddresses<T>(in T record)
        where T : unmanaged, IAddressRecord
    {
        if (IsValidating)
        {
            ThrowIfWrongAddress(record, Zeros);
        }
    }

    internal static void ThrowIfWrongAddress<T>(in T record, ulong zeros)
        where T : unmanaged, IAddressRecord
    {
        if (record.WrongAddress(zeros) is { } field)
        {
            throw new InvalidOperationException($"{typeof(T)}.{field} is a null address, which some GPU drivers read whatever branch the shader puts before it, or the zeros that all share though a shader writes there. Give it a real buffer, or GpuDevice.Zeros or Scratch, and a flag or a count that says there is nothing.");
        }
    }

    private (VkBuffer Buffer, VmaAllocation Memory) CreateZeroBuffer(out VmaAllocationInfo allocated)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(ZeroBytes + ScratchBytes),
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit };
        Check(Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out allocated), "vmaCreateBuffer");
        return (buffer, memory);
    }

    // Fills the zeros, once their buffer has its owner, and returns their address.
    private ulong Clear(in VmaAllocationInfo zeros)
    {
        NativeMemory.Clear(zeros.PMappedData, ZeroBytes + ScratchBytes);
        Check(Allocator.FlushAllocation(_zeroMemory, default, (Brutal.ByteSize)(ZeroBytes + ScratchBytes)), "vmaFlushAllocation");
        return Unsafe.BitCast<VkDeviceAddress, ulong>(Device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = _zeroBuffer }));
    }

    private void DestroyAllocator()
    {
        if (Allocator is not { } allocator)
        {
            return;
        }

        if (!_zeroBuffer.IsNull())
        {
            allocator.DestroyBuffer(_zeroBuffer, _zeroMemory);
        }

        Device.DestroyVmaAllocator(allocator);
    }

    internal static void Check(VkResult result, string call)
    {
        if (result != VkResult.Success)
        {
            throw new InvalidOperationException($"{call} failed with {result}.");
        }
    }

    // Check for a call that can lose the device: a lost device is recorded first, so later waits skip.
    internal void CheckDevice(VkResult result, string call)
    {
        if (result == VkResult.ErrorDeviceLost)
        {
            MarkLost(call);
            throw new InvalidOperationException($"{call} failed with {result}: the GPU device {Info.Name} was lost.");
        }

        Check(result, call);
    }

    // Tells the run's log which GPU and driver this is, and from now on what the Frame asks of the driver.
    internal void ReportTo(RunLog log)
    {
        _runLog = log;
        log.SetFact("GPU", $"{Info.Name}, {Info.Kind}, {Info.DeviceLocalBytes >> 20} MiB, Vulkan {Info.ApiVersion}");
        log.SetFact("GPU driver", DeviceQuery.Driver(Physical));
    }

    // Names the driver call the main thread makes next, for a crash inside it.
    [HotPath]
    internal void Step(string call) => _runLog?.Frame.Detail(call);

    // Names work in the log before it is sent, and waits until the disk has the line: a GPU that takes the computer down with
    // it leaves only what the disk had. Milliseconds each, so for careful submits only.
    internal void Announce(string work, long number)
    {
        LogSending(_logger, work, number);
        _runLog?.FlushToDisk();
    }

    // Records the loss once, from whichever call saw it first. Then what the GPU left of its way there, and last the
    // driver's word on it: what is known so far is written by then, should the driver fail at the question. Vulkan allows
    // the question on a lost device only, not on one that has only stopped answering (hung).
    internal void MarkLost(string call, bool hung = false)
    {
        if (_lost)
        {
            return;
        }

        _lost = true;

        // First, before anything that may hang on such a GPU: whatever comes next must find it.
        var known = $"The GPU device {Info.Name} was lost, seen by {call}.";
        GpuLostMark.Leave(known);
        _runLog?.SetFact("GPU device lost", $"seen by {call}");
        LogLost(_logger, Info.Name, call);
        var more = "";
        if (Marks is { } marks)
        {
            more += Tell("GPU at the loss, by its own marks", marks.Describe());
        }

        if (!hung && (EnabledFeatures & DeviceFeatures.DeviceFault) != 0)
        {
            Step("vkGetDeviceFaultInfoEXT");
            more += Tell("GPU fault, by its driver", GpuFault.Read(Device));
        }

        if (more.Length > 0)
        {
            GpuLostMark.Leave(more.TrimStart());
        }

        // Last, as it may end the process.
        (AppContext.GetData(LostHook) as Action<string>)?.Invoke(known + more);
    }

    // SetFact also logs, but only into the Run Log. Returns it as a sentence more, empty for no value.
    private string Tell(string name, string value)
    {
        if (value.Length == 0)
        {
            return "";
        }

        _runLog?.SetFact(name, value);
        LogLossDetail(_logger, name, value);
        return $" {name}: {value}.";
    }

    // A lost device runs no Frame: the run ends with this instead of waiting for a GPU that never answers.
    internal void ThrowIfLost()
    {
        if (_lost)
        {
            throw new InvalidOperationException($"The GPU device {Info.Name} was lost; no Frame can run on it.");
        }
    }

    // Waits until every queue is idle, unless the device is lost: a lost device ends the wait instead of failing the caller,
    // which is mostly a Dispose. The next submit or Frame then throws. vkDeviceWaitIdle takes no limit, so a fence behind
    // everything each queue was given is waited for first; what is left for it then is the presents.
    internal void WaitIdle()
    {
        if (_lost || !WaitForQueues())
        {
            return;
        }

        var result = Device.PInvoke.vkDeviceWaitIdle.Invoke(Device.Handle);
        if (result == VkResult.ErrorDeviceLost)
        {
            MarkLost("vkDeviceWaitIdle");
            return;
        }

        Check(result, "vkDeviceWaitIdle");
    }

    // Whether everything both queues were given is done. An empty submit signals its fence behind all of it.
    private bool WaitForQueues()
    {
        for (var i = 0; i < _idle.Length; i++)
        {
            var queue = i == 0 ? Queue : TransferQueue;
            var result = Device.PInvoke.vkQueueSubmit2.Invoke(queue.Handle, 0, null, _idle[i]);
            if (result == VkResult.ErrorDeviceLost)
            {
                MarkLost("vkQueueSubmit2");
                return false;
            }

            if (result != VkResult.Success)
            {
                // Nothing to wait for by a fence, as on a device that refuses every submit (ShaderCode): vkDeviceWaitIdle alone then.
                return true;
            }

            if (!WaitForFences(_idle.AsSpan(i, 1), "vkWaitForFences for an idle queue"))
            {
                return false;
            }

            var fence = _idle[i];
            Check(Device.PInvoke.vkResetFences.Invoke(Device.Handle, 1, &fence), "vkResetFences");
        }

        return true;
    }

    private void DestroyIdleFences()
    {
        foreach (var fence in _idle)
        {
            Device.DestroyFence(fence, null);
        }
    }

    // Waits for the GPU's work behind every fence; false, without waiting, once the device is lost. A wait that returns
    // DEVICE_LOST marks the device lost. So does one that runs out of WaitLimit: a GPU that has not finished by then is hung, and
    // what comes after, teardown included, no longer waits for it.
    [HotPath]
    internal bool WaitForFences(ReadOnlySpan<VkFence> fences, string call)
    {
        if (WaitWithinLimit(fences, call))
        {
            return true;
        }

        if (!_lost)
        {
            MarkHung(call);
        }

        return false;
    }

    // Waits for every fence within WaitLimit; false when it ran out, which marks nothing, or the device is lost. For what the
    // window system signals, which may hold a hidden window's presents back while the GPU is well.
    [HotPath]
    internal bool WaitWithinLimit(ReadOnlySpan<VkFence> fences, string call)
    {
        if (_lost)
        {
            return false;
        }

        if (fences.IsEmpty)
        {
            return true;
        }

        var result = VkResult.Timeout;
        fixed (VkFence* first = fences)
        {
            for (var left = _waitNanoseconds; result == VkResult.Timeout && left > 0; left -= WaitPartNanoseconds)
            {
                result = Device.PInvoke.vkWaitForFences.Invoke(Device.Handle, fences.Length, first, true, (nint)Math.Min(left, WaitPartNanoseconds));
            }
        }

        switch (result)
        {
            case VkResult.Success:
                return true;
            case VkResult.ErrorDeviceLost:
                MarkLost(call);
                return false;
            case VkResult.Timeout:
                return false;
            default:
                Check(result, call);
                return true;
        }
    }

    // Acquires an image within WaitLimit. Running out says nothing about the GPU by itself: a compositor may hold the images of a
    // hidden window back, and then the result is Timeout, with the semaphore untouched. But if a Frame sent before isn't done
    // either (fences), the GPU hangs, and the device is lost.
    [HotPath]
    internal VkResult Acquire(VkSwapchainKHR swapchain, VkSemaphore signal, ReadOnlySpan<VkFence> fences, out int index)
    {
        var result = VkResult.Timeout;
        fixed (int* image = &index)
        fixed (VkFence* first = fences)
        {
            for (var left = _waitNanoseconds; result == VkResult.Timeout && left > 0; left -= WaitPartNanoseconds)
            {
                result = Device.PInvoke.vkAcquireNextImageKHR.Invoke(
                    Device.Handle, swapchain, (nint)Math.Min(left, WaitPartNanoseconds), signal, default, image);
            }

            if (result == VkResult.Timeout && Device.PInvoke.vkWaitForFences.Invoke(Device.Handle, fences.Length, first, true, 0) == VkResult.Timeout)
            {
                MarkHung("vkAcquireNextImageKHR");
                ThrowIfLost();
            }
        }

        return result;
    }

    private void MarkHung(string call) =>
        MarkLost(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{call}, which ran out after {WaitLimit.TotalSeconds:0.###} s"), hung: true);

    // The swapchain_maintenance1 extension to enable: KHR or EXT, whichever the device offers with its surface extension
    // on the instance; null when there is no such pair.
    private static string? SwapchainMaintenance(PhysicalDevice physical, bool surfaceKhr, bool surfaceExt)
    {
        if (surfaceKhr && physical.SupportsExtension("VK_KHR_swapchain_maintenance1"u8))
        {
            return "VK_KHR_swapchain_maintenance1";
        }

        return surfaceExt && physical.SupportsExtension("VK_EXT_swapchain_maintenance1"u8) ? "VK_EXT_swapchain_maintenance1" : null;
    }

    private static Device CreateDevice(PhysicalDevice physical, int family, int transferFamily, DeviceFeatures optional, string? maintenanceExtension, bool readsCode)
    {
        var extensions = new HashSet<string>(StringComparer.Ordinal) { "VK_KHR_swapchain", "VK_EXT_memory_budget" };
        if (readsCode)
        {
            extensions.Add(ShaderCode.Extension);
        }

        if ((optional & DeviceFeatures.HdrMetadata) != 0)
        {
            extensions.Add("VK_EXT_hdr_metadata");
        }

        if ((optional & DeviceFeatures.BufferMarkers) != 0)
        {
            extensions.Add("VK_AMD_buffer_marker");
        }

        // KHR and EXT swapchain_maintenance1 share their structure values; only the extension name differs.
        var maintenance = new VkPhysicalDeviceSwapchainMaintenance1FeaturesKHR { SwapchainMaintenance1 = true };
        // Demote to helper invocation is what Slang emits for discard (a Detail Level fade's dither); Vulkan 1.3
        // requires every device to support it.
        var v13 = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true, ShaderDemoteToHelperInvocation = true };
        if ((optional & DeviceFeatures.SwapchainMaintenance1) != 0 && maintenanceExtension is not null)
        {
            extensions.Add(maintenanceExtension);
            maintenance.Next = v13.Next;
            v13.Next = &maintenance;
        }

        var fault = new VkPhysicalDeviceFaultFeaturesEXT { DeviceFault = true };
        if ((optional & DeviceFeatures.DeviceFault) != 0)
        {
            extensions.Add("VK_EXT_device_fault");
            fault.Next = v13.Next;
            v13.Next = &fault;
        }

        var uncached = new VkPhysicalDeviceCoherentMemoryFeaturesAMD { DeviceCoherentMemory = true };
        if ((optional & DeviceFeatures.DeviceCoherentMemory) != 0)
        {
            extensions.Add("VK_AMD_device_coherent_memory");
            uncached.Next = v13.Next;
            v13.Next = &uncached;
        }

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
            SeparateDepthStencilLayouts = (optional & DeviceFeatures.SeparateDepthStencilLayouts) != 0,
        };
        var v11 = new VkPhysicalDeviceVulkan11Features { Next = &v12, Multiview = true, ShaderDrawParameters = true };
        var features = new VkPhysicalDeviceFeatures2 { Next = &v11 };
        features.Features.MultiDrawIndirect = true;
        features.Features.DrawIndirectFirstInstance = true;
        features.Features.SamplerAnisotropy = true;
        features.Features.ShaderInt64 = true;
        features.Features.TextureCompressionBC = (optional & DeviceFeatures.TextureCompressionBc) != 0;
        features.Features.ImageCubeArray = (optional & DeviceFeatures.ImageCubeArray) != 0;
        features.Features.FillModeNonSolid = (optional & DeviceFeatures.FillModeNonSolid) != 0;
        features.Features.DepthClamp = (optional & DeviceFeatures.DepthClamp) != 0;
        features.Features.DualSrcBlend = (optional & DeviceFeatures.DualSourceBlend) != 0;

        var priority = 1f;
        var queues = stackalloc VkDeviceQueueCreateInfo[2];
        queues[0] = new VkDeviceQueueCreateInfo { QueueFamilyIndex = family, QueueCount = 1, QueuePriorities = &priority };
        queues[1] = new VkDeviceQueueCreateInfo { QueueFamilyIndex = transferFamily, QueueCount = 1, QueuePriorities = &priority };
        return physical.CreateDevice(new Device.CreateInfo
        {
            Extensions = extensions,
            QueueCreateInfos = new ReadOnlySpan<VkDeviceQueueCreateInfo>(queues, transferFamily >= 0 ? 2 : 1),
            Next = &features,
        });
    }

    private static HashSet<string> InstanceExtensions(ReadOnlySpan<byte> layer)
    {
        var count = Vulkan.EnumerateInstanceExtensionProperties_Count(layer);
        var properties = new VkExtensionProperties[count];
        Vulkan.EnumerateInstanceExtensionProperties_Write(layer, properties);
        var names = new HashSet<string>(count, StringComparer.Ordinal);
        foreach (var property in properties)
        {
            names.Add(DeviceQuery.Text(property.ExtensionName));
        }

        return names;
    }

    private static VkDebugUtilsMessengerCreateInfoEXT MessengerInfo(GCHandle userData) => new()
    {
        MessageSeverity = VkDebugUtilsMessageSeverityFlagsEXT.WarningBitEXT | VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT,
        MessageType = VkDebugUtilsMessageTypeFlagsEXT.GeneralBitEXT | VkDebugUtilsMessageTypeFlagsEXT.ValidationBitEXT |
            VkDebugUtilsMessageTypeFlagsEXT.PerformanceBitEXT,
        // VkBool32 is a 32-bit integer: the callback returns uint, which UnmanagedCallersOnly allows.
        PfnUserCallback = new PfnVkDebugUtilsMessengerCallbackEXT(
            (delegate* unmanaged[Cdecl]<VkDebugUtilsMessageSeverityFlagsEXT, VkDebugUtilsMessageTypeFlagsEXT, VkDebugUtilsMessengerCallbackDataEXT*, void*, Brutal.Bool32>)
            (delegate* unmanaged[Cdecl]<VkDebugUtilsMessageSeverityFlagsEXT, VkDebugUtilsMessageTypeFlagsEXT, VkDebugUtilsMessengerCallbackDataEXT*, void*, uint>)&OnMessage),
        UserData = (void*)GCHandle.ToIntPtr(userData),
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint OnMessage(
        VkDebugUtilsMessageSeverityFlagsEXT severity, VkDebugUtilsMessageTypeFlagsEXT types,
        VkDebugUtilsMessengerCallbackDataEXT* data, void* userData)
    {
        if (userData != null && GCHandle.FromIntPtr((nint)userData).Target is ValidationLog log)
        {
            log.Report((severity & VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT) != 0, Marshal.PtrToStringUTF8((nint)data->Message) ?? "");
        }

        return 0;
    }

    private static void DestroyInstance(Instance instance, VkDebugUtilsMessengerEXT messenger, ValidationLog? validation)
    {
        if (validation is not null)
        {
            instance.PInvoke.vkDestroyDebugUtilsMessengerEXT.Invoke(instance.Handle, messenger, null);
        }

        KeepLayersLoaded(validation is not null);
        instance.Dispose();
        if (validation?.Handle is { IsAllocated: true } handle)
        {
            handle.Free();
        }
    }

    // Makes an empty instance, once a process for each set of layers, that lives until the process ends (#429). With the
    // last instance the Vulkan loader unloads every layer's library, and the next one may load it at another address. RTSS
    // (the overlay that comes with MSI Afterburner) patches those libraries and jumps to the old address then, so the
    // process's second renderer crashed at random. An instance of its own, so the renderer's is destroyed as always and the
    // validation layer still reports what was left alive.
    private static void KeepLayersLoaded(bool validating)
    {
        lock (Kept)
        {
            ref var kept = ref Kept[validating ? 1 : 0];
            if (kept is not null)
            {
                return;
            }

            try
            {
                kept = Vulkan.CreateInstance(new Instance.CreateInfo
                {
                    AppInfo = new VkApplicationInfo { ApiVersion = (int)VulkanHelpers.Api.VERSION_1_3 },
                    EnabledExtensions = [],
                    EnabledLayers = validating ? [ValidationLayer] : [],
                });
            }
            catch (VkResultError)
            {
                // Without it the next renderer runs as it would have anyway; this runs in a Dispose, or beside another failure.
            }
        }
    }

    private static string NoDeviceMessage(DeviceInfo[] devices)
    {
        var text = new StringBuilder("No Vulkan device can run CaelithasEngine.");
        if (devices.Length == 0)
        {
            text.Append(" Vulkan lists no device: install a GPU driver, or Mesa's lavapipe on a machine without a GPU.");
        }

        foreach (var device in devices)
        {
            text.Append(' ').Append(device.Name).Append(": ").Append(DeviceChoice.Gap(device)).Append('.');
        }

        return text.Append(" Update the GPU driver; rendering.md lists what the renderer requires.").ToString();
    }

    private static string NoMatchMessage(DeviceInfo[] devices, string required)
    {
        var text = new StringBuilder($"No acceptable Vulkan device's name contains '{required}', which RenderingOptions.RequiredDevice (--device) asked for.");
        if (devices.Length == 0)
        {
            text.Append(" Vulkan lists no device.");
        }

        foreach (var device in devices)
        {
            text.Append(' ').Append(device.Name).Append(": ").Append(DeviceChoice.Gap(device) ?? "acceptable").Append('.');
        }

        return text.ToString();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Rendering on {Device} ({Kind}, Vulkan {Version}, {MiB} MiB device-local), features {Features}, uploads on {Uploads}, validation {Validation}")]
    private static partial void LogChosen(ILogger logger, string device, DeviceKind kind, string version, ulong miB, DeviceFeatures features, string uploads, string validation);

    [LoggerMessage(Level = LogLevel.Information, Message = "Not rendering on {Device}: {Gap}")]
    private static partial void LogRejected(ILogger logger, string device, string gap);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Validation was asked for, but the Khronos validation layer is not installed; running without it")]
    private static partial void LogNoValidationLayer(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The GPU device {Device} was lost at {Call}; the run ends, and teardown no longer waits for the GPU")]
    private static partial void LogLost(ILogger logger, string device, string call);

    [LoggerMessage(Level = LogLevel.Information, Message = "Careful submits: sending {Work} of Frame {Number}")]
    private static partial void LogSending(ILogger logger, string work, long number);

    [LoggerMessage(Level = LogLevel.Critical, Message = "{Name}: {Value}")]
    private static partial void LogLossDetail(ILogger logger, string name, string value);

    [LoggerMessage(Level = LogLevel.Error, Message = "The validation layer reported {Count} errors in this run")]
    private static partial void LogValidationTotal(ILogger logger, int count);

    // Receives the validation layer's messages on whichever thread made the Vulkan call, and counts the errors.
    private sealed partial class ValidationLog(ILogger logger)
    {
        private int _errors;

        public GCHandle Handle { get; set; }

        public int Errors => Volatile.Read(ref _errors);

        public void Report(bool isError, string message)
        {
            if (isError)
            {
                Interlocked.Increment(ref _errors);
                LogError(logger, message);
            }
            else
            {
                LogWarning(logger, message);
            }
        }

        [LoggerMessage(Level = LogLevel.Error, Message = "Vulkan validation: {Message}")]
        private static partial void LogError(ILogger logger, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Vulkan validation: {Message}")]
        private static partial void LogWarning(ILogger logger, string message);
    }
}
