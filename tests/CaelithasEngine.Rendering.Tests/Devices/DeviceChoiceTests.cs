using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

public sealed class DeviceChoiceTests
{
    private static readonly DeviceInfo Rtx = Device("NVIDIA GeForce RTX 5090", DeviceKind.Discrete, 32);
    private static readonly DeviceInfo SmallDiscrete = Device("Old discrete", DeviceKind.Discrete, 4);
    private static readonly DeviceInfo Integrated = Device("Integrated", DeviceKind.Integrated, 48);
    private static readonly DeviceInfo Lavapipe = Device("llvmpipe (LLVM 22.1.2, 256 bits)", DeviceKind.Cpu, 64);

    [Fact]
    public void A_device_is_rejected_naming_every_gap()
    {
        var old = Rtx with
        {
            ApiVersion = new Version(1, 2),
            Features = DeviceChoice.Required & ~(DeviceFeatures.Synchronization2 | DeviceFeatures.MemoryBudget),
            CanPresent = false,
        };

        Assert.Equal(
            "needs Vulkan 1.3 (has 1.2), presenting to the window, synchronization2, VK_EXT_memory_budget",
            DeviceChoice.Gap(old));
        Assert.Null(DeviceChoice.Gap(Rtx));
        Assert.Null(DeviceChoice.Gap(Rtx with { Features = DeviceChoice.Required }));
        Assert.Equal(-1, DeviceChoice.Choose([old]));
    }

    [Theory]
    [InlineData("discrete beats integrated and CPU", "RTX|Integrated|Lavapipe", "", false, "RTX")]
    [InlineData("more memory wins within a kind", "Small|RTX", "", false, "RTX")]
    [InlineData("integrated beats CPU", "Lavapipe|Integrated", "", false, "Integrated")]
    [InlineData("lavapipe when it is the only device", "Lavapipe", "", false, "Lavapipe")]
    [InlineData("rejected devices never win", "BrokenRTX|Lavapipe", "", false, "Lavapipe")]
    [InlineData("the player's choice wins, by part of its name", "RTX|Lavapipe", "llvmpipe", false, "Lavapipe")]
    [InlineData("a choice that is rejected is ignored", "BrokenRTX|Small", "rtx", false, "Small")]
    [InlineData("a choice that matches nothing is ignored", "Small|RTX", "Radeon", false, "RTX")]
    [InlineData("a required device wins over a better one", "RTX|Integrated", "integrated", true, "Integrated")]
    [InlineData("a required device that matches nothing chooses none", "Small|RTX", "Radeon", true, "")]
    [InlineData("a required device that is rejected chooses none", "BrokenRTX|Small", "rtx", true, "")]
    public void The_best_acceptable_device_is_chosen(string why, string devices, string preferred, bool required, string expected)
    {
        var known = new Dictionary<string, DeviceInfo>
        {
            ["RTX"] = Rtx,
            ["Small"] = SmallDiscrete,
            ["Integrated"] = Integrated,
            ["Lavapipe"] = Lavapipe,
            ["BrokenRTX"] = Rtx with { Features = Rtx.Features & ~DeviceFeatures.DynamicRendering },
        };
        var names = devices.Split('|');
        var list = Array.ConvertAll(names, name => known[name]);

        var chosen = required ? DeviceChoice.Find(list, preferred) : DeviceChoice.Choose(list, preferred);

        var name = chosen < 0 ? "" : names[chosen];
        Assert.True(name == expected, $"{why}: chose '{name}', not '{expected}'.");
    }

    private static DeviceInfo Device(string name, DeviceKind kind, int gib) => new(
        name, kind, new Version(1, 4), (ulong)gib << 30,
        DeviceChoice.Required | DeviceFeatures.HdrMetadata | DeviceFeatures.SwapchainMaintenance1, CanPresent: true);
}
