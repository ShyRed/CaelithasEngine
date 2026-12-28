using System.Collections;
using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What liquid covers a place, for a <see cref="SurfaceClass"/>.</summary>
public enum SurfaceLiquid
{
    /// <summary>None: dry land.</summary>
    None,

    /// <summary>The sea.</summary>
    Sea,

    /// <summary>A lake: a hollow without a way out, where rain falls.</summary>
    Lake,
}

/// <summary>One kind of ground: a name, and the places it covers.</summary>
/// <remarks>
/// <para>
/// Each range asks for one thing, and a place has to fit all of them. A range goes from its first number up to its second, without
/// that one; null leaves an end open, and a range nobody sets asks for nothing.
/// </para>
/// <para>Temperatures are in kelvin and those of the ground at its own height, or of the water's surface.</para>
/// </remarks>
/// <example>
/// <code>
/// var moss = new SurfaceClass("moss") { Warmest = (275, 281), Wetness = (3, null) };
/// </code>
/// </example>
/// <param name="Name">What the game calls it. No two rows of a table share one.</param>
[GameplayOutput]
public readonly record struct SurfaceClass(string Name) : IRecipe
{
    /// <summary>The year's mean temperature.</summary>
    public (double? From, double? To) Mean { get; init; }

    /// <summary>The mean of the coldest time of year.</summary>
    public (double? From, double? To) Coldest { get; init; }

    /// <summary>The mean of the warmest time of year.</summary>
    public (double? From, double? To) Warmest { get; init; }

    /// <summary>Rain and snow, in metres of water a year. Earth's land has about 0.75.</summary>
    public (double? From, double? To) Rain { get; init; }

    /// <summary>The rain against what a place so warm needs to be more than dry, Köppen's border of dry climates: under 0.5 is
    /// desert, up to 1 dry grass, and forest from about 1.7.</summary>
    public (double? From, double? To) Wetness { get; init; }

    /// <summary>The year's rain and snow against what would melt there, or go into the air, in a year: from 1 on snow stays and
    /// becomes ice.</summary>
    public (double? From, double? To) Snow { get; init; }

    /// <summary>Metres above the sea's level, or above the radius on a body without a sea.</summary>
    public (double? From, double? To) Height { get; init; }

    /// <summary>The air's pressure at height 0, in bar.</summary>
    public (double? From, double? To) Pressure { get; init; }

    /// <summary>How young the ground is, 0 to 1: 1 on a volcano that still grows, 0 away from young ones and on every body without
    /// <see cref="Landforms.VolcanoChains"/>.</summary>
    public (double? From, double? To) Young { get; init; }

    /// <summary>What covers it; null for whatever there is.</summary>
    public SurfaceLiquid? Liquid { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        // Only what is asked for, each under its name: so a question that joins later moves no table made before.
        writer.Write("class");
        writer.Write(Name);
        WriteRange(ref writer, "mean", Mean);
        WriteRange(ref writer, "coldest", Coldest);
        WriteRange(ref writer, "warmest", Warmest);
        WriteRange(ref writer, "rain", Rain);
        WriteRange(ref writer, "wetness", Wetness);
        WriteRange(ref writer, "snow", Snow);
        WriteRange(ref writer, "height", Height);
        WriteRange(ref writer, "pressure", Pressure);
        WriteRange(ref writer, "young", Young);
        if (Liquid is { } liquid)
        {
            writer.Write("liquid");
            writer.Write((int)liquid);
        }

        static void WriteRange(ref RecipeWriter writer, string name, (double? From, double? To) range)
        {
            if (range is not (null, null))
            {
                writer.Write(name);
                writer.Write(range.From);
                writer.Write(range.To);
            }
        }
    }

    [Deterministic]
    internal bool Fits(in SurfacePlace place) =>
        (Liquid is not { } liquid || liquid == place.Liquid)
        && Holds(Warmest, place.Warmest) && Holds(Coldest, place.Coldest) && Holds(Mean, place.Mean)
        && Holds(Wetness, place.Wetness) && Holds(Rain, place.Rain) && Holds(Snow, place.Snow)
        && Holds(Height, place.Height) && Holds(Pressure, place.Pressure) && Holds(Young, place.Young);

    internal void ThrowIfUnworkable(string name)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ArgumentException("A Surface Class needs a name.", name);
        }

        ThrowIfEmpty(nameof(Mean), Mean);
        ThrowIfEmpty(nameof(Coldest), Coldest);
        ThrowIfEmpty(nameof(Warmest), Warmest);
        ThrowIfEmpty(nameof(Rain), Rain);
        ThrowIfEmpty(nameof(Wetness), Wetness);
        ThrowIfEmpty(nameof(Snow), Snow);
        ThrowIfEmpty(nameof(Height), Height);
        ThrowIfEmpty(nameof(Pressure), Pressure);
        ThrowIfEmpty(nameof(Young), Young);
    }

    // NaN is in no range and before none, so it is found here too.
    private void ThrowIfEmpty(string value, (double? From, double? To) range)
    {
        if (!((range.From ?? double.NegativeInfinity) < (range.To ?? double.PositiveInfinity)))
        {
            throw new ArgumentException($"Surface Class '{Name}' fits no place: its {value} goes from {range.From} to {range.To}.");
        }
    }

    private static bool Holds((double? From, double? To) range, double value) =>
        (range.From is not { } from || value >= from) && (range.To is not { } to || value < to);
}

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
    public const int Most = 64;

    private const double Freezing = BodyClimate.Freezing;

    private readonly SurfaceClass[] _rows;

    private SurfaceClasses(SurfaceClass[] rows) => _rows = rows;

    /// <summary>No rows, so no ground has a class.</summary>
    public static SurfaceClasses None { get; } = new([]);

    /// <summary>Earth's Biomes where there is air and rain, and ice, lava and regolith for other worlds.</summary>
    /// <remarks>
    /// "sea", "lake", "ice", "lava", "old lava", "regolith", "polar desert", "tundra", "hot desert", "cold desert", "savanna", "tropical seasonal
    /// forest", "tropical rain forest", "boreal forest", "steppe", "woodland", "temperate rain forest", "temperate forest".
    /// Another version of the engine may have other rows or borders here, and says so with the stage's version. A game whose classes must
    /// stay as they are stores the rows with its save.
    /// </remarks>
    public static SurfaceClasses Default { get; } = Of(
    [
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },
        new("ice") { Snow = (1, null), Warmest = (null, Freezing + 10) },

        // Forest takes a flow back within some hundred years where it is wet; where it is dry it lies bare for as long as volcanoes last.
        new("lava") { Young = (0.95, null) },
        new("old lava") { Young = (0.3, null), Wetness = (null, 0.5) },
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

    /// <summary>A world where nothing grows, whatever its Climate: "sea", "lake", "ice", "lava" and "regolith".</summary>
    public static SurfaceClasses Lifeless { get; } = Of(
    [
        new("sea") { Liquid = SurfaceLiquid.Sea },
        new("lake") { Liquid = SurfaceLiquid.Lake },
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
            rows[k].ThrowIfUnworkable(nameof(rows));
            foreach (ref readonly var other in rows[..k])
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

    /// <summary>The number of the first row that fits; −1 for none.</summary>
    [Deterministic]
    internal int At(in SurfacePlace place)
    {
        for (var k = 0; k < _rows.Length; k++)
        {
            if (_rows[k].Fits(place))
            {
                return k;
            }
        }

        return -1;
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(_rows.Length);
        foreach (ref readonly var row in _rows.AsSpan())
        {
            row.Write(ref writer);
        }
    }
}

/// <summary>What a table is asked about: everything a <see cref="SurfaceClass"/> may ask of a place.</summary>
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
    public SurfacePlace(double mean, double swing, double rain, double height, double pressure, double young, SurfaceLiquid liquid)
    {
        (Mean, Coldest, Warmest) = (mean, Math.Max(BodyClimate.Least, mean - swing), mean + swing);
        (Rain, Height, Pressure, Young, Liquid) = (rain, height, pressure, young, liquid);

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
