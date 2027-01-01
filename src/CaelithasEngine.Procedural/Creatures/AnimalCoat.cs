using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The colours of an animal's coat: one all over, and zones of others on the parts of its <see cref="AnimalPlan"/>.</summary>
/// <remarks>
/// It is look only, so it isn't in the <see cref="AnimalRecipe"/>. Colours are linear albedos. They become vertex colours, so a zone is as sharp as the
/// mesh is fine there, a few centimetres on a deer; what is finer belongs in the material's textures.
/// </remarks>
[VisualOutput]
public sealed partial record AnimalCoat
{
    /// <summary>The colour where no zone lies.</summary>
    public required Vector3 Colour { get; init; }

    /// <summary>Its zones; a later one lies over those before it.</summary>
    public ImmutableArray<CoatZone> Zones { get; init; } = [];

    /// <summary>How far brightness varies from place to place, as a share: tufts, dust, moult.</summary>
    public float Mottle { get; init; } = 0.2f;

    /// <summary>How far one animal's whole coat may be lighter or darker than another's, as a share.</summary>
    public float Variety { get; init; } = 0.1f;

    /// <summary>The other end of what one animal's coat may look like, as what every colour of it is multiplied by: each animal lies somewhere between this and the coat's own colours. One, the
    /// default, for coats that differ in brightness alone.</summary>
    public Vector3 Other { get; init; } = Vector3.One;

    /// <summary>
    /// The size of one tile of the material's texture, in metres. The mesh gets texture coordinates that run along each part, so hair lies along legs, neck and head. 0 for
    /// none: then the mesh has the fewest vertices.
    /// </summary>
    public float MetresPerTile { get; init; } = 0.5f;

    internal void Write(ref RecipeWriter writer)
    {
        Write(ref writer, Colour);
        writer.Write(Zones.Length);
        foreach (var zone in Zones)
        {
            writer.Write(zone.Part);
            Write(ref writer, zone.Colour);
            writer.Write(zone.From);
            writer.Write(zone.To);
            writer.Write(zone.Around);
            writer.Write(zone.Width);
            writer.Write(zone.Soft);
            writer.Write(zone.SoftAround);
            writer.Write(zone.IsInside);
        }

        writer.Write(Mottle);
        writer.Write(Variety);
        Write(ref writer, Other);
        writer.Write(MetresPerTile);
    }

    private static void Write(ref RecipeWriter writer, Vector3 colour)
    {
        writer.Write(colour.X);
        writer.Write(colour.Y);
        writer.Write(colour.Z);
    }
}

/// <summary>A patch of an <see cref="AnimalCoat"/> on one part of the animal, on both if there are two of it.</summary>
/// <param name="Part">The part's name in the <see cref="AnimalPlan"/>.</param>
/// <param name="Colour">Its colour, as a linear albedo.</param>
[VisualOutput]
public readonly record struct CoatZone(string Part, Vector3 Colour)
{
    /// <summary>Where along the part it begins, counted in <see cref="AnimalPart.Sections"/>; the part's beginning by default.</summary>
    public float From { get; init; } = -10;

    /// <summary>Where it ends; the part's end by default.</summary>
    public float To { get; init; } = 100;

    /// <summary>
    /// Where around the part its middle lies, in half turns: 0 above, or in front on a part that hangs down, and 1 below or behind. On one of a pair, above 0
    /// is the side towards the other, such as the inside of a leg, and below 0 the outside. On any other part a zone lies on both sides.
    /// </summary>
    public float Around { get; init; }

    /// <summary>How far it reaches from there to each side, in half turns; 1, the default, is all round.</summary>
    public float Width { get; init; } = 1;

    /// <summary>Over what length it fades at its beginning and end, in sections.</summary>
    public float Soft { get; init; } = 0.6f;

    /// <summary>Over what width it fades at its sides, in half turns.</summary>
    public float SoftAround { get; init; } = 0.1f;

    /// <summary>Whether it is what one sees inside the part's hollows (<see cref="AnimalPart.Hollows"/>), such as a nostril's dark, and nowhere else. Where along and around doesn't count then.</summary>
    public bool IsInside { get; init; }

    // How much of the coat is of this zone at a place. Around is towards the other of a pair.
    internal double At(double along, double around, bool isPaired)
    {
        var there = Smooth(((along - From) / Soft) + 0.5) * Smooth(((To - along) / Soft) + 0.5);
        if (Width >= 1 || there <= 0)
        {
            return there;
        }

        var off = (isPaired ? around : Math.Abs(around)) - Around;
        off -= 2 * Math.Round(off / 2);
        return there * Smooth(((Width - Math.Abs(off)) / SoftAround) + 0.5);
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
