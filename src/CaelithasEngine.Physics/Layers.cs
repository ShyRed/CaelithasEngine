namespace CaelithasEngine.Physics;

/// <summary>A set of layers: what something is made of for collision, or what a Character is stopped by.</summary>
/// <remarks>A thing may be on several layers, and is met by whoever asks for one of them. Combine sets with <c>|</c>.</remarks>
/// <param name="Bits">A bit for each layer.</param>
/// <example>
/// <code>
/// static readonly LayerMask Bushes = Layers.Custom(0);
/// var deer = new CharacterSettings { CollidesWith = Layers.Default };             // goes through bushes
/// var cart = new CharacterSettings { CollidesWith = Layers.Default | Bushes };    // is stopped by them
/// </code>
/// </example>
public readonly record struct LayerMask(uint Bits)
{
    /// <summary>No layer: collides with nothing.</summary>
    public static LayerMask None => default;

    /// <summary>Every layer.</summary>
    public static LayerMask All => new(uint.MaxValue);

    /// <summary>The layers in either set.</summary>
    public static LayerMask operator |(LayerMask a, LayerMask b) => a.BitwiseOr(b);

    /// <summary>The layers in both sets.</summary>
    public static LayerMask operator &(LayerMask a, LayerMask b) => a.BitwiseAnd(b);

    /// <summary>The layers of this set that aren't in the other.</summary>
    public LayerMask Except(LayerMask other) => new(Bits & ~other.Bits);

    /// <summary>The layers in either set.</summary>
    public LayerMask BitwiseOr(LayerMask other) => new(Bits | other.Bits);

    /// <summary>The layers in both sets.</summary>
    public LayerMask BitwiseAnd(LayerMask other) => new(Bits & other.Bits);
}

/// <summary>The layers the engine puts things on, and room for a game's own.</summary>
public static class Layers
{
    /// <summary>How many layers a game has for itself (<see cref="Custom"/>).</summary>
    public const int CustomCount = 24;

    /// <summary>An Orbital Body's ground.</summary>
    public static LayerMask Ground => new(1 << 0);

    /// <summary>What stops whoever walks into it: trunks, rocks, walls.</summary>
    public static LayerMask Solid => new(1 << 1);

    /// <summary>What a Character collides with unless it is told otherwise: <see cref="Ground"/> and
    /// <see cref="Solid"/>.</summary>
    public static LayerMask Default => Ground | Solid;

    /// <summary>One of a game's own layers.</summary>
    /// <param name="index">0 to <see cref="CustomCount"/> − 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such layer.</exception>
    public static LayerMask Custom(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)CustomCount, nameof(index));
        return new LayerMask(1u << (index + 8));
    }
}
