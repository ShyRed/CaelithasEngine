using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>What a body wears to be ridden, led or loaded: straps, saddles and what hangs from them, each part optional. Look only.</summary>
/// <remarks>
/// It is laid on the body's own skin, so it fits any <see cref="AnimalPlan"/>, a horse's, a goat's or a dragon's, by where things lie, as shares of a part's length. What is made by people has lengths in metres: a strap is as wide
/// on a dragon as on a goat, and a saddle is as large as its rider wants it (<see cref="TackSaddle.Rider"/>). A bridle alone, a halter, a pack saddle without stirrups, a saddle for two are other data and no other code.
/// </remarks>
/// <example>
/// <code>
/// TackBundle tack = new TackGenerator().Generate(new TackRecipe(horse, TackPlan.Riding), context);
///
/// // Bareback, with the bridle and its reins alone:
/// var bareback = TackPlan.Riding with { Saddles = [], Straps = TackPlan.Riding.Straps.RemoveAt(0) };
/// </code>
/// </example>
[VisualOutput]
public sealed partial record TackPlan
{
    /// <summary>The straps: girth, noseband, cheekpieces.</summary>
    public ImmutableArray<TackStrap> Straps { get; init; } = [];

    /// <summary>The saddles, for riders or for loads: none, one or several.</summary>
    public ImmutableArray<TackSaddle> Saddles { get; init; } = [];

    /// <summary>What else hangs: reins, a lead rope.</summary>
    public ImmutableArray<TackLine> Lines { get; init; } = [];

    internal void Validate(ImmutableArray<string> parts)
    {
        foreach (var strap in Straps)
        {
            Check(strap.Way is { IsDefault: false, Length: >= 2 }, $"The strap \"{strap.Name}\" goes by two places at least.");
            Check(strap is { Width: > 0 and <= 1, Thickness: > 0 and <= 0.1f, Loose: >= 0 and <= 0.5f, Material: <= TackGenerator.Iron }, $"The strap \"{strap.Name}\" has a width, a thickness, a slack or a material out of range.");
            Check(strap.Ring is null or { Radius: > 0 and <= 0.5f, Thickness: > 0 }, $"The ring of the strap \"{strap.Name}\" has no size.");
            foreach (var place in strap.Way)
            {
                Place(place, strap.Name);
            }
        }

        foreach (var line in Lines)
        {
            Place(line.From, line.Name);
            Check(line is { Length: > 0 and <= 100, Width: > 0 and <= 1, Thickness: > 0 and <= 0.5f, Bones: >= 2 and <= 24, Off: >= 0 and <= 1, ToOff: >= 0 and <= 1, Material: <= TackGenerator.Iron }, $"The line \"{line.Name}\" has a length, a width, a thickness, a number of bones (2 to 24), a way off the skin or a material out of range.");
            Check(line.HeldBy is not { } saddle || Saddles.Any(one => one.Name == saddle && one.Hands is not null), $"The line \"{line.Name}\" is held by who sits on \"{line.HeldBy}\": a saddle of this plan that says where its rider's hands are.");
            if (line.To is { } to)
            {
                Place(to, line.Name);
            }
        }

        foreach (var saddle in Saddles)
        {
            Place(saddle.Middle, saddle.Name);
            Check(saddle is { Length: > 0 and <= 5, Rider: >= 0.3f and <= 10 }, $"The saddle \"{saddle.Name}\" is {saddle.Length} m long and for somebody of {saddle.Rider} m: more than 0 and at most 5, and 0.3 to 10.");
            Check(saddle.Stirrups is null or { Bones: >= 3 and <= 24, Length: > 0, Height: > 0, Inside: > 0 }, $"The stirrups of \"{saddle.Name}\" hang by three bones at least, the last one the iron's, and have a size.");
        }

        // A line's bones are called by it, and a saddle's stirrups and who holds a line by the saddle.
        foreach (var twice in Lines.Select(static line => line.Name).GroupBy(static name => name).Concat(Saddles.Select(static saddle => saddle.Name).GroupBy(static name => name)).Where(static same => same.Count() > 1))
        {
            Check(false, $"Two are called \"{twice.Key}\": each line and each saddle has a name of its own.");
        }

        foreach (var saddle in Saddles)
        {
            var stirrup = Saddles.Length == 1 ? "stirrup" : $"{saddle.Name} stirrup";
            Check(saddle.Stirrups is null || Lines.All(line => line.Name != stirrup), $"A line can't be called \"{stirrup}\": the saddle's own are.");
        }

        void Place(TackPlace place, string what) =>
            Check(parts.Contains(place.Part) && place.Along is >= 0 and <= 1 && place.Down is >= 0 and <= 1, $"\"{what}\" lies at {place}: that takes a part the body has, and shares from 0 to 1. It has {string.Join(", ", parts)}.");

        static void Check(bool isRight, string what)
        {
            if (!isRight)
            {
                throw new ArgumentException(what);
            }
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Straps.Length);
        foreach (var strap in Straps)
        {
            strap.Write(ref writer);
        }

        writer.Write(Saddles.Length);
        foreach (var saddle in Saddles)
        {
            saddle.Write(ref writer);
        }

        writer.Write(Lines.Length);
        foreach (var line in Lines)
        {
            line.Write(ref writer);
        }
    }
}

/// <summary>A place on a body as one sees it from the side.</summary>
/// <param name="Part">The part of its <see cref="AnimalPlan"/>, by the name it has there.</param>
/// <param name="Along">How far along that part, as a share of its length, from its first section to its last.</param>
/// <param name="Down">How far down across it: 0 on its upper outline, such as a back, 1 on its lower one, such as a belly. In between it is on both sides.</param>
[VisualOutput]
public readonly record struct TackPlace(string Part, float Along, float Down = 0)
{
    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Part);
        writer.Write(Along);
        writer.Write(Down);
    }
}

/// <summary>A strap on the skin, the same on both sides: a line in the side view, as a plan's sections are.</summary>
/// <remarks>
/// A line that begins or ends on an outline (<see cref="TackPlace.Down"/> 0 or 1) goes over to the other side there. So one from outline to outline is a loop, as a noseband, and one from the belly to half-way up is a girth.
/// It is taut: over a hollow it goes straight.
/// </remarks>
/// <param name="Name">What it is called.</param>
/// <param name="Way">The places it goes by.</param>
[VisualOutput]
public sealed record TackStrap(string Name, ImmutableArray<TackPlace> Way)
{
    /// <summary>How wide it is, in metres.</summary>
    public float Width { get; init; } = 0.022f;

    /// <summary>How thick, in metres.</summary>
    public float Thickness { get; init; } = 0.004f;

    /// <summary>How far it hangs off the skin at the end of its way, in metres: a throatlash leaves room for a fist. 0 by default.</summary>
    public float Loose { get; init; }

    /// <summary>A ring at its end, such as a bit's. Null, the default, for none.</summary>
    public TackRing? Ring { get; init; }

    /// <summary>Where along its way a buckle sits on either side, as a share. Null, the default, for none.</summary>
    public float? Buckle { get; init; }

    /// <summary>The material slot it is drawn with, one of the <see cref="TackGenerator"/>'s: leather by default.</summary>
    public uint Material { get; init; } = TackGenerator.Leather;

    /// <summary>Its colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = TackPlan.Brown;

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write(Way.Length);
        foreach (var place in Way)
        {
            place.Write(ref writer);
        }

        foreach (var number in (ReadOnlySpan<float>)[Width, Thickness, Loose, Ring?.Radius ?? 0, Ring?.Thickness ?? 0, Ring is { HasBar: true } ? 1 : 0, Buckle ?? -1, Material, Colour.X, Colour.Y, Colour.Z])
        {
            writer.Write(number);
        }
    }
}

/// <summary>An iron ring at a strap's end, one on each side.</summary>
/// <param name="Radius">To the middle of the iron, in metres.</param>
/// <param name="Thickness">How thick the iron is, in metres.</param>
/// <param name="HasBar">Whether a bar joins both through the mouth: a bit.</param>
[VisualOutput]
public sealed record TackRing(float Radius, float Thickness = 0.006f, bool HasBar = false);

/// <summary>A saddle on a back or a neck, hard parts on the one bone beneath its middle. It is of parts, each optional: a riding saddle has pad, seat, flaps and stirrups, a pack saddle pad, boards and arches.</summary>
/// <remarks>Its lengths are in metres for somebody of 1.75 m, and all but the thicknesses go along with <see cref="Rider"/>. What sticks out of a back it lies before, behind or over, by where its middle is.</remarks>
/// <param name="Name">What it is called, for lines that its rider holds.</param>
/// <param name="Middle">Where its middle is: on an upper outline.</param>
[VisualOutput]
public sealed record TackSaddle(string Name, TackPlace Middle)
{
    // Whose lengths the numbers are.
    private const float Usual = 1.75f;

    /// <summary>How tall the rider is that it is made for, in metres: seat, stirrups and where the hands are follow from it.</summary>
    public float Rider { get; init; } = Usual;

    /// <summary>How long its hard parts are, in metres.</summary>
    public float Length { get; init; } = 0.44f;

    /// <summary>Wool or felt under all of it. Null for none.</summary>
    public TackPad? Pad { get; init; } = new();

    /// <summary>Two boards along the back, one on each side of the spine. Null, the default, for none.</summary>
    public TackBoards? Boards { get; init; }

    /// <summary>An arch over the spine in front, from board to board. Null, the default, for none.</summary>
    public TackArch? Front { get; init; }

    /// <summary>The same behind.</summary>
    public TackArch? Rear { get; init; }

    /// <summary>What a rider sits on. Null for a saddle that nobody rides.</summary>
    public TackSeat? Seat { get; init; } = new();

    /// <summary>The leather between a rider's leg and the girth. Null for none.</summary>
    public TackFlaps? Flaps { get; init; } = new();

    /// <summary>What a rider's feet stand in. Null for none.</summary>
    public TackStirrups? Stirrups { get; init; } = new();

    /// <summary>Where a rider's hands are, from where they sit: to either side, up and ahead. Null for somebody who holds nothing.</summary>
    public Vector3? Hands { get; init; } = new(0.09f, 0.2f, 0.3f);

    // The same with its lengths as long as its rider wants them.
    internal TackSaddle Fitted()
    {
        var size = Rider / Usual;
        return this with
        {
            Rider = Usual, Length = Length * size, Hands = Hands * size,
            Pad = Pad is { } pad ? pad with { Over = pad.Over * size, Down = pad.Down * size } : null,
            Boards = Boards is { } boards ? boards with { Aside = boards.Aside * size, Width = boards.Width * size } : null,
            Front = Front is { } front ? front with { Height = front.Height * size, Width = front.Width * size } : null,
            Rear = Rear is { } rear ? rear with { Height = rear.Height * size, Width = rear.Width * size } : null,
            Seat = Seat is { } seat ? seat with { Front = seat.Front * size, Low = seat.Low * size, Rear = seat.Rear * size, Waist = seat.Waist * size, Width = seat.Width * size } : null,
            Flaps = Flaps is { } flaps ? flaps with { Down = flaps.Down * size, Length = flaps.Length * size, Ahead = flaps.Ahead * size } : null,
            Stirrups = Stirrups is { } irons ? irons with { Ahead = irons.Ahead * size, Down = irons.Down * size, Length = irons.Length * size, Inside = irons.Inside * size, Height = irons.Height * size, Tread = irons.Tread * size } : null,
        };
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        Middle.Write(ref writer);
        writer.Write(Length);
        writer.Write(Rider);
        ReadOnlySpan<float> numbers =
        [
            Pad is null ? 0 : 1, Pad?.Over ?? 0, Pad?.Down ?? 0, Pad?.Thickness ?? 0, Pad?.Colour.X ?? 0, Pad?.Colour.Y ?? 0, Pad?.Colour.Z ?? 0,
            Boards is null ? 0 : 1, Boards?.Aside ?? 0, Boards?.Width ?? 0, Boards?.Thickness ?? 0, Boards?.Colour.X ?? 0, Boards?.Colour.Y ?? 0, Boards?.Colour.Z ?? 0,
            Front is null ? 0 : 1, Front?.Height ?? 0, Front?.Width ?? 0, Front?.Thickness ?? 0, Rear is null ? 0 : 1, Rear?.Height ?? 0, Rear?.Width ?? 0, Rear?.Thickness ?? 0,
            Seat is null ? 0 : 1, Seat?.Front ?? 0, Seat?.Low ?? 0, Seat?.Rear ?? 0, Seat?.Waist ?? 0, Seat?.Width ?? 0, Seat?.Colour.X ?? 0, Seat?.Colour.Y ?? 0, Seat?.Colour.Z ?? 0,
            Hands is null ? 0 : 1, Hands?.X ?? 0, Hands?.Y ?? 0, Hands?.Z ?? 0, Stirrups is null ? 0 : 1, Stirrups?.Ahead ?? 0, Stirrups?.Down ?? 0, Stirrups?.Length ?? 0, Stirrups?.Width ?? 0, Stirrups?.Thickness ?? 0, Stirrups?.Bones ?? 0,
            Stirrups?.Inside ?? 0, Stirrups?.Height ?? 0, Stirrups?.Tread ?? 0, Stirrups?.Iron ?? 0, Stirrups?.Turn ?? 0, Stirrups?.Colour.X ?? 0, Stirrups?.Colour.Y ?? 0, Stirrups?.Colour.Z ?? 0,
            Flaps is null ? 0 : 1, Flaps?.Down ?? 0, Flaps?.Length ?? 0, Flaps?.Ahead ?? 0, Flaps?.Thickness ?? 0, Flaps?.Colour.X ?? 0, Flaps?.Colour.Y ?? 0, Flaps?.Colour.Z ?? 0,
        ];
        foreach (var number in numbers)
        {
            writer.Write(number);
        }
    }
}

/// <summary>A saddle's pad, which bends with what it lies on.</summary>
[VisualOutput]
public sealed record TackPad
{
    /// <summary>How much longer than the saddle it is before and behind it, in metres.</summary>
    public float Over { get; init; } = 0.05f;

    /// <summary>How far down either side it reaches, from the spine along the skin, in metres.</summary>
    public float Down { get; init; } = 0.38f;

    /// <summary>How thick it is, in metres. The back moves by about a centimetre against the saddle, and this takes it up.</summary>
    public float Thickness { get; init; } = 0.018f;

    /// <summary>Its colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = new(0.42f, 0.37f, 0.29f);
}

/// <summary>The boards of a saddle: they carry it on the ribs and keep it off the spine.</summary>
[VisualOutput]
public sealed record TackBoards
{
    /// <summary>How far from the spine they begin, along the back, in metres.</summary>
    public float Aside { get; init; } = 0.045f;

    /// <summary>How wide each is, in metres.</summary>
    public float Width { get; init; } = 0.12f;

    /// <summary>How thick, in metres.</summary>
    public float Thickness { get; init; } = 0.02f;

    /// <summary>The colour of boards and arches, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = new(0.21f, 0.13f, 0.07f);
}

/// <summary>An arch of a saddle.</summary>
/// <param name="Height">How high its top is over the spine, in metres.</param>
/// <param name="Width">How wide it is along the back, in metres.</param>
/// <param name="Thickness">How thick, in metres.</param>
[VisualOutput]
public sealed record TackArch(float Height, float Width = 0.05f, float Thickness = 0.028f);

/// <summary>A saddle's seat: how high it is over the back in front, where one sits and behind, and how wide. In metres.</summary>
[VisualOutput]
public sealed record TackSeat
{
    /// <summary>How high it is in front, at the pommel.</summary>
    public float Front { get; init; } = 0.115f;

    /// <summary>How high at its lowest, where one sits.</summary>
    public float Low { get; init; } = 0.07f;

    /// <summary>How high behind, at the cantle.</summary>
    public float Rear { get; init; } = 0.13f;

    /// <summary>How wide it is where the thighs go down, a little before the middle.</summary>
    public float Waist { get; init; } = 0.17f;

    /// <summary>How wide behind.</summary>
    public float Width { get; init; } = 0.3f;

    /// <summary>Its colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = TackPlan.Brown;
}

/// <summary>A saddle's flaps, which hang over the pad and the girth's straps.</summary>
[VisualOutput]
public sealed record TackFlaps
{
    /// <summary>How far down they reach, from the spine along the side, in metres.</summary>
    public float Down { get; init; } = 0.47f;

    /// <summary>How long they are along the animal, in metres.</summary>
    public float Length { get; init; } = 0.34f;

    /// <summary>How far before the saddle's middle the middle of a flap is, in metres.</summary>
    public float Ahead { get; init; } = 0.03f;

    /// <summary>How thick the leather is, in metres.</summary>
    public float Thickness { get; init; } = 0.005f;

    /// <summary>Its colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = TackPlan.Brown;
}

/// <summary>A saddle's stirrups: a leather on either side and an iron at its end, on bones of their own.</summary>
[VisualOutput]
public sealed record TackStirrups
{
    /// <summary>How far before the saddle's middle the leathers hang, in metres.</summary>
    public float Ahead { get; init; } = 0.06f;

    /// <summary>How far down from the spine, along the side, in metres.</summary>
    public float Down { get; init; } = 0.12f;

    /// <summary>How long they are down to what the foot stands on, in metres: about as long as an arm.</summary>
    public float Length { get; init; } = 0.68f;

    /// <summary>How wide the leather is, in metres.</summary>
    public float Width { get; init; } = 0.027f;

    /// <summary>How thick, in metres: a strap laid double.</summary>
    public float Thickness { get; init; } = 0.007f;

    /// <summary>How many bones each side hangs by, the last one the iron's.</summary>
    public int Bones { get; init; } = 5;

    /// <summary>How wide the iron is inside, in metres: a boot and a finger on either side of it.</summary>
    public float Inside { get; init; } = 0.12f;

    /// <summary>How high it is, from the leather to what the foot stands on, in metres.</summary>
    public float Height { get; init; } = 0.13f;

    /// <summary>How long what the foot stands on is, from heel to toe, in metres.</summary>
    public float Tread { get; init; } = 0.035f;

    /// <summary>How thick the iron is, in metres.</summary>
    public float Iron { get; init; } = 0.009f;

    /// <summary>How far it is turned out from lying along the flank, in radians: a right angle by default, ready for a foot.</summary>
    public float Turn { get; init; } = MathF.PI / 2;

    /// <summary>The leather's colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = TackPlan.Brown;
}

/// <summary>A strap or a rope that hangs from a place on both sides, or from the middle, on bones of its own, and may be held at its other end: a rein, a lead rope.</summary>
/// <param name="Name">What it is called; its bones are "left" and "right" of it, and a number.</param>
/// <param name="From">Where it hangs, from the edge of the ring there if there is one. A place on an outline is in the middle, and there is one of it; else there are two, one on each side.</param>
/// <param name="Length">How long it is, in metres: reins to the hand, not to the buckle behind it.</param>
[VisualOutput]
public sealed record TackLine(string Name, TackPlace From, float Length)
{
    /// <summary>How far off the skin it hangs there and lies elsewhere, in metres.</summary>
    public float Off { get; init; } = 0.01f;

    /// <summary>Where its other end lies as long as no one holds it: reins before a saddle. Null, the default, for one that hangs free.</summary>
    public TackPlace? To { get; init; }

    /// <summary>How far off the skin that end lies, in metres: on top of a pommel. 0, the default, for as far as the rest of it.</summary>
    public float ToOff { get; init; }

    /// <summary>The <see cref="TackSaddle.Name"/> of the saddle whose rider holds it. Null, the default, for one that no rider holds.</summary>
    public string? HeldBy { get; init; }

    /// <summary>How wide it is, in metres.</summary>
    public float Width { get; init; } = 0.016f;

    /// <summary>How thick, in metres. As thick as it is wide it is a rope, and round.</summary>
    public float Thickness { get; init; } = 0.004f;

    /// <summary>How many bones it bends on.</summary>
    public int Bones { get; init; } = 8;

    /// <summary>The material slot it is drawn with, one of the <see cref="TackGenerator"/>'s: leather by default.</summary>
    public uint Material { get; init; } = TackGenerator.Leather;

    /// <summary>Its colour, as a linear albedo.</summary>
    public Vector3 Colour { get; init; } = TackPlan.Brown;

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        From.Write(ref writer);
        writer.Write(To is not null);
        To?.Write(ref writer);
        writer.Write(HeldBy ?? "");
        foreach (var number in (ReadOnlySpan<float>)[Length, Off, ToOff, Width, Thickness, Bones, Material, Colour.X, Colour.Y, Colour.Z])
        {
            writer.Write(number);
        }
    }
}
