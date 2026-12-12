using CaelithasEngine.Rendering.Devices;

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
}
