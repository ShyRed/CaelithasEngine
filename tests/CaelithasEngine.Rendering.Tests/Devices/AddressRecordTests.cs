using System.Reflection;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

// AMD's compiler may read through an address before the branch that keeps from it, so what a shader is handed has none that is 0
// (GpuDevice.CheckAddresses). The Gpu tests hold that for what the passes hand over; here, that no record is forgotten.
public sealed class AddressRecordTests
{
    [Fact]
    public void Every_record_with_addresses_names_the_one_that_is_null()
    {
        // Device addresses are the only public fields of 64 bits; beside a buffer's handle or an object one never leaves the processor. The clouds'
        // shadow lies in the Views' constants, which name its two.
        var records = typeof(GpuDevice).Assembly.GetTypes()
            .Where(type => type.IsValueType && type != typeof(AtmospherePass.CloudShadowRows) && Addresses(type).Length > 0 && !StaysHere(type))
            .ToArray();

        Assert.True(records.Length >= 20, $"Only {records.Length} records have addresses.");
        foreach (var type in records)
        {
            Assert.True(type.IsAssignableTo(typeof(IAddressRecord)), $"{type} has addresses: make it an IAddressRecord and check it where a shader gets it.");
            var record = Activator.CreateInstance(type)!;
            foreach (var field in Addresses(type))
            {
                Assert.Equal(field.Name, ((IAddressRecord)record).NullAddress);
                field.SetValue(record, 1UL);
            }

            foreach (var field in Addresses(type))
            {
                field.SetValue(record, 0UL);
                Assert.Equal(field.Name, ((IAddressRecord)record).NullAddress);
                field.SetValue(record, 1UL);
            }
        }

        Assert.Contains("One.Second is a null address", Assert.Throws<InvalidOperationException>(() => GpuDevice.ThrowIfNullAddress(new One(1, 0))).Message, StringComparison.Ordinal);
        GpuDevice.ThrowIfNullAddress(new One(1, 2));
    }

    private static bool StaysHere(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public).Any(field => !field.FieldType.IsValueType || field.FieldType == typeof(VkBuffer));

    private static FieldInfo[] Addresses(Type type) =>
        [.. type.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(field => field.FieldType == typeof(ulong) && field.Name != "Unused")];

    private readonly record struct One(ulong First, ulong Second) : IAddressRecord
    {
        public string? NullAddress => First == 0 ? nameof(First) : Second == 0 ? nameof(Second) : null;
    }
}
