using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Tests.Creatures;

// Animals no Generator was written for: what a body plan has to carry by numbers alone.
internal static class TestAnimals
{
    /// <summary>A barrel on short legs with hardly a neck, a wedge of a head and no shoulder blades that swing: about a wild sow, 70 cm at the shoulder.</summary>
    /// <remarks>Made up for the tests after a few published lengths. It isn't measured, so it isn't one to show.</remarks>
    public static AnimalPlan Barrel { get; } = new()
    {
        Mass = 190,
        Pace = 0.14f,
        Stride = 1.05f,
        Duty = 0.68f,
        Roll = 0.6f,
        Parts =
        [
            new("trunk", [
                new(-0.6f, 0.91f, -0.5f, 0.42f, 0.16f), new(-0.3f, 0.97f, -0.28f, 0.38f, 0.185f), new(0, 1, 0, 0.36f, 0.195f),
                new(0.25f, 1.01f, 0.25f, 0.38f, 0.185f), new(0.42f, 0.98f, 0.38f, 0.42f, 0.16f),
            ], [new(0, 0.62f, 0, 0)]),
            new("neck", [new(0.3f, 0.92f, 0.3f, 0.48f, 0.13f), new(0.5f, 0.94f, 0.48f, 0.48f, 0.145f), new(0.66f, 0.87f, 0.6f, 0.46f, 0.125f), new(0.76f, 0.8f, 0.7f, 0.47f, 0.105f)],
                [new(0.5f, 0.72f, 0, 1)]) { Onto = 0, Blend = 0.08f, Reach = 0.18f },
            new("head", [new(0.72f, 0.78f, 0.66f, 0.5f, 0.09f), new(0.84f, 0.7f, 0.78f, 0.44f, 0.08f), new(1, 0.56f, 0.95f, 0.37f, 0.055f), new(1.13f, 0.44f, 1.09f, 0.32f, 0.045f), new(1.18f, 0.41f, 1.15f, 0.3f, 0.045f)],
                [new(0.72f, 0.66f, 0, 0.3f)]) { Onto = 1, Blend = 0.05f, EndsFlat = true },
            new("ear", [new(0.76f, 0.72f, 0.72f, 0.71f, 0.03f, 0.05f), new(0.75f, 0.79f, 0.71f, 0.78f, 0.045f, 0.08f), new(0.74f, 0.9f, 0.71f, 0.89f, 0.02f, 0.12f)],
                [new(0.74f, 0.74f, 0.06f, 0.5f)]) { Onto = 2, Blend = 0.015f, IsPaired = true },
            new("hind leg", [
                new(-0.48f, 0.82f, -0.6f, 0.82f, 0.02f, 0.06f), new(-0.4f, 0.6f, -0.68f, 0.62f, 0.075f, 0.12f), new(-0.46f, 0.44f, -0.64f, 0.48f, 0.055f, 0.115f), new(-0.58f, 0.3f, -0.69f, 0.33f, 0.035f, 0.11f),
                new(-0.59f, 0.22f, -0.68f, 0.22f, 0.032f, 0.11f), new(-0.58f, 0.09f, -0.66f, 0.08f, 0.032f, 0.11f), new(-0.54f, 0.002f, -0.63f, -0.002f, 0.036f, 0.11f),
            ], [new(-0.54f, 0.66f, 0.1f, 0.6f), new(-0.44f, 0.46f, 0.1f, 2), new(-0.65f, 0.3f, 0.1f, 3.1f), new(-0.62f, 0.09f, 0.1f, 4.7f)])
            {
                Onto = 0, Blend = 0.05f, Reach = 0.2f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0, Sole: -0.585f, Toe: 0.045f, KneeAhead: true),
            },
            new("foreleg", [
                new(0.36f, 0.8f, 0.28f, 0.8f, 0.02f, 0.06f), new(0.43f, 0.6f, 0.21f, 0.6f, 0.06f, 0.125f), new(0.4f, 0.46f, 0.25f, 0.47f, 0.05f, 0.115f), new(0.37f, 0.33f, 0.28f, 0.33f, 0.038f, 0.11f),
                new(0.36f, 0.2f, 0.28f, 0.2f, 0.034f, 0.11f), new(0.37f, 0.09f, 0.29f, 0.08f, 0.034f, 0.11f), new(0.41f, 0.002f, 0.31f, -0.002f, 0.038f, 0.11f),
            ], [new(0.36f, 0.62f, 0.1f, 0.9f), new(0.27f, 0.45f, 0.1f, 2.1f), new(0.33f, 0.09f, 0.1f, 4.7f)])
            {
                Onto = 0, Blend = 0.05f, Reach = 0.18f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0.31f, Sole: 0.36f, Toe: 0.05f, KneeAhead: false),
            },
        ],
    };

    /// <summary>The donkey's hair, unlike a horse's: a short dark mane that stands on end and swings by nothing, and a brush at the tail's end alone.</summary>
    public static HairPlan DonkeyHair { get; } = new()
    {
        Tufts =
        [
            new("mane") { Width = 0.08f, Length = 0.075f, Strips = 80, StripWidth = 0.02f, Rise = 1, Falls = 0, Wave = 0, Root = new(0.09f, 0.07f, 0.06f), Tip = new(0.04f, 0.035f, 0.03f), Core = 0.6f },
            new("tail") { From = 2.4f, Width = 1, Length = 0.17f, Strips = 40, Rise = 0.3f, Falls = 0.4f, Root = new(0.09f, 0.07f, 0.06f), Tip = new(0.04f, 0.035f, 0.03f), FromCoat = 0.2f },
        ],
    };

    /// <summary>A donkey, 1.1 m at the withers: long ears, a mane that stands up, a tail with a brush, small upright hooves, a back of two bones and forelegs of two without a blade that swings.</summary>
    /// <remarks>Made up for the tests, like the barrel: it isn't measured, so it isn't one to show.</remarks>
    public static AnimalPlan Donkey { get; } = new()
    {
        Mass = 128,
        Pace = 0.15f,
        Stride = 1,
        Duty = 0.66f,
        Roll = 0.7f,
        Longest = 1.05,
        Parts =
        [
            new("trunk", [
                new(-0.41f, 0.94f, -0.4f, 0.68f, 0.115f), new(-0.3f, 0.985f, -0.28f, 0.57f, 0.155f), new(-0.12f, 0.98f, -0.12f, 0.52f, 0.182f), new(0.05f, 0.965f, 0.05f, 0.495f, 0.188f),
                new(0.2f, 0.985f, 0.2f, 0.5f, 0.165f), new(0.36f, 0.93f, 0.38f, 0.55f, 0.12f),
            ], [new(-0.3f, 0.82f, 0, 0), new(0.06f, 0.8f, 0, 3)]),
            new("neck", [
                new(0.2f, 0.93f, 0.34f, 0.6f, 0.075f), new(0.31f, 1.0f, 0.46f, 0.67f, 0.088f), new(0.45f, 1.06f, 0.54f, 0.8f, 0.064f), new(0.58f, 1.13f, 0.62f, 0.93f, 0.052f),
            ], [new(0.33f, 0.82f, 0, 0.8f), new(0.5f, 0.95f, 0, 2.1f)]) { Onto = 0, Blend = 0.05f, Reach = 0.15f },
            new("head", [
                new(0.62f, 1.15f, 0.58f, 1.04f, 0.05f), new(0.72f, 1.13f, 0.61f, 0.96f, 0.078f), new(0.79f, 1.05f, 0.67f, 0.88f, 0.076f), new(0.84f, 0.95f, 0.74f, 0.83f, 0.056f), new(0.875f, 0.86f, 0.79f, 0.79f, 0.05f),
            ], [new(0.62f, 1.09f, 0, 0.3f)]) { Onto = 1, Blend = 0.04f },
            new("ear", [new(0.67f, 1.12f, 0.63f, 1.12f, 0.022f, 0.04f), new(0.675f, 1.2f, 0.615f, 1.195f, 0.034f, 0.065f), new(0.67f, 1.3f, 0.62f, 1.297f, 0.03f, 0.09f), new(0.655f, 1.38f, 0.635f, 1.378f, 0.014f, 0.105f)],
                [new(0.65f, 1.14f, 0.045f, 0.4f)]) { Onto = 2, Blend = 0.015f, Reach = 0.05f, IsPaired = true, Loose = new(PullBack: 5, Drag: 12) },
            new("mane", [new(0.29f, 1.03f, 0.29f, 0.95f, 0.016f), new(0.42f, 1.115f, 0.44f, 1.02f, 0.02f), new(0.56f, 1.19f, 0.57f, 1.08f, 0.02f), new(0.6f, 1.2f, 0.6f, 1.1f, 0.016f)], []) { Onto = 1, Blend = 0.01f, Reach = 0.02f, Crest = new(From: 0.7f, To: 3) },
            new("tail", [new(-0.4f, 0.88f, -0.42f, 0.93f, 0.024f), new(-0.47f, 0.84f, -0.51f, 0.88f, 0.024f), new(-0.5f, 0.68f, -0.54f, 0.68f, 0.02f), new(-0.5f, 0.48f, -0.55f, 0.48f, 0.026f), new(-0.51f, 0.36f, -0.54f, 0.36f, 0.018f)],
                [new(-0.45f, 0.88f, 0, 0.8f), new(-0.52f, 0.66f, 0, 2.1f)]) { Onto = 0, Blend = 0.02f, Reach = 0.03f, Loose = new(PullBack: 2, Drag: 4) },
            new("hind leg", [
                new(-0.25f, 0.84f, -0.36f, 0.85f, 0.025f, 0.055f), new(-0.17f, 0.7f, -0.45f, 0.75f, 0.075f, 0.095f), new(-0.2f, 0.58f, -0.44f, 0.64f, 0.068f, 0.1f), new(-0.3f, 0.45f, -0.43f, 0.51f, 0.044f, 0.095f),
                new(-0.37f, 0.38f, -0.465f, 0.415f, 0.036f, 0.09f), new(-0.375f, 0.25f, -0.44f, 0.25f, 0.028f, 0.088f), new(-0.36f, 0.13f, -0.447f, 0.115f, 0.034f, 0.086f), new(-0.345f, 0.085f, -0.432f, 0.069f, 0.032f, 0.086f),
                new(-0.335f, 0.045f, -0.418f, 0.028f, 0.036f, 0.086f), new(-0.33f, 0.002f, -0.415f, -0.002f, 0.04f, 0.086f),
            ], [new(-0.34f, 0.79f, 0.088f, 0.5f), new(-0.22f, 0.58f, 0.088f, 2.1f), new(-0.415f, 0.385f, 0.088f, 4), new(-0.4f, 0.12f, 0.088f, 5.8f), new(-0.375f, 0.045f, 0.088f, 7.2f)])
            {
                Onto = 0, Blend = 0.03f, Reach = 0.16f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0, Sole: -0.372f, Toe: 0.042f, KneeAhead: true, Heel: 0.042f) { Hoof = new(Gives: 0.2f, Tucks: 0.4f) },
            },
            new("foreleg", [
                new(0.3f, 0.82f, 0.2f, 0.82f, 0.02f, 0.06f), new(0.38f, 0.66f, 0.18f, 0.64f, 0.05f, 0.1f), new(0.35f, 0.54f, 0.2f, 0.54f, 0.046f, 0.095f), new(0.31f, 0.42f, 0.22f, 0.42f, 0.036f, 0.085f),
                new(0.31f, 0.3f, 0.23f, 0.3f, 0.036f, 0.082f), new(0.295f, 0.2f, 0.23f, 0.2f, 0.027f, 0.08f), new(0.305f, 0.12f, 0.215f, 0.108f, 0.034f, 0.08f), new(0.325f, 0.083f, 0.232f, 0.067f, 0.032f, 0.08f),
                new(0.335f, 0.045f, 0.25f, 0.028f, 0.036f, 0.08f), new(0.34f, 0.002f, 0.25f, -0.002f, 0.04f, 0.08f),
            ], [new(0.33f, 0.68f, 0.085f, 0.9f), new(0.25f, 0.42f, 0.085f, 3), new(0.265f, 0.11f, 0.085f, 5.8f), new(0.29f, 0.045f, 0.085f, 7.2f)])
            {
                Onto = 0, Blend = 0.028f, Reach = 0.13f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0.27f, Sole: 0.295f, Toe: 0.044f, KneeAhead: false, Heel: 0.044f) { Hoof = new(Gives: 0.2f, Tucks: 0.4f) },
            },
        ],
    };

    /// <summary>A goat, 0.75 m at the shoulder: the donkey's trunk and legs, short ears, a stub of a tail and horns that sweep back.</summary>
    /// <remarks>Made up for the tests: it isn't one to show.</remarks>
    public static AnimalPlan Goat { get; } = Donkey with
    {
        Mass = 118,
        Parts =
        [
            .. Donkey.Parts.Where(static part => part.Name is "trunk" or "neck" or "head"),
            new("ear", [new(0.66f, 1.1f, 0.63f, 1.09f, 0.022f, 0.06f), new(0.64f, 1.11f, 0.61f, 1.09f, 0.03f, 0.11f), new(0.61f, 1.1f, 0.59f, 1.09f, 0.014f, 0.16f)], [new(0.645f, 1.1f, 0.06f, 0.4f)]) { Onto = 2, Blend = 0.015f, Reach = 0.05f, IsPaired = true, Loose = new(PullBack: 5, Drag: 12) },
            new("horn", [new(0.68f, 1.13f, 0.64f, 1.12f, 0.02f, 0.03f), new(0.63f, 1.25f, 0.59f, 1.22f, 0.018f, 0.05f), new(0.52f, 1.33f, 0.5f, 1.3f, 0.014f, 0.08f)], []) { Onto = 2, Blend = 0.01f, IsPaired = true },
            new("tail", [new(-0.4f, 0.9f, -0.42f, 0.94f, 0.026f), new(-0.45f, 0.95f, -0.47f, 0.99f, 0.022f)], []) { Onto = 0, Blend = 0.02f, Reach = 0.03f },
            .. Donkey.Parts.Where(static part => part.Leg is not null),
        ],
    };

    /// <summary>A dragon, 3.5 m at the shoulder: a long neck of five bones, spikes on neck and back with a gap between, folded wings that don't walk, a long tail.</summary>
    /// <remarks>Made up for the tests, as nothing is measured of one.</remarks>
    public static AnimalPlan Dragon { get; } = Donkey with
    {
        Mass = 90,
        Pace = 0.12f,
        Parts =
        [
            Donkey.Parts[0],
            new("neck", [
                new(0.22f, 0.95f, 0.34f, 0.58f, 0.075f), new(0.42f, 1.0f, 0.5f, 0.68f, 0.088f), new(0.62f, 1.04f, 0.7f, 0.76f, 0.078f), new(0.8f, 1.12f, 0.9f, 0.88f, 0.066f), new(0.93f, 1.27f, 1.06f, 1.07f, 0.058f),
                new(1.03f, 1.44f, 1.17f, 1.3f, 0.052f), new(1.14f, 1.57f, 1.22f, 1.46f, 0.048f),
            ], [new(0.33f, 0.82f, 0, 0.8f), new(0.6f, 0.9f, 0, 1.9f), new(0.85f, 1, 0, 3), new(1, 1.17f, 0, 4), new(1.1f, 1.37f, 0, 5)]) { Onto = 0, Blend = 0.05f, Reach = 0.15f },
            new("head", [new(1.17f, 1.6f, 1.16f, 1.46f, 0.05f), new(1.28f, 1.61f, 1.24f, 1.42f, 0.07f), new(1.4f, 1.55f, 1.35f, 1.38f, 0.062f), new(1.52f, 1.47f, 1.48f, 1.34f, 0.05f), new(1.6f, 1.42f, 1.57f, 1.32f, 0.045f)], [new(1.17f, 1.52f, 0, 0.3f)]) { Onto = 1, Blend = 0.04f },
            new("back spikes", [.. Spikes(new(-0.25f, 0.97f), [(-0.36f, 0.96f), (-0.3f, 0.985f), (-0.24f, 0.99f), (-0.18f, 0.985f), (-0.12f, 0.98f), (-0.06f, 0.975f), (0, 0.97f)])], []) { Onto = 0, Blend = 0.006f, Reach = 0.02f, Crest = new(From: 0.5f, To: 2.8f) },
            new("neck spikes", [.. Spikes(new(-0.75f, 0.66f), [(0.79f, 1.11f), (0.84f, 1.16f), (0.89f, 1.22f), (0.94f, 1.28f), (0.98f, 1.35f), (1.02f, 1.42f), (1.06f, 1.47f)])], []) { Onto = 1, Blend = 0.006f, Reach = 0.02f, Crest = new(From: 3, To: 5.3f) },
            new("wing", [
                new(0.18f, 0.93f, 0.06f, 0.86f, 0.03f, 0.13f), new(0.06f, 1.06f, -0.04f, 0.94f, 0.022f, 0.2f), new(-0.14f, 1.14f, -0.2f, 0.9f, 0.018f, 0.235f), new(-0.42f, 1.08f, -0.42f, 0.84f, 0.016f, 0.25f), new(-0.72f, 0.96f, -0.7f, 0.86f, 0.012f, 0.24f),
            ], [new(0.1f, 0.91f, 0.14f, 0.3f), new(-0.12f, 1.02f, 0.23f, 1.9f)]) { Onto = 0, Blend = 0.02f, Reach = 0.06f, IsPaired = true },
            new("tail", [new(-0.36f, 0.94f, -0.4f, 0.74f, 0.08f), new(-0.6f, 0.86f, -0.62f, 0.72f, 0.055f), new(-0.95f, 0.66f, -0.97f, 0.56f, 0.04f), new(-1.3f, 0.46f, -1.32f, 0.4f, 0.026f), new(-1.6f, 0.36f, -1.6f, 0.33f, 0.014f)],
                [new(-0.45f, 0.82f, 0, 0.5f), new(-0.8f, 0.7f, 0, 1.6f), new(-1.15f, 0.52f, 0, 2.6f)]) { Onto = 0, Blend = 0.04f, Reach = 0.05f, Loose = new(PullBack: 1.5f, Drag: 3) },
            .. Donkey.Parts.Where(static part => part.Leg is not null),
        ],
    };

    // A ridge that is high and low by turns: at each place along a back, (ahead, up), a tip or a notch. way: which way the spikes point.
    private static IEnumerable<AnimalSection> Spikes(System.Numerics.Vector2 way, (float Ahead, float Up)[] places) =>
        places.Select((place, at) => (place, high: at % 2 == 1 ? 0.07f : 0.012f)).Select(spike =>
            new AnimalSection(spike.place.Ahead + (spike.high * way.X), spike.place.Up + (spike.high * way.Y), spike.place.Ahead - (0.05f * way.X), spike.place.Up - (0.05f * way.Y), 0.011f));
}
