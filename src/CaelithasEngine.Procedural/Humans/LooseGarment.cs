using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>A Garment that hangs round the body with room to spare, sewn of one or more <see cref="GarmentWrap"/>s: a tunic, a skirt, a coat.</summary>
/// <remarks>
/// Its pieces are pushed into one another with a seam and not joined. It fits anything with bones and a skin (<see cref="GarmentForm"/>), a scarecrow
/// too, and what it covers of a body isn't built.
/// </remarks>
/// <example>
/// <code>
/// // The same tunic, longer and red.
/// var tunic = Garment.Tunic with { Colour = new(0.2f, 0.04f, 0.03f), Wraps = [Garment.Tunic.Wraps[0] with { To = 4.9f }, .. Garment.Tunic.Wraps[1..]] };
/// </code>
/// </example>
[VisualOutput]
public sealed record LooseGarment : Garment
{
    /// <summary>Its pieces.</summary>
    public required ImmutableArray<GarmentWrap> Wraps { get; init; }

    internal override void Check()
    {
        if (Wraps.IsDefaultOrEmpty)
        {
            throw new ArgumentException($"The {Name} has no pieces: give it at least one wrap.", nameof(Wraps));
        }

        foreach (var wrap in Wraps)
        {
            wrap.Check(Name);
        }
    }

    internal override void Write(ref RecipeWriter writer)
    {
        writer.Write("loose");
        base.Write(ref writer);
        writer.Write(Wraps.Length);
        foreach (var wrap in Wraps)
        {
            wrap.Write(ref writer);
        }
    }
}

/// <summary>One piece of a <see cref="LooseGarment"/>: cloth laid round a line of bones, at the skin's distance and some room.</summary>
[VisualOutput]
public sealed record GarmentWrap
{
    /// <summary>The line it is wrapped round: a place for each entry, in the middle of the joints named there. Along it counts 0 at the first, 1 at the second.</summary>
    public required ImmutableArray<ImmutableArray<string>> Axis { get; init; }

    /// <summary>The bones whose skin it lies on, and whose movement it follows. An arm isn't among those of a trunk, or the cloth would go round both.</summary>
    public required ImmutableArray<string> Over { get; init; }

    /// <summary>Where along the axis it begins.</summary>
    public required float From { get; init; }

    /// <summary>Where along the axis it ends.</summary>
    public required float To { get; init; }

    /// <summary>How it lies at places along the axis, in their order. Between two of them it changes evenly.</summary>
    public required ImmutableArray<GarmentStop> Stops { get; init; }

    /// <summary>How many folds run along it, all round.</summary>
    public int FoldCount { get; init; } = 9;

    /// <summary>From where along it has an inner side: where one looks up a skirt or into a slit. None by default, for a piece whose ends lie on something or
    /// inside another piece, as a sleeve's do: let its last stop come close to the skin.</summary>
    public float LinedFrom { get; init; } = float.PositiveInfinity;

    /// <summary>From where along it hangs down free: from there on it never comes closer to the axis again, and swings with <see cref="Swings"/>. None by default.</summary>
    public float HangsFrom { get; init; } = float.PositiveInfinity;

    /// <summary>The two bones, left and right, that move what hangs free, each the side it is on; the rest follows the last bones it lies on.</summary>
    public (string Left, string Right) Swings { get; init; } = ("", "");

    /// <summary>How much deeper it begins in front than behind, along the axis: a round neckline.</summary>
    public float Neckline { get; init; }

    /// <summary>Whether it lies on the pieces before it instead of on the skin, as a belt does on a tunic.</summary>
    public bool IsOnTop { get; init; }

    /// <summary>How uneven its end is, in metres.</summary>
    public float Uneven { get; init; }

    /// <summary>From where along it is slit in front, and how wide at its end, in radians to either side. None by default.</summary>
    public (float From, float Width) Slit { get; init; } = (float.PositiveInfinity, 0);

    /// <summary>Its rows and columns at Detail Level 0; every coarser one has fewer.</summary>
    public (int Rows, int Columns) Grid { get; init; } = (24, 48);

    /// <summary>A colour of its own in place of the Garment's, such as a belt's.</summary>
    public System.Numerics.Vector3? Colour { get; init; }

    internal void Check(string name)
    {
        if (Axis.IsDefault || Axis.Length < 2 || Over.IsDefaultOrEmpty || Stops.IsDefaultOrEmpty || !(From < To) || Grid.Rows < 2 || Grid.Columns < 6)
        {
            throw new ArgumentException($"A piece of the {name} needs an axis of two places at least, bones to lie on, a stop, an end after its beginning, 2 rows and 6 columns.", nameof(name));
        }

        for (var i = 1; i < Stops.Length; i++)
        {
            if (!(Stops[i].Along > Stops[i - 1].Along))
            {
                throw new ArgumentException($"The stops of a piece of the {name} lie one after another: {Stops[i].Along} comes after {Stops[i - 1].Along}.", nameof(name));
            }
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Axis.Length);
        foreach (var place in Axis)
        {
            writer.Write(string.Join('+', place));
        }

        writer.Write(string.Join('+', Over));
        writer.Write(From);
        writer.Write(To);
        writer.Write(Stops.Length);
        foreach (var stop in Stops)
        {
            writer.Write(stop.Along);
            writer.Write(stop.Room);
            writer.Write(stop.Folds);
            writer.Write(stop.Rings);
        }

        writer.Write(FoldCount);
        writer.Write(LinedFrom);
        writer.Write(HangsFrom);
        writer.Write(Swings.Left);
        writer.Write(Swings.Right);
        writer.Write(Neckline);
        writer.Write(IsOnTop);
        writer.Write(Uneven);
        writer.Write(Slit.From);
        writer.Write(Slit.Width);
        writer.Write(Grid.Rows);
        writer.Write(Grid.Columns);
        writer.Write(Colour is not null);
        writer.Write(Colour?.X ?? 0);
        writer.Write(Colour?.Y ?? 0);
        writer.Write(Colour?.Z ?? 0);
    }
}

/// <summary>How a <see cref="GarmentWrap"/> lies at one place along its axis.</summary>
/// <param name="Along">Where.</param>
/// <param name="Room">How far it is from the skin, in metres.</param>
/// <param name="Folds">How high the folds that run along it are, in metres.</param>
/// <param name="Rings">How high the creases that run round it are, in metres, as at an elbow or over a belt.</param>
[VisualOutput]
public readonly record struct GarmentStop(float Along, float Room, float Folds = 0, float Rings = 0);
