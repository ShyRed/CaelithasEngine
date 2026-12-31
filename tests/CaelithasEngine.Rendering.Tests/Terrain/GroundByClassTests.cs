using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>What a game says of its ground, class by class.</summary>
public sealed class GroundByClassTests
{
    // A planet of red rock, one of black rock and one of chalk, each from one colour: loose stone has its wall's hue, is brighter and plainer, and never brighter than white.
    [Theory]
    [InlineData(0.17f, 0.07f, 0.04f)]
    [InlineData(0.02f, 0.02f, 0.022f)]
    [InlineData(0.9f, 0.9f, 0.85f)]
    public void WithRock_MakesAWallAndItsLooseStoneFromOneColour(float red, float green, float blue)
    {
        var usual = new GroundByClass(new ClassGround(default, new float3(0.1f, 0.1f, 0.1f))).With("sand", new ClassGround(default, new float3(0.4f, 0.3f, 0.2f)));

        var grounds = usual.WithRock("rock", "scree", default, new float3(red, green, blue));

        var (wall, loose) = (grounds["rock"], grounds["scree"]);
        Assert.Equal(new float3(red, green, blue), wall.Colour);
        Assert.True(wall.IsTinted && loose.IsTinted);
        Assert.True(loose.Colour.Y > wall.Colour.Y && loose.Colour is { X: <= 1, Y: <= 1, Z: <= 1 });
        Assert.True(loose.Colour.X == 1 || Math.Abs((loose.Colour.X / loose.Colour.Z) - (red / blue)) < 0.01 * red / blue);
        Assert.True(loose.Weathering!.Strength < wall.Weathering!.Strength && loose.Weathering.Width == wall.Weathering.Width && loose.Weathering.Longer == wall.Weathering.Longer);
        Assert.Same(usual["sand"], grounds["sand"]);
    }
}
