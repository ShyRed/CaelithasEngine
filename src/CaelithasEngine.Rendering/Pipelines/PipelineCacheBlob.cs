using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Pipelines;

/// <summary>The GPU and driver a pipeline cache belongs to, from <c>VkPhysicalDeviceProperties</c>.</summary>
/// <remarks>A driver's pipeline cache is only valid for the same values; any change starts an empty cache.</remarks>
public readonly record struct GpuIdentity
{
    /// <summary>Takes the identity from the device's properties.</summary>
    /// <param name="vendorId"><c>vendorID</c>.</param>
    /// <param name="deviceId"><c>deviceID</c>.</param>
    /// <param name="driverVersion"><c>driverVersion</c>, in the vendor's own encoding.</param>
    /// <param name="pipelineCacheUuid"><c>pipelineCacheUUID</c>: 16 bytes.</param>
    /// <exception cref="ArgumentException">The UUID is not 16 bytes.</exception>
    public GpuIdentity(uint vendorId, uint deviceId, uint driverVersion, ReadOnlySpan<byte> pipelineCacheUuid)
    {
        if (pipelineCacheUuid.Length != 16)
        {
            throw new ArgumentException($"A pipeline-cache UUID is 16 bytes, not {pipelineCacheUuid.Length}.", nameof(pipelineCacheUuid));
        }

        VendorId = vendorId;
        DeviceId = deviceId;
        DriverVersion = driverVersion;
        PipelineCacheUuid = BinaryPrimitives.ReadUInt128BigEndian(pipelineCacheUuid);
    }

    /// <summary>The PCI vendor id.</summary>
    public uint VendorId { get; init; }

    /// <summary>The vendor's device id.</summary>
    public uint DeviceId { get; init; }

    /// <summary>The driver version, in the vendor's own encoding.</summary>
    public uint DriverVersion { get; init; }

    /// <summary>The UUID's 16 bytes, first byte most significant.</summary>
    public UInt128 PipelineCacheUuid { get; init; }

    /// <summary>The process's pointer size in bytes: a 32-bit and a 64-bit build of one game don't share a cache.</summary>
    public int PointerSize { get; init; } = IntPtr.Size;

    /// <summary>The Asset Cache key of this GPU's pipeline cache for a build's shaders, in <see cref="AssetCacheSection.Gpu"/>.</summary>
    /// <remarks>
    /// Vulkan can add to a pipeline cache but take nothing out. So each set of shaders has a cache of its own, or the
    /// pipelines of every shader version there ever was would stay in it.
    /// </remarks>
    /// <param name="shaders">Every shader the build makes pipelines from, always in the same order.</param>
    public AssetCacheKey CacheKey(IReadOnlyList<CompiledShader> shaders)
    {
        ArgumentNullException.ThrowIfNull(shaders);
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Gpu, "vk-pipeline-cache", producerVersion: 2);
        Span<byte> uuid = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(uuid, PipelineCacheUuid);
        builder.Add(VendorId).Add(DeviceId).Add(DriverVersion).Add(PointerSize).AddBytes(uuid);
        foreach (var shader in shaders)
        {
            builder.AddBytes(shader.Spirv.Span);
        }

        return builder.Build();
    }
}

/// <summary>Wraps a driver's pipeline-cache data in our header, so a damaged or foreign blob never reaches the driver.</summary>
/// <remarks>
/// <para>
/// A foreign or damaged <c>VkPipelineCache</c> blob crashes some drivers, and the Vulkan spec doesn't say what a
/// driver does with one. So the data from <c>vkGetPipelineCacheData</c> is stored behind our own 80-byte header and
/// checked before <c>vkCreatePipelineCache</c> sees it. Any doubt starts an empty cache: a rebuild costs seconds once.
/// </para>
/// <para>
/// Header, little-endian: magic <c>CEPC</c>, format version (u16), header size (u16), pointer size, vendor, device,
/// driver version (u32 each), pipeline-cache UUID (16 bytes), data length (u64), SHA-256 of the data. The driver's own
/// <c>VkPipelineCacheHeaderVersionOne</c> must then match the same vendor, device and UUID.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var initialData = PipelineCacheBlob.TryLoad(game.Assets.Cache, gpu, shaders, out var data) ? data : [];
/// // ... vkCreatePipelineCache with initialData; at exit vkGetPipelineCacheData, then:
/// PipelineCacheBlob.Save(game.Assets.Cache, gpu, shaders, driverData);
/// </code>
/// </example>
public static class PipelineCacheBlob
{
    private const uint Magic = 0x43504543; // "CEPC", little-endian
    private const ushort FormatVersion = 1;
    private const int HeaderBytes = 80;
    private const int VulkanHeaderBytes = 32;
    private const uint VulkanHeaderVersionOne = 1;

    /// <summary>The most driver data that fits with our header into one array, about 2 GiB: more can't be stored.</summary>
    public static long MaxDriverBytes => Array.MaxLength - HeaderBytes;

    /// <summary>Puts our header in front of <paramref name="driverData"/>, for <paramref name="gpu"/>.</summary>
    public static byte[] Wrap(in GpuIdentity gpu, ReadOnlySpan<byte> driverData)
    {
        var blob = new byte[HeaderBytes + driverData.Length];
        var header = blob.AsSpan(0, HeaderBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], HeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], gpu.PointerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], gpu.VendorId);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], gpu.DeviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], gpu.DriverVersion);
        BinaryPrimitives.WriteUInt128BigEndian(header[24..], gpu.PipelineCacheUuid);
        BinaryPrimitives.WriteUInt64LittleEndian(header[40..], (ulong)driverData.Length);
        SHA256.HashData(driverData, header[48..]);
        driverData.CopyTo(blob.AsSpan(HeaderBytes));
        return blob;
    }

    /// <summary>Checks a wrapped blob against <paramref name="gpu"/> and returns the driver's data, or false on any doubt.</summary>
    /// <param name="gpu">The GPU about to create the pipeline cache.</param>
    /// <param name="blob">The bytes <see cref="Wrap"/> made, as read back.</param>
    /// <param name="driverData">The data to pass to <c>vkCreatePipelineCache</c>; empty when the method returns false.</param>
    public static bool TryUnwrap(in GpuIdentity gpu, ReadOnlySpan<byte> blob, out ReadOnlySpan<byte> driverData)
    {
        driverData = default;
        if (blob.Length < HeaderBytes + VulkanHeaderBytes)
        {
            return false;
        }

        var header = blob[..HeaderBytes];
        var data = blob[HeaderBytes..];
        Span<byte> uuid = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(uuid, gpu.PipelineCacheUuid);
        Span<byte> hash = stackalloc byte[32];
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic
            || BinaryPrimitives.ReadUInt16LittleEndian(header[4..]) != FormatVersion
            || BinaryPrimitives.ReadUInt16LittleEndian(header[6..]) != HeaderBytes
            || BinaryPrimitives.ReadInt32LittleEndian(header[8..]) != gpu.PointerSize
            || BinaryPrimitives.ReadUInt32LittleEndian(header[12..]) != gpu.VendorId
            || BinaryPrimitives.ReadUInt32LittleEndian(header[16..]) != gpu.DeviceId
            || BinaryPrimitives.ReadUInt32LittleEndian(header[20..]) != gpu.DriverVersion
            || !header.Slice(24, 16).SequenceEqual(uuid)
            || BinaryPrimitives.ReadUInt64LittleEndian(header[40..]) != (ulong)data.Length
            || SHA256.HashData(data, hash) != hash.Length
            || !header.Slice(48, 32).SequenceEqual(hash))
        {
            return false;
        }

        // The driver's own header, which some drivers don't check themselves.
        var vulkanHeaderBytes = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (vulkanHeaderBytes < VulkanHeaderBytes || vulkanHeaderBytes > (uint)data.Length
            || BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) != VulkanHeaderVersionOne
            || BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) != gpu.VendorId
            || BinaryPrimitives.ReadUInt32LittleEndian(data[12..]) != gpu.DeviceId
            || !data.Slice(16, 16).SequenceEqual(uuid))
        {
            return false;
        }

        driverData = data;
        return true;
    }

    /// <summary>Reads <paramref name="gpu"/>'s pipeline-cache data for these shaders from the Asset Cache, checked by <see cref="TryUnwrap"/>.</summary>
    /// <returns>False when there is none, or it is damaged or another GPU's: then create an empty pipeline cache.</returns>
    public static bool TryLoad(AssetCache cache, in GpuIdentity gpu, IReadOnlyList<CompiledShader> shaders, [NotNullWhen(true)] out byte[]? driverData)
    {
        ArgumentNullException.ThrowIfNull(cache);
        driverData = null;
        if (!cache.TryRead(gpu.CacheKey(shaders), out var blob) || !TryUnwrap(gpu, blob, out var data))
        {
            return false;
        }

        driverData = data.ToArray();
        return true;
    }

    /// <summary>Stores <paramref name="gpu"/>'s pipeline-cache data for these shaders in the Asset Cache; the last writer wins.</summary>
    /// <remarks>Save at a clean exit and after warm-up, from one thread. Never throws for a disk problem.</remarks>
    public static void Save(AssetCache cache, in GpuIdentity gpu, IReadOnlyList<CompiledShader> shaders, ReadOnlySpan<byte> driverData)
    {
        ArgumentNullException.ThrowIfNull(cache);
        cache.Write(gpu.CacheKey(shaders), Wrap(gpu, driverData));
    }
}
