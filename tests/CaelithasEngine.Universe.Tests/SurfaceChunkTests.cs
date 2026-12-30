using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Universe.Tests;

/// <summary>What a <see cref="SurfaceChunk"/> keeps of its Surface, for who draws it.</summary>
public sealed class SurfaceChunkTests
{
    // A brook of 3 m or the widest river there may be, of 4 km: its edge as it is drawn lies off by a share of its width, not by a length that would lose the brook.
    [Fact]
    public void River_ThatIsPacked_KeepsItsSideAndItsWidth_AtAnySize()
    {
        for (var width = 3f; width < 4_096; width *= 1.07f)
        {
            for (var away = -2f; away <= 2; away += 0.13f)
            {
                var (across, wide) = SurfaceChunk.UnpackRiver(SurfaceChunk.PackRiver(away * width, width));

                Assert.InRange(wide / width, 0.92, 1.09);

                // Farther off than 3.7 km it is as far as that: outside the widest river still.
                var there = Math.Clamp(away, -3_750 / width, 3_750 / width);
                Assert.InRange(across / width, there - 0.05, there + 0.05);
            }
        }

        Assert.All((float[])[-5, -60, -4_000], past => Assert.True(SurfaceChunk.UnpackRiver(SurfaceChunk.PackRiver(3, past)).Width < -3));
        Assert.Equal(SurfaceChunk.NoRiver, SurfaceChunk.UnpackRiver(SurfaceChunk.PackRiver(0, 0)).Width);
    }
}
