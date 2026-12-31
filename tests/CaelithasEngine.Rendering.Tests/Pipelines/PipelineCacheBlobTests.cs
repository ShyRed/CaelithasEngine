using System.Buffers.Binary;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Pipelines;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Tests.Pipelines;

// Pure bytes: a foreign or damaged pipeline-cache blob must be rejected before a driver sees it, because some drivers
// crash on one (docs/research/shader-cache.md, section 3). No GPU: the driver's data is a hand-made Vulkan header.
public sealed class PipelineCacheBlobTests
{
    private static readonly byte[] Uuid = [.. Enumerable.Range(0x10, 16).Select(i => (byte)i)];
    private static readonly GpuIdentity Gpu = new(0x10DE, 0x2684, 0x0250C000, Uuid) { PointerSize = 8 };

    [Fact]
    public void TryUnwrap_AWrappedBlob_ReturnsTheDriverDataBehindTheGoldenHeader()
    {
        var driverData = DriverData(Gpu);

        var blob = PipelineCacheBlob.Wrap(Gpu, driverData);
        var unwrapped = PipelineCacheBlob.TryUnwrap(Gpu, blob, out var data);

        // Magic "CEPC", version 1, header size 80, pointer size, vendor, device, driver, UUID, data length and its
        // SHA-256, computed apart in Python from this layout.
        Assert.Equal(
            "434550430100500008000000DE1000008426000000C05002101112131415161718191A1B1C1D1E1F6000000000000000" +
            "78C75408FB8F641FC2D2C4D6A76C3A0370E6CA53AA06FC8E509045D11AACD455",
            Convert.ToHexString(blob, 0, 80));
        Assert.True(unwrapped);
        Assert.Equal(driverData, data.ToArray());
    }

    public enum Damage
    {
        Empty,
        Truncated,
        Appended,
        ZeroFilled,
        HeaderBitFlipped,
        DataBitFlipped,
        OtherVendor,
        OtherDevice,
        OtherDriverVersion,
        OtherPointerSize,
        OtherUuid,
        DriverDataForAnotherDevice,
        DriverDataWithoutItsHeader,
    }

    // Each row is a file a crash, a disk, a driver update, another GPU or a buggy driver could leave behind.
    [Theory]
    [InlineData(Damage.Empty)]
    [InlineData(Damage.Truncated)]
    [InlineData(Damage.Appended)]
    [InlineData(Damage.ZeroFilled)]
    [InlineData(Damage.HeaderBitFlipped)]
    [InlineData(Damage.DataBitFlipped)]
    [InlineData(Damage.OtherVendor)]
    [InlineData(Damage.OtherDevice)]
    [InlineData(Damage.OtherDriverVersion)]
    [InlineData(Damage.OtherPointerSize)]
    [InlineData(Damage.OtherUuid)]
    [InlineData(Damage.DriverDataForAnotherDevice)]
    [InlineData(Damage.DriverDataWithoutItsHeader)]
    public void TryUnwrap_DamagedOrForeignBlob_Rejects(Damage damage)
    {
        var blob = PipelineCacheBlob.Wrap(Gpu, DriverData(Gpu));
        var reader = Gpu;
        switch (damage)
        {
            case Damage.Empty:
                blob = [];
                break;
            case Damage.Truncated:
                blob = blob[..^1];
                break;
            case Damage.Appended:
                blob = [.. blob, 0];
                break;
            case Damage.ZeroFilled:
                blob = new byte[blob.Length];
                break;
            case Damage.HeaderBitFlipped:
                blob[0] ^= 1;
                break;
            case Damage.DataBitFlipped:
                blob[^1] ^= 1;
                break;
            case Damage.OtherVendor:
                reader = reader with { VendorId = 0x1002 };
                break;
            case Damage.OtherDevice:
                reader = reader with { DeviceId = 0x2685 };
                break;
            case Damage.OtherDriverVersion:
                reader = reader with { DriverVersion = 0x0250C001 };
                break;
            case Damage.OtherPointerSize:
                reader = reader with { PointerSize = 4 };
                break;
            case Damage.OtherUuid:
                reader = new GpuIdentity(Gpu.VendorId, Gpu.DeviceId, Gpu.DriverVersion, new byte[16]) { PointerSize = 8 };
                break;
            case Damage.DriverDataForAnotherDevice:
                blob = PipelineCacheBlob.Wrap(Gpu, DriverData(Gpu with { DeviceId = 0x2685 }));
                break;
            case Damage.DriverDataWithoutItsHeader:
                blob = PipelineCacheBlob.Wrap(Gpu, new byte[16]);
                break;
        }

        Assert.False(PipelineCacheBlob.TryUnwrap(reader, blob, out var data));
        Assert.True(data.IsEmpty);
    }

    // A build whose shaders changed starts anew, or the pipelines of every shader version would pile up. The build before
    // keeps its own, for whoever goes back to it.
    [Fact]
    public void TryLoad_InTheAssetCache_ReturnsTheDataOnlyToTheGpuAndTheShadersThatSavedIt()
    {
        using var folder = new TemporaryFolder();
        var cache = new AssetCache(new AssetCacheOptions { Directory = folder.Path }, NullLogger.Instance, TimeProvider.System);
        var driverData = DriverData(Gpu);

        CompiledShader[] shaders = [Shader(1, 2, 3, 4), Shader(5, 6, 7, 8)];
        CompiledShader[] changed = [Shader(1, 2, 3, 4), Shader(5, 6, 7, 9)];
        var newer = DriverData(Gpu);
        newer[^1] ^= 1;

        PipelineCacheBlob.Save(cache, Gpu, shaders, driverData);

        Assert.False(PipelineCacheBlob.TryLoad(cache, Gpu, changed, out _));
        Assert.False(PipelineCacheBlob.TryLoad(cache, Gpu with { DriverVersion = 0x0250C001 }, shaders, out _));
        PipelineCacheBlob.Save(cache, Gpu, changed, newer);

        // Compiled again to the same code, as at every start.
        Assert.True(PipelineCacheBlob.TryLoad(cache, Gpu, [Shader(1, 2, 3, 4), Shader(5, 6, 7, 8)], out var loaded));
        Assert.Equal(driverData, loaded);
        Assert.True(PipelineCacheBlob.TryLoad(cache, Gpu, changed, out loaded));
        Assert.Equal(newer, loaded);
    }

    private static CompiledShader Shader(params byte[] spirv) =>
        new(new ShaderRequest("shaders/test.slang", "main"), spirv, ShaderLayout.Empty, "", fromCache: true);

    // What vkGetPipelineCacheData returns: VkPipelineCacheHeaderVersionOne (32 bytes, little-endian), then the driver's own data.
    private static byte[] DriverData(GpuIdentity gpu)
    {
        var data = new byte[96];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 32);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), gpu.VendorId);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), gpu.DeviceId);
        Uuid.CopyTo(data, 16);
        for (var i = 32; i < data.Length; i++)
        {
            data[i] = (byte)(i - 32);
        }

        return data;
    }
}
