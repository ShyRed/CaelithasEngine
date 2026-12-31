using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Staffs;

/// <summary>How wide a staff's blade is at a height.</summary>
/// <param name="At">Metres above where the head begins.</param>
/// <param name="Left">How far it reaches to +X from the staff's middle, in metres.</param>
/// <param name="Right">How far to −X; another number than <paramref name="Left"/> makes a blade with one edge.</param>
public readonly record struct StaffPoint(float At, float Left, float Right)
{
    /// <summary>As wide on both sides.</summary>
    /// <param name="at">Metres above where the head begins.</param>
    /// <param name="half">How far it reaches to either side, in metres.</param>
    public StaffPoint(float at, float half)
        : this(at, half, half)
    {
    }
}

/// <summary>Two short arms that stand off below a blade, one to either side.</summary>
/// <param name="At">How high above where the head begins their middle leaves it, in metres.</param>
/// <param name="Reach">How far from the staff's middle they reach, in metres.</param>
/// <param name="Width">How wide they are where they leave it, in metres.</param>
/// <param name="TipWidth">How wide at their ends.</param>
/// <param name="Rise">How much higher their ends are than where they leave it, in metres.</param>
public readonly record struct StaffLugs(float At, float Reach, float Width, float TipWidth, float Rise = 0);

/// <summary>What sits on a staff's upper end: a spear's iron, a glaive's blade, a paddle.</summary>
/// <param name="Blade">Its outline from its foot up to its tip, two points or more, each higher than the one before. It flows through them; the last one's height is how long the head is.</param>
/// <param name="Thickness">How thick the blade is in its middle, in metres. Towards the tip it gets thinner.</param>
public readonly record struct StaffHead(ImmutableArray<StaffPoint> Blade, float Thickness)
{
    /// <summary>How much of the blade slopes to its edges, from above 0, flat with a narrow edge, to 1, a ridge along its middle.</summary>
    public float Ridge { get; init; } = 1;

    /// <summary>How long the socket is that goes over the shaft, in metres; 0 for none, as a paddle is of one piece with its shaft.</summary>
    public float Socket { get; init; }

    /// <summary>The arms below the blade, if any.</summary>
    public StaffLugs? Lugs { get; init; }

    /// <summary>What it reflects, linear, from 0 to 1. For a wooden head it is left out: that has the shaft's colour.</summary>
    public Vector3 Metal { get; init; } = new(0.37f, 0.335f, 0.285f);

    /// <summary>Whether it is of the shaft's wood instead of metal.</summary>
    public bool IsWood { get; init; }

    /// <summary>How long it is, in metres.</summary>
    public float Length => Blade.IsDefaultOrEmpty ? 0 : Blade[^1].At;
}

/// <summary>Leather wound round a shaft.</summary>
/// <param name="From">From how high above the ground, in metres.</param>
/// <param name="To">To how high.</param>
/// <param name="Colour">Its colour, linear, from 0 to 1.</param>
/// <param name="Nails">How many rows of nails hold it, four to a row, from 0 to 12.</param>
public readonly record struct StaffWrap(float From, float To, Vector3 Colour, int Nails = 0);

/// <summary>A long round shaft and what sits on it: a spear, a glaive, a paddle, a walking staff (docs/design/staffs.md).</summary>
/// <remarks>It stands on its foot, which is its origin, along +Y. A blade lies across, with its edges to ±X. Begin with <see cref="Spear"/> or with a bare shaft.</remarks>
/// <example>
/// <code>
/// MeshBundle spear = new StaffGenerator().Generate(StaffRecipe.Spear(seed), context);
/// var stick = new StaffRecipe(seed) { Length = 1.35f, Radius = 0.014f, Crook = 0.012f };
/// </code>
/// </example>
/// <param name="Seed">Picks how the shaft is crooked and how its colour varies.</param>
public readonly record struct StaffRecipe(Seed Seed) : IRecipe
{
    /// <summary>How long it is with its head, in metres.</summary>
    public float Length { get; init; } = 1.8f;

    /// <summary>How thick the shaft is at its foot, as a radius in metres.</summary>
    public float Radius { get; init; } = 0.015f;

    /// <summary>How thick at its upper end, as a radius in metres.</summary>
    public float TopRadius { get; init; } = 0.0135f;

    /// <summary>How far the shaft strays from straight, in metres. Its two ends are in line.</summary>
    public float Crook { get; init; } = 0.004f;

    /// <summary>The colour of the wood, linear, from 0 to 1.</summary>
    public Vector3 Wood { get; init; } = new(0.3f, 0.2f, 0.115f);

    /// <summary>How long the iron shoe at its foot is, in metres; 0 for none.</summary>
    public float Shoe { get; init; }

    /// <summary>What the shoe reflects, linear, from 0 to 1.</summary>
    public Vector3 ShoeMetal { get; init; } = new(0.2f, 0.185f, 0.165f);

    /// <summary>What sits on it; null for a bare shaft.</summary>
    public StaffHead? Head { get; init; }

    /// <summary>What is wound round it, if anything.</summary>
    public StaffWrap? Wrap { get; init; }

    /// <summary>
    /// A foot soldier's spear, by the measures of a western European one of the 15th century (Metropolitan Museum of Art, 14.25.394: 233 cm long, its head 50 cm by 9.5 cm, 2.6 kg): a long leaf with a
    /// ridge, two small lugs under it, and leather nailed on below.
    /// </summary>
    /// <param name="seed">The Seed.</param>
    public static StaffRecipe Spear(Seed seed) => new(seed)
    {
        Length = 2.33f, Radius = 0.018f, TopRadius = 0.0178f, Shoe = 0.09f, Wood = new(0.165f, 0.098f, 0.05f),
        Head = new StaffHead([new(0.1f, 0.0135f), new(0.125f, 0.015f), new(0.187f, 0.0235f), new(0.215f, 0.023f), new(0.28f, 0.018f), new(0.351f, 0.013f), new(0.422f, 0.0075f), new(0.487f, 0.003f), new(0.502f, 0)], 0.015f)
        {
            Socket = 0.13f, Lugs = new StaffLugs(0.0565f, 0.0475f, 0.041f, 0.016f, 0.0125f),
        },
        Wrap = new StaffWrap(1.66f, 1.826f, new(0.03f, 0.022f, 0.017f), 3),
    };

    /// <summary>How high the shaft itself ends, in metres above the ground: inside the head, if there is one.</summary>
    public float ShaftTop => Head is { } head
        ? Length - head.Length + (head.Socket > 0 ? 0.42f * head.Socket : Math.Min(head.Blade[0].At + (6 * TopRadius), 0.7f * head.Length))
        : Length;

    /// <summary>How thick the shaft is at a height, as a radius in metres: for a fist that closes round it.</summary>
    /// <param name="height">Metres above the ground.</param>
    public float RadiusAt(float height) => Radius + ((TopRadius - Radius) * Math.Clamp(height / ShaftTop, 0, 1));

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        Within(Length, 0.2f, 10, nameof(Length));
        Within(Radius, 0.004f, Math.Min(0.1f, 0.1f * Length), nameof(Radius));
        Within(TopRadius, 0.004f, 2 * Radius, nameof(TopRadius));
        Within(Crook, 0, 0.05f * Length, nameof(Crook));
        Within(Shoe, Shoe == 0 ? 0 : 0.02f, 0.3f * Length, nameof(Shoe));
        Colour(Wood, nameof(Wood));
        Colour(ShoeMetal, nameof(ShoeMetal));
        if (Head is { } head)
        {
            if (head.Blade.IsDefault || head.Blade.Length < 2)
            {
                throw new ArgumentException($"A staff's {nameof(StaffHead.Blade)} has two points at least, its foot and its tip. For a bare shaft leave out the {nameof(Head)}.");
            }

            for (var i = 0; i < head.Blade.Length; i++)
            {
                var (at, left, right) = head.Blade[i];
                if (!(at >= 0 && left >= 0 && right >= 0 && float.IsFinite(at + left + right)) || (i > 0 && at <= head.Blade[i - 1].At))
                {
                    throw new ArgumentException($"Point {i} of the {nameof(StaffHead.Blade)} is {head.Blade[i]}: each one lies higher than the one before, and no width is below 0.");
                }
            }

            Within(head.Length, 0.02f, 0.8f * Length, "Head.Length");
            Within(head.Thickness, 0.001f, 0.2f, "Head.Thickness");
            Within(head.Ridge, 0.05f, 1, "Head.Ridge");
            Within(head.Socket, 0, head.Length, "Head.Socket");
            Colour(head.Metal, "Head.Metal");
            if (head.Lugs is { } lugs)
            {
                Within(lugs.At, 0, head.Length, "Head.Lugs.At");
                Within(lugs.Reach, TopRadius, 1, "Head.Lugs.Reach");
                Within(lugs.Width, 0.002f, 0.3f, "Head.Lugs.Width");
                Within(lugs.TipWidth, 0.001f, 0.3f, "Head.Lugs.TipWidth");
                Within(lugs.Rise, -1, 1, "Head.Lugs.Rise");
            }
        }

        if (Wrap is { } wrap)
        {
            Within(wrap.From, Shoe, ShaftTop, "Wrap.From");
            Within(wrap.To, wrap.From + 0.01f, ShaftTop, "Wrap.To");
            Within(wrap.Nails, 0, 12, "Wrap.Nails");
            Colour(wrap.Colour, "Wrap.Colour");
        }

        static void Colour(Vector3 c, string name)
        {
            Within(Math.Min(c.X, Math.Min(c.Y, c.Z)), 0, 1, name);
            Within(Math.Max(c.X, Math.Max(c.Y, c.Z)), 0, 1, name);
        }

        static void Within(float value, float least, float most, string name)
        {
            if (!(value >= least && value <= most))
            {
                throw new ArgumentException($"A staff's {name} is from {least} to {most}, not {value}.");
            }
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        Numbers(ref writer, Length, Radius, TopRadius, Crook, Wood.X, Wood.Y, Wood.Z, Shoe, ShoeMetal.X, ShoeMetal.Y, ShoeMetal.Z);
        writer.Write(Head is null ? 0 : Head.Value.Blade.Length);
        if (Head is { } head)
        {
            foreach (var (at, left, right) in head.Blade)
            {
                Numbers(ref writer, at, left, right);
            }

            Numbers(ref writer, head.Thickness, head.Ridge, head.Socket, head.Metal.X, head.Metal.Y, head.Metal.Z, head.IsWood ? 1 : 0);
            var lugs = head.Lugs ?? default;
            Numbers(ref writer, lugs.At, lugs.Reach, lugs.Width, lugs.TipWidth, lugs.Rise);
        }

        var wrap = Wrap ?? default;
        Numbers(ref writer, wrap.From, wrap.To, wrap.Colour.X, wrap.Colour.Y, wrap.Colour.Z, wrap.Nails);

        static void Numbers(ref RecipeWriter writer, params ReadOnlySpan<float> numbers)
        {
            foreach (var number in numbers)
            {
                writer.Write(number);
            }
        }
    }
}
