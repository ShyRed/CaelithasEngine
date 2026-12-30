using System.Collections;
using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which named features a body has beyond what its plates and rivers make: how much of each kind, and single ones by
/// hand. None unless asked for.</summary>
/// <remarks>
/// <para>
/// An amount is 0 for none, which is the default, a number for so many times what Earth has, or null for as much as the body
/// would have by itself. More of a kind only adds: those there were before stay where they are.
/// </para>
/// <para>
/// They stand in the ground before rain and rivers are worked out, so valleys, rain shadows and shores follow them. Lengths grow
/// and shrink with the body, as <see cref="Tectonics"/>' do.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var fire = new BodyRecipe { Seed = 12, Landforms = new Landforms { VolcanoChains = 3 } };
/// var natural = new BodyRecipe { Seed = 12, Landforms = Landforms.Natural };
/// var smoky = new BodyRecipe
/// {
///     Seed = 12,
///     Landforms = new Landforms { Pins = [new LandformPin("Old Smoky", LandformKind.Volcano, 12, -40) { Height = 5_000 }] },
/// };
/// </code>
/// </example>
public readonly record struct Landforms : IRecipe
{
    /// <summary>The most of a kind, in times Earth's.</summary>
    public const double MostAmount = 10;

    /// <summary>The most of <see cref="YoungRanges"/>.</summary>
    public const double MostYoungRanges = 2;

    private readonly LandformPins? _pins;

    /// <summary>Creates none of any kind; change it with <c>with</c>.</summary>
    public Landforms()
    {
    }

    /// <summary>As much of every kind as the body would have by itself, from its Seed and mass; but no <see cref="Archipelagos"/> and no
    /// craters yet, which change the ground of every planet made this way.</summary>
    public static Landforms Natural { get; } = new() { VolcanoChains = null, SteepVolcanoes = null, OldRanges = null, YoungRanges = null };

    /// <summary>How many hotspots under the crust build volcanoes, 0 to <see cref="MostAmount"/> times Earth's. A plate that
    /// moves over one carries each volcano away, so they stand in a row: the youngest is the highest, older ones sink until the
    /// sea covers them. Without plates there is one large volcano over each.</summary>
    public double? VolcanoChains { get; init; } = 0;

    /// <summary>How many steep single volcanoes with a crater there are, 0 to <see cref="MostAmount"/> times Earth's, such as Fuji: most on
    /// land behind a trench, where one plate goes under another, and a few elsewhere. A body with short trenches has room for few.</summary>
    public double? SteepVolcanoes { get; init; } = 0;

    /// <summary>How many worn mountain ranges lie inside continents, 0 to <see cref="MostAmount"/> times Earth's: long, broad and low, where
    /// plates met long ago. A body with little land has room for few.</summary>
    public double? OldRanges { get; init; } = 0;

    /// <summary>How far mountain land that still rises stands in walls and sharp crests, 0 to <see cref="MostYoungRanges"/>: 1 is like the
    /// Alps, 0 leaves it to soft hills. It moves no river, no coast and no lake, and leaves worn ranges, volcanoes and low hills as they
    /// are. It needs no other Bake: only the ground close up changes.</summary>
    /// <remarks>Null asks for as much as the body would have by itself, 0.6 to 1.4 where it has plates.</remarks>
    public double? YoungRanges { get; init; } = 0;

    /// <summary>How much of a body's shelves is thick with small islands, 0 to <see cref="MostAmount"/> times Earth's: archipelagos such as the
    /// Baltic's or Dalmatia's, some 100 to 500 km wide, with some 30 islands of over 1 km² on each 1,000 km². What they are like says
    /// <see cref="Islands"/>. A body without sea or without land has no shelf and none.</summary>
    /// <remarks>Null asks for as many as the body would have by itself. <see cref="Natural"/> has none for now: it would change every body made
    /// with it.</remarks>
    public double? Archipelagos { get; init; } = 0;

    /// <summary>What the islands of <see cref="Archipelagos"/> and of pinned ones are like.</summary>
    public IslandShape Islands { get; init; } = new();

    /// <summary>How long the ground has kept its craters, in millions of years, 0 to 4,200: 0 for none, 3,300 for the Moon's dark plains, 4,000 for
    /// its highlands. Older ground has the same craters and more of them, and they are more worn. Null for as long as the body would by itself: a dead
    /// one nearly for ever, one with plates far less. A body with a sea or rain has no craters for now, and <see cref="BodyRecipe.Check"/> says so.</summary>
    public double? ResurfacingAge { get; init; } = 0;

    /// <summary>What the craters are like, besides how many and how old.</summary>
    public CraterShape Craters { get; init; } = new();

    /// <summary>How high volcanoes of all kinds are, 0 to 3 times the usual; steep ones only until rubble would slide. Pinned ones with a height of their own keep that.</summary>
    public double VolcanoHeight { get; init; } = 1;

    /// <summary>Single ones placed by hand, besides those there are, up to <see cref="LandformPins.Most"/>. Another Seed leaves
    /// them where they are. Two steep volcanoes need room between their feet, up to 55 km on a body like Earth: the later
    /// one of two that come nearer is left out, and <see cref="BodyRecipe.Check"/> says so (<see cref="Climate.BodyConstraint.Landforms"/>).</summary>
    public LandformPins Pins
    {
        get => _pins ?? LandformPins.None;

        // No pins are written in one way only, as two Recipes are compared by their fields.
        init => _pins = value is { Count: > 0 } ? value : null;
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        // Only what is asked for, each under its name: so a kind that joins later moves no body made before.
        if (VolcanoChains is not 0)
        {
            writer.Write("volcano-chains");
            writer.Write(VolcanoChains);
        }

        if (SteepVolcanoes is not 0)
        {
            writer.Write("steep-volcanoes");
            writer.Write(SteepVolcanoes);
        }

        if (OldRanges is not 0)
        {
            writer.Write("old-ranges");
            writer.Write(OldRanges);
        }

        if (YoungRanges is not 0)
        {
            writer.Write("young-ranges");
            writer.Write(YoungRanges);
        }

        if (Archipelagos is not 0)
        {
            writer.Write("archipelagos");
            writer.Write(Archipelagos);
        }

        if (Islands != new IslandShape())
        {
            writer.Write("islands");
            Islands.Write(ref writer);
        }

        if (ResurfacingAge is not 0)
        {
            writer.Write("resurfacing-age");
            writer.Write(ResurfacingAge);
        }

        if (Craters != new CraterShape())
        {
            writer.Write("craters");
            Craters.Write(ref writer);
        }

        if (VolcanoHeight != 1)
        {
            writer.Write("volcano-height");
            writer.Write(VolcanoHeight);
        }

        foreach (var pin in Pins)
        {
            writer.Write("pin");
            pin.Write(ref writer);
        }
    }

    internal Landforms Nearest(string name, double radius) => this with
    {
        VolcanoChains = BodyRecipe.Within(name, nameof(VolcanoChains), VolcanoChains, 0, MostAmount),
        SteepVolcanoes = BodyRecipe.Within(name, nameof(SteepVolcanoes), SteepVolcanoes, 0, MostAmount),
        OldRanges = BodyRecipe.Within(name, nameof(OldRanges), OldRanges, 0, MostAmount),
        YoungRanges = BodyRecipe.Within(name, nameof(YoungRanges), YoungRanges, 0, MostYoungRanges),
        Archipelagos = BodyRecipe.Within(name, nameof(Archipelagos), Archipelagos, 0, MostAmount),
        Islands = Islands.Nearest(name),
        ResurfacingAge = BodyRecipe.Within(name, nameof(ResurfacingAge), ResurfacingAge, 0, CraterField.Oldest),
        Craters = Craters.Nearest(name, radius),
        VolcanoHeight = BodyRecipe.Within(name, nameof(VolcanoHeight), VolcanoHeight, 0, 3),
        Pins = Pins.Nearest(name, radius),
    };
}

/// <summary>What a <see cref="LandformPin"/> places.</summary>
public enum LandformKind
{
    /// <summary>One volcano.</summary>
    Volcano,

    /// <summary>A hotspot with all the volcanoes it built.</summary>
    VolcanoChain,

    /// <summary>A worn mountain range, wherever it is put: in the sea it is a ridge.</summary>
    OldRange,

    /// <summary>One steep volcano with a crater, 6 to 25 km from its middle to its foot on a body like Earth. It stands alone: one
    /// too near to another pinned before it is left out (<see cref="Landforms.Pins"/>).</summary>
    SteepVolcano,

    /// <summary>A stretch of sea full of small islands (<see cref="Landforms.Islands"/>), in the deep sea too. What of it lies on land stays
    /// land.</summary>
    Archipelago,

    /// <summary>One crater, from a bowl to a basin with a flat floor and a peak, as its width asks for. Older ones it lies on are gone where it is; younger
    /// ones lie in it.</summary>
    Crater,
}

/// <summary>A Landform placed by hand. What it leaves open is as usual for its kind.</summary>
/// <param name="Name">What the game calls it. Small differences between volcanoes of a chain come from it.</param>
/// <param name="Kind">What it is.</param>
/// <param name="LatitudeDegrees">−90 (south) to 90 (north).</param>
/// <param name="LongitudeDegrees">East of the body's own zero.</param>
public readonly record struct LandformPin(string Name, LandformKind Kind, double LatitudeDegrees, double LongitudeDegrees) : IRecipe
{
    // As shares of the radius. The coarse map can't hold a narrower one: at three of its cells little more than half is left.
    private const double LeastWidth = 120.0 / 6_371;
    private const double MostWidth = 0.5;
    private const double LeastLength = 0.05;
    private const double MostShare = 0.15;

    // Of a steep volcano: it must stay within the cells next to its own. No real one is higher for its width.
    private const double LeastSteepWidth = 12.0 / 6_371;
    private const double MostSteepWidth = 50.0 / 6_371;
    private const double MostSteepness = 0.3;

    // Of a crater, over its width: its wall would slide.
    private const double MostDepth = 0.25;

    // Of islands some km wide: higher ones would be needles.
    private const double MostIsland = 1.2 / 6_371;

    // Olympus Mons, the highest known, has some 22 to 26 km. The Climate's air gets colder with height without an end.
    private const double MostHeight = 30_000;

    /// <summary>How far its highest summit stood over the sea, or over the ground around it where that is higher, when it was young, in
    /// metres, up to 30 km and to 15% of the radius. With its <see cref="Age"/> it sinks and rivers wear it down.
    /// Of an old range it is about the crest's height over the land around before rivers, which take a third or so. Of an archipelago it is about
    /// its highest top's, up to 0.02% of the radius. Of a crater it is how
    /// deep it lies under its rim now, up to a quarter of its width.</summary>
    public double? Height { get; init; }

    /// <summary>From foot to foot of a volcano, or across a range or an archipelago, in metres: 2% to half of the radius, and 0.2 to 0.8% for a steep one. A steep one is
    /// at most 0.3 times as high as it is wide. A crater's is from rim to rim, 25 m to 0.3 of the radius.</summary>
    public double? Width { get; init; }

    /// <summary>A single volcano's age in millions of years, 0 to 200. Up to 1 it has its full height. From 4 on rivers cut it like any
    /// other mountain, and on wet land they leave little of it after 40.
    /// A crater's may be up to 4,200: small impacts and the body's air wear it by that.</summary>
    public double Age { get; init; }

    /// <summary>How long a chain or a range is, in metres, up to the radius, a range at least 5% of it. Null for what the plate's speed gives, or 1,500 km on a body
    /// like Earth.</summary>
    public double? Length { get; init; }

    /// <summary>Where the older volcanoes of a chain lie, or which way a range runs, in degrees from north over east. Null for the way
    /// the plate moves, and for any way.</summary>
    public double? HeadingDegrees { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write((int)Kind);
        writer.Write(LatitudeDegrees);
        writer.Write(LongitudeDegrees);
        writer.Write(Height);
        writer.Write(Width);
        writer.Write(Age);
        writer.Write(Length);
        writer.Write(HeadingDegrees);
    }

    internal LandformPin Nearest(string name, double radius)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ArgumentOutOfRangeException(name, Name, "A pinned Landform needs a name.");
        }

        if (Kind is not (LandformKind.Volcano or LandformKind.VolcanoChain or LandformKind.OldRange or LandformKind.SteepVolcano or LandformKind.Archipelago or LandformKind.Crater))
        {
            throw new ArgumentOutOfRangeException(name, Kind, $"The pinned Landform '{Name}' is of no kind there is: expected Volcano, VolcanoChain, OldRange, SteepVolcano, Archipelago or Crater.");
        }

        if (Kind == LandformKind.Crater)
        {
            var across = BodyRecipe.Within(name, nameof(Width), Width, CraterShape.LeastSmallest, CraterField.MostShare * radius);
            return this with
            {
                LatitudeDegrees = BodyRecipe.Within(name, nameof(LatitudeDegrees), LatitudeDegrees, -90, 90),
                LongitudeDegrees = BodyRecipe.Within(name, nameof(LongitudeDegrees), LongitudeDegrees, -360, 360),
                Height = BodyRecipe.Within(name, nameof(Height), Height, 0, MostDepth * (across ?? (CraterField.Usual * radius))),
                Width = across,
                Age = BodyRecipe.Within(name, nameof(Age), Age, 0, CraterField.Oldest),
                Length = null,
                HeadingDegrees = null,
            };
        }

        var isSteep = Kind == LandformKind.SteepVolcano;
        var width = BodyRecipe.Within(name, nameof(Width), Width, (isSteep ? LeastSteepWidth : LeastWidth) * radius, (isSteep ? MostSteepWidth : MostWidth) * radius);
        var most = Kind == LandformKind.Archipelago ? MostIsland * radius : Math.Min(MostHeight, isSteep ? MostSteepness * (width ?? (SteepVolcanoes.UsualWidth * radius)) : MostShare * radius);
        return this with
        {
            LatitudeDegrees = BodyRecipe.Within(name, nameof(LatitudeDegrees), LatitudeDegrees, -90, 90),
            LongitudeDegrees = BodyRecipe.Within(name, nameof(LongitudeDegrees), LongitudeDegrees, -360, 360),
            Height = BodyRecipe.Within(name, nameof(Height), Height, 0, most),
            Width = width,
            Age = BodyRecipe.Within(name, nameof(Age), Age, 0, 200),
            Length = BodyRecipe.Within(name, nameof(Length), Length, Kind == LandformKind.OldRange ? LeastLength * radius : 0, radius),
            HeadingDegrees = BodyRecipe.Within(name, nameof(HeadingDegrees), HeadingDegrees, -360, 360),
        };
    }
}

/// <summary>The pinned Landforms of a body, equal to others that hold the same ones in the same order.</summary>
[CollectionBuilder(typeof(LandformPins), nameof(Of))]
public sealed class LandformPins : IReadOnlyList<LandformPin>, IEquatable<LandformPins>
{
    /// <summary>The most a body takes.</summary>
    public const int Most = 64;

    private readonly LandformPin[] _pins;

    private LandformPins(LandformPin[] pins) => _pins = pins;

    /// <summary>No pins.</summary>
    public static LandformPins None { get; } = new([]);

    /// <inheritdoc/>
    public int Count => _pins.Length;

    /// <inheritdoc/>
    public LandformPin this[int index] => _pins[index];

    /// <summary>These ones; <c>[one, two]</c> does the same.</summary>
    /// <exception cref="ArgumentException">There are more than <see cref="Most"/>, or two share a name.</exception>
    public static LandformPins Of(ReadOnlySpan<LandformPin> pins)
    {
        if (pins.Length > Most)
        {
            throw new ArgumentException($"A body takes {Most} pinned Landforms, not {pins.Length}.", nameof(pins));
        }

        for (var k = 1; k < pins.Length; k++)
        {
            foreach (ref readonly var other in pins[..k])
            {
                if (other.Name == pins[k].Name)
                {
                    throw new ArgumentException($"Two pinned Landforms are called '{other.Name}': give each a name of its own.", nameof(pins));
                }
            }
        }

        return pins.IsEmpty ? None : new LandformPins(pins.ToArray());
    }

    /// <inheritdoc/>
    public bool Equals(LandformPins? other) => other is not null && _pins.AsSpan().SequenceEqual(other._pins);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as LandformPins);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var pin in _pins)
        {
            hash.Add(pin);
        }

        return hash.ToHashCode();
    }

    /// <inheritdoc/>
    public IEnumerator<LandformPin> GetEnumerator() => ((IEnumerable<LandformPin>)_pins).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal LandformPins Nearest(string name, double radius) =>
        _pins.Length == 0 ? this : new LandformPins(Array.ConvertAll(_pins, pin => pin.Nearest(name, radius)));
}
