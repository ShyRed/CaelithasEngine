using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// The far field's values (TerrainFarField), through TerrainLook, the CPU mirror of terrain.slang's.
public sealed class TerrainFarFieldTests
{
    // The patches vary the sward around its own colour, so a far slope is as bright as the grass the Ground Cover map
    // hands over to it.
    [Fact]
    public void Far_patches_vary_the_sward_without_changing_its_mean()
    {
        var look = TerrainLook.Of(new TerrainFarField { Seed = new Seed(7) }, new double3(6_371_000, 0, 0));
        var sum = float3.Zero;
        var (least, most) = (float.MaxValue, 0f);
        const int side = 200;
        for (var i = 0; i < side * side; i++)
        {
            var point = new float3(0.37f * (i % side), 0.41f * (i / side), 5.3f);
            var tint = look.TintAt(TerrainLook.FieldAt(look.KindKey, point), TerrainLook.FieldAt(look.LightKey, point));
            sum += tint;
            (least, most) = (MathF.Min(least, tint.Y), MathF.Max(most, tint.Y));
        }

        var mean = sum / (side * side);
        Assert.InRange(mean.X, 0.95f, 1.05f);
        Assert.InRange(mean.Y, 0.98f, 1.02f);
        Assert.InRange(mean.Z, 0.98f, 1.02f);
        Assert.True(most / least > 1.25f, $"The patches' green varies only from {least} to {most}.");
    }

    [Theory]
    [InlineData(0, 0.2f, 300, 1_800, 0.5, 2_000, 128)]
    [InlineData(double.NaN, 0.2f, 300, 1_800, 0.5, 2_000, 128)]
    [InlineData(220, -0.1f, 300, 1_800, 0.5, 2_000, 128)]
    [InlineData(220, 0.2f, 1_800, 300, 0.5, 2_000, 128)]
    [InlineData(220, 0.2f, 300, 1_800, 32, 2_000, 128)]
    [InlineData(220, 0.2f, 300, 1_800, 0.5, 0, 128)]
    [InlineData(220, 0.2f, 300, 1_800, 0.5, 2_000, -1)]
    [InlineData(220, 0.2f, 300, 1_800, 0.5, 2_000, double.PositiveInfinity)]
    public void A_far_field_out_of_range_is_refused(double patch, float brightness, double low, double high, double slope, double reach, double from)
    {
        var far = new TerrainFarField
        {
            PatchSize = patch,
            Brightness = brightness,
            PatchesFrom = from,
            Forest = new TerrainForest { MinAltitude = low, MaxAltitude = high, MaxSlope = slope, Reach = reach },
        };

        var layer = new TerrainLayer(new Material());
        var material = new TerrainMaterial { Shore = layer, Flat = layer, Steep = layer };
        material.Validate();

        Assert.Throws<ArgumentOutOfRangeException>((material with { FarField = far }).Validate);
    }
}
