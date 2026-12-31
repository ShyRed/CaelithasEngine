using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>An animal's eyes near by: a ball with iris and pupil, and two lids that run out into the skin around it. Lengths are shares of the shoulder height.</summary>
/// <remarks>Look only, and optional: an <see cref="AnimalPlan"/> has a dark bump for an eye, which does from some metres off. The <see cref="AnimalEyeGenerator"/> makes a mesh of its own of this, finer than a whole animal's could be.</remarks>
/// <param name="Ahead">How far ahead the eye's middle is.</param>
/// <param name="Up">How high it is.</param>
/// <param name="Radius">How large the ball is.</param>
[VisualOutput]
public sealed record AnimalEyes(float Ahead, float Up, float Radius)
{
    /// <summary>The plan's part that stands for an eye from farther off: sunk into the head where these are drawn (<see cref="AnimalMeshRecipe.Eyes"/>).</summary>
    public string Part { get; init; } = "eye";

    /// <summary>How long the opening between the lids is, as a share of the ball's width.</summary>
    public float Opening { get; init; } = 0.9f;

    /// <summary>How far the upper lid is open, as a share of the ball's radius.</summary>
    public float Above { get; init; } = 0.5f;

    /// <summary>How far the lower lid is open.</summary>
    public float Below { get; init; } = 0.42f;

    /// <summary>How far the eye's front corner lies below its back one, in radians.</summary>
    public float Tilt { get; init; }

    /// <summary>How far ahead it looks from straight to the side, in radians.</summary>
    public float Forward { get; init; } = 0.3f;

    /// <summary>The iris, as a linear albedo.</summary>
    public Vector3 Iris { get; init; } = new(0.03f, 0.013f, 0.006f);

    /// <summary>How wide the pupil is along the eye, as a share of the ball's radius.</summary>
    public float PupilLong { get; init; } = 0.42f;

    /// <summary>How high it is: less than its width for grazers, more for a cat.</summary>
    public float PupilHigh { get; init; } = 0.2f;

    /// <summary>The bare skin at the lids' edges.</summary>
    public Vector3 Edge { get; init; } = new(0.02f, 0.014f, 0.012f);

    /// <summary>A horse's: large, dark brown, with a pupil that lies, for <see cref="AnimalPlan.BlackForestHorse"/>.</summary>
    public static AnimalEyes Horse { get; } = new(Ahead: 0.783f, Up: 0.984f, Radius: 0.0155f) { Tilt = 0.5f };

    /// <summary>A red deer's: as dark, and farther to the side, for <see cref="AnimalPlan.RedDeerHind"/>.</summary>
    public static AnimalEyes RedDeer { get; } = new(Ahead: 0.856f, Up: 1.116f, Radius: 0.0175f) { Tilt = 0.45f, Forward = 0.2f, Above = 0.55f };

    internal void Validate()
    {
        if (!(Radius is > 0 and <= 0.2f && Opening is >= 0.3f and <= 1 && Above is >= 0 and <= 0.9f && Below is >= 0 and <= 0.9f && float.IsFinite(Ahead) && float.IsFinite(Up) && float.IsFinite(Tilt)
            && Forward is >= -1.2f and <= 1.2f && PupilLong is > 0 and <= 1 && PupilHigh is > 0 and <= 1))
        {
            throw new ArgumentException($"An animal's eyes have a number out of range: {this}.");
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Part);
        foreach (var number in (ReadOnlySpan<float>)[Ahead, Up, Radius, Opening, Above, Below, Tilt, Forward, Iris.X, Iris.Y, Iris.Z, PupilLong, PupilHigh, Edge.X, Edge.Y, Edge.Z])
        {
            writer.Write(number);
        }
    }
}

/// <summary>The input of the <see cref="AnimalEyeGenerator"/>.</summary>
/// <param name="Animal">The animal, as the <see cref="AnimalGenerator"/> takes it.</param>
/// <param name="Eyes">Its eyes.</param>
/// <param name="Coat">The coat that the lids run out into, or null for white ones.</param>
[VisualOutput]
public readonly record struct AnimalEyeRecipe(AnimalRecipe Animal, AnimalEyes Eyes, AnimalCoat? Coat = null) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Animal.Write(ref writer);
        Eyes.Write(ref writer);
        writer.Write(Coat is not null);
        Coat?.Write(ref writer);
    }
}
