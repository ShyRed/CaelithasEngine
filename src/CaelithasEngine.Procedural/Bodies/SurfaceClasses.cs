using System.Numerics;
using System.Collections;
using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The kinds of ground a body has, in order: the first row that fits a place covers it.</summary>
/// <remarks>
/// <para>
/// A Recipe that names no table has <see cref="Default"/>. Where no row fits, the ground has no class, so a last row that asks for
/// nothing takes all that is left.
/// </para>
/// <para>
/// Tables are equal when they hold the same rows in the same order. The numbers behind the default one, and where Earth fits it
/// and where not: docs/research/surface-classes.md.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var barren = recipe with { SurfaceClasses = SurfaceClasses.Lifeless };               // rain, but nothing grows
/// var plain = recipe with { SurfaceClasses = SurfaceClasses.None };                    // no classes at all
/// var salt = recipe with { SurfaceClasses = [new SurfaceClass("salt")] };              // one kind everywhere, the sea's floor too
/// var mossy = recipe with
/// {
///     SurfaceClasses = SurfaceClasses.Default.Before("tundra", new SurfaceClass("moss") { Warmest = (275, 281), Wetness = (3, null) }),
/// };
/// var name = mossy.SurfaceClasses[map.Layer&lt;byte&gt;("class")[cell]].Name;               // 255 where no row fits
/// </code>
/// </example>
[CollectionBuilder(typeof(SurfaceClasses), nameof(Of))]
[GameplayOutput]
public sealed class SurfaceClasses : IReadOnlyList<SurfaceClass>, IEquatable<SurfaceClasses>
{
    /// <summary>The most rows a table takes.</summary>
    public const int Most = SurfaceChunk.NoClass;

    private const double Freezing = BodyClimate.Freezing;

    // Degrees from which on bare rock shows, and no snow stays that could become ice.
    private const double Steep = 35;

    // How young ground is at least that a volcano left and nothing has buried since.
    private const double Grown = 0.3;

    // The least that falls in a year for snow to be seen, in metres of water.
    private const double LeastSnow = 0.02;

    private readonly SurfaceClass[] _rows;

    // For each row, a bit for each of Rules it asks for.
    private readonly ulong[] _rules;

    private SurfaceClasses(SurfaceClass[] rows, ClassEdges? edges = null)
    {
        (_rows, Edges) = (rows, edges ?? DefaultEdges);
        Rules = [.. rows.SelectMany(RulesOf).Distinct()];
        _rules = [.. rows.Select(row => RulesOf(row).Aggregate(0UL, (bits, rule) => bits | (1UL << Array.IndexOf(Rules, rule))))];

        static IEnumerable<GroundNear> RulesOf(SurfaceClass row)
        {
            if (row.Below is { } below)
            {
                yield return new GroundNear(below.Steeper, below.Reach);
            }

            if (row.Beside is { } beside)
            {
                yield return new GroundNear(null, beside);
            }

            if (row.Hollow is { } hollow)
            {
                yield return new GroundNear(null, hollow.Reach) { Hollow = hollow };
            }

            if (row.Patches is { } patches)
            {
                yield return new GroundNear(null, 0) { Patches = patches };
            }
        }
    }

    // Before the tables, which take it.
    private static ClassEdges DefaultEdges { get; } = new();

    /// <summary>No rows, so no ground has a class.</summary>
    public static SurfaceClasses None { get; } = new([]);

    /// <summary>Earth's Biomes where there is air and rain, and ice, lava and regolith for other worlds.</summary>
    /// <remarks>
    /// "water ice", "shallows", "sea", "lake", "river bed", "lava scree", "volcano scree", "scree", "wet scree", "ochre scree", "dry scree", "cold scree", "lava rock", "volcano rock", "rock", "wet rock", "ochre rock", "dry rock", "cold rock", "ice", "snow", "beach", "dry shore", "lava", "old lava", "ash", "mud flat", "salt flat", "river bank", "regolith", "polar desert", "tundra", "sand", "hot desert", "cold desert", "savanna", "tropical seasonal
    /// forest", "tropical rain forest", "boreal forest", "steppe", "woodland", "temperate rain forest", "temperate forest".
    /// Rock and its scree go by the Climate, "cold" where no other fits: without air too. "rock" and "scree" are the first of their five, so a row put
    /// before one of them goes before all five.
    /// Another version of the engine may have other rows or borders here, and says so with the stage's version. A game whose classes must
    /// stay as they are stores the rows with its save.
    /// </remarks>
    public static SurfaceClasses Default { get; } = Of(
    [
        // What lies on a frozen sea or lake. Glaciers, and ice on land, are "ice" below.
        new("water ice") { Liquid = SurfaceLiquid.Ice },

        // The sand of a beach goes on under the water.
        new("shallows") { Liquid = SurfaceLiquid.Sea, OverSea = (-6, null) },
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },

        // Before scree and rock: a river's banks are steep as well.
        new("river bed") { OverWater = (null, 0), FromWater = (null, 0) },

        // What falls off a cliff lies at its foot at up to 32 to 38 degrees (docs/design/body-scatter.md), under the ice where snow stays. The
        // same rule as StoneRecipe.Scree's, so its stones lie on gravel. Ground more level than it starts at need not look uphill.
        // On volcanoes it is as dark as what it fell from: on young ones, and on a steep one's flank whatever its age.
        Scree("lava scree") with { Young = (Grown, null) },
        Scree("volcano scree") with { Cone = (0.5, null) },
        .. ByClimate(Scree("scree")),

        // Before ice and lava: neither soil nor snow stays on a steep face, wherever it is.
        // On volcanoes it is dark, elsewhere of any kind.
        new("lava rock") { Slope = (Steep, null), Young = (Grown, null) },
        new("volcano rock") { Slope = (Steep, null), Cone = (0.5, null) },
        .. ByClimate(new("rock") { Slope = (Steep, null) }),
        new("ice") { Snow = (1, null), Warmest = (null, Freezing + 10) },

        // Too little falls for a glacier, but it lies for most of the year, as on the peaks of the Alps, which thaw in summer. The mean alone would
        // make Siberia's forests white, where a warm summer melts thirty times what falls.
        new("snow") { Mean = (null, Freezing), Rain = (LeastSnow, null), Snow = (0.5, null) },

        // Up to where plants begin (docs/research/surface-classes.md), and on flat ground no farther inland than a beach is wide. A steep shore has a
        // narrow one by its height alone. Where it is dry, salt and sand keep plants away higher up and farther inland.
        new("beach") { OverSea = (0, 4.6), Beside = 80 },
        new("dry shore") { OverSea = (0, 8), Beside = 150, Wetness = (null, 1.3) },

        // Forest takes a flow back within some hundred years where it is wet; where it is dry it lies bare for as long as volcanoes last.
        new("lava") { Young = (0.95, null) },
        new("old lava") { Young = (Grown, null), Wetness = (null, 0.5) },
        new("ash") { Cone = (0.5, null) },

        // A dry basin's floor, wherever it is: what salt came with the water stays in its middle, and around that is mud that the last water reached.
        new("mud flat") { LakeBed = (0, 0.1) },
        new("salt flat") { LakeBed = (0.1, null) },
        new("river bank") { OverWater = (null, 3), FromWater = (null, 0.2) },
        new("regolith") { Pressure = (null, BodyNature.LeastAir) },
        new("polar desert") { Warmest = (null, Freezing + 3) },
        new("tundra") { Warmest = (null, Freezing + 10), Wetness = (0.5, null) },

        // Wind and floods leave sand in the hollows of dry land, about a fifth of it, and blow the backs between them bare. Most of a plain is so level that
        // half a step is a hollow; in hills only the bottoms are gentle enough.
        new("sand") { Wetness = (null, 0.5), Slope = (null, 10), Hollow = new SurfaceHollow(0.4, 200) },
        new("hot desert") { Wetness = (null, 0.5), Mean = (Freezing + 18, null) },
        new("cold desert") { Wetness = (null, 0.5) },
        new("savanna") { Coldest = (Freezing + 15.5, null), Wetness = (null, 2) },
        new("tropical seasonal forest") { Coldest = (Freezing + 15.5, null), Wetness = (null, 2.8) },
        new("tropical rain forest") { Coldest = (Freezing + 15.5, null) },
        new("boreal forest") { Mean = (null, Freezing + 3.5), Wetness = (1.1, null) },
        new("steppe") { Wetness = (null, 1.3) },
        new("woodland") { Wetness = (null, 1.7) },
        new("temperate rain forest") { Rain = (1.8, null) },
        new("temperate forest"),
    ]);

    /// <summary>A world where nothing grows, whatever its Climate: "water ice", "sea", "lake", "rock", "ice", "lava" and "regolith".</summary>
    public static SurfaceClasses Lifeless { get; } = Of(
    [
        new("water ice") { Liquid = SurfaceLiquid.Ice },
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },
        new("rock") { Slope = (Steep, null) },
        new("ice") { Snow = (1, null), Warmest = (null, Freezing + 10) },
        new("lava") { Young = (0.3, null) },
        new("regolith"),
    ]);

    // Bare rock takes its colour from the Climate as much as from what it is made of (docs/research/rock-colours.md): black films grow on it where it is warm and
    // wet, iron stains it where it is dry, and frost keeps breaking it open. By the rain, not the wetness: that changes with the warmth and so with the
    // height, and drew a line across each high wall. Only from mild to cold rock it goes by warmth, two greys close to each other. The mild one goes first,
    // as a table's own row is put before it by its name.
    private static SurfaceClass[] ByClimate(SurfaceClass row) =>
    [
        row with { Rain = (0.6, 1.5), Mean = (Freezing, null), Fades = true },
        row with { Name = "wet " + row.Name, Rain = (1.5, null), Mean = (Freezing, null), Fades = true },
        row with { Name = "ochre " + row.Name, Rain = (0.25, 0.6), Fades = true },
        row with { Name = "dry " + row.Name, Rain = (null, 0.25), Pressure = (BodyNature.LeastAir, null), Fades = true },
        row with { Name = "cold " + row.Name, Fades = true },
    ];

    private static SurfaceClass Scree(string name) =>
        new(name) { Below = (StoneRecipe.ScreeSteeper, StoneRecipe.ScreeReach), Slope = (StoneRecipe.ScreeFrom, StoneRecipe.ScreeSteeper), Snow = (null, 1) };

    /// <inheritdoc/>
    public int Count => _rows.Length;

    /// <inheritdoc/>
    public SurfaceClass this[int index] => _rows[index];

    /// <summary>How ragged the borders between its classes run.</summary>
    public ClassEdges Edges { get; }

    /// <summary>This table with other edges.</summary>
    /// <exception cref="ArgumentOutOfRangeException">One of their numbers is out of its range.</exception>
    public SurfaceClasses With(ClassEdges edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        edges.ThrowIfUnworkable(nameof(edges));
        return new SurfaceClasses(_rows, edges);
    }

    /// <summary>These rows; <c>[one, two]</c> does the same.</summary>
    /// <exception cref="ArgumentException">There are more than <see cref="Most"/>, two share a name or one has none, or a range holds no
    /// number.</exception>
    public static SurfaceClasses Of(ReadOnlySpan<SurfaceClass> rows)
    {
        if (rows.Length > Most)
        {
            throw new ArgumentException($"A table takes {Most} Surface Classes, not {rows.Length}.", nameof(rows));
        }

        for (var k = 0; k < rows.Length; k++)
        {
            ThrowIfUnworkable(rows[k], nameof(rows));
            foreach (var other in rows[..k])
            {
                if (other.Name == rows[k].Name)
                {
                    throw new ArgumentException($"Two Surface Classes are called '{other.Name}': give each a name of its own.", nameof(rows));
                }
            }
        }

        return rows.IsEmpty ? None : new SurfaceClasses(rows.ToArray());
    }

    /// <summary>This table with one more row, which is asked just before the one of this name.</summary>
    /// <exception cref="ArgumentException">No row has the name, or the new one can't join (<see cref="Of"/>).</exception>
    public SurfaceClasses Before(string name, SurfaceClass row)
    {
        var at = Array.FindIndex(_rows, other => other.Name == name);
        return at < 0
            ? throw new ArgumentException($"No Surface Class is called '{name}'. There are: {string.Join(", ", _rows.Select(other => other.Name))}.", nameof(name))
            : new SurfaceClasses(Of([.. _rows.AsSpan(0, at), row, .. _rows.AsSpan(at)])._rows, Edges);
    }

    /// <inheritdoc/>
    public bool Equals(SurfaceClasses? other) => other is not null && (ReferenceEquals(this, other) || (Edges.Equals(other.Edges) && _rows.AsSpan().SequenceEqual(other._rows)));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SurfaceClasses);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var row in _rows)
        {
            hash.Add(row);
        }

        return hash.ToHashCode();
    }

    /// <inheritdoc/>
    public IEnumerator<SurfaceClass> GetEnumerator() => ((IEnumerable<SurfaceClass>)_rows).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>What the rows ask for by <see cref="SurfaceClass.Below"/>, <see cref="SurfaceClass.Beside"/>, <see cref="SurfaceClass.Hollow"/> and <see cref="SurfaceClass.Patches"/>, each once.</summary>
    internal GroundNear[] Rules { get; }

    /// <summary>The number of the first row that fits; −1 for none.</summary>
    /// <param name="place">The place.</param>
    /// <param name="near">A bit for each of <see cref="Rules"/> that holds there.</param>
    [Deterministic]
    internal int At(in SurfacePlace place, ulong near = 0)
    {
        for (var k = 0; k < _rows.Length; k++)
        {
            if (FitsGround(k, place.Liquid, place.Slope, place.OverWater, place.FromWater, near) && FitsClimate(k, place))
            {
                return k;
            }
        }

        return -1;
    }

    /// <summary>Whether a row takes what only the ground itself says.</summary>
    [Deterministic]
    internal bool FitsGround(int row, SurfaceLiquid liquid, double slope, double overWater, double fromWater, ulong near)
    {
        var asks = _rows[row];
        return (near & _rules[row]) == _rules[row] && (asks.Liquid is not { } wanted || wanted == liquid) && Holds(asks.Slope, slope) && Holds(asks.OverWater, overWater)
            && Holds(asks.FromWater, fromWater);
    }

    /// <summary>Whether a row takes all the rest: its climate, its heights and its volcanoes. What most often says no comes first.</summary>
    [Deterministic]
    internal bool FitsClimate(int row, in SurfacePlace place)
    {
        var asks = _rows[row];
        return Holds(asks.OverSea, place.OverSea) && Holds(asks.Cone, place.Cone) && Holds(asks.LakeBed, place.LakeBed)
            && Holds(asks.Warmest, place.Warmest) && Holds(asks.Coldest, place.Coldest) && Holds(asks.Mean, place.Mean)
            && Holds(asks.Wetness, place.Wetness) && Holds(asks.Rain, place.Rain) && Holds(asks.Snow, place.Snow)
            && Holds(asks.Height, place.Height) && Holds(asks.Pressure, place.Pressure) && Holds(asks.Young, place.Young);
    }

    /// <summary>The rows that could be the first to fit somewhere among some places.</summary>
    /// <param name="places">What the places lie between.</param>
    [Deterministic]
    internal SurfaceRows Among(in SurfacePlaces places)
    {
        var (possible, sure) = (0UL, 0UL);
        for (var k = 0; k < _rows.Length; k++)
        {
            var asks = _rows[k];
            var ground = Judge(asks.Slope, places.Slope) & Judge(asks.OverWater, places.OverWater) & Judge(asks.FromWater, places.FromWater);
            var climate = Judge(asks.OverSea, places.OverSea) & Judge(asks.Cone, places.Cone) & Judge(asks.LakeBed, places.LakeBed)
                & Judge(asks.Warmest, places.Warmest) & Judge(asks.Coldest, places.Coldest) & Judge(asks.Mean, places.Mean)
                & Judge(asks.Wetness, places.Wetness) & Judge(asks.Rain, places.Rain) & Judge(asks.Snow, places.Snow)
                & Judge(asks.Height, places.Height) & Judge(asks.Pressure, places.Pressure) & Judge(asks.Young, places.Young);
            if ((ground & climate & Verdict.Some) == 0)
            {
                continue;
            }

            possible |= 1UL << k;
            sure |= (climate & Verdict.All) != 0 ? 1UL << k : 0;
            if ((ground & climate & Verdict.All) != 0 && asks.Liquid is null && _rules[k] == 0)
            {
                // It takes whatever comes as far as here.
                break;
            }
        }

        return new SurfaceRows(possible, sure);
    }

    /// <summary>Whether a row asks nothing of the ground itself, so that where its climate fits it takes all.</summary>
    internal bool TakesAll(int row) => _rules[row] == 0 && _rows[row] is { Liquid: null, Slope: (null, null), OverWater: (null, null), FromWater: (null, null) };

    /// <summary>Some rows without those that can't be the first to fit where all ground is under this liquid: what asks for another, and all after one that takes the
    /// whole of it.</summary>
    internal SurfaceRows On(SurfaceLiquid liquid, SurfaceRows rows)
    {
        var possible = 0UL;
        for (var left = rows.Possible; left != 0; left &= left - 1)
        {
            var row = BitOperations.TrailingZeroCount(left);
            if (_rows[row].Liquid is { } wanted && wanted != liquid)
            {
                continue;
            }

            possible |= 1UL << row;
            if ((rows.Sure & (1UL << row)) != 0 && _rules[row] == 0 && _rows[row] is { Slope: (null, null), OverWater: (null, null), FromWater: (null, null) })
            {
                break;
            }
        }

        return new SurfaceRows(possible, rows.Sure & possible);
    }

    /// <summary>Some rows without those that ask for any of these rules.</summary>
    internal SurfaceRows Without(SurfaceRows rows, ulong rules)
    {
        var possible = rows.Possible;
        for (var left = possible; left != 0; left &= left - 1)
        {
            var row = BitOperations.TrailingZeroCount(left);
            possible &= (_rules[row] & rules) != 0 ? ~(1UL << row) : ulong.MaxValue;
        }

        return new SurfaceRows(possible, rows.Sure & possible);
    }

    /// <summary>What some rows ask for of <see cref="Rules"/>.</summary>
    internal ulong RulesOf(SurfaceRows rows)
    {
        var rules = 0UL;
        for (var left = rows.Possible; left != 0; left &= left - 1)
        {
            rules |= _rules[BitOperations.TrailingZeroCount(left)];
        }

        return rules;
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(_rows.Length);
        foreach (var row in _rows)
        {
            row.Write(ref writer);
        }

        if (!Edges.Equals(DefaultEdges))
        {
            writer.Write("edges");
            Edges.Write(ref writer);
        }
    }

    private static bool Holds((double? From, double? To) range, double value) =>
        (range.From is not { } from || value >= from) && (range.To is not { } to || value < to);

    // Whether a range holds some of the values from one to another, and whether all. What isn't known, as NaN, is in none.
    [Deterministic]
    private static Verdict Judge((double? From, double? To) range, (double Least, double Most) values)
    {
        var (some, all) = (true, true);
        if (range.From is { } from)
        {
            (some, all) = (values.Most >= from, values.Least >= from);
        }

        if (range.To is { } to)
        {
            (some, all) = (some && values.Least < to, all && values.Most < to);
        }

        return (some ? Verdict.Some : 0) | (all ? Verdict.All : 0);
    }

    [Flags]
    private enum Verdict
    {
        Some = 1,
        All = 2,
    }

    private static void ThrowIfUnworkable(SurfaceClass row, string name)
    {
        if (string.IsNullOrWhiteSpace(row?.Name))
        {
            throw new ArgumentException("A Surface Class needs a name.", name);
        }

        ThrowIfEmpty(nameof(row.Mean), row.Mean);
        ThrowIfEmpty(nameof(row.Coldest), row.Coldest);
        ThrowIfEmpty(nameof(row.Warmest), row.Warmest);
        ThrowIfEmpty(nameof(row.Rain), row.Rain);
        ThrowIfEmpty(nameof(row.Wetness), row.Wetness);
        ThrowIfEmpty(nameof(row.Snow), row.Snow);
        ThrowIfEmpty(nameof(row.Height), row.Height);
        ThrowIfEmpty(nameof(row.Pressure), row.Pressure);
        ThrowIfEmpty(nameof(row.Young), row.Young);
        ThrowIfEmpty(nameof(row.Slope), row.Slope);
        ThrowIfEmpty(nameof(row.OverWater), row.OverWater);
        ThrowIfEmpty(nameof(row.FromWater), row.FromWater);
        ThrowIfEmpty(nameof(row.OverSea), row.OverSea);
        ThrowIfEmpty(nameof(row.Cone), row.Cone);
        ThrowIfEmpty(nameof(row.LakeBed), row.LakeBed);
        if (row.Beside is { } beside && !(beside >= 1 && beside <= UphillGround.MaxReach))
        {
            throw new ArgumentException($"Surface Class '{row.Name}' lies within {beside} m of the sea: expected 1 to {UphillGround.MaxReach} m.", name);
        }

        if (row.Below is { } below && !(below.Steeper > 0 && below.Steeper < 90 && below.Reach >= 1 && below.Reach <= UphillGround.MaxReach))
        {
            throw new ArgumentException($"Surface Class '{row.Name}' lies below ground of {below.Steeper} degrees within {below.Reach} m: expected a slope above 0 and below 90 degrees, and a reach from 1 to {UphillGround.MaxReach} m.", name);
        }

        if (row.Hollow is { } hollow && !(Math.Abs(hollow.Depth) is >= 0.01 and <= 1_000 && hollow.Reach is >= 10 and <= UphillGround.MaxReach && hollow.Usual is >= 0 and <= 1))
        {
            throw new ArgumentException($"Surface Class '{row.Name}' lies {hollow.Depth} m below the ground within {hollow.Reach} m, usually {hollow.Usual} of it: expected 0.01 to 1,000 m either way, a reach from 10 to {UphillGround.MaxReach} m and a share from 0 to 1.", name);
        }

        if (row.Patches is { } patches && !(patches.Share is >= 0.01 and <= 0.99 && patches.Width is >= 2 and <= 1_000 && patches.Edge >= 0 && patches.Edge <= patches.Width && patches.Drawn is >= 1 and <= 8))
        {
            throw new ArgumentException($"Surface Class '{row.Name}' lies in patches on {patches.Share} of the ground, {patches.Width} m wide with an edge of {patches.Edge} m and {patches.Drawn} times longer: expected a share from 0.01 to 0.99, 2 to 1,000 m, an edge no wider than that and 1 to 8 times.", name);
        }

        // NaN is in no range and before none, so it is found here too.
        void ThrowIfEmpty(string value, (double? From, double? To) range)
        {
            if (!((range.From ?? double.NegativeInfinity) < (range.To ?? double.PositiveInfinity)))
            {
                throw new ArgumentException($"Surface Class '{row.Name}' fits no place: its {value} goes from {range.From} to {range.To}.", name);
            }
        }
    }
}

/// <summary>Ground nearby that a row asks for: of at least <see cref="Steeper"/> degrees and higher, or under the sea's level where that is null. With a
/// <see cref="Hollow"/> it is all of the ground around, and with <see cref="Patches"/> none: those go by the place alone.</summary>
internal readonly record struct GroundNear(double? Steeper, double Reach)
{
    public SurfaceHollow? Hollow { get; init; }

    public SurfacePatches? Patches { get; init; }
}

/// <summary>Some rows of a table, a bit for each.</summary>
/// <param name="Possible">The rows of which one is the first to fit.</param>
/// <param name="Sure">Those of them that <see cref="SurfaceClasses.FitsClimate"/> needn't be asked about.</param>
internal readonly record struct SurfaceRows(ulong Possible, ulong Sure);

/// <summary>What some places lie between, in each thing that a <see cref="SurfaceClass"/> may ask for as a range. NaN on both sides where none of
/// them has it; where only some have it, the range has to reach past any number.</summary>
[Deterministic]
internal readonly record struct SurfacePlaces
{
    // Room for the last digit of what grows with the summer.
    private const double Room = 1e-12;

    /// <param name="cold">The coldest and wettest that any of them could be, all at once.</param>
    /// <param name="warm">The warmest and driest.</param>
    /// <param name="swing">How far their warmest and coldest times lie from the mean.</param>
    public SurfacePlaces(in SurfacePlace cold, in SurfacePlace warm, (double Least, double Most) swing)
    {
        (Mean, Rain, Pressure) = ((cold.Mean, warm.Mean), (warm.Rain, cold.Rain), (cold.Pressure, cold.Pressure));
        Warmest = (cold.Mean + swing.Least, warm.Mean + swing.Most);
        Coldest = (Math.Max(BodyClimate.Least, cold.Mean - swing.Most), Math.Max(BodyClimate.Least, warm.Mean - swing.Least));
        (Wetness, Snow) = ((warm.Wetness, cold.Wetness), (warm.Snow * (1 - Room), cold.Snow * (1 + Room)));
    }

    public (double Least, double Most) Mean { get; }

    public (double Least, double Most) Coldest { get; }

    public (double Least, double Most) Warmest { get; }

    public (double Least, double Most) Rain { get; }

    public (double Least, double Most) Wetness { get; }

    public (double Least, double Most) Snow { get; }

    public (double Least, double Most) Pressure { get; }

    public (double Least, double Most) Height { get; init; }

    public (double Least, double Most) Young { get; init; }

    public (double Least, double Most) Slope { get; init; }

    public (double Least, double Most) OverWater { get; init; }

    public (double Least, double Most) FromWater { get; init; }

    public (double Least, double Most) Cone { get; init; }

    public (double Least, double Most) LakeBed { get; init; }

    public (double Least, double Most) OverSea { get; init; }
}

/// <summary>What a table is asked about: everything a <see cref="SurfaceClass"/> may ask of a place. What isn't known is NaN, which is in
/// no range.</summary>
[Deterministic]
internal readonly record struct SurfacePlace
{
    /// <param name="mean">The year's mean at the place's height, in kelvin.</param>
    /// <param name="swing">How far the warmest and the coldest time lie from it.</param>
    /// <param name="rain">In metres a year.</param>
    /// <param name="height">In metres.</param>
    /// <param name="pressure">In bar.</param>
    /// <param name="young">0 to 1.</param>
    /// <param name="liquid">What covers it.</param>
    /// <param name="slope">In degrees.</param>
    /// <param name="overWater">In metres above the river nearby.</param>
    /// <param name="cone">0 to 1.</param>
    /// <param name="overSea">In metres above the sea's level.</param>
    /// <param name="fromWater">In widths of the river nearby.</param>
    /// <param name="lakeBed">0 at its edge, 1 inside.</param>
    public SurfacePlace(
        double mean, double swing, double rain, double height, double pressure, double young, SurfaceLiquid liquid, double slope = double.NaN, double overWater = double.NaN, double cone = double.NaN,
        double overSea = double.NaN, double fromWater = double.NaN, double lakeBed = double.NaN)
    {
        (Mean, Coldest, Warmest) = (mean, Math.Max(BodyClimate.Least, mean - swing), mean + swing);
        (Rain, Height, Pressure, Young, Liquid) = (rain, height, pressure, young, liquid);
        (Slope, OverWater, FromWater, Cone, OverSea, LakeBed) = (slope, overWater, fromWater, cone, overSea, lakeBed);

        // Köppen's border for rain without a season is 20 mm for each degree above −7 °C (Peel et al. 2007). It would be none in the
        // cold, where even frozen ground needs a little to be more than dry.
        Wetness = rain / (0.02 * Math.Max(1, mean - BodyClimate.Freezing + 7));
        Snow = rain / Loss(mean - BodyClimate.Freezing + (SummerShare * swing));
    }

    public double Mean { get; }

    public double Coldest { get; }

    public double Warmest { get; }

    public double Rain { get; }

    public double Wetness { get; }

    public double Snow { get; }

    public double Height { get; }

    public double Pressure { get; }

    public double Young { get; }

    public SurfaceLiquid Liquid { get; }

    public double Slope { get; }

    public double OverWater { get; }

    public double FromWater { get; }

    public double Cone { get; }

    public double OverSea { get; }

    public double LakeBed { get; }

    // The mean of a wave's highest quarter against its crest: three months of summer.
    private const double SummerShare = 0.9;

    // Metres of water that snow loses in a year where the summer has this mean, in °C: what melts at the edges of glaciers (Ohmura et
    // al. 1992), and in the cold up to 5 cm that go straight into the air, less the colder it is. Never quite nothing, so that where
    // nothing falls there is no ice.
    private static double Loss(double summer)
    {
        // Under −10 °C the parabola would rise again.
        var warm = Math.Max(-10, summer);
        var melts = 0.645 + (warm * (0.296 + (0.009 * warm)));
        var dries = 0.05 * Math.Clamp((summer + 20) / 15, 0, 1);
        return Math.Max(0.000_1, Math.Max(melts, dries));
    }
}
