using System.Collections.Immutable;
using System.Numerics;

namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record AnimalCoat
{
    private static readonly Vector3 Chestnut = new(0.092f, 0.036f, 0.0185f);
    private static readonly Vector3 Flaxen = new(0.66f, 0.55f, 0.4f);
    private static readonly Vector3 White = new(0.62f, 0.57f, 0.5f);
    private static readonly Vector3 Sooty = new(0.022f, 0.0125f, 0.0085f);
    private static readonly Vector3 Feather = new(0.075f, 0.043f, 0.026f);
    private static readonly Vector3 Muzzle = new(0.06f, 0.047f, 0.045f);
    private static readonly Vector3 Horn = new(0.066f, 0.056f, 0.047f);
    private static readonly Vector3 Coronet = new(0.016f, 0.013f, 0.011f);

    // White on a face: from the brow to the lips, or a star with a narrow stripe that ends above the nostrils.
    private static readonly ImmutableArray<CoatZone> Blaze =
    [
        new("head", White) { From = 1.6f, To = 3.6f, Width = 0.1f, SoftAround = 0.05f, Soft = 0.8f },
        new("head", White) { From = 3f, To = 6.6f, Width = 0.085f, SoftAround = 0.05f, Soft = 0.8f },
    ];

    private static readonly ImmutableArray<CoatZone> Stripe =
    [
        new("head", White) { From = 1.7f, To = 2.7f, Width = 0.06f, SoftAround = 0.06f, Soft = 0.6f },
        new("head", White) { From = 2.4f, To = 5.2f, Width = 0.025f, SoftAround = 0.045f, Soft = 0.9f },
    ];

    /// <summary>A chestnut horse with a light mane and tail, a blaze and dark legs, for <see cref="AnimalPlan.BlackForestHorse"/>. <c>MaterialTemplate.SleekFur</c> is its hair.</summary>
    /// <remarks>How the colours stand to each other is after photographs of the breed, none of them calibrated.</remarks>
    public static AnimalCoat ChestnutDarkLegs { get; } = Horse(Chestnut, Blaze,
        new CoatZone("hind leg", Sooty) { From = 4.2f, Soft = 2.4f }, new CoatZone("foreleg", Sooty) { From = 4.6f, Soft = 2.4f },
        new CoatZone("hind leg", Feather) { From = 8f, To = 10.5f, Around = 1, Width = 0.32f, SoftAround = 0.35f, Soft = 1.4f },
        new CoatZone("foreleg", Feather) { From = 8f, To = 10.5f, Around = 1, Width = 0.32f, SoftAround = 0.35f, Soft = 1.4f });

    /// <summary>The same horse with legs that go pale below the knee, as some of the breed have them.</summary>
    public static AnimalCoat ChestnutPaleLegs { get; } = Horse(Chestnut, Blaze,
        new CoatZone("hind leg", Flaxen) { From = 6.8f, Soft = 2.2f }, new CoatZone("foreleg", Flaxen) { From = 6.8f, Soft = 2.2f });

    /// <summary>The breed's darkest, nearly black under the same light mane: a star and a narrow stripe, dark legs, and pale pasterns behind.</summary>
    public static AnimalCoat DarkChestnut { get; } = Horse(new(0.036f, 0.0155f, 0.0098f), Stripe,
        new CoatZone("hind leg", Sooty) { From = 5f, Soft = 2.4f }, new CoatZone("foreleg", Sooty) { From = 4.6f, Soft = 2.4f },
        new CoatZone("hind leg", Flaxen) { From = 8.6f, Soft = 1.2f });

    private static AnimalCoat Horse(Vector3 body, ImmutableArray<CoatZone> face, params ImmutableArray<CoatZone> legs) => new()
    {
        Colour = body,
        Mottle = 0.32f,
        Variety = 0.12f,
        Other = new(0.75f, 0.7f, 0.68f),
        Zones =
        [
            new("trunk", 0.72f * body) { Width = 0.25f, SoftAround = 0.35f },
            new("trunk", 1.3f * body) { From = 1.5f, To = 6.5f, Around = 1, Width = 0.25f, SoftAround = 0.3f, Soft = 1 },
            new("head", 1.15f * body),
            new("head", 0.35f * body) { From = 1.75f, To = 3.1f, Around = 0.36f, Width = 0.09f, SoftAround = 0.14f, Soft = 0.8f },
            new("head", Muzzle) { From = 5.6f, Soft = 1.2f },
            .. face,
            new("cheek", 1.15f * body),
            new("ear", 0.7f * body),
            new("ear", new(0.16f, 0.085f, 0.05f)) { From = 0.6f, To = 3f, Width = 0.25f, SoftAround = 0.25f, Soft = 1 },
            new("eye", new(0.008f, 0.006f, 0.005f)),
            new("nostril", 0.8f * Muzzle),
            new("nostril", new(0.016f, 0.01f, 0.01f)) { IsInside = true },
            new("ear", new(0.13f, 0.07f, 0.045f)) { IsInside = true },
            new("mane", Flaxen),
            new("tail", Flaxen) { From = 1.1f, Soft = 0.5f },
            .. legs,

            // The hoof, with a dark edge where it begins.
            new("hind leg", Coronet) { From = 10.72f, Soft = 0.16f },
            new("foreleg", Coronet) { From = 10.72f, Soft = 0.16f },
            new("hind leg", Horn) { From = 11.15f, Soft = 0.3f },
            new("foreleg", Horn) { From = 11.15f, Soft = 0.3f },
        ],
    };
}
