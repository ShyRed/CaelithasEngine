using System.Buffers.Binary;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Pipelines;

// The device's VkPipelineCache, started from the blob a clean exit of a build with the same shaders stored in the Asset Cache, checked by
// PipelineCacheBlob before the driver sees it, and stored again at the next clean exit (shader-pipeline.md).
internal sealed unsafe partial class PipelineCache : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly AssetCache _cache;
    private readonly GpuIdentity _identity;
    private readonly IReadOnlyList<CompiledShader> _shaders;
    private readonly ILogger _logger;
    private bool _disposed;

    public PipelineCache(GpuDevice gpu, AssetCache cache, IReadOnlyList<CompiledShader> shaders, ILogger logger)
    {
        _gpu = gpu;
        _cache = cache;
        _shaders = shaders;
        _logger = logger;
        var properties = gpu.Physical.GetProperties();
        Span<byte> uuid = stackalloc byte[16];
        for (var i = 0; i < uuid.Length; i++)
        {
            uuid[i] = properties.PipelineCacheUUID[i];
        }

        _identity = new GpuIdentity((uint)properties.VendorID, (uint)properties.DeviceID, (uint)properties.DriverVersion, uuid);

        LoadedBytes = PipelineCacheBlob.TryLoad(cache, _identity, shaders, out var data) ? data.Length : 0;
        fixed (byte* initial = data)
        {
            var info = new VkPipelineCacheCreateInfo { InitialDataSize = (nuint)LoadedBytes, InitialData = initial };
            VkPipelineCache handle;
            GpuDevice.Check(gpu.Device.PInvoke.vkCreatePipelineCache.Invoke(gpu.Device.Handle, &info, null, &handle), "vkCreatePipelineCache");
            Handle = handle;
        }

        LogLoaded(logger, LoadedBytes);
    }

    public VkPipelineCache Handle { get; }

    // The size of the stored driver data the cache started from; 0 when it started empty.
    public int LoadedBytes { get; }

    // Stores the driver's data for the next start. Call at a clean exit, on the main thread.
    public void Save()
    {
        ref var table = ref _gpu.Device.PInvoke;
        nuint size = 0;
        GpuDevice.Check(table.vkGetPipelineCacheData.Invoke(_gpu.Device.Handle, Handle, &size, null), "vkGetPipelineCacheData");
        if (size > (nuint)PipelineCacheBlob.MaxDriverBytes)
        {
            // This runs at a clean exit, which must not fail for a cache. What was stored before stays.
            LogTooLarge(_logger, (long)size);
            return;
        }

        var data = new byte[(int)size];
        fixed (byte* bytes = data)
        {
            GpuDevice.Check(table.vkGetPipelineCacheData.Invoke(_gpu.Device.Handle, Handle, &size, bytes), "vkGetPipelineCacheData");
        }

        // Lavapipe (Mesa 26.2) writes its 32-byte header but reports 20 bytes written, so its data could never pass
        // PipelineCacheBlob's check: store nothing rather than a blob every start would reject.
        if (size < 32 || BinaryPrimitives.ReadUInt32LittleEndian(data) > size)
        {
            LogShort(_logger, (int)size);
            return;
        }

        PipelineCacheBlob.Save(_cache, _identity, _shaders, data.AsSpan(0, (int)size));
        LogSaved(_logger, (int)size);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gpu.Device.PInvoke.vkDestroyPipelineCache.Invoke(_gpu.Device.Handle, Handle, null);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline cache started from {Bytes} stored bytes")]
    private static partial void LogLoaded(ILogger logger, int bytes);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Pipeline cache stored, {Bytes} bytes")]
    private static partial void LogSaved(ILogger logger, int bytes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline cache not stored: the driver reported {Bytes} bytes, fewer than its own header")]
    private static partial void LogShort(ILogger logger, int bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pipeline cache not stored: its {Bytes} bytes are more than one entry of the Asset Cache holds")]
    private static partial void LogTooLarge(ILogger logger, long bytes);
}
