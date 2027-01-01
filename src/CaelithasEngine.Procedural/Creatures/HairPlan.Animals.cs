using System.Numerics;

namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record HairPlan
{
    /// <summary>A Black Forest horse's: a long flaxen mane that falls to the right, a forelock down to the eyes, a full tail and hair at the fetlocks. For <see cref="AnimalPlan.BlackForestHorse"/>.</summary>
    /// <remarks>Lengths are read off side photographs of the breed: mane 0.6 m in the middle of the neck at 1.5 m and a hand's breadth at the withers, tail down to the fetlocks. Its colours suit both chestnut coats.</remarks>
    public static HairPlan BlackForestHorse { get; } = new()
    {
        Tufts =
        [
            new("mane")
            {
                From = 0.15f, To = 5.9f, Width = 0.2f, Length = 0.1f, MiddleLength = 0.44f, EndLength = 0.34f, Thins = 0.25f, Strips = 154, Layers = 3, Rise = 0.1f, Falls = 0.75f, Side = -1,
                Locks = 16, Uneven = 0.28f, Wave = 0.035f, Root = Flaxen, Tip = Pale, Core = 0.55f, Swing = new(Chains: 7, Bones: 4, PullBack: 4.4f, Air: 0.3f),
            },
            // The forelock grows on the head, which nods without the neck.
            new("head")
            {
                To = 1.2f, Width = 0.2f, Length = 0.21f, Strips = 46, StripWidth = 0.022f, Layers = 3, Rise = 0.06f, Falls = 0.38f, Ahead = 1, Locks = 5, Uneven = 0.2f, Wave = 0.03f, Root = Flaxen, Tip = Pale,
                Swing = new(Chains: 3, Bones: 4, PullBack: 5, Air: 0.18f, Hangs: 1),
            },
            new("tail")
            {
                From = 0.15f, To = 5.4f, Around = 1, Width = 0.85f, Length = 0.48f, EndLength = 0.26f, Strips = 128, StripWidth = 0.036f, Layers = 3, Rise = 0.3f, Falls = 0.7f, Uneven = 0.25f, Wave = 0.025f, Root = Flaxen, Tip = Pale,
                Core = 0.85f,
            },
            .. Fetlocks("hind leg", 8.4f, 10.4f, 11), .. Fetlocks("foreleg", 8.3f, 10.2f, 11),
            // What of the mane falls to her left. It begins under the mane, a little to the right of the crest, so that no root shows: short hair all along, and longer strands among it. Last, as a tuft's own chance hangs on its place here.
            new("mane")
            {
                From = 0.1f, To = 5.9f, Around = 0.06f, Width = 0.08f, Length = 0.06f, MiddleLength = 0.1f, EndLength = 0.085f, Strips = 130, StripWidth = 0.019f, Layers = 1, Rise = 0.02f, Falls = 0.78f, Side = 1,
                Uneven = 0.5f, UnevenWidth = 0.6f, Wave = 0.03f, Root = Flaxen, Tip = Pale,
            },
            new("mane")
            {
                From = 0.3f, To = 5.7f, Around = 0.06f, Width = 0.08f, Length = 0.15f, MiddleLength = 0.27f, EndLength = 0.25f, Strips = 42, StripWidth = 0.016f, Layers = 2, Rise = 0.02f, Falls = 0.78f, Side = 1,
                Locks = 12, Uneven = 0.5f, UnevenWidth = 0.5f, Wave = 0.035f, Root = Flaxen, Tip = Pale, Swing = new(Chains: 5, Bones: 3, PullBack: 4.4f, Air: 0.3f),
            },
        ],
    };

    private static Vector3 Flaxen => new(0.52f, 0.33f, 0.15f);

    private static Vector3 Pale => new(0.97f, 0.91f, 0.78f);

    // A brush behind the fetlock and a fringe over the hoof. Both begin in the coat.
    private static HairTuft[] Fetlocks(string leg, float from, float to, float hoof) =>
    [
        new(leg)
        {
            From = from, To = to, Around = 1, Width = 0.5f, Length = 0.08f, EndLength = 0.05f, Strips = 32, StripWidth = 0.02f, Rise = 0.3f, Falls = 0.3f, Uneven = 0.25f, Wave = 0, Root = Pale, Tip = Pale, FromCoat = 0.45f,
        },
        new(leg)
        {
            From = hoof - 0.75f, To = hoof - 0.25f, Width = 1, Length = 0.034f, Strips = 26, StripWidth = 0.022f, Rise = 0.12f, Falls = 0.3f, Uneven = 0.3f, Wave = 0, Root = Pale, Tip = Pale, FromCoat = 0.7f,
        },
    ];
}
