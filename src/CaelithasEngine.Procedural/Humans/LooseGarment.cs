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
    /// <summary>
    /// Whether it lies on the loose Garments worn before it, as a coat or a cape does. If not, it lies on what is tight and is pushed into the others: a scarf into a
    /// tunic's neckline.
    /// </summary>
    public bool IsOuter { get; init; }

    /// <summary>Its pieces.</summary>
    public required ImmutableArray<GarmentWrap> Wraps { get; init; }

    internal override void Check()
    {
        if (Wraps.IsDefaultOrEmpty)
        {
            throw new ArgumentException($"The {Name} has no pieces: give it at least one wrap.", nameof(Wraps));
        }

        CheckMaterial(Name, Material);
        foreach (var wrap in Wraps)
        {
            CheckMaterial(Name, wrap.Material);
            wrap.Check(Name);
        }
    }

    internal override void Write(ref RecipeWriter writer)
    {
        Check();
        writer.Write("loose");
        base.Write(ref writer);
        writer.Write(IsOuter);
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
    /// <summary>The line it is wrapped round: a place for each entry, in the middle of the joints named there. Along it counts 0 at the first, 1 at the second, and below 0 what lies before the first.</summary>
    public required ImmutableArray<ImmutableArray<string>> Axis { get; init; }

    /// <summary>The bones whose skin it lies on, and whose movement it follows. An arm isn't among those of a trunk, or the cloth would go round both.</summary>
    public required ImmutableArray<string> Over { get; init; }

    /// <summary>Those of them that move out from under it, so that their skin is built all the same: the arms under a cape. None by default.</summary>
    public ImmutableArray<string> Bared { get; init; } = [];

    /// <summary>Where along the axis it begins.</summary>
    public required float From { get; init; }

    /// <summary>Where along the axis it ends.</summary>
    public required float To { get; init; }

    /// <summary>How it lies at places along the axis, in their order. Between two of them it changes evenly.</summary>
    public required ImmutableArray<GarmentStop> Stops { get; init; }

    /// <summary>How many folds run along it, all round.</summary>
    public int FoldCount { get; init; } = 9;

    /// <summary>How many gathers run along it, all round: narrower folds than those, and no two alike, as where a belt draws cloth together.</summary>
    public int GatherCount { get; init; } = 22;

    /// <summary>To which side its room is, in radians from ahead, and how much of it, from 0 to 1: at 1 it lies on the skin on the other side. Even all round by
    /// default; a sleeve lies on top of the shoulder and hangs loose under the arm.</summary>
    public (float Around, float Share) Slack { get; init; }

    /// <summary>To which side its creases lie, in radians from ahead, and how far they reach round it to either side. All round by default; at an elbow only where it bends.</summary>
    public (float Around, float Reach) Creased { get; init; } = (0, float.PositiveInfinity);

    /// <summary>Where the cloth is held or caught, and folds run out from: an armpit, a buckle.</summary>
    public ImmutableArray<GarmentPull> Pulls { get; init; } = [];

    /// <summary>From where along it has an inner side: where one looks up a skirt or into a slit. None by default, for a piece whose ends lie on something or
    /// inside another piece, as a sleeve's do: let its last stop come close to the skin.</summary>
    public float LinedFrom { get; init; } = float.PositiveInfinity;

    /// <summary>From where along it hangs down free: from there on it never comes closer to the axis again, and swings with <see cref="Swings"/>. None by default.</summary>
    public float HangsFrom { get; init; } = float.PositiveInfinity;

    /// <summary>How long a hollow along it the cloth spans, in metres: from a chin to a collar. None by default, as a hollow round it is always spanned.</summary>
    public float Spanning { get; init; }

    /// <summary>How level its rings lie, from 0, square to the axis, to 1: a scarf round a neck that leans.</summary>
    public float Level { get; init; }

    /// <summary>The two bones, left and right, that move what hangs free, each the side it is on; the rest follows the last bones it lies on. Without them, what hangs free follows what it lies on and what is beside that.</summary>
    public (string Left, string Right) Swings { get; init; } = ("", "");

    /// <summary>How much deeper it begins in front than behind, along the axis: a round neckline.</summary>
    public float Neckline { get; init; }

    /// <summary>Whether it lies on the pieces before it instead of on the skin, as a belt does on a tunic.</summary>
    public bool IsOnTop { get; init; }

    /// <summary>How uneven its end is, in metres.</summary>
    public float Uneven { get; init; }

    /// <summary>From where along it is slit in front, and how wide at its end, in radians to either side. None by default.</summary>
    public (float From, float Width) Slit { get; init; } = (float.PositiveInfinity, 0);

    /// <summary>A hole in front from one place along it to another, and how wide in its middle, in radians to either side: a hood's. None by default.</summary>
    public (float From, float To, float Width) Opening { get; init; }

    /// <summary>How far its beginning is drawn back, in metres, where it runs out into a peak above what it lies on, as a hood's does. None by default.</summary>
    public float Peak { get; init; }

    /// <summary>Its rows and columns at Detail Level 0; every coarser one has fewer.</summary>
    public (int Rows, int Columns) Grid { get; init; } = (24, 48);

    /// <summary>A colour of its own in place of the Garment's, such as a belt's.</summary>
    public System.Numerics.Vector3? Colour { get; init; }

    /// <summary>A material slot of its own in place of the Garment's, as a belt's.</summary>
    public uint? Material { get; init; }

    // Whether it has an edge in front anywhere, and how far round it that is on either side, in radians: that of a slit or of an opening.
    internal bool IsOpen => Slit.Width > 0 || Opening.Width > 0;

    internal float EdgeAt(float along)
    {
        var slit = Slit.Width > 0 ? Slit.Width * Math.Clamp((along - Slit.From) / (To - Slit.From), 0, 1) : 0;
        var part = Opening.Width > 0 ? Math.Clamp(((along - Opening.From) / (Opening.To - Opening.From) * 2) - 1, -1, 1) : 1;

        // Soon as wide as in its middle, and round at both ends.
        return Math.Max(slit, Opening.Width * MathF.Sqrt(1 - (part * part * part * part)));
    }

    internal void Check(string name)
    {
        if (Axis.IsDefault || Axis.Length < 2 || Over.IsDefaultOrEmpty || Bared.IsDefault || Stops.IsDefaultOrEmpty || !(From < To) || !(Level is >= 0 and <= 1) || !(Spanning is >= 0 and <= 1) || !(Slack.Share is >= 0 and <= 1) || Grid.Rows < 2 || Grid.Columns < 6)
        {
            throw new ArgumentException($"A piece of the {name} needs an axis of two places at least, bones to lie on, a stop, an end after its beginning, a Level, a Spanning and a share of Slack of 0 to 1, 2 rows and 6 columns.", nameof(name));
        }

        if (Opening.Width != 0 && !(Opening.Width is > 0 and < 3 && Opening.From >= From && Opening.To > Opening.From && Opening.To <= To))
        {
            throw new ArgumentException($"The {nameof(Opening)} of a piece of the {name} lies within it, ends after it begins and is up to 3 radians wide to either side, not {Opening}.", nameof(name));
        }

        if (!(Peak is >= 0 and <= 1))
        {
            throw new ArgumentException($"The {nameof(Peak)} of a piece of the {name} is drawn back by 0 to 1 m, not {Peak}.", nameof(name));
        }

        if (!(Creased.Reach > 0))
        {
            throw new ArgumentException($"The creases of a piece of the {name} reach further than 0 radians round it ({nameof(Creased)}), not {Creased.Reach}.", nameof(name));
        }

        if (Pulls.IsDefault || Pulls.Any(static pull => !(pull.Reach > 0) || !(pull.Height >= 0)))
        {
            throw new ArgumentException($"The {nameof(Pulls)} of a piece of the {name} are a list, if an empty one, and each reaches further than 0 m and is 0 m high or more.", nameof(name));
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
        writer.Write(string.Join('+', Bared));
        writer.Write(From);
        writer.Write(To);
        writer.Write(Stops.Length);
        foreach (var stop in Stops)
        {
            writer.Write(stop.Along);
            writer.Write(stop.Room);
            writer.Write(stop.Folds);
            writer.Write(stop.Rings);
            writer.Write(stop.Gathers);
        }

        writer.Write(FoldCount);
        writer.Write(GatherCount);
        writer.Write(Slack.Around);
        writer.Write(Slack.Share);
        writer.Write(Creased.Around);
        writer.Write(Creased.Reach);
        writer.Write(Pulls.Length);
        foreach (var pull in Pulls)
        {
            writer.Write(pull.Along);
            writer.Write(pull.Around);
            writer.Write(pull.Reach);
            writer.Write(pull.Height);
        }

        writer.Write(LinedFrom);
        writer.Write(HangsFrom);
        writer.Write(Level);
        writer.Write(Spanning);
        writer.Write(Swings.Left);
        writer.Write(Swings.Right);
        writer.Write(Neckline);
        writer.Write(IsOnTop);
        writer.Write(Uneven);
        writer.Write(Slit.From);
        writer.Write(Slit.Width);
        writer.Write(Opening.From);
        writer.Write(Opening.To);
        writer.Write(Opening.Width);
        writer.Write(Peak);
        writer.Write(Grid.Rows);
        writer.Write(Grid.Columns);
        writer.Write(Colour is not null);
        writer.Write(Colour?.X ?? 0);
        writer.Write(Colour?.Y ?? 0);
        writer.Write(Colour?.Z ?? 0);
        writer.Write(Material is not null);
        writer.Write((long)(Material ?? 0));
    }
}

/// <summary>How a <see cref="GarmentWrap"/> lies at one place along its axis.</summary>
/// <param name="Along">Where.</param>
/// <param name="Room">How far it is from the skin, in metres.</param>
/// <param name="Folds">How high the folds that run along it are, in metres.</param>
/// <param name="Rings">How high the creases that run round it are, in metres, as at an elbow or over a belt.</param>
/// <param name="Gathers">How high its gathers are, in metres.</param>
[VisualOutput]
public readonly record struct GarmentStop(float Along, float Room, float Folds = 0, float Rings = 0, float Gathers = 0);

/// <summary>A place on a <see cref="GarmentWrap"/> from which folds run out to all sides and fade.</summary>
/// <param name="Along">Where along the axis.</param>
/// <param name="Around">Where round it, in radians from ahead: to the right on what hangs down, under the arm on a left sleeve and on top of a right one.</param>
/// <param name="Reach">How far the folds run, in metres.</param>
/// <param name="Height">How high they are, in metres.</param>
[VisualOutput]
public readonly record struct GarmentPull(float Along, float Around, float Reach, float Height);
