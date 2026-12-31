using System.Numerics;

namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record AnimalCoat
{
    private static readonly Vector3 Grey = new(0.115f, 0.081f, 0.047f);
    private static readonly Vector3 Pale = new(0.261f, 0.213f, 0.138f);
    private static readonly Vector3 Rump = new(0.55f, 0.44f, 0.29f);
    private static readonly Vector3 Edge = new(0.085f, 0.042f, 0.021f);
    private static readonly Vector3 Dark = new(0.063f, 0.034f, 0.019f);
    private static readonly Vector3 Hoof = new(0.026f, 0.022f, 0.019f);

    /// <summary>A red deer's summer coat, for <see cref="AnimalPlan.RedDeerHind"/>: a reddish body, greyer neck, face and legs, pale belly and insides of the legs, cream beside the tail and down the back of the thighs, with a dark edge, and a reddish tail with a darker line down its outside. One hind is redder, another greyer.</summary>
    /// <remarks>How the colours stand to each other is after photographs of hinds, none of them calibrated (docs/design/creatures.md).</remarks>
    public static AnimalCoat RedDeerSummer { get; } = new()
    {
        Colour = new(0.132f, 0.061f, 0.028f),
        Mottle = 0.35f,
        Variety = 0.16f,
        Other = new(0.8f, 0.98f, 1.2f),
        Zones =
        [
            new("trunk", new(0.073f, 0.036f, 0.019f)) { Width = 0.03f, SoftAround = 0.07f },
            new("trunk", Pale) { From = 0.8f, To = 5.2f, Around = 1, Width = 0.14f, Soft = 0.7f },
            new("trunk", Grey) { From = 5f, Around = 1, Width = 0.55f, SoftAround = 0.3f, Soft = 0.8f },
            new("trunk", Edge) { To = 0.1f, Soft = 0.2f },
            new("trunk", Rump) { To = -0.03f, Around = 1, Width = 0.8f, SoftAround = 0.12f, Soft = 0.04f },
            new("neck", Grey),
            new("neck", new(0.099f, 0.051f, 0.026f)) { To = 4.4f, Width = 0.1f },
            new("neck", new(0.213f, 0.166f, 0.105f)) { From = 1.6f, Around = 1, Width = 0.2f, SoftAround = 0.12f },
            new("head", new(0.108f, 0.076f, 0.044f)),
            new("head", new(0.062f, 0.04f, 0.024f)) { From = 1f, To = 4.6f, Width = 0.22f, SoftAround = 0.16f, Soft = 0.8f },
            new("head", new(0.278f, 0.237f, 0.163f)) { From = 2.2f, Around = 1, Width = 0.24f, SoftAround = 0.12f, Soft = 0.8f },
            new("head", new(0.195f, 0.154f, 0.097f)) { From = 5.3f, To = 6.6f, Around = 0.5f, Width = 0.25f, SoftAround = 0.15f, Soft = 0.5f },
            new("head", new(0.015f, 0.013f, 0.013f)) { From = 7.35f, Width = 0.62f, SoftAround = 0.12f, Soft = 0.3f },
            new("ear", new(0.036f, 0.024f, 0.017f)),
            new("ear", new(0.29f, 0.235f, 0.17f)) { From = 0.6f, To = 3.2f, Width = 0.27f, SoftAround = 0.26f, Soft = 1f },
            new("eye", new(0.009f, 0.007f, 0.006f)),
            new("tail", new(0.3f, 0.15f, 0.062f)),
            new("tail", Edge) { Around = 1, Width = 0.13f, SoftAround = 0.14f, Soft = 0.5f },
            new("tail", Rump) { From = 0.8f, Width = 0.4f, SoftAround = 0.2f, Soft = 0.5f },
            new("hind leg", Grey) { From = 2.2f, Soft = 1.2f },
            new("hind leg", Dark) { From = 0.5f, To = 2.6f, Around = -0.795f, Width = 0.175f, Soft = 0.5f },
            new("hind leg", Pale) { From = 0.3f, To = 6.5f, Around = 0.57f, Width = 0.35f, SoftAround = 0.14f, Soft = 0.8f },
            new("hind leg", new(0.13f, 0.062f, 0.029f)) { To = 3, Around = -0.8f, Width = 0.17f, SoftAround = 0.06f, Soft = 0.8f },
            new("hind leg", Rump) { From = 0.3f, To = 2.3f, Around = 0.95f, Width = 0.08f, SoftAround = 0.05f, Soft = 0.4f },
            new("hind leg", Hoof) { From = 10.25f, Soft = 0.2f },
            new("foreleg", Grey) { From = 3f, Soft = 1.2f },
            new("foreleg", Pale) { From = 2.6f, To = 7f, Around = 0.575f, Width = 0.325f, SoftAround = 0.14f, Soft = 0.8f },
            new("foreleg", Hoof) { From = 11.25f, Soft = 0.2f },
        ],
    };
}
