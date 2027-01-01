using System.Numerics;

namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record TackPlan
{
    /// <summary>Plain brown leather, a linear albedo before the texture's grey.</summary>
    public static Vector3 Brown { get; } = new(0.062f, 0.028f, 0.014f);

    /// <summary>Plain working tack for a horse of about 1.5 m: a saddle on a wool pad with stirrups, a bridle with a snaffle bit, and reins. For <see cref="AnimalPlan.BlackForestHorse"/>.</summary>
    /// <remarks>Where things lie is set by photographs and the riding literature (docs/research/horse-and-riding.md, section 6).</remarks>
    public static TackPlan Riding { get; } = new()
    {
        Straps =
        [
            new("girth", [new("trunk", 0.58f, 1), new("trunk", 0.57f, 0.42f)]) { Width = 0.08f, Thickness = 0.006f, Colour = new(0.05f, 0.025f, 0.014f) },

            // Behind the ears, down before the cheeks and to the corners of the mouth.
            new("cheekpiece", [new("neck", 0.955f), new("head", 0.2f, 0.5f), Mouth]) { Buckle = 0.62f, Ring = new(0.034f, 0.007f, HasBar: true) },
            new("browband", [new("head", 0.2f, 0), new("head", 0.2f, 0.5f)]),
            new("noseband", [new("head", 0.63f, 0), new("head", 0.6f, 1)]) { Width = 0.026f },
            new("throatlash", [new("head", 0.2f, 0.5f), new("head", 0.34f, 1)]) { Width = 0.014f, Loose = 0.04f },
        ],
        Saddles = [new("saddle", new("trunk", 0.5f))],
        Lines = [new("rein", Mouth, 1.14f) { To = new("trunk", 0.68f), ToOff = 0.13f, HeldBy = "saddle" }],
    };

    private static TackPlace Mouth => new("head", 0.83f, 0.72f);
}
