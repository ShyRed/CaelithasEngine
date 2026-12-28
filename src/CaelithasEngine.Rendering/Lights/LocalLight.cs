using Brutal.Numerics;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Galaxy;

namespace CaelithasEngine.Rendering;

/// <summary>A light at a place, such as a torch or a campfire: it lights everything within its reach, in every View.</summary>
/// <remarks>
/// <para>
/// Add one with <see cref="Renderer.AddLight"/> and move it by setting <see cref="Position"/>, each Frame if it is carried.
/// Its strength is physical, as the sun's is, so it follows <see cref="Renderer.Exposure"/>: a torch that lights a dark
/// night shows nothing at noon. A game may add any number; each View draws the 64 that light its camera's surroundings most.
/// Its light falls with the square of the distance and fades to nothing at <see cref="Reach"/>. It casts no shadow yet
/// (docs/design/local-lights.md). Owned by the main thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var fire = renderer.AddLight(new UniversePosition(zone, new double3(0, 0.5, -4)));
/// fire.Candela = 150;
/// fire.Color = LocalLight.ColorOf(1_850);
/// fire.Reach = 40;
/// </code>
/// </example>
public sealed class LocalLight
{
    private double _candela = 1;
    private double _reach = 10;
    private double _sourceRadius = 0.05;
    private float3 _color = new(1, 1, 1);
    private LightCone? _cone;

    internal LocalLight(UniversePosition position) => Position = position;

    /// <summary>Where it is.</summary>
    public UniversePosition Position { get; set; }

    /// <summary>How bright it is, in candela: 1, a candle, by default. A hand torch has 3 to 10, a large campfire some hundreds; a round lamp's lumens over 4π.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not finite.</exception>
    public double Candela
    {
        get => _candela;
        set => _candela = Checked(value, value >= 0, "Candela", "zero or more");
    }

    /// <summary>Its colour, linear Rec. 709, multiplied with <see cref="Candela"/>; white by default. <see cref="ColorOf"/> gives a glowing body's.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A channel is negative or not finite.</exception>
    public float3 Color
    {
        get => _color;
        set
        {
            Checked(Math.Min(value.X, Math.Min(value.Y, value.Z)), value.X >= 0 && value.Y >= 0 && value.Z >= 0 && float.IsFinite(value.X + value.Y + value.Z), "Color", "zero or more in every channel");
            _color = value;
        }
    }

    /// <summary>The distance its light ends at, in metres: 10 by default. A shorter reach costs less.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not finite.</exception>
    public double Reach
    {
        get => _reach;
        set => _reach = Checked(value, value > 0, "Reach", "positive");
    }

    /// <summary>The radius of what glows, in metres: 0.05 by default. Nearer than this its light grows no stronger.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not finite.</exception>
    public double SourceRadius
    {
        get => _sourceRadius;
        set => _sourceRadius = Checked(value, value > 0, "SourceRadius", "positive");
    }

    /// <summary>Whether it may cast shadows: true by default. The settings say how many lights do (<see cref="RenderingSettings.LocalShadows"/>): the ones that light most.</summary>
    /// <remarks>Turn it off for a light that only fills, so that it never takes a torch's place.</remarks>
    public bool CastsShadows { get; set; } = true;

    /// <summary>The cone it shines in, or null (the default) for all around.</summary>
    /// <exception cref="ArgumentException">The direction has no length, or the angles are not 0 ≤ inner &lt; outer ≤ π/2.</exception>
    public LightCone? Cone
    {
        get => _cone;
        set
        {
            if (value is { } cone)
            {
                var d = cone.Direction;
                var length = (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z);
                if (!(length > 0) || !double.IsFinite(length) || !(cone.Inner >= 0 && cone.Inner < cone.Outer && cone.Outer <= Math.PI / 2))
                {
                    throw new ArgumentException("A light's cone needs a direction with a length, and half angles in radians with 0 <= inner < outer <= pi / 2.", nameof(value));
                }
            }

            _cone = value;
        }
    }

    /// <summary>The colour of a glowing body at this temperature in kelvin, at a luminance of 1: 1,850 for a wood fire, 2,700 for a lamp.</summary>
    /// <example>
    /// <code>
    /// torch.Color = LocalLight.ColorOf(1_850);
    /// </code>
    /// </example>
    public static float3 ColorOf(double kelvin) => BlackbodyColour.Colour(BlackbodyColour.IndexOf(kelvin));

    // LocalShadows: the cube it casts into, or -1; how much of its shadow shows; and since when it stands where.
    internal int ShadowSlot = -1;
    internal float ShadowShare;
    internal double3 StoodAt = new(double.MaxValue, 0, 0);
    internal double StoodFor;

    private static double Checked(double value, bool ok, string name, string range) => ok && double.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(name, value, $"A light's {name} is {range} and finite.");
}

/// <summary>The cone a <see cref="LocalLight"/> shines in: full inside the inner half angle, nothing outside the outer.</summary>
/// <param name="Direction">The way it shines, in the axes of the light's <see cref="LocalLight.Position"/>'s frame.</param>
/// <param name="Inner">Half the angle that is fully lit, in radians.</param>
/// <param name="Outer">Half the angle its light ends at, in radians, at most π/2.</param>
public readonly record struct LightCone(double3 Direction, double Inner, double Outer);
