using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>A piece of sawn timber: a bench's seat, a beam, a post, a door's board (docs/design/wood.md).</summary>
/// <param name="Seed">Picks where it is chipped, how its grain lies and how its colour varies.</param>
/// <example>
/// <code>
/// MeshBundle seat = new BoardGenerator().Generate(new BoardRecipe(seed) { Length = 1.3, Width = 0.28, Thickness = 0.07, Worn = 0.012, Sag = 0.02 }, context);
/// var beam = new BoardRecipe(seed) { Length = 4, Width = 0.2, Thickness = 0.24, Worn = 0.006 };
/// </code>
/// </example>
public readonly record struct BoardRecipe(Seed Seed) : IRecipe
{
    /// <summary>Along x, in metres.</summary>
    public double Length { get; init; } = 1.2;

    /// <summary>Along z.</summary>
    public double Width { get; init; } = 0.25;

    /// <summary>Along y.</summary>
    public double Thickness { get; init; } = 0.06;

    /// <summary>How far its edges are rounded off, in metres: 0.002 for new, a centimetre and more for a seat of many years. Chips go as deep again.</summary>
    public double Worn { get; init; } = 0.006;

    /// <summary>How far its middle hangs below its ends, in metres; below 0 it stands up.</summary>
    public double Sag { get; init; }

    /// <summary>What its faces' map is multiplied by, linear RGB from 0 to 1.</summary>
    public Vector3 Tint { get; init; } = new(0.8f);

    /// <summary>The same for its sawn ends.</summary>
    public Vector3 EndTint { get; init; } = new(0.8f);

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Length is >= 0.05 and <= 20 && Width is >= 0.01 and <= 2 && Thickness is >= 0.005 and <= 2))
        {
            throw new ArgumentException($"A board is 0.05 to 20 m long, 0.01 to 2 m wide and 0.005 to 2 m thick, not {Length} by {Width} by {Thickness} m.");
        }

        if (!(Worn >= 0.0005 && Worn <= 0.4 * Math.Min(Width, Thickness) && Worn <= 0.1 * Length && Math.Abs(Sag) <= 0.1 * Length))
        {
            throw new ArgumentException($"A board {Length} by {Width} by {Thickness} m is worn by 0.0005 m to 0.4 of its thinner side and a tenth of its length, and hangs by a tenth of that at most, not by {Worn} and {Sag} m.");
        }

        if (!IsColour(Tint) || !IsColour(EndTint))
        {
            throw new ArgumentException($"Tint and EndTint are linear colours from 0 to 1, not {Tint} and {EndTint}.");
        }

        static bool IsColour(Vector3 c) => c is { X: >= 0 and <= 1, Y: >= 0 and <= 1, Z: >= 0 and <= 1 };
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Length);
        writer.Write(Width);
        writer.Write(Thickness);
        writer.Write(Worn);
        writer.Write(Sag);
        foreach (var colour in (ReadOnlySpan<Vector3>)[Tint, EndTint])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }
    }
}
