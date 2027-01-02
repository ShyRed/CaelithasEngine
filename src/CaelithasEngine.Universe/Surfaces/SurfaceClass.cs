using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>What liquid covers a place, for a <see cref="SurfaceClass"/>.</summary>
public enum SurfaceLiquid
{
    /// <summary>None: dry land.</summary>
    None,

    /// <summary>The sea.</summary>
    Sea,

    /// <summary>A lake: a hollow without a way out, where rain falls.</summary>
    Lake,

    /// <summary>Ice that lies on a sea, a lake or a river all year and carries (<see cref="LiquidSample.Ice"/>): the ground is its top. A row that asks for
    /// no liquid takes it too, so that a table without one of its own has snow or ice by the Climate there.</summary>
    Ice,
}

/// <summary>One kind of ground: a name, and the places it covers.</summary>
/// <remarks>
/// <para>
/// A body's Recipe has a table of them, and <see cref="ISurface.SampleClass"/> says which covers a place. Whoever keeps something for
/// each, such as a material or a sound, looks it up by <see cref="Name"/>.
/// </para>
/// <para>
/// Each range asks for one thing, and a place has to fit all of them. A range goes from its first number up to its second, without
/// that one; null leaves an end open, and a range nobody sets asks for nothing. A place is passed over by a row that asks for what
/// isn't known there: a body's map, whose cells are 40 km wide, knows no <see cref="Slope"/>,
/// no <see cref="OverWater"/>, no <see cref="FromWater"/>, no <see cref="OverSea"/>, no <see cref="Cone"/>, no <see cref="Below"/>, no <see cref="Beside"/>, no <see cref="Hollow"/> and no <see cref="Patches"/>.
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
public sealed record SurfaceClass(string Name) : IRecipe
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
    /// volcanoes.</summary>
    public (double? From, double? To) Young { get; init; }

    /// <summary>How steep the ground is, in degrees from level. Known on ground, not on a body's map.</summary>
    public (double? From, double? To) Slope { get; init; }

    /// <summary>Metres above the level of the river nearby, less than 0 under its water. Known on ground with rivers in it, as far to
    /// both sides as a river's level goes on (<see cref="ISurface.SampleLiquid"/>).</summary>
    public (double? From, double? To) OverWater { get; init; }

    /// <summary>How far from the water of the river nearby, in widths of that river, less than 0 in it. A river leaves its mud inside its
    /// bends: there a distance counts for a quarter, outside a strong bend for four times as much. Known where <see cref="OverWater"/> is; 0
    /// beside other water. On level ground a height alone would take all as far as a river's level goes on, many times a brook's own width.</summary>
    public (double? From, double? To) FromWater { get; init; }

    /// <summary>Metres above the sea's level, less than 0 under it. Known on ground of a body with a sea, unlike <see cref="Height"/>, which every
    /// body has.</summary>
    public (double? From, double? To) OverSea { get; init; }

    /// <summary>How much of a steep volcano's bare flank a place is: 1 on the flank, 0 from its foot on. Known on ground, not on a body's
    /// map.</summary>
    public (double? From, double? To) Cone { get; init; }

    /// <summary>How far inside a lake's bed a place is: 0 at its edge, 1 from some 15 km inside on (less on a small body), less than 0 outside it, where a
    /// shore can ask for its reeds. Any lake has one: under the water of one that is full, and in a dry basin as far as water once stood, where it is
    /// salt or mud with nothing on it. Known where a lake with water in the ground, or such a bed, is near
    /// (<see cref="LiquidSample.LakeBed"/>), not on a lake's islands; on a body's map a bed is 1 all over.</summary>
    /// <example>
    /// <code>
    /// var reeds = new SurfaceClass("reeds") { LakeBed = (-0.02, 0.03), Wetness = (1.3, null) };   // both sides of a shore
    /// var clear = new SurfaceClass("clear shallows") { LakeBed = (0, 0.05), Liquid = SurfaceLiquid.Lake };
    /// </code>
    /// </example>
    public (double? From, double? To) LakeBed { get; init; }

    /// <summary>The foot of steeper ground: a place has some of at least <c>Steeper</c> degrees above it, within <c>Reach</c> metres; null for
    /// anywhere. Known on ground, not on a body's map.</summary>
    /// <remarks>The class covers all of the ground right below, and evenly less down to none at the reach, as stones lie there that follow
    /// the same rule. A single place (<see cref="ISurface.SampleClass"/>) has it up to half of the reach, where it is the stronger one.
    /// <c>Steeper</c> goes from above 0 to below 90, <c>Reach</c> from 1 to 200. A generated body whose Bake Regions have cells narrower than that has
    /// no such ground: under a radius of some 90 km for a reach of 30 m, 240 km for 200.
    /// There a row can ask for its <see cref="Slope"/> instead.</remarks>
    public (double Steeper, double Reach)? Below { get; init; }

    /// <summary>The shore: ground under the sea's level lies within so many metres; null for anywhere. From 1 to 200, and known where
    /// <see cref="Below"/> is.</summary>
    /// <remarks>The class covers all of the ground up to a ragged edge in the last third of it.</remarks>
    public double? Beside { get; init; }

    /// <summary>Whether it gives way little by little to another class that fades, over some kilometres where the Climate alone decides between them, and not at
    /// a ragged line. False by default.</summary>
    /// <remarks>For ground of one kind in several colours, such as rock, on which a line would look painted. A single place
    /// (<see cref="ISurface.SampleClass"/>) has one of them, the stronger one but where three meet.</remarks>
    public bool Fades { get; init; }

    /// <summary>A hollow or a ridge: how far the place lies below the mean of the ground around it; null for anywhere. Known where <see cref="Below"/> is.</summary>
    /// <remarks>For what wind and water carry there, or leave bare: sand, snow, damp ground. Seen from near and far the same places have it.</remarks>
    public SurfaceHollow? Hollow { get; init; }

    /// <summary>Patches: only so much of the ground that fits the row, in pieces so wide, and the rows after it take the rest; null for all of it. Known on
    /// ground, not on a body's map.</summary>
    /// <remarks>For what lies on other ground here and there, whatever the ground's shape: snow on ice, sand on rock, moss, salt. Rows that ask for the same patches have
    /// them in the same places.</remarks>
    public SurfacePatches? Patches { get; init; }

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
        WriteRange(ref writer, "slope", Slope);
        WriteRange(ref writer, "over-water", OverWater);
        WriteRange(ref writer, "from-water", FromWater);
        WriteRange(ref writer, "over-sea", OverSea);
        WriteRange(ref writer, "cone", Cone);
        WriteRange(ref writer, "lake-bed", LakeBed);
        if (Below is { } below)
        {
            writer.Write("below");
            writer.Write(below.Steeper);
            writer.Write(below.Reach);
        }

        if (Beside is { } beside)
        {
            writer.Write("beside");
            writer.Write(beside);
        }

        if (Fades)
        {
            writer.Write("fades");
        }

        if (Hollow is { } hollow)
        {
            writer.Write("hollow");
            writer.Write(hollow.Depth);
            writer.Write(hollow.Reach);
            writer.Write(hollow.Usual);
        }

        if (Patches is { } patches)
        {
            writer.Write("patches");
            writer.Write(patches.Share);
            writer.Write(patches.Width);
            writer.Write(patches.Edge);
            writer.Write(patches.Drawn);
        }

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
}

/// <summary>How a <see cref="SurfaceClass"/> asks for hollows, or for ridges.</summary>
/// <example>
/// <code>
/// var sand = new SurfaceClass("sand") { Wetness = (null, 0.5), Hollow = new SurfaceHollow(1, 150) };
/// var windswept = new SurfaceClass("bare ridge") { Hollow = new SurfaceHollow(-2, 100) };
/// </code>
/// </example>
/// <param name="Depth">Metres a place lies below the mean of the ground around it, or above it for less than 0. The class begins at half of that and covers all
/// from one and a half times it on; where the ground slopes that takes 35 m at least. A single place (<see cref="ISurface.SampleClass"/>) has it from <c>Depth</c> on. From 0.01 to 1,000 either way.</param>
/// <param name="Reach">How far around that mean goes, in metres, from 10 to 200: hollows some two to four times as wide are found.</param>
[GameplayOutput]
public readonly record struct SurfaceHollow(double Depth, double Reach)
{
    /// <summary>How much of the ground counts as such a hollow where it is drawn by points too far apart to show one, from 0 to 1: 0.2 by default. As much
    /// as it covers near by keeps the ground's colour the same from afar.</summary>
    public double Usual { get; init; } = 0.2;
}

/// <summary>How a <see cref="SurfaceClass"/> lies on other ground in patches.</summary>
/// <example>
/// <code>
/// var table = SurfaceClasses.Default
///     .Before("water ice", new SurfaceClass("drift") { Liquid = SurfaceLiquid.Ice, Patches = new SurfacePatches(0.2, 6) { Drawn = 3 } })
///     .Before("rock", new SurfaceClass("sand on rock") { Slope = (null, 40), Wetness = (null, 0.5), Patches = new SurfacePatches(0.35, 12) });
/// </code>
/// </example>
/// <param name="Share">How much of the ground they cover, from 0.01 to 0.99.</param>
/// <param name="Width">How wide they usually are, in metres, from 2 to 1,000: there are smaller and larger ones, in groups. Less is left of those narrower than some 5,
/// as a Node's points lie a metre apart at best.</param>
[GameplayOutput]
public readonly record struct SurfacePatches(double Share, double Width)
{
    /// <summary>Over how many metres a patch thins out at its edge, from 0 for a clean cut to <see cref="Width"/>: 0.5 by default. It is never drawn narrower than a
    /// Node's points lie apart.</summary>
    public double Edge { get; init; } = 0.5;

    /// <summary>How many times longer they are from east to west, as a body's prevailing winds blow, than from north to south, from 1 to 8: 1 by default. Less towards
    /// the poles, where they are round.</summary>
    public double Drawn { get; init; } = 1;
}
