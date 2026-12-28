using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>How a building's walls are laid: the courses, the stones and the joints between them.</summary>
/// <remarks>The defaults are rubble brought to courses in lime, with squared corner stones
/// (docs/research/structure-generators.md, "Small ruined tower"). Write <c>new Stonework()</c>, not <c>default</c>.</remarks>
public readonly record struct Stonework() : IRecipe
{
    /// <summary>The height of the lowest courses in metres, 0.12 to 0.5.</summary>
    public float LowCourse { get; init; } = 0.3f;

    /// <summary>The height of the highest courses in metres, 0.08 to <see cref="LowCourse"/>.</summary>
    public float HighCourse { get; init; } = 0.17f;

    /// <summary>A stone's length as a multiple of its height, 1 to 6: the mean, about which they spread by half.</summary>
    public float Length { get; init; } = 2.9f;

    /// <summary>The length of the long corner stones in metres, 0.3 to 1; every other one is half as long.</summary>
    public float Corner { get; init; } = 0.62f;

    /// <summary>The width of the joints in metres, 0 to 0.06: 0 for a dry wall, whose stones touch.</summary>
    public float Joint { get; init; } = 0.022f;

    /// <summary>How far the lime in the joints lies behind the face in metres, 0 to 0.1. A dry wall has no lime, and its core lies 0.12 m deep.</summary>
    public float JointDepth { get; init; } = 0.012f;

    /// <summary>Whether the walls are laid without lime.</summary>
    public bool IsDry => Joint == 0;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(LowCourse);
        writer.Write(HighCourse);
        writer.Write(Length);
        writer.Write(Corner);
        writer.Write(Joint);
        writer.Write(JointDepth);
    }
}
