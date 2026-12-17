using CaelithasEngine.Rendering.Materials;

namespace CaelithasEngine.Rendering.Tests.Materials;

// The material table's texture slots, from a device's update-after-bind limits. CI's lavapipe and NVIDIA report finite
// limits; AMD's Windows driver reports 0xFFFFFFFF ("no limit"), which the signed Vulkan bindings read as -1 and once
// made the table ask for -1 slots, so the descriptor pool failed with VK_ERROR_UNKNOWN and nothing rendered.
public sealed class MaterialCapacityTests
{
    [Theory]
    [InlineData("a finite limit above the table's size", 1_048_576u, 1_048_576u, 1_048_576u, 1_048_576u, MaterialTable.MaxTextures)]
    [InlineData("no limit, as AMD reports it", uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, MaterialTable.MaxTextures)]
    [InlineData("the smallest limit wins", uint.MaxValue, 4_096u, 500_000u, uint.MaxValue, 4_096)]
    public void The_table_holds_its_size_within_the_devices_limits(string why, uint stageImages, uint stageSamplers, uint setImages, uint setSamplers, int expected) =>
        Assert.True(
            MaterialTable.TextureCapacity(stageImages, stageSamplers, setImages, setSamplers) == expected,
            $"{why}: {MaterialTable.TextureCapacity(stageImages, stageSamplers, setImages, setSamplers)} slots, not {expected}.");
}
