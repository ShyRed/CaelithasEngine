using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>The input of the <see cref="WrapGenerator"/>: a strip of cloth, hide or bast wound around something long, such as a torch's head, the grip of a tool or a bandaged pole.</summary>
/// <remarks>It lies along X with its middle on the origin and Y up, as a <see cref="WoodRecipe"/>'s piece does, and is closed at both ends.</remarks>
/// <example>
/// <code>
/// var head = new WrapRecipe(Seed.From(3)) { Length = 0.14, Thickness = 0.055, Taper = 0.4, Burnt = 0.9 };
/// var grip = new WrapRecipe(Seed.From(4)) { Length = 0.12, Thickness = 0.034, Strip = 0.015, Lumps = 0.1 };
/// </code>
/// </example>
/// <param name="Seed">Picks its lumps and where the strip lies unevenly.</param>
public readonly record struct WrapRecipe(Seed Seed) : IRecipe
{
    /// <summary>Its length in metres, 0.02 to 10: 16 cm by default. At least as long as it is thick.</summary>
    public double Length { get; init; } = 0.16;

    /// <summary>How thick it is on the mean where it is thickest, in metres, 0.01 to 5: 7.5 cm by default.</summary>
    public double Thickness { get; init; } = 0.075;

    /// <summary>How much thinner it is at its far end, +X, as a share: 0.1 by default, 0 to 0.9.</summary>
    public double Taper { get; init; } = 0.1;

    /// <summary>How wide the strip shows from one turn to the next, in metres, 0.004 to 1: 2.6 cm by default.</summary>
    public double Strip { get; init; } = 0.026;

    /// <summary>How uneven it is, from 0, wound with care, to 1, a rag in a knot: 0.6 by default.</summary>
    public double Lumps { get; init; } = 0.6;

    /// <summary>How much of it is charred, 0 to 1, from the end at +X on: none by default.</summary>
    public double Burnt { get; init; }

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Length is >= 0.02 and <= 10 && Thickness is >= 0.01 and <= 5 && Thickness <= Length && Taper is >= 0 and <= 0.9 && Strip is >= 0.004 and <= 1 && Lumps is >= 0 and <= 1 && Burnt is >= 0 and <= 1))
        {
            throw new ArgumentException($"A wrap is 0.02 to 10 m long, 0.01 to 5 m thick and at least as long as thick, with a Taper of 0 to 0.9, a Strip of 0.004 to 1 m and Lumps and Burnt of 0 to 1, not {this}.");
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Length);
        writer.Write(Thickness);
        writer.Write(Taper);
        writer.Write(Strip);
        writer.Write(Lumps);
        writer.Write(Burnt);
    }
}
