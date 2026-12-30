using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>One kind of particle in an Effect: how many are born and where, how they move, and what they look like over their life.</summary>
/// <param name="Name">What it is called in messages, and what picks its Seed: unique within a Recipe.</param>
[VisualOutput]
public sealed record EffectPart(string Name)
{
    /// <summary>The most particles of one part alive at once.</summary>
    public const int MaxAlive = 4_096;

    /// <summary>How many are born, and when: 10 a second by default.</summary>
    public Births Births { get; init; } = Births.PerSecond(10);

    /// <summary>Where they are born, about the Effect's place: at it by default.</summary>
    public BirthPlace From { get; init; }

    /// <summary>How long each lives, in seconds: 1 by default. Lasting ones live as long as the Effect.</summary>
    public Between Life { get; init; } = 1;

    /// <summary>How they move.</summary>
    public EffectMotion Motion { get; init; } = new();

    /// <summary>Their picture: a puff by default.</summary>
    public EffectImage Image { get; init; } = EffectImage.Puff;

    /// <summary>Their width in metres over their life: 0.1 by default.</summary>
    public EffectCurve Width { get; init; } = 0.1;

    /// <summary>Their height in metres over their life, along their way if it isn't the width; null, the default, for as high as wide.</summary>
    /// <remarks>Set, it also turns the picture: up lies along the particle's way through the air. Not set, the picture keeps upright.</remarks>
    public EffectCurve? Height { get; init; }

    /// <summary>The colour the world's light falls on, linear Rec. 709: white by default.</summary>
    public Vector3 Color { get; init; } = Vector3.One;

    /// <summary>How much the tint given with a burst or an Effect, such as the ground's colour, counts: 0 (not) to 1.</summary>
    public float Tint { get; init; }

    /// <summary>How much of what lies behind each hides, 0 to 1, over its life: 0, the default, for what only glows.</summary>
    public EffectCurve Opacity { get; init; }

    /// <summary>What they shine by themselves: nothing by default.</summary>
    public Glow Glow { get; init; }

    /// <summary>The most of them that can be alive at once.</summary>
    /// <remarks>More than <see cref="MaxAlive"/> are refused when the Effect is added.</remarks>
    public int Alive => Births.Kind == BirthKind.PerSecond
        ? (int)Math.Min(Math.Ceiling((double)Math.Max(Life.From, Life.To) * Births.Number) + 1, int.MaxValue)
        : (int)Births.Number;

    /// <summary>Throws if a value is out of its range, naming the part and the value.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        Check(!string.IsNullOrEmpty(Name), "a Name, which messages and its Seed use");
        Check(float.IsFinite(Births.Number) && Births.Number > 0, $"births above 0, not {Births.Number}");
        Check(Life.From > 0 && Life.To > 0 && float.IsFinite(Life.From) && float.IsFinite(Life.To), $"a Life above 0 s, not {Life.From} to {Life.To}");
        Check(Alive <= MaxAlive, $"at most {MaxAlive} particles alive, not {Alive}: fewer births or a shorter Life");
        Check(float.IsFinite(From.Radius) && From.Radius >= 0, $"a birth place of 0 m or more, not {From.Radius}");
        Check(Motion is not null, "a Motion");
        var m = Motion!;
        Check(float.IsFinite(m.Speed.From) && float.IsFinite(m.Speed.To) && float.IsFinite(m.Lift) && float.IsFinite(m.Wind), "a finite Speed, Lift and Wind");
        Check(float.IsFinite(m.Drag) && m.Drag >= 0, $"a Drag of 0 or more, not {m.Drag}");
        Check(m.Spread >= (m.Way == BirthWay.Along ? -MathF.PI : 0) && m.Spread <= MathF.PI, $"a Spread from 0 to π, or below 0 to -π for {nameof(BirthWay.Along)}, not {m.Spread}");
        Check(m.Follow is >= 0 and <= 1, $"a Follow from 0 to 1, not {m.Follow}");
        Check(float.IsFinite(m.Swirl) && m.Swirl >= 0, $"a Swirl of 0 m or more, not {m.Swirl}");
        Check(Tint is >= 0 and <= 1, $"a Tint from 0 to 1, not {Tint}");
        Check(IsColor(Color), $"a finite Color of 0 or more, not {Color}");
        Check(IsColor(Glow.Color), $"a Glow with a finite Color of 0 or more, not {Glow.Color}");
        Check(Opacity.Max <= 1, $"an Opacity of at most 1, not {Opacity.Max}");
    }

    // One value that is no number would spread over the whole picture as TAA mixes it in.
    private static bool IsColor(Vector3 color) =>
        color.X >= 0 && color.Y >= 0 && color.Z >= 0 && float.IsFinite(color.X) && float.IsFinite(color.Y) && float.IsFinite(color.Z);

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write((int)Births.Kind);
        writer.Write(Births.Number);
        writer.Write(From.Radius);
        writer.Write(From.IsRing);
        writer.Write(From.FacesEye);
        Write(ref writer, Life);
        writer.Write((int)Motion.Way);
        Write(ref writer, Motion.Speed);
        writer.Write(Motion.Spread);
        writer.Write(Motion.Lift);
        writer.Write(Motion.Drag);
        writer.Write(Motion.Wind);
        writer.Write(Motion.Follow);
        writer.Write(Motion.Swirl);
        writer.Write((int)Image);
        Width.Write(ref writer);
        writer.Write(Height is not null);
        Height?.Write(ref writer);
        Write(ref writer, Color);
        writer.Write(Tint);
        Opacity.Write(ref writer);
        Glow.Brightness.Write(ref writer);
        Glow.Kelvin.Write(ref writer);
        Write(ref writer, Glow.Color);
    }

    private static void Write(ref RecipeWriter writer, Between value)
    {
        writer.Write(value.From);
        writer.Write(value.To);
    }

    private static void Write(ref RecipeWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private void Check(bool ok, string needs)
    {
        if (!ok)
        {
            throw new ArgumentException($"The effect part '{Name}' needs {needs}.");
        }
    }
}

/// <summary>When an Effect's particles are born.</summary>
public enum BirthKind
{
    /// <summary>One after another, for as long as the Effect goes on.</summary>
    PerSecond,

    /// <summary>All at once, when the Effect begins.</summary>
    Once,

    /// <summary>All at once, and they stay as long as the Effect does, such as a candle's flame.</summary>
    Lasting,
}

/// <summary>How many particles of a part are born, and when.</summary>
/// <param name="Kind">When.</param>
/// <param name="Number">How many: a second, or in all.</param>
public readonly record struct Births(BirthKind Kind, float Number)
{
    /// <summary>So many a second, for as long as the Effect goes on.</summary>
    public static Births PerSecond(double rate) => new(BirthKind.PerSecond, (float)rate);

    /// <summary>So many at once, when the Effect begins.</summary>
    public static Births Once(int count) => new(BirthKind.Once, count);

    /// <summary>So many that stay as long as the Effect does.</summary>
    public static Births Lasting(int count) => new(BirthKind.Lasting, count);
}

/// <summary>Where a part's particles are born: over a disc or on a ring about the Effect's place, across the way births go.</summary>
/// <param name="Radius">The radius in metres; 0 for a point.</param>
public readonly record struct BirthPlace(float Radius)
{
    /// <summary>All at the Effect's place.</summary>
    public static BirthPlace Point => default;

    /// <summary>Anywhere on a disc.</summary>
    public static BirthPlace Disc(double radius) => new((float)radius);

    /// <summary>On a ring, each next one some way on around it, so that even a few stand all around: flames about a torch's head or on a burner.</summary>
    public static BirthPlace Ring(double radius) => new((float)radius) { IsRing = true };

    /// <summary>Whether it is a ring's rim, not the disc within.</summary>
    public bool IsRing { get; init; }

    /// <summary>
    /// Whether a ring starts on the side the eye is on, so that of however few that show one is in front of what stands in it: for a
    /// torch, whose head would be bare at Low. They then go round with who walks around it. False, the default, keeps their places.
    /// </summary>
    public bool FacesEye { get; init; }
}

/// <summary>Which way particles set out.</summary>
public enum BirthWay
{
    /// <summary>Along the Effect's way, such as off the ground, within a cone of <see cref="EffectMotion.Spread"/>.</summary>
    Along,

    /// <summary>Away from the middle to all sides, up to <see cref="EffectMotion.Spread"/> off the ground.</summary>
    Outward,
}

/// <summary>How a part's particles move, in metres and seconds.</summary>
/// <remarks>The wind and the path of a moving Effect are taken as they were while a particle lived, so a gust bends a column of smoke
/// and never shifts it.</remarks>
[VisualOutput]
public sealed record EffectMotion
{
    /// <summary>Which way they set out.</summary>
    public BirthWay Way { get; init; }

    /// <summary>How fast they set out, in m/s.</summary>
    public Between Speed { get; init; }

    /// <summary>How far they stray from their way, in radians: 0, the default, not at all; π/2 for half of all directions. Below 0 they
    /// stray only towards the middle of where they are born: flames about a torch's head that meet over it.</summary>
    public float Spread { get; init; }

    /// <summary>What pulls them up, in m/s²: heat above 0, weight below, −9.8 for a stone on Earth.</summary>
    public float Lift { get; init; }

    /// <summary>How fast the air stops them and takes them along, a second: 2 by default; 0 in a vacuum.</summary>
    public float Drag { get; init; } = 2;

    /// <summary>How much of the wind they feel: 1, all of it, by default. Close to the ground there is less.</summary>
    public float Wind { get; init; } = 1;

    /// <summary>How much they go along with a moving Effect: 0, the default, stays where it was born; 1 stays at the thing.</summary>
    public float Follow { get; init; }

    /// <summary>How far they wander to the sides, in metres.</summary>
    public float Swirl { get; init; }
}

/// <summary>The picture of a particle.</summary>
public enum EffectImage
{
    /// <summary>A soft, ragged ball: smoke, dust, steam.</summary>
    Puff,

    /// <summary>A bright dot, drawn out along its way where it is higher than wide: sparks, embers, fireflies.</summary>
    Dot,

    /// <summary>Folded veils that tear at the top: a flame. It stands on its lower edge.</summary>
    Flame,
}

/// <summary>What a part shines by itself, in cd/m².</summary>
/// <param name="Brightness">The luminance of its middle over its life.</param>
/// <param name="Kelvin">The temperature of what glows over its life, or 0 to take <paramref name="Color"/>.</param>
/// <param name="Color">The colour where there is no temperature, linear Rec. 709.</param>
public readonly record struct Glow(EffectCurve Brightness, EffectCurve Kelvin, Vector3 Color)
{
    /// <summary>The glow of something hot: a wood fire has about 1,850 K, a grinder's sparks 1,700.</summary>
    public static Glow Body(EffectCurve kelvin, EffectCurve brightness) => new(brightness, kelvin, default);

    /// <summary>A glow of any colour, such as a firefly's or a spell's.</summary>
    public static Glow Of(Vector3 color, EffectCurve brightness) => new(brightness, default, color);
}
