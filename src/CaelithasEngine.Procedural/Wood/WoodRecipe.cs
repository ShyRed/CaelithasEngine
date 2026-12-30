using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>How an end of a piece of wood was made.</summary>
public enum WoodEnd
{
    /// <summary>Cut across by a saw: flat, and rarely quite square.</summary>
    Sawn,

    /// <summary>Cut to a blunt point by an axe, from several sides: a stake, or a felled trunk.</summary>
    Chopped,

    /// <summary>Broken off: splinters of all lengths.</summary>
    Broken,
}

/// <summary>The input of the <see cref="WoodGenerator"/>: a dead piece of a trunk or a branch, such as a log, a post or a stick.</summary>
/// <remarks>
/// It lies along X with its middle on the origin and Y up. The bark's own look comes with the material a game gives it, of whatever
/// Tree Species. <see cref="WoodPile"/> lays pieces out.
/// </remarks>
/// <example>
/// <code>
/// var log = WoodRecipe.Firewood(Seed.From(3)) with { Burnt = 0.6 };
/// var post = new WoodRecipe(Seed.From(4)) { Length = 1.6, Thickness = 0.12, From = WoodEnd.Chopped };
/// </code>
/// </example>
/// <param name="Seed">Picks how it bends, its bumps and where it splinters and burns first.</param>
public readonly record struct WoodRecipe(Seed Seed) : IRecipe
{
    /// <summary>Its length in metres, 0.02 to 30: half a metre by default. At least as long as it is thick.</summary>
    public double Length { get; init; } = 0.5;

    /// <summary>How thick it is where it is thickest, in metres, 0.005 to 3: 12 cm by default.</summary>
    public double Thickness { get; init; } = 0.12;

    /// <summary>How much thinner it is at its far end, as a share: 0.06 by default, 0 to 0.9.</summary>
    public double Taper { get; init; } = 0.06;

    /// <summary>How far its middle lies off a straight line, as a share of its length: 0.015 by default, 0 to 0.2.</summary>
    public double Crook { get; init; } = 0.015;

    /// <summary>Into how many wedges its trunk was split, of which it is one: 1, the whole trunk with bark all round, by default; 2 for a half, up to 8.</summary>
    public int Split { get; init; } = 1;

    /// <summary>The end at -X: sawn by default.</summary>
    public WoodEnd From { get; init; } = WoodEnd.Sawn;

    /// <summary>The end at +X: sawn by default.</summary>
    public WoodEnd To { get; init; } = WoodEnd.Sawn;

    /// <summary>How much of it is charred, 0 to 1: none by default. Before the black it is scorched brown for a few centimetres.</summary>
    /// <remarks>
    /// Only the look: shape, mass and collider stay. For wood that burns down a game asks for a few steps one after the other, such as
    /// each tenth, on a worker; what makes it burn is the game's own.
    /// </remarks>
    public double Burnt { get; init; }

    /// <summary>Where along it the fire is, from 0 at -X to 1 at +X: 0 by default.</summary>
    public double BurntFrom { get; init; }

    /// <summary>A log for a fire: half a metre long and split as firewood is, one in three left round.</summary>
    /// <param name="seed">The Seed, which also picks how it was split and how thick it is.</param>
    public static WoodRecipe Firewood(Seed seed) => new(seed)
    {
        Length = 0.45 + (0.1 * seed.At(0).ToUnitDouble()),
        Thickness = 0.085 + (0.05 * seed.At(1).ToUnitDouble()),
        Split = (int)(seed.At(2).Value % 6) switch { 0 or 1 => 1, 2 => 2, 3 or 4 => 4, _ => 3 },
    };

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Length is >= 0.02 and <= 30 && Thickness is >= 0.005 and <= 3 && Thickness <= Length))
        {
            throw new ArgumentException($"A piece of wood is 0.02 to 30 m long and 0.005 to 3 m thick, and at least as long as thick, not {Length} by {Thickness} m.");
        }

        if (!(Taper is >= 0 and <= 0.9 && Crook is >= 0 and <= 0.2 && Split is >= 1 and <= 8 && Burnt is >= 0 and <= 1 && BurntFrom is >= 0 and <= 1) || !Enum.IsDefined(From) || !Enum.IsDefined(To))
        {
            throw new ArgumentException($"A piece of wood needs a Taper of 0 to 0.9, a Crook of 0 to 0.2, a Split of 1 to 8, Burnt and BurntFrom of 0 to 1 and ends that are a WoodEnd, not {this}.");
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Length);
        writer.Write(Thickness);
        writer.Write(Taper);
        writer.Write(Crook);
        writer.Write(Split);
        writer.Write((int)From);
        writer.Write((int)To);
        writer.Write(Burnt);
        writer.Write(BurntFrom);
    }
}
