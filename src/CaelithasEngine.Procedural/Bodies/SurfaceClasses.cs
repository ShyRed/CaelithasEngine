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

    private readonly SurfaceClass[] _rows;

    // For each row, which of Belows it asks for; -1 for none.
    private readonly int[] _below;

    private SurfaceClasses(SurfaceClass[] rows)
    {
        _rows = rows;
        Belows = [.. rows.Select(row => row.Below).OfType<(double, double)>().Distinct()];
        _below = [.. rows.Select(row => row.Below is { } below ? Array.IndexOf(Belows, below) : -1)];
    }

    /// <summary>No rows, so no ground has a class.</summary>
    public static SurfaceClasses None { get; } = new([]);

    /// <summary>Earth's Biomes where there is air and rain, and ice, lava and regolith for other worlds.</summary>
    /// <remarks>
    /// "sea", "lake", "river bed", "scree", "rock", "ice", "lava", "old lava", "ash", "river bank", "regolith", "polar desert", "tundra", "hot desert", "cold desert", "savanna", "tropical seasonal
    /// forest", "tropical rain forest", "boreal forest", "steppe", "woodland", "temperate rain forest", "temperate forest".
    /// Another version of the engine may have other rows or borders here, and says so with the stage's version. A game whose classes must
    /// stay as they are stores the rows with its save.
    /// </remarks>
    public static SurfaceClasses Default { get; } = Of(
    [
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },

        // Before scree and rock: a river's banks are steep as well.
        new("river bed") { OverWater = (null, 0) },

        // What falls off a cliff lies at its foot at up to 32 to 38 degrees (docs/design/body-scatter.md), under the ice where snow stays. The
        // same rule as StoneRecipe.Scree's, so its stones lie on gravel. Ground more level than it starts at need not look uphill.
        new("scree") { Below = (StoneRecipe.ScreeSteeper, StoneRecipe.ScreeReach), Slope = (StoneRecipe.ScreeFrom, StoneRecipe.ScreeSteeper), Snow = (null, 1) },

        // Before ice and lava: neither soil nor snow stays on a steep face, wherever it is.
        new("rock") { Slope = (Steep, null) },
        new("ice") { Snow = (1, null), Warmest = (null, Freezing + 10) },

        // Forest takes a flow back within some hundred years where it is wet; where it is dry it lies bare for as long as volcanoes last.
        new("lava") { Young = (0.95, null) },
        new("old lava") { Young = (0.3, null), Wetness = (null, 0.5) },
        new("ash") { Cone = (0.5, null) },
        new("river bank") { OverWater = (null, 3) },
        new("regolith") { Pressure = (null, BodyNature.LeastAir) },
        new("polar desert") { Warmest = (null, Freezing + 3) },
        new("tundra") { Warmest = (null, Freezing + 10) },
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

    /// <summary>A world where nothing grows, whatever its Climate: "sea", "lake", "rock", "ice", "lava" and "regolith".</summary>
    public static SurfaceClasses Lifeless { get; } = Of(
    [
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },
        new("rock") { Slope = (Steep, null) },
        new("ice") { Snow = (1, null), Warmest = (null, Freezing + 10) },
        new("lava") { Young = (0.3, null) },
        new("regolith"),
    ]);

    /// <inheritdoc/>
    public int Count => _rows.Length;

    /// <inheritdoc/>
    public SurfaceClass this[int index] => _rows[index];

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
            : Of([.. _rows.AsSpan(0, at), row, .. _rows.AsSpan(at)]);
    }

    /// <inheritdoc/>
    public bool Equals(SurfaceClasses? other) => other is not null && (ReferenceEquals(this, other) || _rows.AsSpan().SequenceEqual(other._rows));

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

    /// <summary>What the rows ask for by <see cref="SurfaceClass.Below"/>, each once.</summary>
    internal (double Steeper, double Reach)[] Belows { get; }

    /// <summary>The number of the first row that fits; −1 for none.</summary>
    /// <param name="place">The place.</param>
    /// <param name="below">A bit for each of <see cref="Belows"/> that holds there.</param>
    [Deterministic]
    internal int At(in SurfacePlace place, ulong below = 0)
    {
        for (var k = 0; k < _rows.Length; k++)
        {
            if ((_below[k] < 0 || (below & (1UL << _below[k])) != 0) && Fits(_rows[k], place))
            {
                return k;
            }
        }

        return -1;
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(_rows.Length);
        foreach (var row in _rows)
        {
            row.Write(ref writer);
        }
    }

    // The liquid first, then what most often says no.
    [Deterministic]
    private static bool Fits(SurfaceClass row, in SurfacePlace place) =>
        (row.Liquid is not { } liquid || liquid == place.Liquid)
        && Holds(row.Slope, place.Slope) && Holds(row.OverWater, place.OverWater) && Holds(row.Cone, place.Cone)
        && Holds(row.Warmest, place.Warmest) && Holds(row.Coldest, place.Coldest) && Holds(row.Mean, place.Mean)
        && Holds(row.Wetness, place.Wetness) && Holds(row.Rain, place.Rain) && Holds(row.Snow, place.Snow)
        && Holds(row.Height, place.Height) && Holds(row.Pressure, place.Pressure) && Holds(row.Young, place.Young);

    private static bool Holds((double? From, double? To) range, double value) =>
        (range.From is not { } from || value >= from) && (range.To is not { } to || value < to);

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
        ThrowIfEmpty(nameof(row.Cone), row.Cone);
        if (row.Below is { } below && !(below.Steeper > 0 && below.Steeper < 90 && below.Reach >= 1 && below.Reach <= UphillGround.MaxReach))
        {
            throw new ArgumentException($"Surface Class '{row.Name}' lies below ground of {below.Steeper} degrees within {below.Reach} m: expected a slope above 0 and below 90 degrees, and a reach from 1 to {UphillGround.MaxReach} m.", name);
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
    public SurfacePlace(
        double mean, double swing, double rain, double height, double pressure, double young, SurfaceLiquid liquid, double slope = double.NaN, double overWater = double.NaN, double cone = double.NaN)
    {
        (Mean, Coldest, Warmest) = (mean, Math.Max(BodyClimate.Least, mean - swing), mean + swing);
        (Rain, Height, Pressure, Young, Liquid) = (rain, height, pressure, young, liquid);
        (Slope, OverWater, Cone) = (slope, overWater, cone);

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

    public double Cone { get; }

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
