using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Tests.Creatures;

// What unlike bodies wear, by one plan with other numbers, and by one of other parts.
internal static class TestTack
{
    /// <summary>A horse's riding tack on <see cref="TestAnimals.Donkey"/>, for somebody of 1.4 m.</summary>
    public static TackPlan DonkeyRiding { get; } = new()
    {
        Straps = [new("girth", [new("trunk", 0.52f, 1), new("trunk", 0.53f, 0.42f)]) { Width = 0.07f, Thickness = 0.006f }, .. Bridle(0.22f, 0.4f)],
        Saddles = [new("saddle", new("trunk", 0.55f)) { Rider = 1.4f, Pad = new() { Down = 0.34f } }],
        Lines = [new("rein", Mouth, 0.95f) { To = new("trunk", 0.86f), HeldBy = "saddle" }],
    };

    /// <summary>A pack saddle that nobody sits on, and a halter without a bit, with a rope to lead it by.</summary>
    public static TackPlan DonkeyPack { get; } = new()
    {
        Straps =
        [
            new("girth", [new("trunk", 0.52f, 1), new("trunk", 0.53f, 0.25f)]) { Width = 0.07f, Thickness = 0.006f },
            new("headpiece", [new("neck", 0.9f), new("head", 0.6f, 0.55f)]) { Width = 0.03f, Ring = new(0.02f) },
            new("noseband", [new("head", 0.6f), new("head", 0.6f, 1)]) { Width = 0.03f },
        ],
        Saddles = [new("pack", new("trunk", 0.55f)) { Seat = null, Flaps = null, Stirrups = null, Hands = null, Pad = new() { Down = 0.3f, Thickness = 0.03f }, Boards = new() { Width = 0.14f }, Front = new(0.17f), Rear = new(0.15f) }],
        Lines = [new("lead rope", new("head", 0.6f, 1), 2) { Off = 0.02f, Width = 0.016f, Thickness = 0.016f, Bones = 12, Colour = new Vector3(0.45f, 0.36f, 0.22f) }],
    };

    /// <summary>A light saddle on <see cref="TestAnimals.Goat"/> for a child of 1.4 m, on felt alone, without flaps.</summary>
    public static TackPlan GoatForAChild { get; } = new()
    {
        Straps = [new("girth", [new("trunk", 0.52f, 1), new("trunk", 0.53f, 0.3f)]) { Width = 0.05f }, .. Bridle(0.22f, 0.4f)],
        Saddles = [new("saddle", new("trunk", 0.55f)) { Rider = 1.4f, Flaps = null, Pad = new() { Thickness = 0.012f, Down = 0.3f }, Stirrups = new() { Ahead = -0.02f } }],
        Lines = [new("rein", Mouth, 0.66f) { To = new("trunk", 0.86f), HeldBy = "saddle" }],
    };

    /// <summary>On <see cref="TestAnimals.Dragon"/>: two saddles on its neck between its spikes, before the shoulders, the rear one for somebody who holds nothing; long reins to its head.</summary>
    public static TackPlan DragonForTwo { get; } = new()
    {
        Straps =
        [
            new("girth", [new("neck", 0.37f, 1), new("neck", 0.37f, 0.3f)]) { Width = 0.12f, Thickness = 0.008f },
            new("rear girth", [new("neck", 0.21f, 1), new("neck", 0.21f, 0.3f)]) { Width = 0.12f, Thickness = 0.008f },
            new("cheekpiece", [new("head", 0.34f), new("head", 0.42f, 0.5f), new("head", 0.75f, 0.65f)]) { Width = 0.05f, Ring = new(0.07f, 0.014f, HasBar: true) },
            new("noseband", [new("head", 0.6f), new("head", 0.6f, 1)]) { Width = 0.05f },
        ],
        Saddles = [new("front", new("neck", 0.37f)) { Hands = new(0.22f, 0.26f, 0.32f), Pad = new() { Down = 0.5f } }, new("rear", new("neck", 0.21f)) { Hands = null, Pad = new() { Down = 0.5f } }],
        Lines = [new("rein", new("head", 0.75f, 0.65f), 3.6f) { To = new("neck", 0.48f), HeldBy = "front", Width = 0.03f, Bones = 20 }],
    };

    private static TackPlace Mouth => new("head", 0.8f, 0.7f);

    // For a head as the donkey's and the goat's: where the brow is, and the throat.
    private static ImmutableArray<TackStrap> Bridle(float brow, float throat) =>
    [
        new("cheekpiece", [new("neck", 0.9f), new("head", brow, 0.5f), Mouth]) { Width = 0.018f, Buckle = 0.62f, Ring = new(0.028f, HasBar: true) },
        new("browband", [new("head", brow), new("head", brow, 0.5f)]) { Width = 0.018f },
        new("noseband", [new("head", 0.62f), new("head", 0.62f, 1)]),
        new("throatlash", [new("head", brow, 0.5f), new("head", throat, 1)]) { Width = 0.012f, Loose = 0.03f },
    ];
}
