using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering;

/// <summary>An Effect that goes on in the world, such as a chimney's smoke or a torch's sparks, from <see cref="Renderer.AddEffect"/>.</summary>
/// <remarks>
/// <para>
/// Move it by setting <see cref="Position"/>, each Frame if it is carried: what was born stays where it was born, or goes along as
/// far as its part's <see cref="EffectMotion.Follow"/> says. All of it may change at any moment; nothing that lives jumps.
/// </para>
/// <para>
/// It is only a look: it calls nothing, hits nothing and can't be read by a simulation. Owned by the main thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var smoke = renderer.AddEffect(chimneySmoke, new UniversePosition(zone, new double3(0, 6, -20)));
/// smoke.Strength = 0.5;   // a small fire: fewer puffs
/// smoke.Stop();           // the last puffs still drift away
/// </code>
/// </example>
public sealed class Effect
{
    private double _strength = 1;
    private double _wind = 1;
    private Vector3? _tint;

    internal Effect(EffectRecipe recipe, UniversePosition position) => (Recipe, Position) = (recipe, position);

    /// <summary>What it is made of.</summary>
    public EffectRecipe Recipe { get; }

    /// <summary>Where it is: where its particles are born.</summary>
    public UniversePosition Position { get; set; }

    /// <summary>The way against gravity, in the axes of <see cref="Position"/>'s frame; +y by default, as in a Zone. In a body's own frame, give it.</summary>
    public double3 Up { get; set; } = double3.UnitY;

    /// <summary>The way its births go, in the same axes, such as the ground's normal or a nozzle's; null, the default, for <see cref="Up"/>.</summary>
    public double3? Way { get; set; }

    /// <summary>The colour given to the parts that take a <see cref="EffectPart.Tint"/>, linear Rec. 709; null, the default, for none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is below 0 or not finite.</exception>
    public Vector3? Tint
    {
        get => _tint;
        set => _tint = Checked(value);
    }

    /// <summary>How strong it is, from 0 (nothing) to 1, the default: how many are born, how large and how bright.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Strength
    {
        get => _strength;
        set => _strength = value is >= 0 and <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "An Effect's Strength is from 0 to 1.");
    }

    /// <summary>The share of the wind that reaches it, from 0 to 1, the default: less in a hut or behind a wall. It is the same from every side.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Wind
    {
        get => _wind;
        set => _wind = value is >= 0 and <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The share of the wind that reaches an Effect is from 0 to 1.");
    }

    /// <summary>Whether <see cref="Stop"/> was called: nothing is born any more.</summary>
    public bool IsStopped { get; private set; }

    /// <summary>Whether nothing of it is left. The renderer has let it go then.</summary>
    public bool IsOver { get; internal set; }

    /// <summary>Lets it end: nothing more is born, and what lives lives on. It can't start again; add another.</summary>
    public void Stop() => IsStopped = true;

    // A value that is no number would spread over the whole picture as TAA mixes it in.
    internal static Vector3? Checked(Vector3? tint) =>
        tint is not { } t || (t.X >= 0 && t.Y >= 0 && t.Z >= 0 && float.IsFinite(t.X) && float.IsFinite(t.Y) && float.IsFinite(t.Z))
            ? tint
            : throw new ArgumentOutOfRangeException(nameof(tint), tint, "An Effect's Tint has finite values of 0 or more.");
}

/// <summary>How one burst of an Effect goes off (<see cref="Renderer.TryBurst"/>).</summary>
/// <example>
/// <code>
/// renderer.TryBurst(EffectRecipes.FootDust, foot, new() { Way = ground.Normal, Tint = EffectRecipes.DustOf(ground.Color), Strength = 0.6 });
/// </code>
/// </example>
public readonly record struct EffectBurst
{
    // What Strength leaves out, so that a default burst is a whole one.
    private readonly double _less;
    private readonly Vector3? _tint;

    /// <summary>The way against gravity, in the axes of the position's frame; zero, the default, for +y, as in a Zone. In a body's own frame, give it.</summary>
    public double3 Up { get; init; }

    /// <summary>The way its particles go, in the same axes, such as the ground's normal; zero, the default, for <see cref="Up"/>.</summary>
    public double3 Way { get; init; }

    /// <summary>The colour given to the parts that take a <see cref="EffectPart.Tint"/>, linear Rec. 709; null, the default, for none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is below 0 or not finite.</exception>
    public Vector3? Tint
    {
        get => _tint;
        init => _tint = Effect.Checked(value);
    }

    /// <summary>How strong it is, from 0 to 1, the default: how many particles, how large and how bright.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Strength
    {
        get => 1 - _less;
        init => _less = value is >= 0 and <= 1 ? 1 - value : throw new ArgumentOutOfRangeException(nameof(value), value, "A burst's Strength is from 0 to 1.");
    }
}
