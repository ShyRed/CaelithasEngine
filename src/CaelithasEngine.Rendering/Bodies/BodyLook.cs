using System.Collections.Immutable;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Rendering.Bodies;

/// <summary>What a generated body looks like, besides its ground's form: <see cref="BodyDrawing.Look"/>.</summary>
/// <remarks>Read once, when the body begins to be drawn. After that <see cref="BodyDrawing.Terrain"/>,
/// <see cref="BodyDrawing.Atmosphere"/> and <see cref="BodyDrawing.Scatter"/> can be changed.</remarks>
public sealed record BodyLook
{
    // Below this pressure, in bar, air counts as gone, as in what a body's Recipe derives.
    private const double LeastAir = 0.02;

    /// <summary>How its ground streams and is drawn. <see cref="TerrainOptions.CanChange"/> is always taken as on.</summary>
    /// <remarks>A Tile Pool of 2,048 slots unless set, enough for an Earth-size body close up: some 295 MB on the GPU, 331 with
    /// a sea.</remarks>
    public TerrainOptions Terrain { get; init; } = new() { PoolSlots = 2048 };

    /// <summary>The ground's textures; null for the stand-in colours by height and slope.</summary>
    public TerrainMaterial? Material { get; init; }

    /// <summary>Its Atmosphere. A body without air has an empty one (<see cref="AtmosphereDesc.Empty"/>), as the sun, the stars and
    /// physical light are drawn with an Atmosphere only; null for none of those.</summary>
    public AtmosphereDesc? Air { get; init; }

    /// <summary>The sun's light above its air in the first Frame, in lux; 128,000 as at Earth unless set. After that set
    /// <see cref="AtmosphereInstance.SunIlluminance"/> on <see cref="BodyDrawing.Atmosphere"/>.</summary>
    public double SunIlluminance { get; init; } = 128_000;

    /// <summary>What lies and grows on it around the first View, such as stones (<see cref="StoneScatter"/>); none unless set, which
    /// then costs nothing. After the first Frame change <see cref="BodyDrawing.Scatter"/>.</summary>
    public ImmutableArray<BodyScatter> Scatter { get; init; } = [];

    /// <summary>The look a body has unless the game gives it another: stand-in colours, and Earth's air on the body's radius,
    /// or an empty Atmosphere where its pressure is under 0.02 bar.</summary>
    public static BodyLook Of(Body body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var (earth, radius) = (AtmosphereDesc.Earth, body.Recipe.Radius);
        return new BodyLook { Air = body.Pressure < LeastAir ? AtmosphereDesc.Empty(radius) : earth with { GroundRadius = radius, TopRadius = radius + earth.Thickness } };
    }
}
