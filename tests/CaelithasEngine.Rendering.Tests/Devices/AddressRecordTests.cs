using System.Reflection;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

// AMD's compiler may read through an address before the branch that keeps from it, so what a shader is handed has none that is 0
// (GpuDevice.CheckAddresses). The Gpu tests hold that for what the passes hand over; here, that no record is forgotten.
public sealed class AddressRecordTests
{
    private const ulong Zeros = 1 << 20;
    private const ulong Real = 1 << 21;

    [Fact]
    public void Every_record_with_addresses_names_one_that_is_null_or_writes_to_the_zeros()
    {
        // Device addresses are the only public fields of 64 bits; beside a buffer's handle or an object one never leaves the processor. The clouds'
        // shadow lies in the Views' constants, which name its two.
        var records = typeof(GpuDevice).Assembly.GetTypes()
            .Where(type => type.IsValueType && type != typeof(AtmospherePass.CloudShadowRows) && Addresses(type).Length > 0 && !StaysHere(type))
            .ToArray();

        Assert.True(records.Length >= 20, $"Only {records.Length} records have addresses.");
        var written = 0;
        foreach (var type in records)
        {
            Assert.True(type.IsAssignableTo(typeof(IAddressRecord)), $"{type} has addresses: make it an IAddressRecord and check it where a shader gets it.");
            var record = Activator.CreateInstance(type)!;
            foreach (var field in Addresses(type))
            {
                Assert.Equal(field.Name, ((IAddressRecord)record).WrongAddress(Zeros));
                field.SetValue(record, Real);
            }

            // The zeros are right for what is read, never for what is written.
            foreach (var field in Addresses(type))
            {
                field.SetValue(record, 4_096UL); // no buffer, and an offset
                Assert.Equal(field.Name, ((IAddressRecord)record).WrongAddress(Zeros));
                field.SetValue(record, Zeros);
                if (((IAddressRecord)record).WrongAddress(Zeros) == field.Name)
                {
                    written++;
                }

                field.SetValue(record, Real);
            }
        }

        Assert.True(written >= 25, $"Only {written} addresses that shaders write are kept from the zeros.");
        Assert.Contains("One.Second is a null address", Assert.Throws<InvalidOperationException>(() => GpuDevice.ThrowIfWrongAddress(new One(Real, 0), Zeros)).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => GpuDevice.ThrowIfWrongAddress(new One(Zeros, Zeros), Zeros));
        GpuDevice.ThrowIfWrongAddress(new One(Zeros, Real), Zeros);
    }

    private static bool StaysHere(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public).Any(field => !field.FieldType.IsValueType || field.FieldType == typeof(VkBuffer));

    private static FieldInfo[] Addresses(Type type) =>
        [.. type.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(field => field.FieldType == typeof(ulong) && field.Name != "Unused")];

    private readonly record struct One(ulong First, ulong Second) : IAddressRecord
    {
        // A shader reads the first and writes the second.
        public string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(First) ? nameof(First) : GpuDevice.IsNull(Second) || Second == zeros ? nameof(Second) : null;
    }
}
