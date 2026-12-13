using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Streaming;

namespace CaelithasEngine.Rendering.Tests.Devices;

public sealed class GpuMemoryBudgetTests
{
    [Theory]
    [InlineData(0, 1000, 900, true)]
    [InlineData(0, 1000, 901, false)]
    [InlineData(800, 1000, 100, true)]
    [InlineData(800, 1000, 101, false)]
    [InlineData(950, 1000, 0, true)]
    [InlineData(950, 1000, 1, false)]
    public void Allocations_stay_under_ninety_percent_of_the_budget(long used, long budget, long bytes, bool fits) =>
        Assert.Equal(fits, new GpuMemoryBudget((ulong)used, (ulong)budget).Fits((ulong)bytes));

    // The residency split of rendering.md: 60% textures, 15% meshes, the rest targets, of 90% of the budget or the cap.
    [Theory]
    [InlineData(1000, 0, 540, 135, 225)]
    [InlineData(1000, 500, 300, 75, 125)]
    [InlineData(1000, 2000, 540, 135, 225)]
    [InlineData(7, 0, 3, 0, 3)]
    public void The_residency_budget_gives_textures_60_meshes_15_and_targets_the_rest_of_90_percent_or_the_cap(long budget, long cap, long textures, long meshes, long targets) =>
        Assert.Equal(new ResidencyBudget(textures, meshes, targets), ResidencyBudget.From(new GpuMemoryBudget(0, (ulong)budget), cap));
}
